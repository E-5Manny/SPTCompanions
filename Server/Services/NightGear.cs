using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

/// <summary>
/// What the player wears for a night road (road.json "night"): the best tier among the lights and night
/// vision on their gear. Items are sorted into tiers from the live item table, the first time it is asked
/// (in game, when every mod has added its items), so a mod's flashlight or goggles count like the game's:
/// by base class, by the game's night vision settings, by the slot they sit in, or by road.json's list.
/// </summary>
[Injectable(InjectionType.Singleton)]
public class NightGear(ISptLogger<NightGear> logger, TemplateTable templates, ItemHelper itemHelper)
{
    /// <summary>Equipment slots that are worn: what sits in them (and what is mounted on that) is on the player, not packed.</summary>
    private static readonly HashSet<string> Worn =
        ["FirstPrimaryWeapon", "SecondPrimaryWeapon", "Holster", "Headwear", "Earpiece", "FaceCover", "Eyewear", "ArmorVest", "TacticalVest"];

    private readonly object _lock = new();
    private Dictionary<MongoId, (int Tier, string By)>? _tiers;
    private RoadNight? _builtFor;

    /// <summary>The best tier the player wears (the first tier, walking in the dark, when nothing counts).</summary>
    public RoadNightTier? Best(PmcData? pmc, RoadNight night)
    {
        if (night.Tiers.Count == 0)
        {
            return null;
        }

        var items = pmc?.Inventory?.Items;
        var equipment = pmc?.Inventory?.Equipment?.ToString();
        if (items == null || equipment == null)
        {
            return night.Tiers[0];
        }

        var tiers = Tiers(night);
        var byId = items.ToDictionary(i => i.Id.ToString());
        var parents = items.Where(i => i.ParentId != null).Select(i => i.ParentId!).ToHashSet();
        var best = 0;
        foreach (var item in items)
        {
            var tier = tiers.TryGetValue(item.Template, out var known) ? known.Tier : -1;
            if (tier < 0 && item.SlotId is { } slot && !parents.Contains(item.Id.ToString())
                && itemHelper.GetItem(item.Template).Value?.Properties?.Slots?.Any() != true
                && !night.Mounts.Any(m => MongoId.IsValidMongoId(m) && itemHelper.IsOfBaseclass(item.Template, new MongoId(m))))
            {
                // A mod's device that is none of the above, sitting in a light's or goggles' slot with nothing on it
                // (and nothing it could hold, and not a mount: an empty goggles mount sits in the same slot)
                tier = night.Tiers.FindLastIndex(t => t.Slots.Contains(slot, StringComparer.OrdinalIgnoreCase));
            }

            if (tier > best && IsWorn(item, byId, equipment))
            {
                best = tier;
            }
        }

        return night.Tiers[best];
    }

    /// <summary>Every item that counts as a tier above the first, for the tools.</summary>
    public List<NightGearItemView> List(RoadNight night) =>
        Tiers(night)
            .Where(t => t.Value.Tier > 0)
            .Select(t => new NightGearItemView
            {
                Tpl = t.Key.ToString(),
                Name = itemHelper.GetItemName(t.Key) ?? "",
                Tier = night.Tiers[t.Value.Tier].Id,
                By = t.Value.By,
                Parent = itemHelper.GetItem(t.Key).Value?.Parent is { } parent ? itemHelper.GetItem(parent).Value?.Name ?? "" : "",
            })
            .OrderBy(i => i.Tier).ThenBy(i => i.Name)
            .ToList();

    /// <summary>On the player and not packed: every link up to the equipment is a worn slot or something mounted.</summary>
    private static bool IsWorn(Item item, Dictionary<string, Item> byId, string equipment)
    {
        var at = item;
        for (var depth = 0; depth < 32; depth++)
        {
            if (at.SlotId is not { } slot)
            {
                return false;
            }

            if (at.ParentId == equipment)
            {
                return Worn.Contains(slot);
            }

            if (!slot.StartsWith("mod_", StringComparison.OrdinalIgnoreCase) || at.ParentId == null || !byId.TryGetValue(at.ParentId, out var parent))
            {
                return false;
            }

            at = parent;
        }

        return false;
    }

    /// <summary>Template id to tier (an index into the tiers) and why, built once from the live item table.</summary>
    private Dictionary<MongoId, (int Tier, string By)> Tiers(RoadNight night)
    {
        lock (_lock)
        {
            if (_tiers != null && ReferenceEquals(_builtFor, night))
            {
                return _tiers;
            }

            var tiers = new Dictionary<MongoId, (int Tier, string By)>();
            var parents = night.Tiers.Select(t => t.Parents.Where(MongoId.IsValidMongoId).Select(p => new MongoId(p)).ToList()).ToList();
            foreach (var (id, template) in templates.Items)
            {
                if (template.Type != "Item")
                {
                    continue;
                }

                if (night.Extra.TryGetValue(id.ToString(), out var extra))
                {
                    var index = night.Tiers.FindIndex(t => t.Id == extra);
                    if (index > 0)
                    {
                        tiers[id] = (index, "extra");
                    }

                    continue;
                }

                for (var i = night.Tiers.Count - 1; i > 0; i--)
                {
                    var tier = night.Tiers[i];
                    var props = template.Properties;
                    if (tier.NightVisionProps && props?.Intensity != null && props.Mask is { Length: > 0 })
                    {
                        tiers[id] = (i, "props");
                        break;
                    }

                    if (parents[i].Any(p => itemHelper.IsOfBaseclass(id, p)) && !NotLight(id, night))
                    {
                        tiers[id] = (i, "parent");
                        break;
                    }
                }
            }

            _tiers = tiers;
            _builtFor = night;
            var counts = night.Tiers.Skip(1).Select((t, i) => $"{tiers.Count(x => x.Value.Tier == i + 1)} {t.Id}");
            logger.Info($"[Companions] Night gear: {string.Join(", ", counts)} (the game's items and the mods')");
            return tiers;
        }
    }

    /// <summary>A light by its class that lights nothing: a laser sight, a rangefinder.</summary>
    private bool NotLight(MongoId id, RoadNight night)
    {
        if (night.NotLight.Count == 0)
        {
            return false;
        }

        var name = itemHelper.GetItemName(id) ?? "";
        return night.NotLight.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase));
    }
}
