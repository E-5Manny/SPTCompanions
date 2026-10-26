using System.Reflection;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Helpers.Commerce;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Inventory;
using SPTarkov.Server.Core.Models.Eft.ItemEvent;
using SPTarkov.Server.Core.Models.Eft.Quests;
using SPTarkov.Server.Core.Models.Eft.Repair;
using SPTarkov.Server.Core.Models.Eft.Insurance;
using SPTarkov.Server.Core.Models.Eft.Trade;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Routers;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Utils;
using SPTCompanions.Server.Services;

namespace SPTCompanions.Server.Patches;

// Travel: away from home the player trades from what they carry. A purchase or a sale opens a
// "carried trade" (CarryTradeService) for the length of the server's own trade code, and the places
// where that code reaches into the stash look at the carried containers instead.

/// <summary>A purchase from a trader (or Fence, or the flea market) is a carried trade while the player is away.</summary>
[Injectable]
public class CarryBuyPatch : AbstractPatch
{
    private static CarryTradeService? _carry;

    public CarryBuyPatch(CarryTradeService carry)
    {
        _carry = carry;
    }

    protected override MethodBase? GetTargetMethod() =>
        typeof(TradeHelper).GetMethod(nameof(TradeHelper.BuyItem));

    /// <summary>Refused here, before anything is placed, when it can't be paid for from what the player carries.</summary>
    [PatchPrefix]
    public static bool Prefix(PmcData pmcData, ProcessBuyTradeRequestData buyRequestData, ItemEventRouterResponse output) =>
        _carry?.Begin(pmcData) != true || _carry.CanPay(pmcData, buyRequestData, output);

    [PatchFinalizer]
    public static void Finalizer() => _carry?.End();
}

/// <summary>A sale to a trader is a carried trade while the player is away (not a Scav's sale, paid to the PMC).</summary>
[Injectable]
public class CarrySellPatch : AbstractPatch
{
    private static CarryTradeService? _carry;

    public CarrySellPatch(CarryTradeService carry)
    {
        _carry = carry;
    }

    protected override MethodBase? GetTargetMethod() =>
        typeof(TradeHelper).GetMethod(nameof(TradeHelper.SellItem));

    [PatchPrefix]
    public static void Prefix(PmcData profileWithItemsToSell, PmcData profileToReceiveMoney)
    {
        if (ReferenceEquals(profileWithItemsToSell, profileToReceiveMoney))
        {
            _carry?.Begin(profileToReceiveMoney);
        }
    }

    [PatchFinalizer]
    public static void Finalizer() => _carry?.End();
}

/// <summary>What a carried trade adds goes onto the player, not into the stash.</summary>
[Injectable]
public class CarryAddItemsPatch : AbstractPatch
{
    private static CarryTradeService? _carry;

    public CarryAddItemsPatch(CarryTradeService carry)
    {
        _carry = carry;
    }

    protected override MethodBase? GetTargetMethod() =>
        typeof(InventoryHelper).GetMethod(nameof(InventoryHelper.AddItemsToStash));

    [PatchPrefix]
    public static bool Prefix(MongoId sessionId, AddItemsDirectRequest request, PmcData pmcData, ItemEventRouterResponse output)
    {
        try
        {
            return _carry?.AddToCarried(sessionId, request, pmcData, output) != true;
        }
        catch
        {
            // The stash, as the game would, rather than a trade that fails halfway
            return true;
        }
    }
}

/// <summary>A carried trade is paid only with the money the player carries.</summary>
[Injectable]
public class CarryMoneyPatch : AbstractPatch
{
    private static CarryTradeService? _carry;

    public CarryMoneyPatch(CarryTradeService carry)
    {
        _carry = carry;
    }

    protected override MethodBase? GetTargetMethod() =>
        typeof(PaymentService).GetMethod("GetSortedMoneyItemsInInventory", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

    [PatchPostfix]
    public static void Postfix(PmcData pmcData, ref List<Item> __result)
    {
        if (_carry != null && __result != null)
        {
            __result = _carry.OnlyCarried(pmcData, __result);
        }
    }
}

/// <summary>In a carried trade, the money from a sale goes onto the player.</summary>
[Injectable]
public class CarrySaleMoneyPatch : AbstractPatch
{
    private static CarryTradeService? _carry;

    public CarrySaleMoneyPatch(CarryTradeService carry)
    {
        _carry = carry;
    }

    protected override MethodBase? GetTargetMethod() =>
        typeof(PaymentService).GetMethod(nameof(PaymentService.GiveProfileMoney));

    [PatchPrefix]
    public static bool Prefix(PmcData pmcData, double? amountToSend, ProcessSellTradeRequestData request, ItemEventRouterResponse output, MongoId sessionID)
    {
        try
        {
            return _carry?.PayForSale(pmcData, amountToSend, request, output, sessionID) != true;
        }
        catch
        {
            return true;
        }
    }
}

/// <summary>
/// A trade with a trader who isn't where the player is gets the game's own "trader disabled" answer,
/// which makes the game client close the trader's screen. The client doesn't offer such a trader at
/// all; this is for anything that gets around it.
/// </summary>
[Injectable]
public class TravelTradeRefusePatch : AbstractPatch
{
    private static CarryTradeService? _carry;
    private static EventOutputHolder? _outputs;
    private static HttpResponseUtil? _http;

    public TravelTradeRefusePatch(CarryTradeService carry, EventOutputHolder outputs, HttpResponseUtil http)
    {
        _carry = carry;
        _outputs = outputs;
        _http = http;
    }

    protected override MethodBase? GetTargetMethod() =>
        typeof(TradeController).GetMethod(nameof(TradeController.ConfirmTrading));

    [PatchPrefix]
    public static bool Prefix(ProcessBaseTradeRequestData request, MongoId sessionID, ref ItemEventRouterResponse __result)
    {
        if (_carry == null || _outputs == null || _http == null || _carry.TraderHere(sessionID, request?.TransactionId))
        {
            return true;
        }

        __result = _http.AppendErrorToOutput(_outputs.GetOutput(sessionID), "That trader isn't here.", BackendErrorCodes.TraderDisabled);
        return false;
    }
}

/// <summary>
/// Insuring with a trader who isn't where the player is: refused. At home a trader away can be open for
/// tasks only (the "tasks" road perk), and the game would list them among the insurers; the client
/// leaves them out, this is for anything that gets around it.
/// </summary>
[Injectable]
public class TravelInsureRefusePatch : AbstractPatch
{
    private static CarryTradeService? _carry;
    private static EventOutputHolder? _outputs;
    private static HttpResponseUtil? _http;

    public TravelInsureRefusePatch(CarryTradeService carry, EventOutputHolder outputs, HttpResponseUtil http)
    {
        _carry = carry;
        _outputs = outputs;
        _http = http;
    }

    protected override MethodBase? GetTargetMethod() =>
        typeof(InsuranceController).GetMethod(nameof(InsuranceController.Insure));

    [PatchPrefix]
    public static bool Prefix(InsureRequestData request, MongoId sessionId, ref ItemEventRouterResponse __result)
    {
        if (_carry == null || _outputs == null || _http == null || _carry.TraderHere(sessionId, request?.TransactionId.ToString()))
        {
            return true;
        }

        __result = _http.AppendErrorToOutput(_outputs.GetOutput(sessionId), "That trader isn't here.", BackendErrorCodes.TraderDisabled);
        return false;
    }
}

/// <summary>Repairs with a trader who isn't where the player is: refused, as insurance is.</summary>
[Injectable]
public class TravelRepairRefusePatch : AbstractPatch
{
    private static CarryTradeService? _carry;
    private static EventOutputHolder? _outputs;
    private static HttpResponseUtil? _http;

    public TravelRepairRefusePatch(CarryTradeService carry, EventOutputHolder outputs, HttpResponseUtil http)
    {
        _carry = carry;
        _outputs = outputs;
        _http = http;
    }

    protected override MethodBase? GetTargetMethod() =>
        typeof(RepairController).GetMethod(nameof(RepairController.TraderRepair));

    [PatchPrefix]
    public static bool Prefix(MongoId sessionID, TraderRepairActionDataRequest request, ref ItemEventRouterResponse __result)
    {
        if (_carry == null || _outputs == null || _http == null || _carry.TraderHere(sessionID, request?.TraderId.ToString()))
        {
            return true;
        }

        __result = _http.AppendErrorToOutput(_outputs.GetOutput(sessionID), "That trader isn't here.", BackendErrorCodes.TraderDisabled);
        return false;
    }
}

/// <summary>Away from home a task's items are handed in from what the player carries, never from the stash.</summary>
[Injectable]
public class CarryHandoverPatch : AbstractPatch
{
    private static CarryTradeService? _carry;
    private static EventOutputHolder? _outputs;

    public CarryHandoverPatch(CarryTradeService carry, EventOutputHolder outputs)
    {
        _carry = carry;
        _outputs = outputs;
    }

    protected override MethodBase? GetTargetMethod() =>
        typeof(QuestController).GetMethod(nameof(QuestController.HandoverQuest));

    [PatchPrefix]
    public static bool Prefix(PmcData pmcData, HandoverQuestRequestData request, MongoId sessionID, ref ItemEventRouterResponse __result)
    {
        if (_carry == null || _outputs == null)
        {
            return true;
        }

        var output = _outputs.GetOutput(sessionID);
        if (_carry.CanHandOver(pmcData, request, output))
        {
            return true;
        }

        __result = output;
        return false;
    }
}

/// <summary>All of travel's server patches, switched on together at load.</summary>
[Injectable]
public class TravelPatches(
    CarryBuyPatch buy,
    CarrySellPatch sell,
    CarryAddItemsPatch addItems,
    CarryMoneyPatch money,
    CarrySaleMoneyPatch saleMoney,
    TravelTradeRefusePatch refuse,
    TravelInsureRefusePatch insure,
    TravelRepairRefusePatch repair,
    CarryHandoverPatch handover)
{
    /// <summary>Enables each; returns what couldn't be hooked, for one warning.</summary>
    public List<string> Enable()
    {
        var failed = new List<string>();
        foreach (var patch in new AbstractPatch[] { buy, sell, addItems, money, saleMoney, refuse, insure, repair, handover })
        {
            try
            {
                patch.Enable();
            }
            catch (Exception ex)
            {
                failed.Add($"{patch.GetType().Name} ({ex.Message})");
            }
        }

        return failed;
    }
}
