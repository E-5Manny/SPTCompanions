using System;
using DrakiaXYZ.BigBrain.Brains;
using EFT;
using UnityEngine;
using UnityEngine.AI;

namespace SPTCompanions.Client.Raid;

/// <summary>
/// An order of the player's (<see cref="Support.Current"/>): over her following, overwatch and SAIN's fighting, under
/// SAIN's grenade dodging and getting flashed, so she drops it for those and picks it up again.
/// </summary>
internal class TaskLayer : CustomLayer
{
    public TaskLayer(BotOwner botOwner, int priority)
        : base(botOwner, priority)
    {
    }

    public override string GetName() => "RheaTask";

    public override bool IsActive() => Support.Current != null && Along.IsHer(BotOwner) && !Along.IsDown && Along.Main != null;

    public override Action GetNextAction() => new Action(typeof(TaskLogic), Support.Current?.Kind.ToString() ?? "task");

    public override bool IsCurrentActionEnding() => false;
}

/// <summary>Walks her to the player or to what she was sent to, then heals, holds still at her bag, or searches.</summary>
internal class TaskLogic : CustomLogic
{
    private const float HealReach = 1.6f;
    private const float SearchReach = 1.6f;
    private const float SearchReachHigh = 2.6f;
    private const float WalkAtMost = 25f;
    private const float WalkedOff = 2.5f;

    private Support.Order _order;
    private float _arrivedAt = -1f;
    private float _walkFrom;
    private float _nextPath;
    private Vector3 _goal;
    private bool _goalSet;
    private Vector3 _treatFrom;
    private float _searchFor;

    // Where she stands for a search: null until worked out, and she goes by the thing itself when there is no such place
    private bool _spotSought;
    private Vector3? _spot;

    public TaskLogic(BotOwner botOwner)
        : base(botOwner)
    {
    }

    public override void Start()
    {
        BotOwner.PatrollingData?.Pause();
        Begin(Support.Current);
    }

    public override void Stop()
    {
        Follow.HandOver(BotOwner);
        BotOwner.SetPose(1f);
    }

    private void Begin(Support.Order order)
    {
        _order = order;
        _arrivedAt = -1f;
        _walkFrom = Time.time;
        _nextPath = 0f;
        _goalSet = false;
        _spotSought = false;
        _spot = null;
        Along.Trace($"her order starts: {order?.Kind}");
    }

    public override void Update(CustomLayer.ActionData data)
    {
        var order = Support.Current;
        var main = Along.Main;
        if (order == null || main == null)
        {
            return;
        }

        if (order != _order)
        {
            Begin(order);
        }

        Sain.Release(BotOwner);
        switch (order.Kind)
        {
            case Support.Kind.Heal:
            case Support.Kind.Stim:
            case Support.Kind.Treat:
                Heal(order, main);
                break;
            case Support.Kind.Bag:
                Bag(main);
                break;
#if RHEA_TALKS
            case Support.Kind.Talk:
                ComeAndTalk(main);
                break;
#endif
            case Support.Kind.Search:
            case Support.Kind.Pickup:
                Search(order, main);
                break;
        }
    }

    private void Heal(Support.Order order, Player main)
    {
        // Unasked, a fight calls it off; asked, only her being shot at does
        if (!order.Asked && (Follow.SeesEnemy(BotOwner) || Along.HitRecently(BotOwner, 3f)))
        {
            Support.Interrupt("Contact. Later.");
            return;
        }

        if (order.Asked && Along.HitRecently(BotOwner, 1.5f))
        {
            Support.Interrupt("Taking fire. Later.");
            return;
        }

        var distance = Vector3.Distance(BotOwner.Position, main.Position);
        if (_arrivedAt < 0f)
        {
            if (distance > HealReach)
            {
                if (!Walk(main.Position, distance, "you"))
                {
                    Support.Interrupt("Can't get to you.");
                }

                return;
            }

            _arrivedAt = Time.time;
            _treatFrom = main.Position;
            BotOwner.Mover.Stop();
            Support.Arrived = true;
            Support.HandsAway(BotOwner);
        }

        if (Vector3.Distance(main.Position, _treatFrom) > WalkedOff)
        {
            // Walked off mid-treatment: as with the player's own med, it stops; she follows and can be asked again
            Support.Interrupt("You moved. Ask when you're still.");
            return;
        }

        // Kneeling by the player with her rifle away, facing them: it reads as treatment
        BotOwner.Sprint(false);
        BotOwner.SetPose(0f);
        BotOwner.Steering.LookToPoint(main.Position + Vector3.up * 0.8f);
        if (order.Kind == Support.Kind.Stim ? Support.StimStep(BotOwner, main) : Support.TreatStep(BotOwner, main))
        {
            Support.Done(order.Kind == Support.Kind.Stim ? "stim given" : order.Kind == Support.Kind.Treat ? "you treated her" : "treatment over");
        }
    }

#if RHEA_TALKS
    /// <summary>She comes over, lowers her gun and turns to the player; then the talk starts and the raid pauses.</summary>
    private void ComeAndTalk(Player main)
    {
        if (Follow.SeesEnemy(BotOwner) || Along.HitRecently(BotOwner, 2f))
        {
            Talk.CallOff("Not now.");
            return;
        }

        var distance = Vector3.Distance(BotOwner.Position, main.Position);
        if (_arrivedAt >= 0f && distance > 3.5f)
        {
            // The player walked on before she could start
            _arrivedAt = -1f;
        }

        if (_arrivedAt < 0f)
        {
            if (distance > 2.2f)
            {
                if (!Walk(main.Position, distance, "you"))
                {
                    Talk.CallOff("Can't get to you here.");
                }

                return;
            }

            _arrivedAt = Time.time;
            BotOwner.Mover.Stop();

            // Before the pause: her animator stands still with the raid
            Support.LowerGun(BotOwner);
        }

        BotOwner.Sprint(false);
        BotOwner.SetPose(1f);
        BotOwner.Steering.LookToPoint(main.PlayerBones.Head.position);
        if (Time.time - _arrivedAt > 1.2f)
        {
            Talk.SheIsHere();
        }
    }
#endif

    private void Bag(Player main)
    {
        // Her gun goes away while they are in her things: taken out of her hands it would leave them stuck
        Support.HandsAway(BotOwner);
        BotOwner.Mover.Stop();
        BotOwner.Sprint(false);
        BotOwner.SetPose(1f);
        BotOwner.Steering.LookToPoint(main.Position + Vector3.up * 1.4f);
        var since = Time.time - _walkFrom;
        if (since > 1f && !Support.BagOpen())
        {
            Support.Done("her bag closed");
        }
        else if (Vector3.Distance(BotOwner.Position, main.Position) > 6f)
        {
            Support.Done("you walked off from her bag");
        }
    }

    private void Search(Support.Order order, Player main)
    {
        if (order.Gone)
        {
            if (order.Kind == Support.Kind.Pickup)
            {
                EFT.Communications.NotificationManager.DisplayMessageNotification($"{Along.Name}: Someone got there first.");
            }

            Support.Done("what she was sent to is gone");
            return;
        }

        if (Along.HitRecently(BotOwner, 1.5f))
        {
            EFT.Communications.NotificationManager.DisplayMessageNotification($"{Along.Name}: Taking fire. Leaving it.");
            Support.Done("shot at on the way");
            return;
        }

        var where = order.Seen;
        var distance = Vector3.Distance(BotOwner.Position, where);
        if (_arrivedAt < 0f)
        {
            if (!_spotSought)
            {
                _spotSought = true;
                if (Reach.Spot(BotOwner, main, where, out var spot, out var why))
                {
                    _spot = spot;
                }

                CompanionsPlugin.Log.LogInfo($"Rhea in raid: {order.What}: " + (_spot == null ? $"no place to stand in front of it ({why}); she goes as near as she can."
                    : $"she'll stand {Reach.Flat(spot - where):0.0} m from it, on your side by {Vector3.Angle(Level(main.Position - where), Level(spot - where)):0} degrees ({why})."));
            }

            // Close enough across the floor, or as close as she gets to something on a shelf or a desk; never through a wall
            var near = Reach.Flat(where - BotOwner.Position) <= SearchReach
                || (distance <= SearchReachHigh && Time.time - _walkFrom > 4f && BotOwner.Mover.IsMoving == false);
            var there = _spot is { } at
                ? Reach.Flat(at - BotOwner.Position) <= 0.5f && Mathf.Abs(at.y - BotOwner.Position.y) < 1f || near && Reach.Clear(BotOwner.Position, where)
                : near;
            if (!there)
            {
                if (!Walk(_spot ?? where, distance, order.What))
                {
                    EFT.Communications.NotificationManager.DisplayMessageNotification($"{Along.Name}: Can't get there.");
                    Support.Done("couldn't reach it");
                }

                return;
            }

            _arrivedAt = Time.time;
            BotOwner.Mover.Stop();
            if (order.Kind == Support.Kind.Pickup)
            {
                _searchFor = 1.2f;
                return;
            }

            Support.OpenContainer(BotOwner, order.Container);
            var count = Support.Candidates(order).Count;
            _searchFor = Mathf.Min(8f, 2.5f + 0.4f * count);
            Along.Trace($"she searches {order.What} for {_searchFor:0.0} s ({count} thing(s) worth it)");
        }

        BotOwner.Sprint(false);
        BotOwner.SetPose(0.3f);
        BotOwner.Steering.LookToPoint(where);
        if (Time.time - _arrivedAt >= _searchFor)
        {
            if (order.Kind == Support.Kind.Pickup)
            {
                Support.PickedUp(BotOwner, order);
                Support.Done("picked up");
            }
            else
            {
                Support.Take(BotOwner, order);
                Support.Done("searched");
            }
        }
    }

    private static Vector3 Level(Vector3 v)
    {
        v.y = 0f;
        return v;
    }

    /// <summary>Walks her toward a point; false when she has been at it too long without getting there.</summary>
    private bool Walk(Vector3 target, float distance, string what)
    {
        var now = Time.time;
        if (now - _walkFrom > WalkAtMost)
        {
            CompanionsPlugin.Log.LogInfo($"Rhea in raid: she couldn't get to {what} in {WalkAtMost:0} s ({distance:0.0} m off).");
            return false;
        }

        try
        {
            BotOwner.DoorOpener.UpdateDoorInteractionStatus();
        }
        catch
        {
            // As in her following: the door opener is the game's, and not hers to fail on
        }

        if (Doors.Busy(BotOwner))
        {
            BotOwner.Sprint(false);
            return true;
        }

        if (now >= _nextPath || !_goalSet || (target - _goal).sqrMagnitude > 1f)
        {
            _nextPath = now + 1.5f;
            _goal = target;
            _goalSet = true;
            var point = NavMesh.SamplePosition(target, out var hit, 2.5f, NavMesh.AllAreas) ? hit.position : target;
            Crossings.GoTo(BotOwner, point, 0.6f);
        }

        Crossings.Walk(BotOwner, distance > 8f);
        BotOwner.Steering.LookToMovingDirection();
        return true;
    }
}
