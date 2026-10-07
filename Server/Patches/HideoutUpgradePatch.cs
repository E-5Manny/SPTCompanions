using System.Reflection;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTCompanions.Server.Services;

namespace SPTCompanions.Server.Patches;

/// <summary>
/// Notices when a hideout area finishes upgrading. Read-only: it compares the area's level before
/// and after SPT handles the request, so a rejected upgrade is never reported.
/// </summary>
[Injectable]
public class HideoutUpgradePatch : AbstractPatch
{
    private static HideoutReportService? _hideout;

    public HideoutUpgradePatch(HideoutReportService hideout)
    {
        _hideout = hideout;
    }

    protected override MethodBase? GetTargetMethod() =>
        typeof(HideoutController).GetMethod(nameof(HideoutController.UpgradeComplete));

    [PatchPrefix]
    public static void Prefix(PmcData pmcData, HideoutUpgradeCompleteRequestData request, out int __state)
    {
        __state = LevelOf(pmcData, request);
    }

    [PatchPostfix]
    public static void Postfix(PmcData pmcData, HideoutUpgradeCompleteRequestData request, MongoId sessionID, int __state)
    {
        var level = LevelOf(pmcData, request);
        if (level > __state && request?.AreaType is { } area)
        {
            _hideout?.RecordUpgrade(sessionID, area, level);
        }
    }

    private static int LevelOf(PmcData? pmcData, HideoutUpgradeCompleteRequestData? request)
    {
        try
        {
            return pmcData?.Hideout?.Areas?.FirstOrDefault(a => a.Type == request?.AreaType)?.Level ?? -1;
        }
        catch
        {
            return -1;
        }
    }
}
