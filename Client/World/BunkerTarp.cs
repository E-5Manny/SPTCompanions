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

        // The game's culling switches a prop's visible models off while the player is far from it,
        // and the copy is taken from the crash at raid start, when the player is far from it: its
        // models arrive switched off, and nothing in the game knows the copy is there to switch them
        // back on (only its shadow model, never culled, was drawn). On they go; its LODGroup still
        // picks which detail level to draw.
        foreach (var renderer in copy.GetComponentsInChildren<Renderer>(true))
        {
            renderer.enabled = true;
        }

        // Level, whatever slope the original lies on: the model's thinnest side straight up and its
        // length the way the bunker's cloth runs. Then centred where that one lies, its underside on
        // the floor (the bunker cloth stands on the floor, so its own height is the floor's).
        Lay(copy.transform, source.transform, Length(target.transform));
        var have = Bounds(copy.transform);
        var want = Bounds(target.transform);
        copy.transform.position += new Vector3(want.center.x - have.center.x, target.transform.position.y - have.min.y, want.center.z - have.center.z);

        target.gameObject.SetActive(false);
        CompanionsPlugin.Log.LogInfo("Woods: the squad's tarp is laid in the bunker.");
    }

    /// <summary>
    /// Turns an object so that its model lies flat: the model's thinnest axis pointing up, the same
    /// way up as on <paramref name="original"/> (the model's top is only drawn from above), and its
    /// longest along <paramref name="length"/> (a flat direction).
    /// </summary>
    private static void Lay(Transform root, Transform original, Vector3 length)
    {
        var filter = Drawn(root);
        if (filter == null)
        {
            root.rotation = Quaternion.LookRotation(length, Vector3.up);
            return;
        }

        var size = filter.sharedMesh.bounds.size;
        var axes = new[] { (Size: size.x, Axis: Vector3.right), (Size: size.y, Axis: Vector3.up), (Size: size.z, Axis: Vector3.forward) }
            .OrderBy(a => a.Size).ToArray();
        var thin = axes[0].Axis;
        var longest = axes[2].Axis;

        // Which end of the thin axis is the top: the one facing up where the original lies
        var originalModel = Drawn(original);
        if (originalModel != null && Vector3.Dot(originalModel.transform.rotation * thin, Vector3.up) < 0)
        {
            thin = -thin;
        }

        // The model's rotation that would put its longest axis on "length" and its thin axis up
        var model = Quaternion.LookRotation(length, Vector3.up) * Quaternion.Inverse(Quaternion.LookRotation(longest, thin));

        // The model sits under the root with a rotation of its own; the root makes up the rest
        var underRoot = Quaternion.Inverse(root.rotation) * filter.transform.rotation;
        root.rotation = model * Quaternion.Inverse(underRoot);
    }

    /// <summary>The direction, flat on the ground, along which an object's model is longest.</summary>
    private static Vector3 Length(Transform root)
    {
        var filter = Drawn(root);
        if (filter == null)
        {
            return Vector3.forward;
        }

        var size = filter.sharedMesh.bounds.size;
        var axis = size.x >= size.y && size.x >= size.z ? Vector3.right : size.y >= size.z ? Vector3.up : Vector3.forward;
        var flat = Vector3.ProjectOnPlane(filter.transform.rotation * axis, Vector3.up);
        return flat.sqrMagnitude > 0.0001f ? flat.normalized : Vector3.forward;
    }

    /// <summary>
    /// The model that is actually drawn up close: the first renderer of the object's nearest LOD. A
    /// prop also carries models that are never seen (for bullets, collisions, shadows), each with an
    /// angle of its own, so the first model found is not necessarily the one on screen.
    /// </summary>
    private static MeshFilter Drawn(Transform root)
    {
        var lods = root.GetComponent<LODGroup>()?.GetLODs();
        var shown = lods == null || lods.Length == 0 ? null : lods[0].renderers.FirstOrDefault(r => r != null);
        var filter = shown != null ? shown.GetComponent<MeshFilter>() : null;
        return filter != null && filter.sharedMesh != null
            ? filter
            : root.GetComponentsInChildren<MeshRenderer>(true)
                .Where(r => r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly)
                .Select(r => r.GetComponent<MeshFilter>())
                .FirstOrDefault(m => m != null && m.sharedMesh != null);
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
