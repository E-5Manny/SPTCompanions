using System.Reflection;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Quests;
using SPTarkov.Server.Core.Models.Enums;
using SPTCompanions.Server.Services;

namespace SPTCompanions.Server.Patches;

/// <summary>
/// Notices when a trader's task is turned in. Read-only: it compares the quest's status before and
/// after SPT handles the request, so only a task that really became completed is reported.
/// </summary>
[Injectable]
public class QuestCompletePatch : AbstractPatch
{
    private static QuestReportService? _quests;

    public QuestCompletePatch(QuestReportService quests)
    {
        _quests = quests;
    }

    protected override MethodBase? GetTargetMethod() =>
        typeof(QuestController).GetMethod(nameof(QuestController.CompleteQuest));

    [PatchPrefix]
    public static void Prefix(PmcData pmcData, CompleteQuestRequestData request, out bool __state)
    {
        __state = IsCompleted(pmcData, request);
    }

    [PatchPostfix]
    public static void Postfix(PmcData pmcData, CompleteQuestRequestData request, MongoId sessionId, bool __state)
    {
        if (!__state && request != null && IsCompleted(pmcData, request))
        {
            _quests?.RecordCompletion(sessionId, request.QuestId);
        }
    }

    private static bool IsCompleted(PmcData? pmcData, CompleteQuestRequestData? request)
    {
        try
        {
            return request != null
                   && pmcData?.Quests?.FirstOrDefault(q => q.QId == request.QuestId)?.Status == QuestStatusEnum.Success;
        }
        catch
        {
            return false;
        }
    }
}
