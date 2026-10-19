using System.Reflection;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTCompanions.Server.Services;

namespace SPTCompanions.Server.Patches;

/// <summary>
/// While she works at a hideout area, its crafts run faster: on each hideout tick the time the server
/// adds to a craft there is multiplied by her speed. Only the progress number changes; the craft's
/// items and length are left alone, and fuel and generator rules still decide whether time counts.
/// The game client runs its own timer and is told the same speed (see the client's craft patch).
/// </summary>
[Injectable]
public class CraftSpeedPatch : AbstractPatch
{
    private static PresenceService? _presence;

    public CraftSpeedPatch(PresenceService presence)
    {
        _presence = presence;
    }

    protected override MethodBase? GetTargetMethod() =>
        typeof(HideoutHelper).GetMethod("UpdateProductionProgress", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

    [PatchPrefix]
    public static void Prefix(PmcData pmcData, MongoId prodId, out double __state)
    {
        __state = Progress(pmcData, prodId) ?? -1;
    }

    [PatchPostfix]
    public static void Postfix(PmcData pmcData, MongoId prodId, HideoutProduction recipe, double __state)
    {
        try
        {
            if (_presence == null || __state < 0 || recipe?.Continuous == true || (pmcData.SessionId ?? pmcData.Id) is not { } profile)
            {
                return;
            }

            var speed = _presence.CraftSpeed(profile.ToString(), recipe?.AreaType);
            if (speed <= 1
                || pmcData.Hideout?.Production == null
                || !pmcData.Hideout.Production.TryGetValue(prodId, out var craft)
                || craft?.Progress is not { } after
                || after <= __state)
            {
                return;
            }

            craft.Progress = Math.Min(__state + (after - __state) * speed, craft.ProductionTime ?? double.MaxValue);
        }
        catch
        {
            // A craft that runs at its own speed is better than a hideout tick that fails
        }
    }

    private static double? Progress(PmcData? pmcData, MongoId prodId)
    {
        try
        {
            return pmcData?.Hideout?.Production != null && pmcData.Hideout.Production.TryGetValue(prodId, out var craft) ? craft?.Progress : null;
        }
        catch
        {
            return null;
        }
    }
}
