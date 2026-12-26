using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Comfort.Common;
using EFT;
using HarmonyLib;
using SPT.Reflection.Patching;
using UnityEngine;

namespace SPTCompanions.Client.Raid;

/// <summary>
/// The raid standing still while the player talks with her. Three clocks have to stop:
/// Unity's (animations, physics, grenades, SAIN and the bot mods), the game's own real-time tick of every player
/// (movement, health, guns: it runs on a stopwatch and ignores Unity's), and the stopwatch behind
/// <see cref="DateTimeExtensions.UtcNow"/>, which the raid timer, the extracts and the trains count by.
/// </summary>
internal static class TalkPause
{
    private const string Tag = "Rhea in raid";

    // Not zero: the game and SAIN divide by the frame's time in places. Two minutes of talk is a hundredth of a second.
    private const float Slow = 0.0001f;

    private static readonly FieldInfo ClockField = AccessTools.Field(typeof(DateTimeExtensions), "_stopwatch");
    private static readonly FieldInfo SkyField = AccessTools.Field(typeof(GameDateTime), "_realtimeSinceStartup");

    private static float _scale = 1f;
    private static float _since;
    private static Stopwatch _clock;

    /// <summary>The patches that hold the players' tick are in: without them the raid can't be paused.</summary>
    internal static bool Hooked;

    internal static bool Active { get; private set; }

    internal static void On()
    {
        if (Active)
        {
            return;
        }

        Active = true;
        _since = Time.realtimeSinceStartup;
        _scale = Time.timeScale > 0.01f ? Time.timeScale : 1f;
        Time.timeScale = Slow;
        try
        {
            _clock = ClockField?.GetValue(null) as Stopwatch;
            _clock?.Stop();
        }
        catch (Exception ex)
        {
            _clock = null;
            CompanionsPlugin.Log.LogWarning($"{Tag}: the raid timer couldn't be stopped: {ex.Message}");
        }

        CompanionsPlugin.Log.LogInfo($"{Tag}: the raid is paused{(_clock == null ? " (but its timer runs on)" : "")}.");
    }

    internal static void Off()
    {
        if (!Active)
        {
            return;
        }

        Active = false;
        Time.timeScale = _scale;
        _clock?.Start();
        _clock = null;
        var lasted = Time.realtimeSinceStartup - _since;
        try
        {
            // The sun counts real time too
            var sky = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance.GameDateTime : null;
            if (sky != null && SkyField != null)
            {
                SkyField.SetValue(sky, (float)SkyField.GetValue(sky) + lasted);
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: the time of day moved on while you talked: {ex.Message}");
        }

        CompanionsPlugin.Log.LogInfo($"{Tag}: the raid goes on after {lasted:0} s.");
    }

    /// <summary>Every frame: a pause nobody is talking in is let go, whatever went wrong.</summary>
    internal static void Tick()
    {
        if (Active && !Talk.BlocksInput)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: the raid was paused with nobody talking; it goes on.");
            Off();
        }
    }
}

/// <summary>The players' tick (movement, health, guns), held while the raid is paused.</summary>
public class TalkPauseUpdatePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(GameWorldUnityTickListener), "Update");

    [PatchPrefix]
    public static bool Prefix() => !TalkPause.Active;
}

/// <summary>The same on the physics step.</summary>
public class TalkPauseFixedPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(GameWorldUnityTickListener), "FixedUpdate");

    [PatchPrefix]
    public static bool Prefix() => !TalkPause.Active;
}

/// <summary>The bots' thinking.</summary>
public class TalkPauseBotsPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotsController), "UpdateByUnity");

    [PatchPrefix]
    public static bool Prefix() => !TalkPause.Active;
}

/// <summary>
/// Everybody else's hands stay on their guns in the pause. A body's animation is drawn every frame whatever the players' tick
/// does, but the game only fits the arms to the gun (and the spine to the look) in a frame that had a tick: without one, her
/// front arm was held out as if it gripped something that wasn't there.
/// </summary>
public class TalkPausePosePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(Player), nameof(Player.LateUpdate));

    [PatchPrefix]
    public static void Prefix(Player __instance, ref bool ____bodyupdated)
    {
        if (TalkPause.Active && !__instance.IsYourPlayer)
        {
            ____bodyupdated = true;
        }
    }
}

/// <summary>For marking where her scenes happen: a key writes where the player stands to BepInEx/RheaSpots.log.</summary>
internal static class SpotNotes
{
    private static int _count;

    internal static void Tick()
    {
        var key = CompanionsPlugin.SpotKey.Value;
        if (key.MainKey == KeyCode.None || !(key.Modifiers.Any() ? key.IsDown() : Input.GetKeyDown(key.MainKey))
            || !Singleton<GameWorld>.Instantiated)
        {
            return;
        }

        try
        {
            var world = Singleton<GameWorld>.Instance;
            var main = world.MainPlayer;
            if (main == null || main is HideoutPlayer)
            {
                return;
            }

            _count++;
            var at = main.Position;
            var line = FormattableString.Invariant(
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  #{_count}  {world.LocationId}  x {at.x:0.00}  y {at.y:0.00}  z {at.z:0.00}  facing {main.Rotation.x:0}");
            File.AppendAllText(Path.Combine(BepInEx.Paths.BepInExRootPath, "RheaSpots.log"), line + Environment.NewLine);
            CompanionsPlugin.Log.LogInfo($"Spot noted: {line}");
            EFT.Communications.NotificationManager.DisplayMessageNotification($"Spot #{_count} noted.");
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"Couldn't note the spot: {ex.Message}");
            EFT.Communications.NotificationManager.DisplayWarningNotification("Couldn't note the spot (see LogOutput.log).");
        }
    }
}
