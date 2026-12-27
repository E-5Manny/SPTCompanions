using System;
using System.Reflection;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace SPTCompanions.Client.Patches;

/// <summary>
/// A fix for the game itself, not for Rhea: Factory froze for good while loading in winter (every Factory load from
/// 2026-12-13, when SPT's season turned to winter). Found with a thread dump (2026-12-22): Factory's winter setup
/// (<c>FactoryWinterController.SetupWinter</c> → <c>StaticDeferredDecalRenderer.ReInitialize</c>) disposes the decal
/// renderer's <c>TextureQuadTree</c>s, and <c>Dispose</c> waits on the static <c>_treesLock</c>. The trees' worker
/// thread holds that lock while it sleeps (100 ms a pass), lets go and takes it again at once, every pass; under
/// Wine the waiting main thread never wakes in time to get it, so the load waits forever. The game's own switch
/// <c>TextureQuadTree.ThreadSkipJob</c> makes the worker sleep without the lock, so it is set while the main thread
/// creates or disposes a tree (both take the lock) and put back after. The worker only works out mipmap levels for
/// decals; skipping a pass for the length of a load costs nothing anyone sees.
/// </summary>
public static class WinterDecalFix
{
    private static int _depth;
    private static bool _was;
    private static bool _told;

    internal static void Init()
    {
        try
        {
            new TreeDisposePatch().Enable();
            new TreeCreatePatch().Enable();
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"Factory winter fix: couldn't hook the decal trees: {ex.Message}");
        }
    }

    internal static void Enter()
    {
        if (_depth++ == 0)
        {
            _was = TextureQuadTree.ThreadSkipJob;
            TextureQuadTree.ThreadSkipJob = true;
            if (!_told)
            {
                _told = true;
                CompanionsPlugin.Log.LogInfo("Factory winter fix: the decal trees' worker steps aside while they are made or "
                    + "disposed (the game froze here on Factory in winter).");
            }
        }
    }

    internal static void Leave()
    {
        if (_depth > 0 && --_depth == 0)
        {
            TextureQuadTree.ThreadSkipJob = _was;
        }
    }

    public class TreeDisposePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(TextureQuadTree), nameof(TextureQuadTree.Dispose));

        [PatchPrefix]
        public static void Prefix() => Enter();

        [PatchFinalizer]
        public static void Finalizer() => Leave();
    }

    public class TreeCreatePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Constructor(typeof(TextureQuadTree), Type.EmptyTypes);

        [PatchPrefix]
        public static void Prefix() => Enter();

        [PatchFinalizer]
        public static void Finalizer() => Leave();
    }
}
