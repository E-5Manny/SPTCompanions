using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTCompanions.Server.Config;
using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

/// <summary>What the perks a save has earned do to the road, all of them together.</summary>
public record RoadEffects
{
    /// <summary>What a road costs, after the perks and never below road.json's minCost.</summary>
    public RoadCost Cost { get; init; } = new();

    /// <summary>Encounter weights multiplied by kind.</summary>
    public Dictionary<string, double> KindWeight { get; init; } = [];

    public double RestPrice { get; init; } = 1;
    public bool Scout { get; init; }

    /// <summary>A taxi from home to any place, and from any place back home.</summary>
    public bool TaxiOut { get; init; }
    public bool TaxiHome { get; init; }

    /// <summary>Orders from traders away; null without the perk.</summary>
    public RoadOrderPerk? Orders { get; init; }

    /// <summary>At home, the traders away open for their tasks (no buying, selling, services or hand-ins).</summary>
    public bool Tasks { get; init; }

    /// <summary>Added to road.json's chance of a quiet road (night vision).</summary>
    public double Quiet { get; init; }

    public double Weight(string kind) => KindWeight.GetValueOrDefault(kind, 1);
}

/// <summary>
/// Road perks (road.json "perks"): the hideout, Fence's standing and her story making the road easier.
/// Read from the save every time they are asked for, so building an area counts at once.
/// </summary>
[Injectable(InjectionType.Singleton)]
public class RoadPerks(CompanionConfig config, CharacterCatalog characters, SceneService scenes, PresenceService presence)
{
    public const string FenceTrader = "579dc571d53a0658a154fbec";

    // Read from the card, not through TravelService, which asks these perks which traders to open
    private RoadRules? Rules => characters.All.FirstOrDefault(c => c.Travel != null)?.Travel?.Road;

    /// <summary>The perks that count for this save: every earned one, but only the last earned of a group.</summary>
    public List<RoadPerk> Earned(CompanionStore.ProfileScope scope, PmcData? pmc)
    {
        var earned = (Rules?.Perks ?? []).Where(p => Has(scope, pmc, p)).ToList();
        return earned.Where(p => p.Group.Length == 0 || earned.Last(o => o.Group == p.Group) == p).ToList();
    }

    public RoadEffects Effects(CompanionStore.ProfileScope scope, PmcData? pmc)
    {
        var rules = Rules;
        if (rules == null)
        {
            return new RoadEffects();
        }

        var earned = Earned(scope, pmc);
        var weights = new Dictionary<string, double>();
        foreach (var (kind, factor) in earned.SelectMany(p => p.KindWeight))
        {
            weights[kind] = weights.GetValueOrDefault(kind, 1) * factor;
        }

        return new RoadEffects
        {
            Cost = new RoadCost
            {
                Energy = Math.Max(Math.Min(rules.MinCost, rules.Cost.Energy), rules.Cost.Energy - earned.Sum(p => p.Energy)),
                Hydration = Math.Max(Math.Min(rules.MinCost, rules.Cost.Hydration), rules.Cost.Hydration - earned.Sum(p => p.Hydration)),
            },
            KindWeight = weights,
            RestPrice = earned.Aggregate(1.0, (price, p) => price * p.RestPrice),
            Scout = earned.Any(p => p.Scout),
            TaxiOut = earned.Any(p => p.Taxi == "out"),
            TaxiHome = earned.Any(p => p.Taxi == "home"),
            Orders = earned.LastOrDefault(p => p.Orders != null)?.Orders,
            Tasks = earned.Any(p => p.Tasks),
        };
    }

    /// <summary>
    /// Every perk for the page: the ones that count, and the ones still to earn (of a group, only the next
    /// level up), each with what it needs.
    /// </summary>
    public List<RoadPerkView> Views(CompanionStore.ProfileScope scope, PmcData? pmc)
    {
        var all = Rules?.Perks ?? [];
        var counting = Earned(scope, pmc);
        var views = new List<RoadPerkView>();
        foreach (var perk in all)
        {
            var earned = counting.Contains(perk);
            if (perk.Group.Length > 0)
            {
                // A group shows the level that counts and the next one up
                var group = all.Where(p => p.Group == perk.Group).ToList();
                var top = counting.FirstOrDefault(p => p.Group == perk.Group);
                var next = group.Skip(top == null ? 0 : group.IndexOf(top) + 1).FirstOrDefault();
                if (perk != top && perk != next)
                {
                    continue;
                }
            }

            views.Add(new RoadPerkView
            {
                Id = perk.Id,
                Name = perk.Name,
                Blurb = perk.Blurb,
                Earned = earned,
                Needs = perk.NeedsText.Length > 0 ? perk.NeedsText : Describe(perk.Needs),
            });
        }

        return views;
    }

    private bool Has(CompanionStore.ProfileScope scope, PmcData? pmc, RoadPerk perk)
    {
        var forced = config.DebugRoadPerks.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return forced.Contains("all", StringComparer.OrdinalIgnoreCase)
               || forced.Contains(perk.Id, StringComparer.OrdinalIgnoreCase)
               || Holds(scope, pmc, perk.Needs);
    }

    /// <summary>Whether the save has what <paramref name="needs"/> asks for (perks and encounters both ask).</summary>
    public bool Holds(CompanionStore.ProfileScope scope, PmcData? pmc, RoadNeeds needs)
    {
        if (needs.AnyOf is { Count: > 0 } any)
        {
            return any.Any(n => Holds(scope, pmc, n));
        }

        if (needs.Area is { Length: > 0 } name)
        {
            if (!Enum.TryParse<HideoutAreas>(name, out var type)
                || pmc?.Hideout?.Areas?.FirstOrDefault(a => a.Type == type) is not { } area
                || (area.Level ?? 0) < needs.Level)
            {
                return false;
            }
        }

        if (needs.Fence is { } fence
            && (pmc?.TradersInfo?.GetValueOrDefault(new MongoId(FenceTrader))?.Standing ?? 0) < fence)
        {
            return false;
        }

        var companion = scope.Find(scope.Data.ActiveCompanionId);
        if (needs.Unlock is { Length: > 0 } unlock && (companion == null || !scenes.IsUnlocked(scope, companion, unlock)))
        {
            return false;
        }

        if (needs.Stage is { } stage && (companion?.StoryStage ?? 0) < stage)
        {
            return false;
        }

        if (needs.Quest is { Length: > 0 } quest
            && pmc?.Quests?.FirstOrDefault(q => q.QId.ToString() == quest)?.Status != QuestStatusEnum.Success)
        {
            return false;
        }

        if (needs.Awake && (companion == null || presence.IsResting(scope, companion)))
        {
            return false;
        }

        if (needs.Together is { } together && TripState.Together(scope, true) != together)
        {
            return false;
        }

        return true;
    }

    /// <summary>"Gym", "Intelligence center level 2", "Fence standing 2.0", joined with "or" for any of several.</summary>
    private static string Describe(RoadNeeds needs)
    {
        if (needs.AnyOf is { Count: > 0 } any)
        {
            return string.Join(", or ", any.Select(Describe));
        }

        var parts = new List<string>();
        if (needs.Area is { Length: > 0 } name)
        {
            var area = Enum.TryParse<HideoutAreas>(name, out var type) ? HideoutReportService.AreaName(type) : name;
            parts.Add(needs.Level > 1 ? $"{area} level {needs.Level}" : area);
        }

        if (needs.Fence is { } fence)
        {
            parts.Add($"Fence standing {fence:0.0}");
        }

        if (needs.Unlock is { Length: > 0 } unlock)
        {
            parts.Add($"the story ({unlock})");
        }

        return string.Join(" and ", parts);
    }
}
