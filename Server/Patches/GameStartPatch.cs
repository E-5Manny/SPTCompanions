using System.Reflection;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Models.Common;
using SPTCompanions.Server.Services;

namespace SPTCompanions.Server.Patches;

/// <summary>
/// Runs when the game client starts a session, before it asks for the profile. Anything the client
/// has to find in the save from the first moment (her kit container) is put there from here. It is
/// also when a save that is in the middle of a quest gets whatever that quest lends the player and
/// they don't have, so a quest that gained such an item in an update isn't stuck.
/// </summary>
[Injectable]
public class GameStartPatch : AbstractPatch
{
    private static RunKitService? _kits;
    private static QuestReportService? _quests;

    public GameStartPatch(RunKitService kits, QuestReportService quests)
    {
        _kits = kits;
        _quests = quests;
    }

    protected override MethodBase? GetTargetMethod() =>
        typeof(GameController).GetMethod(nameof(GameController.GameStart));

    [PatchPrefix]
    public static void Prefix(MongoId sessionId)
    {
        _kits?.Ensure(sessionId);
        _quests?.ReplaceLostItems(sessionId);
    }
}
