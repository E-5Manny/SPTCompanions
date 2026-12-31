using System.Reflection;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Match;
using SPTarkov.Server.Core.Services.InRaid;
using SPTCompanions.Server.Services;

namespace SPTCompanions.Server.Patches;

/// <summary>
/// Notes the game's own time of day in the raid that is starting (day or night side, Factory day or
/// night), so the story clock knows when the player got there, and, from home, that a trip starts. A raid
/// of hers that never ended is forgotten.
/// Read-only: the raid starts as it would.
/// </summary>
[Injectable]
public class RaidStartPatch : AbstractPatch
{
    private static PresenceService? _presence;
    private static TravelService? _travel;
    private static RunService? _runs;

    public RaidStartPatch(PresenceService presence, TravelService travel, RunService runs)
    {
        _presence = presence;
        _travel = travel;
        _runs = runs;
    }

    protected override MethodBase? GetTargetMethod() =>
        typeof(LocationLifecycleService).GetMethod(nameof(LocationLifecycleService.StartLocalRaidAsync));

    [PatchPrefix]
    public static void Prefix(MongoId sessionId, StartLocalRaidRequestData request)
    {
        if (TravelService.IsTutorial(request?.Location))
        {
            return;
        }

        _presence?.RaidStarted(sessionId, request?.Location, request?.TimeVariant, _travel?.IsAway(sessionId.ToString()) == true);
        _travel?.RaidStarted(sessionId);
        _runs?.AlongRaidStarts(sessionId);
    }
}
