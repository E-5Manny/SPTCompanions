using System.Security.Cryptography;
using System.Text;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.ItemEvent;
using SPTCompanions.Server.Config;
using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

/// <summary>
/// The player's camp (road.json "camp"): pitched at one place away from home, with storage that waits there
/// while they raid (a container kept like her kit, under hideoutAreaStashes "9402"), and a night there that
/// can earn raid-long conditions: Rested with a fire and bedding, Medic's Watch with her there and a talk by
/// the fire or something shared. What a night uses up (matches, fuel, a drink, food) is taken from what the
/// player carries or what lies in the camp; bedding and lighters are kept.
/// </summary>
[Injectable(InjectionType.Singleton)]
public class CampService(
    ISptLogger<CampService> logger,
    CompanionConfig config,
    CharacterCatalog characters,
    TravelService travel,
    CarryTradeService carry,
    RunService runs,
    RunKitService kits,
    SceneService scenes,
    ProfileHelper profileHelper,
    ItemHelper itemHelper)
{
    /// <summary>The camp's key under hideoutAreaStashes (her kit is 9401; the game's areas are 0 to 27).</summary>
    public const int CampArea = 9402;

    public const string Comfort = "comfort";
    public const string Her = "her";

    private static readonly string[] CarriedSlots = ["Backpack", "TacticalVest", "Pockets", "SecuredContainer"];

    /// <summary>The storage container in every save: one id, made from a fixed label.</summary>
    public static readonly MongoId RootId =
        Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes("spt-companions/camp/storage")))[..24].ToLowerInvariant();

    public CampRules? Rules => travel.Rules?.Road?.Camp;

    /// <summary>Camps are on: the road is, and road.json has a camp with its storage.</summary>
    public bool On => travel.RoadOn && Rules is { Storage.Id.Length: > 0 };

    // ---------- the storage ----------

    /// <summary>
    /// At game start: the camp's storage is in the save (so the client has it from the first moment), or an
    /// empty one is taken out again when camps are off. Never throws.
    /// </summary>
    public void Ensure(MongoId sessionId)
    {
        try
        {
            var inventory = profileHelper.GetPmcProfile(sessionId)?.Inventory;
            if (inventory?.Items is not { } items || inventory.Equipment == null || Rules is not { } rules)
            {
                return;
            }

            if (On)
            {
                inventory.HideoutAreaStashes ??= [];
                inventory.HideoutAreaStashes[CampArea.ToString()] = RootId;
                if (items.All(i => i.Id != RootId))
                {
                    items.Add(new Item { Id = RootId, Template = rules.Storage.Id });
                    logger.Info("[Companions] Added the camp's storage to the save.");
                }

                return;
            }

            if (items.Any(i => i.ParentId == RootId.ToString()))
            {
                logger.Warning("[Companions] Travel is off, but the camp's storage still holds things. Turn travel on and take them back first.");
                return;
            }

            if (items.RemoveAll(i => i.Id == RootId) > 0)
            {
                inventory.HideoutAreaStashes?.Remove(CampArea.ToString());
                logger.Info("[Companions] Removed the empty camp storage from the save.");
            }
        }
        catch (Exception ex)
        {
            logger.Warning($"[Companions] Could not set up the camp's storage: {ex.Message}");
        }
    }

    /// <summary>The things left in the camp's storage, at the top of its grid.</summary>
    public List<Item> Stored(PmcData? pmc) =>
        pmc?.Inventory?.Items?.Where(i => i.ParentId == RootId.ToString()).ToList() ?? [];

    /// <summary>True when the player is at their camp (away, off the road, at its place).</summary>
    public static bool Here(TravelState? state, bool on) =>
        on && state is { At: { } at, Road: null, Camp: { } camp } && string.Equals(camp.Place, at, StringComparison.OrdinalIgnoreCase);

    // ---------- pitching and striking ----------

    /// <summary>Why a camp can't be pitched here now; null when it can. Inside the profile's scope.</summary>
    public string? PitchRefusal(TravelState state, PmcData? pmc)
    {
        if (!On)
        {
            return "Camps are switched off.";
        }

        if (state.At == null)
        {
            return "You're home: the bunker is your camp.";
        }

        if (state.Road != null)
        {
            return "Finish the road first.";
        }

        if (Here(state, On))
        {
            return "Your camp is already here.";
        }

        if (state.Camp is { } old && Stored(pmc).Count > 0)
        {
            return $"Your things are still at your camp at {travel.PlaceName(old.Place)}. Empty it before you pitch another.";
        }

        return null;
    }

    public string? StrikeRefusal(TravelState state, PmcData? pmc)
    {
        if (state.Camp == null)
        {
            return "You have no camp.";
        }

        if (!Here(state, On))
        {
            return $"Your camp is at {travel.PlaceName(state.Camp.Place)}.";
        }

        return Stored(pmc).Count > 0 ? "Take your things out of its storage first." : null;
    }

    public void Pitch(CompanionStore.ProfileScope scope, PmcData? pmc)
    {
        var state = scope.Data.Travel ??= new TravelState();
        if (PitchRefusal(state, pmc) is { } why)
        {
            throw new ChatException(why, "camp_refused");
        }

        state.Camp = new CampState { Place = state.At!, PitchedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds() };
        scope.MarkDataDirty();
        logger.Info($"[Companions] Camp: pitched at {travel.PlaceName(state.At)}.");
    }

    public void Strike(CompanionStore.ProfileScope scope, PmcData? pmc)
    {
        var state = scope.Data.Travel ??= new TravelState();
        if (StrikeRefusal(state, pmc) is { } why)
        {
            throw new ChatException(why, "camp_refused");
        }

        logger.Info($"[Companions] Camp: struck at {travel.PlaceName(state.Camp!.Place)}.");
        state.Camp = null;
        scope.MarkDataDirty();
    }

    /// <summary>
    /// A talk by the fire: lines up the next fire scene for her stage (it plays when her chat opens), or, when
    /// none is left, posts one written exchange. Either way the evening counts as talked. Returns the scene's
    /// id, or null when the written one was posted.
    /// </summary>
    public string? Talk(CompanionStore.ProfileScope scope, Func<CampTalk, bool> post)
    {
        var state = scope.Data.Travel ??= new TravelState();
        if (!TripState.Together(scope, travel.Enabled) || state.At == null || state.Road != null)
        {
            throw new ChatException("She isn't here with you.", "not_together");
        }

        var card = kits.Owner;
        var companion = card == null ? null : scope.Data.Companions.FirstOrDefault(c => c.BuiltIn == card.Id);
        if (card == null || companion == null)
        {
            throw new ChatException("She isn't here with you.", "not_together");
        }

        var stage = companion.StoryStage;
        var scene = scenes.QueueFire(scope, card, stage);
        if (scene == null && Rules is { } rules)
        {
            var talks = rules.Talks.Where(t => t.Stage <= stage && stage <= t.Until).ToList();
            if (talks.Count > 0)
            {
                post(talks[Stable($"{scope.ProfileId}/{state.RoadsWalked}/{scope.Data.Raids.Count}") % talks.Count]);
            }
        }

        state.Talked = true;
        scope.MarkDataDirty();
        return scene;
    }

    // ---------- the night ----------

    /// <summary>What lies about for the night: everything the player carries (any depth), and the camp's storage when at it.</summary>
    private List<(Item Item, string Where)> Around(TravelState state, PmcData? pmc)
    {
        var items = pmc?.Inventory?.Items ?? [];
        var equipment = pmc?.Inventory?.Equipment?.ToString();
        var found = new List<(Item, string)>();
        foreach (var container in items.Where(i => i.ParentId == equipment && CarriedSlots.Contains(i.SlotId)).ToList())
        {
            found.AddRange(Under(items, container.Id.ToString()).Select(i => (i, "carried")));
        }

        if (Here(state, On))
        {
            found.AddRange(Under(items, RootId.ToString()).Select(i => (i, "camp")));
        }

        return found;
    }

    private static List<Item> Under(List<Item> items, string root)
    {
        var byParent = items.Where(i => i.ParentId != null).ToLookup(i => i.ParentId!);
        var found = new List<Item>();
        var open = new Queue<string>([root]);
        while (open.Count > 0)
        {
            foreach (var child in byParent[open.Dequeue()])
            {
                found.Add(child);
                open.Enqueue(child.Id.ToString());
            }
        }

        return found;
    }

    private static bool In(List<string> tpls, Item item) => tpls.Contains(item.Template.ToString(), StringComparer.OrdinalIgnoreCase);

    private string ItemName(Item item) => itemHelper.GetItemName(item.Template) ?? "something";

    private static string Where(string where) => where == "camp" ? "at camp" : "carried";

    /// <summary>The fire: a lighter (kept) or matches (one used up), and fuel (one used up). What it would use.</summary>
    private (bool Ok, Item? Igniter, Item? Fuel, string Line) Fire(CampRules rules, List<(Item Item, string Where)> around)
    {
        var lighter = around.FirstOrDefault(a => In(rules.Fire.Kept, a.Item));
        var matches = around.FirstOrDefault(a => In(rules.Fire.UsedUp, a.Item));
        var fuel = around.FirstOrDefault(a => In(rules.Fire.Fuel, a.Item));
        var igniter = lighter.Item != null ? lighter : matches;
        if (igniter.Item != null && fuel.Item != null)
        {
            return (true, lighter.Item != null ? null : matches.Item, fuel.Item,
                $"{ItemName(igniter.Item)} ({Where(igniter.Where)}{(lighter.Item != null ? ", kept" : ", used up")}) and {ItemName(fuel.Item)} ({Where(fuel.Where)}, used up)");
        }

        return (false, null, null, igniter.Item == null && fuel.Item == null ? "No fire: you need matches or a lighter, and dry fuel."
            : igniter.Item == null ? $"{ItemName(fuel.Item!)}, but nothing to light it with: matches or a lighter."
            : $"{ItemName(igniter.Item)}, but nothing to burn: dry fuel.");
    }

    private (bool Ok, string Line) Bedding(CampRules rules, List<(Item Item, string Where)> around)
    {
        var bedding = around.Where(a => In(rules.Bedding.Tpl, a.Item)).ToList();
        var count = bedding.Sum(a => (int)(a.Item.Upd?.StackObjectsCount ?? 1));
        var need = Math.Max(1, rules.Bedding.Count);
        if (count >= need)
        {
            return (true, $"{need} × {ItemName(bedding[0].Item)} ({string.Join(", ", bedding.Select(b => Where(b.Where)).Distinct())}, kept)");
        }

        return (false, count == 0 ? $"No bedding: you need {need} × fleece fabric."
            : $"{count} × {ItemName(bedding[0].Item)}: you need {need}.");
    }

    private List<CampItemView> Shares(CampRules rules, List<(Item Item, string Where)> around) =>
        around.SelectMany(a => rules.Share.Where(s => In(s.Tpl, a.Item)).Take(1)
                .Select(s => new CampItemView { Id = a.Item.Id.ToString(), Tpl = a.Item.Template.ToString(), Name = ItemName(a.Item), Kind = s.Kind, Where = a.Where }))
            .GroupBy(v => (v.Tpl, v.Where)).Select(g => g.First()).ToList();

    private List<CampItemView> Meals(CampRules rules, List<(Item Item, string Where)> around) =>
        rules.Meal is not { } meal ? []
        : around.Where(a => meal.Parents.Any(p => MongoId.IsValidMongoId(p) && itemHelper.IsOfBaseclass(a.Item.Template, new MongoId(p)))
                            && !rules.Share.Any(s => In(s.Tpl, a.Item)))
            .Select(a => new CampItemView { Id = a.Item.Id.ToString(), Tpl = a.Item.Template.ToString(), Name = ItemName(a.Item), Kind = "food", Where = a.Where })
            .GroupBy(v => (v.Tpl, v.Where)).Select(g => g.First()).ToList();

    /// <summary>The camp page. Inside the profile's scope; null when camps are off, at home or on a road.</summary>
    public CampView? View(CompanionStore.ProfileScope scope, PmcData? pmc)
    {
        var state = scope.Data.Travel ?? new TravelState();
        if (!On || Rules is not { } rules || state.At == null || state.Road != null)
        {
            return null;
        }

        var around = Around(state, pmc);
        var fire = Fire(rules, around);
        var bedding = Bedding(rules, around);
        var together = TripState.Together(scope, travel.Enabled);
        var shares = together ? Shares(rules, around) : [];
        var stored = Stored(pmc).Count;
        var here = Here(state, On);
        return new CampView
        {
            Pitched = state.Camp == null ? null : travel.PlaceName(state.Camp.Place),
            Here = here,
            CanPitch = PitchRefusal(state, pmc) == null,
            PitchReason = PitchRefusal(state, pmc),
            CanStrike = StrikeRefusal(state, pmc) == null,
            StrikeReason = StrikeRefusal(state, pmc),
            Stored = stored,
            StorageLine = !here ? "" : rules.Lines.Storage,
            Fire = new CampNeedView { Ok = fire.Ok, Line = fire.Line },
            Bedding = new CampNeedView { Ok = bedding.Ok, Line = bedding.Line },
            Together = together,
            HerName = together ? TripState.Name(scope, travel.Enabled) : null,
            HerLine = together && rules.Lines.Her.Count > 0
                ? rules.Lines.Her[Math.Abs((int)(travel.Now(scope) / 60) + state.RoadsWalked) % rules.Lines.Her.Count]
                : null,
            Shares = shares,
            Meals = Meals(rules, around),
            Talked = state.Talked || state.Talk >= rules.TalkMessages,
            Conditions = rules.Conditions.Select(c => Condition(c, Ready(c, fire.Ok && bedding.Ok, together, state, rules, shared: false), together, fire.Ok, bedding.Ok)).ToList(),
            Earned = Views(rules, state.Conditions),
        };
    }

    private bool Ready(CampCondition condition, bool comfort, bool together, TravelState state, CampRules rules, bool shared) =>
        condition.Needs switch
        {
            Comfort => comfort,
            Her => together && (shared || state.Talked || state.Talk >= rules.TalkMessages),
            _ => false,
        };

    private static CampConditionView Condition(CampCondition c, bool ready, bool together, bool fire, bool bedding) => new()
    {
        Id = c.Id,
        Name = c.Name,
        Blurb = c.Blurb,
        Buff = c.Buff,
        Needs = c.Needs,
        Ready = ready,
        Why = ready ? null
            : c.Needs == Comfort ? !fire && !bedding ? "needs a fire and bedding" : !fire ? "needs a fire" : "needs bedding"
            : !together ? "needs her with you"
            : "share a drink or cigarettes with her, or talk by the fire",
    };

    /// <summary>The conditions named, as the client applies them.</summary>
    public static List<CampConditionView> Views(CampRules? rules, IEnumerable<string> ids) =>
        rules == null ? []
        : ids.Select(id => rules.Conditions.FirstOrDefault(c => c.Id == id)).OfType<CampCondition>()
            .Select(c => new CampConditionView { Id = c.Id, Name = c.Name, Blurb = c.Blurb, Buff = c.Buff, Needs = c.Needs, Ready = true }).ToList();

    /// <summary>What a camp night brought, for the card and for her.</summary>
    public sealed record Night(List<RoadResultLine> Lines, List<string> Told, bool HerWatch, bool Meal);

    /// <summary>
    /// The evening before a camp night: the fire lit and bedding laid (Rested), something shared or a talk with
    /// her (Medic's Watch), a meal, who keeps watch. Uses up what it takes, into the output, and sets the
    /// conditions for the next raid. Inside the profile's scope; checks before it changes anything.
    /// </summary>
    public Night Evening(CompanionStore.ProfileScope scope, MongoId sessionId, PmcData pmc, string? watch, string? shareId, string? mealId,
        ItemEventRouterResponse output)
    {
        var state = scope.Data.Travel ??= new TravelState();
        var lines = new List<RoadResultLine>();
        var told = new List<string>();
        if (!On || Rules is not { } rules)
        {
            return new Night(lines, told, false, false);
        }

        var around = Around(state, pmc);
        var together = TripState.Together(scope, travel.Enabled);
        var share = shareId is { Length: > 0 } ? Shares(rules, around).FirstOrDefault(s => s.Id == shareId) : null;
        if (shareId is { Length: > 0 } && (share == null || !together))
        {
            throw new ChatException(together ? "You don't have that with you any more." : "There's nobody to share it with.", "camp_share");
        }

        var meal = mealId is { Length: > 0 } ? Meals(rules, around).FirstOrDefault(m => m.Id == mealId) : null;
        if (mealId is { Length: > 0 } && meal == null)
        {
            throw new ChatException("You don't have that with you any more.", "camp_meal");
        }

        var fire = Fire(rules, around);
        var bedding = Bedding(rules, around);
        var random = new Random(Stable($"{scope.ProfileId}/{travel.Now(scope)}"));

        // What the evening uses up
        if (fire.Ok)
        {
            if (fire.Igniter != null)
            {
                Use(sessionId, pmc, fire.Igniter, output);
            }

            Use(sessionId, pmc, fire.Fuel!, output);
            lines.Add(new RoadResultLine { Text = $"A fire: {fire.Line}." });
        }

        if (share != null && around.FirstOrDefault(a => a.Item.Id.ToString() == share.Id).Item is { } shared)
        {
            var rule = rules.Share.FirstOrDefault(s => In(s.Tpl, shared))!;
            Use(sessionId, pmc, shared, output);
            lines.Add(new RoadResultLine { Text = $"Shared the {share.Name}." });
            if (rule.Her.Count > 0)
            {
                lines.Add(new RoadResultLine { Text = rule.Her[random.Next(rule.Her.Count)] });
            }

            if (rule.Told.Length > 0)
            {
                told.Add(rule.Told.Replace("{{item}}", share.Name));
            }
        }

        if (meal != null && around.FirstOrDefault(a => a.Item.Id.ToString() == meal.Id).Item is { } food)
        {
            Use(sessionId, pmc, food, output);
            lines.Add(new RoadResultLine { Text = $"Ate the {meal.Name}." });
        }

        // Who keeps watch: she does, and nothing comes; or the player does, and she sleeps, and her injury mends a little
        var herWatch = together && watch == "her";
        if (together && watch is "her" or "you")
        {
            var said = herWatch ? rules.Lines.HerWatch : rules.Lines.YourWatch;
            if (said.Count > 0)
            {
                lines.Add(new RoadResultLine { Text = said[random.Next(said.Count)] });
            }

            told.Add(herWatch ? rules.Lines.HerWatchTold : rules.Lines.YourWatchTold);
            if (!herWatch && runs.RestAtCamp(scope, sessionId.ToString()))
            {
                lines.Add(new RoadResultLine { Text = "She slept the night through. Her wound is a little better for it." });
            }
        }

        // The conditions for the next raid: tonight's, in place of any earlier night's
        state.Conditions = rules.Conditions
            .Where(c => Ready(c, fire.Ok && bedding.Ok, together, state, rules, share != null))
            .Select(c => c.Id).ToList();
        foreach (var c in rules.Conditions.Where(c => state.Conditions.Contains(c.Id)))
        {
            if (c.Told.Length > 0)
            {
                told.Add(c.Told);
            }
        }

        state.Talk = 0;
        state.Talked = false;
        scope.MarkDataDirty();
        logger.Info($"[Companions] Camp: the evening at {travel.PlaceName(state.At)}: fire {fire.Ok}, bedding {bedding.Ok}"
                    + $"{(share != null ? $", shared {share.Name}" : "")}{(meal != null ? $", ate {meal.Name}" : "")}"
                    + $"{(together ? $", {watch ?? "nobody"} on watch" : "")}; earned {(state.Conditions.Count == 0 ? "nothing" : string.Join(", ", state.Conditions))}.");
        return new Night(lines, told, herWatch, meal != null);
    }

    /// <summary>The morning card's lines for what the night earned.</summary>
    public List<RoadResultLine> Morning(TravelState state) =>
        Rules is not { } rules ? []
        : rules.Conditions.Where(c => state.Conditions.Contains(c.Id) && c.Morning.Length > 0)
            .Select(c => new RoadResultLine { Text = c.Morning }).ToList();

    /// <summary>A hash that is the same every run (string.GetHashCode isn't), never negative.</summary>
    private static int Stable(string text) => BitConverter.ToInt32(SHA1.HashData(Encoding.UTF8.GetBytes(text)), 0) & int.MaxValue;

    /// <summary>Takes one of a thing: a stack made one smaller, or the item gone with what is in it.</summary>
    private void Use(MongoId sessionId, PmcData pmc, Item item, ItemEventRouterResponse output)
    {
        var count = (int)(item.Upd?.StackObjectsCount ?? 1);
        if (count > 1)
        {
            item.Upd!.StackObjectsCount = count - 1;
            output.ProfileChanges[sessionId].Items!.ChangedItems!.Add(item);
            return;
        }

        carry.Remove(sessionId, pmc, item, output);
    }
}
