using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SPTCompanions.Client.World;

/// <summary>
/// The poses of ours other than the table's. Each is put together once, out of the game's "standing", and is what she has from then on:
/// the breathing and the looks of <see cref="Lay"/> go over it like over any other.
/// </summary>
internal sealed partial class HideoutPose
{
    // Their names in the character's card
    internal const string AtTable = "table";
    private const string ArmsCrossed = "arms", WithMug = "mug", AtCounter = "counter", AtChair = "chairback", Sitting = "sit", OnSofa = "sofa", OnBench = "bench",
        OnStool = "stool", AtDesktop = "desk", AtRadio = "radio", Reading = "read", OnBack = "lie", Asleep = "asleep";

    internal static bool IsOwn(string pose) => pose is AtTable or ArmsCrossed or WithMug or AtCounter or AtChair or Sitting or OnSofa or OnBench or OnStool
        or AtDesktop or AtRadio or Reading or OnBack or Asleep;

    /// <summary>What she holds in a pose, if anything.</summary>
    internal static bool HoldsMug(string pose) => pose is WithMug or AtCounter;

    // Heights that count as a seat and as a bed (metres off the floor), and how high over them the middle of her hips is
    private const float SeatLow = 0.35f, SeatHigh = 0.78f, BedLow = 0.4f, BedHigh = 0.95f, HipsOverSeat = 0.123f, HipsOverBed = 0.122f, HipsOnSide = 0.172f, Soft = 0.035f;

    // The arm of a sofa is round on top; and how high over it the joints of an arm lying on it are
    private const float Rolled = 0.045f, ElbowOver = 0.068f, ElbowAhead = 0.2f, WristOver = 0.031f;

    // The soles of her boots are this far under her ankles
    private const float Sole = 0.063f;

    // How nearly straight an arm gets when she sits, so that her hands stay put while her back moves
    private const float EasyReach = 0.92f;

    private const float SeatedHeadMax = 62f, SleepBreath = 5.8f, ReadDown = 24f;

    // The mug: across and high (metres), and how far (degrees) and how long (seconds) she lifts it now and then
    private const float MugRadius = 0.052f, MugHigh = 0.115f, MugLift = 13f;

    private bool _stands = true, _lies, _sleeps, _atTable, _hasMug;

    // On her feet, but against something: she turns no further than she can without letting go of it
    private bool _leans;

    // Lying: which way her front (forward) and the top of her head (up) are, as seen from the model
    private Quaternion _lying = Quaternion.identity;
    private float _eyesDown, _mug, _mugTo, _mugSpeed, _mugChange;

    // The hand on a knob, and how far it has that turned (degrees)
    private Hand _dials;
    private float _dial, _dialTo, _dialSpeed, _dialChange;

    // Hands that stay where they are while the rest of her moves: on her thighs, on a book. Their only spot is the wrist's.
    private readonly List<Hand> _holding = new();

    /// <summary>What she holds goes here: a bone or the model, and where on it. Null when the pose holds nothing.</summary>
    internal (Transform On, Vector3 At, Quaternion Turn)? Held { get; private set; }

    /// <summary>From her hips to her head, in the world.</summary>
    internal (Vector3 Hips, Vector3 Head) Trunk => (_pelvis.position, _head.position);

    /// <summary>Her thighs and shins as they are now, each from one end to the other.</summary>
    internal IEnumerable<(Vector3 From, Vector3 To)> Limbs =>
        new[] { _right, _left }.SelectMany(leg => new[] { (leg.Thigh.position, leg.Calf.position), (leg.Calf.position, leg.Foot.position) });

    /// <summary>She keeps looking at the player for as long as they are in sight, rather than now and then.</summary>
    internal bool Watches { get; set; }

    /// <summary>On her feet, in one of the game's poses or one of ours.</summary>
    internal bool Stands => _stands;

    private string TakeOwn(Dictionary<string, Transform> bones, string own, Func<float, float, float, float?> surface)
    {
        // Out of one of the traders' animations, or by hand when there is none
        var living = own == ArmsCrossed ? StartFrom(bones, Crossing, CrossedFrom, CrossedTo) : StartFrom(bones, StartOf(own));
        if (living)
        {
            Plant(_right);
            Plant(_left);
        }

        var right = MakeHand(bones, "R", 1f);
        var left = MakeHand(bones, "L", -1f);
        if (right == null || left == null)
        {
            AsBefore();
            return "her model has no hands we know, so she just stands";
        }

        string said;
        switch (own)
        {
            case ArmsCrossed:
                if (living)
                {
                    // The trader is bent like an old man. Her hips ahead of her feet, her back hollow, her shoulders over her feet again,
                    // and her feet a little closer together, which leaves her legs the length to be nearly straight.
                    Bow(-9f, -11f, 9f);
                    foreach (var leg in new[] { _right, _left })
                    {
                        leg.At.x *= 0.76f;
                    }

                    SetHips(_root.InverseTransformPoint((_right.Thigh.position + _left.Thigh.position) * 0.5f) + new Vector3(0f, 0.008f, 0.045f));
                    StandOn();
                    Face(0f, -4f);
                }
                else
                {
                    CrossArms(right, left);
                }

                said = "arms crossed";
                break;
            case WithMug:
            case AtCounter:
            case AtChair:
                said = living ? LeanOn(own, right, left, surface) : null;
                if (said == null && own == AtChair)
                {
                    AsBefore();
                    return $"no chair beside her; {TakeOwn(bones, ArmsCrossed, surface)}";
                }

                if (said == null)
                {
                    HoldMug(right);
                    UnderElbow(left);
                    said = "a mug in her hand";
                }

                break;
            case OnBack:
            case Asleep:
                if (FindFlat(surface, BedLow, BedHigh) is not { } bed)
                {
                    return "no bed where she is, so she just stands";
                }

                said = LieDown(right, left, bed, own == Asleep, surface);
                break;
            default:
                if (FindFlat(surface, SeatLow, SeatHigh) is not { } seat)
                {
                    AsBefore();
                    return "nothing to sit on where she is, so she just stands";
                }

                said = living ? SitLike(own, right, left, seat, surface) : Sit(right, left, seat, own == Reading, surface);
                break;
        }

        // From here on this is how she is when nothing moves her
        for (var i = 0; i < _rest.Count; i++)
        {
            _rest[i] = (_rest[i].Bone, _rest[i].Bone.localRotation);
        }

        _pelvisAt = _pelvis.localPosition;
        if (living)
        {
            Plant(_right);
            Plant(_left);
            SetMoving(own);
        }

        return $"{said}; {(living ? $"moving like {StartOf(own)}, {_extras.Count} thing(s) to do now and then" : "no animation for it, so by hand")}";
    }

    /// <summary>As the game's pose had her, when ours can't be put together.</summary>
    private void AsBefore()
    {
        foreach (var (bone, at, turn) in _asTaken)
        {
            (bone.localPosition, bone.localRotation) = (at, turn);
        }

        Plant(_right);
        Plant(_left);
    }

    // ---------- on her feet ----------

    /// <summary>The right forearm over the left one, its hand on the left arm; the left hand tucked under the right arm.</summary>
    private void CrossArms(Hand right, Hand left)
    {
        var (middle, side, up, front) = Shoulders();
        Vector3 At(float aside, float above, float ahead) => middle + side * aside + up * above + front * ahead;
        Vector3 Way(float aside, float above, float ahead) => side * aside + up * above + front * ahead;

        Put(left, At(0.03f, -0.3f, 0.23f), Way(1f, 0.03f, -0.32f), Way(-0.32f, 0f, -1f), Way(-1f, -0.6f, -0.1f));
        Curl(left, 14f, 14f, 8f);
        Put(right, At(-0.035f, -0.205f, 0.25f), Way(-1f, 0.15f, -0.45f), Way(0.5f, -0.1f, -1f), Way(1f, -0.6f, -0.1f));
        Curl(right, 22f, 24f, 12f);
    }

    /// <summary>A mug in front of her chest, right hand round it.</summary>
    private void HoldMug(Hand right)
    {
        var (middle, side, up, front) = Shoulders();
        Vector3 Way(float aside, float above, float ahead) => side * aside + up * above + front * ahead;

        // The palm to the mug's right side, the fingers round the front of it, the handle away from her
        var mug = middle + Way(0.07f, -0.2f, 0.3f);
        Put(right, mug + Way(MugRadius + 0.066f, -0.012f, -0.082f), Way(-0.12f, 0.12f, 1f), Way(-1f, 0f, -0.1f), Way(1f, -0.9f, -0.35f));
        Curl(right, 23f, 38f, 30f);
        Thumb(right, mug + Way(-0.03f, 0.035f, -MugRadius - 0.024f));

        Hang(right.Palm, mug - up * (MugHigh / 2f), Quaternion.LookRotation(up, Way(-0.9f, 0f, 0.45f)));
        _hasMug = true;
        _rightHand = right;
    }

    /// <summary>The left arm across her, the right elbow on its hand.</summary>
    private void UnderElbow(Hand left)
    {
        var (middle, side, up, front) = Shoulders();
        Vector3 Way(float aside, float above, float ahead) => side * aside + up * above + front * ahead;
        Put(left, middle + Way(0.03f, -0.355f, 0.232f), Way(1f, 0.05f, -0.3f), Way(-0.3f, 0.2f, -1f), Way(-1f, -0.6f, -0.1f));
        Curl(left, 18f, 18f, 10f);
    }

    /// <summary>
    /// Leaning on something at her left: a counter, a mug in the other hand, or the back of a chair, the other hand at her pocket. One leg
    /// carries her, the other one is loose. Null when there is nothing there.
    /// </summary>
    private string LeanOn(string own, Hand right, Hand left, Func<float, float, float, float?> surface)
    {
        var counter = own == AtCounter;
        if (own == WithMug || FindRest(surface, counter ? 0.75f : 0.9f, counter ? 1.02f : 1.2f, counter ? new Vector3(-0.36f, 0f, 0.08f) : new Vector3(-0.36f, 0f, 0.17f), counter) is not { } on)
        {
            return null;
        }

        if (!counter)
        {
            on = TopOf(surface, on);
        }

        var turn = _root.rotation;
        Vector3 Way(float aside, float above, float ahead) => turn * new Vector3(aside, above, ahead);

        // Her weight on the leg next to it; the other hip lower, its knee bent and out, the foot a little ahead and turned out
        Square();
        SetHips(new Vector3(counter ? -0.035f : -0.03f, counter ? 0.93f : 0.935f, 0f));
        Turn(_pelvis, Way(0f, 0f, 1f), -4f);
        Turn(_spine, Way(0f, 0f, 1f), counter ? 10f : 4f);
        Turn(_chest, Way(0f, 0f, 1f), counter ? 3f : 2f);
        SetLeg(_left, new Vector3(-0.09f, Sole, -0.025f), -10f, Way(-0.12f, 0f, 1f));
        SetLeg(_right, new Vector3(0.15f, Sole, 0.13f), 27f, Way(0.45f, 0f, 1f));
        if (!counter)
        {
            // At the stove, which is what she stands there for
            Face(-6f, -14f);
        }

        left.On = null;
        if (counter)
        {
            // Flat on it
            Put(left, _root.TransformPoint(on + new Vector3(0.1f, 0.06f, -0.07f)), Way(-0.75f, -0.04f, 0.7f), Way(0f, -1f, 0f), Way(-0.5f, 0f, -1f));
            Curl(left, 4f, 6f, 4f);
            HoldMug(right);
        }
        else
        {
            // Round the top of it, the fingers down on its other side and the thumb on this one, the elbow out
            Vector3 fingers = new Vector3(-0.3f, -0.2f, 1f).normalized, palm = new Vector3(0f, -1f, -0.2f).normalized;
            Put(left, _root.TransformPoint(on - fingers * 0.082f - palm * 0.024f), turn * fingers, turn * palm, Way(-1f, 0.05f, -0.7f));
            Curl(left, 45f, 48f, 24f);
            RestThumb(left, new Vector3(0.03f, 0.07f, 0.09f));

            // At the edge of the pocket, the thumb in it
            var hip = _right.Thigh.position;
            Put(right, hip + Way(0.105f, 0.045f, 0.035f), Way(-0.12f, -1f, 0.32f), Way(-1f, 0.1f, -0.1f), Way(0.75f, 0f, -1f));
            Curl(right, 12f, 16f, 10f);
            HoldAt(right, _pelvis);
        }

        HoldAt(left, null);
        (_leans, _share, _backShare) = (true, 0.3f, 0.3f);
        return FormattableString.Invariant($"leaning on {(counter ? "a counter" : "the back of a chair")} {on.y:0.00} m high, {-on.x:0.00} m to her left and {on.z:0.00} m ahead{(counter ? ", a mug in her hand" : "")}");
    }

    /// <summary>Something to put a hand on: the spot nearest to where she would like it. <paramref name="flat"/>: with room for all of the hand, <paramref name="uneven"/> as it may be (metres).</summary>
    private static Vector3? FindRest(Func<float, float, float, float?> surface, float low, float high, Vector3 near, bool flat, float uneven = 0.02f)
    {
        Vector3? best = null;
        var far = 0.32f;
        for (var aside = -0.3f; aside <= 0.3f; aside += 0.02f)
        {
            for (var ahead = -0.3f; ahead <= 0.3f; ahead += 0.02f)
            {
                var (x, z, off) = (near.x + aside, near.z + ahead, MathF.Sqrt(aside * aside + ahead * ahead));
                if (off >= far || surface(x, z, high + 0.02f) is not { } h || h < low || h > high)
                {
                    continue;
                }

                if (flat && new[] { (-0.07f, 0f), (0.07f, 0f), (0f, 0.07f), (0f, -0.07f), (-0.1f, 0.1f) }
                        .Any(o => surface(x + o.Item1, z + o.Item2, high + 0.02f) is not { } beside || Math.Abs(beside - h) > uneven))
                {
                    continue;
                }

                (best, far) = (new Vector3(x, h, z), off);
            }
        }

        return best;
    }

    /// <summary>
    /// The middle of the top of a chair's back, from a spot on it. What rays hit is a straight plank; the back that is drawn is an arc, as
    /// high as that only in the middle.
    /// </summary>
    private static Vector3 TopOf(Func<float, float, float, float?> surface, Vector3 on)
    {
        var top = new List<Vector3>();
        for (var x = -0.6f; x <= -0.1f; x += 0.02f)
        {
            for (var z = on.z - 0.3f; z <= on.z + 0.3f; z += 0.02f)
            {
                if (surface(x, z, on.y + 0.04f) is { } h && Math.Abs(h - on.y) < 0.03f)
                {
                    top.Add(new Vector3(x, h, z));
                }
            }
        }

        return top.Aggregate(Vector3.zero, (sum, at) => sum + at) * (1f / Math.Max(1, top.Count)) - Vector3.up * 0.01f;
    }

    /// <summary>A hand stays where it is now, on the model or on a bone of hers, while the rest of her moves.</summary>
    private void HoldAt(Hand hand, Transform on)
    {
        var from = on == null ? _root : on;
        var elbow = _root.rotation * hand.Elbow;
        hand.On = on;
        hand.Spots.Clear();
        hand.Spots.Add(from.InverseTransformPoint(hand.Palm.position));
        hand.Turn = Quaternion.Inverse(from.rotation) * hand.Palm.rotation;
        hand.Elbow = Quaternion.Inverse(from.rotation) * elbow;
        _holding.Add(hand);
    }

    /// <summary>Between her shoulders, and which way they have her right, up and ahead.</summary>
    private (Vector3 Middle, Vector3 Side, Vector3 Up, Vector3 Front) Shoulders()
    {
        var up = _root.rotation * Vector3.up;
        var side = _rightArm.position - _leftArm.position;
        side = (side - up * Vector3.Dot(side, up)).normalized;
        return ((_rightArm.position + _leftArm.position) * 0.5f, side, up, Vector3.Cross(side, up));
    }

    /// <summary>The mug a little higher now and then, and down again.</summary>
    private void MoveMug(float now, float dt)
    {
        if (!_hasMug)
        {
            return;
        }

        if (now >= _mugChange)
        {
            _mugTo = _mugTo > 0f || _mugChange <= 0f ? 0f : 1f;
            _mugChange = now + (_mugTo > 0f ? Between(2.5f, 5f) : Between(8f, 20f));
        }

        _mug = Damp(_mug, _mugTo, ref _mugSpeed, 0.6f, 2f, dt);
    }

    // ---------- sitting ----------

    /// <summary>The height of what is under her, or null when there is nothing between the two.</summary>
    private static float? FindFlat(Func<float, float, float, float?> surface, float low, float high)
    {
        var seen = new List<float>();
        foreach (var aside in new[] { -0.1f, 0f, 0.1f })
        {
            foreach (var ahead in new[] { -0.06f, 0f, 0.06f })
            {
                if (surface(aside, ahead, high + 0.02f) is { } h && h >= low)
                {
                    seen.Add(h);
                }
            }
        }

        seen.Sort();
        return seen.Count >= 5 ? seen[seen.Count / 2] : null;
    }

    /// <summary>Where the seat ends in front of her, and how far behind her there is something to lean back on, if anything.</summary>
    private static (float Edge, float? Back) Round(float seat, Func<float, float, float, float?> surface)
    {
        var edge = 0f;
        while (edge < 0.6f && surface(0f, edge + 0.02f, SeatHigh) is { } h && h > seat - 0.08f)
        {
            edge += 0.02f;
        }

        float? back = null;
        for (var behind = 0.08f; behind <= 0.46f && back == null; behind += 0.02f)
        {
            back = surface(0f, -behind, seat + 0.45f) is { } h && h > seat + 0.12f ? behind : null;
        }

        return (edge, back);
    }

    /// <summary>Back against what is behind her, so many degrees (negative).</summary>
    private static float LeanBack(float behind) => -Math.Clamp(MathF.Atan2(behind - 0.13f, 0.4f) * Deg, 5f, 30f);

    /// <summary>Sitting the way the animation has it, set right for the seat she is on.</summary>
    private string SitLike(string own, Hand right, Hand left, float seat, Func<float, float, float, float?> surface)
    {
        var (edge, back) = Round(seat, surface);
        var turn = _root.rotation;
        Vector3 aside = turn * Vector3.right;
        Vector3 Way(float x, float y, float z) => turn * new Vector3(x, y, z);
        var both = new[] { (Hand: right, Leg: _right), (Hand: left, Leg: _left) };

        // Straight ahead, however the trader sat; and his face turned no further than she would look for long
        if (own is Sitting or OnStool)
        {
            var hips = _root.InverseTransformPoint(_right.Thigh.position) - _root.InverseTransformPoint(_left.Thigh.position);
            var off = MathF.Atan2(hips.z, hips.x) * Deg;
            Turn(_pelvis, turn * Vector3.up, off);
            foreach (var (_, leg) in both)
            {
                Plant(leg);
            }

            var face = Faces().Aside;
            var less = Math.Clamp(face, -18f, 18f) - face;
            Turn(_chest, turn * Vector3.up, less * 0.3f);
            Turn(_neck, turn * Vector3.up, less * 0.3f);
            Turn(_head, turn * Vector3.up, less * 0.4f);
        }

        // As the animation has them: the feet as seen from between her hips, the hands from the thigh they are on
        var middle = _root.InverseTransformPoint((_right.Thigh.position + _left.Thigh.position) * 0.5f);
        var feet = both.Select(b => b.Leg.At - middle).ToArray();
        var hands = both.Select(b => (At: b.Leg.Thigh.InverseTransformPoint(b.Hand.Palm.position), Turn: Quaternion.Inverse(b.Leg.Thigh.rotation) * b.Hand.Palm.rotation,
            Elbow: Quaternion.Inverse(b.Leg.Thigh.rotation) * (b.Hand.Fore.position - (b.Hand.Arm.position + b.Hand.Palm.position) * 0.5f))).ToArray();

        _stands = false;
        var said = "sitting";
        void Seat(float over, float deep = 0f) => SetHips(new Vector3(0f, seat + over, -deep));

        // Back towards what she leans on, as far as her knees still come past the edge
        var settled = back is { } wall ? Math.Clamp(Math.Min(wall - 0.23f, 0.42f - edge), 0f, 0.14f) : 0f;

        // A deep sofa: her knees have to come past the edge of it, or her calves go through the cushion; the small of her back does the rest
        var sunk = back is { } soft ? Math.Clamp(Math.Min(soft - 0.23f, 0.405f - edge), 0f, 0.14f) : 0f;
        void Feet(float rightAside, float rightAhead, float rightToes, float leftAside, float leftAhead, float leftToes, float wide)
        {
            SetLeg(_right, new Vector3(rightAside, Sole, rightAhead), rightToes, Way(wide, 1f, 0.6f));
            SetLeg(_left, new Vector3(-leftAside, Sole, leftAhead), -leftToes, Way(-wide, 1f, 0.6f));
        }

        switch (own)
        {
            case OnBench:
                Seat(HipsOverSeat);
                Square();
                Feet(0.2f, 0.43f, 17f, 0.19f, 0.36f, 14f, 0.3f);
                Bow(21f, 31f, 50f);
                Face(0f, -24f);
                foreach (var (hand, leg) in both)
                {
                    // Forearms along her thighs, the hands together between her knees, the left one a little ahead of the other
                    var knee = _root.InverseTransformPoint(leg.Calf.position);
                    var wrist = _root.TransformPoint(new Vector3(hand.Sign * 0.09f, knee.y + 0.075f, knee.z - (hand.Sign > 0f ? 0.06f : 0.035f)));
                    Put(hand, wrist, Way(-0.16f * hand.Sign, -1f, 0.62f), Way(-1f * hand.Sign, -0.2f, -0.25f), Way(hand.Sign, -0.35f, -0.35f));
                    Curl(hand, 20f, 24f, 14f);
                    HoldAt(hand, null);
                }

                // Her hands hold her up: her back does less than the trader's did
                (_share, _backShare) = (0.7f, 0.6f);
                said = "leaning on her knees";
                break;

            case OnSofa:
                Seat(HipsOverSeat - 0.008f, sunk);
                _backShare = 0.35f;
                Square();
                var corner = FindRest(surface, seat + 0.2f, seat + 0.5f, new Vector3(-0.35f, 0f, 0.1f), true, Rolled);
                var against = back is { } b ? LeanBack(b) - (corner != null ? 1f : 7f) : -8f;
                if (corner != null)
                {
                    // Sunk into the corner of it, both shoulders back against the sofa
                    Bow(against - 31f, against - 22f, against + 13f);
                    LeanAside(5f, 6f, 10f, 12f, 11f);
                    Face(0f, 0f);
                }
                else
                {
                    LeanTo(against);
                }

                Feet(0.13f, Math.Clamp(edge + 0.13f, 0.42f, 0.67f), 16f, 0.12f, Math.Clamp(edge + 0.06f, 0.38f, 0.58f), 9f, 0.18f);
                OnThigh(right, _right, aside);
                if (corner is { } arm)
                {
                    RestArm(left, arm, surface);
                    said += ", an arm on the sofa's";
                }
                else
                {
                    OnThigh(left, _left, aside);
                }

                HoldAt(right, null);
                HoldAt(left, null);
                break;

            case Reading:
                // Well back in it, and upright enough that she needn't bend her neck to look down at the page
                Seat(HipsOverSeat - 0.01f, sunk);
                _backShare = 0.35f;
                Square();
                var slouch = back is { } r ? Math.Max(LeanBack(r), -20f) : 2f;
                var armOfIt = FindRest(surface, seat + 0.2f, seat + 0.5f, new Vector3(-0.35f, 0f, 0.1f), true, Rolled);
                if (armOfIt != null)
                {
                    // Her back a little round but against the sofa, not bent over the book, and her weight on that arm
                    Bow(slouch - 37f, slouch - 27f, slouch + 13f);
                    LeanAside(7f, 4f, 9f, 10f, 6f);
                }
                else
                {
                    // Bent over the book, only the small of her back against the chair
                    Bow(slouch - 2f, slouch + 14f, slouch + 42f);
                }

                Face(0f, -3f);
                Feet(0.12f, Math.Clamp(edge + (armOfIt != null ? 0.12f : 0.14f), 0.4f, 0.62f), 12f, 0.13f, Math.Clamp(edge + (armOfIt != null ? 0.05f : 0.04f), 0.33f, 0.54f), 10f, 0.15f);
                said = "reading";
                if (armOfIt is { } beside)
                {
                    // The book in one hand, the other arm along the sofa's
                    HoldBook(right, null, seat, turn);
                    RestArm(left, beside, surface);
                    HoldAt(left, null);
                    said += " with one hand, an arm on the sofa's,";
                }
                else
                {
                    HoldBook(right, left, seat, turn);
                    _holding.Add(left);
                }

                _holding.Add(right);
                break;

            case AtDesktop:
                Seat(HipsOverSeat);
                Square();
                LeanTo(14f);
                Feet(0.14f, 0.36f, 10f, 0.13f, 0.27f, 12f, 0.12f);
                if (FindRest(surface, 0.65f, 0.85f, new Vector3(0f, 0f, 0.42f), true) is { } top)
                {
                    // Forearms on the edge, one hand over the other
                    Put(left, _root.TransformPoint(new Vector3(-0.055f, top.y + 0.04f, top.z - 0.03f)), Way(1f, -0.05f, 0.75f), Way(0f, -1f, 0f), Way(-0.45f, -1f, -0.3f));
                    Curl(left, 12f, 14f, 8f);
                    Put(right, _root.TransformPoint(new Vector3(0.135f, top.y + 0.072f, top.z - 0.035f)), Way(-1f, -0.12f, 0.5f), Way(0f, -1f, -0.1f), Way(0.6f, -1f, -0.3f));
                    Curl(right, 14f, 16f, 10f);
                    said += FormattableString.Invariant($" at a table {top.y:0.00} m high");
                }
                else
                {
                    OnThigh(right, _right, aside);
                    OnThigh(left, _left, aside);
                }

                Face(0f, -12f);
                HoldAt(right, null);
                HoldAt(left, null);
                break;

            case AtRadio:
                // On the front half of the chair
                Seat(HipsOverSeat - 0.01f, -0.07f);
                Square();
                Bow(6f, 32f, 61f);
                (_share, _backShare) = (0.4f, 0.4f);
                Feet(0.15f, 0.36f, 10f, 0.14f, 0.25f, 12f, 0.12f);
                said += AtSet(right, left, surface) ?? "";
                if (_dials == null)
                {
                    OnThigh(right, _right, aside);
                    OnThigh(left, _left, aside);
                }

                Face(0f, -30f);
                HoldAt(right, null);
                HoldAt(left, null);
                break;

            default:
                // Just so, only that the seat is as high as it is. Rays stop a little over the blanket that is drawn, and a bed gives.
                _backShare = 0.7f;
                Seat(own == Sitting ? HipsOverSeat - Soft - 0.01f : HipsOverSeat, own == Sitting ? 0.05f : 0f);
                for (var i = 0; i < 2; i++)
                {
                    var (hand, leg) = both[i];
                    var foot = new Vector3(feet[i].x, Sole, feet[i].z);
                    var knee = turn * leg.Knee;
                    Bend(leg.Thigh, leg.Calf, leg.Foot, _root.TransformPoint(foot), knee);
                    leg.Foot.rotation = turn * leg.Turn;
                    hand.Elbow = Quaternion.Inverse(turn) * (leg.Thigh.rotation * hands[i].Elbow).normalized;
                    Put(hand, leg.Thigh.TransformPoint(hands[i].At), leg.Thigh.rotation * hands[i].Turn, turn * hand.Elbow);
                    HoldAt(hand, null);
                }

                break;
        }

        return FormattableString.Invariant($"{said} on a seat {seat:0.00} m high, its edge {edge:0.00} m ahead{(back is { } far ? FormattableString.Invariant($", its back {far:0.00} m behind") : "")}");
    }

    /// <summary>
    /// At a radio set on a table in front of her: the right hand on a knob of it, the left one on the table beside it. Null when there is
    /// no table there or nothing on it.
    /// </summary>
    private string AtSet(Hand right, Hand left, Func<float, float, float, float?> surface)
    {
        const float knob = 0.12f;
        if (FindRest(surface, 0.6f, 0.85f, new Vector3(-0.23f, 0f, 0.5f), true) is not { } top)
        {
            return null;
        }

        var front = 0.35f;
        while (front < 0.85f && !(surface(knob, front, top.y + 0.3f) > top.y + 0.08f))
        {
            front += 0.01f;
        }

        if (front >= 0.85f)
        {
            return null;
        }

        var turn = _root.rotation;
        Vector3 Way(float x, float y, float z) => turn * new Vector3(x, y, z);

        Put(right, _root.TransformPoint(new Vector3(knob + 0.04f, top.y + 0.118f, front - 0.155f)), Way(-0.2f, -0.12f, 1f), Way(-0.75f, -0.65f, 0f), Way(0.9f, -1f, -0.3f));
        Curl(right, 14f, 24f, 12f);
        Thumb(right, _root.TransformPoint(new Vector3(knob - 0.02f, top.y + 0.07f, front - 0.03f)));
        _dials = right;

        // Flat on the table, clear of the set: the first spot beside it with room for all of the hand
        var free = -0.2f;
        while (free > -0.36f && !Enumerable.Range(0, 7).All(i => Enumerable.Range(0, 9).All(j =>
                   surface(free - 0.06f + i * 0.02f, top.z + 0.02f + j * 0.02f, top.y + 0.3f) is { } h && Math.Abs(h - top.y) < 0.02f)))
        {
            free -= 0.01f;
        }

        Put(left, _root.TransformPoint(new Vector3(free - 0.015f, top.y + 0.05f, top.z)), Way(0.1f, -0.04f, 1f), Way(0f, -1f, -0.04f), Way(-0.7f, -1f, -0.3f));
        Curl(left, 3f, 4f, 2f);
        RestThumb(left, new Vector3(0.06f, 0.03f, 0.09f));
        return FormattableString.Invariant($" at a radio on a table {top.y:0.00} m high, {front:0.00} m ahead");
    }

    /// <summary>A little round with the knob, and a little back, and a while to listen.</summary>
    private void TurnKnob(float now, float dt)
    {
        if (_dials == null)
        {
            return;
        }

        if (now >= _dialChange)
        {
            _dialTo = Between(-16f, 16f);
            _dialChange = now + (_random.Next(3) == 0 ? Between(5f, 12f) : Between(0.8f, 2.2f));
        }

        _dial = Damp(_dial, _dialTo, ref _dialSpeed, 0.35f, 40f, dt);
    }

    /// <summary>
    /// Forward from her hips up, a little more from one part of her back to the next: how far each of the three is off upright (degrees).
    /// Her feet stay where they are.
    /// </summary>
    private void Bow(float low, float middle, float high)
    {
        var aside = _root.rotation * Vector3.right;
        Vector3 hips = (_right.Thigh.position + _left.Thigh.position) * 0.5f;
        var feet = new[] { _right, _left }.Select(leg => (Leg: leg, At: leg.Foot.position, leg.Foot.rotation, Knee: leg.Calf.position)).ToArray();
        foreach (var (bone, next, to) in new[] { (_pelvis, _spine, low), (_spine, _chest, middle), (_chest, _neck, high) })
        {
            var part = Quaternion.Inverse(_root.rotation) * (next.position - bone.position);
            Turn(bone, aside, to - MathF.Atan2(part.z, part.y) * Deg);
        }

        _pelvis.position += hips - (_right.Thigh.position + _left.Thigh.position) * 0.5f;
        foreach (var (leg, at, turn, knee) in feet)
        {
            Bend(leg.Thigh, leg.Calf, leg.Foot, at, knee - (leg.Thigh.position + at) * 0.5f);
            leg.Foot.rotation = turn;
        }
    }

    /// <summary>Her feet back where they stood, after her hips went somewhere else.</summary>
    private void StandOn()
    {
        foreach (var leg in new[] { _right, _left })
        {
            Bend(leg.Thigh, leg.Calf, leg.Foot, _root.TransformPoint(leg.At), _root.rotation * leg.Knee);
            leg.Foot.rotation = _root.rotation * leg.Turn;
        }
    }

    /// <summary>Her face turned so far to her right and so far up (degrees), as seen from the model.</summary>
    private void Face(float aside, float up)
    {
        var over = _root.rotation * Vector3.up;
        var more = aside - Faces().Aside;
        Turn(_neck, over, more * 0.4f);
        Turn(_head, over, more * 0.6f);
        var across = Quaternion.AngleAxis(aside, over) * _root.rotation * Vector3.right;
        more = Faces().Up - up;
        Turn(_neck, across, more * 0.4f);
        Turn(_head, across, more * 0.6f);
        Turn(_head, over, aside - Faces().Aside);
    }

    /// <summary>Her back at an angle: so many degrees forward of upright, from her hips to her neck.</summary>
    private void LeanTo(float degrees)
    {
        var back = _root.InverseTransformPoint(_neck.position) - _root.InverseTransformPoint((_right.Thigh.position + _left.Thigh.position) * 0.5f);
        var more = degrees - MathF.Atan2(back.z, back.y) * Deg;
        var hips = (_right.Thigh.position + _left.Thigh.position) * 0.5f;
        Pitch(more * 0.62f, more * 0.24f, more * 0.24f, _root.rotation * Vector3.right);
        _pelvis.position += hips - (_right.Thigh.position + _left.Thigh.position) * 0.5f;
    }

    /// <summary>The left arm on the arm of a sofa: the elbow on it beside her, or a little ahead, and the forearm and hand along the middle of it.</summary>
    private void RestArm(Hand left, Vector3 on, Func<float, float, float, float?> surface)
    {
        // The highest of it, and its middle so far ahead of her
        for (var ahead = -0.2f; ahead <= 0.2f; ahead += 0.04f)
        {
            on.y = Math.Max(on.y, surface(on.x, on.z + ahead, on.y + 0.08f) ?? 0f);
        }

        float Seen(float ahead)
        {
            var wide = Enumerable.Range(-15, 31).Select(i => on.x + i * 0.02f).Where(x => surface(x, ahead, on.y + 0.03f) > on.y - 0.03f).ToArray();
            return wide.Length > 0 ? wide.Average() : on.x;
        }

        // It runs straight, and in the corner the sofa's back is as high: so a line through what is clear of that
        var seen = Enumerable.Range(-8, 17).Select(i => (Off: i * 0.02f, X: Seen(on.z + i * 0.02f))).ToArray();
        float middle = seen.Average(s => s.X), slant = Math.Clamp(seen.Sum(s => s.Off * s.X) / seen.Sum(s => s.Off * s.Off), -0.4f, 0.4f);
        float Middle(float ahead) => middle + slant * (ahead - on.z);

        // Beside her or ahead, as far as her upper arm reaches; never behind her, or the shoulder looks pushed forward
        var shoulder = _root.InverseTransformPoint(left.Arm.position);
        float upper = (left.Fore.position - left.Arm.position).magnitude, lower = (left.Palm.position - left.Fore.position).magnitude;
        var elbow = new Vector3(0f, on.y + ElbowOver, shoulder.z);
        for (var ahead = 0f; ahead <= ElbowAhead; ahead += 0.005f)
        {
            elbow.z = shoulder.z + ahead;
            elbow.x = Middle(elbow.z);
            if ((elbow - shoulder).magnitude >= upper - 0.006f)
            {
                break;
            }
        }

        // Still not all of it: a little further out
        var (down, back) = (elbow.y - shoulder.y, elbow.z - shoulder.z);
        elbow.x = Math.Clamp(shoulder.x - MathF.Sqrt(Math.Max(0f, upper * upper - down * down - back * back)), elbow.x - 0.015f, elbow.x + 0.015f);
        var wrist = new Vector3(0f, on.y + WristOver, elbow.z + lower * 0.99f);
        wrist.x = Middle(wrist.z);
        wrist = elbow + (wrist - elbow).normalized * (lower * 0.999f);

        // The hand level, the fingers over the round of it
        var turn = _root.rotation;
        var along = (wrist - elbow).normalized;
        Put(left, _root.TransformPoint(wrist), turn * new Vector3(along.x, 0.02f, along.z), turn * new Vector3(0f, -1f, 0.02f), turn * (elbow - (shoulder + wrist) * 0.5f));
        Curl(left, 6f, 9f, 6f);
        RestThumb(left, new Vector3(0.055f, 0.032f, 0.09f));
    }

    /// <summary>
    /// Her weight to her left, from her hips up (degrees), that side turned so far back, and its shoulder so far back and up; the other shoulder back too. Her head stays upright.
    /// </summary>
    private void LeanAside(float over, float round, float shoulderBack, float shoulderUp, float otherBack)
    {
        Vector3 up = _root.rotation * Vector3.up, front = _root.rotation * Vector3.forward;
        foreach (var (bone, share) in new[] { (_spine, 0.55f), (_chest, 0.45f) })
        {
            Turn(bone, front, over * share);
            Turn(bone, up, -round * share);
        }

        Turn(_neck, front, -over * 0.4f);
        Turn(_head, front, -over * 0.45f);
        Turn(_leftCollar, up, -shoulderBack);
        Turn(_leftCollar, front, -shoulderUp);
        Turn(_rightCollar, up, otherBack);
    }

    /// <summary>A hand flat on its thigh, the fingers towards the knee and a little inwards.</summary>
    private void OnThigh(Hand hand, Leg leg, Vector3 aside)
    {
        var thigh = leg.Calf.position - leg.Thigh.position;
        var over = Vector3.Cross(thigh.normalized, aside).normalized;
        var reach = (hand.Fore.position - hand.Arm.position).magnitude + (hand.Palm.position - hand.Fore.position).magnitude;
        Vector3 On(float share) => leg.Thigh.position + thigh * share + over * (0.115f + Math.Max(0f, 0.52f - share) * 0.22f) + aside * (0.02f * hand.Sign);
        var share = 0.52f;
        while (share > 0.2f && (On(share) - hand.Arm.position).magnitude > reach * EasyReach)
        {
            share -= 0.02f;
        }

        Put(hand, On(share), Quaternion.LookRotation(thigh.normalized - aside * (0.3f * hand.Sign) - over * 0.12f, -over) * hand.Bone, _root.rotation * hand.Elbow);
        Curl(hand, 16f, 14f, 8f);
    }

    /// <summary>Sitting put together by hand, for when the animations aren't there.</summary>
    private string Sit(Hand right, Hand left, float seat, bool reads, Func<float, float, float, float?> surface)
    {
        var (edge, back) = Round(seat, surface);

        // Back against it, or a little forward over her legs
        var lean = back is { } far ? Math.Max(-24f, LeanBack(far)) : 9f;

        var turn = _root.rotation;
        Vector3 aside = turn * Vector3.right, up = turn * Vector3.up, ahead = turn * Vector3.forward;
        Square();
        Pitch(lean - 9f, 7f, 7f, aside);
        SetHips(new Vector3(0f, seat + HipsOverSeat, 0f));

        var foot = Math.Clamp(edge + 0.1f, 0.36f, 0.56f);
        SetLeg(_right, new Vector3(0.125f, Sole, foot - 0.03f), 13f, turn * new Vector3(0.12f, 1f, 0.6f));
        SetLeg(_left, new Vector3(-0.125f, Sole, foot + 0.05f), -10f, turn * new Vector3(-0.12f, 1f, 0.6f));

        _stands = false;
        if (reads)
        {
            HoldBook(right, left, seat, turn);
            _holding.Add(right);
            _holding.Add(left);
        }
        else
        {
            OnThigh(right, _right, aside);
            OnThigh(left, _left, aside);
            HoldAt(right, null);
            HoldAt(left, null);
        }

        return FormattableString.Invariant($"{(reads ? "reading" : "sitting")} on a seat {seat:0.00} m high, its edge {edge:0.00} m ahead{(back is { } b ? FormattableString.Invariant($", its back {b:0.00} m behind") : "")}; she leans {lean:0}");
    }

    /// <summary>
    /// An open book in front of her: a hand under each half of it, or only the right one, under the spine. The fingers are behind the cover,
    /// the lower edge is between them and the thumb, and the thumb lies on the page.
    /// </summary>
    private void HoldBook(Hand right, Hand left, float seat, Quaternion turn)
    {
        // High and fairly flat, the hands coming in from below and from the sides: so her forearms point the way her fingers do, and her wrists are straight
        const float tilt = 38f / Deg;
        var low = left == null ? 0.108f : 0.082f;
        var shoulders = _root.InverseTransformPoint((right.Arm.position + (left ?? right).Arm.position) * 0.5f);
        var middle = left == null
            ? new Vector3(0.05f, shoulders.y - 0.08f, shoulders.z + 0.38f)
            : new Vector3(0f, shoulders.y - 0.036f, shoulders.z + 0.38f);
        Vector3 pages = new(0f, MathF.Cos(tilt), -MathF.Sin(tilt)), top = new(0f, MathF.Sin(tilt), MathF.Cos(tilt));
        foreach (var hand in left == null ? new[] { right } : new[] { right, left })
        {
            var (out_, inwards, at) = (Vector3.right * hand.Sign, (left == null ? 25f : 28f) / Deg, left == null ? 0.015f : 0.112f);
            var fingers = top * MathF.Cos(inwards) - out_ * MathF.Sin(inwards);
            hand.Elbow = new Vector3(hand.Sign * (left == null ? 0.4f : 0.7f), -1f, -0.35f).normalized;
            hand.Spots.Add(middle + out_ * at - top * low - fingers * 0.092f - pages * 0.037f);
            hand.Turn = Quaternion.LookRotation(fingers, pages) * hand.Bone;
            Curl(hand, 2f, 7f, 6f);
            Hold(hand, turn);
            
            // The pages are thickest by the spine
            RestThumb(hand, left == null ? new Vector3(0.045f, 0.095f, 0.115f) : new Vector3(0.03f, 0.078f, 0.12f));
        }

        Held = (_root, middle, Quaternion.LookRotation(pages, top));
        _eyesDown = ReadDown;
    }

    // ---------- lying ----------

    private string LieDown(Hand right, Hand left, float bed, bool asleep, Func<float, float, float, float?> surface)
    {
        // Her feet point the way the place faces. Asleep she is on her right side.
        _lying = Quaternion.LookRotation(asleep ? Vector3.right : Vector3.up, -Vector3.forward);
        var pillow = new[] { -0.64f, -0.7f, -0.76f }.SelectMany(z => new[] { 0f, 0.1f, 0.2f }.Select(x => surface(asleep ? x + 0.08f : x - 0.1f, z, BedHigh + 0.1f))).Where(h => h >= bed - 0.1f).Select(h => h.Value)
            .DefaultIfEmpty(bed).Max();
        var said = FormattableString.Invariant($"{(asleep ? "asleep" : "lying")} on a bed {bed:0.00} m high, her head on {pillow:0.00} m");

        // What her weight presses down: rays stop a little over the blanket that is drawn
        bed -= Soft;
        pillow -= Soft + 0.015f;

        var turn = _root.rotation;
        Square();
        _pelvis.rotation = turn * _lying * Quaternion.Inverse(turn) * _pelvis.rotation;
        Vector3 aside = turn * _lying * Vector3.right, front = turn * _lying * Vector3.forward;
        Vector3 World(float x, float y, float z) => _root.TransformPoint(new Vector3(x, bed + y, z));
        Vector3 Way(float x, float y, float z) => turn * new Vector3(x, y, z);

        _stands = false;
        _lies = true;
        _sleeps = asleep;
        if (asleep)
        {
            // Half over onto her front, her back curved
            SetHips(new Vector3(0f, bed + HipsOnSide, 0f));
            Turn(_pelvis, Way(0f, 0f, 1f), -6f);
            Turn(_spine, front, 5f);
            Turn(_chest, front, 3f);
            Turn(_spine, aside, 15f);
            Turn(_chest, aside, 13f);
            Turn(_spine, Way(0f, 0f, 1f), -7f);
            Turn(_chest, Way(0f, 0f, 1f), -7f);
            RaiseHead(pillow + 0.055f, front, aside, 0f, 12f);

            // The knees drawn up, the upper one further than the other
            Bend(_right.Thigh, _right.Calf, _right.Foot, World(0.05f, 0.06f, 0.62f), Way(1f, 0f, 0.2f));
            Bend(_left.Thigh, _left.Calf, _left.Foot, World(0.25f, 0.085f, 0.5f), Way(1f, -0.32f, 0.1f));
            Turn(_right.Foot, aside, 26f);
            Turn(_left.Foot, aside, 18f);

            // One hand by the pillow in front of her face, the other on the blanket
            Put(right, World(0.31f, 0.1f, -0.62f), Way(-0.35f, 0.02f, -1f), Way(-0.6f, 0.8f, 0f), Way(1f, 0.4f, 1f));
            Curl(right, 26f, 30f, 16f);
            Put(left, World(0.36f, 0.055f, -0.3f), Way(0.55f, -0.08f, -0.85f), Way(0f, -1f, 0f), Way(0.2f, 1f, 0.9f));
            Curl(left, 16f, 20f, 12f);
        }
        else
        {
            SetHips(new Vector3(0f, bed + HipsOverBed, 0f));
            Turn(_spine, aside, 9f);
            Turn(_chest, aside, 5f);
            RaiseHead(pillow + 0.055f, aside, front, 26f, 0f);

            // One leg stretched out, the other knee up with the foot on the bed
            Bend(_right.Thigh, _right.Calf, _right.Foot, World(0.12f, 0.05f, 0.885f), Way(0.25f, 1f, 0f));
            Turn(_right.Foot, aside, 14f);
            Turn(_right.Foot, Way(0f, 0f, 1f), -14f);
            SetLeg(_left, new Vector3(-0.13f, bed + Sole - 0.01f, 0.56f), -8f, Way(-0.15f, 1f, 0.2f));

            Put(right, World(0.1f, 0.245f, -0.2f), Way(-1f, -0.03f, 0.25f), Way(0f, -1f, 0f), Way(1f, -0.15f, 0.2f));
            Curl(right, 14f, 14f, 8f);
            Put(left, World(-0.31f, 0.08f, 0.02f), Way(0.12f, -0.04f, 1f), Way(0.1f, -1f, 0f), Way(-1f, 0.3f, 0f));
            Curl(left, 12f, 14f, 8f);
        }

        // They stay there while she breathes
        HoldAt(right, null);
        HoldAt(left, null);

        return said;
    }

    /// <summary>
    /// Her head up (or down) to a height by bending her neck about a line of hers. <paramref name="keep"/>: how far of it her face goes along;
    /// <paramref name="nod"/>: and then so far forward about the other line.
    /// </summary>
    private void RaiseHead(float height, Vector3 bend, Vector3 other, float keep, float nod)
    {
        var (neck, head) = (_neck.localRotation, _head.localRotation);
        var best = Enumerable.Range(-45, 106).OrderBy(d =>
        {
            Turn(_neck, bend, d);
            var off = Math.Abs(_root.InverseTransformPoint(_head.position).y - height);
            _neck.localRotation = neck;
            return off + Math.Abs(d) * 0.0001f;
        }).First();
        Turn(_neck, bend, best);
        _head.localRotation = head;
        Turn(_head, bend, Math.Clamp(-best + keep, -40f, 40f));
        Turn(_head, other, nod);
    }

    // ---------- putting her together ----------

    /// <summary>Hips, shoulders and head all facing ahead: the game's "standing" has them turned to her right.</summary>
    private void Square()
    {
        var up = _root.rotation * Vector3.up;
        var back = Quaternion.Inverse(_root.rotation);
        float Off(Transform right, Transform left)
        {
            var line = back * (right.position - left.position);
            return MathF.Atan2(line.z, line.x) * Deg;
        }

        var hips = Off(_right.Thigh, _left.Thigh);
        Turn(_pelvis, up, hips);
        var shoulders = Off(_rightArm, _leftArm);
        Turn(_spine, up, shoulders * 0.5f);
        Turn(_chest, up, shoulders * 0.5f);
        Turn(_neck, up, -(hips + shoulders) * 0.4f);
        Turn(_head, up, -(hips + shoulders) * 0.6f);
    }

    /// <summary>Hips, back and chest bent forward so many degrees each, the head level again.</summary>
    private void Pitch(float hips, float back, float chest, Vector3 aside)
    {
        Turn(_pelvis, aside, hips);
        Turn(_spine, aside, back);
        Turn(_chest, aside, chest);
        Turn(_neck, aside, -(hips + back + chest) * 0.4f);
        Turn(_head, aside, -(hips + back + chest) * 0.6f);
    }

    /// <summary>The middle of her hips to a point, as seen from the model.</summary>
    private void SetHips(Vector3 at) => _pelvis.position += _root.TransformPoint(at) - (_right.Thigh.position + _left.Thigh.position) * 0.5f;

    /// <summary>A foot flat on something, the toes so many degrees to her right, the knee out towards <paramref name="knee"/>.</summary>
    private void SetLeg(Leg leg, Vector3 at, float toes, Vector3 knee)
    {
        // How the pose has the foot pointing: its bone lies along the foot, at a slant
        var foot = leg.Turn * (Quaternion.Inverse(leg.Foot.rotation) * (leg.Toe.position - leg.Foot.position));
        var now = MathF.Atan2(foot.x, foot.z) * Deg;
        Bend(leg.Thigh, leg.Calf, leg.Foot, _root.TransformPoint(at), knee);
        leg.Foot.rotation = _root.rotation * Quaternion.AngleAxis(toes - now, Vector3.up) * leg.Turn;
    }

    /// <summary>What she holds: at a place in the world now, and from here on wherever that bone goes.</summary>
    private void Hang(Transform on, Vector3 at, Quaternion turn) =>
        Held = (on, on.InverseTransformPoint(at), Quaternion.Inverse(on.rotation) * turn);

    private void Hold(Hand hand, Quaternion turn)
    {
        var on = hand.On == null ? _root : hand.On;
        turn = hand.On == null ? turn : on.rotation;
        Put(hand, on.TransformPoint(hand.Spots[0]), turn * hand.Turn, turn * hand.Elbow);
    }

    private void Put(Hand hand, Vector3 wrist, Vector3 fingers, Vector3 palm, Vector3 elbow)
    {
        hand.Elbow = Quaternion.Inverse(_root.rotation) * elbow.normalized;
        Put(hand, wrist, Quaternion.LookRotation(fingers, palm) * hand.Bone, elbow);
    }

    /// <summary>
    /// An arm with its wrist at a point, its hand turned so and the elbow out towards <paramref name="out"/>. The upper arm rolls so that
    /// the elbow folds the way elbows do, and the forearm shares the turn of the hand.
    /// </summary>
    private static void Put(Hand hand, Vector3 wrist, Quaternion palm, Vector3 @out)
    {
        Vector3 shoulder = hand.Arm.position, to = wrist - shoulder;
        float first = (hand.Fore.position - shoulder).magnitude, second = (hand.Palm.position - hand.Fore.position).magnitude;
        var reach = Math.Clamp(to.magnitude, Math.Abs(first - second) + 0.005f, (first + second) * 0.998f);
        var line = to.normalized;
        var along = (first * first - second * second + reach * reach) / (2f * reach);
        var bow = MathF.Sqrt(Math.Max(0f, first * first - along * along));
        var upper = (line * along + (@out - line * Vector3.Dot(@out, line)).normalized * bow).normalized;
        hand.Arm.rotation = Quaternion.LookRotation(upper, line * reach - upper * first) * Quaternion.Inverse(Quaternion.LookRotation(hand.Along, hand.Fold));
        hand.Fore.rotation = Quaternion.FromToRotation(hand.Palm.position - hand.Fore.position, shoulder + line * reach - hand.Fore.position) * hand.Fore.rotation;

        // As much of the hand's turn as is about the forearm itself: a third of it at the wrist, the rest on the way there
        var axis = (hand.Palm.position - hand.Fore.position).normalized;
        var turned = palm * Quaternion.Inverse(hand.Palm.rotation);
        var about = 2f * MathF.Atan2(turned.x * axis.x + turned.y * axis.y + turned.z * axis.z, turned.w) * Deg;
        about = (about % 360f + 540f) % 360f - 180f;
        foreach (var bone in hand.Between)
        {
            Turn(bone, axis, about / 3f);
        }

        hand.Palm.rotation = palm;
    }

    /// <summary>The fingers bent so many degrees at each joint, a little more towards the little one.</summary>
    private static void Curl(Hand hand, float first, float second, float third)
    {
        foreach (var finger in hand.Fingers.Where(f => f.Number > 1))
        {
            var bent = finger.Bent(first + 2f * (finger.Number - 2), second + 2f * (finger.Number - 2), third);
            for (var i = 0; i < finger.Bones.Length; i++)
            {
                finger.Bones[i].localRotation = bent[i];
            }
        }
    }

    /// <summary>The thumb's tip to a point in the world, or as near as it gets.</summary>
    private static void Thumb(Hand hand, Vector3 at)
    {
        if (hand.Fingers.FirstOrDefault(f => f.Number == 1) is not { } thumb)
        {
            return;
        }

        var bent = Point(thumb, hand.Palm.InverseTransformPoint(at));
        for (var i = 0; i < thumb.Bones.Length; i++)
        {
            thumb.Bones[i].localRotation = bent[i];
        }
    }

    /// <summary>
    /// The thumb's tip as near to a point as a thumb gets: towards its own side, off the palm and along the fingers (metres from the wrist).
    /// Its first bone keeps to where people have it.
    /// </summary>
    private static void RestThumb(Hand hand, Vector3 at)
    {
        if (hand.Fingers.FirstOrDefault(f => f.Number == 1) is not { } thumb)
        {
            return;
        }

        var to = Quaternion.Inverse(hand.Bone) * new Vector3(at.x * hand.Sign, at.y, at.z);
        var way = thumb.Still[0] * thumb.At[1].normalized;
        Quaternion[] best = null;
        var off = float.MaxValue;
        for (var aside = 0.08f; aside <= 0.6f; aside += 0.04f)
        {
            for (var over = 0f; over <= 0.75f; over += 0.05f)
            {
                var along = 1f - aside * aside - over * over;
                if (along < 0.3f)
                {
                    continue;
                }

                var root = Quaternion.FromToRotation(way, Quaternion.Inverse(hand.Bone) * new Vector3(aside * hand.Sign, over, MathF.Sqrt(along))) * thumb.Still[0];
                for (var bend = 0f; bend <= 40f; bend += 5f)
                {
                    var bent = thumb.Bent(0f, bend * 0.8f, bend);
                    bent[0] = root;
                    var far = (thumb.Tip(bent) - to).magnitude + 0.0001f * Math.Abs(bend - 18f);
                    if (far < off)
                    {
                        (off, best) = (far, bent);
                    }
                }
            }
        }

        for (var i = 0; i < best.Length; i++)
        {
            thumb.Bones[i].localRotation = best[i];
        }
    }

    /// <summary>Each frame, over everything else: the hands that stay where they are, and the mug.</summary>
    private void HoldOwn(Quaternion turn, Vector3 side)
    {
        foreach (var hand in _holding)
        {
            Hold(hand, turn);
        }

        if (_dials != null)
        {
            Turn(_dials.Palm, (_dials.Palm.position - _dials.Fore.position).normalized, _dial);
        }

        if (_hasMug && _mug > 0.001f)
        {
            // The forearm up, the hand turned back so that nothing is spilt
            Turn(_rightHand.Fore, side, -MugLift * _mug);
            Turn(_rightHand.Palm, side, MugLift * _mug);
        }
    }
}
