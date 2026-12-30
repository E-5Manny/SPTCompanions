using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SPTCompanions.Client.World;

/// <summary>
/// One of the game's animations as plain numbers: how every bone is turned in it, some twenty times a second. The hideout has those of
/// the traders who come by, made for a skeleton like hers; <see cref="HideoutMotions"/> takes them down.
/// </summary>
internal sealed class Motion
{
    internal float Rate;
    internal int Frames;

    /// <summary>By the bone's name, as seen from the bone it hangs on.</summary>
    internal readonly Dictionary<string, Quaternion[]> Turns = new(StringComparer.Ordinal);

    /// <summary>The pelvis, as seen from the bone it hangs on.</summary>
    internal Vector3[] Hips;

    internal float Length => (Frames - 1) / Rate;

    internal (int From, int To, float Way) Frame(float at)
    {
        var frame = Math.Clamp(at * Rate, 0f, Frames - 1);
        var from = (int)frame;
        return (from, Math.Min(from + 1, Frames - 1), frame - from);
    }

    /// <summary>The middle of what a bone does between two frames.</summary>
    internal static Quaternion Middle(Quaternion[] turns, int from, int to)
    {
        float x = 0f, y = 0f, z = 0f, w = 0f;
        var first = turns[from];
        for (var i = from; i <= to; i++)
        {
            var q = turns[i];
            var sign = q.x * first.x + q.y * first.y + q.z * first.z + q.w * first.w < 0f ? -1f : 1f;
            (x, y, z, w) = (x + q.x * sign, y + q.y * sign, z + q.z * sign, w + q.w * sign);
        }

        var size = MathF.Sqrt(x * x + y * y + z * z + w * w);
        return new Quaternion(x / size, y / size, z / size, w / size);
    }

    internal static Vector3 Middle(Vector3[] at, int from, int to)
    {
        var sum = Vector3.zero;
        for (var i = from; i <= to; i++)
        {
            sum += at[i];
        }

        return sum * (1f / (to - from + 1));
    }
}

/// <summary>
/// Moving like somebody: a pose starts from what one of the traders' animations has and is then set right for her place; what the animation
/// does from there on (breathing, shifting, small moves of the hands) goes over it every frame, and now and then she looks round or sighs.
/// </summary>
internal sealed partial class HideoutPose
{
    // How long one movement takes to go over into the next (seconds), and how long she is quiet between two of the longer ones
    private const float Over = 0.8f, QuietLeast = 6f, QuietMost = 20f;

    // With her arms crossed: the part of the animation in which they are, and how long it takes from one end of that to the other. They
    // stay so: with his down the trader has his hands in the pockets of a jacket she may not be wearing.
    private const string Crossing = "Fence_HandsCrossed";
    private const float CrossedFrom = 2.7f, CrossedTo = 5.6f, CrossedSwing = 5.5f;

    private const string SitsBack = "Jaeger_Idle_001", SitsUp = "Mechanic_Dialogue_Idle", SitsAside = "Ragman_Idle", StandsEasy = "Skier_Idle", Typing = "Prapor_PC_KeyboardTyping_02";

    // The hand that works at a table: how much of the typing its wrist and its fingers take
    private const float FiddleWrist = 0.6f, FiddleFingers = 0.6f;

    // Now and then, whatever her pose: only what her back, shoulders and head do in them
    private const string Look = "Jaeger_Idle_Variations_Look_Around_", Sigh = "Jaeger_Idle_Variations_Sigh_";

    private static readonly string[] NowAndThen =
        { Look + "001", Look + "002", Look + "003", Look + "004", Look + "007", Look + "018", Look + "023", Sigh + "006", Sigh + "022" };

    /// <summary>The animation a pose of ours starts from; null for one put together by hand.</summary>
    private static string StartOf(string own) => own switch
    {
        ArmsCrossed => Crossing,
        AtCounter or AtChair or AtTable => StandsEasy,
        OnSofa or OnBench or Reading => SitsBack,
        OnStool => SitsAside,
        Sitting or AtDesktop or AtRadio => SitsUp,
        _ => null,
    };

    /// <summary>All the animations a pose of ours wants.</summary>
    internal static IEnumerable<string> MotionsOf(string own) =>
        StartOf(own) is { } start ? new[] { start }.Concat(own == AtTable ? new[] { Typing } : Array.Empty<string>()).Concat(NowAndThen) : Array.Empty<string>();

    /// <summary>One movement on its way: which, where it is at, and what it is measured against.</summary>
    private sealed class Playing
    {
        public Motion Of;
        public float At, Swung;
        public bool Loops, Swings;
        public Quaternion[] Against;
        public Vector3 HipsAgainst;
    }

    private enum Part { Trunk, Arm, Leg, Hips }

    private Func<string, Motion> _motion = _ => null;
    private readonly List<(string Name, Transform Bone, Part Part)> _moving = new();
    private Quaternion[] _stillOf;
    private Playing _plays, _before, _extra;
    private float _over = 1f, _nextExtra, _extraShare;
    private readonly List<Motion> _extras = new();
    private Motion _main;

    // How much of the animation she takes, and how much her back goes along when she looks round: less of it where she leans on something
    private float _share = 1f, _backShare = 1f;

    // As the pose has her face: turned so far to her right, and so far up (degrees)
    private float _facesAside, _facesUp;

    // At a table: the typing her right hand is busy with, where it is at, and where that has the wrist off its middle (as seen from the model)
    private Motion _fiddle;
    private float _fiddling;
    private Vector3[] _wrists;

    private bool Moves => _plays != null;

    private static Part PartOf(string bone) =>
        bone == "Base HumanPelvis" ? Part.Hips
        : bone.Contains("Thigh") || bone.Contains("Calf") || bone.Contains("Foot") || bone.Contains("Toe") ? Part.Leg
        : bone.Contains("arm") || bone.Contains("Palm") || bone.Contains("Digit") ? Part.Arm
        : Part.Trunk;

    /// <summary>Every bone as an animation has it between two moments (seconds). False when it isn't there.</summary>
    private bool StartFrom(Dictionary<string, Transform> bones, string name, float from = 0f, float to = float.MaxValue)
    {
        if (name == null || _motion(name) is not { } motion)
        {
            return false;
        }

        var (first, last) = (motion.Frame(from).From, motion.Frame(to).From);
        _moving.Clear();
        foreach (var (bone, turns) in motion.Turns)
        {
            if (bone.StartsWith("Base Human", StringComparison.Ordinal) && bones.TryGetValue(bone, out var transform))
            {
                transform.localRotation = Motion.Middle(turns, first, last);
                _moving.Add((bone, transform, PartOf(bone)));
            }
        }

        _pelvis.localPosition = Motion.Middle(motion.Hips, first, last);
        _main = motion;
        return true;
    }

    /// <summary>From here on the pose is what the animations move. Called once it is put together.</summary>
    private void SetMoving(string own)
    {
        _stillOf = _moving.Select(m => m.Bone.localRotation).ToArray();
        var known = new HashSet<string>(_moving.Select(m => m.Name), StringComparer.Ordinal);
        _rest.RemoveAll(r => known.Contains(r.Bone.name));
        _rest.AddRange(_moving.Select((m, i) => (m.Bone, _stillOf[i])));
        _pelvisAt = _pelvis.localPosition;
        (_facesAside, _facesUp) = Faces();

        // At the pose itself where an animation is at its own middle; with her arms crossed she does just what it does
        if (own == ArmsCrossed)
        {
            _plays = Begin(_main, _main.Frame(CrossedFrom).From, _main.Frame(CrossedTo).From);
            _plays.Swings = true;
        }
        else
        {
            _plays = Begin(_main, 0, _main.Frames - 1);
            _plays.At = Between(0f, _main.Length);
        }

        _plays.Loops = own != ArmsCrossed;
        _extras.AddRange(NowAndThen.Select(_motion).Where(m => m != null).OrderBy(_ => _random.Next()));
        _nextExtra = Time.time + Between(3f, QuietMost);
    }

    /// <summary>
    /// The hand that works does small things all the time, the way somebody's do who types: where his wrist goes is worked out from how the
    /// animation turns everything between his hips and his hand.
    /// </summary>
    private void SetFiddling(Dictionary<string, Transform> bones)
    {
        (_share, _backShare) = (0.5f, 0.4f);
        if (!_atTable || _motion(Typing) is not { } typing)
        {
            return;
        }

        var chain = new List<Transform>();
        for (var bone = _rightHand.Palm; bone != _pelvis; bone = bone.parent)
        {
            chain.Insert(0, bone);
        }

        // He sits facing the model's left
        var ahead = Quaternion.AngleAxis(90f, Vector3.up) * Quaternion.Inverse(_root.rotation) * _pelvis.parent.rotation;
        var places = chain.Select(b => b.localPosition).ToArray();
        var turns = new[] { _pelvis }.Concat(chain).Select(b => typing.Turns.GetValueOrDefault(b.name)).ToArray();
        var stills = new[] { _pelvis }.Concat(chain).Select(b => b.localRotation).ToArray();
        _wrists = Enumerable.Range(0, typing.Frames).Select(frame =>
        {
            var at = typing.Hips[frame];
            var turn = turns[0]?[frame] ?? stills[0];
            for (var i = 0; i < places.Length; i++)
            {
                at += turn * places[i];
                turn *= turns[i + 1]?[frame] ?? stills[i + 1];
            }

            return ahead * at;
        }).ToArray();
        var middle = Motion.Middle(_wrists, 0, _wrists.Length - 1);

        // Smoothed over a quarter of a second, round the end to the beginning: her arm is stretched further than his
        var raw = _wrists;
        _wrists = raw.Select((_, i) => (Enumerable.Range(i - 2, 5).Aggregate(Vector3.zero, (sum, j) => sum + raw[(j + raw.Length) % raw.Length]) * 0.2f - middle) * FiddleWrist).ToArray();

        foreach (var finger in _rightHand.Fingers)
        {
            var moves = finger.Bones.Select(b => typing.Turns.GetValueOrDefault(b.name)).ToArray();
            if (moves.All(m => m != null))
            {
                finger.Moves = moves;
                finger.Against = moves.Select(m => Quaternion.Inverse(Motion.Middle(m, 0, typing.Frames - 1))).ToArray();
            }
        }

        (_fiddle, _fiddling) = (typing, Between(0f, typing.Length));
    }

    /// <summary>The wrist of the hand that works a little off its spot, and as high as its fingers need to stay on the table.</summary>
    private Vector3 Fiddle(Vector3 spot)
    {
        if (_fiddle == null)
        {
            return spot;
        }

        var frame = _fiddle.Frame(_fiddling);
        var off = (_wrists[frame.From] + (_wrists[frame.To] - _wrists[frame.From]) * frame.Way) * (1f - 0.6f * Smooth(_grip));
        var under = _rightHand.Fingers.Max(f => -(_rightHand.Turn * f.Tip(new[] { 0, 1, 2 }.Select(i => Bent(f, i, true, Smooth(_grip))).ToArray())).y) + Pad;
        return new Vector3(spot.x + off.x, Math.Max(spot.y + off.y, _tableHeight + under), spot.z + off.z);
    }

    private static Quaternion Between(Quaternion[] turns, (int From, int To, float Way) frame) => Quaternion.Slerp(turns[frame.From], turns[frame.To], frame.Way);

    /// <summary>A movement measured against the middle of what it has between two of its frames: there it changes nothing about the pose.</summary>
    private Playing Begin(Motion motion, int from, int to) => new()
    {
        Of = motion,
        Against = _moving.Select(m => motion.Turns.TryGetValue(m.Name, out var turns) ? Quaternion.Inverse(Motion.Middle(turns, from, to)) : Quaternion.identity).ToArray(),
        HipsAgainst = Motion.Middle(motion.Hips, from, to),
    };

    /// <summary>Another movement in place of this one, measured against the same.</summary>
    private void GoOver(Motion to, float at, bool loops)
    {
        _before = _plays;
        _plays = new Playing { Of = to, At = at, Loops = loops, Against = _before.Against, HipsAgainst = _before.HipsAgainst };
        _over = 0f;
    }

    /// <summary>On with what she is doing, and now and then something else.</summary>
    private void MoveOn(float now, float dt, bool talking)
    {
        if (!Moves)
        {
            return;
        }

        _over = Math.Min(1f, _over + dt / Over);
        _before = _over >= 1f ? null : _before;
        Advance(_plays, dt);
        if (_fiddle != null)
        {
            _fiddling = (_fiddling + dt) % _fiddle.Length;
        }

        if (_before != null)
        {
            Advance(_before, dt);
        }

        var busy = talking || _talk > 0f;
        if (_extra != null)
        {
            // Off with it when somebody talks to her, or looks at her from close by
            _extraShare = Toward(_extraShare, busy || _looking ? 0f : 1f, dt / Over);
            _extra.At += dt;
            if (_extra.At >= _extra.Of.Length || _extraShare <= 0f)
            {
                _extra = null;
                _nextExtra = now + Between(QuietLeast, QuietMost);
            }
        }
        else if (busy || _looking)
        {
            _nextExtra = Math.Max(_nextExtra, now + 3f);
        }
        else if (now >= _nextExtra && _extras.Count > 0)
        {
            // Any but the one she did last
            var i = _random.Next(Math.Max(1, _extras.Count - 1));
            var motion = _extras[i];
            _extras.RemoveAt(i);
            _extras.Add(motion);
            _extra = Begin(motion, 0, 0);
            _extraShare = 0.01f;
        }
    }

    private static void Advance(Playing playing, float dt)
    {
        if (playing.Swings)
        {
            // To and fro, slowing down at both ends
            playing.Swung += dt;
            playing.At = CrossedFrom + (CrossedTo - CrossedFrom) * (0.5f - 0.5f * MathF.Cos(MathF.PI * playing.Swung / CrossedSwing));
            return;
        }

        playing.At += dt;
        if (playing.At >= playing.Of.Length)
        {
            playing.At = playing.Loops ? playing.At - playing.Of.Length : playing.Of.Length;
        }
    }

    /// <summary>What the movements change about the pose, over the bones as the pose has them.</summary>
    private void LayMotion()
    {
        if (!Moves)
        {
            return;
        }

        var way = Smooth(_over);
        var now = _plays.Of.Frame(_plays.At);
        var then = _before?.Of.Frame(_before.At) ?? default;
        var more = _extra?.Of.Frame(_extra.At) ?? default;
        var share = _extra == null ? 0f : Smooth(_extraShare) * Math.Clamp((_extra.Of.Length - _extra.At) / Over, 0f, 1f);
        for (var i = 0; i < _moving.Count; i++)
        {
            var (name, bone, part) = _moving[i];

            // Her legs follow from where her hips and feet are
            if (part == Part.Leg)
            {
                continue;
            }

            var change = Change(_plays, i, name, now);
            if (_before != null)
            {
                change = Quaternion.Slerp(Change(_before, i, name, then), change, way);
            }

            if (_share < 1f && !name.Contains("Digit"))
            {
                change = Quaternion.Slerp(Quaternion.identity, change, _share);
            }

            if (share > 0f && part == Part.Trunk)
            {
                change *= Quaternion.Slerp(Quaternion.identity, Change(_extra, i, name, more), name is "Base HumanHead" or "Base HumanNeck" ? share : share * _backShare);
            }

            bone.localRotation = _stillOf[i] * change;
        }

        static Vector3 At(Vector3[] at, (int From, int To, float Way) f) => at[f.From] + (at[f.To] - at[f.From]) * f.Way;
        var hips = At(_plays.Of.Hips, now) - _plays.HipsAgainst;
        if (_before != null)
        {
            var was = At(_before.Of.Hips, then) - _before.HipsAgainst;
            hips = was + (hips - was) * way;
        }

        _pelvis.localPosition = _pelvisAt + hips * _share;
        var turn = _root.rotation;
        Stand(_right, turn);
        Stand(_left, turn);

        // Looking at somebody her face goes where they are, whatever her back does
        var looks = Math.Max(_lookingAt, Ease(_talk));
        if (looks > 0f)
        {
            var (aside, up) = Faces();
            var over = turn * Vector3.up;
            Turn(_head, over, (_facesAside - aside) * looks);
            Turn(_head, Quaternion.AngleAxis(_facesAside, over) * turn * Vector3.right, (up - _facesUp) * looks);
        }
    }

    private static Quaternion Change(Playing playing, int bone, string name, (int From, int To, float Way) frame) =>
        playing.Of.Turns.TryGetValue(name, out var turns)
            ? playing.Against[bone] * Quaternion.Slerp(turns[frame.From], turns[frame.To], frame.Way)
            : Quaternion.identity;

    /// <summary>Which way her face is turned, as seen from the model: degrees to her right, and up.</summary>
    private (float Aside, float Up) Faces()
    {
        // The nose is on the head bone's own second axis
        var face = Quaternion.Inverse(_root.rotation) * (_head.rotation * Vector3.up);
        return (MathF.Atan2(face.x, face.z) * Deg, MathF.Atan2(face.y, MathF.Sqrt(face.x * face.x + face.z * face.z)) * Deg);
    }
}
