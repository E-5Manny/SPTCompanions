using System.Text.Json.Nodes;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Helpers.Traders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.ItemEvent;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Utils;
using SPTCompanions.Server.Config;
using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

/// <summary>
/// The road between places (travel). After each raid the player may set out once for a neighbouring
/// place, or home when one borders them, and arrives there without raiding it. On the way something may
/// happen: a card from road.json (a roadside post, the BTR driver, a friendly group, trouble), played node
/// by node with choices. The server rolls and resolves all of it; what it changes in the player's profile
/// (money paid, things given, traders opened) goes back to the client in the game's own format.
/// </summary>
[Injectable(InjectionType.Singleton)]
public class RoadService(
    ISptLogger<RoadService> logger,
    CompanionStore store,
    CompanionConfig config,
    CharacterCatalog characters,
    TravelService travel,
    CarryTradeService carry,
    PresenceService presence,
    RoadPerks perks,
    NightGear nightGear,
    CampService camps,
    SceneService scenes,
    PaymentService payment,
    MailSendService mail,
    ProfileHelper profileHelper,
    ItemHelper itemHelper,
    TraderHelper traderHelper,
    JsonUtil jsonUtil)
{
    private const string Home = TravelPlaces.Home;

    /// <summary>The body parts a road can wound (never the head or chest), and those that can break.</summary>
    private static readonly string[] Woundable = ["LeftArm", "RightArm", "LeftLeg", "RightLeg", "Stomach"];
    private static readonly string[] Breakable = ["LeftArm", "RightArm", "LeftLeg", "RightLeg"];

    private const string Fracture = "Fracture";

    private const string Trouble = "trouble";

    private const long MailKeptSeconds = 60L * 24 * 3600;

    /// <summary>The shortest a road can take on her clock, however many shortcuts: half its length, and never more than this.</summary>
    private const int LeastMinutes = 30;

    private RoadRules? Rules => travel.Rules?.Road;

    // ---------- the routes ----------

    public Task<RoadStateResponse> StateAsync(string sessionId) =>
        store.WithProfileAsync(sessionId, scope => View(scope, Pmc(sessionId)));

    /// <summary>
    /// Sets out for a place (or home), on foot or by taxi: rolls what happens on the way. With
    /// <paramref name="detour"/>, the long way round trouble scouted ahead.
    /// </summary>
    public Task<RoadStateResponse> SetOutAsync(string sessionId, string to, bool taxi = false, bool detour = false) =>
        store.WithProfileAsync(sessionId, scope =>
        {
            var pmc = Pmc(sessionId);
            var state = scope.Data.Travel ??= new TravelState();
            var effects = Effects(scope, pmc);
            var longWay = detour && !taxi ? Rules?.Detour : null;
            var cost = taxi ? Rules?.Taxi?.Cost ?? effects.Cost
                : longWay != null ? Plus(effects.Cost, longWay.Cost)
                : effects.Cost;
            if (Refusal(scope, state, pmc, cost, taxi) is { } why)
            {
                throw new ChatException(why.Text, why.Code);
            }

            var from = state.At;
            to = to.Trim().ToLowerInvariant();
            var walking = Walking(scope, pmc, effects, from, to);
            var trouble = !taxi && Destinations(from).Contains(to) && TroubleAhead(scope, pmc, from, to, walking.Effects);
            if (detour && (longWay == null || !trouble))
            {
                throw new ChatException("There's no trouble to go round on that road.", "detour_none");
            }
            var output = Output(sessionId, pmc);
            RoadTrip road;
            RoadEncounter? encounter = null;
            if (taxi)
            {
                var ride = Taxis(from, effects).FirstOrDefault(t => t.To == to);
                if (Rules!.Taxi is not { } rules || ride.To == null)
                {
                    throw new ChatException("No taxi goes there from here.", "taxi_where");
                }

                var price = TaxiPrice(ride.Roads);
                if (!PayTaxi(sessionId, pmc, from == null, price, output))
                {
                    throw new ChatException(from == null ? "You don't have that much money." : "You don't have that much money on you.", "not_enough_money");
                }

                var seed = Seed(scope.ProfileId, scope.Data.Raids.Count, state.RoadsWalked, to);
                road = new RoadTrip
                {
                    From = from,
                    To = to,
                    Seed = seed,
                    Taxi = true,
                    Roads = ride.Roads,
                    Walk = rules.Minutes + rules.MinutesPerRoad * ride.Roads,
                    Quiet = (rules.Texts.Count > 0 ? rules.Texts[new Random(seed).Next(rules.Texts.Count)].Text : "The ride is quiet.")
                        .Replace("{{to}}", to == Home ? "the blocks by the bunker" : Name(to)),
                    Results = [new RoadResultLine { Text = $"Paid {price:N0} roubles." }],
                };
            }
            else
            {
                if (!Destinations(from).Contains(to))
                {
                    throw new ChatException("There's no road there from here.", "road_where");
                }

                (encounter, var random, var seed) = Ahead(scope, pmc, from, to, walking.Effects, longWay != null);
                road = new RoadTrip
                {
                    From = from,
                    To = to,
                    Seed = seed,
                    Forced = ForcedGamble(state.RoadsWalked),
                    Walk = walking.Minutes + (longWay?.Minutes ?? 0),
                    Night = walking.Night?.Id,
                    Detour = longWay != null,

                    // Walking into trouble they saw coming, they may try to slip round it
                    Scouted = longWay == null && trouble && Rules!.Detour != null,
                    Spotted = trouble && !walking.Effects.Scout,
                };
                var withHer = TripState.OnRoad(scope);
                if (longWay?.Told is { Length: > 0 } detourTold)
                {
                    road.Told.Add(road.Spotted && Rules!.Together?.DetourTold is { Length: > 0 } hers ? hers : detourTold);
                }

                if (encounter == null)
                {
                    var quiet = longWay?.Texts is { Count: > 0 } detourTexts ? detourTexts : Rules!.Quiet;
                    road.Quiet = quiet.Count > 0 ? quiet[random.Next(quiet.Count)].Text.Replace("{{to}}", Name(to)) : "The road is quiet.";
                }
                else
                {
                    road.Encounter = encounter.Id;
                    Meet(state, encounter);
                    road.Node = Start(encounter, withHer);
                }
            }

            // Setting out from home is the start of a trip
            if (from == null && state.TripStartedAt == null)
            {
                state.TripStartedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            }

            // Asked along at home, she sets out with them and comes on the next raid away
            if (from == null && state.Road == null)
            {
                foreach (var progress in scope.Data.Runs.Values.Where(p => p.Pending == RunKinds.Along && !p.AlongOut))
                {
                    progress.AlongOut = true;
                    logger.Info("[Companions] She was asked along: she sets out on the road with you.");
                }
            }

            // The walk costs food and water, paid as the player sets out (a BTR ride costs no more than this)
            var health = pmc.Health!;
            health.Energy!.Current = Math.Max(0, (health.Energy.Current ?? 0) - cost.Energy);
            health.Hydration!.Current = Math.Max(0, (health.Hydration.Current ?? 0) - cost.Hydration);

            // And tires them, as they set out: more on foot, more again in the dark with nothing to see by
            var fatigue = Rules!.Fatigue;
            if (!config.DebugPlainRoads)
            {
                state.Fatigue = Math.Min(fatigue.Max, state.Fatigue + (taxi ? fatigue.Taxi : fatigue.Road + (walking.Night?.Fatigue ?? 0) + (longWay?.Fatigue ?? 0)));
            }

            road.SetOutAt = travel.Now(scope);

            state.Road = road;

            // The first node's own outcome happens as the road reaches it (an ambush hurts at once)
            if (encounter != null && road.Node is { } opening && encounter.Nodes.GetValueOrDefault(opening) is { } first)
            {
                var results = new List<RoadResultLine>();
                Apply(sessionId, pmc, road, encounter, first, new Random(SeedFor(road.Seed, opening, -1)), results, output, HurtFactor(scope));
                road.Results = results;
            }

            scope.MarkDataDirty();
            logger.Info($"[Companions] Road: {travel.PlaceName(from)} -> {Name(to)}{(longWay != null ? " (the long way)" : "")}: {(taxi ? "taxi" : encounter?.Id ?? "quiet")}");

            // A post on the very first node opens its trader at once; standing given goes back with the traders
            var traders = travel.SwitchTraders(scope, new MongoId(sessionId)) | encounter?.Trader != null;
            return View(scope, pmc, Changes(sessionId, pmc, output, traders), health: true);
        });

    /// <summary>Takes a choice on the card: pays, gives, rides, turns back, and moves on to the next node.</summary>
    public Task<RoadStateResponse> ChooseAsync(string sessionId, int index, string? place) =>
        store.WithProfileAsync(sessionId, scope =>
        {
            var pmc = Pmc(sessionId);
            var road = scope.Data.Travel?.Road ?? throw new ChatException("You're not on a road.", "no_road");
            var encounter = Encounter(road) ?? throw new ChatException("There's nothing to choose here.", "road_over");
            var node = road.Node is { } at ? encounter.Nodes.GetValueOrDefault(at) : null;
            if (node != null && index == node.Choices.Count && CanSlip(road, encounter) && Rules!.Detour is { } slip)
            {
                return Slip(scope, pmc, road, slip);
            }

            if (node == null || index < 0 || index >= node.Choices.Count || !Offered(scope, pmc, node.Choices[index]))
            {
                throw new ChatException("That isn't one of the choices.", "road_choice");
            }

            var choice = node.Choices[index];
            string? rideTo = null;
            if (choice.Ride > 0)
            {
                rideTo = place?.Trim().ToLowerInvariant();
                if (rideTo == null || !Ride(road.From, choice.Ride).Contains(rideTo))
                {
                    throw new ChatException("The ride doesn't go there.", "road_ride");
                }
            }

            if (choice.Pay > 0 && carry.CarriedRoubles(pmc) < choice.Pay)
            {
                throw new ChatException("You don't have that much money on you.", "not_enough_money");
            }

            if (choice.Take != null && !Has(pmc, choice.Take))
            {
                throw new ChatException(choice.Take.What.Length > 0 ? $"You have no {choice.Take.What} on you." : "You don't have that on you.", "road_take");
            }

            var output = Output(sessionId, pmc);
            var results = new List<RoadResultLine>();
            if (choice.Pay > 0)
            {
                carry.PayCarried(new MongoId(sessionId), pmc, choice.Pay, output);
                results.Add(new RoadResultLine { Text = $"Paid {choice.Pay:N0} roubles." });
            }

            if (choice.Take != null)
            {
                results.Add(new RoadResultLine { Text = Hand(sessionId, pmc, choice.Take, output) });
            }

            var random = new Random(SeedFor(road.Seed, road.Node!, index));
            var health = Apply(sessionId, pmc, road, encounter, choice, random, results, output, HurtFactor(scope));

            if (rideTo != null)
            {
                road.To = rideTo;
                results.Add(new RoadResultLine { Text = $"The ride takes you to {Name(rideTo)}." });
            }

            // A gamble goes on to its next node or, when it fails, to its fail node
            var next = choice.Chance > 0 && !Passes(Better(choice.Chance, encounter.Kind == Trouble ? With(scope)?.GambleBonus : null), random, road) ? choice.Fail : choice.Next;
            road.Node = next is { Length: > 0 } && encounter.Nodes.ContainsKey(next) ? next : null;
            if (road.Node is { } reached)
            {
                health |= Apply(sessionId, pmc, road, encounter, encounter.Nodes[reached], new Random(SeedFor(road.Seed, reached, -1)), results, output, HurtFactor(scope));
            }

            road.Results = results;
            scope.MarkDataDirty();

            // Standing given goes back with the traders
            var traders = travel.SwitchTraders(scope, new MongoId(sessionId)) | encounter.Trader != null;
            return View(scope, pmc, Changes(sessionId, pmc, output, traders), health: health);
        });

    /// <summary>At a post: energy and hydration filled up, paid from what the player carries.</summary>
    public Task<RoadStateResponse> RestAsync(string sessionId) =>
        store.WithProfileAsync(sessionId, scope =>
        {
            var pmc = Pmc(sessionId);
            if (!travel.AtPost(scope) || scope.Data.Travel?.Road is not { } road)
            {
                throw new ChatException("There's nowhere to rest here.", "no_post");
            }

            var price = RestPrice(pmc, Effects(scope, pmc).RestPrice);
            if (price <= 0)
            {
                return View(scope, pmc, notice: "You've eaten and drunk your fill already.");
            }

            var output = Output(sessionId, pmc);
            if (!carry.PayCarried(new MongoId(sessionId), pmc, price, output))
            {
                throw new ChatException("You don't have that much money on you.", "not_enough_money");
            }

            var health = pmc.Health!;
            health.Energy!.Current = health.Energy.Maximum;
            health.Hydration!.Current = health.Hydration.Maximum;
            road.Minutes += 45;
            scope.MarkDataDirty();
            return View(scope, pmc, Changes(sessionId, pmc, output, false), health: true,
                notice: $"You ate, drank and sat a while. Paid {price:N0} roubles.");
        });

    /// <summary>The encounter is over: the player arrives where they set out for (or back where they started).</summary>
    public Task<RoadStateResponse> FinishAsync(string sessionId) =>
        store.WithProfileAsync(sessionId, scope =>
        {
            var pmc = Pmc(sessionId);
            var state = scope.Data.Travel;
            if (state?.Road is not { } road)
            {
                throw new ChatException("You're not on a road.", "no_road");
            }

            var encounter = Encounter(road);
            if (encounter != null && road.Node is { } at && encounter.Nodes.GetValueOrDefault(at) is { } still && still.Choices.Any(c => Offered(scope, pmc, c)))
            {
                throw new ChatException("Something on the road still needs an answer.", "road_busy");
            }

            var dest = road.TurnedBack ? road.From ?? Home : road.To ?? Home;
            var place = dest == Home ? null : dest;
            var fromName = Name(road.From ?? Home);
            var toName = Name(road.To ?? Home);
            var detour = Rules!.Detour;
            var line = road.Taxi ? Rules!.Taxi?.Line ?? "a ride"
                : road.Slipped && detour?.SlipLine is { Length: > 0 } sl ? sl
                : encounter?.Line is { Length: > 0 } l ? l
                : road.Detour && detour?.Line is { Length: > 0 } dl ? dl
                : "a quiet road";
            var camp = road.Camp ? Rules!.Sleep?.Camp : null;
            if (road.Camp)
            {
                line = encounter?.Line is { Length: > 0 } cl ? cl : camp?.Line is { Length: > 0 } ql ? ql : "a quiet night";
            }

            var withHer = TripState.Together(scope, true);
            var told = road.Taxi ? Rules!.Taxi?.Told ?? "{{user}} got a ride from {{from}} to {{to}}."
                : road.Slipped && road.Spotted && Rules!.Together?.SlipTold is { Length: > 0 } ht ? ht
                : road.Slipped && detour?.SlipTold is { Length: > 0 } st ? st
                : withHer && encounter?.ToldWithHer is { Length: > 0 } wt ? wt
                : encounter?.Told is { Length: > 0 } t ? t
                : road.Detour ? "The long way was quiet: {{user}} met nobody on it."
                : road.Camp ? camp?.Told is { Length: > 0 } ct ? ct : "{{user}} slept rough at {{to}}."
                : "The road was quiet: {{user}} walked it without meeting anyone.";
            var night = NightTier(road.Night);
            told = string.Join(" ", new[] { told }.Concat(road.Told).Concat(night?.Told is { Length: > 0 } nt ? [nt] : []));
            if (encounter != null)
            {
                told = Texts(told, road, encounter, sessionId);
            }

            state.Roads.Add(new RoadEvent
            {
                WithHer = withHer ? true : null,
                From = road.From,
                To = road.To,
                Shown = road.Camp ? $"Camped at {toName}: {line}"
                    : $"On the road to {toName}{(road.Detour ? " (the long way)" : "")}: {line}{(road.TurnedBack ? ", and back" : "")}",
                Told = told.Replace("{{from}}", fromName).Replace("{{to}}", toName)
                       + (road.TurnedBack ? $" {{{{user}}}} turned back to {fromName} and never got to {toName}." : ""),
                At = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            });
            state.Road = null;
            state.EndEvening();
            var fatigue = Rules!.Fatigue;
            state.Fatigue = Math.Clamp((road.Camp ? camp?.Fatigue ?? 0 : state.Fatigue) + road.Fatigue, 0, fatigue.Max);
            if (!road.Camp)
            {
                state.RoadsWalked++;
            }

            travel.Moved(scope, place);

            // Home is a homecoming as a raid's is: the trip ends, and what happened on it is for the debrief
            var homecoming = place == null;
            var step = new TravelStep(true, homecoming, state.Legs.ToList(), state.TripStartedAt) { Roads = state.Roads.ToList(), WithHer = withHer };
            if (homecoming)
            {
                state.Legs.Clear();
                state.Roads.Clear();
                state.TripStartedAt = null;
                if (TripState.EndAtHome(scope) > 0)
                {
                    logger.Info("[Companions] Road: home, and she is home with you.");
                }
            }

            if (scope.Find(scope.Data.ActiveCompanionId) is { } companion)
            {
                // A road saved before the walk was kept takes what one took then
                var minutes = road.Walk > 0 ? road.Walk
                    : road.Taxi && Rules!.Taxi is { } taxi ? taxi.Minutes + taxi.MinutesPerRoad * road.Roads : RoadMinutes(road.From, road.To);
                presence.RoadEnded(scope, companion, step, Math.Max(road.Camp ? 60 : Math.Min(LeastMinutes, Math.Max(1, minutes / 2)), minutes + road.Minutes),
                    road.TurnedBack ? $"the road to {toName}" : fromName);
            }

            scope.MarkDataDirty();
            logger.Info($"[Companions] Road: {(road.Camp ? "woke at" : "arrived at")} {Name(dest)}{(road.TurnedBack ? " (turned back)" : "")}");
            var output = Output(sessionId, pmc);
            var traders = travel.SwitchTraders(scope, new MongoId(sessionId));
            var now = travel.Now(scope);
            return View(scope, pmc, Changes(sessionId, pmc, output, traders),
                arrived: road.Camp ? null : Place(dest) with { Home = homecoming },
                departedAt: road.SetOutAt, arrivedAt: now,
                slept: road.Camp ? (int)(now - (road.SetOutAt ?? now)) : road.Slept,
                nightLine: road.Camp ? null : night?.Line);
        });

    /// <summary>
    /// Sleeps: a rough camp where the player is (a card of its own, like a road, that may bring a visitor in
    /// the night), a bed at the trader's on this map, or a bed at the post the road has stopped at. Sleep
    /// takes the tiredness away whatever the hour, and her clock moves by the night.
    /// </summary>
    public Task<RoadStateResponse> SleepAsync(string sessionId, string kind, string? watch = null, string? meal = null) =>
        store.WithProfileAsync(sessionId, scope =>
        {
            var pmc = Pmc(sessionId);
            var state = scope.Data.Travel ??= new TravelState();
            var money = (long)carry.CarriedRoubles(pmc);
            var effects = Effects(scope, pmc);
            var option = Sleeps(scope, pmc, state, money, effects).FirstOrDefault(o => o.Kind == kind.Trim().ToLowerInvariant())
                         ?? throw new ChatException(state.At == null && state.Road == null
                             ? "You're home: your own bed is in the bunker."
                             : "There's nowhere to sleep like that here.", "no_sleep");
            if (!option.Open)
            {
                throw new ChatException(option.Reason ?? "You can't sleep here now.", "no_sleep");
            }

            var rules = Rules!.Sleep!;
            var output = Output(sessionId, pmc);
            var now = travel.Now(scope);
            switch (option.Kind)
            {
                case "camp":
                {
                    var camp = rules.Camp!;
                    var seed = Seed(scope.ProfileId, scope.Data.Raids.Count, state.RoadsWalked, $"camp@{state.At}@{now}");
                    var random = new Random(seed);

                    // The evening first (it can still refuse, before anything changes): a fire, a drink, her watch
                    var evening = camps.Evening(scope, new MongoId(sessionId), pmc, watch, meal, output);

                    // With her on watch nothing gets near the camp
                    var encounter = evening.HerWatch ? null : RollCamp(scope, random, state.At!, pmc);
                    var road = new RoadTrip
                    {
                        From = state.At,
                        To = state.At,
                        Seed = seed,
                        Camp = true,
                        Walk = camp.Minutes,
                        SetOutAt = now,
                        Forced = encounter == null ? null : ForcedCampGamble(encounter.Id),
                        Encounter = encounter?.Id,
                        Node = encounter == null ? null : Start(encounter, TripState.Together(scope, true)),
                        Quiet = encounter != null ? null
                            : TripState.Together(scope, true) && camps.Rules?.Lines.MorningWithHer is { Count: > 0 } withHer
                                ? withHer[random.Next(withHer.Count)].Replace("{{to}}", Name(state.At!))
                            : camp.Texts.Count > 0 ? camp.Texts[random.Next(camp.Texts.Count)].Text.Replace("{{to}}", Name(state.At!))
                            : "The night is quiet.",
                    };
                    state.Road = road;
                    Meet(state, encounter);

                    // The evening, then the night's cost in food and water (a meal pays it and more), then
                    // whatever the first node does (a dog at the tent flap), then what the night earned
                    evening.Watched(encounter?.Watch == true);
                    var results = new List<RoadResultLine>(evening.Lines);
                    road.Told.AddRange(evening.Told);
                    var health = false;
                    var nightBars = evening.Meal && camps.Rules?.Meal is { } eaten ? eaten.Bars : camp.Bars;
                    if (nightBars != null && Bars(pmc, nightBars) is { } bars)
                    {
                        results.Add(bars);
                        health = true;
                    }

                    if (encounter != null && road.Node is { } opening && encounter.Nodes.GetValueOrDefault(opening) is { } first)
                    {
                        health |= Apply(sessionId, pmc, road, encounter, first, new Random(SeedFor(road.Seed, opening, -1)), results, output, HurtFactor(scope));
                    }

                    results.AddRange(camps.Morning(state));
                    road.Results = results;
                    scope.MarkDataDirty();
                    logger.Info($"[Companions] Road: camp at {Name(state.At!)}: {encounter?.Id ?? "quiet"}");
                    var traders = travel.SwitchTraders(scope, new MongoId(sessionId));
                    return View(scope, pmc, Changes(sessionId, pmc, output, traders), health: true);
                }

                case "trader":
                {
                    var bed = rules.Trader!;
                    if (option.Price > 0 && !carry.PayCarried(new MongoId(sessionId), pmc, option.Price, output))
                    {
                        throw new ChatException("You don't have that much money on you.", "not_enough_money");
                    }

                    var trader = TraderAt(state.At);
                    var name = TraderName(trader, sessionId);
                    var health = bed.Bars != null && Bars(pmc, bed.Bars) != null;
                    state.Fatigue = Math.Clamp(bed.Fatigue, 0, Rules.Fatigue.Max);
                    state.Roads.Add(new RoadEvent
                    {
                        From = state.At,
                        To = state.At,
                        Shown = $"Slept at {name}'s on {Name(state.At!)}",
                        Told = (bed.Told is { Length: > 0 } t ? t : "{{user}} paid {{trader}} for a bed on {{to}} and slept the night.")
                            .Replace("{{trader}}", name).Replace("{{to}}", Name(state.At!)),
                        At = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                    });
                    if (scope.Find(scope.Data.ActiveCompanionId) is { } companion)
                    {
                        presence.RoadEnded(scope, companion, new TravelStep(true, false, state.Legs.ToList(), state.TripStartedAt), bed.Minutes, Name(state.At!));
                    }

                    scope.MarkDataDirty();
                    var woke = travel.Now(scope);
                    logger.Info($"[Companions] Road: slept at {name}'s on {Name(state.At!)}");
                    return View(scope, pmc, Changes(sessionId, pmc, output, false), health: health,
                        notice: $"You slept at {name}'s.{(option.Price > 0 ? $" Paid {option.Price:N0} roubles." : "")} It's {StoryClock.Time(woke)}.",
                        departedAt: now, arrivedAt: woke, slept: (int)(woke - now));
                }

                default:
                {
                    // At a post, mid-road: a meal and a bed, and the night goes on the road's time
                    var road = state.Road!;
                    var bed = rules.Post!;
                    if (option.Price > 0 && !carry.PayCarried(new MongoId(sessionId), pmc, option.Price, output))
                    {
                        throw new ChatException("You don't have that much money on you.", "not_enough_money");
                    }

                    var bars = pmc.Health!;
                    bars.Energy!.Current = bars.Energy.Maximum;
                    bars.Hydration!.Current = bars.Hydration.Maximum;
                    state.Fatigue = Math.Clamp(bed.Fatigue, 0, Rules.Fatigue.Max);
                    road.Minutes += bed.Minutes;
                    road.Slept += bed.Minutes;
                    if (bed.Told is { Length: > 0 } told)
                    {
                        road.Told.Add(told);
                    }

                    scope.MarkDataDirty();
                    return View(scope, pmc, Changes(sessionId, pmc, output, false), health: true,
                        notice: $"You ate, drank and slept {bed.Minutes / 60.0:0.#} hours at the post.{(option.Price > 0 ? $" Paid {option.Price:N0} roubles." : "")}");
                }
            }
        });

    /// <summary>Pitches the player's camp where they are, or strikes it ("pitch", "strike"). Answers with the page.</summary>
    public Task<RoadStateResponse> CampAsync(string sessionId, string action) =>
        store.WithProfileAsync(sessionId, scope =>
        {
            var pmc = Pmc(sessionId);
            var place = Name(scope.Data.Travel?.At ?? Home);
            string? notice;
            if (action == "pitch")
            {
                camps.Pitch(scope, pmc);
                notice = (camps.Rules?.Lines.Pitched is { Length: > 0 } p ? p : "You pitch camp at {{to}}.").Replace("{{to}}", place);
            }
            else
            {
                camps.Strike(scope, pmc);
                notice = (camps.Rules?.Lines.Struck is { Length: > 0 } t ? t : "You strike camp at {{to}}.").Replace("{{to}}", place);
            }

            return View(scope, pmc, notice: notice);
        });

    /// <summary>Shares a drink or cigarettes with her by the fire: it is used up now and she answers. Answers with the page.</summary>
    public Task<RoadStateResponse> ShareAsync(string sessionId, string item) =>
        store.WithProfileAsync(sessionId, scope =>
        {
            var pmc = Pmc(sessionId);
            var output = Output(sessionId, pmc);
            camps.Share(scope, new MongoId(sessionId), pmc, item, output);
            return View(scope, pmc, Changes(sessionId, pmc, output, false));
        });

    // ---------- time, tiredness and the night ----------

    /// <summary>Every item the night rules count as a light or night vision, the mods' among them (for the tools).</summary>
    public NightGearListResponse NightGearList() =>
        new() { Items = Rules?.Night is { } night ? nightGear.List(night) : [] };

    /// <summary>
    /// A walk set out on now: how long it takes (longer when tired, and by the night gear when its middle
    /// falls in the night), the night tier when it is a night road, and the perks' effects with tiredness
    /// and the night worked in. Setting out and scouting both use it, so a scouted road is the road walked.
    /// </summary>
    private (int Minutes, RoadNightTier? Night, RoadEffects Effects) Walking(CompanionStore.ProfileScope scope, PmcData? pmc, RoadEffects effects,
        string? from, string to)
    {
        var rules = Rules!;
        var length = RoadMinutes(from, to);
        if (config.DebugPlainRoads)
        {
            return (length, null, effects);
        }

        var fatigue = rules.Fatigue;
        var tired = (scope.Data.Travel?.Fatigue ?? 0) >= fatigue.Tired;
        var minutes = length * (tired ? fatigue.TiredMinutes : 1);
        var weights = new Dictionary<string, double>(effects.KindWeight);
        if (tired)
        {
            Multiply(weights, fatigue.TiredKindWeight);
        }

        RoadNightTier? night = null;
        var quiet = effects.Quiet;
        if (rules.Night is { } rulesNight && travel.IsNight(travel.Now(scope) + (long)(minutes / 2)))
        {
            night = nightGear.Best(pmc, rulesNight);
            if (night != null)
            {
                minutes *= night.Minutes;
                Multiply(weights, night.KindWeight);
                quiet += night.Quiet;
            }
        }

        return ((int)Math.Round(minutes), night, effects with { KindWeight = weights, Quiet = quiet });
    }

    /// <summary>How long the road between two places takes by day, not tired: its own length or the usual one.</summary>
    private int RoadMinutes(string? from, string? to)
    {
        var rules = Rules!;
        var (a, b) = (Key(from), Key(to));
        return rules.RoadMinutes.Concat(rules.Roads).FirstOrDefault(r => r.Minutes > 0 && Joins(r, a, b))?.Minutes ?? rules.WalkMinutes;
    }

    private static void Multiply(Dictionary<string, double> weights, Dictionary<string, double> by)
    {
        foreach (var (kind, factor) in by)
        {
            weights[kind] = weights.GetValueOrDefault(kind, 1) * factor;
        }
    }

    private RoadNightTier? NightTier(string? id) =>
        id == null ? null : Rules?.Night?.Tiers.FirstOrDefault(t => t.Id == id);

    /// <summary>The trader travel.json puts on this place; null at home or where there is none.</summary>
    private string? TraderAt(string? place) =>
        place == null ? null : travel.Rules?.Traders.FirstOrDefault(t => string.Equals(t.Value, place, StringComparison.OrdinalIgnoreCase)).Key;

    /// <summary>
    /// The ways to sleep from here. Away and off the road: a camp, and a bed at the trader's on this map
    /// (priced by loyalty; not before the trader knows the player). At a post on a road: its bed. Home: none.
    /// </summary>
    private List<RoadSleepView> Sleeps(CompanionStore.ProfileScope scope, PmcData? pmc, TravelState state, long money, RoadEffects effects)
    {
        if (!travel.RoadOn || Rules?.Sleep is not { } rules)
        {
            return [];
        }

        var list = new List<RoadSleepView>();
        if (state.Road == null && state.At != null)
        {
            if (rules.Camp is { } camp)
            {
                list.Add(new RoadSleepView { Kind = "camp", Label = "Make camp", Hours = camp.Minutes / 60.0, Fatigue = camp.Fatigue, Open = true });
            }

            if (rules.Trader is { } bed && TraderAt(state.At) is { } trader)
            {
                var name = TraderName(trader, scope.ProfileId);
                var info = pmc?.TradersInfo?.GetValueOrDefault(new MongoId(trader));
                var known = TravelService.Met(pmc, trader) && info?.Disabled != true;
                var level = Math.Max(1, info?.LoyaltyLevel ?? 1);
                var price = bed.PriceByLoyalty.Count > 0 ? bed.PriceByLoyalty[Math.Min(level, bed.PriceByLoyalty.Count) - 1] : bed.Price;
                list.Add(new RoadSleepView
                {
                    Kind = "trader",
                    Label = $"A bed at {name}'s",
                    Price = price,
                    Hours = bed.Minutes / 60.0,
                    Fatigue = bed.Fatigue,
                    Open = known && money >= price,
                    Reason = !known ? $"You haven't met {name} yet." : money < price ? "You don't have that much money on you." : null,
                });
            }
        }
        else if (state.Road is { Camp: false } && travel.AtPost(scope) && rules.Post is { } post)
        {
            var price = post.Price + RestPrice(pmc, effects.RestPrice);
            list.Add(new RoadSleepView
            {
                Kind = "post",
                Label = "Sleep here",
                Price = price,
                Hours = post.Minutes / 60.0,
                Fatigue = post.Fatigue,
                Open = money >= price,
                Reason = money < price ? "You don't have that much money on you." : null,
            });
        }

        return list;
    }

    /// <summary>
    /// What the night in a camp brings: null for a quiet one, else a camp encounter (they are never rolled
    /// on a road). debugRoadEncounter decides it: the first camp encounter it names, or "camp-quiet".
    /// </summary>
    private RoadEncounter? RollCamp(CompanionStore.ProfileScope scope, Random random, string at, PmcData? pmc)
    {
        var rules = Rules!;
        foreach (var entry in config.DebugRoadEncounter.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var debug = entry.Split(':')[0];
            if (debug.Equals("camp-quiet", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (rules.Encounters.FirstOrDefault(e => e.Camp && e.Id.Equals(debug, StringComparison.OrdinalIgnoreCase)) is { } camp)
            {
                return camp;
            }
        }

        if (random.NextDouble() < (rules.Sleep?.Camp?.QuietChance ?? 1))
        {
            return null;
        }

        var level = pmc?.Info?.Level ?? 1;
        var open = rules.Encounters.Where(e => e.Camp && e.Nodes.ContainsKey(e.Start) && level >= e.MinLevel && e.Weight > 0
                                               && !HadOnce(scope, e)
                                               && (e.From.Count == 0 || e.From.Contains(at, StringComparer.OrdinalIgnoreCase))
                                               && (e.Needs == null || perks.Holds(scope, pmc, e.Needs))).ToList();
        var roll = random.NextDouble() * open.Sum(e => e.Weight);
        foreach (var encounter in open)
        {
            roll -= encounter.Weight;
            if (roll < 0)
            {
                return encounter;
            }
        }

        return open.LastOrDefault();
    }

    // ---------- the rules ----------

    private (string Text, string Code)? Refusal(CompanionStore.ProfileScope scope, TravelState state, PmcData? pmc, RoadCost cost, bool taxi = false) =>
        !travel.RoadOn ? ("The road is switched off.", "road_off")
        : state.Road != null ? ("You're already on the road.", "on_road")
        : !taxi && state.Fatigue >= Rules!.Fatigue.Exhausted ? (TooTired(scope, state), "too_tired")
        : Hunger(pmc, cost) is { } hungry ? (hungry, "too_hungry")
        : null;

    /// <summary>Why an exhausted player can't walk on, and where they can sleep: at home in their own bed, away anywhere.</summary>
    private string TooTired(CompanionStore.ProfileScope scope, TravelState state)
    {
        if (state.At != null)
        {
            return "You're dead on your feet. Make camp or find a bed before you walk on.";
        }

        var name = (scope.Find(scope.Data.ActiveCompanionId)?.Name ?? "").Trim().Split(' ').FirstOrDefault(n => n.Length > 0);
        return $"You're dead on your feet. Sleep first: \"The next morning\" in {(name == null ? "her" : name + "'s")} chat.";
    }

    /// <summary>Why the player can't walk a road for want of food or water; null when they can.</summary>
    private static string? Hunger(PmcData? pmc, RoadCost cost)
    {
        if (pmc?.Health is not { } health)
        {
            return null;
        }

        var hungry = (health.Energy?.Current ?? 0) < cost.Energy;
        var thirsty = (health.Hydration?.Current ?? 0) < cost.Hydration;
        return hungry && thirsty ? "You're too hungry and thirsty to walk on. Eat and drink first."
            : hungry ? "You're too hungry to walk on. Eat first."
            : thirsty ? "You're too thirsty to walk on. Drink first."
            : null;
    }

    /// <summary>A place key, or "home" for any home place.</summary>
    private string Key(string? place) => place == null || travel.IsHomePlace(place) ? Home : place;

    private string Name(string key) => key == Home ? "home" : travel.PlaceName(key);

    /// <summary>Places a road can reach: not the Lab or the Labyrinth (out of those is somewhere else).</summary>
    private bool Walkable(string place) => travel.Rules?.ExtractTo.ContainsKey(place) != true;

    /// <summary>
    /// The places that border this one ("home" standing for every home place): the game's transits both
    /// ways, and road.json's roads of their own.
    /// </summary>
    private List<string> Around(string key)
    {
        var rules = travel.Rules!;
        IEnumerable<string> sources = key == Home ? rules.Home : [key];
        var roads = (Rules?.Roads ?? []).Where(r => r.Between.Count == 2)
            .SelectMany(r => new[] { (Key(r.Between[0]), Key(r.Between[1])), (Key(r.Between[1]), Key(r.Between[0])) })
            .Where(r => r.Item1 == key)
            .Select(r => r.Item2);
        return sources.SelectMany(p => rules.Neighbours.GetValueOrDefault(p) ?? [])
            .Concat(roads)
            .Where(Walkable)
            .Select(Key)
            .Where(k => k != key)
            .Distinct()
            .ToList();
    }

    /// <summary>Whether a road of road.json joins two places (keys, "home" for every home place), either way.</summary>
    private bool Joins(RoadLength road, string a, string b) =>
        road.Between.Count == 2
        && (Key(road.Between[0]) == a && Key(road.Between[1]) == b || Key(road.Between[0]) == b && Key(road.Between[1]) == a);

    /// <summary>Where a road goes from here: the bordering places, home among them when it borders.</summary>
    public List<string> Destinations(string? from) => Around(Key(from));

    /// <summary>
    /// Where a taxi goes from here, with the roads it covers: from home every place the road reaches (with
    /// "out"), from anywhere else only home (with "home").
    /// </summary>
    private List<(string To, int Roads)> Taxis(string? from, RoadEffects effects)
    {
        if (Rules?.Taxi == null)
        {
            return [];
        }

        var start = Key(from);
        var away = Distances(start);
        return start == Home
            ? effects.TaxiOut ? away.Select(d => (d.Key, d.Value)).ToList() : []
            : effects.TaxiHome && away.TryGetValue(Home, out var home) ? [(Home, home)] : [];
    }

    /// <summary>Every place the road reaches from here, with how many roads away it is (nearest first).</summary>
    private Dictionary<string, int> Distances(string start)
    {
        var roads = new Dictionary<string, int> { [start] = 0 };
        var edge = new List<string> { start };
        for (var step = 1; edge.Count > 0; step++)
        {
            edge = edge.SelectMany(Around).Where(p => roads.TryAdd(p, step)).ToList();
        }

        roads.Remove(start);
        return roads;
    }

    private int TaxiPrice(int roads) => Rules?.Taxi is { } taxi ? taxi.Price + taxi.PricePerRoad * roads : 0;

    /// <summary>
    /// The fare: from home out of the stash as a trader takes it (stash first, then what is carried), away
    /// only from what the player carries. False, with nothing taken, when there isn't enough.
    /// </summary>
    private bool PayTaxi(string sessionId, PmcData pmc, bool home, int price, ItemEventRouterResponse output)
    {
        if (!home)
        {
            return carry.PayCarried(new MongoId(sessionId), pmc, price, output);
        }

        if (AllRoubles(pmc) < price)
        {
            return false;
        }

        payment.AddPaymentToOutput(pmc, Money.ROUBLES, price, new MongoId(sessionId), output);
        return output.Warnings is not { Count: > 0 };
    }

    /// <summary>Every rouble the player has: the stash's and what they carry.</summary>
    private static double AllRoubles(PmcData pmc) =>
        (pmc.Inventory?.Items ?? []).Where(i => i.Template == Money.ROUBLES).Sum(i => i.Upd?.StackObjectsCount ?? 1);

    /// <summary>Where a ride of up to <paramref name="roads"/> roads can take the player from here.</summary>
    private List<string> Ride(string? from, int roads)
    {
        var start = Key(from);
        var seen = new HashSet<string> { start };
        var edge = new List<string> { start };
        for (var i = 0; i < roads; i++)
        {
            edge = edge.SelectMany(Around).Where(seen.Add).ToList();
        }

        seen.Remove(start);
        return seen.ToList();
    }

    /// <summary>
    /// What is on the road to <paramref name="to"/> if the player sets out now: the same answer for setting
    /// out and for scouting, since both roll from the same seed (the save, its raids and roads, the place).
    /// </summary>
    /// The long way round (<paramref name="detour"/>) rolls from a seed of its own with no trouble on it.
    private (RoadEncounter? Encounter, Random Random, int Seed) Ahead(CompanionStore.ProfileScope scope, PmcData? pmc,
        string? from, string to, RoadEffects effects, bool detour = false)
    {
        var walked = scope.Data.Travel?.RoadsWalked ?? 0;
        var seed = Seed(scope.ProfileId, scope.Data.Raids.Count, walked, detour ? $"{to}~long" : to);
        var random = new Random(seed);
        return (Roll(scope, random, from, to, pmc, walked, detour ? NoTrouble(effects) : effects), random, seed);
    }

    /// <summary>The effects with trouble weighed at nothing: the long way round.</summary>
    private static RoadEffects NoTrouble(RoadEffects effects) =>
        effects with { KindWeight = new Dictionary<string, double>(effects.KindWeight) { [Trouble] = 0 } };

    /// <summary>Whether scouting (or she, without it) sees trouble on this road, so the long way round and slipping round it are open.</summary>
    private bool TroubleAhead(CompanionStore.ProfileScope scope, PmcData? pmc, string? from, string to, RoadEffects effects) =>
        (effects.Scout || Spots(scope, to)) && Ahead(scope, pmc, from, to, effects).Encounter?.Kind == Trouble;

    private static RoadCost Plus(RoadCost a, RoadCost b) => new() { Energy = a.Energy + b.Energy, Hydration = a.Hydration + b.Hydration };

    /// <summary>Slipping round scouted trouble: once, and only before the player has made any choice in it.</summary>
    private static bool CanSlip(RoadTrip road, RoadEncounter encounter) =>
        road.Scouted && !road.SlipTried && (road.Node == encounter.Start || road.Node != null && road.Node == encounter.StartWithHer);

    /// <summary>
    /// The player tries the way round they saw coming. It comes off: the trouble is behind them, nothing lost.
    /// It doesn't: they are in it after all, with its own choices left.
    /// </summary>
    private RoadStateResponse Slip(CompanionStore.ProfileScope scope, PmcData pmc, RoadTrip road, RoadDetour slip)
    {
        road.SlipTried = true;
        var passed = Passes(Better(slip.SlipChance, With(scope)?.SlipBonus), new Random(SeedFor(road.Seed, "slip", 0)), road);
        if (passed)
        {
            road.Slipped = true;
            road.Node = null;
        }

        road.Results = [new RoadResultLine { Text = !passed ? slip.SpottedResult : road.Spotted && Rules!.Together?.SlipResult is { Length: > 0 } hers ? hers : slip.SlipResult, Bad = !passed }];
        scope.MarkDataDirty();
        return View(scope, pmc);
    }

    // ---------- with her ----------

    /// <summary>The perks' effects, with her share of the food and water when she walks with the player.</summary>
    private RoadEffects Effects(CompanionStore.ProfileScope scope, PmcData? pmc)
    {
        var effects = perks.Effects(scope, pmc);
        return With(scope) is { } with ? effects with { Cost = Plus(effects.Cost, with.Cost) } : effects;
    }

    /// <summary>The rules for a road with her on it; null when she isn't (or road.json has none).</summary>
    private RoadTogether? With(CompanionStore.ProfileScope scope) => TripState.OnRoad(scope) ? Rules?.Together : null;

    private double HurtFactor(CompanionStore.ProfileScope scope) => With(scope)?.Hurt ?? 1;

    /// <summary>A chance with her help on it: never a certainty.</summary>
    private static double Better(double chance, double? bonus) => bonus is { } by ? Math.Max(chance, Math.Min(0.95, chance + by)) : chance;

    /// <summary>Whether she sees the trouble on this road (the caller knows there is some). The same answer however often it is asked.</summary>
    private bool Spots(CompanionStore.ProfileScope scope, string to) =>
        With(scope) is { } with
        && (config.DebugRoadPerks.Split(',', StringSplitOptions.TrimEntries).Contains("spotting", StringComparer.OrdinalIgnoreCase)
            || new Random(SpotSeed(scope, to)).NextDouble() < with.SpotChance);

    private static int SpotSeed(CompanionStore.ProfileScope scope, string to) =>
        Seed(scope.ProfileId, scope.Data.Raids.Count, scope.Data.Travel?.RoadsWalked ?? 0, $"{to}~spot");

    /// <summary>The node an encounter opens on: people who know her have one of their own for when she is there.</summary>
    private static string Start(RoadEncounter encounter, bool withHer) =>
        withHer && encounter.StartWithHer is { Length: > 0 } hers && encounter.Nodes.ContainsKey(hers) ? hers : encounter.Start;

    /// <summary>Whether a choice is on the card at all: some are only there with her, or once the story has got somewhere.</summary>
    private bool Offered(CompanionStore.ProfileScope scope, PmcData? pmc, RoadChoice choice) =>
        choice.Needs == null || perks.Holds(scope, pmc, choice.Needs);

    /// <summary>
    /// Her line for her stage, picked by the seed: on a card's node from the highest stage at or below hers, from
    /// a pool (quiet roads, warnings) out of all of those. Null when there is none.
    /// </summary>
    private static string? HerLine(CompanionStore.ProfileScope scope, List<RoadHerLine> lines, int seed, bool pool = false)
    {
        var stage = scope.Find(scope.Data.ActiveCompanionId)?.StoryStage ?? 0;
        var fit = lines.Where(l => l.Stage <= stage).ToList();
        if (fit.Count == 0)
        {
            return null;
        }

        if (!pool)
        {
            var top = fit.Max(l => l.Stage);
            fit = fit.Where(l => l.Stage == top).ToList();
        }

        return fit[new Random(seed).Next(fit.Count)].Text;
    }

    /// <summary>The name for the button when she has a scene about the place they are at; null when she hasn't.</summary>
    private string? HerScene(CompanionStore.ProfileScope scope, PmcData? pmc)
    {
        if (!TripState.Together(scope, travel.Enabled) || scope.Data.Travel is not { Road: null, At: not null }
            || scope.Data.Companions.FirstOrDefault(c => c.BuiltIn != null && TripState.Together(scope, true, c.BuiltIn)) is not { } companion
            || presence.IsResting(scope, companion))
        {
            return null;
        }

        return scenes.Waiting(scope, companion, scope.Chat(companion.Id), Quests(pmc), together: true) != null
            ? companion.Name.Split(' ')[0]
            : null;
    }

    private static Dictionary<string, QuestStatusEnum> Quests(PmcData? pmc)
    {
        var states = new Dictionary<string, QuestStatusEnum>();
        foreach (var quest in pmc?.Quests ?? [])
        {
            states[quest.QId.ToString()] = quest.Status;
        }

        return states;
    }

    /// <summary>What happens on this road: null for a quiet one.</summary>
    private RoadEncounter? Roll(CompanionStore.ProfileScope scope, Random random, string? from, string to, PmcData? pmc, int walked, RoadEffects effects)
    {
        var rules = Rules!;
        var forced = config.DebugRoadEncounter.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (forced.Length > 0)
        {
            // A camp encounter named there is for camps (below): the road is quiet
            var debug = forced[walked % forced.Length].Split(':')[0];
            // One of a kind weighed at nothing (trouble, on the long way round) leaves the road quiet
            var named = debug.Equals("quiet", StringComparison.OrdinalIgnoreCase) ? null
                : rules.Encounters.FirstOrDefault(e => !e.Camp && e.Id.Equals(debug, StringComparison.OrdinalIgnoreCase));
            return named != null && effects.Weight(named.Kind) > 0 ? named : null;
        }

        if (random.NextDouble() < rules.QuietChance + effects.Quiet)
        {
            return null;
        }

        var level = pmc?.Info?.Level ?? 1;
        var fromKey = Key(from);
        var open = rules.Encounters.Where(e => !e.Camp && e.Nodes.ContainsKey(e.Start)
                                               && level >= e.MinLevel
                                               && !HadOnce(scope, e)
                                               && (e.From.Count == 0 || e.From.Contains(fromKey, StringComparer.OrdinalIgnoreCase))
                                               && (e.To.Count == 0 || e.To.Contains(to, StringComparer.OrdinalIgnoreCase))
                                               && (e.Trader == null || TraderOf(e, from, to) is { } runs && TravelService.Met(pmc, runs))
                                               && (e.Needs == null || perks.Holds(scope, pmc, e.Needs))
                                               && e.Weight * effects.Weight(e.Kind) > 0).ToList();
        var total = open.Sum(e => e.Weight * effects.Weight(e.Kind));
        var roll = random.NextDouble() * total;
        foreach (var encounter in open)
        {
            roll -= encounter.Weight * effects.Weight(encounter.Kind);
            if (roll < 0)
            {
                return encounter;
            }
        }

        return open.LastOrDefault();
    }

    /// <summary>A once-only encounter this save has already had.</summary>
    private static bool HadOnce(CompanionStore.ProfileScope scope, RoadEncounter encounter) =>
        encounter.Once && scope.Data.Travel?.Met.Contains(encounter.Id) == true;

    private static void Meet(TravelState state, RoadEncounter? encounter)
    {
        if (encounter is { Once: true } && !state.Met.Contains(encounter.Id))
        {
            state.Met.Add(encounter.Id);
        }
    }

    private RoadEncounter? Encounter(RoadTrip road) =>
        road.Encounter is { } id ? Rules?.Encounters.FirstOrDefault(e => e.Id == id) : null;

    /// <summary>
    /// A seed that stays the same for the same save, raid count, roads walked and road (not
    /// string.GetHashCode, which changes per run), so a scouted road is the road walked.
    /// </summary>
    private static int Seed(string profileId, int raids, int walked, string to)
    {
        unchecked
        {
            var hash = 2166136261u;
            foreach (var c in $"{profileId}:{raids}:{walked}:{to}")
            {
                hash = (hash ^ c) * 16777619u;
            }

            return (int)(hash & 0x7fffffff);
        }
    }

    /// <summary>The seed for the rolls of one node or choice on this road: the same however often it is asked.</summary>
    private static int SeedFor(int seed, string node, int index)
    {
        unchecked
        {
            var hash = (uint)seed * 16777619u ^ (uint)(index + 2) * 2654435761u;
            foreach (var c in node)
            {
                hash = (hash ^ c) * 16777619u;
            }

            return (int)(hash & 0x7fffffff);
        }
    }

    /// <summary>Whether a gamble comes off; a road forced by debugRoadEncounter "id:pass" or "id:fail" decides it for tests.</summary>
    private static bool Passes(double chance, Random random, RoadTrip road) => road.Forced switch
    {
        "pass" => true,
        "fail" => false,
        _ => random.NextDouble() < chance,
    };

    /// <summary>The "pass" or "fail" after the encounter forced for this road by debugRoadEncounter; null when none.</summary>
    private string? ForcedGamble(int walked)
    {
        var forced = config.DebugRoadEncounter.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var parts = forced.Length > 0 ? forced[walked % forced.Length].Split(':') : [];
        return parts.Length > 1 ? parts[1].Trim().ToLowerInvariant() : null;
    }

    /// <summary>The "pass" or "fail" after a camp encounter named in debugRoadEncounter; null when none.</summary>
    private string? ForcedCampGamble(string id) =>
        config.DebugRoadEncounter.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(e => e.Split(':'))
            .FirstOrDefault(p => p.Length > 1 && p[0].Equals(id, StringComparison.OrdinalIgnoreCase))?[1].Trim().ToLowerInvariant();

    // ---------- the trader met ----------

    /// <summary>
    /// The trader an encounter is about: the one who lives where the road goes ("to") or comes from
    /// ("from"), or one named by id. Null when there is none (home has no trader on the road).
    /// </summary>
    private string? TraderOf(RoadEncounter encounter, string? from, string? to)
    {
        var which = encounter.Trader?.Trim();
        if (string.IsNullOrEmpty(which))
        {
            return null;
        }

        if (!which.Equals("to", StringComparison.OrdinalIgnoreCase) && !which.Equals("from", StringComparison.OrdinalIgnoreCase))
        {
            return which;
        }

        var place = Key(which.Equals("to", StringComparison.OrdinalIgnoreCase) ? to : from);
        return place == Home ? null : travel.Rules?.Traders.FirstOrDefault(t => t.Value == place).Key;
    }

    private string TraderName(string? trader, string sessionId) =>
        travel.TraderName(trader) ?? "a trader";

    /// <summary>An encounter's text with {{to}}, {{from}} and {{trader}} filled in.</summary>
    private string Texts(string text, RoadTrip road, RoadEncounter encounter, string sessionId) =>
        text.Replace("{{to}}", Name(road.To ?? Home))
            .Replace("{{from}}", Name(road.From ?? Home))
            .Replace("{{trader}}", TraderName(TraderOf(encounter, road.From, road.To), sessionId));

    // ---------- what happens to the player ----------

    /// <summary>
    /// What a choice or node does: gifts, time, turning back, a wound, a robbery, food and water, a patch-up,
    /// standing, and what she'll be told. The lines for the card go into <paramref name="results"/>. True when
    /// the player's health changed (the client then sets its own to the server's).
    /// </summary>
    private bool Apply(string sessionId, PmcData pmc, RoadTrip road, RoadEncounter encounter, RoadOutcome outcome, Random random,
        List<RoadResultLine> results, ItemEventRouterResponse output, double hurtFactor)
    {
        var health = false;
        if (outcome.Give != null)
        {
            results.AddRange(Give(sessionId, pmc, outcome.Give, random, output).Select(line => new RoadResultLine { Text = line }));
        }

        road.Minutes += outcome.Time;
        road.TurnedBack |= outcome.TurnBack;
        if (outcome.Rob != null)
        {
            results.Add(new RoadResultLine { Text = Rob(sessionId, pmc, outcome.Rob, random, output), Bad = true });
        }

        if (outcome.Hurt != null && Hurt(pmc, outcome.Hurt, random, hurtFactor) is { } wound)
        {
            results.Add(new RoadResultLine { Text = wound, Bad = true });
            health = true;
        }

        if (outcome.Heal != null && Heal(pmc, outcome.Heal) is { } patched)
        {
            results.Add(new RoadResultLine { Text = patched });
            health = true;
        }

        if (outcome.Bars != null && Bars(pmc, outcome.Bars) is { } bars)
        {
            results.Add(bars);
            health = true;
        }

        if (outcome.Standing != 0 && TraderOf(encounter, road.From, road.To) is { } trader
            && pmc.TradersInfo?.GetValueOrDefault(new MongoId(trader)) is { } info)
        {
            info.Standing = (info.Standing ?? 0) + outcome.Standing;
            traderHelper.LevelUp(new MongoId(trader), pmc);
            results.Add(new RoadResultLine
            {
                Text = $"{TraderName(trader, sessionId)} will hear of it ({(outcome.Standing > 0 ? "+" : "")}{outcome.Standing:0.00} standing).",
                Bad = outcome.Standing < 0,
            });
        }

        if (outcome.Fatigue != 0)
        {
            road.Fatigue += outcome.Fatigue;
            results.Add(new RoadResultLine { Text = $"Tiredness {(outcome.Fatigue > 0 ? "+" : "")}{outcome.Fatigue:0}.", Bad = outcome.Fatigue > 0 });
        }

        if (outcome.Told.Length > 0)
        {
            road.Told.Add(outcome.Told);
        }

        return health;
    }

    /// <summary>A wound on one body part, never below 1 HP; maybe a broken limb. The line for the card, or null when nothing could be hurt.</summary>
    private static string? Hurt(PmcData pmc, RoadHurt hurt, Random random, double factor)
    {
        var parts = pmc.Health?.BodyParts;
        var pool = (hurt.Parts.Count > 0 ? hurt.Parts : [.. Woundable])
            .Where(p => Woundable.Contains(p) && parts?.GetValueOrDefault(p)?.Health?.Current > 1).ToList();
        if (parts == null || pool.Count == 0)
        {
            return null;
        }

        var name = pool[random.Next(pool.Count)];
        var part = parts[name];
        var damage = hurt.Max > hurt.Damage ? random.Next(hurt.Damage, hurt.Max + 1) : hurt.Damage;
        damage = Math.Max(1, (int)Math.Round(damage * factor));
        var before = part.Health!.Current ?? 0;
        part.Health.Current = Math.Max(1, before - damage);
        var broken = Breakable.Contains(name) && random.NextDouble() < hurt.Fracture * factor && part.Effects?.ContainsKey(Fracture) != true;
        if (broken)
        {
            part.Effects ??= [];
            part.Effects[Fracture] = new BodyPartEffectProperties { Time = -1 };
        }

        return $"Hurt: {PartName(name)}, {Math.Round(before - part.Health.Current.Value):0} HP.{(broken ? " It's broken." : "")}";
    }

    /// <summary>Someone patches the player up: HP back on every part that isn't destroyed, fractures set. Null when there was nothing to do.</summary>
    private static string? Heal(PmcData pmc, RoadHeal heal)
    {
        var healed = 0.0;
        var set = 0;
        foreach (var part in pmc.Health?.BodyParts?.Values ?? Enumerable.Empty<BodyPartHealth>())
        {
            if (part.Health is { Current: > 0 } health)
            {
                var max = health.Maximum ?? health.Current!.Value;
                var to = heal.Hp > 0 ? Math.Min(max, health.Current!.Value + heal.Hp) : max;
                healed += Math.Max(0, to - health.Current!.Value);
                health.Current = Math.Max(health.Current.Value, to);
            }

            if (heal.Fractures && part.Effects?.Remove(Fracture) == true)
            {
                set++;
                if (part.Effects.Count == 0)
                {
                    part.Effects = null;
                }
            }
        }

        return healed < 1 && set == 0 ? null
            : $"Patched up: {Math.Round(healed):0} HP back{(set > 0 ? $", {(set == 1 ? "a break" : $"{set} breaks")} splinted" : "")}.";
    }

    /// <summary>Energy and hydration given or taken, within 0 and the most the player can have.</summary>
    private static RoadResultLine? Bars(PmcData pmc, RoadBars bars)
    {
        if (pmc.Health is not { Energy: { } energy, Hydration: { } hydration })
        {
            return null;
        }

        static double Change(CurrentMinMax bar, double by)
        {
            var before = bar.Current ?? 0;
            bar.Current = Math.Clamp(before + by, 0, bar.Maximum ?? 100);
            return bar.Current.Value - before;
        }

        var e = Math.Round(Change(energy, bars.Energy));
        var h = Math.Round(Change(hydration, bars.Hydration));
        var parts = new List<string>();
        if (e != 0)
        {
            parts.Add($"energy {(e > 0 ? "+" : "")}{e:0}");
        }

        if (h != 0)
        {
            parts.Add($"hydration {(h > 0 ? "+" : "")}{h:0}");
        }

        if (parts.Count == 0)
        {
            return null;
        }

        var line = string.Join(", ", parts);
        return new RoadResultLine { Text = char.ToUpperInvariant(line[0]) + line[1..] + ".", Bad = e + h < 0 };
    }

    /// <summary>Robbers: a share of the roubles carried, and loose things out of the bags (not the secure container). The line for the card.</summary>
    private string Rob(string sessionId, PmcData pmc, RoadRob rob, Random random, ItemEventRouterResponse output)
    {
        var id = new MongoId(sessionId);
        var taken = new List<string>();
        if (rob.Money > 0)
        {
            var money = (int)Math.Floor(carry.CarriedRoubles(pmc) * rob.Money);
            if (rob.MoneyMax > 0)
            {
                money = Math.Min(money, rob.MoneyMax);
            }

            if (money > 0 && carry.PayCarried(id, pmc, money, output))
            {
                taken.Add($"{money:N0} roubles");
            }
        }

        var loose = carry.LooseCarried(pmc, secure: false);
        for (var i = 0; i < rob.Items && loose.Count > 0; i++)
        {
            var item = loose[random.Next(loose.Count)];
            loose.Remove(item);
            taken.Add(itemHelper.GetItemName(item.Template) ?? "something");
            carry.Remove(id, pmc, item, output);
        }

        return taken.Count == 0 ? "They found nothing worth taking." : $"They took {string.Join(" and ", taken)}.";
    }

    /// <summary>The loose things the player carries that a choice asks for.</summary>
    private List<Item> Wanted(PmcData pmc, RoadTake take) =>
        carry.LooseCarried(pmc).Where(i => take.Tpl.Contains(i.Template.ToString())
                                           || take.Parent is { Length: > 0 } parent && MongoId.IsValidMongoId(parent)
                                           && itemHelper.IsOfBaseclass(i.Template, new MongoId(parent))).ToList();

    /// <summary>The player carries enough of what a choice asks for.</summary>
    private bool Has(PmcData pmc, RoadTake take) =>
        Wanted(pmc, take).Sum(i => i.Upd?.StackObjectsCount ?? 1) >= Math.Max(1, take.Count);

    /// <summary>Hands over what a choice asks for: a stack made smaller, or the items taken. The line for the card.</summary>
    private string Hand(string sessionId, PmcData pmc, RoadTake take, ItemEventRouterResponse output)
    {
        var id = new MongoId(sessionId);
        var left = Math.Max(1, take.Count);
        string? name = null;
        foreach (var item in Wanted(pmc, take))
        {
            if (left <= 0)
            {
                break;
            }

            name ??= itemHelper.GetItemName(item.Template);
            var count = (int)(item.Upd?.StackObjectsCount ?? 1);
            if (count > left)
            {
                item.Upd!.StackObjectsCount = count - left;
                output.ProfileChanges[id].Items!.ChangedItems!.Add(item);
                left = 0;
            }
            else
            {
                left -= count;
                carry.Remove(id, pmc, item, output);
            }
        }

        return $"Gave {(take.Count > 1 ? $"{take.Count} × " : "")}{name ?? take.What}.";
    }

    private static string PartName(string part) => part switch
    {
        "LeftArm" => "left arm",
        "RightArm" => "right arm",
        "LeftLeg" => "left leg",
        "RightLeg" => "right leg",
        "Stomach" => "stomach",
        "Chest" => "chest",
        "Head" => "head",
        _ => part,
    };

    // ---------- gifts ----------

    /// <summary>Puts the gifts on the player, each on its own (one that doesn't fit doesn't stop the rest). Returns the lines for the card.</summary>
    private List<string> Give(string sessionId, PmcData pmc, RoadGive give, Random random, ItemEventRouterResponse output)
    {
        var gifts = give.Pick > 0 ? give.Items.OrderBy(_ => random.Next()).Take(give.Pick).ToList() : give.Items;
        var lines = new List<string>();
        foreach (var gift in gifts)
        {
            var (tpl, count) = gift.Ammo > 0 ? (AmmoFor(pmc), gift.Ammo) : (gift.Tpl, gift.Count);
            if (tpl == null || !MongoId.IsValidMongoId(tpl) || itemHelper.GetItem(new MongoId(tpl)) is not { Key: true, Value: { } template })
            {
                continue;
            }

            var name = itemHelper.GetItemName(template.Id) ?? template.Name ?? "something";
            var groups = new List<List<Item>>();
            var max = template.Properties?.StackMaxSize ?? 1;
            if (max > 1)
            {
                groups.AddRange(itemHelper.SplitStackIntoSeparateItems(new Item { Id = new MongoId(), Template = template.Id, Upd = new Upd { StackObjectsCount = count } }));
            }
            else
            {
                for (var i = 0; i < count; i++)
                {
                    groups.Add([new Item { Id = new MongoId(), Template = template.Id, Upd = new Upd { StackObjectsCount = 1 } }]);
                }
            }

            var what = count > 1 ? $"{count} × {name}" : name;
            lines.Add(carry.GiveCarried(new MongoId(sessionId), pmc, groups, output) ? $"Got {what}."
                : Mailed(sessionId, gift, groups) ? $"No room on you for {what}. It's in your messages."
                : $"No room on you for {what}.");
        }

        return lines;
    }

    /// <summary>A gift that comes only once and didn't fit: sent by her in the game's messenger. False when it isn't one, or the message failed.</summary>
    private bool Mailed(string sessionId, RoadGift gift, List<List<Item>> groups)
    {
        if (gift.Mail.Length == 0 || characters.All.FirstOrDefault(c => c.Travel == travel.Rules)?.TraderId is not { Length: > 0 } sender)
        {
            return false;
        }

        // The mail takes its items beside each other only when they share a parent: a made-up one
        var stash = new MongoId();
        foreach (var root in groups.Select(g => g[0]))
        {
            root.ParentId = stash;
            root.SlotId = "hideout";
            root.Location = null;
        }

        try
        {
            mail.SendDirectNpcMessageToPlayer(sessionId, sender, MessageType.MessageWithItems, gift.Mail,
                groups.SelectMany(g => g).ToList(), MailKeptSeconds, null, null);
            return true;
        }
        catch (Exception ex)
        {
            logger.Error($"[Companions] Road: a gift that didn't fit couldn't be sent: {ex.Message}");
            return false;
        }
    }

    /// <summary>The ammunition of the gun the player carries: the main gun's, else the sidearm's.</summary>
    private string? AmmoFor(PmcData pmc)
    {
        var items = pmc.Inventory?.Items ?? [];
        var equipment = pmc.Inventory?.Equipment?.ToString();
        foreach (var slot in new[] { "FirstPrimaryWeapon", "SecondPrimaryWeapon", "Holster" })
        {
            var gun = items.FirstOrDefault(i => i.ParentId == equipment && i.SlotId == slot);
            if (gun != null && itemHelper.GetItem(gun.Template).Value?.Properties?.DefAmmo is { } ammo)
            {
                return ammo.ToString();
            }
        }

        return null;
    }

    // ---------- what goes back ----------

    private PmcData Pmc(string sessionId) =>
        profileHelper.GetPmcProfile(new MongoId(sessionId)) ?? throw new ChatException("No character loaded.", "no_profile");

    /// <summary>An empty item event output of our own, for the trade helpers to write into.</summary>
    internal static ItemEventRouterResponse Output(string sessionId, PmcData pmc)
    {
        var id = new MongoId(sessionId);
        return new ItemEventRouterResponse
        {
            ProfileChanges = new Dictionary<MongoId, ProfileChange>
            {
                [id] = new ProfileChange
                {
                    Id = id,
                    Experience = pmc.Info?.Experience,
                    Items = new ItemChanges { NewItems = [], ChangedItems = [], DeletedItems = [] },
                    TraderRelations = new Dictionary<MongoId, TraderData>(),
                },
            },
            Warnings = [],
        };
    }

    /// <summary>The items and (when they were switched) the traders, as the game's item event output has them.</summary>
    private JsonNode? Changes(string sessionId, PmcData pmc, ItemEventRouterResponse output, bool traders)
    {
        var changes = new Dictionary<string, object>();
        var items = output.ProfileChanges[new MongoId(sessionId)].Items;
        if (items != null && (items.NewItems!.Count > 0 || items.ChangedItems!.Count > 0 || items.DeletedItems!.Count > 0))
        {
            changes["items"] = items;
        }

        if (traders && pmc.TradersInfo != null)
        {
            changes["traderRelations"] = pmc.TradersInfo.ToDictionary(t => t.Key.ToString(), t => new TraderData
            {
                SalesSum = t.Value.SalesSum,
                Disabled = t.Value.Disabled,
                Loyalty = t.Value.LoyaltyLevel,
                Standing = t.Value.Standing,
                Unlocked = t.Value.Unlocked,
            });
        }

        return changes.Count == 0 ? null : JsonNode.Parse(jsonUtil.Serialize(changes)!);
    }

    private int RestPrice(PmcData? pmc, double factor)
    {
        var health = pmc?.Health;
        if (health?.Energy == null || health.Hydration == null || Rules == null)
        {
            return 0;
        }

        var energy = Math.Max(0, (health.Energy.Maximum ?? 0) - (health.Energy.Current ?? 0));
        var hydration = Math.Max(0, (health.Hydration.Maximum ?? 0) - (health.Hydration.Current ?? 0));
        return (int)Math.Ceiling((energy * Rules.RestPrice.Energy + hydration * Rules.RestPrice.Hydration) * factor);
    }

    private RoadStateResponse View(CompanionStore.ProfileScope scope, PmcData? pmc, JsonNode? changes = null, bool health = false,
        string? notice = null, RoadPlaceView? arrived = null, long? departedAt = null, long? arrivedAt = null, int slept = 0, string? nightLine = null)
    {
        var state = scope.Data.Travel ?? new TravelState();
        var money = pmc == null ? 0 : (long)carry.CarriedRoubles(pmc);
        var effects = Effects(scope, pmc);
        var refusal = travel.RoadOn ? Refusal(scope, state, pmc, effects.Cost) : ("The road is switched off.", "road_off");
        var places = travel.RoadOn && state.Road == null ? Destinations(state.At) : [];
        var walks = places.ToDictionary(to => to, to => Walking(scope, pmc, effects, state.At, to));
        var now = travel.Now(scope);
        var fatigue = Rules?.Fatigue ?? new RoadFatigue();
        var taxiMoney = pmc == null ? 0 : state.At == null ? (long)AllRoubles(pmc) : money;
        var bars = pmc?.Health;
        return new RoadStateResponse
        {
            Enabled = travel.RoadOn,
            CanSetOut = refusal == null,
            Reason = state.Road == null ? refusal?.Text : null,
            At = state.At,
            AtName = travel.PlaceName(state.At),
            Here = Place(state.At),

            // Listed when hungry too, so the player sees where they could go once they have eaten
            Destinations = places.Select(to =>
                {
                    var spotted = !effects.Scout && TroubleAhead(scope, pmc, state.At, to, walks[to].Effects);
                    var scouted = effects.Scout ? Scouted(scope, pmc, state.At, to, walks[to].Effects) : spotted ? Trouble : null;
                    return Place(to) with
                    {
                        Scouted = scouted,
                        Her = spotted && Rules?.Together is { } with ? HerLine(scope, with.SpotLines, SpotSeed(scope, to), pool: true) : null,
                        WalkMinutes = walks[to].Minutes,
                        Arrive = StoryClock.Time(now + walks[to].Minutes),
                        Night = walks[to].Night != null,
                        Detour = scouted == Trouble && Rules?.Detour is { } detour
                            ? LongWay(scope, pmc, state.At, to, walks[to], effects.Cost, detour, now)
                            : null,
                    };
                }).ToList(),
            Energy = bars?.Energy?.Current ?? 0,
            EnergyMax = bars?.Energy?.Maximum ?? 0,
            Hydration = bars?.Hydration?.Current ?? 0,
            HydrationMax = bars?.Hydration?.Maximum ?? 0,
            Cost = new RoadCostView { Energy = effects.Cost.Energy, Hydration = effects.Cost.Hydration },
            Road = state.Road is { } road && travel.RoadOn ? Card(scope, road, pmc, money, effects, scope.ProfileId) : null,
            Money = money,
            HerScene = travel.RoadOn ? HerScene(scope, pmc) : null,
            Arrived = arrived,
            Changes = changes,
            Health = health,
            Limbs = health ? Limbs(pmc) : null,
            Notice = notice,
            Perks = travel.RoadOn ? perks.Views(scope, pmc) : [],
            Taxis = travel.RoadOn && state.Road == null
                ? Taxis(state.At, effects).Select(t => new RoadTaxiView
                {
                    Place = Place(t.To),
                    Price = TaxiPrice(t.Roads),
                    Roads = t.Roads,
                    Affordable = taxiMoney >= TaxiPrice(t.Roads),
                }).ToList()
                : [],
            TaxiCost = new RoadCostView { Energy = Rules?.Taxi?.Cost.Energy ?? 0, Hydration = Rules?.Taxi?.Cost.Hydration ?? 0 },
            TaxiReason = Rules?.Taxi is { } taxiRules && travel.RoadOn && state.Road == null ? Hunger(pmc, taxiRules.Cost) : null,
            TaxiMoney = taxiMoney,
            Clock = travel.ClockView(now),
            Fatigue = Math.Round(state.Fatigue),
            FatigueMax = fatigue.Max,
            Tired = fatigue.Tired,
            Exhausted = fatigue.Exhausted,
            WalkMinutes = walks.Count > 0 ? walks.Values.First().Minutes : Rules?.WalkMinutes ?? 0,
            NightGear = Rules?.Night is { } night && nightGear.Best(pmc, night) is { } tier
                ? new RoadNightGearView { Tier = tier.Id, Name = tier.Name, Effect = tier.Effect }
                : null,
            Sleeps = Sleeps(scope, pmc, state, money, effects),
            DepartedAt = departedAt,
            ArrivedAt = arrivedAt,
            Slept = slept,
            NightLine = nightLine,
            Camp = state.Road == null ? camps.View(scope, pmc) : null,
        };
    }

    /// <summary>The long way round the trouble scouted on a road: what is on it, how long, and what it costs on top.</summary>
    private RoadDetourView LongWay(CompanionStore.ProfileScope scope, PmcData? pmc, string? from, string to,
        (int Minutes, RoadNightTier? Night, RoadEffects Effects) walk, RoadCost cost, RoadDetour detour, long now)
    {
        var minutes = walk.Minutes + detour.Minutes;
        return new RoadDetourView
        {
            Scouted = walk.Effects.Scout ? Ahead(scope, pmc, from, to, walk.Effects, detour: true).Encounter?.Kind ?? "quiet" : null,
            WalkMinutes = minutes,
            Arrive = StoryClock.Time(now + minutes),
            Night = walk.Night != null,
            ExtraMinutes = detour.Minutes,
            Fatigue = config.DebugPlainRoads ? 0 : detour.Fatigue,
            Energy = detour.Cost.Energy,
            Hydration = detour.Cost.Hydration,
            Reason = Hunger(pmc, Plus(cost, detour.Cost)),
        };
    }

    /// <summary>Scouting: what is on the road to a place, as its kind, or "quiet".</summary>
    private string Scouted(CompanionStore.ProfileScope scope, PmcData? pmc, string? from, string to, RoadEffects effects) =>
        Ahead(scope, pmc, from, to, effects).Encounter?.Kind ?? "quiet";

    /// <summary>Every body part as it stands, for the client to set its own health to.</summary>
    private static List<RoadLimbView>? Limbs(PmcData? pmc) =>
        pmc?.Health?.BodyParts?.Select(p => new RoadLimbView
        {
            Part = p.Key,
            Current = p.Value.Health?.Current ?? 0,
            Max = p.Value.Health?.Maximum ?? 0,
            Fracture = p.Value.Effects?.ContainsKey(Fracture) == true,
        }).ToList();

    private RoadCardView Card(CompanionStore.ProfileScope scope, RoadTrip road, PmcData? pmc, long money, RoadEffects effects, string session)
    {
        var encounter = Encounter(road);
        var node = encounter != null && road.Node is { } at ? encounter.Nodes.GetValueOrDefault(at) : null;
        var side = pmc?.Info?.Side?.ToLowerInvariant() ?? "";
        var text = road.Taxi || encounter == null ? road.Quiet ?? ""
            : node == null ? ""
            : Texts(node.BySide?.GetValueOrDefault(side) is { Length: > 0 } bySide ? bySide : node.Text, road, encounter, session);
        var post = travel.AtPost(scope) && pmc?.Health is { } health && Rules is { } rules
            ? new RoadPostView
            {
                Trader = rules.PostTrader,
                Energy = health.Energy?.Current ?? 0,
                EnergyMax = health.Energy?.Maximum ?? 0,
                Hydration = health.Hydration?.Current ?? 0,
                HydrationMax = health.Hydration?.Maximum ?? 0,
                RestPrice = RestPrice(pmc, effects.RestPrice),
            }
            : null;
        // Once a choice has ended the encounter there is no node, and nothing left for her to say
        var herLines = !TripState.Together(scope, true) || road.Taxi ? null
            : encounter == null ? road.Camp ? null : Rules?.Together?.Quiet
            : node?.Her;
        var her = herLines == null ? null : HerLine(scope, herLines, SeedFor(road.Seed, road.Node ?? "quiet", -3), pool: encounter == null);
        var offered = node?.Choices.Select((c, i) => (Choice: c, Index: i)).Where(c => Offered(scope, pmc, c.Choice)).ToList() ?? [];
        var kind = road.Taxi ? "taxi" : encounter?.Kind ?? (road.Camp ? "camp" : "quiet");
        return new RoadCardView
        {
            From = Place(road.From),
            To = Place(road.To),
            Kind = kind,
            Picture = new[] { encounter?.Id, kind }.FirstOrDefault(n => n != null && PictureBytes(n) != null),
            Title = road.Taxi ? Rules?.Taxi?.Title ?? "A ride"
                : encounter?.Title ?? (road.Camp ? Rules?.Sleep?.Camp?.Title is { Length: > 0 } camp ? camp : "A night in the open" : "The road"),
            SetOut = road.SetOutAt is { } at0 ? $"{(road.Camp ? "Made camp" : "Set out")} {StoryClock.Time(at0)}" : null,
            Night = NightTier(road.Night)?.Line,
            Camp = road.Camp,
            Text = text,
            Her = her == null ? null : encounter == null ? her.Replace("{{to}}", Name(road.To ?? Home)) : Texts(her, road, encounter, session),
            Results = road.Results.Select(r => new RoadResultView { Text = r.Text, Bad = r.Bad }).ToList(),
            Trader = encounter == null ? null : TraderOf(encounter, road.From, road.To),
            Choices = offered.Select(o => (o.Index, c: o.Choice)).Select(o => new RoadChoiceView
            {
                Index = o.Index,
                Text = Texts(o.c.Text, road, encounter!, session),
                Pay = o.c.Pay,
                Affordable = money >= o.c.Pay && (o.c.Take == null || pmc != null && Has(pmc, o.c.Take)),
                Wants = o.c.Take is { } take ? take.What : null,
                Ride = o.c.Ride > 0 ? Ride(road.From, o.c.Ride).Select(Place).ToList() : null,
            }).Concat(node != null && encounter != null && CanSlip(road, encounter) && Rules?.Detour is { } slip
                ? [new RoadChoiceView { Index = node.Choices.Count, Text = road.Spotted && Rules?.Together?.SlipText is { Length: > 0 } hersToo ? hersToo : slip.SlipText, Affordable = true }]
                : []).ToList(),
            Over = offered.Count == 0,
            TurnedBack = road.TurnedBack,
            Post = post,
        };
    }

    private RoadPlaceView Place(string? place)
    {
        var key = Key(place);
        var places = key == Home ? travel.Rules?.Home ?? [] : [key];
        return new RoadPlaceView
        {
            Key = key,
            Name = Name(key),
            Home = key == Home,
            Maps = places.SelectMany(p => travel.Rules?.Places.GetValueOrDefault(p)?.Maps ?? []).ToList(),
        };
    }

    // ---------- pictures ----------

    /// <summary>A card's picture: road/images/&lt;name&gt;.jpg or .png in the card that has the travel rules.</summary>
    public RoadPictureResponse Picture(string name)
    {
        name = name.Trim().ToLowerInvariant();
        var bytes = PictureBytes(name);
        return new RoadPictureResponse { Name = name, DataBase64 = bytes == null ? null : Convert.ToBase64String(bytes) };
    }

    private byte[]? PictureBytes(string name)
    {
        if (name.Length == 0 || name.Any(c => !char.IsLetterOrDigit(c) && c != '-' && c != '_'))
        {
            return null;
        }

        var card = characters.All.FirstOrDefault(c => c.Travel != null);
        return card == null ? null : characters.ReadBytes(card.Id, $"road/images/{name}.jpg") ?? characters.ReadBytes(card.Id, $"road/images/{name}.png");
    }
}
