using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;
using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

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
    LocaleTable localeTable) : IOnLoad
{
    public Task OnLoadAsync(CancellationToken cancellationToken)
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

        return Task.CompletedTask;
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

        var trader = new Trader
        {
            Base = traderBase,
            Assort = assort,
            QuestAssort = new() { { "Started", new() }, { "Success", new() }, { "Fail", new() } },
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
        foreach (var (id, quest) in quests)
        {
            if (!templateTable.Quests.TryAdd(id, quest))
            {
                logger.Warning($"[Companions] Quest {id} already exists; {card.Name}'s version was not added.");
            }
        }

        AddLocale(card);
        logger.Info($"[Companions] {card.Name} is trading: {assort.Items?.Count ?? 0} offers, {quests.Count} quest(s).");
    }

    /// <summary>
    /// Names and quest texts. Locales are loaded lazily, so they are added through a transformer that
    /// runs every time a language is read. Only English is written so far; it is used for every language.
    /// </summary>
    private void AddLocale(CharacterCard card)
    {
        var texts = Read<Dictionary<string, string>>(card, "trader/locale.json");
        if (texts == null || texts.Count == 0)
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

    private T? Read<T>(CharacterCard card, string path) where T : class
    {
        var json = characters.ReadText(card.Id, path);
        return json == null ? null : jsonUtil.Deserialize<T>(json);
    }
}
