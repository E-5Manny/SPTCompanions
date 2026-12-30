// The way of doing it (the mannequin's pose taken once and its animator stopped, then every frame the bones put back
// and breathing, sway, the glance and the turn laid over it; the legs solved again so the feet stay put) and most of
// the numbers come from VisitAPI by TricolourSky (Client/PoseRig.cs and Client/HideoutStroll.cs,
// https://github.com/TricolourSky/VisitAPI), MIT licence: see THIRD-PARTY-NOTICES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SPTCompanions.Client.World;

/// <summary>
/// Rhea keeping still like a living person: she breathes, moves her weight from one leg to the other, looks up at the
/// player when they come near, and turns to them while they talk. At a table she leans on one hand and is busy
/// with the other. The poses with her arms crossed, holding a mug, sitting, reading and lying down are in HideoutPose.Own.cs.
/// One for each model of hers; <see cref="Frame"/> runs after the game's animators (LateUpdate).
/// </summary>
internal sealed partial class HideoutPose
{
    // One breath: how long, how much of it is breathing in, and how far (degrees) the back, chest, collarbones and neck go
    private const float Breath = 4.2f, Inhale = 0.42f, Back = 0.5f, Chest = 1f, Shrug = 2f, Level = 0.75f;

    // Talking: how the turn is shared out (the rest goes to her feet), and how far up or down she looks
    private const float HeadShare = 0.7f, HeadMax = 55f, ChestShare = 0.3f, ChestMax = 20f, PitchMax = 20f;
    private const float Blend = 0.9f, Linger = 0.8f, TurnSpeed = 120f;

    // Not talking: how near the player has to be, how far round she looks, and for how long before her eyes go back to
    // what she is doing (seconds, at random between the two). Her chest takes a ninth of it, 65 degrees at most are her head
    private const float GlanceNear = 2.6f, GlanceLeave = 3.2f, GlanceMax = 73f, GlanceChest = 0.11f, SeeFrom = 100f, SeeUntil = 120f;
    private const float LookLeast = 3.5f, LookMost = 7f, AwayLeast = 6f, AwayMost = 14f;

    // Her weight: metres to the side, degrees her hips tilt with it, metres they sink, and how long she stands on one leg
    private const float Shift = 0.016f, Tilt = 1.6f, Sink = 0.003f, StandLeast = 7f, StandMost = 18f;

    // At a table: heights that count as one (metres off the floor), how far ahead it may begin, how far apart her hands
    // are, how far past the edge the wrists, and how nearly straight an arm may get
    private const float TableLow = 0.6f, TableHigh = 1.15f;
    private const float LookFrom = 0.08f, LookTo = 0.8f, LookStep = 0.04f, HandAside = 0.18f, PastEdge = 0.02f, LeastAhead = 0.2f, Straight = 0.97f;

    // How far she leans over it, and how far she tips her hands up onto the fingertips: a table is low for her, so it takes
    // some of both, a degree of leaning costing more than one of tipping. How far down she looks at her hands, how her fingers point inwards
    private const float LeanLeast = 8f, LeanMost = 34f, TipsMost = 60f, TipsCost = 0.35f, LookDown = 24f, Inwards = 20f;

    // Hands to the table or off it (seconds), how high they go round its edge, and the hand that works: how long it stays
    // in a spot, how long it takes to the next, how high it lifts
    private const float HandsTime = 0.8f, OverEdge = 0.16f, StayLeast = 1.2f, StayMost = 5f, MoveTime = 0.8f, Lift = 0.035f;

    // Her fingers: from the last joint to the tip, how far its bone stays over the table (metres), and how long finger and
    // thumb take to close on something or let go of it (seconds)
    private const float Fingertip = 0.022f, Pad = 0.01f, GripTime = 0.35f;

    // The hand that works lies flatter than the one she leans on, and turned a little onto its side, the thumb up (degrees)
    private const float Flatter = 5f, ThumbUp = 28f;

    private const float Tau = 6.2831853f, Deg = 57.29578f, EyesOverHead = 0.07f;

    private readonly Transform _root;
    private readonly Transform _anchor;
    private readonly float _yaw;
    private readonly System.Random _random = new();

    // Parents before children: turning one carries what hangs on it
    private Transform _pelvis, _spine, _chest, _rightCollar, _leftCollar, _neck, _head, _rightArm, _leftArm;
    private readonly List<(Transform Bone, Quaternion Still)> _rest = new();
    private Vector3 _pelvisAt;
    private List<(Transform Bone, Vector3 At, Quaternion Turn)> _asTaken = new();
    private Leg _right, _left;

    // Null when she isn't at a table. _work: her hands are on it (1), or she stands as the pose has her (0)
    private Hand _rightHand, _leftHand;
    private float _work, _lean, _tableHeight, _lookingAt, _lookingSpeed;

    // The game's "standing" has her hips and chest turned well to her right, one shoulder a hand's length behind the other:
    // how far she turns to stand square to the table (degrees, to her right)
    private float _square;
    private int _spot, _spotFrom;
    private float _moved = 1f, _moveNext, _grip;

    private float _headTo, _chestTo, _feetTo, _pitchTo;
    private float _headYaw, _chestYaw, _feetYaw, _headPitch;
    private float _talk, _lingerUntil, _turned;
    private bool _wasTalking;

    private bool _near, _looking;
    private float _lookChange;
    private float _glanceYaw, _glancePitch, _glanceYawSpeed, _glancePitchSpeed;

    private float _weight, _weightTo, _weightSpeed, _weightChange;

    private sealed class Leg
    {
        public Transform Thigh, Calf, Foot, Toe;

        // Where the foot stands, how it is turned and which way the knee bends, all as seen from the model
        public Vector3 At, Knee;
        public Quaternion Turn;
    }

    private sealed class Hand
    {
        public Transform Arm, Fore, Palm;

        // Between elbow and wrist, where a forearm turns; and, as seen from the upper arm, where the elbow is and which way it folds
        public Transform[] Between;
        public Vector3 Along, Fold;

        // How it lies on the table, and where the elbow goes meanwhile; as seen from the model
        public Quaternion Turn;
        public Vector3 Elbow;

        // What it is held at, when that isn't the model: where it is, how it is turned and where the elbow goes are then as seen from this bone
        public Transform On;

        // Right 1, left -1, and how its bone lies in the hand
        public float Sign;
        public Quaternion Bone;

        // Where the wrist can be. The hand that rests has one of them.
        public readonly List<Vector3> Spots = new();

        // Thumb first
        public readonly List<Finger> Fingers = new();
    }

    /// <summary>A finger's three bones: as the pose has them, at the table, and closed on something small.</summary>
    private sealed class Finger
    {
        public int Number;
        public Transform[] Bones;
        public Vector3[] At;
        public Quaternion[] Still, Open, Closed;

        // What an animation does with each joint, and the way back from its middle; null without one
        public Quaternion[][] Moves;
        public Quaternion[] Against;

        /// <summary>Where its tip is, as seen from the palm.</summary>
        public Vector3 Tip(Quaternion[] bent) =>
            At[0] + bent[0] * (At[1] + bent[1] * (At[2] + bent[2] * (At[2].normalized * Fingertip)));

        /// <summary>Its joints bent so many degrees in all, whatever the pose bends them; the way it lies beside the others stays.</summary>
        public Quaternion[] Bent(float first, float second, float third)
        {
            var to = new[] { first, second, third };
            return Still.Select((still, i) => still * Quaternion.AngleAxis(to[i] - 2f * MathF.Atan2(still.z, still.w) * Deg, Vector3.forward)).ToArray();
        }
    }

    private HideoutPose(Transform model, Transform anchor)
    {
        _root = model;
        _anchor = anchor;
        _yaw = anchor.eulerAngles.y;
    }

    /// <summary>
    /// Takes over a model that is in a pose of the game's. Null, with the reason, when a bone isn't there. <paramref name="own"/>: the pose of
    /// ours to lay over it, or null. <paramref name="surface"/> gives the height over the floor of what is so far to her right and so far ahead
    /// (metres), looked for from a height down; null for nothing. <paramref name="motion"/> gives an animation by its name, or null.
    /// <paramref name="found"/> says what became of the pose.
    /// </summary>
    internal static HideoutPose Take(Transform model, Transform anchor, Animator animator, string pose, string own, Func<float, float, float, float?> surface,
        Func<string, Motion> motion, out string why, out string found)
    {
        var her = new HideoutPose(model, anchor) { _motion = motion };
        found = null;
        why = her.Setup(animator, pose, own, surface, ref found);
        return why == null ? her : null;
    }

    private string Setup(Animator animator, string pose, string own, Func<float, float, float, float?> surface, ref string found)
    {
        var joint = _root.Find("Root_Joint");
        if (joint == null)
        {
            return "her model has no Root_Joint";
        }

        var bones = new Dictionary<string, Transform>(StringComparer.Ordinal);
        foreach (var bone in joint.GetComponentsInChildren<Transform>(true))
        {
            bones.TryAdd(bone.name, bone);
        }

        string missing = null;
        Transform Find(string name)
        {
            if (bones.TryGetValue("Base Human" + name, out var bone))
            {
                return bone;
            }

            missing ??= $"her model has no bone Base Human{name}";
            return null;
        }

        _pelvis = Find("Pelvis");
        _spine = Find("Spine2");
        _chest = Find("Spine3");
        _rightCollar = Find("RCollarbone");
        _leftCollar = Find("LCollarbone");
        _neck = Find("Neck");
        _head = Find("Head");
        _rightArm = Find("RUpperarm");
        _leftArm = Find("LUpperarm");
        _right = new Leg { Thigh = Find("RThigh1"), Calf = Find("RCalf"), Foot = Find("RFoot"), Toe = Find("RToe") };
        _left = new Leg { Thigh = Find("LThigh1"), Calf = Find("LCalf"), Foot = Find("LFoot"), Toe = Find("LToe") };
        if (missing != null)
        {
            return missing;
        }

        // The pose once more, and from here on the bones are ours
        animator.Play(pose);
        animator.Update(0f);
        animator.enabled = false;
        _asTaken = bones.Values.Select(b => (b, b.localPosition, b.localRotation)).ToList();

        _pelvisAt = _pelvis.localPosition;
        foreach (var bone in new[] { _pelvis, _spine, _chest, _rightCollar, _leftCollar, _neck, _head,
                     _right.Thigh, _right.Calf, _right.Foot, _left.Thigh, _left.Calf, _left.Foot })
        {
            _rest.Add((bone, bone.localRotation));
        }

        Plant(_right);
        Plant(_left);
        if (own == AtTable)
        {
            // Out of a trader's animation when it is there, like the others
            var living = StartFrom(bones, StartOf(own));
            if (living)
            {
                Face(0f, -4f);
                Plant(_right);
                Plant(_left);
                for (var i = 0; i < _rest.Count; i++)
                {
                    _rest[i] = (_rest[i].Bone, _rest[i].Bone.localRotation);
                }

                _pelvisAt = _pelvis.localPosition;
            }

            found = FindTable(bones, (aside, ahead) => surface(aside, ahead, TableHigh + 0.02f));
            if (living)
            {
                SetMoving(own);
                SetFiddling(bones);
                found += $"; moving like {StartOf(own)}{(_fiddle == null ? "" : $", her hand like {Typing}")}, {_extras.Count} thing(s) to do now and then";
            }
        }
        else if (own != null)
        {
            found = TakeOwn(bones, own, surface);
        }

        _weightChange = Time.time + Between(StandLeast, StandMost);
        return null;
    }

    /// <summary>Looks for the table and puts her hands on it. Says how that went; without a table she just stands.</summary>
    private string FindTable(Dictionary<string, Transform> bones, Func<float, float, float?> surface)
    {
        var seen = new List<(float Aside, float Ahead, float Height)>();
        foreach (var aside in new[] { -HandAside, 0f, HandAside })
        {
            for (var ahead = LookFrom; ahead <= LookTo; ahead += LookStep)
            {
                if (surface(aside, ahead) is { } found && found >= TableLow && found <= TableHigh)
                {
                    seen.Add((aside, ahead, found));
                }
            }
        }

        if (seen.Count == 0)
        {
            return "no table in front of her, so she just stands";
        }

        // The top is the height most of it has; what is higher lies on it
        var height = seen.OrderByDescending(s => seen.Count(o => Math.Abs(o.Height - s.Height) < 0.015f)).ThenBy(s => s.Height).First().Height;
        var top = seen.Where(s => Math.Abs(s.Height - height) < 0.02f).ToList();
        var said = FormattableString.Invariant($"a table {height:0.00} m high, from {top.Min(s => s.Ahead):0.00} m ahead of her");

        // Nothing lying there, neither under the palm nor under the fingers, on either side of the hand, nor under the thumb
        bool Clear(float aside, float ahead) => surface(aside, ahead) is { } h && Math.Abs(h - height) < 0.02f;
        bool Free(Vector3 at)
        {
            var inwards = at.x > 0f ? -1f : 1f;
            return Clear(at.x + inwards * 0.09f, at.z + 0.02f) && Clear(at.x + inwards * 0.09f, at.z + 0.08f)
                && new[] { 0f, 0.06f, 0.12f, 0.17f }.All(on => Clear(at.x + inwards * on * 0.35f, at.z + on) && Clear(at.x - inwards * 0.035f, at.z + on));
        }

        var right = MakeHand(bones, "R", 1f);
        var left = MakeHand(bones, "L", -1f);
        if (right == null || left == null)
        {
            return $"{said}, but her model has no hands we know; she just stands";
        }

        foreach (var (hand, aside) in new[] { (right, HandAside), (left, -HandAside) })
        {
            var side = top.Where(s => s.Aside == aside).ToList();
            if (side.Count == 0)
            {
                return $"{said}, but no room for her {(aside > 0 ? "right" : "left")} hand; she just stands";
            }

            // As near as there is room for it; on a table full of things, at its edge
            var edge = new Vector3(aside, 0f, Math.Max(LeastAhead, side.Min(s => s.Ahead) + PastEdge));
            hand.Spots.Add(Enumerable.Range(0, 7).Select(i => edge + Vector3.forward * (0.02f * i)).Where(Free).DefaultIfEmpty(edge).First());
        }

        var shoulders = Quaternion.Inverse(_root.rotation) * (_rightArm.position - _leftArm.position);
        _square = MathF.Atan2(shoulders.z, shoulders.x) * Deg;

        // The easiest way of reaching all of it, or at worst with both hands at rest. A little more lean than it takes, so
        // that the arms aren't stiff.
        var tips = 0f;
        var farthest = new Vector3(-0.04f, 0f, 0.03f);
        bool Fits(bool busy)
        {
            var (best, leaning, tipped) = (float.MaxValue, 0f, 0f);
            for (tips = 20f; tips <= TipsMost; tips += 5f)
            {
                SetHand(right, height, tips);
                SetHand(left, height, tips);
                for (_lean = LeanLeast; _lean <= LeanMost && _lean + tips * TipsCost < best; _lean += 2f)
                {
                    if (Reaches(left, left.Spots[0]) && Reaches(right, right.Spots[0]) && (!busy || Reaches(right, right.Spots[0] + farthest)))
                    {
                        (best, leaning, tipped) = (_lean + tips * TipsCost, _lean, tips);
                        break;
                    }
                }
            }

            (_lean, tips) = (leaning, tipped);
            SetHand(right, height, tips);
            SetHand(left, height, tips);
            return best < float.MaxValue;
        }

        if (!Fits(true) && !Fits(false))
        {
            _lean = _square = 0f;
            return said + FormattableString.Invariant($", but her hands don't reach {right.Spots[0].z:0.00} m ahead; she just stands");
        }

        _lean += 2f;
        foreach (var (x, z) in new[] { (-0.09f, 0f), (0.05f, 0.01f), (farthest.x, farthest.z), (-0.11f, 0.04f) })
        {
            var spot = right.Spots[0] + new Vector3(x, 0f, z);
            if (Free(spot) && Reaches(right, spot))
            {
                right.Spots.Add(spot);
            }
        }

        (_rightHand, _leftHand, _work, _atTable, _tableHeight) = (right, left, 1f, true, height);
        return said + FormattableString.Invariant($"; she turns {_square:0} degrees to it and leans {_lean:0}, hands {(tips > 0f ? $"tilted {tips:0} degrees, " : "")}{right.Spots[0].z:0.00} m ahead, {right.Spots.Count} spot(s) for the one that works");
    }

    private Hand MakeHand(Dictionary<string, Transform> bones, string side, float sign)
    {
        if (!bones.TryGetValue($"Base Human{side}Forearm1", out var fore) || !bones.TryGetValue($"Base Human{side}Palm", out var palm)
            || !bones.TryGetValue($"Base Human{side}Digit21", out var index) || !bones.TryGetValue($"Base Human{side}Digit31", out var middle)
            || !bones.TryGetValue($"Base Human{side}Digit51", out var little))
        {
            return null;
        }

        // How the bone lies in the hand: from where its fingers point and which way its palm faces
        var along = (middle.position - palm.position).normalized;
        var face = Vector3.Cross(along, (index.position - little.position).normalized).normalized * sign;
        var inHand = Quaternion.Inverse(Quaternion.LookRotation(along, face)) * palm.rotation;
        var arm = sign > 0 ? _rightArm : _leftArm;
        var between = new[] { 2, 3 }.Select(i => bones.GetValueOrDefault($"Base Human{side}Forearm{i}")).Where(b => b != null).ToArray();
        foreach (var bone in new[] { arm, fore }.Concat(between).Append(palm))
        {
            _rest.Add((bone, bone.localRotation));
        }

        // The elbow folds the way the pose has it folded a little
        var upper = (fore.position - arm.position).normalized;
        var lower = (palm.position - fore.position).normalized;

        var hand = new Hand
        {
            Arm = arm,
            Fore = fore,
            Between = between,
            Along = Quaternion.Inverse(arm.rotation) * upper,
            Fold = Quaternion.Inverse(arm.rotation) * (lower - upper * Vector3.Dot(lower, upper)).normalized,
            Palm = palm,
            Sign = sign,
            Bone = inHand,
            Elbow = new Vector3(sign, -0.6f, -0.3f).normalized,
        };

        for (var number = 1; number <= 5; number++)
        {
            var joints = Enumerable.Range(1, 3).Select(i => bones.GetValueOrDefault($"Base Human{side}Digit{number}{i}")).ToArray();
            if (joints.Any(j => j == null))
            {
                continue;
            }

            var still = joints.Select(j => j.localRotation).ToArray();
            hand.Fingers.Add(new Finger { Number = number, Bones = joints, At = joints.Select(j => j.localPosition).ToArray(), Still = still, Open = still, Closed = still });
            _rest.AddRange(joints.Select((j, i) => (j, still[i])));
        }

        return hand;
    }

    /// <summary>
    /// A hand at the table: its fingers pointing ahead and the back of it so many degrees down. The left one leans on its
    /// fingertips, the right one has finger and thumb at something small. The wrist is as high as that takes.
    /// </summary>
    private static void SetHand(Hand hand, float height, float tips)
    {
        var busy = hand.Sign > 0f;
        var way = Quaternion.AngleAxis(-hand.Sign * Inwards, Vector3.up) * Quaternion.AngleAxis(busy ? Math.Max(0f, tips - Flatter) : tips, Vector3.right)
            * Quaternion.AngleAxis(busy ? -ThumbUp : 0f, Vector3.forward);
        hand.Turn = Quaternion.LookRotation(way * Vector3.forward, way * -Vector3.up) * hand.Bone;
        var up = busy ? Pinch(hand) : Brace(hand);
        var spot = hand.Spots[0];
        hand.Spots[0] = new Vector3(spot.x, height + Math.Max(0.035f, up), spot.z);
    }

    /// <summary>Leaning on her fingertips, all of them on the table. Says how high over it the wrist is.</summary>
    private static float Brace(Hand hand)
    {
        const float second = 16f, third = 8f;
        float Under(Finger finger, Quaternion[] bent) => -(hand.Turn * finger.Tip(bent)).y;
        var middle = hand.Fingers.FirstOrDefault(f => f.Number == 3);
        if (middle == null)
        {
            return 0f;
        }

        var under = Under(middle, middle.Bent(6f, second, third));
        foreach (var finger in hand.Fingers.Where(f => f.Number > 1))
        {
            // Spread a little, and bent at the knuckle until its tip is down there with the middle one's
            var aside = Quaternion.AngleAxis(MathF.Sign(finger.At[0].z) * (finger.Number is 2 or 5 ? 7f : 0f), Vector3.up);
            finger.Open = Enumerable.Range(-30, 91).Select(first =>
            {
                var bent = finger.Bent(first, second, third);
                bent[0] = aside * bent[0];
                return bent;
            }).OrderBy(bent => Math.Abs(Under(finger, bent) - under)).First();
            finger.Closed = finger.Open;
        }

        if (hand.Fingers.FirstOrDefault(f => f.Number == 1) is { } thumb)
        {
            // Out to the side of the index finger, and down
            var to = Quaternion.AngleAxis(-hand.Sign * Inwards, Vector3.up) * new Vector3(-hand.Sign * 0.085f, 0f, 0.085f) - Vector3.up * under;
            thumb.Closed = thumb.Open = Point(thumb, Quaternion.Inverse(hand.Turn) * to);
        }

        return under + Pad;
    }

    /// <summary>Index finger and thumb at something small on the table, the others curled beside them. Says how high over it the wrist is.</summary>
    private static float Pinch(Hand hand)
    {
        const float thumbReach = 0.096f;
        if (hand.Fingers.FirstOrDefault(f => f.Number == 1) is not { } thumb || hand.Fingers.FirstOrDefault(f => f.Number == 2) is not { } index)
        {
            return 0f;
        }

        // The index finger bent until the thumb gets to its tip
        static Quaternion[] Curled(Finger finger, float all) => finger.Bent(all * 0.42f, all * 0.4f, all * 0.18f);
        var curl = Enumerable.Range(20, 60).Select(i => i * 2f).OrderBy(all => Math.Abs((index.Tip(Curled(index, all)) - thumb.At[0]).magnitude - thumbReach)).First();
        foreach (var finger in hand.Fingers.Where(f => f.Number > 1))
        {
            var more = finger.Number switch { 2 => 0f, 3 => 6f, 4 => 22f, _ => 30f };
            finger.Closed = Curled(finger, curl + more);
            finger.Open = Curled(finger, curl + more - (finger.Number <= 3 ? 24f : 8f));
        }

        // The thumb's tip a finger's thickness from the other one, on the palm's side of it; open, well short of it
        var tip = index.Tip(index.Closed);
        var back = (thumb.At[0] - tip).normalized;
        thumb.Closed = Point(thumb, tip + back * 0.014f);
        thumb.Open = Point(thumb, tip + back * 0.024f);
        return hand.Fingers.SelectMany(f => new[] { f.Tip(f.Closed), f.Tip(f.Open) }).Max(at => -(hand.Turn * at).y) + Pad;
    }

    /// <summary>A thumb bent as much as the way to a point (as seen from the palm) is short, and turned at its root to be there.</summary>
    private static Quaternion[] Point(Finger thumb, Vector3 to)
    {
        var far = (to - thumb.At[0]).magnitude;
        var bent = Enumerable.Range(0, 13).Select(i => thumb.Bent(2f * MathF.Atan2(thumb.Still[0].z, thumb.Still[0].w) * Deg, 5f * i, 4f * i))
            .OrderBy(b => Math.Abs((thumb.Tip(b) - thumb.At[0]).magnitude - far)).First();
        bent[0] = Quaternion.FromToRotation(thumb.Tip(bent) - thumb.At[0], to - thumb.At[0]) * bent[0];
        return bent;
    }

    /// <summary>Whether a hand gets to a spot, leaning as far as she does now.</summary>
    private bool Reaches(Hand hand, Vector3 spot)
    {
        Still();
        LeanOver(_root.rotation, 1f);
        var arm = (hand.Fore.position - hand.Arm.position).magnitude + (hand.Palm.position - hand.Fore.position).magnitude;
        var far = (_root.TransformPoint(spot) - hand.Arm.position).magnitude;
        Still();
        return far <= arm * Straight;
    }

    /// <summary>Her model goes back to the game, which keeps it for the next character: every bone as it was.</summary>
    internal void LetGo()
    {
        foreach (var (bone, at, turn) in _asTaken)
        {
            if (bone != null)
            {
                bone.localPosition = at;
                bone.localRotation = turn;
            }
        }
    }

    /// <summary>Every bone back as the pose has it.</summary>
    private void Still()
    {
        foreach (var (bone, still) in _rest)
        {
            bone.localRotation = still;
        }

        _pelvis.localPosition = _pelvisAt;
    }

    /// <summary>Square to the table and over it, with her hips back and as much lower as her legs need.</summary>
    private void LeanOver(Quaternion turn, float work)
    {
        var back = HipsBack * work;
        Vector3 right = turn * Vector3.right, up = turn * Vector3.up;

        // All of the turning before any of the leaning: her head, which faces the table as it is, stays as it was
        Turn(_pelvis, up, _square * work * 0.5f);
        Turn(_spine, up, _square * work * 0.25f);
        Turn(_chest, up, _square * work * 0.25f);
        Turn(_neck, up, -_square * work * 0.4f);
        Turn(_head, up, -_square * work * 0.6f);
        _pelvis.position -= turn * Vector3.forward * back + up * (back * back * 0.6f + 0.002f * work);
        Turn(_pelvis, right, _lean * work * 0.5f);
        Turn(_spine, right, _lean * work * 0.3f);
        Turn(_chest, right, _lean * work * 0.2f);
    }

    /// <summary>Leaning over, her hips go back a little to keep her on her feet.</summary>
    private float HipsBack => 0.2f * MathF.Sin(_lean / Deg);

    private void Plant(Leg leg)
    {
        Vector3 hip = leg.Thigh.position, knee = leg.Calf.position, foot = leg.Foot.position;
        var back = Quaternion.Inverse(_root.rotation);
        leg.At = _root.InverseTransformPoint(foot);
        leg.Turn = back * leg.Foot.rotation;

        // The knee goes on bending the way the pose has it; a leg as good as straight bends forward
        var down = (foot - hip).normalized;
        var bend = knee - hip - down * Vector3.Dot(knee - hip, down);
        leg.Knee = bend.magnitude > 0.01f ? back * bend.normalized : Vector3.forward;
    }

    /// <summary>One frame. <paramref name="talking"/>: the player pressed F on her and her chat is up.</summary>
    internal void Frame(float now, float dt, bool talking)
    {
        if (_root == null || _anchor == null)
        {
            return;
        }

        dt = Math.Min(dt, 0.1f);
        if (!_sleeps)
        {
            Work(now, dt, talking);
            TurnToTalk(now, dt, talking);
            Glance(now, dt, talking);
            MoveMug(now, dt);
            TurnKnob(now, dt);
            MoveOn(now, dt, talking);
        }

        if (_stands && !Moves)
        {
            MoveWeight(now, dt);
        }

        Still();
        LayMotion();
        Lay(now);
    }

    // ---------- what she does ----------

    /// <summary>Hands on the table, one of them busy. Off it before she turns to anybody, and back once she has turned back.</summary>
    private void Work(float now, float dt, bool talking)
    {
        if (!_atTable)
        {
            return;
        }

        _work = Toward(_work, talking || _talk > 0f ? 0f : 1f, dt / HandsTime);
        if (_moved < 1f)
        {
            _moved = Math.Min(1f, _moved + dt / MoveTime);
            _moveNext = now + Between(StayLeast, StayMost);
        }
        else if (now >= _moveNext && _work >= 1f && _grip >= 1f)
        {
            // With no room for another spot she picks it up and puts it back
            _spotFrom = _spot;
            _spot = (_spot + 1 + _random.Next(Math.Max(1, _rightHand.Spots.Count - 1))) % _rightHand.Spots.Count;
            _moved = 0f;
        }

        // Closes on it first, lets go of it once it is there
        _grip = Toward(_grip, _work >= 1f && (_moved < 1f || now >= _moveNext) ? 1f : 0f, dt / GripTime);
    }

    private void TurnToTalk(float now, float dt, bool talking)
    {
        if (talking && !_wasTalking && Sight(out var side, out var up, out _))
        {
            up -= _facesUp;
            _headTo = Math.Clamp(side * HeadShare, -HeadMax, HeadMax);
            _chestTo = Math.Clamp(side * ChestShare, -ChestMax, ChestMax);
            _feetTo = side - _headTo - _chestTo;
            if (!_stands || _leans)
            {
                // Only what turns without getting up, or letting go
                _headTo = Math.Clamp(side * (_lies ? 1f : HeadShare), -SeatedHeadMax, SeatedHeadMax);
                (_chestTo, _feetTo) = (_lies ? 0f : _chestTo, 0f);
            }

            _headTo -= _facesAside;
            _pitchTo = Math.Clamp(up, -PitchMax, PitchMax);
            if (_talk <= 0f)
            {
                (_headYaw, _chestYaw, _feetYaw, _headPitch) = (_headTo, _chestTo, _feetTo, _pitchTo);
            }
        }

        if (!talking && _wasTalking)
        {
            _lingerUntil = now + Linger;
        }

        _wasTalking = talking;
        if (talking && _work > 0.15f)
        {
            // Hands off the table first; her eyes are on whoever it is already
        }
        else if (talking)
        {
            _talk = Math.Min(1f, _talk + dt / Blend);
        }
        else if (now >= _lingerUntil)
        {
            _talk = Math.Max(0f, _talk - dt / Blend);
        }

        // Spoken to again from another side before she had turned back: no sudden twist
        _headYaw = Toward(_headYaw, _headTo, TurnSpeed * dt);
        _chestYaw = Toward(_chestYaw, _chestTo, TurnSpeed * dt);
        _feetYaw = Toward(_feetYaw, _feetTo, TurnSpeed * dt);
        _headPitch = Toward(_headPitch, _pitchTo, TurnSpeed * dt);

        var turn = _feetYaw * Ease(_talk);
        if (turn != _turned)
        {
            _turned = turn;
            _anchor.rotation = Quaternion.Euler(0f, _yaw + turn, 0f);
        }
    }

    private void Glance(float now, float dt, bool talking)
    {
        float side = 0f, up = 0f;
        var near = _talk <= 0f && Sight(out side, out up, out var far) && far < (_near ? GlanceLeave : GlanceNear)
            && Math.Abs(side) < (_near ? SeeUntil : SeeFrom) && Math.Abs(up) < 60f;
        if (near && (!_near || now >= _lookChange))
        {
            // Somebody coming up to her gets a look; after that she looks up now and then
            _looking = Watches || !_near || !_looking;
            _lookChange = now + (_looking ? Between(LookLeast, LookMost) : Between(AwayLeast, AwayMost));
        }

        _near = near;
        var look = near && (_looking || talking);
        var time = look ? 0.25f : 0.4f;
        _glanceYaw = Damp(_glanceYaw, look ? Math.Clamp(side, -GlanceMax, GlanceMax) - _facesAside : 0f, ref _glanceYawSpeed, time, 200f, dt);
        _lookingAt = Damp(_lookingAt, look ? 1f : 0f, ref _lookingSpeed, time, 4f, dt);
        _glancePitch = Damp(_glancePitch, look ? Math.Clamp(up - _facesUp, -PitchMax, PitchMax) : 0f, ref _glancePitchSpeed, time, 120f, dt);
    }

    private void MoveWeight(float now, float dt)
    {
        if (now >= _weightChange)
        {
            _weightChange = now + Between(StandLeast, StandMost);

            // Mostly over to the other leg, now and then evenly on both
            _weightTo = _random.NextDouble() < 0.25 ? 0f : (_weightTo > 0f ? -1f : 1f) * Between(0.6f, 1f);
        }

        _weight = Damp(_weight, _weightTo, ref _weightSpeed, 0.7f, 2f, dt);
    }

    /// <summary>
    /// Where the player's eyes are: degrees to the side of the way she stands (right is positive), degrees above her own
    /// eyes, and how far off.
    /// </summary>
    private bool Sight(out float side, out float up, out float far)
    {
        side = up = far = 0f;
        var camera = Camera.main;
        if (camera == null)
        {
            return false;
        }

        var eyes = camera.transform.position;
        if (_lies)
        {
            var seen = Quaternion.Inverse(_root.rotation * _lying) * (eyes - _head.position);
            far = seen.magnitude;
            side = MathF.Atan2(seen.x, seen.z) * Deg;
            up = MathF.Atan2(seen.y, MathF.Sqrt(seen.x * seen.x + seen.z * seen.z)) * Deg;
            return true;
        }

        var to = eyes - _anchor.position;
        far = MathF.Sqrt(to.x * to.x + to.z * to.z);
        if (far < 0.1f)
        {
            return false;
        }

        // The model is turned half round inside its parent
        side = ((MathF.Atan2(to.x, to.z) * Deg - (_yaw + 180f)) % 360f + 540f) % 360f - 180f;
        up = MathF.Atan2(eyes.y - (_head.position.y + EyesOverHead), far) * Deg;
        return true;
    }

    // ---------- laying it over her pose ----------

    private void Lay(float now)
    {
        var turn = _root.rotation;
        var talk = Ease(_talk);
        var work = Ease(_work);
        var sway = Moves ? 0f : MathF.Sin(now * Tau / 11.3f);
        if (_stands && (!Moves || work > 0f))
        {
            // Her weight, unless an animation moves it: hips over the leg she stands on, the back bending the other way, both feet where they were
            var ahead = turn * Vector3.forward;
            var weight = Moves ? 0f : _weight;
            var aside = weight * Shift + sway * 0.002f;
            _pelvis.position += turn * Vector3.right * aside - turn * Vector3.up * (Sink * Math.Abs(weight));
            if (work > 0f)
            {
                LeanOver(turn, work);
            }

            var tilt = weight * Tilt;
            Turn(_pelvis, ahead, tilt);
            Turn(_spine, ahead, -tilt * 0.4f);
            Turn(_chest, ahead, -tilt * 0.6f);
            Stand(_right, turn);
            Stand(_left, turn);
        }

        // Which way her front and the top of her head are: as the model has them, or lying down
        var body = _lies ? turn * _lying : turn;
        var up = body * Vector3.up;

        // Breathing, about the line of her own shoulders: the pose may have her turned a little
        var side = _rightArm.position - _leftArm.position;
        side = (side - up * Vector3.Dot(side, up)).normalized;
        var front = Vector3.Cross(side, up);
        var part = now / (_sleeps ? SleepBreath : Breath) % 1f;
        var air = part < Inhale ? Smooth(part / Inhale) : 1f - Smooth((part - Inhale) / (1f - Inhale));
        var breath = air * 2f - 1f;
        var twist = _chestYaw * talk;

        // Slow sways that never fall in step; the head keeps stiller while she looks at somebody. A back keeps still that lies on something
        // or that an animation moves
        var still = (1f - 0.6f * talk) * (Moves ? 0f : _stands ? 1f : _sleeps ? 0f : 0.6f);
        var loose = Moves ? 0f : _stands ? 1f : _lies ? 0f : 0.5f;
        var heave = _lies || Moves ? 0.5f : 1f;
        var turnToo = _lies ? 0f : GlanceChest;
        Turn(_spine, side, -Back * breath * heave);
        Turn(_spine, front, 0.35f * sway * loose);
        Turn(_spine, up, 0.4f * twist);
        Turn(_chest, side, -Chest * breath * heave);
        Turn(_chest, up, 0.6f * Wave(now, 17.9f, 1.3f) * loose + 0.6f * twist + turnToo * _glanceYaw);
        Turn(_rightCollar, front, Shrug * breath * (Moves ? 0.6f : 1f));
        Turn(_leftCollar, front, -Shrug * breath * (Moves ? 0.6f : 1f));

        // Down at her hands or her book, or level again for somebody she looks at
        var down = LookDown * work * (1f - _lookingAt) - _lean * work * (0.8f + 0.2f * _lookingAt) + _eyesDown * (1f - Math.Max(_lookingAt, talk));
        var glance = (1f - turnToo) * _glanceYaw + _headYaw * talk;
        Turn(_neck, side, Level * breath * heave + 0.4f * down);
        Turn(_neck, up, 0.35f * glance);
        Turn(_head, side, Level * breath * heave + 0.8f * Wave(now, 7.7f, 0.4f) * still + 0.6f * down);
        Turn(_head, up, 1.5f * Wave(now, 13.1f, 2.1f) * still + 0.65f * glance);
        Turn(_head, front, 0.6f * Wave(now, 19.3f, 0.9f) * still);

        // Up or down at somebody, about the line across the way she looks by now
        Turn(_head, Quaternion.AngleAxis(_glanceYaw + _headYaw * talk + twist, up) * body * Vector3.right, -_headPitch * talk - _glancePitch);

        if (work > 0f)
        {
            Vector3 from = _rightHand.Spots[_spotFrom], to = _rightHand.Spots[_spot];
            var way = Smooth(_moved);
            var spot = from + (to - from) * way + Vector3.up * (Lift * MathF.Sin(MathF.PI * way));
            LayHand(_rightHand, Fiddle(spot), turn, work);
            LayHand(_leftHand, _leftHand.Spots[0], turn, work);
        }

        HoldOwn(turn, side);
    }

    /// <summary>The leg bent anew so that its foot is where it stood before the hips moved.</summary>
    private void Stand(Leg leg, Quaternion turn)
    {
        Bend(leg.Thigh, leg.Calf, leg.Foot, _root.TransformPoint(leg.At), turn * leg.Knee);
        leg.Foot.rotation = turn * leg.Turn;
    }

    /// <summary>A hand on its way between where the pose has it (0) and its place on the table (1), up and round the edge.</summary>
    private void LayHand(Hand hand, Vector3 spot, Quaternion turn, float work)
    {
        Vector3 shoulder = hand.Arm.position, elbow = hand.Fore.position, wrist = hand.Palm.position;
        var line = (wrist - shoulder).normalized;
        var hangs = elbow - shoulder - line * Vector3.Dot(elbow - shoulder, line);
        hangs = hangs.magnitude > 0.005f ? hangs.normalized : turn * -Vector3.forward;
        var palm = Quaternion.Slerp(hand.Palm.rotation, turn * hand.Turn, work);
        var to = wrist + (_root.TransformPoint(spot) - wrist) * work + turn * Vector3.up * (OverEdge * MathF.Sin(MathF.PI * work));
        if (hand.Sign > 0f)
        {
            // The one that works never quite straightens: an arm at its full length has the elbow snap about
            var full = (elbow - shoulder).magnitude + (wrist - elbow).magnitude;
            var far = (to - shoulder).magnitude;
            const float eases = 0.94f, rest = 0.045f;
            if (far > full * eases)
            {
                to = shoulder + (to - shoulder) * (full * (eases + rest * (1f - MathF.Exp(-(far / full - eases) / rest))) / far);
            }
        }

        Bend(hand.Arm, hand.Fore, hand.Palm, to, hangs * (1f - work) + turn * hand.Elbow * work);
        hand.Palm.rotation = palm;

        var grip = hand.Sign > 0f ? Smooth(_grip) : 0f;
        foreach (var finger in hand.Fingers)
        {
            for (var i = 0; i < finger.Bones.Length; i++)
            {
                finger.Bones[i].localRotation = Quaternion.Slerp(finger.Bones[i].localRotation, Bent(finger, i, hand.Sign > 0f, grip), work);
            }
        }
    }

    /// <summary>A joint of a finger at the table: between open and closed, and for the hand that works what the animation does with it.</summary>
    private Quaternion Bent(Finger finger, int joint, bool works, float grip)
    {
        var bent = Quaternion.Slerp(finger.Open[joint], finger.Closed[joint], grip);
        return works && _fiddle != null && finger.Moves != null
            ? bent * Quaternion.Slerp(Quaternion.identity, finger.Against[joint] * Between(finger.Moves[joint], _fiddle.Frame(_fiddling)), FiddleFingers * (1f - grip))
            : bent;
    }

    /// <summary>Two bones turned so that their end is at a point, the joint between them out towards <paramref name="bend"/>.</summary>
    private static void Bend(Transform upper, Transform lower, Transform end, Vector3 point, Vector3 bend)
    {
        Vector3 start = upper.position, joint = lower.position;
        float first = (joint - start).magnitude, second = (end.position - joint).magnitude;
        var to = point - start;
        var reach = Math.Clamp(to.magnitude, Math.Abs(first - second) + 0.005f, first + second - 0.0005f);
        var line = to.normalized;
        var along = (first * first - second * second + reach * reach) / (2f * reach);
        var bow = MathF.Sqrt(Math.Max(0f, first * first - along * along));
        bend = (bend - line * Vector3.Dot(bend, line)).normalized;

        upper.rotation = Quaternion.FromToRotation(joint - start, line * along + bend * bow) * upper.rotation;
        joint = lower.position;
        lower.rotation = Quaternion.FromToRotation(end.position - joint, start + line * reach - joint) * lower.rotation;
    }

    // ---------- arithmetic ----------

    private static void Turn(Transform bone, Vector3 axis, float degrees) =>
        bone.rotation = Quaternion.AngleAxis(degrees, axis) * bone.rotation;

    private float Between(float least, float most) => least + (float)_random.NextDouble() * (most - least);

    private static float Smooth(float x) => x * x * (3f - 2f * x);

    private static float Ease(float x) => x * x * x * (x * (6f * x - 15f) + 10f);

    private static float Wave(float now, float seconds, float phase) => MathF.Sin(now * Tau / seconds + phase);

    private static float Toward(float from, float to, float step) =>
        MathF.Abs(to - from) <= step ? to : from + MathF.Sign(to - from) * step;

    /// <summary>Follows a value the way a spring without bounce does.</summary>
    private static float Damp(float current, float target, ref float speed, float time, float max, float dt)
    {
        float omega = 2f / time, x = omega * dt, decay = 1f / (1f + x + 0.48f * x * x + 0.235f * x * x * x);
        var gap = Math.Clamp(current - target, -max * time, max * time);
        var step = (speed + omega * gap) * dt;
        speed = (speed - omega * step) * decay;
        return current - gap + (gap + step) * decay;
    }
}
