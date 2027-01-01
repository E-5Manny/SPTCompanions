using System;
using System.Reflection;
using Comfort.Common;
using EFT;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace SPTCompanions.Client.Raid;

/// <summary>
/// Someone killed: nobody is credited with her (no kill in the player's stats or tasks, nothing for a bot), and the
/// ones she puts down herself are counted for her report. Every player and bot of a raid is a LocalPlayer.
/// </summary>
public class AlongKilledPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(LocalPlayer), nameof(LocalPlayer.OnBeenKilledByAggressor));

    [PatchPrefix]
    public static bool Prefix(LocalPlayer __instance, IPlayer aggressor)
    {
        try
        {
            if (!Along.Active)
            {
                return true;
            }

            if (Along.IsHer(__instance))
            {
                return false;
            }

            if (Along.IsHer(aggressor))
            {
                Along.Killed();
                if (CompanionsPlugin.RaidTrace.Value)
                {
                    CompanionsPlugin.Log.LogInfo($"Rhea in raid: she put down a {__instance.Profile?.Info?.Settings?.Role} ({Along.Kills} so far).");
                }
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"Rhea in raid: a kill: {ex.Message}");
        }

        return true;
    }
}

/// <summary>
/// The raid stopping, with the world and her bot still there: her report goes to the server now, before
/// the game sends the raid's own end after its black screen.
/// </summary>
public class AlongRaidStopPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(LocalGame), nameof(LocalGame.Stop));

    [PatchPrefix]
    public static void Prefix(LocalGame __instance, string profileId)
    {
        try
        {
            if (__instance.Status == GameStatus.Stopping || __instance.Status == GameStatus.Stopped)
            {
                return;
            }

            var main = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance.MainPlayer : null;
            if (main != null && main.ProfileId != profileId)
            {
                return;
            }

            Along.RaidStopping();
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Rhea in raid: raid end: {ex}");
        }
    }
}

/// <summary>
/// While the raid is still loading (the local game setting up its bots, behind the loading screen): asks the server
/// whether she comes and loads her look and kit then, so she can be brought in the moment the raid starts. Loaded in
/// the raid itself, the game gives such work only what is left of a frame: about two minutes on a busy map on 4.1.
/// </summary>
public class AlongPreloadPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(LocalGame), nameof(LocalGame.LocalBotsSpawnInitialization));

    [PatchPostfix]
    public static void Postfix(LocalGame __instance)
    {
        try
        {
            var world = __instance.GameWorld;
            if (world == null || string.IsNullOrEmpty(world.LocationId) || __instance.Profile == null)
            {
                CompanionsPlugin.Log.LogInfo("Rhea in raid: the raid isn't far enough along to ask for her; asking as it starts.");
                return;
            }

            Along.Preload(world, __instance.Profile.Side == EPlayerSide.Savage);
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Rhea in raid: couldn't ask for her while the raid loads: {ex}");
        }
    }
}

/// <summary>The player's shots, so she knows where their fight is. (SAIN listens to the same method, for every bot's.)</summary>
public class AlongYourShotPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(Player), nameof(Player.OnMakingShot));

    [PatchPostfix]
    public static void Postfix(Player __instance)
    {
        try
        {
            if (Along.Active && Along.IsMain(__instance))
            {
                Along.YouFired();
            }
        }
        catch (Exception ex)
        {
            Along.TraceOnce($"your shot: {ex.Message}");
        }
    }
}
