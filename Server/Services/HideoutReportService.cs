using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTCompanions.Server.Config;
using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

public record HideoutAreaState(HideoutAreas Type, int Level, bool Constructing);

/// <summary>
/// What the player's hideout looks like right now, and a note in chat whenever an upgrade completes
/// (held, with its scene, until the player is next home: see <see cref="PresenceService"/>). Fed by <see cref="Patches.HideoutUpgradePatch"/>.
/// </summary>
[Injectable(InjectionType.Singleton)]
public class HideoutReportService(
    ISptLogger<HideoutReportService> logger,
    CompanionStore store,
    CompanionConfig config,
    CharacterCatalog characters,
    PresenceService presence,
    ProfileHelper profileHelper)
{
    private static readonly Dictionary<HideoutAreas, string> AreaNames = new()
    {
        [HideoutAreas.Vents] = "Ventilation",
        [HideoutAreas.Security] = "Security",
        [HideoutAreas.WaterCloset] = "Lavatory",
        [HideoutAreas.Stash] = "Stash",
        [HideoutAreas.Generator] = "Generator",
        [HideoutAreas.Heating] = "Heating",
        [HideoutAreas.WaterCollector] = "Water collector",
        [HideoutAreas.MedStation] = "Medstation",
        [HideoutAreas.Kitchen] = "Nutrition unit",
        [HideoutAreas.RestSpace] = "Rest space",
        [HideoutAreas.Workbench] = "Workbench",
        [HideoutAreas.IntelligenceCenter] = "Intelligence center",
        [HideoutAreas.ShootingRange] = "Shooting range",
        [HideoutAreas.Library] = "Library",
        [HideoutAreas.ScavCase] = "Scav case",
        [HideoutAreas.Illumination] = "Illumination",
        [HideoutAreas.PlaceOfFame] = "Hall of fame",
        [HideoutAreas.AirFilteringUnit] = "Air filtering unit",
        [HideoutAreas.SolarPower] = "Solar power",
        [HideoutAreas.BoozeGenerator] = "Booze generator",
        [HideoutAreas.BitcoinFarm] = "Bitcoin farm",
        [HideoutAreas.ChristmasIllumination] = "Christmas tree",
        [HideoutAreas.EmergencyWall] = "Defective wall",
        [HideoutAreas.Gym] = "Gym",
        [HideoutAreas.WeaponStand] = "Weapon rack",
        [HideoutAreas.WeaponStandSecondary] = "Second weapon rack",
        [HideoutAreas.EquipmentPresetsStand] = "Gear rack",
        [HideoutAreas.CircleOfCultists] = "Cultist circle",
    };

    public static string AreaName(HideoutAreas area) => AreaNames.GetValueOrDefault(area, area.ToString());

    /// <summary>The current level of every hideout area. Empty when the profile has no character yet.</summary>
    public IReadOnlyList<HideoutAreaState> Snapshot(string sessionId)
    {
        try
        {
            var areas = profileHelper.GetPmcProfile(sessionId)?.Hideout?.Areas;
            return areas == null
                ? []
                : areas.Select(a => new HideoutAreaState(a.Type, a.Level ?? 0, a.Constructing ?? false)).ToList();
        }
        catch
        {
            return [];
        }
    }

    /// <summary>Called from the upgrade patch. Never throws: a failure here must not break the upgrade.</summary>
    public void RecordUpgrade(MongoId sessionId, HideoutAreas area, int level)
    {
        try
        {
            var name = AreaName(area);
            var note = level <= 1 ? $"Hideout: {name} built." : $"Hideout: {name} upgraded to level {level}.";

            // The work is news for the next homecoming, and so is her scene about it
            _ = store.WithProfileAsync(sessionId.ToString(), scope =>
            {
                characters.EnsureSeeded(scope);
                presence.HoldHideout(scope, area, level);
                if (config.PostHideoutChatNote && scope.Find(scope.Data.ActiveCompanionId) is { } active)
                {
                    presence.Hold(scope, active, new ChatMessage
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        Role = ChatRoles.Event,
                        Text = note,
                        CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                    });
                }
            });

            logger.Info($"[Companions] {note}");
        }
        catch (Exception ex)
        {
            logger.Warning($"[Companions] Could not record the hideout upgrade: {ex.Message}");
        }
    }
}
