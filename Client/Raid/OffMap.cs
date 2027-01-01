using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using UnityEngine;
using UnityEngine.AI;

namespace SPTCompanions.Client.Raid;

/// <summary>
/// Where the player walks off the bots' map (the snipers' ground at a flare extract on Ground Zero, 2026-12-31: the map
/// ends at the line and she stood there while they left). A bot can't be put where there is no map, so a strip of map is
/// laid along the player's own steps as they take them, and joined to the map where they left it; she follows on it like
/// on any other ground. Only over ground they walked, never where they climbed or crawled, and only for that raid.
/// Two bits of map with a step, a kerb or a drop between them (a ledge by a ramp, the same evening: she ran 46 m off
/// and back to come up it) are joined with a link where the player went from one to the other.
/// </summary>
internal static class OffMap
{
    private const string Tag = "Rhea in raid";
    private const float Every = 0.1f;

    // The map stops a little short of walls, so this near still counts as on it; laid once nothing is this near
    private const float OnMap = 0.7f;
    private const float NoneNear = 1.5f;

    // Map lower or higher than this is another floor (the road below a ledge), not what they stand on
    private const float SameFloor = 0.45f;

    // From one bit of map, or a strip, to the next: how far across, how high she can be taken up and how far down
    private const float WidestGap = 2.5f;
    private const float HighestUp = 1.1f;
    private const float DeepestDown = 2.5f;
    private const float RoundExtra = 6f;
    private const float DoorNear = 1.3f;
    private const int GapsAtMost = 40;

    private const float StepLength = 0.4f;
    private const float StepReach = 2.5f;
    private const float HighestStep = 0.5f;
    private const float LayFrom = 2f;
    private const float LayAgain = 1.5f;
    private const float Longest = 120f;
    private const float StripWide = 1.2f;
    private const float HeadRoom = 1.35f;
    private const int StripsAtMost = 12;

    private sealed class Strip
    {
        internal Vector3 Edge;
        internal readonly List<Vector3> Steps = new List<Vector3>();
        internal readonly List<(Vector3 From, Vector3 To)> Parts = new List<(Vector3, Vector3)>();
        internal float Walked;
        internal float Laid;
        internal NavMeshData Data;
        internal NavMeshDataInstance Instance;
        internal readonly List<NavMeshLinkInstance> Links = new List<NavMeshLinkInstance>();
    }

    private static readonly List<Strip> Strips = new List<Strip>();
    private static readonly List<NavMeshLinkInstance> Gaps = new List<NavMeshLinkInstance>();
    private static readonly List<Vector3> Doorways = new List<Vector3>();
    private static readonly NavMeshPath Way = new NavMeshPath();
    private static Strip _now;
    private static bool _hasEdge;
    private static Vector3 _edge;
    private static float _next;
    private static bool _looked;
    private static bool _off;
    private static NavMeshBuildSettings _settings;

    internal static void Reset()
    {
        foreach (var strip in Strips)
        {
            Lift(strip);
        }

        Strips.Clear();
        foreach (var gap in Gaps)
        {
            NavMesh.RemoveLink(gap);
        }

        Gaps.Clear();
        Doorways.Clear();
        _now = null;
        _hasEdge = false;
        _looked = false;
        _off = false;
        _next = 0f;
    }

    internal static void Tick()
    {
        var main = Along.Main;
        if (_off || main == null || Time.time < _next)
        {
            return;
        }

        _next = Time.time + Every;
        try
        {
            if (!_looked)
            {
                _looked = true;
                Look();
            }

            if (!_off)
            {
                Follow(main);
            }
        }
        catch (Exception ex)
        {
            _off = true;
            CompanionsPlugin.Log.LogWarning($"{Tag}: laying a way where the bots' map ends threw, so not in this raid: {ex}");
        }
    }

    /// <summary>What kind of map this raid's bots walk on: a piece or a link of another kind never joins it.</summary>
    private static void Look()
    {
        NavMeshData stock = null;
        var widest = -1f;
        foreach (var data in Resources.FindObjectsOfTypeAll<NavMeshData>())
        {
            if (data == null)
            {
                continue;
            }

            var size = data.sourceBounds.size;
            if (size.x * size.z > widest)
            {
                widest = size.x * size.z;
                stock = data;
            }
        }

        if (stock == null)
        {
            _off = true;
            CompanionsPlugin.Log.LogWarning($"{Tag}: the bots' map wasn't found; no way is laid where it ends.");
            return;
        }

        _settings = stock.buildSettings;
        foreach (var door in UnityEngine.Object.FindObjectsOfType<NavMeshDoorLink>())
        {
            Doorways.Add(door.MidOpen);
        }

        Along.Trace($"the bots' map is {stock.name}, kind {_settings.agentTypeID}");
    }

    private static void Follow(Player main)
    {
        var context = main.MovementContext;
        // Mid-jump, mid-climb: where they stand after it is what counts
        if (context == null || !context.IsGrounded || context.IsInPronePose
            || !(main.CurrentStateName is EPlayerState.Idle or EPlayerState.Run or EPlayerState.Sprint or EPlayerState.Transition))
        {
            return;
        }

        var position = main.Position;
        if (NavMesh.SamplePosition(position, out var hit, OnMap + 0.3f, NavMesh.AllAreas) && Flat(hit.position - position) <= OnMap
            && Mathf.Abs(hit.position.y - position.y) <= SameFloor
            && (_now == null || Nearest(_now, hit.position, out var off) < 0 || off > OnMap))
        {
            // On the map, and not on the strip being laid
            if (_now?.Data != null)
            {
                Finish(_now, hit.position);
            }

            else if (_hasEdge)
            {
                Gap(_edge, hit.position);
            }

            _now = null;
            _hasEdge = true;
            _edge = hit.position;
            return;
        }

        if (_now == null)
        {
            var level = _hasEdge && Walkable(_edge, position);
            if (!_hasEdge || Strips.Count >= StripsAtMost || (!level && !Reachable(_edge, position)))
            {
                _hasEdge = false;
                return;
            }

            // Up a kerb or down one the strip starts where they stood after it, and a link makes the step
            _now = new Strip { Edge = _edge };
            _now.Steps.Add(level ? _edge : position);
        }

        if (!Step(_now, position))
        {
            NextLevel(position);
            return;
        }

        var fresh = _now.Walked - _now.Laid;
        if (fresh >= (_now.Data == null ? LayFrom : LayAgain)
            && (_now.Data != null || !NavMesh.SamplePosition(position, out var other, NoneNear, NavMesh.AllAreas)
                || Mathf.Abs(other.position.y - position.y) > SameFloor))
        {
            Lay(_now);
        }
    }

    /// <summary>
    /// They stand where the strip can't be walked to from: down or up from it, or the strip never got going (still on
    /// the way up a kerb). What there is of it is kept, and the next one starts from its end.
    /// </summary>
    private static void NextLevel(Vector3 position)
    {
        if (_now.Data == null)
        {
            _hasEdge = Reachable(_now.Edge, position);
            _edge = _now.Edge;
        }
        else
        {
            if (_now.Walked > _now.Laid)
            {
                Lay(_now);
            }

            var last = _now.Steps[_now.Steps.Count - 1];
            _hasEdge = NavMesh.SamplePosition(last, out var end, 0.5f, NavMesh.AllAreas) && Reachable(end.position, position);
            _edge = end.position;
        }

        _now = null;
    }

    /// <summary>One more step of theirs, joined to the nearest one before it that can be walked from; false when none can.</summary>
    private static bool Step(Strip strip, Vector3 position)
    {
        var nearest = Nearest(strip, position, out var off);
        if (nearest < 0 || !Walkable(strip.Steps[nearest], position))
        {
            return false;
        }

        if (off < StepLength || strip.Walked >= Longest
            || Physics.Raycast(position + Vector3.up * 0.4f, Vector3.up, HeadRoom, LayersMaskController.HighPolyWithTerrainMask))
        {
            return true;
        }

        strip.Parts.Add((strip.Steps[nearest], position));
        strip.Steps.Add(position);
        strip.Walked += off;
        return true;
    }

    private static int Nearest(Strip strip, Vector3 to, out float off)
    {
        var nearest = -1;
        off = float.MaxValue;
        for (var i = 0; i < strip.Steps.Count; i++)
        {
            var step = strip.Steps[i];
            var flat = Flat(step - to);
            if (flat < off && Mathf.Abs(step.y - to.y) < 1.5f)
            {
                off = flat;
                nearest = i;
            }
        }

        return nearest;
    }

    /// <summary>One step for her too: near, about level, and nothing at knee height between.</summary>
    private static bool Walkable(Vector3 from, Vector3 to)
    {
        var up = Vector3.up * 0.55f;
        return Flat(to - from) <= StepReach && Mathf.Abs(to.y - from.y) <= Mathf.Max(HighestStep, Flat(to - from) * 0.7f)
            && !Physics.Linecast(from + up, to + up, LayersMaskController.HighPolyWithTerrainMask);
    }

    /// <summary>A step up or down, or across a gap, she can be taken over: not too far, and nothing standing in between.</summary>
    private static bool Reachable(Vector3 from, Vector3 to)
    {
        var over = Mathf.Max(from.y, to.y) + 0.55f;
        return Flat(to - from) <= WidestGap && to.y - from.y <= HighestUp && from.y - to.y <= DeepestDown
            && !Physics.Linecast(new Vector3(from.x, over, from.z), new Vector3(to.x, over, to.z), LayersMaskController.HighPolyWithTerrainMask);
    }

    /// <summary>
    /// They went from one spot on the map to another and the map itself has no way there, or only a long one round:
    /// joined, both ways unless it is a drop. Not at a door, which the game takes her through.
    /// </summary>
    private static void Gap(Vector3 from, Vector3 to)
    {
        var step = Vector3.Distance(from, to);
        if (step < 0.05f || Gaps.Count >= GapsAtMost || !Reachable(from, to) || Goes(from, to, step + RoundExtra)
            || Doorways.Exists(d => Mathf.Abs(d.y - from.y) < 2f && Flat(d - (from + to) / 2f) < DoorNear))
        {
            return;
        }

        var before = Goes(from, to, float.MaxValue) ? $"{Along.Length(Way):0} m" : "none";
        var link = Link(from, to, from.y - to.y <= HighestUp);
        if (!link.valid)
        {
            return;
        }

        if (!Goes(from, to, step + RoundExtra))
        {
            NavMesh.RemoveLink(link);
            CompanionsPlugin.Log.LogInfo($"{Tag}: you went {Text(from)} to {Text(to)}, which the bots' map has no way across, and a link there didn't take.");
            return;
        }

        Gaps.Add(link);
        CompanionsPlugin.Log.LogInfo($"{Tag}: joined for her where you went {Text(from)} to {Text(to)} ({Flat(to - from):0.0} m across, {to.y - from.y:+0.0;-0.0} m; "
            + $"the way was {before}{(from.y - to.y <= HighestUp ? "" : ", down only")}).");
    }

    private static NavMeshLinkInstance Link(Vector3 from, Vector3 to, bool back) => NavMesh.AddLink(new NavMeshLinkData
    {
        startPosition = from,
        endPosition = to,
        width = 0.6f,
        costModifier = -1f,
        bidirectional = back,
        area = 0,
        agentTypeID = _settings.agentTypeID,
    });

    /// <summary>The whole strip again with the new steps in it, put in place of the last one within this frame.</summary>
    private static void Lay(Strip strip)
    {
        strip.Laid = strip.Walked;
        var data = Build(strip.Parts);
        if (data == null)
        {
            _off = true;
            CompanionsPlugin.Log.LogWarning($"{Tag}: the game made no map of your steps past {Text(strip.Edge)}; she can't follow there.");
            return;
        }

        // Nothing in the scene holds it, and a clean-up of unused things would take it
        data.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        var first = strip.Data == null;
        Lift(strip);
        strip.Data = data;
        strip.Instance = NavMesh.AddNavMeshData(data);
        if (first)
        {
            Strips.Add(strip);
        }

        var end = strip.Steps[strip.Steps.Count - 1];
        var joined = strip.Instance.valid && Join(strip, strip.Edge, strip.Steps[0], end, onto: true);
        if (first || !joined)
        {
            var on = NavMesh.SamplePosition(end, out var near, 1f, NavMesh.AllAreas);
            CompanionsPlugin.Log.LogInfo($"{Tag}: you walked off the bots' map at {Text(strip.Edge)}; {strip.Walked:0.0} m of your steps laid as a way for her, "
                + (joined ? "joined to the map." : $"NOT joined to the map (piece {(strip.Instance.valid ? "added" : "refused")}, "
                    + $"{(on ? $"map {Vector3.Distance(near.position, end):0.0} m from you" : "no map by you")})."));
        }
    }

    /// <summary>They are back on the map: the far end is joined too, unless it is where they came from.</summary>
    private static void Finish(Strip strip, Vector3 back)
    {
        if (strip.Walked > strip.Laid)
        {
            Lay(strip);
        }

        // Where they stood before they came back on the map; from up there it may have been a drop
        var last = strip.Steps[strip.Steps.Count - 1];
        var joined = Goes(strip.Edge, back, strip.Walked + RoundExtra);
        if (!joined && Reachable(last, back))
        {
            joined = Join(strip, back, last, strip.Steps[0], onto: false);
        }

        CompanionsPlugin.Log.LogInfo($"{Tag}: you're back on the bots' map after {strip.Walked:0.0} m; she {(joined ? "has a way there" : "has no way across")} "
            + $"({Flat(back - last):0.0} m across, {back.y - last.y:+0.0;-0.0} m from your last step).");
    }

    /// <summary>
    /// A link between the map and the strip, tried at the steps nearest to it; kept only when a path really takes it,
    /// from the map to the strip's far end (<paramref name="onto"/>) or from the strip's start to the map.
    /// </summary>
    private static bool Join(Strip strip, Vector3 map, Vector3 by, Vector3 far, bool onto)
    {
        var tries = 0;
        foreach (var step in strip.Steps.FindAll(s => Flat(s - by) < WidestGap && Mathf.Abs(s.y - by.y) < 1.5f && Vector3.Distance(s, map) > 0.45f))
        {
            if (++tries > 6)
            {
                break;
            }

            if (!NavMesh.SamplePosition(step, out var on, 0.4f, NavMesh.AllAreas))
            {
                continue;
            }

            var (from, to) = onto ? (map, on.position) : (on.position, map);
            var link = Link(from, to, from.y - to.y <= HighestUp);
            if (!link.valid)
            {
                continue;
            }

            if (onto ? Goes(map, far, strip.Walked + RoundExtra) : Goes(far, map, strip.Walked + RoundExtra))
            {
                strip.Links.Add(link);
                return true;
            }

            NavMesh.RemoveLink(link);
        }

        return false;
    }

    private static bool Goes(Vector3 from, Vector3 to, float atMost) =>
        NavMesh.SamplePosition(to, out var near, 1f, NavMesh.AllAreas)
        && NavMesh.CalculatePath(from, near.position, NavMesh.AllAreas, Way) && Way.status == NavMeshPathStatus.PathComplete
        && Along.Length(Way) <= atMost;

    private static void Lift(Strip strip)
    {
        foreach (var link in strip.Links)
        {
            NavMesh.RemoveLink(link);
        }

        strip.Links.Clear();
        if (strip.Data == null)
        {
            return;
        }

        NavMesh.RemoveNavMeshData(strip.Instance);
        UnityEngine.Object.Destroy(strip.Data);
        strip.Data = null;
    }

    /// <summary>A flat box under each step, overlapping at the turns; the game's own map builder makes one floor of them.</summary>
    private static NavMeshData Build(List<(Vector3 From, Vector3 To)> parts)
    {
        var sources = new NavMeshBuildSource[parts.Count];
        var bounds = new Bounds(parts[0].From, Vector3.zero);
        for (var i = 0; i < parts.Count; i++)
        {
            var (from, to) = parts[i];
            bounds.Encapsulate(from);
            bounds.Encapsulate(to);
            var along = to - from;
            var length = along.magnitude;
            along /= length;
            var side = Vector3.Cross(Vector3.up, along).normalized;
            var up = Vector3.Cross(along, side);
            var middle = (from + to) / 2f - up * 0.05f;
            var box = Matrix4x4.identity;
            box.m00 = side.x; box.m10 = side.y; box.m20 = side.z;
            box.m01 = up.x; box.m11 = up.y; box.m21 = up.z;
            box.m02 = along.x; box.m12 = along.y; box.m22 = along.z;
            box.m03 = middle.x; box.m13 = middle.y; box.m23 = middle.z;
            sources[i] = new NavMeshBuildSource
            {
                m_Transform = box,
                m_Size = new Vector3(StripWide, 0.1f, length + 0.6f),
                m_Shape = NavMeshBuildSourceShape.Box,
                m_Area = 0,
            };
        }

        bounds.Expand(3f);
        var settings = _settings;
        settings.m_AgentRadius = 0.16f;
        settings.m_AgentHeight = 1f;
        settings.m_AgentClimb = 0.38f;
        settings.m_AgentSlope = 55f;
        settings.m_LedgeDropHeight = 0f;
        settings.m_MaxJumpAcrossDistance = 0f;
        settings.m_MinRegionArea = 0f;
        settings.m_OverrideVoxelSize = 1;
        settings.m_VoxelSize = 0.08f;
        settings.m_OverrideTileSize = 0;
        settings.m_BuildHeightMesh = 0;
        settings.m_PreserveTilesOutsideBounds = 0;

        var list = new Il2CppSystem.Collections.Generic.List<NavMeshBuildSource>();
        foreach (var source in sources)
        {
            list.Add(source);
        }

        return NavMeshBuilder.BuildNavMeshData(settings, list, bounds, Vector3.zero, Quaternion.identity);
    }

    private static string Text(Vector3 at) => FormattableString.Invariant($"{at.x:0.0}, {at.y:0.0}, {at.z:0.0}");

    private static float Flat(Vector3 v)
    {
        v.y = 0f;
        return v.magnitude;
    }
}
