using System.Reflection;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Helpers.Quest;
using SPTarkov.Server.Core.Models.Common;
using SPTCompanions.Server.Services;

namespace SPTCompanions.Server.Patches;

/// <summary>
/// The game's own conditions can't ask how close the two of them are, so a quest of hers that waits for a
/// stage of the story is taken out of the list of quests until the save is there.
/// </summary>
[Injectable]
public class QuestStagePatch : AbstractPatch
{
    private static QuestReportService? _quests;

    public QuestStagePatch(QuestReportService quests)
    {
        _quests = quests;
    }

    protected override MethodBase? GetTargetMethod() =>
        typeof(QuestHelper).GetMethod(nameof(QuestHelper.GetClientQuests));

    [PatchPostfix]
    public static void Postfix(MongoId sessionId, List<SPTarkov.Server.Core.Models.Eft.Common.Tables.Quest> __result) =>
        _quests?.HoldBack(sessionId.ToString(), __result);
}
