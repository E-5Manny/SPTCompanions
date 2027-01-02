using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.ItemEvent;
using SPTarkov.Server.Core.Utils;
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
    ItemHelper itemHelper,
    JsonUtil jsonUtil)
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
    /// Sitting down by the fire with her: from here her chat offers the fire talks (what the player has with them that
    /// she has something to say about, her fire scene when one is due for her stage, then the written talks not had
    /// yet; a few at a time). Lasts the evening.
    /// </summary>
    public void Sit(CompanionStore.ProfileScope scope)
    {
        var state = Evening(scope, out _);
        state.ByFire = true;
        scope.MarkDataDirty();
    }

    /// <summary>By the fire, what can be talked about; null when not sitting by it with her.</summary>
    public FireTalkView? Fire(CompanionStore.ProfileScope scope)
    {
        var state = scope.Data.Travel;
        if (!On || Rules is not { } rules || state is not { ByFire: true } || state.At == null || state.Road != null
            || !TripState.Together(scope, travel.Enabled) || Card(scope) is not { } found)
        {
            return null;
        }

        var (card, companion) = found;
        var options = ItemScenes(scope, state, card, companion)
            .Select(s => new SceneChoiceView { Id = ItemScene + s.Scene.Id, Text = s.Scene.Trigger.Text }).ToList();
        if (scenes.NextFire(scope, card, companion.StoryStage) != null)
        {
            options.Add(new SceneChoiceView { Id = FireScene, Text = rules.Lines.FireScene });
        }

        options.AddRange(Talks(rules, state, companion.StoryStage).Select(t => new SceneChoiceView { Id = t.Id, Text = t.You }));
        options = options.Take(Math.Max(1, rules.Offered)).ToList();
        return new FireTalkView { Options = options, Line = options.Count == 0 ? rules.Lines.FireDone : "" };
    }

    /// <summary>The option picked for a fire scene.</summary>
    public const string FireScene = "scene";

    /// <summary>The option picked for a scene about a thing: this, then the scene's id.</summary>
    public const string ItemScene = "item:";

    /// <summary>The scenes about things the player has with them now, each with the item it would use.</summary>
    private List<(StoryScene Scene, Item Item)> ItemScenes(CompanionStore.ProfileScope scope, TravelState state, CharacterCard card, Companion companion)
    {
        var open = scenes.ItemScenes(scope, card, companion.StoryStage);
        if (open.Count == 0)
        {
            return [];
        }

        var around = Around(state, profileHelper.GetPmcProfile(new MongoId(scope.ProfileId)));
        return open.Select(s => (Scene: s, around.FirstOrDefault(a => In(s.Trigger.Items, a.Item)).Item)).Where(s => s.Item != null).ToList();
    }

    /// <summary>
    /// A talk by the fire: "scene" lines up her fire scene, "item:..." a scene about a thing the player has (used up
    /// when the scene says so: <paramref name="changes"/>, in the game's item event format); the caller begins them. A
    /// written talk's id posts it through <paramref name="post"/>. Either way the evening counts as talked. Returns the
    /// scene's id, or null.
    /// </summary>
    public string? Talk(CompanionStore.ProfileScope scope, string id, Action<CampTalk> post, out JsonNode? changes)
    {
        changes = null;
        var state = Evening(scope, out var found);
        var (card, companion) = found;
        var rules = Rules!;
        string? scene = null;
        if (id == FireScene)
        {
            scene = scenes.QueueFire(scope, card, companion.StoryStage)
                    ?? throw new ChatException("There's nothing more of that tonight.", "fire_gone");
        }
        else if (id.StartsWith(ItemScene, StringComparison.Ordinal))
        {
            var (picked, item) = ItemScenes(scope, state, card, companion).FirstOrDefault(s => ItemScene + s.Scene.Id == id);
            if (picked == null)
            {
                throw new ChatException("You don't have that with you any more.", "fire_gone");
            }

            scenes.QueuePicked(scope, card, picked);
            scene = picked.Id;
            if (picked.Trigger.UsedUp)
            {
                var session = new MongoId(scope.ProfileId);
                var pmc = profileHelper.GetPmcProfile(session)!;
                var output = RoadService.Output(scope.ProfileId, pmc);
                Use(session, pmc, item, output);
                changes = JsonNode.Parse(jsonUtil.Serialize(new Dictionary<string, object> { ["items"] = output.ProfileChanges[session].Items! })!);
            }

            logger.Info($"[Companions] Camp: {picked.Id} by the fire, over the {ItemName(item)}{(picked.Trigger.UsedUp ? " (used up)" : "")}.");
        }
        else
        {
            var talk = Talks(rules, state, companion.StoryStage).FirstOrDefault(t => t.Id == id)
                       ?? throw new ChatException("You've talked about that already.", "fire_gone");
            state.TalksUsed.Add(talk.Id);
            post(talk);
        }

        state.ByFire = true;
        state.Talked = true;
        scope.MarkDataDirty();
        return scene;
    }

    /// <summary>
    /// Shares a drink or cigarettes with her now, by the fire: one of it is used up, she answers in her chat (the
    /// player handing it over, her line), and the night with her earns Medic's Watch. Once an evening.
    /// </summary>
    public void Share(CompanionStore.ProfileScope scope, MongoId sessionId, PmcData pmc, string itemId, ItemEventRouterResponse output)
    {
        var state = Evening(scope, out var found);
        var (_, companion) = found;
        var rules = Rules!;
        if (state.Shared != null)
        {
            throw new ChatException($"You've already shared the {state.Shared} with her tonight.", "camp_share");
        }

        var around = Around(state, pmc);
        var view = Shares(rules, around).FirstOrDefault(v => v.Id == itemId);
        var item = view == null ? null : around.FirstOrDefault(a => a.Item.Id.ToString() == itemId).Item;
        if (view == null || item == null)
        {
            throw new ChatException("You don't have that with you any more.", "camp_share");
        }

        var rule = rules.Share.First(r => In(r.Tpl, item));
        Use(sessionId, pmc, item, output);
        var random = new Random(Stable($"{scope.ProfileId}/{travel.Now(scope)}/{view.Tpl}"));
        var line = rule.Her.Count > 0 ? rule.Her[random.Next(rule.Her.Count)].Replace("{{item}}", view.Name) : "";
        state.Shared = view.Name;
        state.SharedTpl = view.Tpl;
        state.SharedLine = line;
        state.SharedTold = rule.Told.Length > 0 ? rule.Told.Replace("{{item}}", view.Name) : null;

        // In her chat, so she remembers it: the player handing it over, and what she did
        var chat = scope.Chat(companion.Id);
        var give = (rule.Give is { Length: > 0 } g ? g : "*Pass her the {{item}}.*").Replace("{{item}}", view.Name);
        chat.Messages.Add(Scripted(ChatRoles.User, give));
        if (line.Length > 0)
        {
            chat.Messages.Add(Scripted(ChatRoles.Companion, line));
        }

        scope.MarkChatDirty(companion.Id);
        scope.MarkDataDirty();
        logger.Info($"[Companions] Camp: shared the {view.Name} with her at {travel.PlaceName(state.At)}.");
    }

    private static ChatMessage Scripted(string role, string text) => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        Role = role,
        Text = text,
        Scripted = true,
        CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
    };

    /// <summary>The written talks for her stage not had yet on this save, in the order they are written.</summary>
    private static List<CampTalk> Talks(CampRules rules, TravelState state, int stage) =>
        rules.Talks.Where(t => t.Stage <= stage && stage <= t.Until && !state.TalksUsed.Contains(t.Id)).ToList();

    /// <summary>The story character and her card, when she is the loot runs' character.</summary>
    private (CharacterCard Card, Companion Companion)? Card(CompanionStore.ProfileScope scope)
    {
        var card = kits.Owner;
        var companion = card == null ? null : scope.Data.Companions.FirstOrDefault(c => c.BuiltIn == card.Id);
        return card == null || companion == null ? null : (card, companion);
    }

    /// <summary>The evening with her away, off the road: refused otherwise.</summary>
    private TravelState Evening(CompanionStore.ProfileScope scope, out (CharacterCard Card, Companion Companion) found)
    {
        var state = scope.Data.Travel ??= new TravelState();
        if (!On || Rules == null || !TripState.Together(scope, travel.Enabled) || state.At == null || state.Road != null
            || Card(scope) is not { } card)
        {
            throw new ChatException("She isn't here with you.", "not_together");
        }

        found = card;
        return state;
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
            Shared = together ? state.Shared : null,
            SharedTpl = together ? state.SharedTpl : null,
            SharedLine = together ? state.SharedLine : null,
            Conditions = rules.Conditions.Select(c => Condition(c, Ready(c, fire.Ok && bedding.Ok, together, state, rules), together, fire.Ok, bedding.Ok)).ToList(),
            Earned = Views(rules, state.Conditions),
        };
    }

    private bool Ready(CampCondition condition, bool comfort, bool together, TravelState state, CampRules rules) =>
        condition.Needs switch
        {
            Comfort => comfort,
            Her => together && (state.Shared != null || state.Talked || state.Talk >= rules.TalkMessages),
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

    /// <summary>
    /// What a camp night brought, for the card and for her. Who kept watch comes on its own, because a night
    /// about the watch (<see cref="RoadEncounter.Watch"/>) tells that itself: see <see cref="Watched"/>.
    /// </summary>
    public sealed record Night(List<RoadResultLine> Lines, List<string> Told, bool HerWatch, bool Meal,
        string? WatchLine = null, string? WatchTold = null, bool Mended = false)
    {
        /// <summary>Adds how the watch went to the lines and to what she is told.</summary>
        public void Watched(bool toldByTheCard)
        {
            if (!toldByTheCard)
            {
                if (WatchLine is { Length: > 0 })
                {
                    Lines.Add(new RoadResultLine { Text = WatchLine });
                }

                if (WatchTold is { Length: > 0 })
                {
                    Told.Add(WatchTold);
                }
            }

            if (Mended)
            {
                Lines.Add(new RoadResultLine
                {
                    Text = toldByTheCard ? "Her wound is a little better for the rest." : "She slept the night through. Her wound is a little better for it.",
                });
            }
        }
    }

    /// <summary>
    /// The evening before a camp night: the fire lit and bedding laid (Rested), something shared or a talk with
    /// her (Medic's Watch), a meal, who keeps watch. Uses up what it takes, into the output, and sets the
    /// conditions for the next raid. Inside the profile's scope; checks before it changes anything.
    /// </summary>
    public Night Evening(CompanionStore.ProfileScope scope, MongoId sessionId, PmcData pmc, string? watch, string? mealId,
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

        if (together && state.Shared != null)
        {
            lines.Add(new RoadResultLine { Text = $"Shared the {state.Shared} with her by the fire." });
            if (state.SharedTold is { Length: > 0 } sharedTold)
            {
                told.Add(sharedTold);
            }
        }

        if (meal != null && around.FirstOrDefault(a => a.Item.Id.ToString() == meal.Id).Item is { } food)
        {
            Use(sessionId, pmc, food, output);
            lines.Add(new RoadResultLine { Text = $"Ate the {meal.Name}." });
        }

        // Who keeps watch: she does, and nothing comes; or the player does, and she sleeps, and her injury mends a little
        var herWatch = together && watch == "her";
        string? watchLine = null, watchTold = null;
        var mended = false;
        if (together && watch is "her" or "you")
        {
            var said = herWatch ? rules.Lines.HerWatch : rules.Lines.YourWatch;
            watchLine = said.Count > 0 ? said[random.Next(said.Count)] : null;
            watchTold = herWatch ? rules.Lines.HerWatchTold : rules.Lines.YourWatchTold;
            mended = !herWatch && runs.RestAtCamp(scope, sessionId.ToString());
        }

        // The conditions for the next raid: tonight's, in place of any earlier night's
        state.Conditions = rules.Conditions
            .Where(c => Ready(c, fire.Ok && bedding.Ok, together, state, rules))
            .Select(c => c.Id).ToList();
        foreach (var c in rules.Conditions.Where(c => state.Conditions.Contains(c.Id)))
        {
            if (c.Told.Length > 0)
            {
                told.Add(c.Told);
            }
        }

        var sharedName = state.Shared;
        state.EndEvening();
        scope.MarkDataDirty();
        logger.Info($"[Companions] Camp: the evening at {travel.PlaceName(state.At)}: fire {fire.Ok}, bedding {bedding.Ok}"
                    + $"{(sharedName != null ? $", shared {sharedName}" : "")}{(meal != null ? $", ate {meal.Name}" : "")}"
                    + $"{(together ? $", {watch ?? "nobody"} on watch" : "")}; earned {(state.Conditions.Count == 0 ? "nothing" : string.Join(", ", state.Conditions))}.");
        return new Night(lines, told, herWatch, meal != null, watchLine, watchTold, mended);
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
