using System;
using System.Linq;
using EFT;
using UnityEngine;
using UnityEngine.AI;

namespace SPTCompanions.Client.Raid;

/// <summary>
/// Where she is told to be, from the order wheel: with the player (the default), holding a spot (Wait here, Go
/// there: she fights from it, cover only near it), watching a spot from near the player (Watch there), or coming
/// straight back (Regroup, even out of a fight). Her layers in <see cref="Follow"/> read it; this keeps it and ends
/// it when the player has gone too far.
/// </summary>
internal static class Command
{
    private const string Tag = "Rhea in raid";

    internal enum Stance
    {
        Follow,
        Hold,
        Watch,
        Regroup,
    }

    internal static Stance Current { get; private set; } = Stance.Follow;

    /// <summary>The spot she holds (Hold), or the spot she watches (Watch).</summary>
    internal static Vector3 Spot { get; private set; }

    /// <summary>Holding: the way she faces when nothing else draws her eye.</summary>
    internal static Vector3 Facing { get; private set; }

    internal static float Since { get; private set; }

    // Where the player stood when they told her to watch: a watch ends once they have moved on from there
    private static Vector3 _orderedFrom;

    /// <summary>Watching: where her eyes go, the spot itself on a wall or in a window, chest height over open ground.</summary>
    internal static Vector3 SpotEyes { get; private set; }

    /// <summary>The player marked an enemy after telling her to watch: their latest word.</summary>
    internal static bool MarkedSince => _markedSince > Since && Time.time - _markedSince <= MarkFresh;

    private static bool _arrived;

    // A marker on screen at a Go there / Watch there spot, for a few seconds after the order
    internal static Vector3 MarkerAt { get; private set; }
    internal static float MarkerUntil { get; private set; }

    /// <summary>The marker is a marked enemy's (red), not a spot's.</summary>
    internal static bool MarkerRed { get; private set; }

    // The enemy the player last marked: who, where it stood, when. Fresh for MarkFresh seconds
    private static Player _marked;
    private static Vector3 _markedAt;
    private static float _markedSince = -100f;
    private const float MarkFresh = 30f;
    private const float MarkRange = 300f;

    internal const float GoAtMost = 60f;
    internal const float AimFar = 150f;
    private const float WatchFar = 300f;
    private const float WatchAtLeast = 5f;
    private const float HoldEndsAt = 80f;
    private const float WatchEndsAt = 40f;
    // Her path to a spot behind the player can end 3.6 m from them, so no nearer than this
    private const float RegroupDone = 4f;
    private const float RegroupAtMost = 30f;

    internal static bool Holding => Current == Stance.Hold;
    internal static bool Watching => Current == Stance.Watch;
    internal static bool Regrouping => Current == Stance.Regroup;

    /// <summary>Told to stay or watch: the wheel's first slice reads "Follow me".</summary>
    internal static bool Away => Current == Stance.Hold || Current == Stance.Watch;

    /// <summary>The ground she keeps to: the spot while she holds it, otherwise the player.</summary>
    internal static Vector3 Anchor(Player main) => Holding ? Spot : main.Position;

    internal static void Reset()
    {
        Current = Stance.Follow;
        MarkerUntil = 0f;
        _marked = null;
        _markedSince = -100f;
        _tellSainUntil = -1f;
        _arrived = false;
    }

    internal static void Tick()
    {
        TellSain();
        var her = Along.Bot;
        var main = Along.Main;
        if (Current == Stance.Follow || her == null || main == null)
        {
            return;
        }

        if (Along.IsDown)
        {
            // Patched up, she starts again at the player's side
            Back("she went down", say: false);
            return;
        }

        switch (Current)
        {
            case Stance.Hold:
                var off = Vector3.Distance(main.Position, Spot);
                if (off > HoldEndsAt)
                {
                    Back($"the hold ends: you're {off:0} m off", say: true);
                }
                else if (!_arrived && Vector3.Distance(her.Position, Spot) < 2f)
                {
                    _arrived = true;
                    Voice(EPhraseTrigger.OnPosition);
                    if (CompanionsPlugin.RaidTrace.Value)
                    {
                        CompanionsPlugin.Log.LogInfo($"{Tag}: she is at her spot, {off:0.0} m from you.");
                    }
                }

                break;
            case Stance.Watch:
                var moved = Vector3.Distance(main.Position, _orderedFrom);
                if (moved > WatchEndsAt)
                {
                    Back($"the watch ends: you've moved {moved:0} m on", say: true);
                }

                break;
            case Stance.Regroup:
                var distance = Vector3.Distance(her.Position, main.Position);
                if (distance < RegroupDone)
                {
                    Current = Stance.Follow;
                    CompanionsPlugin.Log.LogInfo($"{Tag}: she has regrouped on you ({Time.time - Since:0} s).");
                }
                else if (Time.time - Since > RegroupAtMost)
                {
                    Current = Stance.Follow;
                    CompanionsPlugin.Log.LogInfo($"{Tag}: regroup given up after {RegroupAtMost:0} s, {distance:0} m from you; she follows as usual.");
                }

                break;
        }
    }

    private static void Back(string why, bool say)
    {
        Current = Stance.Follow;
        CompanionsPlugin.Log.LogInfo($"{Tag}: {why}; she follows you again.");
        if (say)
        {
            Say("Coming to you.");
            Voice(EPhraseTrigger.Going);
        }
    }

    // ---------- the orders ----------

    internal static void WaitHere()
    {
        var her = Along.Bot;
        var main = Along.Main;
        if (her == null || main == null)
        {
            return;
        }

        var spot = NavMesh.SamplePosition(her.Position, out var hit, 2f, NavMesh.AllAreas) ? hit.position : her.Position;
        var away = Flat(spot - main.Position);
        Hold(spot, away == Vector3.zero ? Flat(main.Transform.forward) : away);
        Say("Holding here.");
        Voice(EPhraseTrigger.Roger);
        CompanionsPlugin.Log.LogInfo($"{Tag}: order: Wait here ({Vector3.Distance(spot, main.Position):0.0} m from you).");
    }

    /// <summary>Why Go there can't be given now (for the wheel), or null; the spot it would send her to.</summary>
    internal static string GoRefusal(out Vector3 spot, out float route)
    {
        spot = default;
        route = -1f;
        var her = Along.Bot;
        var main = Along.Main;
        if (her == null || main == null)
        {
            return "she can't";
        }

        if (!Aim(main, AimFar, out var point))
        {
            return "point at the ground";
        }

        if (Vector3.Distance(point, main.Position) > GoAtMost)
        {
            return $"too far: {GoAtMost:0} m at most";
        }

        if (!NavMesh.SamplePosition(point, out var hit, 2f, NavMesh.AllAreas) && !NavMesh.SamplePosition(point, out hit, 5f, NavMesh.AllAreas))
        {
            return "she can't stand there";
        }

        spot = hit.position;
        // The game's own first try at her path (what her walking uses): no way there, no order
        if (!Crossings.FindPath(her.Position, spot, out var corners) || corners == null || corners.Length == 0
            || Vector3.Distance(corners[corners.Length - 1], spot) > 2.5f)
        {
            return "she can't get there";
        }

        route = 0f;
        for (var i = 1; i < corners.Length; i++)
        {
            route += Vector3.Distance(corners[i - 1], corners[i]);
        }

        return null;
    }

    internal static void GoThere()
    {
        var main = Along.Main;
        var why = GoRefusal(out var spot, out var route);
        if (why != null || main == null)
        {
            if (why != null)
            {
                Say(why == "she can't get there" ? "Can't get there." : $"Can't: {why}.");
            }

            return;
        }

        Hold(spot, Flat(main.Transform.forward));
        _arrived = false;
        Pin(spot, red: false);
        Say("Moving.");
        Voice(EPhraseTrigger.Going);
        CompanionsPlugin.Log.LogInfo($"{Tag}: order: Go there, {Vector3.Distance(spot, main.Position):0} m from you (path {route:0} m).");
    }

    internal static string WatchRefusal(out Vector3 point) => WatchRefusal(out point, out _, out _);

    private static string WatchRefusal(out Vector3 point, out bool ground, out string on)
    {
        point = default;
        ground = false;
        on = "";
        var main = Along.Main;
        if (Along.Bot == null || main == null)
        {
            return "she can't";
        }

        // What stops a bullet first: pointing at a house through a fence or a bush, the house is meant
        if (Physics.Raycast(View.Aim(main), out var hit, WatchFar, LayersMaskController.HighPolyWithTerrainMask, QueryTriggerInteraction.Ignore))
        {
            point = hit.point;
            ground = hit.normal.y > 0.6f;
            on = hit.collider != null ? hit.collider.name : "";
        }
        else if (Aim(main, WatchFar, out point))
        {
            ground = true;
            on = "something a bullet goes through";
        }
        else
        {
            return "point at something";
        }

        // A spot at her feet is no lookout: aiming at it from a metre away she twitched up and down
        return Vector3.Distance(point, main.Position) < WatchAtLeast ? "too close: point further out" : null;
    }

    internal static void WatchThere()
    {
        var main = Along.Main;
        if (WatchRefusal(out var point, out var ground, out var on) != null || main == null)
        {
            Say("Watch what? Point at it.");
            return;
        }

        Current = Stance.Watch;
        Spot = point;
        SpotEyes = ground ? point + Vector3.up * 1.2f : point;
        Since = Time.time;
        _orderedFrom = main.Position;
        Pin(point, red: false);
        Say("Eyes on it.");
        Voice(EPhraseTrigger.Covering);
        CompanionsPlugin.Log.LogInfo($"{Tag}: order: Watch there, {Vector3.Distance(point, main.Position):0} m from you, on {(ground ? "the ground" : "a side")} ({on}); "
                                     + $"{(View.ThirdPerson(main) ? $"third person, {Vector3.Angle(main.InteractionRay.direction, point - main.InteractionRay.origin):0.0}° off the reaching ray" : "first person")}.");
    }

    internal static void FollowMe()
    {
        Current = Stance.Follow;
        Say("On you.");
        Voice(EPhraseTrigger.Roger);
        CompanionsPlugin.Log.LogInfo($"{Tag}: order: Follow me.");
    }

    internal static void Regroup()
    {
        var her = Along.Bot;
        var main = Along.Main;
        if (her == null || main == null)
        {
            return;
        }

        if (Support.Busy)
        {
            Support.Interrupt("Coming.");
        }

        Current = Stance.Regroup;
        Since = Time.time;
        _marked = null;
        _markedSince = -100f;
        Say("Coming to you.");
        Voice(EPhraseTrigger.Going);
        CompanionsPlugin.Log.LogInfo($"{Tag}: order: Regroup, {Vector3.Distance(her.Position, main.Position):0} m from you.");
    }

    // ---------- marking an enemy: a tap of the wheel key ----------

    /// <summary>
    /// A mark still fresh: where the marked enemy stood when the player marked it, and how long ago. False once it
    /// is older than <see cref="MarkFresh"/> seconds or the enemy is dead.
    /// </summary>
    internal static bool FreshMark(out Vector3 place, out float age)
    {
        place = _markedAt;
        age = Time.time - _markedSince;
        if (_marked == null || age > MarkFresh)
        {
            return false;
        }

        try
        {
            return _marked.HealthController != null && _marked.HealthController.IsAlive;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Who the player marks: of the living, not the player, not her, within <see cref="MarkRange"/> m, the one
    /// nearest the line of the player's sights (3 degrees, 6 under 30 m), with the head or chest in clear view.
    /// Nobody hits a man at 150 m with a ray; the nearest to the line will do. Null when there is nobody.
    /// </summary>
    internal static string MarkRefusal(Player main, out Player target, out float angle)
    {
        target = null;
        angle = 180f;
        var world = Comfort.Common.Singleton<GameWorld>.Instance;
        if (Along.Bot == null || main == null || world == null)
        {
            return "she can't";
        }

        var ray = View.Aim(main);
        var mask = LayerMask.GetMask("HighPolyCollider", "Terrain");
        foreach (var someone in world.AllAlivePlayersList)
        {
            if (someone == null || someone == main || Along.IsHer(someone) || someone.HealthController == null || !someone.HealthController.IsAlive)
            {
                continue;
            }

            foreach (var part in new[] { BodyPartType.head, BodyPartType.body })
            {
                if (someone.MainParts == null || !someone.MainParts.TryGetValue(part, out var at) || at == null)
                {
                    continue;
                }

                var point = at.Position;
                var toward = point - ray.origin;
                var distance = toward.magnitude;
                if (distance > MarkRange || distance < 0.5f)
                {
                    continue;
                }

                var off = Vector3.Angle(ray.direction, toward);
                if (off > (distance < 30f ? 6f : 3f) || off >= angle)
                {
                    continue;
                }

                // In view: nothing solid between the player's eye and that part (a hit right by it counts as in view)
                if (Physics.Linecast(ray.origin, point, out var hit, mask, QueryTriggerInteraction.Ignore) && Vector3.Distance(hit.point, point) > 1f)
                {
                    continue;
                }

                target = someone;
                angle = off;
            }
        }

        return target == null ? "nobody in your sights" : null;
    }

    /// <summary>
    /// The enemy nearest the player's sights is hers now: hostile both ways whatever it was (the player's call),
    /// its squad with it, its place her last sighting of it (SAIN), and a red marker where it stood.
    /// </summary>
    internal static void MarkTarget()
    {
        var her = Along.Bot;
        var main = Along.Main;
        var group = Along.Group;
        if (her == null || main == null || group == null)
        {
            return;
        }

        var why = MarkRefusal(main, out var target, out var angle);
        if (why != null)
        {
            Say("Nothing to mark.");
            if (CompanionsPlugin.RaidTrace.Value)
            {
                CompanionsPlugin.Log.LogInfo($"{Tag}: mark: {why} (within 3 degrees, {MarkRange:0} m).");
            }

            return;
        }

        var place = target.Position;
        var distance = Vector3.Distance(main.Position, place);
        var bot = target.IsAI ? target.AIData?.BotOwner : null;
        var role = target.Profile?.Info?.Settings?.Role;
        if (role == WildSpawnType.gifter)
        {
            Say("That's Santa. No.");
            return;
        }

        var wasHers = group.IsEnemy(target);
        var wasTheirs = bot?.BotsGroup?.IsEnemy(her.GetPlayer) == true;
        Hostility.MakeEnemies(her, group, bot);
        _tellSainUntil = Time.time + 5f;
        _nextTellSain = 0f;

        _marked = target;
        _markedAt = place;
        _markedSince = Time.time;
        Pin(place, red: true);
        var metres = Mathf.Max(10, Mathf.RoundToInt(distance / 10f) * 10);
        Say($"Marked. {Along.Kind(role, target.Side)}, {metres} m.");
        Voice(EPhraseTrigger.OnFirstContact);
        CompanionsPlugin.Log.LogInfo($"{Tag}: mark: {role} {distance:0} m, {angle:0.0}° off your aim; hostile both ways now "
                                     + $"(was: hers {wasHers}, theirs {wasTheirs}).");
    }

    // SAIN takes an enemy only once the game's own rules call it one, which they look at a moment after the mark
    private static float _tellSainUntil = -1f;
    private static float _nextTellSain;

    private static void TellSain()
    {
        if (Time.time > _tellSainUntil || Time.time < _nextTellSain)
        {
            return;
        }

        _nextTellSain = Time.time + 0.25f;
        var her = Along.Bot;
        if (her == null || _marked == null || Along.Group?.IsEnemy(_marked) != true)
        {
            return;
        }

        if (Sain.Mark(her, _marked, _markedAt))
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: SAIN has your mark ({Time.time - _markedSince:0.0} s after it).");
            _tellSainUntil = -1f;
        }
        else if (!Sain.TakesMarks)
        {
            _tellSainUntil = -1f;
        }
    }

    private static void Hold(Vector3 spot, Vector3 facing)
    {
        Current = Stance.Hold;
        Spot = spot;
        Facing = facing == Vector3.zero ? Vector3.forward : facing;
        Since = Time.time;
        _arrived = true;
    }

    private static void Pin(Vector3 at, bool red)
    {
        MarkerAt = at;
        MarkerRed = red;
        MarkerUntil = Time.time + (red ? 6f : 4f);
    }

    /// <summary>What the player's sights rest on, out to <paramref name="range"/> m (not the player, not her).</summary>
    internal static bool Aim(Player main, float range, out Vector3 point)
    {
        point = default;
        try
        {
            var ray = View.Aim(main);
            foreach (var hit in Physics.RaycastAll(ray, range, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance))
            {
                if (hit.collider.GetComponentInParent<Player>() is { } someone && (someone == main || Along.IsHer(someone)))
                {
                    continue;
                }

                point = hit.point;
                return true;
            }
        }
        catch (Exception ex)
        {
            Along.TraceOnce($"couldn't see what you point at: {ex.Message}");
        }

        return false;
    }

    private static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v.sqrMagnitude < 0.0001f ? Vector3.zero : v.normalized;
    }

    private static void Say(string text) => EFT.Communications.NotificationManager.DisplayMessageNotification($"{Along.Name}: {text}");

    private static void Voice(EPhraseTrigger phrase)
    {
        try
        {
            Along.Bot?.BotTalk?.Say(phrase, true);
        }
        catch
        {
            // A voice line is never worth an error
        }
    }
}
