using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Commerce;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Helpers.Traders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Inventory;
using SPTarkov.Server.Core.Models.Eft.ItemEvent;
using SPTarkov.Server.Core.Models.Eft.Quests;
using SPTarkov.Server.Core.Models.Eft.Trade;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Inventory;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;
using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

/// <summary>
/// Travel: away from home the player trades from what they carry. While a trade with a trader is being
/// worked through for a player who is away, what the server would put in the stash (a purchase, the
/// money from a sale) goes into their backpack, rig, pockets or secure container instead, and money is
/// only taken from there. A purchase that doesn't fit is refused; sale money that doesn't fit goes home
/// to the stash rather than being lost. The patches in <c>CarryTradePatches</c> open and close the trade.
/// </summary>
[Injectable(InjectionType.Singleton)]
public class CarryTradeService(
    ISptLogger<CarryTradeService> logger,
    TravelService travel,
    InventoryHelper inventoryHelper,
    ItemHelper itemHelper,
    HandbookHelper handbookHelper,
    TraderHelper traderHelper,
    PaymentHelper paymentHelper,
    TemplateTable templates,
    HttpResponseUtil httpResponseUtil)
{
    /// <summary>The containers a player carries, in the order things are put into them.</summary>
    private static readonly string[] Carried = ["Backpack", "TacticalVest", "Pockets", "SecuredContainer"];

    // The trade being worked through on this thread, for a player who is away. Trades are handled one
    // request at a time and never wait on anything, so a thread-static is enough.
    [ThreadStatic] private static PmcData? _trading;
    [ThreadStatic] private static bool _moneyMayGoHome;

    // An order from a trader away (OrderService): what the purchase adds is kept here for the trader's
    // messenger instead of going into the stash
    [ThreadStatic] private static List<List<Item>>? _ordered;

    // ---------- the trade ----------

    /// <summary>A trade starts: true (and the trade is carried) when the player is away.</summary>
    public bool Begin(PmcData pmc)
    {
        _trading = null;
        _moneyMayGoHome = false;
        if (Id(pmc) is not { } id || (!travel.IsAway(id) && !travel.OnRoad(id)))
        {
            return false;
        }

        _trading = pmc;
        return true;
    }

    public void End()
    {
        _trading = null;
        _moneyMayGoHome = false;
    }

    private static bool Carrying(PmcData? pmc) => pmc != null && ReferenceEquals(_trading, pmc);

    /// <summary>An order starts: the purchase's items are kept back (see <see cref="EndOrder"/>), not placed.</summary>
    public void BeginOrder() => _ordered = [];

    /// <summary>The order is over: the items the purchase made, each with its parts, as the trade helper split them.</summary>
    public List<List<Item>> EndOrder()
    {
        var items = _ordered ?? [];
        _ordered = null;
        return items;
    }

    /// <summary>Whether a trader can be traded with from where this player is (always, with travel off).</summary>
    public bool TraderHere(MongoId sessionId, string? traderId) =>
        !travel.Enabled || traderId == null || travel.TraderHere(traderId, travel.At(sessionId.ToString()), travel.AtPost(sessionId.ToString()));

    // ---------- what the patches ask ----------

    /// <summary>
    /// In place of adding items to the stash during a carried trade: into the carried containers, all
    /// or nothing. False when this isn't a carried trade, or for sale money that didn't fit, which then
    /// goes to the stash the usual way.
    /// </summary>
    public bool AddToCarried(MongoId sessionId, AddItemsDirectRequest request, PmcData pmc, ItemEventRouterResponse output)
    {
        if (_ordered != null)
        {
            Keep(request, output);
            return true;
        }

        if (!Carrying(pmc))
        {
            return false;
        }

        var groups = request.ItemsWithModsToAdd?.ToList() ?? [];
        var grids = Grids(pmc);
        var places = new List<(List<Item> Items, Item Container, string Grid, FindSlotResult Slot)>();
        foreach (var group in groups)
        {
            if (Fit(grids, group) is not { } place)
            {
                if (_moneyMayGoHome)
                {
                    logger.Info("[Companions] Travel: no room on the player for the money; it goes to the stash.");
                    return false;
                }

                httpResponseUtil.AppendErrorToOutput(output, "There's no room for that in what you're carrying.", BackendErrorCodes.NotEnoughSpace);
                return true;
            }

            places.Add((group, place.Container, place.Grid, place.Slot));
        }

        foreach (var (items, container, grid, slot) in places)
        {
            var root = items[0];
            root.ParentId = container.Id;
            root.SlotId = grid;
            root.Location = new ItemLocationOrIndex(new ItemLocation
            {
                X = slot.X,
                Y = slot.Y,
                R = slot.Rotation == true ? ItemRotation.Vertical : ItemRotation.Horizontal,
                Rotation = slot.Rotation,
            });

            // As the game's own stash placement does: found-in-raid as asked (never on ammo), no trader stock fields
            foreach (var item in items)
            {
                item.Upd ??= new Upd();
                item.Upd.SpawnedInSession = itemHelper.IsOfBaseclass(item.Template, BaseClasses.AMMO) ? null : request.FoundInRaid ?? false;
            }

            root.Upd!.UnlimitedCount = null;
            root.Upd.BuyRestrictionCurrent = null;
            root.Upd.BuyRestrictionMax = null;
            try
            {
                request.Callback?.Invoke((int)(root.Upd.StackObjectsCount ?? 1));
            }
            catch (Exception ex)
            {
                httpResponseUtil.AppendErrorToOutput(output, ex.Message);
                return true;
            }

            output.ProfileChanges[sessionId].Items!.NewItems!.AddRange(items);
            pmc.Inventory!.Items!.AddRange(items);
        }

        return true;
    }

    /// <summary>An order's purchase: the trader's stock and limits are counted as for any purchase, and the items kept back.</summary>
    private void Keep(AddItemsDirectRequest request, ItemEventRouterResponse output)
    {
        foreach (var group in request.ItemsWithModsToAdd?.ToList() ?? [])
        {
            var root = group[0];
            foreach (var item in group)
            {
                item.Upd ??= new Upd();
                item.Upd.SpawnedInSession = itemHelper.IsOfBaseclass(item.Template, BaseClasses.AMMO) ? null : false;
            }

            root.Upd!.UnlimitedCount = null;
            root.Upd.BuyRestrictionCurrent = null;
            root.Upd.BuyRestrictionMax = null;
            try
            {
                request.Callback?.Invoke((int)(root.Upd.StackObjectsCount ?? 1));
            }
            catch (Exception ex)
            {
                httpResponseUtil.AppendErrorToOutput(output, ex.Message);
                return;
            }

            _ordered!.Add(group);
        }
    }

    /// <summary>During a carried trade, money in the stash (or anywhere but on the player) can't pay.</summary>
    public List<Item> OnlyCarried(PmcData pmc, List<Item> money)
    {
        if (!Carrying(pmc))
        {
            return money;
        }

        var parents = Parents(pmc);
        return money.Where(item => IsCarried(pmc, parents, item)).ToList();
    }

    /// <summary>
    /// Before a carried purchase is placed (the server places it first and takes payment after, so a
    /// refusal at payment would leave the item placed): everything bartered has to be on the player, and
    /// the money they carry has to cover what is asked. Returns false, with the error written, when not.
    /// </summary>
    public bool CanPay(PmcData pmc, ProcessBuyTradeRequestData request, ItemEventRouterResponse output)
    {
        if (!Carrying(pmc))
        {
            return true;
        }

        var items = pmc.Inventory?.Items ?? [];
        var parents = Parents(pmc);
        var owed = new Dictionary<MongoId, double>();
        foreach (var scheme in request.SchemeItems ?? [])
        {
            var item = items.FirstOrDefault(i => i.Id == scheme.Id);
            var currency = item?.Template ?? scheme.Id;
            if (paymentHelper.IsMoneyTpl(currency))
            {
                owed[currency] = owed.GetValueOrDefault(currency) + (scheme.Count ?? 0);
            }
            else if (item != null && !IsCarried(pmc, parents, item))
            {
                httpResponseUtil.AppendErrorToOutput(output, "What you trade has to be on you: your stash is at home.", BackendErrorCodes.UnknownTradingError);
                return false;
            }
        }

        foreach (var (currency, amount) in owed)
        {
            var carried = items.Where(i => i.Template == currency && IsCarried(pmc, parents, i)).Sum(i => i.Upd?.StackObjectsCount ?? 1);
            if (carried < amount)
            {
                httpResponseUtil.AppendErrorToOutput(output, "You don't have enough money on you: your stash is at home.", BackendErrorCodes.UnknownTradingError);
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// A task hand-in: only at the trader's own place (a trader away opened at home for their tasks takes
    /// no hand-ins there), and while away, what is handed in has to be on the player (or be a quest item),
    /// not in the stash at home. False, with the error written, when not. The game client doesn't offer
    /// what can't be handed in; this is for anything that gets around it.
    /// </summary>
    public bool CanHandOver(PmcData pmc, HandoverQuestRequestData request, ItemEventRouterResponse output)
    {
        if (Id(pmc) is not { } id)
        {
            return true;
        }

        if (QuestTrader(pmc, request.QuestId.ToString()) is { } trader && !TraderHere(new MongoId(id), trader))
        {
            var place = travel.Rules?.Traders.GetValueOrDefault(trader);
            var where = place == null || place == TravelPlaces.Home || travel.IsHomePlace(place) ? "at home" : $"where the trader is: {travel.PlaceName(place)}";
            httpResponseUtil.AppendErrorToOutput(output, $"That's handed in {where}.", BackendErrorCodes.UnknownError);
            return false;
        }

        if (!travel.IsAway(id))
        {
            return true;
        }

        var items = pmc.Inventory?.Items ?? [];
        var parents = Parents(pmc);
        string?[] reach = [pmc.Inventory?.Equipment?.ToString(), pmc.Inventory?.QuestRaidItems?.ToString(), pmc.Inventory?.QuestStashItems?.ToString()];
        foreach (var handed in request.Items ?? [])
        {
            if (items.FirstOrDefault(i => i.Id == handed.Id) is { } item && !Under(parents, item, reach))
            {
                httpResponseUtil.AppendErrorToOutput(output, "What you hand in has to be on you: your stash is at home.", BackendErrorCodes.UnknownError);
                return false;
            }
        }

        return true;
    }

    /// <summary>The trader a task belongs to: from the quest templates, or the save's daily and weekly tasks.</summary>
    private string? QuestTrader(PmcData pmc, string questId)
    {
        if (templates.Quests.TryGetValue(new MongoId(questId), out var quest))
        {
            return quest.TraderId.ToString();
        }

        return pmc.RepeatableQuests?.SelectMany(r => r.ActiveQuests ?? []).FirstOrDefault(q => q.Id.ToString() == questId)?.TraderId.ToString();
    }

    /// <summary>
    /// In place of the server's payment for a sale during a carried trade: the money tops up the stacks
    /// the player carries, and the rest is added as new stacks (which <see cref="AddToCarried"/> puts on
    /// them, or in the stash when there's no room). Then the trader's sales and loyalty, as the game does.
    /// False to let the server pay the usual way.
    /// </summary>
    public bool PayForSale(PmcData pmc, double? amount, ProcessSellTradeRequestData request, ItemEventRouterResponse output, MongoId sessionId)
    {
        var traderId = request.TransactionId;
        if (!Carrying(pmc) || traderHelper.GetTrader(traderId, sessionId) is not { } trader)
        {
            return false;
        }

        var currency = trader.Currency!.Value.GetCurrencyTpl();
        var left = handbookHelper.FromRoubles(handbookHelper.InRoubles(amount ?? 0, currency), currency);
        var max = itemHelper.GetItem(currency).Value?.Properties?.StackMaxSize ?? int.MaxValue;
        var parents = Parents(pmc);
        foreach (var stack in pmc.Inventory!.Items!.Where(i => i.Template == currency && IsCarried(pmc, parents, i)).ToList())
        {
            var count = stack.Upd?.StackObjectsCount ?? 1;
            if (left <= 0 || count >= max)
            {
                continue;
            }

            var add = Math.Min(left, max - count);
            stack.Upd ??= new Upd();
            stack.Upd.StackObjectsCount = count + add;
            left -= add;
            output.ProfileChanges[sessionId].Items!.ChangedItems!.Add(stack);
        }

        if (Math.Round(left) > 0)
        {
            var money = new Item { Id = new MongoId(), Template = currency, Upd = new Upd { StackObjectsCount = Math.Round(left) } };
            _moneyMayGoHome = true;
            inventoryHelper.AddItemsToStash(sessionId, new AddItemsDirectRequest
            {
                ItemsWithModsToAdd = itemHelper.SplitStackIntoSeparateItems(money),
                FoundInRaid = false,
                Callback = null,
                UseSortingTable = true,
            }, pmc, output);
            _moneyMayGoHome = false;
        }

        var info = pmc.TradersInfo![traderId];
        info.SalesSum += (long) Math.Round(amount ?? 0);
        traderHelper.LevelUp(traderId, pmc);
        return true;
    }

    // ---------- the road ----------

    /// <summary>The roubles the player carries (under their equipment).</summary>
    public double CarriedRoubles(PmcData pmc)
    {
        var parents = Parents(pmc);
        return (pmc.Inventory?.Items ?? []).Where(i => i.Template == Money.ROUBLES && IsCarried(pmc, parents, i)).Sum(i => i.Upd?.StackObjectsCount ?? 1);
    }

    /// <summary>
    /// Takes roubles from the stacks the player carries, smallest first, as the game's own treatment
    /// screen does; the stacks changed or emptied go into the output for the client. False, with
    /// nothing taken, when they don't carry that much.
    /// </summary>
    public bool PayCarried(MongoId sessionId, PmcData pmc, int amount, ItemEventRouterResponse output)
    {
        if (amount <= 0)
        {
            return true;
        }

        if (CarriedRoubles(pmc) < amount)
        {
            return false;
        }

        var parents = Parents(pmc);
        var changes = output.ProfileChanges[sessionId].Items!;
        double left = amount;
        foreach (var stack in pmc.Inventory!.Items!.Where(i => i.Template == Money.ROUBLES && IsCarried(pmc, parents, i))
                     .OrderBy(i => i.Upd?.StackObjectsCount ?? 1).ToList())
        {
            if (left <= 0)
            {
                break;
            }

            var count = stack.Upd?.StackObjectsCount ?? 1;
            if (count <= left)
            {
                left -= count;
                pmc.Inventory!.Items!.Remove(stack);
                changes.DeletedItems!.Add(new DeletedItem { Id = stack.Id });
            }
            else
            {
                stack.Upd!.StackObjectsCount = count - left;
                left = 0;
                changes.ChangedItems!.Add(stack);
            }
        }

        return true;
    }

    /// <summary>
    /// Puts items onto the player (backpack, rig, pockets, secure container), all or nothing, wherever
    /// the player is. False when there's no room; nothing is placed then.
    /// </summary>
    public bool GiveCarried(MongoId sessionId, PmcData pmc, List<List<Item>> groups, ItemEventRouterResponse output)
    {
        var warnings = output.Warnings?.Count ?? 0;
        _trading = pmc;
        _moneyMayGoHome = false;
        try
        {
            inventoryHelper.AddItemsToStash(sessionId, new AddItemsDirectRequest
            {
                ItemsWithModsToAdd = groups,
                FoundInRaid = false,
                Callback = null,
                UseSortingTable = false,
            }, pmc, output);
        }
        finally
        {
            End();
        }

        if ((output.Warnings?.Count ?? 0) > warnings)
        {
            output.Warnings!.RemoveRange(warnings, output.Warnings.Count - warnings);
            return false;
        }

        return true;
    }

    /// <summary>
    /// The loose things the player carries: the top-level items in the grids of the backpack, rig, pockets
    /// and (with <paramref name="secure"/>) the secure container, not what is worn. Never money or quest items.
    /// </summary>
    public List<Item> LooseCarried(PmcData pmc, bool secure = true)
    {
        var items = pmc.Inventory?.Items ?? [];
        var equipment = pmc.Inventory?.Equipment?.ToString();
        var loose = new List<Item>();
        foreach (var container in items.Where(i => i.ParentId == equipment && Carried.Contains(i.SlotId)
                                                   && (secure || i.SlotId != "SecuredContainer")).ToList())
        {
            var grids = itemHelper.GetItem(container.Template).Value?.Properties?.Grids?.Select(g => g.Name).ToHashSet() ?? [];
            loose.AddRange(items.Where(i => i.ParentId == container.Id.ToString() && grids.Contains(i.SlotId)
                                            && !paymentHelper.IsMoneyTpl(i.Template)
                                            && itemHelper.GetItem(i.Template).Value is { Properties.QuestItem: not true }));
        }

        return loose;
    }

    /// <summary>Takes an item off the player with everything in or on it, into the output's deleted items.</summary>
    public void Remove(MongoId sessionId, PmcData pmc, Item item, ItemEventRouterResponse output)
    {
        var items = pmc.Inventory!.Items!;
        foreach (var part in items.GetItemWithChildren(item.Id))
        {
            items.Remove(part);
        }

        output.ProfileChanges[sessionId].Items!.DeletedItems!.Add(new DeletedItem { Id = item.Id });
    }

    // ---------- the containers ----------

    private sealed record CarriedGrid(Item Container, Grid Grid, int[,] Map);

    /// <summary>Every grid of every container the player carries, with what already takes room in it.</summary>
    private List<CarriedGrid> Grids(PmcData pmc)
    {
        var items = pmc.Inventory?.Items ?? [];
        var equipment = pmc.Inventory?.Equipment?.ToString();
        var grids = new List<CarriedGrid>();
        foreach (var slot in Carried)
        {
            var container = items.FirstOrDefault(i => i.ParentId == equipment && i.SlotId == slot);
            if (container == null || itemHelper.GetItem(container.Template).Value?.Properties?.Grids is not { } templates)
            {
                continue;
            }

            foreach (var grid in templates)
            {
                if (grid.Name is not { } name || grid.Properties?.CellsH is not > 0 || grid.Properties.CellsV is not > 0)
                {
                    continue;
                }

                // Only what lies in this grid of the container (a rig's grids share the rig as parent)
                var among = items.Where(i => !(i.ParentId == container.Id.ToString() && i.SlotId != name));
                grids.Add(new CarriedGrid(container, grid, inventoryHelper.GetContainerMap(grid.Properties.CellsH.Value, grid.Properties.CellsV.Value, among, container.Id)));
            }
        }

        return grids;
    }

    /// <summary>The first grid the item may go in and has room for; the room is taken in that grid's map.</summary>
    private (Item Container, string Grid, FindSlotResult Slot)? Fit(List<CarriedGrid> grids, List<Item> group)
    {
        var root = group[0];
        var (width, height) = inventoryHelper.GetItemSize(root.Template, root.Id, group);
        foreach (var grid in grids)
        {
            if (!Allowed(grid.Grid, root.Template))
            {
                continue;
            }

            var slot = grid.Map.FindSlotForItem(width, height);
            if (slot.Success == true
                && grid.Map.TryFillContainerMapWithItem(slot.X!.Value, slot.Y!.Value, width, height, slot.Rotation ?? false, out _))
            {
                return (grid.Container, grid.Grid.Name!, slot);
            }
        }

        return null;
    }

    /// <summary>The grid's own filters, as the game reads them: allowed by one of them and not excluded by it.</summary>
    private bool Allowed(Grid grid, MongoId tpl)
    {
        var filters = grid.Properties?.Filters?.ToList();
        if (filters == null || filters.Count == 0)
        {
            return true;
        }

        return filters.Any(f =>
            (f.Filter == null || f.Filter.Count == 0 || Is(tpl, f.Filter))
            && (f.ExcludedFilter == null || f.ExcludedFilter.Count == 0 || !Is(tpl, f.ExcludedFilter)));
    }

    private bool Is(MongoId tpl, HashSet<MongoId> set) => set.Contains(tpl) || itemHelper.IsOfBaseclasses(tpl, set);

    private static Dictionary<MongoId, string?> Parents(PmcData pmc) =>
        (pmc.Inventory?.Items ?? []).GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First().ParentId);

    /// <summary>On the player: somewhere under their equipment, not in the stash, a hideout area or her kit.</summary>
    private static bool IsCarried(PmcData pmc, Dictionary<MongoId, string?> parents, Item item) =>
        Under(parents, item, [pmc.Inventory?.Equipment?.ToString()]);

    /// <summary>Whether the item lies somewhere under one of these containers.</summary>
    private static bool Under(Dictionary<MongoId, string?> parents, Item item, string?[] roots)
    {
        var at = item.ParentId;
        for (var depth = 0; at != null && depth < 32; depth++)
        {
            if (roots.Contains(at))
            {
                return true;
            }

            at = MongoId.IsValidMongoId(at) && parents.TryGetValue(new MongoId(at), out var up) ? up : null;
        }

        return false;
    }

    private static string? Id(PmcData pmc) => (pmc.SessionId ?? pmc.Id)?.ToString();
}
