using System.Collections.Concurrent;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Match;
using SPTarkov.Server.Core.Services.Locales;
using SPTCompanions.Server.Config;
using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

/// <summary>
/// Travel: where the player is between raids. Where they extract is where they are, a transit carries
/// them on, a death brings them home, a Scav run moves nobody. Home is a set of places (the hideout's);
/// away, only the map they are at can be raided and only the traders who live there are open. The
/// server keeps track and switches traders off in the save; the game client greys out the rest.
/// The rules are travel.json next to the story character's card.
/// </summary>
[Injectable(InjectionType.Singleton)]
public class TravelService(
    ISptLogger<TravelService> logger,
    CompanionStore store,
    CompanionConfig config,
    CharacterCatalog characters,
    RoadPerks perks,
    PresenceService presence,
    ProfileHelper profileHelper,
    LocaleService locales)
{
    /// <summary>The game's own tutorial, played on a map of its own right after a character is made.</summary>
    private const string TutorialMap = "sandbox_start";

    // Profile id -> the place the player is at (null at home), for the patches, which must not wait on the store
    private readonly ConcurrentDictionary<string, string?> _at = new();

    public TravelRules? Rules => characters.All.FirstOrDefault(c => c.Travel != null)?.Travel;

    public bool Enabled => config.EnableTravel && Rules != null;

    /// <summary>Travel on, the road on, and road.json there.</summary>
    public bool RoadOn => Enabled && config.EnableRoad && Rules?.Road != null;

    // Profile id -> the player is at a roadside post right now, for the trade patches (as _at)
    private readonly ConcurrentDictionary<string, bool> _post = new();

    // Profile id -> a road is under way (the player has left where they were), for the trade patches
    private readonly ConcurrentDictionary<string, bool> _onRoad = new();

    // ---------- where the player is ----------

    /// <summary>The place the player is at, null at home (or with travel off).</summary>
    public string? At(string profileId)
    {
        if (!Enabled)
        {
            return null;
        }

        var id = CompanionStore.SafeId(profileId);
        if (_at.TryGetValue(id, out var at))
        {
            return at;
        }

        try
        {
            at = store.WithProfileAsync(profileId, scope => scope.Data.Travel?.At).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            logger.Warning($"[Companions] Could not read where the player is: {ex.Message}");
            return null;
        }

        _at[id] = at;
        return at;
    }

    /// <summary>True when travel is on and the player is away from home.</summary>
    public bool IsAway(string profileId) => At(profileId) != null;

    /// <summary>The same, for code already inside this profile's store scope (where <see cref="At"/> must not be called).</summary>
    public bool IsAway(CompanionStore.ProfileScope scope) => Enabled && scope.Data.Travel?.At != null;

    /// <summary>Away, with a radio at her end (the intelligence center, or the headsets from her story): her chat is the radio.</summary>
    public bool RadioOpen(CompanionStore.ProfileScope scope)
    {
        if (!IsAway(scope) || Rules?.Radio is not { } radio)
        {
            return false;
        }

        return radio.Needs == null || perks.Holds(scope, profileHelper.GetPmcProfile(new MongoId(scope.ProfileId)), radio.Needs);
    }

    /// <summary>They have callsigns on the net (she is Rook, the player Bunker): her story has given them.</summary>
    public bool RadioCallsigns(CompanionStore.ProfileScope scope)
    {
        if (Rules?.Radio is not { } radio || radio.Callsigns.Length == 0)
        {
            return true;
        }

        var card = characters.All.FirstOrDefault(c => c.Travel != null);
        return card != null && scope.Data.Story.TryGetValue(card.Id, out var progress)
               && progress.Unlocks.Contains(radio.Callsigns, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>What the model is told while they talk on the radio; empty when they aren't.</summary>
    public string RadioPrompt(CompanionStore.ProfileScope scope)
    {
        if (!RadioOpen(scope) || Rules?.Radio is not { } radio)
        {
            return "";
        }

        var legs = scope.Data.Travel?.Legs.Count ?? 0;
        var prompt = RadioCallsigns(scope) || radio.PromptPlain.Length == 0 ? radio.Prompt : radio.PromptPlain;
        return prompt.Replace("{{legs}}", legs == 1 ? "one raid" : $"{legs} raids");
    }

    /// <summary>
    /// What the model is told while she is out with the player: where they are, how far into the trip,
    /// the raids she came on and the roads they walked together. Empty when she isn't with them.
    /// </summary>
    public string TogetherPrompt(CompanionStore.ProfileScope scope)
    {
        if (!Together(scope) || scope.Data.Travel is not { } travel)
        {
            return "";
        }

        var lines = new List<string>();
        var where = travel.Road is { } road && road.To != road.From ? $"on the road from {PlaceName(road.From)} to {PlaceName(road.To)}"
            : travel.Road is { } camp ? $"camped for the night at {PlaceName(camp.To)}"
            : $"at {PlaceName(travel.At)}";
        lines.Add($"{{{{char}}}} is away from the bunker with {{{{user}}}}, in person: they are {where}. "
                  + "She came out with {{user}} from the bunker and stays with them, raid after raid and road after road, until they are both home. "
                  + "There is no hideout, stash or bed of her own out here: only what the two of them carry.");
        if (Rules?.Road?.Camp?.Lines is { } campLines)
        {
            if (campLines.AwayTold.Length > 0)
            {
                lines.Add(campLines.AwayTold);
            }

            var atCamp = CampService.Here(travel, true) || travel.Road is { Camp: true } night && travel.Camp is { } c && string.Equals(c.Place, night.To, StringComparison.OrdinalIgnoreCase);
            if (atCamp && travel.Camp is { } pitched && campLines.CampTold.Length > 0)
            {
                lines.Add(campLines.CampTold.Replace("{{place}}", PlaceName(pitched.Place)));
            }

            if ((atCamp || travel.Road is { Camp: true }) && travel.Talked && campLines.FireTold.Length > 0)
            {
                lines.Add(campLines.FireTold);
            }
        }

        var raids = travel.Legs.Select(id => scope.Data.Raids.FirstOrDefault(r => r.Id == id)).OfType<RaidReport>().ToList();
        var withHer = raids.Count(r => r.Along != null);
        var roads = travel.Roads.Count(r => r.WithHer == true);
        var parts = new List<string>();
        if (withHer > 0)
        {
            parts.Add(withHer == 1 ? "one raid side by side" : $"{withHer} raids side by side");
        }

        if (raids.Count > withHer)
        {
            parts.Add(raids.Count - withHer == 1 ? "one raid {{user}} went on without her while she waited" : $"{raids.Count - withHer} raids {{{{user}}}} went on without her while she waited");
        }

        if (roads > 0)
        {
            parts.Add(roads == 1 ? "one road walked together" : $"{roads} roads walked together");
        }

        lines.Add(parts.Count == 0 ? "The trip has only just begun." : $"So far on this trip: {string.Join(", ", parts)}.");
        var told = travel.Roads.Where(r => r.WithHer == true).TakeLast(3).Select(r => r.Told).Where(t => t.Length > 0).ToList();
        if (told.Count > 0)
        {
            lines.Add("On the roads she walked with {{user}} (she was there): " + string.Join(" ", told));
        }

        return string.Join("\n", lines);
    }

    /// <summary>The place a game location id belongs to; a map no place lists is a place of its own.</summary>
    public string PlaceOf(string? locationId)
    {
        var id = (locationId ?? "").ToLowerInvariant();
        foreach (var (key, place) in Rules?.Places ?? [])
        {
            if (place.Maps.Any(m => string.Equals(m, id, StringComparison.OrdinalIgnoreCase)))
            {
                return key;
            }
        }

        return id;
    }

    public string PlaceName(string? place) =>
        place == null ? "home"
        : Rules?.Places.TryGetValue(place, out var known) == true && known.Name.Length > 0 ? known.Name
        : place;

    private bool IsHome(string? place) => place == null || Rules?.Home.Contains(place, StringComparer.OrdinalIgnoreCase) == true;

    /// <summary>
    /// The game location ids a PMC raid may start on from here: the place's own maps (every home map at
    /// home) and those of its neighbours. Starting on a neighbour doesn't move the player; how the raid
    /// ends does.
    /// </summary>
    public List<string> RaidMaps(string? at)
    {
        List<string> here = at == null ? Rules?.Home ?? [] : [at];
        var places = here.Concat(here.SelectMany(p => Rules?.Neighbours.GetValueOrDefault(p) ?? [])).Distinct(StringComparer.OrdinalIgnoreCase);
        return places
            .SelectMany(p => Rules?.Places.TryGetValue(p, out var place) == true ? place.Maps : [p])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Whether a trader can be traded with from here. A trader travel.json doesn't name is everywhere;
    /// the roadside post's only while the player is at a post.
    /// </summary>
    public bool TraderHere(string traderId, string? at, bool atPost = false)
    {
        if (Rules?.Traders.TryGetValue(traderId, out var place) != true || place == null)
        {
            return true;
        }

        if (string.Equals(place, TravelPlaces.Post, StringComparison.OrdinalIgnoreCase))
        {
            return atPost && RoadOn;
        }

        return at == null
            ? string.Equals(place, TravelPlaces.Home, StringComparison.OrdinalIgnoreCase) || IsHome(place)
            : string.Equals(place, at, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The player has met this trader. Most of them stay locked until the game's story introduces them:
    /// walking to their place is fine, but their bed, orders, runners and tasks wait until then.
    /// </summary>
    public static bool Met(PmcData? pmc, string trader) =>
        pmc?.TradersInfo?.GetValueOrDefault(new MongoId(trader))?.Unlocked == true;

    /// <summary>A trader's name as the game shows it (the nickname in their own data is all lower case).</summary>
    public string? TraderName(string? trader) =>
        trader != null && locales.GetLocaleDb("en").TryGetValue($"{trader} Nickname", out var name) && !string.IsNullOrWhiteSpace(name) ? name.Trim() : null;

    /// <summary>The tutorial isn't a raid of the player's: she hears nothing of it and no time passes.</summary>
    public static bool IsTutorial(string? location) =>
        string.Equals((location ?? "").Split('.')[0], TutorialMap, StringComparison.OrdinalIgnoreCase);

    /// <summary>The trader travel.json puts at the roadside post.</summary>
    public bool IsPostTrader(string traderId) =>
        Rules?.Traders.TryGetValue(traderId, out var place) == true && string.Equals(place, TravelPlaces.Post, StringComparison.OrdinalIgnoreCase);

    /// <summary>For the trade patches: whether the player is at a roadside post right now.</summary>
    public bool AtPost(string profileId) => RoadOn && _post.TryGetValue(CompanionStore.SafeId(profileId), out var post) && post;

    /// <summary>For the trade patches: a road is under way, so the player trades from what they carry even if they set out from home.</summary>
    public bool OnRoad(string profileId) => RoadOn && _onRoad.TryGetValue(CompanionStore.SafeId(profileId), out var on) && on;

    /// <summary>The same, from the save (inside a store scope); keeps the patches' copy up to date.</summary>
    public bool AtPost(CompanionStore.ProfileScope scope)
    {
        var road = scope.Data.Travel?.Road;
        var post = RoadOn && road?.Encounter is { } id && road.Node is { } node
                   && Rules?.Road?.Encounters.FirstOrDefault(e => e.Id == id)?.Nodes.GetValueOrDefault(node)?.Post == true;
        _post[CompanionStore.SafeId(scope.ProfileId)] = post;
        _onRoad[CompanionStore.SafeId(scope.ProfileId)] = RoadOn && road != null;
        return post;
    }

    /// <summary>Where the player is, for code inside a store scope (keeps the patches' copy up to date).</summary>
    public void Moved(CompanionStore.ProfileScope scope, string? to)
    {
        var state = scope.Data.Travel ??= new TravelState();
        if (state.At != to)
        {
            logger.Info($"[Companions] Travel: {PlaceName(state.At)} -> {PlaceName(to)}{(to == null ? " (home)" : "")}");

            // Another raid at the same place, or a road turned back from, isn't a new visit
            state.PlaceScene = false;
        }

        state.At = to;
        _at[CompanionStore.SafeId(scope.ProfileId)] = to;
        scope.MarkDataDirty();
    }

    /// <summary>The places that are home.</summary>
    public bool IsHomePlace(string? place) => IsHome(place);

    // ---------- the clock ----------

    /// <summary>The story clock now (her clock: the player's and hers are one), for code inside a store scope.</summary>
    public long Now(CompanionStore.ProfileScope scope) =>
        scope.Find(scope.Data.ActiveCompanionId) is { } companion ? presence.ClockOf(scope, companion) : StoryClock.Start;

    /// <summary>Inside road.json's night hours.</summary>
    public bool IsNight(long clock) =>
        Rules?.Road?.Night is { } night && StoryClock.Asleep(clock, StoryClock.SleepWindow($"{night.From}-{night.Until}"));

    public ClockView ClockView(long clock) => new()
    {
        Minutes = clock,
        Day = StoryClock.DayNumber(clock),
        Time = StoryClock.Time(clock),
        Part = StoryClock.Part(clock),
        Night = IsNight(clock),
    };

    // ---------- what raids do ----------

    /// <summary>A raid is starting: from home, that is the start of a trip.</summary>
    public void RaidStarted(MongoId sessionId)
    {
        if (!Enabled)
        {
            return;
        }

        try
        {
            store.WithProfileAsync(sessionId.ToString(), scope =>
            {
                var state = scope.Data.Travel ??= new TravelState();
                if (state.Legs.Count == 0 && state.TripStartedAt == null)
                {
                    state.TripStartedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    scope.MarkDataDirty();
                }
            }).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            logger.Warning($"[Companions] Could not note the start of a trip: {ex.Message}");
        }
    }

    /// <summary>
    /// A raid ended (inside the profile's scope, the report already kept): where the player is now, and
    /// whether that is a homecoming. A transit is never one, even to a home map: the trip goes on.
    /// </summary>
    public TravelStep RaidEnded(CompanionStore.ProfileScope scope, EndLocalRaidRequestData request, RaidReport report)
    {
        if (!Enabled || Rules is not { } rules)
        {
            return new TravelStep(false, report.Ending != RaidEndings.Transit, [report.Id], null);
        }

        var state = scope.Data.Travel ??= new TravelState();
        var location = (request.ServerId ?? "").Split('.')[0];

        // A raid ends any road under way (the raid started where the road did)
        state.Road = null;
        _post[CompanionStore.SafeId(scope.ProfileId)] = false;
        _onRoad[CompanionStore.SafeId(scope.ProfileId)] = false;

        var to = report.AsScav ? state.At
            : report.Ending switch
            {
                RaidEndings.Transit => PlaceOf(request.LocationTransit?.Location ?? location),
                RaidEndings.Survived or RaidEndings.RunThrough => Extracted(rules, PlaceOf(location)),
                RaidEndings.Killed or RaidEndings.Missing or RaidEndings.Left => null,
                _ => state.At,
            };
        if (IsHome(to))
        {
            to = null;
        }

        var home = to == null && report.Ending != RaidEndings.Transit;

        // A death away from home (or on the way back) wakes the player up somewhere, by her story stage
        var wasAway = state.At != null || state.Legs.Count > 0 || state.Roads.Count > 0;
        if (wasAway && !report.AsScav && report.Ending is RaidEndings.Killed or RaidEndings.Missing
            && WakeAt(rules, scope.Find(scope.Data.ActiveCompanionId)?.StoryStage ?? 0) is { } wake)
        {
            // Who brought them back can depend on the side they fight for
            var side = request.Results?.Profile?.Info?.Side?.ToLowerInvariant() ?? "";
            var text = wake.BySide?.GetValueOrDefault(side) is { } bySide ? bySide : new TravelWakeText { Note = wake.Note, Told = wake.Told };
            report.Woke = text.Told.Length > 0 ? text.Told : null;
            if (text.Note.Length > 0)
            {
                report.Headline = $"{report.Headline} {text.Note}";
            }
        }

        // A PMC raid tires the player; a death puts them out cold, and they come to rested
        if (!report.AsScav && rules.Road is { } road && !config.DebugPlainRoads)
        {
            state.Fatigue = report.Ending is RaidEndings.Killed or RaidEndings.Missing
                ? 0
                : Math.Min(road.Fatigue.Max, state.Fatigue + road.Fatigue.Raid);
        }

        // What a camp night earned was for this raid (a death too); the evening's talk is over
        if (!report.AsScav)
        {
            state.Conditions.Clear();
        }

        state.EndEvening();

        state.Legs.Add(report.Id);
        var legs = state.Legs.ToList();
        var started = state.TripStartedAt;
        var roads = new List<RoadEvent>();
        if (home)
        {
            // Whoever was out with the player is home with them
            if (TripState.EndAtHome(scope) > 0)
            {
                logger.Info("[Companions] Travel: home, and she is home with you.");
            }

            roads = state.Roads.ToList();
            state.Legs.Clear();
            state.Roads.Clear();
            state.TripStartedAt = null;
            if (legs.Count > 1)
            {
                report.TripMaps = legs[..^1]
                    .Select(id => scope.Data.Raids.FirstOrDefault(r => r.Id == id)?.Map)
                    .OfType<string>()
                    .ToList();
            }
        }
        else
        {
            report.Away = true;
        }

        Moved(scope, to);
        return new TravelStep(true, home, legs, started) { Roads = roads };
    }

    /// <summary>The wake-up for this story stage: the entry with the highest stage at or below it.</summary>
    private static TravelWake? WakeAt(TravelRules rules, int stage) =>
        rules.Wake.Where(w => w.Stage <= stage).OrderByDescending(w => w.Stage).FirstOrDefault();

    private static string Extracted(TravelRules rules, string place) =>
        rules.ExtractTo.TryGetValue(place, out var to) && to.Length > 0 ? to : place;

    // ---------- the save ----------

    /// <summary>
    /// At game start: the debug placement, if any, then where the player is, and the traders switched
    /// to match. With travel off, only switches back on what this mod switched off.
    /// </summary>
    public void Load(MongoId sessionId)
    {
        try
        {
            store.WithProfileAsync(sessionId.ToString(), scope =>
            {
                var debug = config.DebugTravelAt.Trim().ToLowerInvariant();
                if (Enabled && debug.Length > 0)
                {
                    var state = scope.Data.Travel ??= new TravelState();
                    state.At = IsHome(debug) || debug == TravelPlaces.Home ? null : debug;
                    state.Legs.Clear();
                    state.Roads.Clear();
                    state.Road = null;
                    state.TripStartedAt = null;
                    scope.MarkDataDirty();
                    logger.Info($"[Companions] Travel (debugTravelAt): the player is at {PlaceName(state.At)}");
                }

                _at[CompanionStore.SafeId(scope.ProfileId)] = scope.Data.Travel?.At;
                AtPost(scope);
                SwitchTraders(scope, sessionId);
            }).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            logger.Warning($"[Companions] Could not set up travel: {ex.Message}");
        }
    }

    /// <summary>After a raid has been worked through: the traders switched to match where the player now is.</summary>
    public Task ApplyAsync(MongoId sessionId) =>
        store.WithProfileAsync(sessionId.ToString(), scope => { SwitchTraders(scope, sessionId); });

    /// <summary>
    /// Switches each trader on or off in the save (the game's own <c>disabled</c>, which hides a trader
    /// everywhere: list, insurance, repairs, treatment). A trader travel.json places follows where the
    /// player is, whatever the list of switched-off ones says: that list is written at once and the save only
    /// once a minute, so a server closed in between comes back with a trader shut in the save and not on the
    /// list. Any other trader another mod disabled stays as it was.
    /// </summary>
    public bool SwitchTraders(CompanionStore.ProfileScope scope, MongoId sessionId)
    {
        var traders = profileHelper.GetPmcProfile(sessionId)?.TradersInfo;
        if (traders == null)
        {
            return false;
        }

        // With travel off only the roadside post stays shut (it has no place to be)
        var state = scope.Data.Travel;
        if (state == null && !Enabled && !traders.Keys.Any(id => IsPostTrader(id.ToString())))
        {
            return false;
        }

        state ??= scope.Data.Travel = new TravelState();
        var at = Enabled ? state.At : null;
        var post = AtPost(scope);
        var tasks = TasksOnly(scope, profileHelper.GetPmcProfile(sessionId));
        var changed = false;
        if (Enabled && !state.Switched)
        {
            state.Switched = true;
            scope.MarkDataDirty();
        }

        foreach (var (id, info) in traders)
        {
            var trader = id.ToString();
            var off = Enabled ? !TraderHere(trader, at, post) && !tasks.Contains(trader) : IsPostTrader(trader);
            if (off && (info.Disabled != true || !state.Disabled.Contains(trader)))
            {
                info.Disabled = true;
                if (!state.Disabled.Contains(trader))
                {
                    state.Disabled.Add(trader);
                }

                changed = true;
            }
            else if (!off && (state.Disabled.Contains(trader)
                              || info.Disabled == true && (Enabled || state.Switched) && Rules?.Traders.ContainsKey(trader) == true))
            {
                info.Disabled = false;
                state.Disabled.Remove(trader);
                changed = true;
            }
        }

        if (changed)
        {
            scope.MarkDataDirty();
        }

        return changed;
    }

    /// <summary>
    /// The traders away who are open at home for their tasks only (the "tasks" road perk, from the
    /// intelligence center): every trader travel.json puts on a place away from home. Switched on in the
    /// save so the game lists them, but buying, selling, services and hand-ins still need the player to be
    /// where they are (<see cref="TraderHere"/> stays false for them). Empty away, on a road, or without it.
    /// </summary>
    public List<string> TasksOnly(CompanionStore.ProfileScope scope, PmcData? pmc)
    {
        var state = scope.Data.Travel;
        var rules = Rules;
        if (!Enabled || rules == null || state?.At != null || state?.Road != null || !perks.Effects(scope, pmc).Tasks)
        {
            return [];
        }

        return rules.Traders.Where(t => rules.Places.ContainsKey(t.Value) && !IsHome(t.Value) && Met(pmc, t.Key)).Select(t => t.Key).ToList();
    }

    // ---------- for the client ----------

    public Task<TravelStateResponse> StateAsync(string sessionId) =>
        store.WithProfileAsync(sessionId, scope =>
        {
            var at = Enabled ? scope.Data.Travel?.At : null;
            _at[CompanionStore.SafeId(scope.ProfileId)] = at;

            // Keeps the save's trader switches right whenever the client asks (a trader SPT added after game start too)
            SwitchTraders(scope, new MongoId(sessionId));
            var post = AtPost(scope);
            var listed = Rules?.Traders.Keys.ToList() ?? [];
            var pmc = profileHelper.GetPmcProfile(new MongoId(sessionId));
            var tasks = TasksOnly(scope, pmc);
            return new TravelStateResponse
            {
                Enabled = Enabled,
                Home = at == null,
                At = at,
                AtName = PlaceName(at),
                RaidMaps = Enabled ? RaidMaps(at) : [],
                Traders = Enabled ? listed.Where(t => TraderHere(t, at, post) || tasks.Contains(t)).ToList() : listed.Where(t => !IsPostTrader(t)).ToList(),
                ClosedTraders = Enabled ? listed.Where(t => !TraderHere(t, at, post) && !tasks.Contains(t)).ToList() : listed.Where(IsPostTrader).ToList(),
                TasksOnly = tasks,
                Stash = at == null,
                Flea = at == null,
                Hideout = at == null,
                Scav = at == null,
                Legs = scope.Data.Travel?.Legs.Count ?? 0,
                Radio = RadioOpen(scope),
                Road = RoadOn,
                CanSetOut = RoadOn && scope.Data.Travel?.Road == null,
                OnRoad = RoadOn && scope.Data.Travel?.Road != null,
                PostTrader = Rules?.Road?.PostTrader,
                Clock = Enabled ? ClockView(Now(scope)) : null,
                SendHome = Enabled && at != null
                    ? listed.Where(t => string.Equals(Rules!.Traders[t], at, StringComparison.OrdinalIgnoreCase) && Met(pmc, t)).ToList()
                    : [],
                Together = TripState.Together(scope, Enabled),
                TogetherName = TripState.Name(scope, Enabled),
                CampHere = CampService.Here(scope.Data.Travel, RoadOn && Rules?.Road?.Camp != null),
                CampAt = RoadOn && Rules?.Road?.Camp != null && scope.Data.Travel?.Camp is { } pitched ? PlaceName(pitched.Place) : null,
                CampMaps = RoadOn && Rules?.Road?.Camp != null && scope.Data.Travel?.Camp is { } pitchedAt
                    && Rules.Places.TryGetValue(pitchedAt.Place, out var campPlace) ? campPlace.Maps : [],
                Conditions = Enabled ? CampService.Views(Rules?.Road?.Camp, scope.Data.Travel?.Conditions ?? []) : [],
            };
        });

    /// <summary>True while the story character is out with the player, away from home or on a road. Inside a store scope.</summary>
    public bool Together(CompanionStore.ProfileScope scope) => TripState.Together(scope, Enabled);
}
