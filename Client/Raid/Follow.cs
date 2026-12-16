using System;
using System.Collections.Generic;
using BepInEx.Bootstrap;
using DrakiaXYZ.BigBrain.Brains;
using EFT;
using EFT.Interactive;
using UnityEngine;
using UnityEngine.AI;

namespace SPTCompanions.Client.Raid;

/// <summary>
/// Her following, as BigBrain layers on the PMC brains, active only for her. Close: a layer just under
/// SAIN's combat (20), so any fight wins and she stays near the player otherwise. Far: a layer above it
/// (23, under SAIN's extract at 24), so she breaks off and catches up when the player has gone on.
/// BigBrain is needed: without it she isn't asked for at all. The numbers are first guesses, to tune in game.
/// </summary>
internal static class Follow
{
    internal const string BigBrainGuid = "xyz.drakia.bigbrain";
    internal const int ClosePriority = 19;
    internal const int FarPriority = 23;
    internal const int RecoverPriority = 95;

    private static readonly List<string> Brains = new List<string> { "PmcUsec", "PmcBear", "PMC" };

    internal static bool Ready { get; private set; }

    internal static string Missing { get; private set; } = "BigBrain isn't loaded";

    internal static void Register()
    {
        if (!Chainloader.PluginInfos.ContainsKey(BigBrainGuid))
        {
            CompanionsPlugin.Log.LogInfo("Rhea in raid: BigBrain isn't loaded, so she can't follow you; she won't come on raids.");
            return;
        }

        try
        {
            Layers.Add(Brains);
            Ready = true;
            Missing = null;
            CompanionsPlugin.Log.LogInfo($"Rhea in raid: follow layers added to {string.Join(", ", Brains)} ({ClosePriority}, {FarPriority}, getting up {RecoverPriority}).");
        }
        catch (Exception ex)
        {
            Missing = $"BigBrain's layers couldn't be added ({ex.Message})";
            CompanionsPlugin.Log.LogWarning($"Rhea in raid: {Missing}");
        }
    }

    /// <summary>She isn't asked for at all when something she needs to come safely is missing.</summary>
    internal static void Disable(string why)
    {
        Ready = false;
        Missing = why;
        CompanionsPlugin.Log.LogWarning($"Rhea in raid: she won't come on raids: {why}.");
    }

    /// <summary>She has an enemy in sight right now (SAIN keeps the game's goal enemy up to date).</summary>
    internal static bool SeesEnemy(BotOwner bot)
    {
        try
        {
            var enemy = bot?.Memory?.GoalEnemy;
            return enemy != null && enemy.IsVisible;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>The action her brain is running (SAIN's SearchAction, our FollowLogic, ...), for the log.</summary>
    internal static string ActionName(BotOwner bot)
    {
        if (!Ready || bot == null)
        {
            return "?";
        }

        try
        {
            return Layers.Logic(bot);
        }
        catch (Exception ex)
        {
            return $"? ({ex.GetType().Name})";
        }
    }

    // Kept apart so nothing of BigBrain's is touched unless it is loaded
    private static class Layers
    {
        internal static void Add(List<string> brains)
        {
            BrainManager.AddCustomLayer(typeof(StayCloseLayer), brains, ClosePriority);
            BrainManager.AddCustomLayer(typeof(CatchUpLayer), brains, FarPriority);
            BrainManager.AddCustomLayer(typeof(RecoverLayer), brains, RecoverPriority);
        }

        internal static string Logic(BotOwner bot) => BrainManager.GetActiveLogic(bot)?.GetType().Name ?? "none";
    }

    /// <summary>How far she is from the player, or infinity when either is gone.</summary>
    internal static float Distance(BotOwner bot)
    {
        var main = Along.Main;
        if (main == null || bot == null || !main.HealthController.IsAlive)
        {
            return float.PositiveInfinity;
        }

        return Vector3.Distance(bot.Position, main.Position);
    }
}

/// <summary>Whenever nothing more pressing is on: stay with the player.</summary>
internal class StayCloseLayer : CustomLayer
{
    public StayCloseLayer(BotOwner botOwner, int priority)
        : base(botOwner, priority)
    {
    }

    public override string GetName() => "RheaStayClose";

    public override bool IsActive() => CompanionsPlugin.RaidFollow.Value && Along.IsHer(BotOwner) && Along.Main != null && !float.IsInfinity(Follow.Distance(BotOwner));

    public override Action GetNextAction() => new Action(typeof(FollowLogic), "stay close");

    public override bool IsCurrentActionEnding() => false;
}

/// <summary>Just patched up: she lies where she fell for a few seconds before anything else (above every SAIN layer).</summary>
internal class RecoverLayer : CustomLayer
{
    public RecoverLayer(BotOwner botOwner, int priority)
        : base(botOwner, priority)
    {
    }

    public override string GetName() => "RheaGettingUp";

    public override bool IsActive() => Along.IsHer(BotOwner) && Time.time < Along.RecoverUntil;

    public override Action GetNextAction() => new Action(typeof(RecoverLogic), "getting up");

    public override bool IsCurrentActionEnding() => false;
}

/// <summary>Prone, still, looking at the player; up again when it ends.</summary>
internal class RecoverLogic : CustomLogic
{
    public RecoverLogic(BotOwner botOwner)
        : base(botOwner)
    {
    }

    public override void Start()
    {
        Along.Trace("she lies there a moment");
        try
        {
            BotOwner.BotLay.IsLay = true;
        }
        catch (Exception ex)
        {
            Along.Trace($"couldn't lay her down: {ex.Message}");
        }
    }

    public override void Stop()
    {
        Along.Trace("she gets up");
        try
        {
            BotOwner.BotLay.IsLay = false;
        }
        catch (Exception ex)
        {
            Along.Trace($"couldn't get her up: {ex.Message}");
        }
    }

    public override void Update(CustomLayer.ActionData data)
    {
        SoftHooks.ReleaseSain(BotOwner);
        if (BotOwner.Mover.HasPathAndNoComplete)
        {
            BotOwner.Mover.Stop();
        }

        BotOwner.Sprint(false);
        var main = Along.Main;
        if (main != null)
        {
            BotOwner.Steering.LookToPoint(main.Position + Vector3.up * 1.4f);
        }
    }
}

/// <summary>
/// She breaks off and comes back to the player: always when they have gone on far without her, and, as a
/// leash, when a fight has drawn her away while she can't see anyone to shoot (SAIN's search and rush walk a
/// bot to where it last heard the enemy: alone, she would keep going and leave the player behind).
/// </summary>
internal class CatchUpLayer : CustomLayer
{
    private const float StartAt = 45f;
    private const float StopAt = 15f;
    // She is the medic and stays at the player's back: a short leash whenever no enemy is in her sight
    private const float LeashAt = 10f;
    private const float LeashTo = 4f;
    private bool _far;
    private bool _leash;

    public CatchUpLayer(BotOwner botOwner, int priority)
        : base(botOwner, priority)
    {
    }

    public override string GetName() => "RheaCatchUp";

    public override bool IsActive()
    {
        if (!CompanionsPlugin.RaidFollow.Value || !Along.IsHer(BotOwner))
        {
            return false;
        }

        var distance = Follow.Distance(BotOwner);
        if (float.IsInfinity(distance))
        {
            _far = _leash = false;
            return false;
        }

        _far = _far ? distance > StopAt : distance > StartAt;

        // An enemy in sight is hers to fight where she stands; anything else, she comes back first
        var engaged = Follow.SeesEnemy(BotOwner);
        _leash = !engaged && (_leash ? distance > LeashTo : distance > LeashAt);
        return _far || _leash;
    }

    public override Action GetNextAction() => new Action(typeof(FollowLogic), _far ? "catch up" : "leash");

    public override bool IsCurrentActionEnding() => false;
}

/// <summary>
/// Walks (or runs) to a spot just behind the player; there, holds and keeps watch: every few seconds a new
/// direction, mostly behind and beside the player (the ground they aren't facing), and open ground rather than a wall.
/// </summary>
internal class FollowLogic : CustomLogic
{
    private const float Arrive = 3f;
    private const float Leave = 5.5f;
    private const float RunFrom = 12f;

    private const float WatchClear = 8f;

    // Where she keeps watch, as angles from the way the player's body faces: behind and the flanks first
    private static readonly float[] WatchAngles = { 180f, 145f, -145f, 110f, -110f, 70f, -70f };

    private bool _moving;
    private bool _traced;
    private Vector3 _watch;
    private float _nextWatch;
    private float _nextPath;
    private Vector3 _lastTarget = Vector3.positiveInfinity;
    private NavMeshPathStatus _path = NavMeshPathStatus.PathComplete;
    private float _nextLine;
    private bool _lined;
    private Vector3 _linePos;
    private float _lineAt;
    private bool _atDoor;
    private float _doorFrom;
    private bool _walking;
    private Vector3 _progressPos;
    private float _progressAt;
    private float _nextUnstick;
    private readonly Queue<Vector3> _through = new Queue<Vector3>();
    private float _throughUntil;
    private float _throughStep;
    private float _nextRoute;
    private float _route = -1f;
    private bool _waiting;
    private bool _goingRound;
    private float _waitFrom;
    private readonly NavMeshPath _routePath = new NavMeshPath();
    private Vector3 _behind;
    private float _nextBehind = -1f;

    // How long she may stand still before she deals with a door herself, and how long the game's own door work may stall
    private const float Stuck = 2.5f;
    private const float DoorStall = 6f;

    // The long way round: when the only way to the player is much longer than the straight line (they crawled through
    // a gap the bots' map has no way through), she waits where she is while they are close, and goes round only when
    // they have moved on, or after a while.
    private const float WaitWithin = 15f;
    private const float RoundFactor = 2.5f;
    private const float RoundExtra = 12f;
    private const float WaitAtMost = 20f;

    public FollowLogic(BotOwner botOwner)
        : base(botOwner)
    {
    }

    public override void Start()
    {
        Along.Trace("her follow orders start");
        BotOwner.PatrollingData?.Pause();
        _moving = false;
        _nextPath = 0;
        _walking = false;
        _atDoor = false;
        _through.Clear();
        _waiting = false;
        _goingRound = false;
        _nextRoute = 0f;
        _nextBehind = -1f;
    }

    public override void Stop()
    {
        BotOwner.PatrollingData?.Unpause();
        BotOwner.Sprint(false);
    }

    public override void Update(CustomLayer.ActionData data)
    {
        var main = Along.Main;
        if (main == null)
        {
            return;
        }

        SoftHooks.ReleaseSain(BotOwner);
        var distance = Vector3.Distance(BotOwner.Position, main.Position);
        _moving = _moving ? distance > Arrive : distance > Leave;
        if (!_traced)
        {
            _traced = true;
            Along.Trace($"her first follow step: {(_moving ? "moving" : "holding")}, {distance:0.0} m from you");
        }

        if (_moving)
        {
            Move(main, distance);
        }
        else
        {
            Hold(main);
        }
    }

    private void Move(Player main, float distance)
    {
        var now = Time.time;
        if (!_walking)
        {
            // Setting off again: progress is counted from here, not from when she last stood still
            _walking = true;
            _progressPos = BotOwner.Position;
            _progressAt = now;
        }

        if ((BotOwner.Position - _progressPos).sqrMagnitude > 0.25f)
        {
            _progressPos = BotOwner.Position;
            _progressAt = now;
        }

        // The game's own walking nodes ask the door opener every frame: it finds a door on her path, walks her to
        // its handle, opens it (or closes a leaf that is in the way) and steps her through.
        try
        {
            BotOwner.DoorOpener.UpdateDoorInteractionStatus();
        }
        catch (Exception ex)
        {
            Along.Trace($"the door opener threw: {ex.Message}");
        }

        if (Doors.Busy(BotOwner))
        {
            // Hands off while the game works the door: a new path, a sprint or a look of ours would undo its steps
            // (that is how she stood at a door opening and closing it before).
            BotOwner.Sprint(false);
            if (!_atDoor)
            {
                _atDoor = true;
                _doorFrom = now;
                Doors.Line(BotOwner, $"the game is taking her through a door, {distance:0.0} m from you");
            }

            if (now - _progressAt > DoorStall && now - _doorFrom > DoorStall)
            {
                Doors.Line(BotOwner, $"the game's door work stalled for {now - _progressAt:0} s; she does it herself", always: true);
                Doors.Release(BotOwner);
                _atDoor = false;
                StartDoorway(distance);
            }

            return;
        }

        if (_atDoor)
        {
            _atDoor = false;
            _nextPath = 0f;
        }

        if (_through.Count > 0)
        {
            Through(now);
            return;
        }

        if (WaitHere(main, distance, now))
        {
            Hold(main);
            return;
        }

        if (now - _progressAt > Stuck && now >= _nextUnstick)
        {
            _nextUnstick = now + Stuck;
            StartDoorway(distance);
            if (_through.Count > 0 || Doors.Busy(BotOwner))
            {
                return;
            }

            _nextPath = 0f;
        }

        var target = Behind(main);
        if (now >= _nextPath || (target - _lastTarget).sqrMagnitude > 4f)
        {
            _nextPath = now + 2f;
            _lastTarget = target;
            _path = BotOwner.GoToPoint(target, true, 1.5f, false, false);
        }

        // With the detailed log on: how her walk back goes, every few seconds (the fight log is quiet in our layers)
        if (CompanionsPlugin.RaidTrace.Value && now >= _nextLine)
        {
            var covered = !_lined ? 0f : Vector3.Distance(BotOwner.Position, _linePos) / Mathf.Max(0.1f, now - _lineAt);
            _lined = true;
            _linePos = BotOwner.Position;
            _lineAt = now;
            _nextLine = now + 3f;
            CompanionsPlugin.Log.LogInfo($"Rhea in raid: following, {distance:0.0} m from you"
                + (_route >= 0f ? $" ({_route:0} m on foot)" : "") + $", path {_path}, "
                + $"{(BotOwner.Mover.IsMoving ? "moving" : "NOT MOVING")} ({covered:0.0} m/s since the last line).");
        }

        BotOwner.SetPose(1f);
        BotOwner.SetTargetMoveSpeed(1f);
        BotOwner.Sprint(distance > RunFrom || (main.IsSprintEnabled && distance > Leave));
        BotOwner.Steering.LookToMovingDirection();
    }

    /// <summary>
    /// Whether she should wait where she is rather than walk: the way to the player is far longer than the straight
    /// line (round a building, because they went through a gap the bots' map doesn't join), and they are close.
    /// Worked out every 2 s from her own path to the spot she would walk to.
    /// </summary>
    private bool WaitHere(Player main, float distance, float now)
    {
        if (now >= _nextRoute)
        {
            _nextRoute = now + 2f;
            _route = -1f;
            // The game's own first try at her path (what GoToPoint walks; Waypoints patches it), so this
            // measures the way she would really take, doors included, not a path of our own.
            if (BotPathFinderCorePoints.FindPath(BotOwner.Position, Behind(main), out var corners) && corners != null)
            {
                _route = Length(corners);
            }
        }

        var straight = Vector3.Distance(BotOwner.Position, Behind(main));
        var roundabout = _route >= 0f && distance < WaitWithin
            && _route > Mathf.Max(straight * RoundFactor, straight + RoundExtra);
        if (!roundabout)
        {
            if (_waiting)
            {
                Doors.Line(BotOwner, $"she stops waiting ({distance:0.0} m from you, "
                    + (_route >= 0f ? $"{_route:0} m on foot" : "no path") + ")", always: true);
            }

            _waiting = false;
            _goingRound = false;
            return false;
        }

        if (_goingRound)
        {
            return false;
        }

        if (!_waiting)
        {
            _waiting = true;
            _waitFrom = now;
            Doors.Line(BotOwner, $"the way to you is {_route:0} m round for {straight:0.0} m straight; she waits here", always: true);
        }

        if (now - _waitFrom < WaitAtMost)
        {
            return true;
        }

        // Waited long enough: round she goes, and doesn't stop to wait again until the way is short once more
        Doors.Line(BotOwner, $"she has waited {now - _waitFrom:0} s; she goes round ({_route:0} m)", always: true);
        _waiting = false;
        _goingRound = true;
        return false;
    }

    /// <summary>
    /// She has stood still with somewhere to go: if a door is beside her, she deals with it herself. A shut one she
    /// opens through the game's own door code (which then walks her through); an open one she walks straight
    /// through, to a point on its near side and then one past it, not by a path (a path is what stopped there).
    /// </summary>
    private void StartDoorway(float distance)
    {
        _through.Clear();
        var link = Doors.Nearest(BotOwner, 3f);
        if (link == null)
        {
            Doors.Line(BotOwner, $"stuck {Time.time - _progressAt:0} s, {distance:0.0} m from you, and no door near her; a new path", always: true);
            return;
        }

        var door = link.Door;
        Doors.Line(BotOwner, $"stuck {Time.time - _progressAt:0} s by a door ({Doors.Describe(BotOwner, link)}), {distance:0.0} m from you", always: true);
        if (door.DoorState == EDoorState.Shut && door.Operatable)
        {
            if (Doors.Open(BotOwner, link))
            {
                Doors.Line(BotOwner, "she opens it herself", always: true);
                _progressAt = Time.time;
                return;
            }
        }
        else if (door.DoorState == EDoorState.Locked)
        {
            Doors.Line(BotOwner, "it's locked; she looks for another way", always: true);
            return;
        }

        // Open (or it wouldn't open for her): straight through the doorway
        var side = Vector3.Cross(link.Open2 - link.Open1, Vector3.up);
        side.y = 0f;
        if (side.sqrMagnitude < 0.0001f)
        {
            return;
        }

        side = side.normalized;
        var a = Doors.OnGround(link.MidOpen + side * 0.8f);
        var b = Doors.OnGround(link.MidOpen - side * 0.8f);
        var nearFirst = (BotOwner.Position - a).sqrMagnitude < (BotOwner.Position - b).sqrMagnitude;
        _through.Enqueue(nearFirst ? a : b);
        _through.Enqueue(nearFirst ? b : a);
        _throughUntil = Time.time + 6f;
        _throughStep = -1f;
        _progressAt = Time.time;
        Doors.Line(BotOwner, "she walks straight through the doorway", always: true);
    }

    private void Through(float now)
    {
        var point = _through.Peek();
        var flat = point - BotOwner.Position;
        flat.y = 0f;
        if (flat.sqrMagnitude < 0.16f || now > _throughUntil)
        {
            _through.Dequeue();
            _throughStep = -1f;
            if (_through.Count == 0)
            {
                Doors.Line(BotOwner, now > _throughUntil ? "the doorway took too long; back to her path" : "through the doorway", always: true);
                _nextPath = 0f;
                _progressAt = now;
            }

            return;
        }

        if (_throughStep < 0f || now >= _throughStep)
        {
            // A straight walk, no path: the doorway is the part the path couldn't manage
            _throughStep = now + 1f;
            BotOwner.Mover.GoToPointNoWay(point);
        }

        BotOwner.SetPose(1f);
        BotOwner.SetTargetMoveSpeed(1f);
        BotOwner.Sprint(false);
        BotOwner.Steering.LookToPoint(point + Vector3.up * 1.4f);
    }

    private void Hold(Player main)
    {
        _walking = false;
        _through.Clear();
        if (Doors.Busy(BotOwner))
        {
            // Let the game finish a door it started on; she stops after (unless it has hung)
            if (!_atDoor)
            {
                _atDoor = true;
                _doorFrom = Time.time;
            }
            else if (Time.time - _doorFrom > 10f)
            {
                Doors.Release(BotOwner);
                _atDoor = false;
            }

            return;
        }

        _atDoor = false;

        if (BotOwner.Mover.HasPathAndNoComplete)
        {
            BotOwner.Mover.Stop();
        }

        BotOwner.Sprint(false);
        BotOwner.SetPose(Mathf.Clamp(main.PoseLevel, 0.3f, 1f));
        if (_watch == Vector3.zero || Time.time >= _nextWatch)
        {
            _watch = Watch(main);
            _nextWatch = Time.time + UnityEngine.Random.Range(4f, 9f);
        }

        BotOwner.Steering.LookToPoint(BotOwner.Position + Vector3.up * 1.5f + _watch * 20f);
    }

    /// <summary>A direction to watch: one of the angles behind or beside the player, at random among those with open ground.</summary>
    private Vector3 Watch(Player main)
    {
        var facing = main.Transform.forward;
        facing.y = 0f;
        if (facing.sqrMagnitude < 0.01f)
        {
            facing = Vector3.forward;
        }

        facing.Normalize();
        var eye = BotOwner.Position + Vector3.up * 1.5f;
        // Two times in three behind first; otherwise from an angle at random
        var start = UnityEngine.Random.value < 0.66f ? 0 : UnityEngine.Random.Range(0, WatchAngles.Length);
        var best = Vector3.zero;
        var bestRoom = -1f;
        for (var i = 0; i < WatchAngles.Length; i++)
        {
            var direction = Quaternion.Euler(0f, WatchAngles[(start + i) % WatchAngles.Length], 0f) * facing;
            var room = Physics.Raycast(eye, direction, out var hit, 40f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ? hit.distance : 40f;
            if (room >= WatchClear)
            {
                return direction;
            }

            if (room > bestRoom)
            {
                bestRoom = room;
                best = direction;
            }
        }

        return best == Vector3.zero ? -facing : best;
    }

    /// <summary>
    /// The spot she walks to: a couple of metres behind the player, if it is on their side of any wall or fence
    /// (joined to where they stand by a path hardly longer than the straight line, on their floor); otherwise
    /// the player's own spot. A spot through a wall sent her round the building to reach it. Worked out four
    /// times a second.
    /// </summary>
    private Vector3 Behind(Player main)
    {
        var now = Time.time;
        if (now < _nextBehind)
        {
            return _behind;
        }

        _nextBehind = now + 0.25f;
        if (!NavMesh.SamplePosition(main.Position, out var mine, 2f, NavMesh.AllAreas))
        {
            return _behind = main.Position;
        }

        var spot = main.Position - main.Transform.forward * 2f + main.Transform.right * 0.8f;
        if (NavMesh.SamplePosition(spot, out var hit, 2f, NavMesh.AllAreas)
            && Mathf.Abs(hit.position.y - mine.position.y) < 1f
            && NavMesh.CalculatePath(mine.position, hit.position, NavMesh.AllAreas, _routePath)
            && _routePath.status == NavMeshPathStatus.PathComplete
            && Along.Length(_routePath) <= Vector3.Distance(mine.position, hit.position) * 1.5f + 1f)
        {
            return _behind = hit.position;
        }

        return _behind = mine.position;
    }

    private static float Length(Vector3[] corners)
    {
        var length = 0f;
        for (var i = 1; i < corners.Length; i++)
        {
            length += Vector3.Distance(corners[i - 1], corners[i]);
        }

        return length;
    }
}
