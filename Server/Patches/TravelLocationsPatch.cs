using System.Reflection;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTCompanions.Server.Services;

namespace SPTCompanions.Server.Patches;

/// <summary>
/// Travel: away from home, every map but the one the player is at goes to the game as locked, so the
/// map select shows it as "Location not available" and won't start it. The game asks for the list
/// after every raid. The map objects are the database's own, so the locked ones are copies.
/// At home nothing is locked here: a Scav run may go anywhere, so the client locks for PMC raids only.
/// </summary>
[Injectable]
public class TravelLocationsPatch : AbstractPatch
{
    private static TravelService? _travel;

    public TravelLocationsPatch(TravelService travel)
    {
        _travel = travel;
    }

    protected override MethodBase? GetTargetMethod() =>
        typeof(LocationController).GetMethod(nameof(LocationController.GenerateAll));

    [PatchPostfix]
    public static void Postfix(MongoId sessionId, LocationsGenerateAllResponse __result)
    {
        try
        {
            if (_travel?.At(sessionId.ToString()) is not { } at || __result?.Locations == null)
            {
                return;
            }

            var open = _travel.RaidMaps(at);
            foreach (var (key, location) in __result.Locations.ToList())
            {
                if (location?.Id is { } id && !open.Contains(id, StringComparer.OrdinalIgnoreCase) && location.Locked != true)
                {
                    __result.Locations[key] = location with { Locked = true };
                }
            }
        }
        catch
        {
            // A map list with every map open is better than none
        }
    }
}
