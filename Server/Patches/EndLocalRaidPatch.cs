using System.Reflection;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Match;
using SPTarkov.Server.Core.Services.InRaid;
using SPTCompanions.Server.Services;

namespace SPTCompanions.Server.Patches;

/// <summary>
/// Reads the end-of-raid payload (map, outcome, kills, loot) before SPT processes it.
/// Read-only: it never changes what the server does with the raid.
/// </summary>
[Injectable]
public class EndLocalRaidPatch : AbstractPatch
{
    private static RaidReportService? _reports;

    public EndLocalRaidPatch(RaidReportService reports)
    {
        _reports = reports;
    }

    protected override MethodBase? GetTargetMethod() =>
        typeof(LocationLifecycleService).GetMethod(nameof(LocationLifecycleService.EndLocalRaidAsync));

    [PatchPrefix]
    public static void Prefix(MongoId sessionId, EndLocalRaidRequestData request)
    {
        _reports?.Record(sessionId, request);
    }
}
