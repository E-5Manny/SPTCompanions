using System;
using Comfort.Common;
using EFT;
using UnityEngine;

namespace SPTCompanions.Client.Raid;

/// <summary>
/// The player's own fight. On her third 5.0 raid (2026-12-31) they were shooting Scavs right in front of them while she
/// watched their back: nothing told her about their shots, and with no enemy of her own she scouts, mostly where they
/// aren't looking. Now each shot of theirs tells her where the fight is.
/// </summary>
internal static partial class Along
{
    // How long after their last shot it is still where she looks first
    private const float ShotsCount = 8f;
    private const float ShotsReach = 250f;
    // Whom they are shooting at: the one nearest the line of their shot, within this many degrees of it (more close in)
    private const float OffAim = 6f;
    private const float OffAimNear = 14f;
    private const float NearIs = 25f;

    private static float _yourShotAt = -100f;
    private static Vector3 _yourAim;
    private static Vector3 _yourTarget;
    private static bool _yourTargetKnown;
    private static Player _yourMan;
    private static float _nextYourPick;
    private static float _nextYourLine;

    private static void ResetYourFight()
    {
        _yourShotAt = -100f;
        _yourTargetKnown = false;
        _yourMan = null;
        _nextYourPick = 0f;
        _nextYourLine = 0f;
    }

    /// <summary>The player has fired: which way, and at whom if one of the living is near that line and in view.</summary>
    internal static void YouFired()
    {
        if (Main == null || Bot == null)
        {
            return;
        }

        var now = Time.time;
        var fresh = now - _yourShotAt > ShotsCount;
        _yourShotAt = now;
        if (now < _nextYourPick && !fresh)
        {
            return;
        }

        // Automatic fire: a look around twice a second is plenty
        _nextYourPick = now + 0.5f;
        _yourAim = Main.LookDirection.normalized;
        var eye = Main.Position + Vector3.up * 1.5f;
        var solid = LayerMask.GetMask("HighPolyCollider", "Terrain");
        var players = Singleton<GameWorld>.Instance?.AllAlivePlayersList;
        Player best = null;
        var least = float.MaxValue;
        for (var i = 0; players != null && i < players.Count; i++)
        {
            var player = players[i];
            if (player == null || !player.IsAI || IsHer(player))
            {
                continue;
            }

            var chest = player.Position + Vector3.up * 1.2f;
            var toward = chest - eye;
            var away = toward.magnitude;
            var off = Vector3.Angle(_yourAim, toward);
            if (away > ShotsReach || off > (away < NearIs ? OffAimNear : OffAim) || off >= least)
            {
                continue;
            }

            // The head too: they may be shooting at one who is behind something
            if (Physics.Linecast(eye, chest, solid, QueryTriggerInteraction.Ignore)
                && Physics.Linecast(eye, chest + Vector3.up * 0.4f, solid, QueryTriggerInteraction.Ignore))
            {
                continue;
            }

            best = player;
            least = off;
        }

        // With nobody found on this shot, the one they were shooting at a moment ago still stands
        if (best != null)
        {
            _yourTarget = best.Position;
            _yourMan = best;
            _yourTargetKnown = true;
        }
        else if (fresh)
        {
            _yourTargetKnown = false;
        }

        if (CompanionsPlugin.RaidTrace.Value && now >= _nextYourLine)
        {
            _nextYourLine = now + 5f;
            CompanionsPlugin.Log.LogInfo($"{Tag}: you're shooting: {(best == null ? "at nobody she can make out" : $"at a {best.Profile?.Info?.Settings?.Role} {Vector3.Distance(best.Position, Main.Position):0} m from you, {least:0}° off your aim")}; "
                + $"she was looking {Vector3.Angle(Flat(Bot.LookDirection), Flat(_yourAim)):0}° away from it, {Ahead(_yourTargetKnown ? _yourTarget : Main.Position + _yourAim * 50f)}.");
        }
    }

    /// <summary>Whom the player is shooting at, if they fired in the last seconds: where that one was, and how long ago the last shot was.</summary>
    internal static bool YourTarget(out Vector3 place, out float age)
    {
        place = _yourTarget;
        age = Time.time - _yourShotAt;
        // Once that one is down the fight is wherever she knows of next, or still the way they shot
        return _yourTargetKnown && age <= ShotsCount && _yourMan != null && _yourMan.HealthController is { IsAlive: true };
    }

    /// <summary>Which way the player is shooting, even when she can't tell at whom.</summary>
    internal static bool YourAim(out Vector3 direction)
    {
        direction = _yourAim;
        return Time.time - _yourShotAt <= ShotsCount && direction != Vector3.zero;
    }

    /// <summary>
    /// A spot nearer an enemy than the player is, by more than that many metres: ahead of them. She never takes one (the
    /// user's rule for her: they take point).
    /// </summary>
    internal static bool IsAhead(Vector3 spot, Vector3 enemy, float by) =>
        Main != null && Vector3.Distance(spot, enemy) < Vector3.Distance(Main.Position, enemy) - by;

    /// <summary>For the log: how far in front of the player or behind them she is, toward that place.</summary>
    private static string Ahead(Vector3 enemy)
    {
        var by = Vector3.Distance(Main.Position, enemy) - Vector3.Distance(Bot.Position, enemy);
        return $"{Mathf.Abs(by):0.0} m {(by > 0f ? "AHEAD of" : "behind")} you";
    }

    private static Vector3 Flat(Vector3 direction) => new Vector3(direction.x, 0f, direction.z);
}
