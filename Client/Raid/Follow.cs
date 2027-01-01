using System;
using System.Collections.Generic;
using BepInEx.Unity.IL2CPP;
using DrakiaXYZ.BigBrain.Brains;
using EFT;
using EFT.Interactive;
using UnityEngine;
using UnityEngine.AI;

namespace SPTCompanions.Client.Raid;

/// <summary>
/// Her following, as BigBrain layers on the PMC brains, active only for her. Close: just under whatever does the
/// fighting, so any fight wins and she stays near the player otherwise. Far: just over it, so she breaks off and
/// catches up when the player has gone on. BigBrain is needed: without it she isn't asked for at all.
///
/// The fighting is SAIN's when it is there (its combat layer is at 20, its extract at 24) and the game's own when it
/// isn't (a USEC PMC's brain: fight requests 70, PmcUsec 60, AssaultHaveEnemy 50; below those only things she has
/// no use for with the player around: peaceful requests 30, pursuit 25, patrols under 10).
/// </summary>
internal static class Follow
{
    internal const string BigBrainGuid = "xyz.drakia.bigbrain";
    internal const string SainGuid = "me.sol.sain";

    private static bool WithSain => IL2CPPChainloader.Instance.Plugins.ContainsKey(SainGuid);

    private static int ClosePriority => WithSain ? 19 : 45;
    private static int FarPriority => WithSain ? 23 : 65;
    private static int WatchPriority => WithSain ? 21 : 64;

    private static readonly List<string> Brains = new List<string> { "PmcUsec", "PmcBear", "PMC" };

    internal static bool Ready { get; private set; }

    internal static string Missing { get; private set; } = "BigBrain isn't loaded";

    internal static void Register()
    {
        if (!IL2CPPChainloader.Instance.Plugins.ContainsKey(BigBrainGuid))
        {
            CompanionsPlugin.Log.LogInfo("Rhea in raid: BigBrain isn't loaded, so she can't follow you; she won't come on raids.");
            return;
        }

        try
        {
            Layers.Add(Brains);
            Ready = true;
            Missing = null;
CompanionsPlugin.Log.LogInfo($"Rhea in raid: follow layers added to {string.Join(", ", Brains)} (close {ClosePriority}, far {FarPriority}; {(WithSain ? "SAIN does the fighting" : "no SAIN, so the game's own bots' fighting")}).");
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

    private static float _sawAt = -100f;

    /// <summary>She has an enemy in sight right now (SAIN keeps the game's goal enemy up to date).</summary>
    internal static bool SeesEnemy(BotOwner bot)
    {
        try
        {
            var enemy = bot?.Memory?.GoalEnemy;
            if (enemy == null || !enemy.IsVisible)
            {
                return false;
            }

            _sawAt = Time.time;
            return true;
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
#if RHEA_FIGHTS
            // Between the two: over the fighting (SAIN's at 20), so an enemy she can't see is watched for and not walked after
            BrainManager.AddCustomLayer(typeof(OverwatchLayer), brains, WatchPriority);
#endif
#if RHEA_ORDERS
            // Over her following and SAIN's fighting, under SAIN's grenades and flashes; getting up is over everything
            BrainManager.AddCustomLayer(typeof(TaskLayer), brains, WithSain ? 26 : 68);
            BrainManager.AddCustomLayer(typeof(RecoverLayer), brains, 95);
#endif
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
    /// What overwatch keeps her eyes on: the spot the player told her to watch, or else an enemy she knows of (within
    /// 30 s). <paramref name="enemy"/> says which. Told to watch, she used to turn to any enemy she had only heard of, or
    /// the one the player was shooting at, so in a fight the order did nothing (2027-01-01). Now only one she saw herself
    /// a moment ago, or one the player marked after the order, comes before the spot.
    /// </summary>
    internal static bool WatchPlace(BotOwner bot, out Vector3 place, out float age, out bool enemy)
    {
        enemy = KnowsEnemy(bot, 30f, out place, out age);
        if (!Command.Watching || (enemy && (Time.time - _sawAt < SawFor || Command.MarkedSince)))
        {
            return enemy;
        }

        enemy = false;
        place = Command.Spot;
        age = 0f;
        return true;
    }

    // One who ducked out of her sight this recently still has her eyes
    private const float SawFor = 6f;

    /// <summary>Where to point her eyes for what <see cref="WatchPlace"/> gave: an enemy's chest, or the very spot the player pointed at.</summary>
    internal static Vector3 EyesOn(BotOwner bot, Vector3 place, bool enemy) =>
        LookOut(bot, enemy ? place + Vector3.up * 1.2f : Command.SpotEyes);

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

    /// <summary>
    /// As one of our orders ends and a fight begins. The bot's own patrol stays paused for the whole raid: unpausing
    /// it sends the bot to its next patrol point, and she has none, so on 5.0 the game threw there and BigBrain never
    /// finished the switch (seen 2026-12-30, each time she went from following to fighting).
    /// </summary>
    internal static void HandOver(BotOwner bot)
    {
        bot.Sprint(false);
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

        // Regroup: back to the player whatever is going on (this layer is over the fighting)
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
        // (told to watch a spot she keeps near them anyway, with her eyes on it)
        _back = knows && !Command.Watching && Along.PlayerFallsBack(place) && (_back ? distance > BackTo : distance > BackAt);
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
    private const float CutOffWait = 4f;
    private const float CutOffWaitSeen = 12f;
    private static float _cutOffFrom = -1f;

    // Near them with no way there, she goes as near as the map takes her. The game would send her by its own points
    // about the map instead, wherever those are (46 m off and back, 2026-12-31). Further off that is still the best there is.
    private const float NearestWithin = 40f;

    // Going the long way round, or stuck on her way: she joins them too, once she is out of their sight this long
    private const float RoundUnseen = 5f;
    private const float StuckFor = 8f;
    private const float StuckLeast = 1.5f;
    private Vector3 _stuckPos;
    private float _stuckAt;
    private float _unseenFrom = -1f;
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
        _stuckAt = Time.time;
        _unseenFrom = -1f;
        _nextRoute = 0f;
        _nextBehind = -1f;
    }

    public override void Stop()
    {
        Follow.HandOver(BotOwner);
    }

    public override void Update(CustomLayer.ActionData data)
    {
        var main = Along.Main;
        if (main == null)
        {
            return;
        }

        Sain.Release(BotOwner);
        // Holding a spot, the spot is where she goes and stays; otherwise the player
        var hold = Command.Holding;
        var distance = hold ? Vector3.Distance(BotOwner.Position, Command.Spot) : Vector3.Distance(BotOwner.Position, main.Position);
        _moving = _moving ? distance > (hold ? SpotArrive : Arrive) : distance > (hold ? SpotLeave : Leave);
        // Her path may end a little further off than that (3.3 m, seen 2026-12-31): then she is there too. She used to stand
        // "stuck" for as long as the player stayed put, looking whichever way she had last walked.
        if (_moving && !hold && _walking && distance <= Leave && Time.time - _progressAt > 1f)
        {
            _moving = false;
        }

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
            _stuckPos = BotOwner.Position;
            _stuckAt = now;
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
            if (CutOff(main, distance, now) || LeftBehind(main, distance, now))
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
        if (!Command.Holding && _routeShort && distance < NearestWithin)
        {
            if (!NearestTo(target, out target))
            {
                // As near as she gets: she waits there, watching, until there is a way or she joins them
                Hold(main);
                return;
            }
        }
        if (now >= _nextPath || (target - _lastTarget).sqrMagnitude > 4f)
        {
            _nextPath = now + 2f;
            _lastTarget = target;
            _path = Crossings.GoTo(BotOwner, target, 1.5f);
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

        var sprint = Command.Regrouping ? distance > RegroupRun
            : Command.Holding ? distance > RunFrom
            : distance > RunFrom || (main.IsSprintEnabled && distance > Leave);
        if (sprint)
        {
            KeepUp(distance, Command.Regrouping ? RegroupKeepUp : KeepUpFrom);
        }

        Crossings.Walk(BotOwner, sprint);
        // Running she looks where she goes. Walking in a fight she keeps her eyes, and her gun, on it: coming back to the
        // player she used to turn her back on the enemy.
        if (!sprint && Fight(FightEyes, out var fight))
        {
            BotOwner.Steering.LookToPoint(fight);
        }
        else
        {
            BotOwner.Steering.LookToMovingDirection();
        }
    }

    // Walking, only a fight this recent keeps her eyes off her way
    private const float FightEyes = 12f;

    /// <summary>Where the fight is, if there is one: an enemy she knows of (the player's target before one she has only heard), else the way the player is shooting.</summary>
    private bool Fight(float within, out Vector3 look)
    {
        if (Follow.WatchPlace(BotOwner, out var place, out var age, out var enemy) && age <= within)
        {
            look = Follow.EyesOn(BotOwner, place, enemy);
            return true;
        }

        if (!Command.Holding && Along.YourAim(out var aim))
        {
            // Beside them, so the same way they shoot, not at a point close in front of them
            look = Follow.LookOut(BotOwner, BotOwner.Position + Vector3.up * 1.5f + aim * 60f);
            return true;
        }

        look = default;
        return false;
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
        if (Crossings.FindPath(BotOwner.Position, target, out var corners) && corners != null && corners.Length > 0)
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

        if (Join(main, now, $"cut off for {waited:0} s", seen))
        {
            return true;
        }

        _cutOffFrom = now;
        return false;
    }

    /// <summary>
    /// There is a way, but it is a long one round, or she has stopped getting anywhere on it: out of their sight for a
    /// few seconds, she joins them instead.
    /// </summary>
    private bool LeftBehind(Player main, float distance, float now)
    {
        if ((BotOwner.Position - _stuckPos).sqrMagnitude > StuckLeast * StuckLeast || Doors.Busy(BotOwner))
        {
            _stuckPos = BotOwner.Position;
            _stuckAt = now;
        }

        // Behind them is only a little further than the player, so this is measured to them
        var round = _route > Mathf.Max(distance * RoundFactor, distance + RoundExtra);
        var stuck = !_waiting && distance > Leave && now - _stuckAt > StuckFor;
        if (_routeShort || !(round || stuck) || Along.SeenBy(main, BotOwner.GetPlayer))
        {
            _unseenFrom = -1f;
            return false;
        }

        if (_unseenFrom < 0f)
        {
            _unseenFrom = now;
        }

        if (now - _unseenFrom < (round ? RoundUnseen : 1f))
        {
            return false;
        }

        _unseenFrom = now;
        return Join(main, now, round ? $"the way to you is {_route:0} m round for {distance:0.0} m straight" : $"stuck for {now - _stuckAt:0} s", false);
    }

    /// <summary>She is put beside them; false when they stand where the bots' map doesn't reach (there she would only be set back).</summary>
    private bool Join(Player main, float now, string why, bool seen)
    {
        try
        {
            if (!Along.TryBeside(main, out var to))
            {
                Doors.Line(BotOwner, $"{why}, but you're off the bots' map, with none of it within {Along.NearMap:0} m; she can't join you there "
                    + $"({Vector3.Distance(BotOwner.Position, main.Position):0.0} m from you)", always: true);
                return false;
            }

            var from = BotOwner.Position;
            BotOwner.Mover.Stop();
            BotOwner.Mover.Teleport(to);
            _cutOffFrom = -1f;
            _unseenFrom = -1f;
            _routeShort = false;
            _waiting = false;
            _goingRound = false;
            _route = -1f;
            _nextPath = 0f;
            _nextRoute = 0f;
            _through.Clear();
            _progressAt = now;
            _progressPos = to;
            _stuckAt = now;
            _stuckPos = to;
            Doors.Line(BotOwner, $"{why}: she joins you ({Vector3.Distance(from, to):0.0} m, "
                + $"{(seen ? "while you could see her" : "out of your sight")}), {Vector3.Distance(to, main.Position):0.0} m from you; "
                + $"she is now {Vector3.Distance(BotOwner.Position, to):0.0} m from that spot", always: true);
            return true;
        }
        catch (Exception ex)
        {
            Along.TraceOnce($"couldn't bring her to you: {ex.Message}");
            return false;
        }
    }

    /// <summary>The end of the way as far as the map takes her toward a spot it doesn't reach; false when she is there, or it is no nearer.</summary>
    private bool NearestTo(Vector3 target, out Vector3 end)
    {
        end = target;
        if (!NavMesh.CalculatePath(BotOwner.Position, target, NavMesh.AllAreas, _routePath) || _routePath.status == NavMeshPathStatus.PathInvalid)
        {
            return false;
        }

        var corners = _routePath.corners;
        if (corners.Length == 0)
        {
            return false;
        }

        end = corners[corners.Length - 1];
        return Vector3.Distance(BotOwner.Position, end) > 1.5f
            && Vector3.Distance(end, target) < Vector3.Distance(BotOwner.Position, target) - 1f;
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

        // The fight is where she looks first (the player's, or an enemy she knows of); then a spot she was told to
        // watch. She only scouts, and watches the player's back, when there is none.
        if (Fight(float.MaxValue, out var fight))
        {
            BotOwner.Steering.LookToPoint(fight);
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
