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
/// Wider ones it doesn't: a bot more than 40 cm off the map is put back at its edge. Shallow water is left out of the
/// map (the creek by the village on Lighthouse, 7 m of it, 2026-12-26), so a strip of map is laid along the steps the
/// player took through it, and joined to both banks.
/// </summary>
internal static class Crossings
{
    private const float Every = 0.1f;
    // How far from the map the player may stand and still count as on it, and how long they may be off it
    private const float OnMap = 0.25f;
    private const float WidestGap = 2.5f;
    // A gap is joined straight across only when they went about straight through it
    private const float GapWalked = 4f;
    // Off the ground this long is a jump, not a step; longer than the other, a fall
    private const float Airborne = 0.35f;
    private const float Falling = 1.2f;
    private const float LongestJump = 4.5f;
    private const float HighestStep = 0.5f;
    // Not worth a join when the map's own way is hardly longer
    private const float RoundExtra = 6f;
    private const float DoorNear = 1.3f;
    private const int AtMost = 40;

    // Wide ones: how far they may have walked off the map, and the strip laid along it
    private const float LongestWalk = 30f;
    private const float StepLength = 0.25f;
    private const float StripHalf = 0.6f;
    private const float StripFrom = 0.3f;
    private const float HeadRoom = 1.35f;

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

    // Their steps since they left the map, and the strips laid along such steps
    private static readonly List<Vector3> Steps = new List<Vector3>();
    private static readonly List<(Vector3 A, Vector3 B, NavMeshData Data, NavMeshDataInstance Instance)> Strips =
        new List<(Vector3 A, Vector3 B, NavMeshData Data, NavMeshDataInstance Instance)>();

    private static readonly NavMeshPath Way = new NavMeshPath();
    private static string _map;
    private static NavMeshDoorLink[] _doors;
    private static float _next;
    private static bool _has;
    private static Vector3 _last;
    private static float _groundedAt;
    private static float _walked;
    private static bool _cramped;
    private static bool _inAir;
    private static bool _jumped;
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
        foreach (var strip in Strips)
        {
            NavMesh.RemoveNavMeshData(strip.Instance);
            UnityEngine.Object.Destroy(strip.Data);
        }

        Strips.Clear();
        _map = null;
        _doors = null;
        Forget();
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
                if (joined.What != null)
                {
                    CompanionsPlugin.Log.LogInfo($"Rhea in raid: the way across {joined.What} is now {Length(joined.A, joined.B)}.");
                }
            }

            foreach (var strip in Strips)
            {
                CompanionsPlugin.Log.LogInfo($"Rhea in raid: the way across the water or gap at {Text(strip.A)} is now {Length(strip.A, strip.B)}.");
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
    /// one round, are a gap they have just walked through, crouched or not; steps off the map and back on it are a wide
    /// one. Never one they climbed or crawled through (she can't follow there), nor a door's (the game takes her
    /// through those). A jump counts only on the way across a wide one, over ground she can walk.
    /// </summary>
    private static void Learn(Player main)
    {
        var context = main.MovementContext;
        var state = main.CurrentState?.Name;
        var walking = state is EPlayerState.Idle or EPlayerState.Run or EPlayerState.Sprint or EPlayerState.Transition;
        if (context == null || context.IsInPronePose || !(walking || state is EPlayerState.Jump or EPlayerState.FallDown or EPlayerState.JumpLanding))
        {
            Forget();
            return;
        }

        if (!walking || !context.IsGrounded)
        {
            // Uneven ground lets go of them for a moment
            _inAir = true;
            _jumped |= state == EPlayerState.Jump || Time.time - _groundedAt > Airborne;
            if (Time.time - _groundedAt > Falling)
            {
                Forget();
            }

            return;
        }

        _groundedAt = Time.time;
        if (_inAir)
        {
            _inAir = false;
            if (_has && !Level(Steps.Count > 0 ? Steps[Steps.Count - 1] : _last, main.Position))
            {
                Forget();
            }
        }

        _lowest = _has ? Mathf.Min(_lowest, main.PoseLevel) : main.PoseLevel;
        var position = main.Position;
        if (!NavMesh.SamplePosition(position, out var hit, 0.6f, NavMesh.AllAreas) || Flat(hit.position - position) > OnMap)
        {
            StepOff(position);
            return;
        }

        var here = hit.position;
        if (_has && Joined.Count < AtMost)
        {
            var step = Flat(here - _last);
            var from = Steps.Count > 0 ? Steps[Steps.Count - 1] : _last;
            if (step > 0.05f && Mathf.Abs(here.y - from.y) <= HighestStep && NavMesh.Raycast(_last, here, out _, NavMesh.AllAreas))
            {
                var walked = _walked + Flat(here - from);
                if (!_jumped && step <= WidestGap && walked <= GapWalked && Mathf.Abs(here.y - _last.y) <= HighestStep)
                {
                    Consider(_last, here);
                }
                else if (Steps.Count > 1)
                {
                    ConsiderWide(_last, here, walked);
                }
            }
        }

        Forget();
        _has = true;
        _lowest = main.PoseLevel;
        _last = here;
    }

    private static void Forget()
    {
        _has = false;
        _walked = 0f;
        _cramped = false;
        _jumped = false;
        Steps.Clear();
    }

    /// <summary>A step of theirs where the bots' map has nothing.</summary>
    private static void StepOff(Vector3 position)
    {
        if (!_has)
        {
            return;
        }

        var from = Steps.Count > 0 ? Steps[Steps.Count - 1] : _last;
        var step = Flat(position - from);
        if (Mathf.Abs(position.y - from.y) > HighestStep || step > LongestJump || _walked + step > LongestWalk)
        {
            Forget();
            return;
        }

        if (step >= StepLength)
        {
            Steps.Add(position);
            _walked += step;
            _cramped |= Physics.Raycast(position + Vector3.up * 0.4f, Vector3.up, HeadRoom, LayersMaskController.PlayerStaticCollisionsMask);
        }
    }

    /// <summary>Ground all the way from one place to the other, and nothing in between: what they jumped wasn't a hole or a wall.</summary>
    private static bool Level(Vector3 from, Vector3 to)
    {
        var up = Vector3.up * 0.5f;
        if (Mathf.Abs(from.y - to.y) > HighestStep || Physics.Linecast(from + up, to + up, LayersMaskController.PlayerStaticCollisionsMask))
        {
            return false;
        }

        var parts = Mathf.CeilToInt(Flat(to - from) / 0.3f);
        for (var i = 1; i < parts; i++)
        {
            if (!Physics.Raycast(Vector3.Lerp(from, to, i / (float)parts) + up, Vector3.down, 1f, LayersMaskController.PlayerStaticCollisionsMask))
            {
                return false;
            }
        }

        return true;
    }

    private static void Consider(Vector3 a, Vector3 b)
    {
        if (HasWay(a, b, Vector3.Distance(a, b)) || ByDoor((a + b) / 2f))
        {
            return;
        }

        // Her head a little lower than theirs was
        var low = _lowest < Upright;
        Join(a, b, low ? Mathf.Clamp(_lowest - 0.1f, 0f, 0.6f) : 1f, low ? "a low gap you went through" : "a gap you walked through");
    }

    /// <summary>A stretch they walked with no map under it. Somewhere she couldn't stand up isn't laid: she would have to creep all of it.</summary>
    private static void ConsiderWide(Vector3 a, Vector3 b, float walked)
    {
        if (HasWay(a, b, walked) || (_cramped && _lowest < Upright) || Steps.Exists(ByDoor))
        {
            return;
        }

        try
        {
            Lay(a, b, walked);
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"Rhea in raid: couldn't lay a way where you crossed at {Text(a)}: {ex}");
        }
    }

    /// <summary>The map gets there as it is, and not much further round than they walked.</summary>
    private static bool HasWay(Vector3 a, Vector3 b, float walked) =>
        NavMesh.CalculatePath(a, b, NavMesh.AllAreas, Way) && Way.status == NavMeshPathStatus.PathComplete && Along.Length(Way) <= walked + RoundExtra;

    private static bool ByDoor(Vector3 at)
    {
        foreach (var door in _doors)
        {
            if (door != null && Mathf.Abs(door.MidOpen.y - at.y) < 2f && Flat(door.MidOpen - at) < DoorNear)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Lays a strip of map along their steps from one bank to the other. It stops just short of both, so that each end
    /// of the two links finds its own piece of map.
    /// </summary>
    private static void Lay(Vector3 a, Vector3 b, float walked)
    {
        var line = new List<Vector3> { Vector3.MoveTowards(a, Steps[0], StripFrom) };
        line.AddRange(Steps.FindAll(s => Flat(s - a) > StripFrom + 0.2f && Flat(s - b) > StripFrom + 0.2f));
        line.Add(Vector3.MoveTowards(b, Steps[Steps.Count - 1], StripFrom));

        // A piece for each step, overlapping at the turns; the map's builder makes one surface of them
        var corners = new List<Vector3>();
        var faces = new List<int>();
        for (var i = 1; i < line.Count; i++)
        {
            var way = line[i] - line[i - 1];
            if (Flat(way) < 0.05f)
            {
                continue;
            }

            way /= Flat(way);
            var side = new Vector3(way.z, 0f, -way.x) * StripHalf;
            var start = line[i - 1] - way * (i > 1 ? 0.3f : 0f) + Vector3.up * 0.03f;
            var end = line[i] + way * (i < line.Count - 1 ? 0.3f : 0f) + Vector3.up * 0.03f;
            var first = corners.Count;
            corners.AddRange(new[] { start - side, start + side, end + side, end - side });
            faces.AddRange(new[] { first, first + 2, first + 1, first, first + 3, first + 2 });
        }

        var mesh = new Mesh();
        mesh.SetVertices(corners);
        mesh.SetTriangles(faces, 0);
        mesh.RecalculateBounds();
        var bounds = mesh.bounds;
        bounds.Expand(2f);
        var settings = NavMesh.GetSettingsByID(0);
        settings.agentRadius = 0.16f;
        settings.agentHeight = 1f;
        settings.agentClimb = 0.38f;
        settings.agentSlope = 55f;
        settings.minRegionArea = 0f;
        settings.overrideVoxelSize = true;
        settings.voxelSize = 0.08f;
        var data = NavMeshBuilder.BuildNavMeshData(settings, new List<NavMeshBuildSource>
        {
            new NavMeshBuildSource { shape = NavMeshBuildSourceShape.Mesh, sourceObject = mesh, transform = Matrix4x4.identity, area = 0 },
        }, bounds, Vector3.zero, Quaternion.identity);
        UnityEngine.Object.Destroy(mesh);
        if (data == null)
        {
            CompanionsPlugin.Log.LogWarning($"Rhea in raid: the game made no map of where you crossed at {Text(a)}.");
            return;
        }

        var before = Length(a, b);
        var instance = NavMesh.AddNavMeshData(data);
        var on = NavMesh.SamplePosition(Inside(line[0], line[1]), out var near, 0.25f, NavMesh.AllAreas);
        var off = NavMesh.SamplePosition(Inside(line[line.Count - 1], line[line.Count - 2]), out var far, 0.25f, NavMesh.AllAreas);
        if (!on || !off || !Join(a, near.position, 1f, null) || !Join(far.position, b, 1f, null))
        {
            CompanionsPlugin.Log.LogWarning($"Rhea in raid: the way where you crossed at {Text(a)} couldn't be joined to the banks ({on}, {off}).");
            NavMesh.RemoveNavMeshData(instance);
            UnityEngine.Object.Destroy(data);
            return;
        }

        Strips.Add((a, b, data, instance));
        CompanionsPlugin.Log.LogInfo($"Rhea in raid: {walked:0.0} m you crossed with nothing on the bots' map laid as a way for her ({_map} {Text(a)} to {Text(b)}; the way was {before}).");
    }

    private static Vector3 Inside(Vector3 end, Vector3 next) => Vector3.MoveTowards(end, next, 0.25f);

    private static bool Join(Vector3 a, Vector3 b, float pose, string what)
    {
        var before = what == null ? null : Length(a, b);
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
                CompanionsPlugin.Log.LogWarning($"Rhea in raid: {what ?? "a bank"} couldn't be joined on the bots' map.");
                return false;
            }

            Joined.Add((a, b, pose, what, link));
            _checkAt = Time.time + 1f;
            if (what != null)
            {
                CompanionsPlugin.Log.LogInfo($"Rhea in raid: {what} joined on the bots' map ({_map} {Text(a)} to {Text(b)}; the way was {before}).");
            }

            return true;
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"Rhea in raid: couldn't join {what ?? "a bank"}: {ex.Message}");
            return false;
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
