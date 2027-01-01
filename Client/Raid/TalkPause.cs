using System;
using System.Reflection;
using Comfort.Common;
using EFT;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace SPTCompanions.Client.Raid;

/// <summary>
/// The raid standing still while the player talks with her. Three clocks have to stop:
/// Unity's (animations, physics, grenades, SAIN and the bot mods), the game's own real-time tick of every player
/// (movement, health, guns: it runs on a stopwatch and ignores Unity's), and the stopwatch behind
/// <see cref="DateTimeExtensions.UtcNow"/>, which the raid timer, the extracts and the trains count by.
/// The game asks the server for the time every couple of minutes (its keepalive) and puts that clock right when it is off, which
/// would give the raid timer the pause back. So for the rest of the raid the clock is held behind by as long as they talked
/// (<see cref="KeepClock"/>). The game's own check is compiled into the keepalive, so there is nothing there to patch.
/// </summary>
internal static class TalkPause
{
    private const string Tag = "Rhea in raid";

    // Not zero: the game and SAIN divide by the frame's time in places. Two minutes of talk is a hundredth of a second.
    private const float Slow = 0.0001f;

    private static float _scale = 1f;
    private static float _since;
    private static Il2CppSystem.Diagnostics.Stopwatch _clock;

    // How far this raid's clock is held behind (seconds), the raid it is for, and the clock's start as we left it
    private static double _behind;
    private static IntPtr _raid;
    private static long _clockFrom;

    /// <summary>The patches that hold the players' tick are in: without them the raid can't be paused.</summary>
    internal static bool Hooked;

    internal static bool Active { get; private set; }

    internal static void On()
    {
        if (Active)
        {
            return;
        }

        KeepClock();
        Active = true;
        _since = Time.realtimeSinceStartup;
        _scale = Time.timeScale > 0.01f ? Time.timeScale : 1f;
        Time.timeScale = Slow;
        try
        {
            _clock = DateTimeExtensions._stopwatch;
            _clock?.Stop();
            _clockFrom = DateTimeExtensions._startTimeUtc.Ticks;
            _raid = Raid();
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

        // Before the pause ends: a keepalive answered during it has put the clock right by as much of it as had gone
        KeepClock();
        Active = false;
        Time.timeScale = _scale;
        var lasted = Time.realtimeSinceStartup - _since;
        if (_clock != null)
        {
            _clock.Start();
            _clock = null;
            _behind += lasted;
        }

        try
        {
            // The sun counts real time too
            var sky = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance.GameDateTime : null;
            if (sky != null)
            {
                sky._realtimeSinceStartup += lasted;
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: the time of day moved on while you talked: {ex.Message}");
        }

        CompanionsPlugin.Log.LogInfo($"{Tag}: the raid goes on after {lasted:0} s.");
    }

    /// <summary>
    /// Every frame, twice: the game has just put its clock right, so it is set back by what they talked. When the raid is over
    /// the clock is let go, and is right again.
    /// </summary>
    internal static void KeepClock()
    {
        if (!Active && _behind <= 0d)
        {
            return;
        }

        try
        {
            if (Raid() != _raid)
            {
                var back = _behind;
                _behind = 0d;
                if (back > 0d)
                {
                    Shift(back);
                    CompanionsPlugin.Log.LogInfo($"{Tag}: the raid is over; the game's clock has its {back:0} s back.");
                }

                return;
            }

            var from = DateTimeExtensions._startTimeUtc.Ticks;
            if (from == _clockFrom)
            {
                return;
            }

            // Stopped with the pause, the clock is behind by what has gone of it too
            var behind = _behind + (Active && _clock != null ? Time.realtimeSinceStartup - _since : 0d);
            var moved = (from - _clockFrom) / 1e7d;
            Shift(-behind);
            CompanionsPlugin.Log.LogInfo($"{Tag}: the game put its clock on by {moved:0.0} s; set back {behind:0.0} s, so the raid timer keeps the pause.");
        }
        catch (Exception ex)
        {
            _behind = 0d;
            CompanionsPlugin.Log.LogWarning($"{Tag}: the raid timer gets the pause back: {ex.Message}");
        }
    }

    private static void Shift(double seconds)
    {
        DateTimeExtensions._startTimeUtc = DateTimeExtensions._startTimeUtc.AddSeconds(seconds);
        DateTimeExtensions._startTimeLocal = DateTimeExtensions._startTimeLocal.AddSeconds(seconds);
        _clockFrom = DateTimeExtensions._startTimeUtc.Ticks;
    }

    private static IntPtr Raid() => Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance.Pointer : IntPtr.Zero;

    /// <summary>Every frame: a pause nobody is talking in is let go, whatever went wrong.</summary>
    internal static void Tick()
    {
        KeepClock();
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
    public static void Prefix(Player __instance)
    {
        if (TalkPause.Active && !__instance.IsYourPlayer)
        {
            __instance._bodyupdated = true;
        }
    }
}
