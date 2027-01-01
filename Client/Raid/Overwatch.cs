using System;
using System.Collections.Generic;
using DrakiaXYZ.BigBrain.Brains;
using EFT;
using EFT.Interactive;
using UnityEngine;
using UnityEngine.AI;

namespace SPTCompanions.Client.Raid;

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

        if (Command.Watching && Follow.WatchPlace(BotOwner, out _, out _, out var someone) && !someone)
        {
            OverwatchLogic.Pushing = false;
            why = HitLately() ? "she's been hit or is under fire; SAIN's cover"
                : $"you told her to watch a spot {Vector3.Distance(Along.Main.Position, Command.Spot):0} m from you";
            return !HitLately();
        }

        if (!Follow.KnowsEnemy(BotOwner, KnownFor, out var place, out var age))
        {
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
    // Watching a spot she walks to her post with her eyes on it, and runs only when she is this far off
    private const float WatchRunFrom = 18f;

    // While the player pushes: beside them, level or behind, never nearer the enemy than they are
    internal static bool Pushing;
    private static readonly float[] PushRings = { 2.5f, 4f, 6f };
    private const float PushMaxFromPlayer = 7f;
    private const float PushRunFrom = 4f;

    private Vector3 _post;
    // Watching a real enemy's place, not only a spot the player pointed at
    private bool _real = true;
    // An enemy she knows of while she watches a spot: her post is never in front of the player toward them
    private bool _knows;
    private Vector3 _known;
    private float _nextWatchLine;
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
        Follow.HandOver(BotOwner);
    }

    public override void Update(CustomLayer.ActionData data)
    {
        var main = Along.Main;
        if (main == null || !Follow.WatchPlace(BotOwner, out var enemy, out _, out var real))
        {
            return;
        }

        var turned = _hasPost && real != _real;
        _real = real;
        _knows = Follow.KnowsEnemy(BotOwner, 30f, out _known, out _);

        Sain.Release(BotOwner);
        var now = Time.time;
        var pushing = Pushing && real;
        var moved = pushing ? 6f : 25f;
        if (!_hasPost || turned || pushing != _pickedPushing || now >= _nextPick || (main.Position - _pickedAt).sqrMagnitude > moved
            || (enemy - _pickedFor).sqrMagnitude > 25f)
        {
            _pickedPushing = pushing;
            Pick(main, enemy);
            _nextPick = now + (pushing ? 1.5f : 4f);
            _nextPath = 0f;
        }

        var look = Follow.EyesOn(BotOwner, enemy, real);
        WatchLine(enemy);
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
                Crossings.GoTo(BotOwner, _post, 0.8f);
            }

            var run = away > (pushing ? PushRunFrom : real ? RunFrom : WatchRunFrom);
            Crossings.Walk(BotOwner, run);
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
    /// their side of any wall), never in front of them: one that sees the enemy's place, best with something solid in front at waist height
    /// (a rock, a wall, a car) so she crouches behind it and shoots over it, and close to where she is. With none that
    /// sees, she stays where she is or comes back beside them (watching a spot they pointed at: the longest view toward it).
    /// </summary>
    // An open post (nothing solid in front) only against an enemy this near
    private const float OpenWithin = 50f;
    private const float KeepWithin = 10f;

    private void Pick(Player main, Vector3 enemy)
    {
        _pickedFor = enemy;
        _pickedAt = main.Position;
        var target = _real ? enemy + Vector3.up * 1.2f : Command.SpotEyes;
        if (!NavMesh.SamplePosition(main.Position, out var mine, 2f, NavMesh.AllAreas))
        {
            _post = BotOwner.Position;
            _hasPost = true;
            _clear = false;
            _crouch = false;
            return;
        }

        var here = BotOwner.Position;
        // Told to watch, a post that still sees the spot is kept while the player is near: changing it every few seconds
        // she was on the move, and looking elsewhere, as much as she was watching (2027-01-01)
        if (!_real && _hasPost && _clear && Vector3.Distance(_post, main.Position) <= KeepWithin
            && Mathf.Abs(_post.y - mine.position.y) <= 1f && !(_knows && Along.IsAhead(_post, _known, NotAhead)))
        {
            _crouch = Sees(_post, 1.1f, target, out _);
            if (_crouch || Sees(_post, 1.5f, target, out _))
            {
                return;
            }
        }

        var pushing = _pickedPushing;
        var rings = pushing ? PushRings : Rings;
        var maxFrom = pushing ? PushMaxFromPlayer : MaxFromPlayer;
        var candidates = new List<(Vector3 spot, float score, bool crouch, bool covered, string how)>();
        var bestPartial = here;
        var bestReach = -1f;
        var stays = false;
        if (pushing)
        {
            // With no spot that sees them, the fallback is beside the player, not wherever she stands
            bestPartial = Beside(main, enemy, mine.position) ?? here;
        }
        else if (_real)
        {
            // Not pushing: she stays where she is, unless that is off from the player or in front of them. Wandering to
            // whatever spot had the longest view took her from one side of them to the other every few seconds (2026-12-31).
            stays = true;
            if (Vector3.Distance(here, main.Position) > MaxFromPlayer * 0.6f || Along.IsAhead(here, enemy, NotAhead))
            {
                bestPartial = Beside(main, enemy, mine.position) ?? mine.position;
            }
        }

        void Consider(Vector3 spot, float ring, string how)
        {
            if (_real && Along.IsAhead(spot, enemy, pushing ? 0.5f : NotAhead))
            {
                // Never nearer the enemy than the player, pushing or not: they take point
                return;
            }

            if (!_real && _knows && Along.IsAhead(spot, _known, NotAhead))
            {
                return;
            }

            var crouch = Sees(spot, 1.1f, target, out var reach);
            var stand = crouch || Sees(spot, 1.5f, target, out reach);
            if (!stand)
            {
                // For a spot she can't see from anywhere, only a clearly longer view is worth the walk
                if (!stays && reach > (_real ? bestReach : bestReach * 1.25f + 3f))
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

            var score = Vector3.Distance(here, spot) + ring * 0.3f + (covered ? 0f : 6f) + (crouch ? 0f : 2f)
                        + (_real && InTheWay(main, spot, enemy) ? 8f : 0f);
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
        Chosen(bestPartial, false, main, pushing ? "no clear line yet; beside you"
            : !stays ? "no clear line; the best view toward it"
            : (bestPartial - here).sqrMagnitude < 0.01f ? "no clear line; she stays where she is" : "no clear line; back beside you");
    }

    /// <summary>For the log, while she watches a spot: where her eyes are against it.</summary>
    private void WatchLine(Vector3 spot)
    {
        if (_real || !CompanionsPlugin.RaidTrace.Value || Time.time < _nextWatchLine)
        {
            return;
        }

        // Once she has had time to turn to it, then now and again
        var first = Time.time - Command.Since < 2f;
        _nextWatchLine = Time.time + (first ? 2f : 8f);
        if (!first)
        {
            CompanionsPlugin.Log.LogInfo($"Rhea in raid: she watches your spot, {Vector3.Distance(BotOwner.Position, spot):0} m from her, looking "
                + $"{Vector3.Angle(BotOwner.LookDirection, Command.SpotEyes - (BotOwner.Position + Vector3.up * 1.5f)):0}° off it, "
                + $"{Vector3.Distance(BotOwner.Position, _post):0.0} m from her post{(_clear ? "" : ", which doesn't see it")}{(_knows ? "; she knows of an enemy and keeps to your spot" : "")}.");
        }
    }

    // How much nearer the enemy than the player a post may be when they aren't pushing: hardly at all
    private const float NotAhead = 1.5f;

    /// <summary>The player stands between that spot and the enemy: she would have to shoot past them.</summary>
    private static bool InTheWay(Player main, Vector3 spot, Vector3 enemy)
    {
        var toEnemy = enemy - spot;
        var toPlayer = main.Position - spot;
        return toPlayer.sqrMagnitude < toEnemy.sqrMagnitude && Vector3.Angle(toEnemy, toPlayer) < 12f;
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
    private bool Sees(Vector3 spot, float height, Vector3 target, out float reach)
    {
        // A spot the player pointed at counts as seen through what they pointed through: a fence, a bush
        int solid = _real ? Physics.DefaultRaycastLayers : LayersMaskController.HighPolyWithTerrainMask;
        var eye = spot + Vector3.up * height;
        var toward = target - eye;
        var length = toward.magnitude;
        if (length < 0.5f)
        {
            reach = length;
            return true;
        }

        if (Physics.Raycast(eye, toward / length, out var hit, length, solid, QueryTriggerInteraction.Ignore))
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
