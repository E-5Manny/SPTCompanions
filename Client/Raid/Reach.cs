using System;
using System.Collections.Generic;
using EFT;
using UnityEngine;
using UnityEngine.AI;

namespace SPTCompanions.Client.Raid;

/// <summary>
/// Where she stands to search a container or pick something up: on the side the player sees it from, with nothing between
/// her and it. The bots' map nearest to a crate against a wall can be the room behind the wall (2026-12-31).
/// </summary>
internal static class Reach
{
    private const float Chest = 1.1f;

    /// <summary>The bit of the thing the player sees as they give the order.</summary>
    internal static Vector3 Seen(Player main, Vector3 thing)
    {
        var mask = LayersMaskController.HighPolyWithTerrainMask;
        var eye = main.Position + Vector3.up * 1.5f;
        var middle = thing + Vector3.up * 0.2f;
        if (!Physics.Linecast(eye, middle, out var between, mask))
        {
            return middle;
        }

        // Its own side is in the way, or something it stands in: what they point at, else what the eye meets first
        if (Physics.Raycast(main.InteractionRay, out var aimed, 40f, mask) && Vector3.Distance(aimed.point, thing) < 2.2f)
        {
            return aimed.point + aimed.normal * 0.08f;
        }

        return Vector3.Distance(between.point, thing) < 2.2f ? between.point + between.normal * 0.08f : middle;
    }

    /// <summary>Nothing solid between somebody standing (or bending) there and the thing.</summary>
    internal static bool Clear(Vector3 feet, Vector3 seen)
    {
        var mask = LayersMaskController.HighPolyWithTerrainMask;
        return !Physics.Linecast(feet + Vector3.up * Chest, seen, mask) || !Physics.Linecast(feet + Vector3.up * 1.5f, seen, mask);
    }

    /// <summary>The best place to stand: in front of it as the player sees it, and not a long way round for her.</summary>
    internal static bool Spot(BotOwner her, Player main, Vector3 seen, out Vector3 spot, out string why)
    {
        spot = default;
        var front = main.Position - seen;
        front.y = 0f;
        front = front.sqrMagnitude > 0.04f ? front.normalized : Vector3.forward;
        var free = new List<(Vector3 At, float Score)>();
        var ground = 0;
        for (var angle = 0; angle < 360; angle += 30)
        {
            var turn = angle > 180 ? 360 - angle : angle;
            foreach (var off in new[] { 0.8f, 1.1f, 1.45f })
            {
                var want = seen + Quaternion.Euler(0f, angle, 0f) * front * off;
                if (!Floor(want, out var at))
                {
                    continue;
                }

                ground++;
                if (Clear(at, seen))
                {
                    var crowding = Flat(at - main.Position) < 0.8f ? 2f : 0f;
                    free.Add((at, turn / 30f + Mathf.Abs(off - 1.1f) + crowding + Vector3.Distance(her.Position, at) * 0.3f));
                }
            }
        }

        free.Sort((a, b) => a.Score.CompareTo(b.Score));
        var best = float.MaxValue;
        for (var i = 0; i < free.Count && i < 8; i++)
        {
            var (at, score) = free[i];
            if (!Crossings.FindPath(her.Position, at, out var corners) || corners == null || corners.Length == 0
                || Vector3.Distance(corners[corners.Length - 1], at) > 0.6f)
            {
                continue;
            }

            var walk = 0f;
            for (var c = 1; c < corners.Length; c++)
            {
                walk += Vector3.Distance(corners[c - 1], corners[c]);
            }

            score += walk * 0.7f;
            if (score < best)
            {
                best = score;
                spot = at;
            }
        }

        why = $"{ground} place(s) with ground by it, {free.Count} with nothing between";
        return best < float.MaxValue;
    }

    /// <summary>The bots' map under a point: the thing may lie on a shelf, so it is looked for lower down too.</summary>
    private static bool Floor(Vector3 want, out Vector3 at)
    {
        foreach (var down in new[] { 0.2f, 0.8f, 1.4f })
        {
            if (NavMesh.SamplePosition(want + Vector3.down * down, out var hit, 0.6f, NavMesh.AllAreas) && Flat(hit.position - want) < 0.35f)
            {
                at = hit.position;
                return true;
            }
        }

        at = default;
        return false;
    }

    internal static float Flat(Vector3 v)
    {
        v.y = 0f;
        return v.magnitude;
    }
}
