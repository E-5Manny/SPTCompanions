using System.Linq;
using UnityEngine;

namespace SPTCompanions.Client.World;

/// <summary>
/// Her squad lies in the marked cultist bunker on Woods, all three under one tarp (the story's
/// "Last Rites"). The map has a cloth over a single body there; the car crash on the same map has
/// one over two (Reserve_CorbseCloth_04, 1.9 m wide where the single one is 1.6). At the start of a
/// Woods raid a copy of the crash's cloth is laid where the bunker's lies, lined up with it and on the
/// floor, and the bunker's own is hidden. Only the game's own model is used, so nothing ships with it.
/// </summary>
public static class BunkerTarp
{
    // Where the two cloths are in the map (read from the game's scene files)
    private static readonly Vector3 Bunker = new Vector3(-276.18f, 7.43f, -415.74f);
    private static readonly Vector3 Crash = new Vector3(-44.14f, 20.32f, -257.19f);

    public static void Place()
    {
        LODGroup source = null, target = null;
        var nearestSource = 15f;
        var nearestTarget = 3f;
        foreach (var lod in Object.FindObjectsOfType<LODGroup>())
        {
            var name = lod.name;
            if (name.Contains("Cloth_04"))
            {
                var distance = Vector3.Distance(lod.transform.position, Crash);
                if (distance < nearestSource)
                {
                    nearestSource = distance;
                    source = lod;
                }
            }
            else if (name.Contains("Cloth_03"))
            {
                var distance = Vector3.Distance(lod.transform.position, Bunker);
                if (distance < nearestTarget)
                {
                    nearestTarget = distance;
                    target = lod;
                }
            }
        }

        if (source == null || target == null)
        {
            CompanionsPlugin.Log.LogWarning($"Woods: the squad's tarp wasn't laid (two-body cloth {(source == null ? "not found" : "found")}, bunker cloth {(target == null ? "not found" : "found")}).");
            return;
        }

        var copy = Object.Instantiate(source.gameObject, target.transform.parent, false);
        copy.name = "Companions_SquadTarp";

        // Turn it so its length runs the way the bunker's cloth does, then put it where that one lies
        copy.transform.rotation = Quaternion.FromToRotation(Length(source.transform), Length(target.transform)) * source.transform.rotation;
        copy.transform.position = target.transform.position;
        var have = Bounds(copy.transform);
        var want = Bounds(target.transform);
        copy.transform.position += new Vector3(want.center.x - have.center.x, want.min.y - have.min.y, want.center.z - have.center.z);

        target.gameObject.SetActive(false);
        CompanionsPlugin.Log.LogInfo("Woods: the squad's tarp is laid in the bunker.");
    }

    /// <summary>The direction, flat on the ground, along which an object's model is longest.</summary>
    private static Vector3 Length(Transform root)
    {
        var filter = root.GetComponentsInChildren<MeshFilter>(true).FirstOrDefault(f => f.sharedMesh != null);
        if (filter == null)
        {
            return Vector3.forward;
        }

        var size = filter.sharedMesh.bounds.size;
        var axis = size.x >= size.y && size.x >= size.z ? Vector3.right : size.y >= size.z ? Vector3.up : Vector3.forward;
        var flat = Vector3.ProjectOnPlane(filter.transform.rotation * axis, Vector3.up);
        return flat.sqrMagnitude > 0.0001f ? flat.normalized : Vector3.forward;
    }

    /// <summary>Everything drawn by an object and its children, in world space.</summary>
    private static Bounds Bounds(Transform root)
    {
        var renderers = root.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
        {
            return new Bounds(root.position, Vector3.zero);
        }

        var bounds = renderers[0].bounds;
        foreach (var renderer in renderers.Skip(1))
        {
            bounds.Encapsulate(renderer.bounds);
        }

        return bounds;
    }
}
