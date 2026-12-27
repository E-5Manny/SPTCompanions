using System.Reflection;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Modding.Custom;
using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

/// <summary>
/// At load, what the camp needs in the game's own data: the storage container (a copy of a game container
/// under an id of our own, one grid with no filters), and a buff set per camp condition in the globals the
/// client is sent, so the client can put it on the player at a raid's start by name, with no item.
/// </summary>
[Injectable(TypePriority = OnLoadOrder.TraderRegistration + 2)]
public class CampRegistration(
    ISptLogger<CampRegistration> logger,
    CharacterCatalog characters,
    TemplateTable templateTable,
    GlobalTable globals,
    CustomItemService customItems) : IOnLoad
{
    /// <summary>Longer than any raid: a condition lasts until the raid is over.</summary>
    private const double RaidLong = 14400;

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        var rules = characters.All.FirstOrDefault(c => c.Travel?.Road?.Camp != null)?.Travel?.Road?.Camp;
        if (rules == null)
        {
            return Task.CompletedTask;
        }

        try
        {
            AddStorage(rules.Storage);
        }
        catch (Exception ex)
        {
            logger.Error($"[Companions] Could not add the camp's storage: {ex}");
        }

        try
        {
            AddBuffs(rules);
        }
        catch (Exception ex)
        {
            logger.Error($"[Companions] Could not add the camp's conditions: {ex}");
        }

        return Task.CompletedTask;
    }

    private void AddStorage(CampStorage storage)
    {
        if (!MongoId.IsValidMongoId(storage.Id) || !templateTable.Items.TryGetValue(storage.CopyOf, out var original))
        {
            logger.Warning("[Companions] The camp's storage copies an item that doesn't exist; no camp storage.");
            return;
        }

        var result = customItems.CreateItemFromClone(new NewItemFromCloneDetails
        {
            ItemTplToClone = original.Id,
            NewId = storage.Id,
            NewItemName = $"companions_camp_{storage.Id}",
            ParentId = original.Parent,
            OverrideProperties = new TemplateItemProperties { CanSellOnRagfair = false },
            AddToHandbook = false,
            HandbookPriceRoubles = 0,
            AddToFleaPriceDb = false,
            Locales = new() { ["en"] = new LocaleDetails { Name = storage.Name, ShortName = storage.ShortName, Description = storage.Description } },
        }, Assembly.GetExecutingAssembly());
        if (result.Success != true || !templateTable.Items.TryGetValue(storage.Id, out var made) || made.Properties == null)
        {
            logger.Warning($"[Companions] Could not add the camp's storage: {string.Join("; ", result.Errors ?? [])}");
            return;
        }

        // One grid of its own size, taking anything (a grid's id must be its own, not the original's)
        var grid = original.Properties?.Grids?.FirstOrDefault();
        made.Properties.Grids =
        [
            new Grid
            {
                Id = $"{storage.Id[..20]}0001",
                Name = grid?.Name ?? "main",
                Parent = storage.Id,
                Prototype = grid?.Prototype ?? "55d329c24bdc2d892f8b4567",
                Properties = new GridProperties
                {
                    CellsH = storage.CellsH,
                    CellsV = storage.CellsV,
                    Filters = [],
                    MinCount = 0,
                    MaxCount = 0,
                    MaxWeight = 0,
                    IsSortingTable = false,
                },
            },
        ];
        logger.Info($"[Companions] Added the camp's storage ({storage.CellsH}×{storage.CellsV}).");
    }

    private void AddBuffs(CampRules rules)
    {
        var buffs = globals.Configuration?.Health?.Effects?.Stimulator?.Buffs;
        if (buffs == null)
        {
            logger.Warning("[Companions] The game's globals have no stimulant buffs; camp conditions won't apply.");
            return;
        }

        foreach (var condition in rules.Conditions.Where(c => c.Buff.Length > 0))
        {
            buffs[condition.Buff] = condition.Buffs.Select(b => new SPTarkov.Server.Core.Models.Spt.Tables.Globals.StimulatorBuff
            {
                BuffType = b.Type,
                Value = b.Value,
                Chance = 1,
                Delay = 1,
                Duration = RaidLong,
                AbsoluteValue = true,
                SkillName = "",
            }).ToList();
        }

        logger.Info($"[Companions] Added the camp's conditions: {string.Join(", ", rules.Conditions.Select(c => c.Buff))}.");
    }
}
