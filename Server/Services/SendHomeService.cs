using System.Text.Json.Nodes;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Commerce;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.ItemEvent;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Cloners;
using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

/// <summary>
/// Travel: away from home, the trader of the place the player is at can send things home for them, as
/// the game's BTR driver does in a raid. The player picks from what they carry, pays the BTR's own price
/// (by size, from the game's globals) from the money they carry, and the items leave their bags and go
/// home as a message from that trader, received into the stash at home. Fence, the roadside post and
/// traders travel.json doesn't place don't send.
/// </summary>
[Injectable(InjectionType.Singleton)]
public class SendHomeService(
    ISptLogger<SendHomeService> logger,
    TravelService travel,
    CarryTradeService carry,
    ProfileHelper profileHelper,
    ItemHelper itemHelper,
    InventoryHelper inventoryHelper,
    PaymentHelper paymentHelper,
    MailSendService mail,
    GlobalTable globals,
    ICloner cloner,
    JsonUtil jsonUtil)
{
    /// <summary>The containers a player carries; their grids hold what can be sent.</summary>
    private static readonly string[] Carried = ["Backpack", "TacticalVest", "Pockets", "SecuredContainer"];

    /// <summary>How long the message keeps its items: long enough for any trip home.</summary>
    private const long MailKeptSeconds = 60L * 24 * 3600;

    // ---------- the routes ----------

    /// <summary>What can be sent home from here with this trader, and what each costs.</summary>
    public SendableResponse Sendable(string sessionId, string traderId)
    {
        var pmc = Pmc(sessionId);
        var refusal = Refusal(sessionId, traderId);
        return new SendableResponse
        {
            Sends = refusal == null,
            Reason = refusal,
            Minimum = (int)Math.Ceiling(Prices(pmc).Minimum),
            Money = (long)carry.CarriedRoubles(pmc),
            Items = refusal == null ? Items(pmc).Select(i => i.View).ToList() : [],
        };
    }

    /// <summary>Sends these items home: paid from the money carried, taken out of the bags, mailed by the trader.</summary>
    public SendHomeResponse Send(string sessionId, string traderId, List<string> ids)
    {
        if (Refusal(sessionId, traderId) is { } why)
        {
            throw new ChatException(why, "no_send");
        }

        var pmc = Pmc(sessionId);
        var sendable = Items(pmc).ToDictionary(i => i.View.Id);
        var picked = ids.Distinct().Select(id => sendable.GetValueOrDefault(id)).ToList();
        if (picked.Count == 0 || picked.Any(p => p == null))
        {
            throw new ChatException("That can't be sent from here: only what you carry in your bags.", "not_sendable");
        }

        var price = Price(pmc, picked.Sum(p => p!.View.Cells));
        if (carry.CarriedRoubles(pmc) < price)
        {
            throw new ChatException("You don't have that much money on you.", "not_enough_money");
        }

        var id = new MongoId(sessionId);
        var output = new ItemEventRouterResponse
        {
            ProfileChanges = new Dictionary<MongoId, ProfileChange>
            {
                [id] = new ProfileChange
                {
                    Id = id,
                    Items = new ItemChanges { NewItems = [], ChangedItems = [], DeletedItems = [] },
                    TraderRelations = new Dictionary<MongoId, TraderData>(),
                },
            },
            Warnings = [],
        };
        // The parcel: copies of each item with what is attached to it or inside it
        var families = picked.Select(p => pmc.Inventory!.Items!.GetItemWithChildren(p!.Root.Id)).ToList();
        var roots = new List<Item>();
        var parcel = new List<Item>();
        foreach (var family in families)
        {
            var copies = cloner.Clone(family)!.ToList();
            roots.Add(copies[0]);
            parcel.AddRange(copies.Skip(1));
        }

        // The mail takes its main item as the first one in a "hideout" slot, and puts the others beside it only
        // when they share its parent: every root goes first, on one made-up parent
        var stash = new MongoId();
        foreach (var root in roots)
        {
            root.ParentId = stash;
            root.SlotId = "hideout";
            root.Location = null;
        }

        var trader = travel.PlaceName(travel.Rules?.Traders.GetValueOrDefault(traderId));
        try
        {
            mail.SendDirectNpcMessageToPlayer(sessionId, traderId, MessageType.MessageWithItems,
                $"Your things went home with the next run from {trader}. They're waiting for you there.",
                [.. roots, .. parcel], MailKeptSeconds, null, null);
        }
        catch (Exception ex)
        {
            logger.Error($"[Companions] Send home: the message failed, nothing was taken: {ex.Message}");
            throw new ChatException("The trader couldn't send that right now. Nothing was taken.", "send_failed");
        }

        // Sent: now paid for, and out of the bags
        carry.PayCarried(id, pmc, price, output);
        foreach (var family in families)
        {
            foreach (var part in family)
            {
                pmc.Inventory!.Items!.Remove(part);
            }

            output.ProfileChanges[id].Items!.DeletedItems!.Add(new DeletedItem { Id = family[0].Id });
        }

        logger.Info($"[Companions] Send home: {picked.Count} item(s) from {trader} for {price} roubles");
        return new SendHomeResponse
        {
            Paid = price,
            Notice = $"Sent home: {picked.Count} item{(picked.Count == 1 ? "" : "s")} for {price:N0} roubles. Collect them from the messenger at home.",
            Changes = JsonNode.Parse(jsonUtil.Serialize(new Dictionary<string, object> { ["items"] = output.ProfileChanges[id].Items! })!),
            Money = (long)carry.CarriedRoubles(pmc),
        };
    }

    // ---------- the rules ----------

    /// <summary>Why this trader can't send things home from here; null when they can.</summary>
    private string? Refusal(string sessionId, string traderId)
    {
        var at = travel.At(sessionId);
        if (!travel.Enabled || at == null)
        {
            return "Your stash is right here.";
        }

        var place = travel.Rules?.Traders.GetValueOrDefault(traderId);
        return place != null && string.Equals(place, at, StringComparison.OrdinalIgnoreCase)
            ? null
            : "Only the trader who lives here sends things home.";
    }

    private sealed record Candidate(Item Root, SendableItemView View);

    /// <summary>The top-level items in the grids of what the player carries: not money, not quest items.</summary>
    private List<Candidate> Items(PmcData pmc)
    {
        var items = pmc.Inventory?.Items ?? [];
        var equipment = pmc.Inventory?.Equipment?.ToString();
        var containers = items.Where(i => i.ParentId == equipment && Carried.Contains(i.SlotId)).ToList();
        var prices = Prices(pmc);
        var list = new List<Candidate>();
        foreach (var container in containers)
        {
            var grids = itemHelper.GetItem(container.Template).Value?.Properties?.Grids?.Select(g => g.Name).ToHashSet() ?? [];
            foreach (var item in items.Where(i => i.ParentId == container.Id.ToString() && grids.Contains(i.SlotId)))
            {
                var template = itemHelper.GetItem(item.Template).Value;
                if (template == null || paymentHelper.IsMoneyTpl(item.Template) || template.Properties?.QuestItem == true)
                {
                    continue;
                }

                var family = items.GetItemWithChildren(item.Id);
                var (width, height) = inventoryHelper.GetItemSize(item.Template, item.Id, family);
                var cells = Math.Max(1, width * height);
                list.Add(new Candidate(item, new SendableItemView
                {
                    Id = item.Id.ToString(),
                    Tpl = item.Template.ToString(),
                    Name = itemHelper.GetItemName(item.Template) ?? template.Name ?? "?",
                    Count = (int)(item.Upd?.StackObjectsCount ?? 1),
                    Cells = cells,
                    Price = (int)Math.Ceiling(cells * prices.PerCell),
                }));
            }
        }

        return list;
    }

    /// <summary>The BTR's delivery prices from the game's globals, for this player's side.</summary>
    private (double PerCell, double Minimum) Prices(PmcData pmc)
    {
        var btr = globals.Configuration?.BTRSettings;
        var side = pmc.Info?.Side?.ToLowerInvariant() == "usec" ? btr?.UsecPriceMod ?? 1.5 : btr?.BearPriceMod ?? 1;
        return ((btr?.DeliveryPrice ?? 500) * side, btr?.DeliveryMinPrice ?? 1000);
    }

    private int Price(PmcData pmc, int cells)
    {
        var (perCell, minimum) = Prices(pmc);
        return (int)Math.Ceiling(Math.Max(minimum, cells * perCell));
    }

    private PmcData Pmc(string sessionId) =>
        profileHelper.GetPmcProfile(new MongoId(sessionId)) ?? throw new ChatException("No character loaded.", "no_profile");
}
