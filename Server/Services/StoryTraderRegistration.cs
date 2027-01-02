using System.Reflection;
using System.Text.Json.Serialization;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Modding.Custom;
using SPTarkov.Server.Core.Utils;
using SPTCompanions.Server.Config;
using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

/// <summary>
/// An item of the character's own (trader/items.json): a copy of a game item under a new id and
/// name, for things a quest hands out that have to be that one thing, like a cigarette pack with a
/// name written on it.
/// </summary>
public record StoryItem
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";

    /// <summary>The game item it looks and behaves like.</summary>
    [JsonPropertyName("copyOf")] public string CopyOf { get; set; } = "";

    /// <summary>
    /// Another game item whose model, size, weight and sound it has instead (optional): something that looks
    /// like a med kit and can't be used as one.
    /// </summary>
    [JsonPropertyName("looksLike")] public string? LooksLike { get; set; }

    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("shortName")] public string ShortName { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";

    /// <summary>
    /// A quest item: it is picked up in a raid into the quest pouch, can't be dropped or sold, and is
    /// only good for handing in. Where it lies is in db/CustomLootspawns.
    /// </summary>
    [JsonPropertyName("questItem")] public bool QuestItem { get; set; }
}

/// <summary>
/// Adds story characters that are also traders to the game: the trader, what they sell, their quests
/// and the texts for all of it. Runs right after SPT registers its own traders, so the trader exists
/// before any profile is loaded. All data comes from the card's trader/ folder.
/// </summary>
[Injectable(TypePriority = OnLoadOrder.TraderRegistration + 1)]
public class StoryTraderRegistration(
    ISptLogger<StoryTraderRegistration> logger,
    CharacterCatalog characters,
    TraderAvatarService avatars,
    JsonUtil jsonUtil,
    TimeUtil timeUtil,
    TraderConfig traderConfig,
    RagfairConfig ragfairConfig,
    TradersTable tradersTable,
    TemplateTable templateTable,
    LocaleTable localeTable,
    CustomItemService customItems,
    WTTServerCommonLib.WTTServerCommonLib wtt) : IOnLoad
{
    public async Task OnLoadAsync(CancellationToken cancellationToken)
    {
        foreach (var card in characters.All.Where(c => !string.IsNullOrWhiteSpace(c.TraderId)))
        {
            try
            {
                Register(card);
            }
            catch (Exception ex)
            {
                logger.Error($"[Companions] Could not add {card.Name} as a trader: {ex}");
            }
        }

        foreach (var card in characters.All.Where(c => c.Travel?.Road?.PostTrader is { Length: > 0 }))
        {
            try
            {
                RegisterPost(card);
            }
            catch (Exception ex)
            {
                logger.Error($"[Companions] Could not add the roadside post as a trader: {ex}");
            }
        }

        await AddPlaces();
        await AddHeads();
    }

    /// <summary>
    /// The places and things her quests need in the maps: zones to leave something at (db/CustomQuestZones)
    /// and quest items lying where the story says they are (db/CustomLootspawns), both next to the DLL.
    /// WTT-ServerCommonLib reads them, and its client half creates the zones in the raid.
    /// </summary>
    private async Task AddPlaces()
    {
        try
        {
            var mod = Assembly.GetExecutingAssembly();
            await wtt.CustomQuestZoneService.CreateCustomQuestZones(mod);
            await wtt.CustomLootspawnService.CreateCustomLootSpawns(mod);
        }
        catch (Exception ex)
        {
            logger.Error($"[Companions] Could not add the story's places to the maps: {ex}");
        }
    }

    /// <summary>
    /// Her own head (db/CustomHeads), when its bundle is in the mod's folder. It comes from COD Head Pack 1 but has an
    /// id of ours: Female PMC Voice gives any head of that pack it finds, by id, to the other USEC bots with her voice.
    /// Without it she wears the card's stand-in under a mask, so the head must not be known to the game when there is
    /// nothing to draw it with.
    /// </summary>
    private async Task AddHeads()
    {
        try
        {
            var folder = CompanionConfigRegistration.ModFolder;
            foreach (var file in Directory.Exists(System.IO.Path.Combine(folder, "db", "CustomHeads"))
                         ? Directory.GetFiles(System.IO.Path.Combine(folder, "db", "CustomHeads"), "*.json") : [])
            {
                var heads = await jsonUtil.DeserializeFromFileAsync<Dictionary<string, WTTServerCommonLib.Models.CustomHeadConfig>>(file) ?? [];
                if (heads.Values.FirstOrDefault(head => !File.Exists(System.IO.Path.Combine(folder, "bundles", head.Path))) is { } missing)
                {
                    logger.Warning($"[Companions] Her own head isn't in the mod's folder (bundles/{missing.Path}); she wears a mask.");
                    return;
                }
            }

            await wtt.CustomHeadService.CreateCustomHeads(Assembly.GetExecutingAssembly());
            foreach (var card in characters.All.Where(c => c.Appearance != null))
            {
                logger.Info(templateTable.Customization.ContainsKey(card.Appearance!.Head)
                    ? $"[Companions] {card.Name} has her own head."
                    : $"[Companions] {card.Name}'s own head wasn't added; she wears a mask.");
            }
        }
        catch (Exception ex)
        {
            logger.Error($"[Companions] Could not add her head, so she wears a mask: {ex}");
        }
    }

    private void Register(CharacterCard card)
    {
        var traderBase = Read<TraderBase>(card, "trader/base.json");
        var assort = Read<TraderAssort>(card, "trader/assort.json");
        if (traderBase == null || assort == null)
        {
            logger.Warning($"[Companions] {card.Name} has a trader id but no trader data; not added as a trader.");
            return;
        }

        if (traderBase.Id.ToString() != card.TraderId)
        {
            logger.Warning($"[Companions] {card.Name}: traderId in card.json does not match trader/base.json; not added as a trader.");
            return;
        }

        // Her own items first: her stock and her quests refer to them
        var itemTexts = AddItems(card);

        var trader = new Trader
        {
            Base = traderBase,
            Assort = assort,
            QuestAssort = ReadQuestAssort(card),
            Dialogue = [],
        };
        if (!tradersTable.TryAdd(traderBase.Id, trader))
        {
            logger.Warning($"[Companions] A trader with {card.Name}'s id already exists; not added again.");
            return;
        }

        // Restock every one to two hours, and let the flea market see the trader's offers
        traderConfig.UpdateTime.Add(new UpdateTime
        {
            TraderId = traderBase.Id,
            Seconds = new MinMax<int>(timeUtil.GetHoursAsSeconds(1), timeUtil.GetHoursAsSeconds(2)),
        });
        ragfairConfig.Traders.TryAdd(traderBase.Id, true);

        if (!string.IsNullOrWhiteSpace(traderBase.Avatar))
        {
            avatars.Register(card, traderBase.Avatar);
        }

        var quests = Read<Dictionary<MongoId, Quest>>(card, "trader/quests.json") ?? [];
        avatars.RegisterQuestImages(card, quests.Values);
        foreach (var (id, quest) in quests)
        {
            if (!templateTable.Quests.TryAdd(id, quest))
            {
                logger.Warning($"[Companions] Quest {id} already exists; {card.Name}'s version was not added.");
            }
        }

        AddLocale(card, itemTexts);
        logger.Info($"[Companions] {card.Name} is trading: {assort.Items?.Count ?? 0} offers, {quests.Count} quest(s).");
    }

    /// <summary>
    /// The roadside post (travel's road): a trader of its own from road/trader/, open only while the
    /// player is at a post (travel switches it on and off in the save). Not on the flea market. Its
    /// photo is road/trader/avatar.png when the card ships one; otherwise the url in its base.json is
    /// left to whatever serves it already.
    /// </summary>
    private void RegisterPost(CharacterCard card)
    {
        var traderBase = Read<TraderBase>(card, "road/trader/base.json");
        var assort = Read<TraderAssort>(card, "road/trader/assort.json");
        if (traderBase == null || assort == null)
        {
            logger.Warning("[Companions] road.json names a roadside post trader but road/trader/ has no trader data; no post trader.");
            return;
        }

        if (traderBase.Id.ToString() != card.Travel!.Road!.PostTrader)
        {
            logger.Warning("[Companions] road.json's postTrader doesn't match road/trader/base.json; no post trader.");
            return;
        }

        var trader = new Trader
        {
            Base = traderBase,
            Assort = assort,
            QuestAssort = new Dictionary<string, Dictionary<MongoId, MongoId>> { ["started"] = [], ["success"] = [], ["fail"] = [] },
            Dialogue = [],
        };
        if (!tradersTable.TryAdd(traderBase.Id, trader))
        {
            logger.Warning("[Companions] A trader with the roadside post's id already exists; not added again.");
            return;
        }

        traderConfig.UpdateTime.Add(new UpdateTime
        {
            TraderId = traderBase.Id,
            Seconds = new MinMax<int>(timeUtil.GetHoursAsSeconds(1), timeUtil.GetHoursAsSeconds(2)),
        });

        if (!string.IsNullOrWhiteSpace(traderBase.Avatar))
        {
            avatars.RegisterShipped(card, traderBase.Avatar, "road/trader/avatar.png", "post.shipped-trader.png");
        }

        AddLocale(card, [], "road/trader/locale.json");
        logger.Info($"[Companions] The roadside post is trading: {assort.Items?.Count ?? 0} offers.");
    }

    /// <summary>
    /// Names and quest texts. Locales are loaded lazily, so they are added through a transformer that
    /// runs every time a language is read. Only English is written so far; it is used for every language.
    /// </summary>
    private void AddLocale(CharacterCard card, Dictionary<string, string> itemTexts, string path = "trader/locale.json")
    {
        var texts = Read<Dictionary<string, string>>(card, path) ?? [];
        foreach (var (key, text) in itemTexts)
        {
            texts[key] = text;
        }

        if (texts.Count == 0)
        {
            return;
        }

        foreach (var (_, language) in localeTable.Global)
        {
            language.AddTransformer(loaded =>
            {
                if (loaded != null)
                {
                    foreach (var (key, text) in texts)
                    {
                        loaded[key] = text;
                    }
                }

                return loaded;
            });
        }
    }

    /// <summary>
    /// Offers that only appear once a quest is started or completed (trader/questassort.json, offer
    /// id -> quest id, in the game's own format). The three tables always exist, as SPT expects.
    /// </summary>
    private Dictionary<string, Dictionary<MongoId, MongoId>> ReadQuestAssort(CharacterCard card)
    {
        var unlocks = Read<Dictionary<string, Dictionary<MongoId, MongoId>>>(card, "trader/questassort.json") ?? [];
        foreach (var status in new[] { "started", "success", "fail" })
        {
            unlocks.TryAdd(status, []);
        }

        return unlocks;
    }

    /// <summary>
    /// Makes the character's own items (trader/items.json). Each is a copy of a game item, so it needs
    /// nothing on the client. They can't be sold on the flea market and have no handbook price, which
    /// also keeps them off her loot runs' wish list. Returns their names, for every language.
    /// </summary>
    private Dictionary<string, string> AddItems(CharacterCard card)
    {
        var texts = new Dictionary<string, string>();
        foreach (var item in Read<List<StoryItem>>(card, "trader/items.json") ?? [])
        {
            if (!templateTable.Items.TryGetValue(item.CopyOf, out var original))
            {
                logger.Warning($"[Companions] {card.Name}'s item '{item.Name}' copies an item that doesn't exist; not added.");
                continue;
            }

            var properties = item.QuestItem
                ? new TemplateItemProperties { CanSellOnRagfair = false, QuestItem = true, DiscardLimit = -1, BackgroundColor = "yellow" }
                : new TemplateItemProperties { CanSellOnRagfair = false };
            if (item.LooksLike != null)
            {
                if (templateTable.Items.TryGetValue(item.LooksLike, out var model) && model.Properties is { } look)
                {
                    properties.Prefab = look.Prefab;
                    properties.Width = look.Width;
                    properties.Height = look.Height;
                    properties.Weight = look.Weight;
                    properties.ItemSound = look.ItemSound;
                }
                else
                {
                    logger.Warning($"[Companions] {card.Name}'s item '{item.Name}' looks like an item that doesn't exist; it looks like the one it copies.");
                }
            }

            var handbook = templateTable.Handbook.Items.FirstOrDefault(entry => entry.Id == original.Id);
            var result = customItems.CreateItemFromClone(new NewItemFromCloneDetails
            {
                ItemTplToClone = original.Id,
                NewId = item.Id,
                NewItemName = $"companions_{card.Id}_{item.Id}",
                ParentId = original.Parent,
                OverrideProperties = properties,
                AddToHandbook = handbook != null,
                HandbookParentId = handbook?.ParentId.ToString() ?? "",
                HandbookPriceRoubles = 0,
                AddToFleaPriceDb = false,
                Locales = new() { ["en"] = new LocaleDetails { Name = item.Name, ShortName = item.ShortName, Description = item.Description } },
            }, Assembly.GetExecutingAssembly());
            if (result.Success != true)
            {
                logger.Warning($"[Companions] Could not add {card.Name}'s item '{item.Name}': {string.Join("; ", result.Errors ?? [])}");
                continue;
            }

            texts[$"{item.Id} Name"] = item.Name;
            texts[$"{item.Id} ShortName"] = item.ShortName;
            texts[$"{item.Id} Description"] = item.Description;
        }

        return texts;
    }

    private T? Read<T>(CharacterCard card, string path) where T : class
    {
        var json = characters.ReadText(card.Id, path);
        return json == null ? null : jsonUtil.Deserialize<T>(json);
    }
}
