using EFT;
using UnityEngine;
using UnityEngine.AI;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace SPTCompanions.Client.Raid;

// What her following asks of the parts that aren't back on SPT 5.0 yet, answered as if they weren't used. Each goes
// away when its own file comes back into the build (see the project file).

#if !RHEA_ORDERS
/// <summary>Orders (Command.cs, step 3): until then she always just follows.</summary>
internal static class Command
{
    internal enum Stance { Follow, Hold, Watch, Regroup }

    internal static Stance Current => Stance.Follow;
    internal static bool Holding => false;
    internal static bool Watching => false;
    internal static bool Regrouping => false;
    internal static Vector3 Spot => default;
    internal static Vector3 SpotEyes => default;
    internal static bool MarkedSince => false;
    internal static float Since => 0f;
    internal static Vector3 Facing => Vector3.forward;

    internal static bool FreshMark(out Vector3 place, out float age)
    {
        place = default;
        age = float.MaxValue;
        return false;
    }
}
#endif

/// <summary>Gaps in the bots' map (Crossings.cs, written for a map mod that no longer exists): until then only the game's own paths.</summary>
internal static class Crossings
{
    internal static bool FindPath(Vector3 from, Vector3 to, out Vector3[] corners)
    {
        var found = BotPathFinderCorePoints.FindPath(from, to, out Il2CppStructArray<Vector3> way);
        corners = way == null ? null : (Vector3[])way;
        return found;
    }

    internal static NavMeshPathStatus GoTo(BotOwner bot, Vector3 to, float reach) => bot.GoToPoint(to, true, reach, false, false);

    internal static void Walk(BotOwner bot, bool sprint)
    {
        bot.SetPose(1f);
        bot.SetTargetMoveSpeed(1f);
        bot.Sprint(sprint);
    }
}
