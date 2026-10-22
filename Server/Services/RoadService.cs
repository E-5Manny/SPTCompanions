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
    PaymentService payment,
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

    /// <summary>The shortest a road can take on her clock, however many shortcuts.</summary>
    private const int LeastMinutes = 30;

    private RoadRules? Rules => travel.Rules?.Road;

    // ---------- the routes ----------

    public Task<RoadStateResponse> StateAsync(string sessionId) =>
        store.WithProfileAsync(sessionId, scope => View(scope, Pmc(sessionId)));

    /// <summary>Sets out for a place (or home), on foot or by taxi: rolls what happens on the way.</summary>
    public Task<RoadStateResponse> SetOutAsync(string sessionId, string to, bool taxi = false) =>
        store.WithProfileAsync(sessionId, scope =>
        {
            var pmc = Pmc(sessionId);
            var state = scope.Data.Travel ??= new TravelState();
            var effects = perks.Effects(scope, pmc);
            var cost = taxi ? Rules?.Taxi?.Cost ?? effects.Cost : effects.Cost;
            if (Refusal(state, pmc, cost) is { } why)
            {
                throw new ChatException(why.Text, why.Code);
            }

            var from = state.At;
            to = to.Trim().ToLowerInvariant();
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

                (encounter, var random, var seed) = Ahead(scope, pmc, from, to, effects);
                road = new RoadTrip
                {
                    From = from,
                    To = to,
                    Seed = seed,
                    Forced = ForcedGamble(state.RoadsWalked),
                };
                if (encounter == null)
                {
                    road.Quiet = Rules!.Quiet.Count > 0 ? Rules.Quiet[random.Next(Rules.Quiet.Count)].Text : "The road is quiet.";
                }
                else
                {
                    road.Encounter = encounter.Id;
                    road.Node = encounter.Start;
                }
            }

            // Setting out from home is the start of a trip
            if (from == null && state.TripStartedAt == null)
            {
                state.TripStartedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            }

            // The walk costs food and water, paid as the player sets out (a BTR ride costs no more than this)
            var health = pmc.Health!;
            health.Energy!.Current = Math.Max(0, (health.Energy.Current ?? 0) - cost.Energy);
            health.Hydration!.Current = Math.Max(0, (health.Hydration.Current ?? 0) - cost.Hydration);

            state.Road = road;

            // The first node's own outcome happens as the road reaches it (an ambush hurts at once)
            if (encounter != null && encounter.Nodes.GetValueOrDefault(encounter.Start) is { } first)
            {
                var results = new List<RoadResultLine>();
                Apply(sessionId, pmc, road, encounter, first, new Random(SeedFor(road.Seed, encounter.Start, -1)), results, output);
                road.Results = results;
            }

            scope.MarkDataDirty();
            logger.Info($"[Companions] Road: {travel.PlaceName(from)} -> {Name(to)}: {(taxi ? "taxi" : encounter?.Id ?? "quiet")}");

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
            if (node == null || index < 0 || index >= node.Choices.Count)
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
            var health = Apply(sessionId, pmc, road, encounter, choice, random, results, output);

            if (rideTo != null)
            {
                road.To = rideTo;
                results.Add(new RoadResultLine { Text = $"The ride takes you to {Name(rideTo)}." });
            }

            // A gamble goes on to its next node or, when it fails, to its fail node
            var next = choice.Chance > 0 && !Passes(choice.Chance, random, road) ? choice.Fail : choice.Next;
            road.Node = next is { Length: > 0 } && encounter.Nodes.ContainsKey(next) ? next : null;
            if (road.Node is { } reached)
            {
                health |= Apply(sessionId, pmc, road, encounter, encounter.Nodes[reached], new Random(SeedFor(road.Seed, reached, -1)), results, output);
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

            var price = RestPrice(pmc, perks.Effects(scope, pmc).RestPrice);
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
            if (encounter != null && road.Node is { } at && encounter.Nodes.GetValueOrDefault(at)?.Choices.Count > 0)
            {
                throw new ChatException("Something on the road still needs an answer.", "road_busy");
            }

            var dest = road.TurnedBack ? road.From ?? Home : road.To ?? Home;
            var place = dest == Home ? null : dest;
            var fromName = Name(road.From ?? Home);
            var toName = Name(road.To ?? Home);
            var line = road.Taxi ? Rules!.Taxi?.Line ?? "a ride"
                : encounter?.Line is { Length: > 0 } l ? l : "a quiet road";
            var told = road.Taxi ? Rules!.Taxi?.Told ?? "{{user}} got a ride from {{from}} to {{to}}."
                : encounter?.Told is { Length: > 0 } t ? t : "The road was quiet: {{user}} walked it without meeting anyone.";
            told = string.Join(" ", new[] { told }.Concat(road.Told));
            if (encounter != null)
            {
                told = Texts(told, road, encounter, sessionId);
            }

            state.Roads.Add(new RoadEvent
            {
                From = road.From,
                To = road.To,
                Shown = $"On the road to {toName}: {line}{(road.TurnedBack ? ", and back" : "")}",
                Told = told.Replace("{{from}}", fromName).Replace("{{to}}", toName)
                       + (road.TurnedBack ? $" {{{{user}}}} turned back to {fromName} and never got to {toName}." : ""),
                At = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            });
            state.Road = null;
            state.RoadsWalked++;
            travel.Moved(scope, place);

            // Home is a homecoming as a raid's is: the trip ends, and what happened on it is for the debrief
            var homecoming = place == null;
            var step = new TravelStep(true, homecoming, state.Legs.ToList(), state.TripStartedAt) { Roads = state.Roads.ToList() };
            if (homecoming)
            {
                state.Legs.Clear();
                state.Roads.Clear();
                state.TripStartedAt = null;
            }

            if (scope.Find(scope.Data.ActiveCompanionId) is { } companion)
            {
                var minutes = road.Taxi && Rules!.Taxi is { } taxi ? taxi.Minutes + taxi.MinutesPerRoad * road.Roads : Rules!.WalkMinutes;
                presence.RoadEnded(scope, companion, step, Math.Max(LeastMinutes, minutes + road.Minutes),
                    road.TurnedBack ? $"the road to {toName}" : fromName);
            }

            scope.MarkDataDirty();
            logger.Info($"[Companions] Road: arrived at {Name(dest)}{(road.TurnedBack ? " (turned back)" : "")}");
            var output = Output(sessionId, pmc);
            var traders = travel.SwitchTraders(scope, new MongoId(sessionId));
            return View(scope, pmc, Changes(sessionId, pmc, output, traders),
                arrived: Place(dest) with { Home = homecoming });
        });

    // ---------- the rules ----------

    private (string Text, string Code)? Refusal(TravelState state, PmcData? pmc, RoadCost cost) =>
        !travel.RoadOn ? ("The road is switched off.", "road_off")
        : state.Road != null ? ("You're already on the road.", "on_road")
        : Hunger(pmc, cost) is { } hungry ? (hungry, "too_hungry")
        : null;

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

    /// <summary>The places that border this one ("home" standing for every home place).</summary>
    private List<string> Around(string key)
    {
        var rules = travel.Rules!;
        IEnumerable<string> sources = key == Home ? rules.Home : [key];
        return sources.SelectMany(p => rules.Neighbours.GetValueOrDefault(p) ?? [])
            .Where(Walkable)
            .Select(Key)
            .Where(k => k != key)
            .Distinct()
            .ToList();
    }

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
    private (RoadEncounter? Encounter, Random Random, int Seed) Ahead(CompanionStore.ProfileScope scope, PmcData? pmc,
        string? from, string to, RoadEffects effects)
    {
        var walked = scope.Data.Travel?.RoadsWalked ?? 0;
        var seed = Seed(scope.ProfileId, scope.Data.Raids.Count, walked, to);
        var random = new Random(seed);
        return (Roll(scope, random, from, to, pmc, walked, effects), random, seed);
    }

    /// <summary>What happens on this road: null for a quiet one.</summary>
    private RoadEncounter? Roll(CompanionStore.ProfileScope scope, Random random, string? from, string to, PmcData? pmc, int walked, RoadEffects effects)
    {
        var rules = Rules!;
        var forced = config.DebugRoadEncounter.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (forced.Length > 0)
        {
            var debug = forced[walked % forced.Length].Split(':')[0];
            return debug.Equals("quiet", StringComparison.OrdinalIgnoreCase) ? null
                : rules.Encounters.FirstOrDefault(e => e.Id.Equals(debug, StringComparison.OrdinalIgnoreCase));
        }

        if (random.NextDouble() < rules.QuietChance)
        {
            return null;
        }

        var level = pmc?.Info?.Level ?? 1;
        var fromKey = Key(from);
        var open = rules.Encounters.Where(e => e.Nodes.ContainsKey(e.Start)
                                               && level >= e.MinLevel
                                               && (e.From.Count == 0 || e.From.Contains(fromKey, StringComparer.OrdinalIgnoreCase))
                                               && (e.To.Count == 0 || e.To.Contains(to, StringComparer.OrdinalIgnoreCase))
                                               && (e.Trader == null || TraderOf(e, from, to) != null)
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
        trader != null && MongoId.IsValidMongoId(trader) ? traderHelper.GetTrader(new MongoId(trader), new MongoId(sessionId))?.Nickname ?? "a trader" : "a trader";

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
        List<RoadResultLine> results, ItemEventRouterResponse output)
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

        if (outcome.Hurt != null && Hurt(pmc, outcome.Hurt, random) is { } wound)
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

        if (outcome.Told.Length > 0)
        {
            road.Told.Add(outcome.Told);
        }

        return health;
    }

    /// <summary>A wound on one body part, never below 1 HP; maybe a broken limb. The line for the card, or null when nothing could be hurt.</summary>
    private static string? Hurt(PmcData pmc, RoadHurt hurt, Random random)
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
        var before = part.Health!.Current ?? 0;
        part.Health.Current = Math.Max(1, before - damage);
        var broken = Breakable.Contains(name) && random.NextDouble() < hurt.Fracture && part.Effects?.ContainsKey(Fracture) != true;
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
            lines.Add(carry.GiveCarried(new MongoId(sessionId), pmc, groups, output)
                ? $"Got {what}."
                : $"No room on you for {what}.");
        }

        return lines;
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
    private static ItemEventRouterResponse Output(string sessionId, PmcData pmc)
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
        string? notice = null, RoadPlaceView? arrived = null)
    {
        var state = scope.Data.Travel ?? new TravelState();
        var money = pmc == null ? 0 : (long)carry.CarriedRoubles(pmc);
        var effects = perks.Effects(scope, pmc);
        var refusal = travel.RoadOn ? Refusal(state, pmc, effects.Cost) : ("The road is switched off.", "road_off");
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
            Destinations = travel.RoadOn && state.Road == null
                ? Destinations(state.At).Select(to => Place(to) with { Scouted = effects.Scout ? Scouted(scope, pmc, state.At, to, effects) : null }).ToList()
                : [],
            Energy = bars?.Energy?.Current ?? 0,
            EnergyMax = bars?.Energy?.Maximum ?? 0,
            Hydration = bars?.Hydration?.Current ?? 0,
            HydrationMax = bars?.Hydration?.Maximum ?? 0,
            Cost = new RoadCostView { Energy = effects.Cost.Energy, Hydration = effects.Cost.Hydration },
            Road = state.Road is { } road && travel.RoadOn ? Card(scope, road, pmc, money, effects, scope.ProfileId) : null,
            Money = money,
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
        return new RoadCardView
        {
            From = Place(road.From),
            To = Place(road.To),
            Kind = road.Taxi ? "taxi" : encounter?.Kind ?? "quiet",
            Picture = new[] { encounter?.Id, road.Taxi ? "taxi" : encounter?.Kind ?? "quiet" }.FirstOrDefault(n => n != null && PictureBytes(n) != null),
            Title = road.Taxi ? Rules?.Taxi?.Title ?? "A ride" : encounter?.Title ?? "The road",
            Text = text,
            Results = road.Results.Select(r => new RoadResultView { Text = r.Text, Bad = r.Bad }).ToList(),
            Trader = encounter == null ? null : TraderOf(encounter, road.From, road.To),
            Choices = node?.Choices.Select((c, i) => new RoadChoiceView
            {
                Index = i,
                Text = Texts(c.Text, road, encounter!, session),
                Pay = c.Pay,
                Affordable = money >= c.Pay && (c.Take == null || pmc != null && Has(pmc, c.Take)),
                Wants = c.Take is { } take ? take.What : null,
                Ride = c.Ride > 0 ? Ride(road.From, c.Ride).Select(Place).ToList() : null,
            }).ToList() ?? [],
            Over = node == null || node.Choices.Count == 0,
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
