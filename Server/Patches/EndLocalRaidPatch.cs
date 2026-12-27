using System.Reflection;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Match;
using SPTarkov.Server.Core.Services.InRaid;
using SPTCompanions.Server.Services;

namespace SPTCompanions.Server.Patches;

/// <summary>
/// Reads the end-of-raid payload (map, outcome, kills, loot) before SPT processes it, and lets a
/// loot run she was sent on come home. It never changes what the server does with the raid.
/// </summary>
[Injectable]
public class EndLocalRaidPatch : AbstractPatch
{
    private static RaidReportService? _reports;
    private static RunService? _runs;
    private static QuestReportService? _quests;
    private static TravelService? _travel;

    public EndLocalRaidPatch(RaidReportService reports, RunService runs, QuestReportService quests, TravelService travel)
    {
        _reports = reports;
        _runs = runs;
        _quests = quests;
        _travel = travel;
    }

    protected override MethodBase? GetTargetMethod() =>
        typeof(LocationLifecycleService).GetMethod(nameof(LocationLifecycleService.EndLocalRaidAsync));

    [PatchPrefix]
    public static void Prefix(MongoId sessionId, EndLocalRaidRequestData request)
    {
        if (TravelService.IsTutorial(request.ServerId))
        {
            return;
        }

        // Her part first, if she came: it goes into the raid's own note, which is the one she answers
        var along = _runs?.AlongEnded(sessionId);
        _reports?.Record(sessionId, request, along);
        _runs?.RaidEnded(sessionId, along != null);
    }

    /// <summary>
    /// Once the server has worked through the raid, and the player's losses are known; and the traders
    /// switched to match where the player now is, before the game reloads the profile.
    /// </summary>
    [PatchPostfix]
    public static void Postfix(MongoId sessionId, ref Task __result)
    {
        __result = After(__result, sessionId);
    }

    private static async Task After(Task raid, MongoId sessionId)
    {
        await raid;
        _quests?.ReplaceLostItems(sessionId);
        if (_travel != null)
        {
            await _travel.ApplyAsync(sessionId);
        }
    }
}
