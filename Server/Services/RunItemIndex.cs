using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Items;
using SPTarkov.Server.Core.Services.Locales;

namespace SPTCompanions.Server.Services;

/// <summary>Something that can be put on a wish list: an item with a name and a handbook price.</summary>
public record WishItem(MongoId Tpl, string Name, double Price);

/// <summary>
/// The items a player can ask a story character to look for, by name. Built once from the handbook
/// (so items added by other mods are in it) and without what she must never hand over: quest items
/// and what the game itself keeps out of rewards.
/// </summary>
[Injectable(InjectionType.Singleton)]
public class RunItemIndex(TemplateTable templates, LocaleService locales, ItemHelper itemHelper, ItemFilterService itemFilter)
{
    private readonly Lazy<Dictionary<MongoId, WishItem>> _items = new(() => Build(templates, locales, itemHelper, itemFilter));

    /// <summary>Everything she could bring back.</summary>
    public IEnumerable<WishItem> All => _items.Value.Values;

    public WishItem? Find(string? tpl) =>
        !string.IsNullOrEmpty(tpl) && MongoId.IsValidMongoId(tpl) && _items.Value.TryGetValue(tpl, out var item) ? item : null;

    /// <summary>Items whose name contains every word of <paramref name="query"/>, names that start with it first.</summary>
    public List<WishItem> Search(string query, int limit)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Sum(w => w.Length) < 2)
        {
            return [];
        }

        return _items.Value.Values
            .Where(i => words.All(w => i.Name.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(i => i.Name.StartsWith(words[0], StringComparison.OrdinalIgnoreCase))
            .ThenBy(i => i.Name.Length)
            .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .ToList();
    }

    private static Dictionary<MongoId, WishItem> Build(TemplateTable templates, LocaleService locales, ItemHelper itemHelper, ItemFilterService itemFilter)
    {
        var names = locales.GetLocaleDb("en");
        var items = new Dictionary<MongoId, WishItem>();
        foreach (var entry in templates.Handbook.Items)
        {
            var price = entry.Price ?? 0;
            if (price <= 0
                || !names.TryGetValue($"{entry.Id} Name", out var name) || string.IsNullOrWhiteSpace(name)
                || !itemHelper.IsValidItem(entry.Id)
                || itemFilter.IsItemBlacklisted(entry.Id)
                || itemFilter.IsItemRewardBlacklisted(entry.Id))
            {
                continue;
            }

            items[entry.Id] = new WishItem(entry.Id, name.Trim(), price);
        }

        return items;
    }
}
