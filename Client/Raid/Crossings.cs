using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using UnityEngine;
using UnityEngine.AI;

namespace SPTCompanions.Client.Raid;

/// <summary>
/// Doorways and gaps the bots' map has no way through, though a person walks through them: the balcony door of the
/// Grand Chalet on Lighthouse, where the map stops 30 cm short on either side and sent her 75 m round the house
/// (2026-12-24). Each is joined with a link on the map itself, so every path of hers uses it. Some are known from the
/// start; the rest are learned from the player, who walks through one while the map says there is no way.
/// Some are too low to stand in (a hole in the wall by the Customs checkpoint, 1.5 m high, 2026-12-25): she ducks for
/// those, and they are priced out of every path but hers, because no other bot would duck.
/// The game's own walking crosses such a gap by itself: it moves a bot along its path and only wants the map near.
/// </summary>
internal static class Crossings
{
    private const float Every = 0.1f;
    // How far from the map the player may stand and still count as on it, and how long they may be off it
    private const float OnMap = 0.25f;
    private const float OffMapAtMost = 3f;
    private const float WidestGap = 2.5f;
    private const float HighestStep = 0.5f;
    // Not worth a join when the map's own way is hardly longer
    private const float RoundExtra = 6f;
    private const float DoorNear = 1.3f;
    private const int AtMost = 40;

    // Low ones: a kind of ground of their own on the map, cheap only while a path of hers is worked out
    private const int LowArea = 28;
    private const float LowShut = 500f;
    private const float Upright = 0.9f;
    private const float DuckFrom = 2.2f;
    private const float WalkFrom = 4f;

    /// <summary>Map id (lower case), one side, the other side, how upright she can be in it (1 is standing).</summary>
    private static readonly (string Map, Vector3 A, Vector3 B, float Pose, string What)[] Known =
    {
        ("lighthouse", new Vector3(-113.15f, 39.9f, 91.3f), new Vector3(-113.5f, 39.9f, 91.95f), 1f, "the chalet's balcony door"),
        ("bigmap", new Vector3(581.75f, -0.35f, -21.65f), new Vector3(581.65f, -0.4f, -22.6f), 0.3f, "the hole in the checkpoint's wall"),
        ("bigmap", new Vector3(576.88f, -0.13f, 4.62f), new Vector3(576.6f, -0.55f, 3.9f), 1f, "the gap by the checkpoint's tower"),
    };

    private static readonly List<(Vector3 A, Vector3 B, float Pose, string What, NavMeshLinkInstance Link)> Joined =
        new List<(Vector3 A, Vector3 B, float Pose, string What, NavMeshLinkInstance Link)>();

    private static readonly NavMeshPath Way = new NavMeshPath();
    private static string _map;
    private static NavMeshDoorLink[] _doors;
    private static float _next;
    private static bool _has;
    private static Vector3 _last;
    private static float _lastAt;
    private static float _checkAt = -1f;
    private static float _lowest = 1f;
    private static float _nextDuckLine;

    /// <summary>The game's own path for her, low gaps included.</summary>
    internal static bool FindPath(Vector3 from, Vector3 to, out Vector3[] corners)
    {
        NavMesh.SetAreaCost(LowArea, 1f);
        try
        {
            return BotPathFinderCorePoints.FindPath(from, to, out corners);
        }
        finally
        {
            NavMesh.SetAreaCost(LowArea, LowShut);
        }
    }

    /// <summary>Sends her walking, low gaps included (the game works the path out in this call).</summary>
    internal static NavMeshPathStatus GoTo(BotOwner bot, Vector3 to, float reach)
    {
        NavMesh.SetAreaCost(LowArea, 1f);
        try
        {
            return bot.GoToPoint(to, true, reach, false, false);
        }
        finally
        {
            NavMesh.SetAreaCost(LowArea, LowShut);
        }
    }

    /// <summary>Her pose and pace while she walks: upright, but ducked by a low gap, and never running at one.</summary>
    internal static void Walk(BotOwner bot, bool sprint)
    {
        var pose = 1f;
        foreach (var joined in Joined)
        {
            if (joined.Pose >= 1f)
            {
                continue;
            }

            var off = (joined.A + joined.B) / 2f - bot.Position;
            if (Mathf.Abs(off.y) > 1.5f || Flat(off) > WalkFrom)
            {
                continue;
            }

            sprint = false;
            if (Flat(off) <= DuckFrom)
            {
                pose = Mathf.Min(pose, joined.Pose);
                if (Time.time >= _nextDuckLine)
                {
                    _nextDuckLine = Time.time + 10f;
                    CompanionsPlugin.Log.LogInfo($"Rhea in raid: she ducks at {joined.What}.");
                }
            }
        }

        bot.SetPose(pose);
        bot.SetTargetMoveSpeed(1f);
        bot.Sprint(sprint);
    }

    internal static void Reset()
    {
        foreach (var joined in Joined)
        {
            NavMesh.RemoveLink(joined.Link);
        }

        Joined.Clear();
        _map = null;
        _doors = null;
        _has = false;
        _checkAt = -1f;
    }

    internal static void Tick()
    {
        var main = Along.Main;
        if (main == null || Time.time < _next)
        {
            return;
        }

        _next = Time.time + Every;
        if (_map == null)
        {
            Start();
        }

        if (_checkAt >= 0f && Time.time >= _checkAt)
        {
            _checkAt = -1f;
            foreach (var joined in Joined)
            {
                CompanionsPlugin.Log.LogInfo($"Rhea in raid: the way across {joined.What} is now {Length(joined.A, joined.B)}.");
            }
        }

        Learn(main);
    }

    private static void Start()
    {
        NavMesh.SetAreaCost(LowArea, LowShut);
        _map = Singleton<GameWorld>.Instance?.LocationId?.ToLowerInvariant() ?? "";
        _doors = UnityEngine.Object.FindObjectsOfType<NavMeshDoorLink>();
        foreach (var known in Known)
        {
            if (known.Map != _map)
            {
                continue;
            }

            if (NavMesh.SamplePosition(known.A, out var a, 0.5f, NavMesh.AllAreas) && NavMesh.SamplePosition(known.B, out var b, 0.5f, NavMesh.AllAreas))
            {
                Join(a.position, b.position, known.Pose, known.What);
            }
            else
            {
                CompanionsPlugin.Log.LogWarning($"Rhea in raid: {known.What} isn't where the bots' map had it; not joined.");
            }
        }
    }

    /// <summary>
    /// Follows the player's steps on the bots' map: two steps running with no way between them on it, or only a long
    /// one round, are a gap they have just walked through, crouched or not. Never one they jumped, climbed or crawled
    /// through (she can't follow there), nor a door's (the game takes her through those).
    /// </summary>
    private static void Learn(Player main)
    {
        var context = main.MovementContext;
        var walking = context != null && context.IsGrounded && !context.IsInPronePose
            && main.CurrentState?.Name is EPlayerState.Idle or EPlayerState.Run or EPlayerState.Sprint or EPlayerState.Transition;
        if (!walking)
        {
            _has = false;
            return;
        }

        _lowest = _has ? Mathf.Min(_lowest, main.PoseLevel) : main.PoseLevel;
        var position = main.Position;
        if (!NavMesh.SamplePosition(position, out var hit, 0.6f, NavMesh.AllAreas) || Flat(hit.position - position) > OnMap)
        {
            _has = _has && Time.time - _lastAt < OffMapAtMost;
            return;
        }

        var here = hit.position;
        if (_has)
        {
            var step = Flat(here - _last);
            if (step > 0.05f && step <= WidestGap && Mathf.Abs(here.y - _last.y) <= HighestStep
                && NavMesh.Raycast(_last, here, out _, NavMesh.AllAreas) && Joined.Count < AtMost)
            {
                Consider(_last, here);
            }
        }

        _has = true;
        _lowest = main.PoseLevel;
        _last = here;
        _lastAt = Time.time;
    }

    private static void Consider(Vector3 a, Vector3 b)
    {
        if (NavMesh.CalculatePath(a, b, NavMesh.AllAreas, Way) && Way.status == NavMeshPathStatus.PathComplete
            && Along.Length(Way) <= Vector3.Distance(a, b) + RoundExtra)
        {
            return;
        }

        var middle = (a + b) / 2f;
        foreach (var door in _doors)
        {
            if (door != null && Mathf.Abs(door.MidOpen.y - middle.y) < 2f && Flat(door.MidOpen - middle) < DoorNear)
            {
                return;
            }
        }

        // Her head a little lower than theirs was
        var low = _lowest < Upright;
        Join(a, b, low ? Mathf.Clamp(_lowest - 0.1f, 0f, 0.6f) : 1f, low ? "a low gap you went through" : "a gap you walked through");
    }

    private static void Join(Vector3 a, Vector3 b, float pose, string what)
    {
        var before = Length(a, b);
        try
        {
            var link = NavMesh.AddLink(new NavMeshLinkData
            {
                startPosition = a,
                endPosition = b,
                width = 0f,
                costModifier = -1f,
                bidirectional = true,
                area = pose < 1f ? LowArea : 0,
                agentTypeID = 0,
            });
            if (!link.valid)
            {
                CompanionsPlugin.Log.LogWarning($"Rhea in raid: {what} couldn't be joined on the bots' map.");
                return;
            }

            Joined.Add((a, b, pose, what, link));
            _checkAt = Time.time + 1f;
            CompanionsPlugin.Log.LogInfo($"Rhea in raid: {what} joined on the bots' map ({_map} {Text(a)} to {Text(b)}; the way was {before}).");
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"Rhea in raid: couldn't join {what}: {ex.Message}");
        }
    }

    private static string Length(Vector3 a, Vector3 b)
    {
        NavMesh.SetAreaCost(LowArea, 1f);
        try
        {
            return NavMesh.CalculatePath(a, b, NavMesh.AllAreas, Way) && Way.status == NavMeshPathStatus.PathComplete
                ? $"{Along.Length(Way):0.0} m" : "none";
        }
        finally
        {
            NavMesh.SetAreaCost(LowArea, LowShut);
        }
    }

    private static string Text(Vector3 at) => FormattableString.Invariant($"{at.x:0.00}, {at.y:0.00}, {at.z:0.00}");

    private static float Flat(Vector3 v)
    {
        v.y = 0f;
        return v.magnitude;
    }
}
