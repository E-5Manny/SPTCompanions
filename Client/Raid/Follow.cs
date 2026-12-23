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
/// SAIN's combat (20), so any fight wins and she stays near the player otherwise. Overwatch (21, just over
/// SAIN's combat): an enemy she knows of but doesn't see, and the player not pushing: she takes a spot near the
/// player with a line of sight to where it was, and watches it; the moment she sees it SAIN's combat shoots.
/// Far: a layer above them (23, under SAIN's extract at 24), so she breaks off and catches up when the player has gone on.
/// BigBrain is needed: without it she isn't asked for at all. The numbers are first guesses, to tune in game.
/// </summary>
internal static class Follow
{
    internal const string BigBrainGuid = "xyz.drakia.bigbrain";
    internal const int ClosePriority = 19;
    internal const int OverwatchPriority = 21;
    internal const int FarPriority = 23;
    internal const int TaskPriority = 26;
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
            CompanionsPlugin.Log.LogInfo($"Rhea in raid: follow layers added to {string.Join(", ", Brains)} ({ClosePriority}, overwatch {OverwatchPriority}, {FarPriority}, orders {TaskPriority}, getting up {RecoverPriority}).");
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
            BrainManager.AddCustomLayer(typeof(OverwatchLayer), brains, OverwatchPriority);
            BrainManager.AddCustomLayer(typeof(CatchUpLayer), brains, FarPriority);
            BrainManager.AddCustomLayer(typeof(TaskLayer), brains, TaskPriority);
            BrainManager.AddCustomLayer(typeof(RecoverLayer), brains, RecoverPriority);
        }

        internal static string Logic(BotOwner bot) => BrainManager.GetActiveLogic(bot)?.GetType().Name ?? "none";
    }

    /// <summary>
    /// An enemy she knows of: where it is or was last known, if that was within the last <paramref name="within"/>
    /// seconds and somewhere sensible (not the map's origin, not far across the map).
    /// </summary>
    internal static bool KnowsEnemy(BotOwner bot, float within, out Vector3 place, out float age)
    {
        place = default;
        var known = Along.EnemyPlace(bot, out age);
        var main = Along.Main;

        // An enemy the player marked counts as known while the mark is fresh, unless she knows of one more lately
        if (Command.FreshMark(out var marked, out var markAge) && markAge <= within
            && (!known.HasValue || known.Value == Vector3.zero || age > markAge))
        {
            place = marked;
            age = markAge;
            return true;
        }

        if (!known.HasValue || main == null || age > within || known.Value == Vector3.zero
            || Vector3.Distance(known.Value, main.Position) > 250f)
        {
            return false;
        }

        place = known.Value;
        return true;
    }

    /// <summary>
    /// What overwatch keeps her eyes on: an enemy she knows of (within 30 s), or else the spot the player told her to
    /// watch. <paramref name="enemy"/> says which.
    /// </summary>
    internal static bool WatchPlace(BotOwner bot, out Vector3 place, out float age, out bool enemy)
    {
        enemy = KnowsEnemy(bot, 30f, out place, out age);
        if (enemy)
        {
            return true;
        }

        if (Command.Watching)
        {
            place = Command.Spot;
            age = 0f;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Where to point her eyes and gun to watch a place: along the direction to it, well out (20 m at least), and not
    /// steeply up or down. Aiming at a point a metre or two away she twitched up and down: each small turn of her
    /// body moved where she aims from enough to swing the angle back (seen with Watch there, 2026-12-21).
    /// </summary>
    internal static Vector3 LookOut(BotOwner bot, Vector3 place)
    {
        var eye = bot.Position + Vector3.up * 1.5f;
        var toward = place - eye;
        var distance = toward.magnitude;
        if (distance < 0.1f)
        {
            return place;
        }

        toward /= distance;
        toward.y = Mathf.Clamp(toward.y, -0.45f, 0.45f);
        return eye + toward.normalized * Mathf.Max(distance, 20f);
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
    // Even in a fight she breaks off past this: she fights at the player's side, not on her own
    private const float StartAt = 30f;
    private const float StopAt = 12f;
    // An enemy seen this recently still counts as in sight (sight flickers in a fight; she flipped between
    // fighting and coming back every few frames)
    private const float SeenFor = 3f;
    private float _seenAt = -100f;
    // She stays at the player's back: a short leash whenever no enemy is known
    private const float LeashAt = 10f;
    private const float LeashTo = 4f;
    // With an enemy known (seen or not) she may fight about 20 m from the player (the user's number): only past
    // this does she break off and come back
    private const float FightAt = 25f;
    private const float KnownFor = 30f;
    // When the player falls back from a fight she goes with them, to their side
    private const float BackAt = 6f;
    private const float BackTo = 3f;
    // Holding a spot she fights within about 10 m of it (the user's choice): past this she goes back to it
    private const float SpotAt = 12f;
    private const float SpotBackTo = 4f;
    private bool _far;
    private bool _leash;
    private bool _back;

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

        // An enemy in sight is hers to fight where she stands; anything else, she comes back first
        if (Follow.SeesEnemy(BotOwner))
        {
            _seenAt = Time.time;
        }

        // Regroup: back to the player whatever is going on (23 is over SAIN's fight, 20)
        if (Command.Regrouping)
        {
            _far = true;
            _leash = _back = false;
            return true;
        }

        // Holding a spot: back to it when a fight has drawn her off it, never to the player
        if (Command.Holding)
        {
            var fromSpot = Vector3.Distance(BotOwner.Position, Command.Spot);
            _far = _far ? fromSpot > SpotBackTo : fromSpot > SpotAt;
            _leash = _back = false;
            return _far;
        }

        var engaged = Time.time - _seenAt < SeenFor;
        var knows = Follow.KnowsEnemy(BotOwner, KnownFor, out var place, out _);
        // Told to watch a spot she may take a post further out than the quiet leash allows
        var known = engaged || knows || Command.Watching;
        _far = _far ? distance > StopAt : distance > (known ? FightAt : StartAt);
        _leash = !known && (_leash ? distance > LeashTo : distance > LeashAt);
        // The player pulling back from a fight takes her with them: in the Scav base the user fell back inside
        // and she stayed out in the snow, crouched, taking a sniper's rounds
        _back = knows && Along.PlayerFallsBack(place) && (_back ? distance > BackTo : distance > BackAt);
        return _far || _leash || _back;
    }

    public override Action GetNextAction() => new Action(typeof(FollowLogic),
        Command.Regrouping ? "regroup" : Command.Holding ? "back to her spot" : _far ? "catch up" : _back ? "fall back" : "leash");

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
    private const float SpotArrive = 1.2f;
    private const float SpotLeave = 3f;
    // Regrouping she runs the whole way, and doesn't run out of breath doing it
    private const float RegroupRun = 4f;
    private const float RegroupKeepUp = 6f;
    private const float RunFrom = 12f;
    private const float KeepUpFrom = 15f;
    private int _toppedUp;

    private const float HoldPose = 0.7f;
    private const float WatchClear = 8f;
    private const float WatchFar = 150f;
    private const int WatchDirections = 12;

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

    // Cut off: no way at all from her to the player on the bots' map (she spawned with them inside a Factory boiler
    // whose hole the bots' map has no way through, 2026-12-22). After a while she joins them, out of their sight if she
    // can be; while they watch her, only after longer. Static, so a switch between her two follow layers keeps the count.
    private const float CutOffFrom = 4f;
    private const float CutOffShort = 2.5f;
    private const float CutOffWait = 6f;
    private const float CutOffWaitSeen = 20f;
    private static float _cutOffFrom = -1f;
    private bool _routeShort;
    private float _shortBy;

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
        // Holding a spot, the spot is where she goes and stays; otherwise the player
        var hold = Command.Holding;
        var distance = hold ? Vector3.Distance(BotOwner.Position, Command.Spot) : Vector3.Distance(BotOwner.Position, main.Position);
        _moving = _moving ? distance > (hold ? SpotArrive : Arrive) : distance > (hold ? SpotLeave : Leave);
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

        if (!Command.Holding)
        {
            Route(main, now);
            if (CutOff(main, distance, now))
            {
                return;
            }
        }

        if (!Command.Holding && !Command.Regrouping && WaitHere(main, distance, now))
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

        var target = Command.Holding ? Command.Spot : Behind(main);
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
            CompanionsPlugin.Log.LogInfo($"Rhea in raid: {(Command.Holding ? $"going to her spot, {distance:0.0} m off" : $"{(Command.Regrouping ? "regrouping" : "following")}, {distance:0.0} m from you")}"
                + (_route >= 0f ? $" ({_route:0} m on foot)" : "") + $", path {_path}, "
                + $"{(BotOwner.Mover.IsMoving ? "moving" : "NOT MOVING")} ({covered:0.0} m/s since the last line), {Legs()}"
                + (_toppedUp > 0 ? $", stamina topped up {_toppedUp} time(s)" : "") + ".");
            _toppedUp = 0;
        }

        BotOwner.SetPose(1f);
        BotOwner.SetTargetMoveSpeed(1f);
        var sprint = Command.Regrouping ? distance > RegroupRun
            : Command.Holding ? distance > RunFrom
            : distance > RunFrom || (main.IsSprintEnabled && distance > Leave);
        if (sprint)
        {
            KeepUp(distance, Command.Regrouping ? RegroupKeepUp : KeepUpFrom);
        }

        BotOwner.Sprint(sprint);
        BotOwner.Steering.LookToMovingDirection();
    }

    /// <summary>
    /// Running to catch up, she doesn't run out of breath: a bot's stamina is the game's own, and with her kit's
    /// weight it ran out, so she fell 37 m behind a sprinting player at a walk. Only when she is well behind.
    /// </summary>
    private void KeepUp(float distance, float from)
    {
        if (distance < from)
        {
            return;
        }

        try
        {
            var stamina = BotOwner.GetPlayer.Physical.Stamina;
            if (stamina.NormalValue < 0.5f)
            {
                stamina.UpdateStamina(stamina.TotalCapacity);
                _toppedUp++;
            }
        }
        catch (Exception ex)
        {
            Along.TraceOnce($"couldn't keep her stamina up: {ex.Message}");
        }
    }

    /// <summary>For the log: whether she is sprinting, her stamina and how her weight holds her back.</summary>
    private string Legs()
    {
        try
        {
            var player = BotOwner.GetPlayer;
            var physical = player.Physical;
            return $"sprint {(BotOwner.Mover.Sprinting ? "wanted" : "not wanted")} and {(player.IsSprintEnabled ? "on" : "off")}, "
                + $"stamina {physical.Stamina.Current:0}/{(float)physical.Stamina.TotalCapacity:0}, "
                + $"overweight {physical.Overweight:0.00} (sprint {physical.SprintOverweight:0.00})";
        }
        catch (Exception ex)
        {
            return $"legs unknown ({ex.GetType().Name})";
        }
    }

    /// <summary>
    /// Whether she should wait where she is rather than walk: the way to the player is far longer than the straight
    /// line (round a building, because they went through a gap the bots' map doesn't join), and they are close.
    /// Worked out every 2 s from her own path to the spot she would walk to.
    /// </summary>
    private bool WaitHere(Player main, float distance, float now)
    {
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
    /// Her way to the spot she walks to, every 2 s: its length, and whether it ends short of the spot (the game's
    /// path finder gives a partial path when the spot can't be reached; Waypoints makes it accept those).
    /// </summary>
    private void Route(Player main, float now)
    {
        if (now < _nextRoute)
        {
            return;
        }

        _nextRoute = now + 2f;
        _route = -1f;
        var target = Behind(main);
        // The game's own first try at her path (what GoToPoint walks; Waypoints patches it), so this
        // measures the way she would really take, doors included, not a path of our own.
        if (BotPathFinderCorePoints.FindPath(BotOwner.Position, target, out var corners) && corners != null && corners.Length > 0)
        {
            _route = Length(corners);
            _shortBy = Vector3.Distance(corners[corners.Length - 1], target);
            _routeShort = _shortBy > CutOffShort;
        }
        else
        {
            _shortBy = Vector3.Distance(BotOwner.Position, target);
            _routeShort = true;
        }
    }

    /// <summary>
    /// When there is no way to the player at all, she joins them: put beside them (the spot she is brought in at),
    /// after <see cref="CutOffWait"/> s out of their sight, or after <see cref="CutOffWaitSeen"/> s if they keep her
    /// in view. A long way round is not cut off: that is <see cref="WaitHere"/>'s.
    /// </summary>
    private bool CutOff(Player main, float distance, float now)
    {
        if (!_routeShort || distance < CutOffFrom)
        {
            if (_cutOffFrom >= 0f)
            {
                Doors.Line(BotOwner, $"there is a way to you again ({distance:0.0} m)", always: true);
            }

            _cutOffFrom = -1f;
            return false;
        }

        if (_cutOffFrom < 0f)
        {
            _cutOffFrom = now;
            Doors.Line(BotOwner, $"no way from her to you on the bots' map (her path ends {_shortBy:0.0} m short, "
                + $"{distance:0.0} m from you); she joins you if it stays so", always: true);
        }

        var waited = now - _cutOffFrom;
        if (waited < CutOffWait)
        {
            return false;
        }

        var seen = Along.SeenBy(main, BotOwner.GetPlayer);
        if (seen && waited < CutOffWaitSeen)
        {
            return false;
        }

        try
        {
            var to = Along.Beside(main);
            var from = BotOwner.Position;
            BotOwner.Mover.Stop();
            BotOwner.Mover.Teleport(to);
            _cutOffFrom = -1f;
            _routeShort = false;
            _nextPath = 0f;
            _nextRoute = 0f;
            _through.Clear();
            _progressAt = now;
            _progressPos = to;
            Doors.Line(BotOwner, $"cut off for {waited:0} s: she joins you ({Vector3.Distance(from, to):0.0} m, "
                + $"{(seen ? "while you could see her" : "out of your sight")}), {Vector3.Distance(to, main.Position):0.0} m from you", always: true);
            return true;
        }
        catch (Exception ex)
        {
            _cutOffFrom = now;
            Along.TraceOnce($"couldn't bring her to you: {ex.Message}");
            return false;
        }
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
        // Holding a spot on her own she keeps low; with the player she matches their pose
        BotOwner.SetPose(Command.Holding ? HoldPose : Mathf.Clamp(main.PoseLevel, 0.3f, 1f));

        // An enemy she knows of (the player's fight, a shot heard) is where she looks first; then a spot she was
        // told to watch
        if (Follow.WatchPlace(BotOwner, out var enemy, out _, out _))
        {
            BotOwner.Steering.LookToPoint(Follow.LookOut(BotOwner, enemy + Vector3.up * 1.2f));
            return;
        }

        if (_watch == Vector3.zero || Time.time >= _nextWatch)
        {
            _watch = Watch(main, _watch);
            _nextWatch = Time.time + UnityEngine.Random.Range(3f, 6f);
        }

        BotOwner.Steering.LookToPoint(BotOwner.Position + Vector3.up * 1.5f + _watch * 20f);
    }

    /// <summary>
    /// A direction to watch, scouting for trouble: the long sightlines round her, where a threat far off shows up.
    /// Twelve directions measured out to 150 m; the longer the view the likelier she looks down it; the way the
    /// player is looking counts for less (they have it), and she doesn't look the same way twice running.
    /// </summary>
    private Vector3 Watch(Player main, Vector3 last)
    {
        var holding = Command.Holding;
        var looking = main.LookDirection;
        looking.y = 0f;
        if (looking.sqrMagnitude < 0.01f)
        {
            looking = main.Transform.forward;
            looking.y = 0f;
        }

        looking = looking.sqrMagnitude < 0.01f ? Vector3.forward : looking.normalized;
        var eye = BotOwner.Position + Vector3.up * 1.5f;
        var weights = new float[WatchDirections];
        var directions = new Vector3[WatchDirections];
        var total = 0f;
        var offset = UnityEngine.Random.Range(0f, 360f / WatchDirections);
        for (var i = 0; i < WatchDirections; i++)
        {
            var direction = Quaternion.Euler(0f, offset + i * 360f / WatchDirections, 0f) * Vector3.forward;
            var room = Physics.Raycast(eye, direction, out var hit, WatchFar, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ? hit.distance : WatchFar;
            var weight = room < WatchClear ? 0f : room * room;
            if (holding)
            {
                // On a spot of her own: mostly the way she was set to face (away from the player, or the way they
                // faced when they sent her), the rest of the time any long view round her
                if (Vector3.Angle(direction, Command.Facing) <= 60f)
                {
                    weight *= 3f;
                }
            }
            else if (Vector3.Angle(direction, looking) <= 40f)
            {
                weight *= 0.25f;
            }

            if (last != Vector3.zero && Vector3.Angle(direction, last) < 20f)
            {
                weight *= 0.2f;
            }

            directions[i] = direction;
            weights[i] = weight;
            total += weight;
        }

        if (total <= 0f)
        {
            return holding ? Command.Facing : -looking;
        }

        var pick = UnityEngine.Random.value * total;
        for (var i = 0; i < WatchDirections; i++)
        {
            pick -= weights[i];
            if (pick <= 0f)
            {
                return directions[i];
            }
        }

        return directions[WatchDirections - 1];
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

/// <summary>
/// Overwatch: an enemy she knows of but doesn't see (heard, or the player's fight), and the player isn't pushing
/// toward it. She takes a spot near the player with a clear line to where it was, crouches and watches it, so she
/// is the one who sees it first; SAIN's combat (20, under this) shoots the moment she does. Off when she has just
/// been hit or is under fire (SAIN's cover takes her), and while the player pushes (she pushes with them).
/// </summary>
internal class OverwatchLayer : CustomLayer
{
    private const float KnownFor = 30f;
    // Sight flickers in a fight: an enemy seen this recently is still SAIN's to shoot
    private const float SeenFor = 2f;
    // After a hit she is SAIN's to get to cover and patch up (its medical class now hears the hits): overwatch
    // stays off this long
    private const float HitFor = 15f;
    private float _seenAt = -100f;
    private bool _lined;
    private float _nextLine;

    public OverwatchLayer(BotOwner botOwner, int priority)
        : base(botOwner, priority)
    {
    }

    public override string GetName() => "RheaOverwatch";

    public override bool IsActive()
    {
        var active = Check(out var why);
        if (active != _lined && CompanionsPlugin.RaidTrace.Value && Along.IsHer(BotOwner) && Time.time >= _nextLine)
        {
            _lined = active;
            _nextLine = Time.time + 1.5f;
            CompanionsPlugin.Log.LogInfo($"Rhea in raid: overwatch {(active ? "on" : "off")}: {why}.");
        }

        return active;
    }

    private bool Check(out string why)
    {
        why = "";
        if (!CompanionsPlugin.RaidFollow.Value || !Along.IsHer(BotOwner) || float.IsInfinity(Follow.Distance(BotOwner)))
        {
            why = "not following";
            return false;
        }

        if (Command.Holding || Command.Regrouping)
        {
            why = Command.Holding ? "she holds her spot" : "she is regrouping on you";
            return false;
        }

        if (Follow.SeesEnemy(BotOwner))
        {
            _seenAt = Time.time;
        }

        if (Time.time - _seenAt < SeenFor)
        {
            why = "she sees the enemy; SAIN's fight shoots";
            return false;
        }

        if (!Follow.KnowsEnemy(BotOwner, KnownFor, out var place, out var age))
        {
            if (Command.Watching)
            {
                why = $"you told her to watch a spot {Vector3.Distance(Along.Main.Position, Command.Spot):0} m from you";
                return !HitLately();
            }

            why = "no enemy known";
            return false;
        }

        try
        {
            var memory = BotOwner.Memory;
            if (memory != null && ((memory.LastTimeHit > 0f && Time.time - memory.LastTimeHit < HitFor) || memory.IsUnderFire))
            {
                why = "she's been hit or is under fire; SAIN's cover";
                return false;
            }
        }
        catch
        {
            // No memory yet: carry on
        }

        // 2026-12-23, the user: pushing a RUAF squad she trailed 5 m behind, saw nothing and never fired. While the
        // player pushes she moves up beside them (never past them) to a spot that sees the enemy; once she sees
        // them, SAIN's fight shoots.
        OverwatchLogic.Pushing = !Command.Watching && Along.PlayerLeads(place);
        why = OverwatchLogic.Pushing
            ? $"you're pushing; she moves up beside you to get a line on them ({Vector3.Distance(Along.Main.Position, place):0} m from you)"
            : $"enemy last known {Vector3.Distance(Along.Main.Position, place):0} m from you, {age:0} s ago";
        return true;
    }

    private bool HitLately()
    {
        try
        {
            var memory = BotOwner.Memory;
            return memory != null && ((memory.LastTimeHit > 0f && Time.time - memory.LastTimeHit < HitFor) || memory.IsUnderFire);
        }
        catch
        {
            return false;
        }
    }

    public override Action GetNextAction() => new Action(typeof(OverwatchLogic), "overwatch");

    public override bool IsCurrentActionEnding() => false;
}

/// <summary>Takes a spot near the player with a line of sight to the enemy's last known place, crouches and watches it.</summary>
internal class OverwatchLogic : CustomLogic
{
    // How far from the player her post may be: near first, never past the fight range
    private static readonly float[] Rings = { 3f, 6f, 9f, 12f };
    private const int RingDirections = 12;
    private const float MaxFromPlayer = 15f;
    private const float RunFrom = 10f;

    // While the player pushes: beside them, level or behind, never nearer the enemy than they are
    internal static bool Pushing;
    private static readonly float[] PushRings = { 2.5f, 4f, 6f };
    private const float PushMaxFromPlayer = 7f;
    private const float PushRunFrom = 4f;

    private Vector3 _post;
    // Watching a real enemy's place, not only a spot the player pointed at
    private bool _real = true;
    private bool _hasPost;
    private bool _clear;
    private bool _crouch;
    private Vector3 _pickedFor;
    private Vector3 _pickedAt;
    private bool _pickedPushing;
    private float _nextPick;
    private float _nextPath;
    private readonly NavMeshPath _path = new NavMeshPath();

    public OverwatchLogic(BotOwner botOwner)
        : base(botOwner)
    {
    }

    public override void Start()
    {
        BotOwner.PatrollingData?.Pause();
        _hasPost = false;
        _nextPick = 0f;
        _nextPath = 0f;
    }

    public override void Stop()
    {
        BotOwner.PatrollingData?.Unpause();
        BotOwner.Sprint(false);
    }

    public override void Update(CustomLayer.ActionData data)
    {
        var main = Along.Main;
        if (main == null || !Follow.WatchPlace(BotOwner, out var enemy, out _, out var real))
        {
            return;
        }

        _real = real;

        SoftHooks.ReleaseSain(BotOwner);
        var now = Time.time;
        var pushing = Pushing && real;
        var moved = pushing ? 6f : 25f;
        if (!_hasPost || pushing != _pickedPushing || now >= _nextPick || (main.Position - _pickedAt).sqrMagnitude > moved
            || (enemy - _pickedFor).sqrMagnitude > 25f)
        {
            _pickedPushing = pushing;
            Pick(main, enemy);
            _nextPick = now + (pushing ? 1.5f : 4f);
            _nextPath = 0f;
        }

        var look = Follow.LookOut(BotOwner, enemy + Vector3.up * 1.2f);
        var away = Vector3.Distance(BotOwner.Position, _post);
        if (away > 1f)
        {
            try
            {
                BotOwner.DoorOpener.UpdateDoorInteractionStatus();
            }
            catch
            {
                // As in her following: the door opener is the game's
            }

            if (Doors.Busy(BotOwner))
            {
                BotOwner.Sprint(false);
                return;
            }

            if (now >= _nextPath)
            {
                _nextPath = now + (pushing ? 1f : 2f);
                BotOwner.GoToPoint(_post, true, 0.8f, false, false);
            }

            var run = away > (pushing ? PushRunFrom : RunFrom);
            BotOwner.SetPose(1f);
            BotOwner.SetTargetMoveSpeed(1f);
            BotOwner.Sprint(run);
            if (run)
            {
                BotOwner.Steering.LookToMovingDirection();
            }
            else
            {
                // Walking the last few metres she keeps her eyes, and her gun, on where the enemy was
                BotOwner.Steering.LookToPoint(look);
            }

            return;
        }

        if (BotOwner.Mover.HasPathAndNoComplete)
        {
            BotOwner.Mover.Stop();
        }

        BotOwner.Sprint(false);
        // Pushing she stays on her feet, ready to move on with the player
        BotOwner.SetPose(pushing ? 1f : _clear && _crouch ? 0.6f : _clear ? 1f : 0.8f);
        BotOwner.Steering.LookToPoint(look);
    }

    /// <summary>
    /// Her post, near the player (within 12 m where she stands, or on rings of 3 to 12 m round them, on their floor and
    /// their side of any wall): one that sees the enemy's place, best with something solid in front at waist height
    /// (a rock, a wall, a car) so she crouches behind it and shoots over it, and close to where she is. With none that
    /// sees, the spot whose view gets furthest toward it.
    /// </summary>
    // An open post (nothing solid in front) only against an enemy this near
    private const float OpenWithin = 50f;

    private void Pick(Player main, Vector3 enemy)
    {
        _pickedFor = enemy;
        _pickedAt = main.Position;
        var target = enemy + Vector3.up * 1.2f;
        if (!NavMesh.SamplePosition(main.Position, out var mine, 2f, NavMesh.AllAreas))
        {
            _post = BotOwner.Position;
            _hasPost = true;
            _clear = false;
            _crouch = false;
            return;
        }

        var here = BotOwner.Position;
        var pushing = _pickedPushing;
        var rings = pushing ? PushRings : Rings;
        var maxFrom = pushing ? PushMaxFromPlayer : MaxFromPlayer;
        var playerToEnemy = Vector3.Distance(main.Position, enemy);
        var candidates = new List<(Vector3 spot, float score, bool crouch, bool covered, string how)>();
        var bestPartial = here;
        var bestReach = -1f;
        if (pushing)
        {
            // With no spot that sees them, the fallback is beside the player, not wherever she stands
            bestPartial = Beside(main, enemy, mine.position) ?? here;
        }

        void Consider(Vector3 spot, float ring, string how)
        {
            if (pushing && Vector3.Distance(spot, enemy) < playerToEnemy - 0.5f)
            {
                // Never nearer the enemy than the player: they take point
                return;
            }

            var crouch = Sees(spot, 1.1f, target, out var reach);
            var stand = crouch || Sees(spot, 1.5f, target, out reach);
            if (!stand)
            {
                if (reach > bestReach)
                {
                    bestReach = reach;
                    bestPartial = spot;
                }

                return;
            }

            var covered = Covered(spot, target);
            if (_real && !pushing && !covered && Vector3.Distance(spot, enemy) > OpenWithin)
            {
                // A far rifle (a Scav marksman at 80 m) outshoots her in the open: watch from cover or not at all
                return;
            }

            var score = Vector3.Distance(here, spot) + ring * 0.3f + (covered ? 0f : 6f) + (crouch ? 0f : 2f);
            candidates.Add((spot, score, crouch, covered, how));
        }

        if (Vector3.Distance(here, main.Position) <= (pushing ? PushMaxFromPlayer : MaxFromPlayer * 0.6f))
        {
            Consider(here, Vector3.Distance(here, main.Position), "where she stands");
        }

        var offset = UnityEngine.Random.Range(0f, 360f / RingDirections);
        foreach (var ring in rings)
        {
            for (var i = 0; i < RingDirections; i++)
            {
                var spot = main.Position + Quaternion.Euler(0f, offset + i * 360f / RingDirections, 0f) * Vector3.forward * ring;
                if (NavMesh.SamplePosition(spot, out var hit, 1.5f, NavMesh.AllAreas)
                    && Mathf.Abs(hit.position.y - mine.position.y) <= 1f
                    && Vector3.Distance(hit.position, main.Position) <= maxFrom)
                {
                    Consider(hit.position, ring, $"{ring:0.#} m ring");
                }
            }
        }

        // The path test is the costly one: only the best few are walked out
        candidates.Sort((a, b) => a.score.CompareTo(b.score));
        var tried = 0;
        foreach (var c in candidates)
        {
            if (tried++ >= 8)
            {
                break;
            }

            if ((c.spot - here).sqrMagnitude < 1f || OnTheirSide(mine.position, c.spot))
            {
                _crouch = c.crouch;
                Chosen(c.spot, true, main, c.how + (c.covered ? ", cover in front" : ", in the open") + (c.crouch ? "" : ", standing to see"));
                return;
            }
        }

        _crouch = false;
        Chosen(bestPartial, false, main, pushing ? "no clear line yet; beside you" : "no clear line; the best view toward it");
    }

    /// <summary>A NavMesh spot 3 m to one side of the player, square to the enemy, on their floor and their side of walls.</summary>
    private Vector3? Beside(Player main, Vector3 enemy, Vector3 mine)
    {
        var toward = enemy - main.Position;
        toward.y = 0f;
        if (toward.sqrMagnitude < 0.01f)
        {
            return null;
        }

        var side = Vector3.Cross(Vector3.up, toward.normalized);
        // Her own side of the player first, so she doesn't cross their line of fire
        if (Vector3.Dot(BotOwner.Position - main.Position, side) < 0f)
        {
            side = -side;
        }

        foreach (var s in new[] { side, -side })
        {
            if (NavMesh.SamplePosition(main.Position + s * 3f, out var hit, 1.5f, NavMesh.AllAreas)
                && Mathf.Abs(hit.position.y - mine.y) <= 1f && OnTheirSide(mine, hit.position))
            {
                return hit.position;
            }
        }

        return null;
    }

    private void Chosen(Vector3 post, bool clear, Player main, string how)
    {
        var moved = !_hasPost || (post - _post).sqrMagnitude > 1f || clear != _clear;
        _post = post;
        _clear = clear;
        _hasPost = true;
        if (moved && CompanionsPlugin.RaidTrace.Value)
        {
            CompanionsPlugin.Log.LogInfo($"Rhea in raid: overwatch: post {Vector3.Distance(post, main.Position):0.0} m from you "
                + $"({how}), {(clear ? "sightline" : "no sightline")} to {(_real ? "the enemy's last place" : "the spot you pointed at")} {Vector3.Distance(post, _pickedFor):0} m off.");
        }
    }

    /// <summary>
    /// A clear line from that eye height at the spot to the target, and how far the view gets when not. A hit near
    /// the place (the enemy's own cover, the building they are in) counts as clear: 1.5 m, or 6% of the way when far.
    /// </summary>
    private static bool Sees(Vector3 spot, float height, Vector3 target, out float reach)
    {
        var eye = spot + Vector3.up * height;
        var toward = target - eye;
        var length = toward.magnitude;
        if (length < 0.5f)
        {
            reach = length;
            return true;
        }

        if (Physics.Raycast(eye, toward / length, out var hit, length, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            reach = hit.distance;
            return hit.distance >= length - Mathf.Max(1.5f, length * 0.06f);
        }

        reach = length;
        return true;
    }

    /// <summary>Something solid between the spot and the enemy at waist height, within 2.5 m: cover to shoot over.</summary>
    private static bool Covered(Vector3 spot, Vector3 target)
    {
        var low = spot + Vector3.up * 0.55f;
        var toward = target - low;
        toward.y = Mathf.Clamp(toward.y, -toward.magnitude * 0.3f, toward.magnitude * 0.3f);
        return Physics.Raycast(low, toward.normalized, out var hit, 2.5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
               && hit.distance > 0.3f;
    }

    /// <summary>On the player's side of any wall: joined to where they stand by a path hardly longer than the straight line.</summary>
    private bool OnTheirSide(Vector3 from, Vector3 spot) =>
        NavMesh.CalculatePath(from, spot, NavMesh.AllAreas, _path)
        && _path.status == NavMeshPathStatus.PathComplete
        && Along.Length(_path) <= Vector3.Distance(from, spot) * 1.5f + 1f;
}
