using System.Text.Json.Nodes;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers.Commerce;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Helpers.Traders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.ItemEvent;
using SPTarkov.Server.Core.Models.Eft.Trade;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;
using SPTCompanions.Server.Config;
using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

/// <summary>
/// Travel: orders (a road perk, from the intelligence center). At home, the player can buy from a trader
/// who lives on another map. It is the game's own purchase (price, stock, the trader's limits, loyalty),
/// paid from the stash with a markup on top, but the items are kept back and come home a while later, in
/// real time, as a message from that trader. Due orders are sent whenever the travel state is asked for
/// (the taskbar asks every time it comes on screen) and at game start.
/// </summary>
[Injectable(InjectionType.Singleton)]
public class OrderService(
    ISptLogger<OrderService> logger,
    CompanionStore store,
    CompanionConfig config,
    TravelService travel,
    RoadPerks perks,
    CarryTradeService carry,
    TradeHelper tradeHelper,
    TraderAssortHelper assorts,
    TraderHelper traderHelper,
    PaymentService payment,
    ItemHelper itemHelper,
    MailSendService mail,
    ProfileHelper profileHelper,
    TemplateTable templates,
    LocaleService locales,
    JsonUtil jsonUtil)
{
    private Dictionary<string, string>? _categories;

    /// <summary>How long the message keeps its items: long enough for any trip home.</summary>
    private const long MailKeptSeconds = 60L * 24 * 3600;

    // ---------- the routes ----------

    /// <summary>Who can be ordered from, one trader's offers, and what is on its way.</summary>
    public Task<OrderCatalogueResponse> CatalogueAsync(string sessionId, string? trader) =>
        store.WithProfileAsync(sessionId, scope =>
        {
            Deliver(scope, sessionId);
            return View(scope, sessionId, Pmc(sessionId), trader);
        });

    /// <summary>Orders so many of one offer: bought and paid now, sent home when it is due.</summary>
    public Task<OrderCatalogueResponse> PlaceAsync(string sessionId, string trader, string offer, int count) =>
        store.WithProfileAsync(sessionId, scope =>
        {
            var pmc = Pmc(sessionId);
            var terms = perks.Effects(scope, pmc).Orders;
            if (Refusal(scope, terms) is { } why)
            {
                throw new ChatException(why, "no_orders");
            }

            if (!Traders(pmc).Contains(trader))
            {
                throw new ChatException("That trader doesn't take orders from you.", "not_orderable");
            }

            count = Math.Max(1, count);
            var picked = Offers(sessionId, trader, terms!).FirstOrDefault(o => o.View.Offer == offer)
                         ?? throw new ChatException("That isn't for sale any more.", "no_offer");
            if (picked.View.Left is { } left && count > left)
            {
                throw new ChatException(left == 0 ? "The trader has none left." : $"The trader has only {left} left.", "no_stock");
            }

            var price = picked.Unit * count;
            var markup = Math.Ceiling(price * terms!.Markup);
            if (Has(pmc, picked.Currency) < price + markup)
            {
                throw new ChatException("You don't have that much money.", "not_enough_money");
            }

            var id = new MongoId(sessionId);
            var output = Output(sessionId, pmc);
            List<List<Item>> bought;
            carry.BeginOrder();
            try
            {
                tradeHelper.BuyItem(pmc, new ProcessBuyTradeRequestData
                {
                    Action = "TradingConfirm",
                    Type = "buy_from_trader",
                    TransactionId = new MongoId(trader),
                    ItemId = new MongoId(offer),
                    Count = count,
                    SchemeId = 0,
                    SchemeItems = [new IdWithCount { Id = picked.Currency, Count = price }],
                }, id, false, output);
            }
            finally
            {
                bought = carry.EndOrder();
            }

            if (output.Warnings is { Count: > 0 } warnings || bought.Count == 0)
            {
                logger.Warning($"[Companions] Order from {trader}: the purchase failed: {output.Warnings?.FirstOrDefault()?.ErrorMessage}");
                throw new ChatException(output.Warnings?.FirstOrDefault()?.ErrorMessage ?? "The trader couldn't take the order.", "order_failed");
            }

            if (markup > 0)
            {
                payment.AddPaymentToOutput(pmc, picked.Currency, markup, id, output);
            }

            var seconds = config.DebugOrderSeconds > 0 ? config.DebugOrderSeconds : terms.Minutes * 60L;
            var state = scope.Data.Travel ??= new TravelState();
            var name = count > 1 ? $"{picked.View.Name} ×{count}" : picked.View.Name;
            state.Orders.Add(new TravelOrder
            {
                Trader = trader,
                Name = name,
                Due = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + seconds,
                Items = jsonUtil.Serialize(bought.SelectMany(g => g).ToList()) ?? "[]",
            });
            scope.MarkDataDirty();

            var who = TraderName(trader, sessionId);
            logger.Info($"[Companions] Order: {name} from {who}, {price + markup} {Code(picked.Currency)}, due in {seconds} s");
            var changes = JsonNode.Parse(jsonUtil.Serialize(new Dictionary<string, object> { ["items"] = output.ProfileChanges[id].Items! })!);
            return View(scope, sessionId, pmc, trader,
                $"Ordered from {who}: {name}. It comes in by messenger in about {Math.Max(1, (seconds + 59) / 60)} minutes.", changes);
        });

    /// <summary>Sends every order that is due; called whenever the travel state is asked for.</summary>
    public Task DeliverAsync(string sessionId) =>
        store.WithProfileAsync(sessionId, scope => Deliver(scope, sessionId));

    /// <summary>At game start: orders that came in while the game was closed.</summary>
    public void DeliverNow(MongoId sessionId)
    {
        try
        {
            DeliverAsync(sessionId.ToString()).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            logger.Warning($"[Companions] Orders: couldn't deliver at game start: {ex.Message}");
        }
    }

    /// <summary>Whether orders can be placed now, for the travel state.</summary>
    public Task<bool> OpenAsync(string sessionId) =>
        store.WithProfileAsync(sessionId, scope => Refusal(scope, perks.Effects(scope, Pmc(sessionId)).Orders) == null);

    // ---------- the rules ----------

    private string? Refusal(CompanionStore.ProfileScope scope, RoadOrderPerk? terms) =>
        !travel.Enabled ? "Travel is switched off."
        : terms == null ? "Orders need an intelligence center in the hideout."
        : scope.Data.Travel?.Road != null ? "Not while you're on the road."
        : scope.Data.Travel?.At != null ? "Orders are placed from home."
        : null;

    /// <summary>Traders who live away from home and whom the player has met: not Fence, not the post, not those at home.</summary>
    private List<string> Traders(PmcData pmc)
    {
        var rules = travel.Rules;
        if (rules == null)
        {
            return [];
        }

        return rules.Traders
            .Where(t => rules.Places.ContainsKey(t.Value) && !travel.IsHomePlace(t.Value)
                        && pmc.TradersInfo?.GetValueOrDefault(new MongoId(t.Key))?.Unlocked != false)
            .Select(t => t.Key)
            .ToList();
    }

    private sealed record Offer(OrderOfferView View, MongoId Currency, double Unit);

    /// <summary>The trader's money offers as the player could buy them in person (their loyalty, their quests), with the markup.</summary>
    private List<Offer> Offers(string sessionId, string trader, RoadOrderPerk terms)
    {
        var assort = assorts.GetAssort(new MongoId(sessionId), new MongoId(trader));
        var list = new List<Offer>();
        foreach (var root in assort.Items.Where(i => i.SlotId == "hideout" && i.ParentId == "hideout"))
        {
            if (!assort.BarterScheme.TryGetValue(root.Id, out var schemes) || schemes.Count == 0 || schemes[0].Count != 1)
            {
                continue;
            }

            var pay = schemes[0][0];
            if (Code(pay.Template) is not { } code || (pay.Count ?? 0) <= 0)
            {
                continue;
            }

            int? stock = root.Upd?.UnlimitedCount == true || root.Upd?.StackObjectsCount is not { } count ? null : (int)count;
            int? limit = root.Upd?.BuyRestrictionMax is { } max ? Math.Max(0, max - (root.Upd.BuyRestrictionCurrent ?? 0)) : null;
            int? left = stock == null ? limit : limit == null ? stock : Math.Min(stock.Value, limit.Value);
            list.Add(new Offer(new OrderOfferView
            {
                Offer = root.Id.ToString(),
                Tpl = root.Template.ToString(),
                Name = itemHelper.GetItemName(root.Template) ?? "?",
                Price = (long)Math.Ceiling(pay.Count!.Value * (1 + terms.Markup)),
                Currency = code,
                Left = left,
                Category = Category(root.Template),
            }, pay.Template, pay.Count!.Value));
        }

        return list.OrderBy(o => o.View.Name).ToList();
    }

    /// <summary>An item's top category in the game's handbook ("Weapons", "Ammo"...), "Other" when it has none.</summary>
    private string Category(MongoId tpl)
    {
        if (_categories == null)
        {
            var names = locales.GetLocaleDb("en");
            var parents = templates.Handbook.Categories.ToDictionary(c => c.Id.ToString(), c => c.ParentId?.ToString());
            string Top(string? id)
            {
                for (var i = 0; id != null && i < 10 && parents.TryGetValue(id, out var up) && !string.IsNullOrEmpty(up); i++)
                {
                    id = up;
                }

                return id != null && names.TryGetValue(id, out var name) && !string.IsNullOrWhiteSpace(name) ? name : "Other";
            }

            _categories = templates.Handbook.Items.GroupBy(i => i.Id.ToString())
                .ToDictionary(g => g.Key, g => Top(g.First().ParentId.ToString()));
        }

        return _categories.GetValueOrDefault(tpl.ToString(), "Other");
    }

    private static string? Code(MongoId tpl) =>
        tpl == Money.ROUBLES ? "RUB" : tpl == Money.DOLLARS ? "USD" : tpl == Money.EUROS ? "EUR" : null;

    /// <summary>What the player has of a currency, stash and all (where the game's own payment takes it from).</summary>
    private static double Has(PmcData pmc, MongoId currency) =>
        (pmc.Inventory?.Items ?? []).Where(i => i.Template == currency).Sum(i => i.Upd?.StackObjectsCount ?? 1);

    private string TraderName(string trader, string sessionId) =>
        traderHelper.GetTrader(new MongoId(trader), new MongoId(sessionId))?.Nickname ?? "the trader";

    // ---------- delivery ----------

    private void Deliver(CompanionStore.ProfileScope scope, string sessionId)
    {
        var orders = scope.Data.Travel?.Orders;
        if (orders is not { Count: > 0 })
        {
            return;
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach (var order in orders.Where(o => o.Due <= now).ToList())
        {
            var items = jsonUtil.Deserialize<List<Item>>(order.Items) ?? [];
            var ids = items.Select(i => i.Id.ToString()).ToHashSet();

            // The mail takes its main item as the first one in a "hideout" slot, and puts the others beside it
            // only when they share its parent: every root goes first, on one made-up parent
            var parent = new MongoId();
            var roots = items.Where(i => i.ParentId == null || !ids.Contains(i.ParentId)).ToList();
            foreach (var root in roots)
            {
                root.ParentId = parent;
                root.SlotId = "hideout";
                root.Location = null;
            }

            var place = travel.PlaceName(travel.Rules?.Traders.GetValueOrDefault(order.Trader));
            try
            {
                mail.SendDirectNpcMessageToPlayer(sessionId, order.Trader, MessageType.MessageWithItems,
                    $"Your order came in with the next run out of {place}: {order.Name}.",
                    [.. roots, .. items.Except(roots)], MailKeptSeconds, null, null);
            }
            catch (Exception ex)
            {
                // Kept, to try again next time
                logger.Error($"[Companions] Order: the message failed, it waits: {ex.Message}");
                continue;
            }

            orders.Remove(order);
            scope.MarkDataDirty();
            logger.Info($"[Companions] Order delivered: {order.Name} from {place}");
        }
    }

    // ---------- what goes back ----------

    private OrderCatalogueResponse View(CompanionStore.ProfileScope scope, string sessionId, PmcData pmc, string? trader,
        string? notice = null, JsonNode? changes = null)
    {
        var terms = perks.Effects(scope, pmc).Orders;
        var reason = Refusal(scope, terms);
        var traders = Traders(pmc);
        trader = trader != null && traders.Contains(trader) ? trader : traders.FirstOrDefault();
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return new OrderCatalogueResponse
        {
            Open = reason == null,
            Reason = reason,
            Traders = traders.Select(t => new OrderTraderView
            {
                Id = t,
                Name = TraderName(t, sessionId),
                Place = travel.PlaceName(travel.Rules!.Traders[t]),
            }).ToList(),
            Trader = trader,
            Offers = reason == null && trader != null ? Offers(sessionId, trader, terms!).Select(o => o.View).ToList() : [],
            Minutes = config.DebugOrderSeconds > 0 ? Math.Max(1, (config.DebugOrderSeconds + 59) / 60) : terms?.Minutes ?? 0,
            Markup = (int)Math.Round((terms?.Markup ?? 0) * 100),
            Money = new Dictionary<string, long>
            {
                ["RUB"] = (long)Has(pmc, Money.ROUBLES),
                ["USD"] = (long)Has(pmc, Money.DOLLARS),
                ["EUR"] = (long)Has(pmc, Money.EUROS),
            },
            Pending = (scope.Data.Travel?.Orders ?? []).OrderBy(o => o.Due).Select(o => new OrderPendingView
            {
                Name = o.Name,
                Trader = TraderName(o.Trader, sessionId),
                MinutesLeft = (int)Math.Max(0, (o.Due - now + 59) / 60),
            }).ToList(),
            Notice = notice,
            Changes = changes,
        };
    }

    private PmcData Pmc(string sessionId) =>
        profileHelper.GetPmcProfile(new MongoId(sessionId)) ?? throw new ChatException("No character loaded.", "no_profile");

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
}
