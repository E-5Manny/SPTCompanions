using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace SPTCompanions.Client.World;

/// <summary>
/// The animations of the traders who come by the hideout, taken down as numbers from the player's own game: each is played once on her
/// skeleton, moment by moment, and how her bones are turned is written down. <see cref="HideoutPose"/> does the rest with that.
/// Kept until the game is closed.
/// </summary>
internal static class HideoutMotions
{
    private const float Rate = 20f;

    // Null for one that isn't in memory or doesn't move her
    private static readonly Dictionary<string, Motion> Known = new(StringComparer.Ordinal);

    internal static Motion Get(string name) => Known.GetValueOrDefault(name);

    /// <summary>
    /// Takes down one of these that isn't known yet, and leaves her as she was. False when there was nothing left to do. One at a time:
    /// each takes a moment, and she isn't drawn in between.
    /// </summary>
    internal static bool TakeNext(IEnumerable<string> names, Transform model, Animator animator)
    {
        var name = names.FirstOrDefault(n => !Known.ContainsKey(n));
        if (name == null)
        {
            return false;
        }

        Known[name] = null;
        try
        {
            if (Find(name) is not { } clip)
            {
                CompanionsPlugin.Log.LogWarning($"Rhea in the hideout: the game has no animation '{name}' in memory.");
                return true;
            }

            Known[name] = Take(clip, model, animator);
            if (Known[name] == null)
            {
                CompanionsPlugin.Log.LogWarning($"Rhea in the hideout: the animation '{name}' doesn't move her.");
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"Rhea in the hideout: taking down '{name}' threw: {ex.Message}");
        }

        return true;
    }

    private static AnimationClip Find(string name)
    {
        foreach (var found in Resources.FindObjectsOfTypeAll(Il2CppType.Of<AnimationClip>()))
        {
            if (found.name == name && found.TryCast<AnimationClip>() is { } clip)
            {
                return clip;
            }
        }

        return null;
    }

    private static Motion Take(AnimationClip clip, Transform model, Animator animator)
    {
        var joint = model.Find("Root_Joint");
        if (joint == null)
        {
            return null;
        }

        var bones = new List<Transform>();
        foreach (var bone in joint.GetComponentsInChildren<Transform>(true))
        {
            bones.Add(bone);
        }

        // Animations have places for bones too, the trader's own: hers go back where they were afterwards
        var was = bones.Select(b => (Bone: b, At: b.localPosition, Turn: b.localRotation)).ToList();
        var own = animator.transform;
        var (at, turn) = (own.localPosition, own.localRotation);
        var (culling, walks, on) = (animator.cullingMode, animator.applyRootMotion, animator.enabled);
        var hers = bones.Where(b => b.name.StartsWith("Base Human", StringComparison.Ordinal)).GroupBy(b => b.name).Select(g => g.First()).ToList();
        var pelvis = hers.FirstOrDefault(b => b.name == "Base HumanPelvis");
        if (pelvis == null)
        {
            return null;
        }

        var graph = PlayableGraph.Create("Rhea");
        try
        {
            animator.enabled = true;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            var playable = AnimationClipPlayable.Create(graph, clip);
            var output = AnimationPlayableOutput.Create(graph, "Rhea", animator);
            output.m_Handle.SetSourcePlayable(playable.m_Handle, 0);

            var frames = Math.Max(2, (int)MathF.Round(clip.length * Rate) + 1);
            var motion = new Motion { Rate = Rate, Frames = frames, Hips = new Vector3[frames] };
            var turns = hers.Select(b => motion.Turns[b.name] = new Quaternion[frames]).ToArray();
            for (var frame = 0; frame < frames; frame++)
            {
                playable.m_Handle.SetTime(Math.Min(frame / Rate, clip.length - 0.001f));
                graph.Evaluate(0f);
                motion.Hips[frame] = pelvis.localPosition;
                for (var i = 0; i < turns.Length; i++)
                {
                    turns[i][frame] = hers[i].localRotation;
                }
            }

            return turns.Any(t => t.Any(q => Math.Abs(q.x * t[0].x + q.y * t[0].y + q.z * t[0].z + q.w * t[0].w) < 0.99995f)) ? motion : null;
        }
        finally
        {
            graph.Destroy();
            (animator.cullingMode, animator.applyRootMotion, animator.enabled) = (culling, walks, on);
            (own.localPosition, own.localRotation) = (at, turn);
            foreach (var (bone, place, still) in was)
            {
                (bone.localPosition, bone.localRotation) = (place, still);
            }
        }
    }
}
