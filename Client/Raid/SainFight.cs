using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using EFT;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace SPTCompanions.Client.Raid;

// How SAIN fights with her: a marksman in support, never the one going in first (the user's rule for her). Written for
// SAIN 5.0.0-rc5.1. Everything in SAIN is found by name, so it isn't needed to build or to run, and each hook stands on
// its own: one SAIN has changed leaves that part of her to SAIN and says so in the log.

/// <summary>A hook on one of SAIN's own methods.</summary>
public abstract class SainPatch : ModulePatch
{
    protected abstract string Where { get; }
    protected abstract string What { get; }
    protected virtual Type[] Takes => null;

    protected override MethodBase GetTargetMethod()
    {
        var type = AccessTools.TypeByName(Where) ?? throw new InvalidOperationException($"SAIN has no {Where}");
        return AccessTools.Method(type, What, Takes) ?? throw new InvalidOperationException($"SAIN's {type.Name} has no {What}");
    }
}

/// <summary>What the hooks below share: whose bot a SAIN object is, its members by name, and her fighting rules.</summary>
internal static class SainFight
{
    private const string Tag = "Rhea in raid";
    private const string Classes = "SAIN.SAINComponent.Classes.";

    internal static bool Present => AccessTools.TypeByName("SAIN.Components.BotComponent") != null;

    /// <summary>Every hook with what is lost without it, for the plugin to put in.</summary>
    internal static IEnumerable<(ModulePatch patch, string what)> Hooks()
    {
        yield return (new SainTacticsPatch(), "SAIN's combat tactics (she may freeze, flank or push on her own)");
        yield return (new SainDecisionPatch(), "SAIN's fight decisions (she may search, rush or freeze by herself)");
        yield return (new SainEnemyPatch(), "SAIN's list of enemies (she may go after Santa and others who leave you alone)");
        yield return (new SainCoverSortPatch(), "SAIN's cover finder (she may take cover far from you)");
        yield return (new SainCoverKeepPatch(), "SAIN's cover keeping (she may stay in cover after you have moved on)");
        yield return (new SainDogFightPatch(), "SAIN's close fighting (she may walk up to the enemy)");
        yield return (new SainSidestepPatch(), "SAIN's sidesteps at long range (she may stop shooting to step aside)");
        yield return (new SainSwingMovePatch(), "SAIN's walking while shooting (she may move off as she opens fire)");
        yield return (new SainSuppressPatch(), "SAIN's suppressing fire (she may empty her magazines at enemies she can't see)");
        yield return (new SainAimPointPatch(), "where SAIN aims (she aims where any bot would)");
        yield return (new SainRecoilPatch(), "SAIN's recoil (her aim keeps all of it)");
        yield return (new SainLineOfFirePatch(), "SAIN's line of fire check (she may shoot through you)");
        yield return (new SainThrowPatch(), "SAIN's grenade throws (she may throw one near you)");
        yield return (new SainGrenadeAvoidPatch(), "SAIN's grenade danger (a dud can hold her in place)");
        yield return (new SainGrenadePickPatch(), "SAIN's grenade dodging (she may run far from you)");
        yield return (new SainGrenadeEscapePatch(), "SAIN's grenade escape direction (she may dodge away from you)");
    }

    /// <summary>Her rules are on: she is in the raid and follows the player.</summary>
    internal static bool On => Along.Active && CompanionsPlugin.RaidFollow.Value;

    private static readonly Dictionary<(Type, string), PropertyInfo> Properties = new Dictionary<(Type, string), PropertyInfo>();
    private static readonly Dictionary<(Type, string), FieldInfo> Fields = new Dictionary<(Type, string), FieldInfo>();

    internal static PropertyInfo Property(object of, string name)
    {
        var key = (of.GetType(), name);
        if (!Properties.TryGetValue(key, out var property))
        {
            Properties[key] = property = AccessTools.Property(key.Item1, name);
            if (property == null)
            {
                CompanionsPlugin.Log.LogWarning($"{Tag}: SAIN's {key.Item1.Name} has no {name}.");
            }
        }

        return property;
    }

    internal static object Get(object of, string name) => of == null ? null : Property(of, name)?.GetValue(of);

    internal static FieldInfo Field(object of, string name)
    {
        var key = (of.GetType(), name);
        if (!Fields.TryGetValue(key, out var field))
        {
            Fields[key] = field = AccessTools.Field(key.Item1, name);
            if (field == null)
            {
                CompanionsPlugin.Log.LogWarning($"{Tag}: SAIN's {key.Item1.Name} has no field {name}.");
            }
        }

        return field;
    }

    /// <summary>The bot a SAIN object belongs to: every one of them has a BotOwner.</summary>
    internal static BotOwner BotOf(object instance) => Get(instance, "BotOwner") as BotOwner;

    /// <summary>Whether a SAIN object is hers, with her rules on.</summary>
    internal static bool Hers(object instance) => On && Along.IsHer(BotOf(instance));

    internal static bool Trace => CompanionsPlugin.RaidTrace.Value;

    internal static void Line(string what) => CompanionsPlugin.Log.LogInfo($"{Tag}: {what}.");

    private static readonly Dictionary<string, float> NextLine = new Dictionary<string, float>();

    /// <summary>A line of the detailed log, at most every so many seconds for its kind.</summary>
    internal static void Now(string kind, float every, Func<string> what)
    {
        if (!Trace || (NextLine.TryGetValue(kind, out var next) && Time.time < next))
        {
            return;
        }

        NextLine[kind] = Time.time + every;
        Line(what());
    }

    private static readonly HashSet<string> Threw = new HashSet<string>();

    /// <summary>One of her rules threw: SAIN's own way stands. Said once a raid for each.</summary>
    internal static void Failed(string rule, Exception ex)
    {
        if (Threw.Add(rule))
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: {rule} threw, so SAIN's own way stands: {ex}");
        }
    }

    internal static void Reset()
    {
        NextLine.Clear();
        Threw.Clear();
        Decided.Clear();
        _coverSeenAt = -100f;
        _coverNearCount = 0;
        _shotAt = -100f;
        _shotEnemy = null;
        _lastSwap = null;
        SainTacticsPatch.Clear();
        SainAimPointPatch.Clear();
        SainThrowPatch.Clear();
        SainGrenadeAvoidPatch.Clear();
        SainCoverKeepPatch.Clear();
    }

    // Cover near the player. SAIN takes it from anything within 35 m of the bot, which on 4.1 took her 20-40 m off. The
    // user's numbers: about 15 m (12 was too close, 20 looked like running off), and in a close fight right by them.
    internal static float CoverNear(BotOwner bot) => Command.Holding ? 10f : CloseFightNow(bot) ? 6f : 15f;
    internal static float CoverKeep(BotOwner bot) => Command.Holding ? 12f : CloseFightNow(bot) ? 8f : 18f;
    internal static float CoverLast(BotOwner bot) => Command.Holding ? 14f : CloseFightNow(bot) ? 9f : 20f;

    // A close fight: her enemy is, or was in the last few seconds, this near the player
    private const float CloseFightRange = 35f;

    private static bool CloseFightNow(BotOwner bot)
    {
        var main = Along.Main;
        var place = Along.EnemyPlace(bot, out var age);
        return main != null && place.HasValue && age <= 8f && place.Value != Vector3.zero
               && Vector3.Distance(place.Value, main.Position) <= CloseFightRange;
    }

    internal static string FromWhom => Command.Holding ? "her spot" : "you";

    /// <summary>How far a SAIN cover point is from the player, or from the spot she was told to hold.</summary>
    internal static float FromPlayer(object point)
    {
        var main = Along.Main;
        return main != null && Get(point, "Position") is Vector3 at
            ? Vector3.Distance(at, Command.Holding ? Command.Spot : main.Position)
            : 0f;
    }

    /// <summary>A SAIN cover point in front of the player, toward her enemy, by more than that many metres.</summary>
    internal static bool InFront(BotOwner bot, object point, float by) =>
        !Command.Holding && Along.EnemyPlace(bot, out var age) is { } enemy && age <= 30f && enemy != Vector3.zero
        && Get(point, "Position") is Vector3 at && Along.IsAhead(at, enemy, by);

    private static float _coverSeenAt = -100f;
    private static int _coverNearCount;

    internal static void CoverFound(int near)
    {
        _coverSeenAt = Time.time;
        _coverNearCount = near;
    }

    /// <summary>SAIN's cover finder left her cover near the player in the last few seconds (or hasn't looked yet).</summary>
    private static bool CoverNearYou => Time.time - _coverSeenAt > 6f || _coverNearCount > 0;

    // SAIN's ECombatDecision
    private const int None = 0;
    private const int Retreat = 1;
    private const int Search = 2;
    private const int RunAway = 3;
    private const int SeekCover = 5;
    private const int Stand = 6;
    private const int Throw = 7;
    private const int Shift = 8;
    private const int Rush = 9;
    private const int Engage = 10;
    private const int Distant = 11;
    private const int Freeze = 13;
    private const int Creep = 14;
    private const int DoorTactic = 18;
    private const int SquadTactic = 19;

    private static readonly Dictionary<int, string> Names = new Dictionary<int, string>
    {
        [None] = "nothing", [Retreat] = "fall back", [Search] = "search", [RunAway] = "run away", [SeekCover] = "take cover", [Stand] = "stand and shoot",
        [Throw] = "throw a grenade", [Shift] = "shift cover", [Rush] = "rush", [Engage] = "move up", [Distant] = "shoot at long range", [Freeze] = "freeze",
        [Creep] = "creep up", [DoorTactic] = "work a door", [SquadTactic] = "work with her squad",
    };

    /// <summary>The numbers above still mean what they did: checked once, as the hook goes in.</summary>
    internal static void CheckDecisions(Type decision)
    {
        foreach (var (value, name) in new[] { (None, "None"), (Retreat, "Retreat"), (Search, "Search"), (RunAway, "RunAway"), (SeekCover, "SeekCover"),
                     (Stand, "StandAndShoot"), (Throw, "ThrowGrenade"), (Shift, "ShiftCover"), (Rush, "RushEnemy"), (Engage, "MoveToEngage"),
                     (Distant, "ShootDistantEnemy"), (Freeze, "Freeze"), (Creep, "CreepOnEnemy"), (DoorTactic, "DoorTactic"), (SquadTactic, "SquadTactic") })
        {
            if (Enum.GetName(decision, value) != name)
            {
                throw new InvalidOperationException($"SAIN's decision {value} is {Enum.GetName(decision, value)} now, not {name}");
            }
        }
    }

    // SAIN's own long-range fire (aimed down the sights) from here on
    private const float DistantFrom = 60f;
    // Hit this recently and with no shot, she gets to cover
    private const float HitFor = 10f;
    // Hit this recently, under this share of her health and the enemy not close: cover first, even with a shot
    private const float HurtFor = 4f;
    private const float HurtBelow = 0.5f;
    private const float CloseBy = 25f;
    // Sight and line of fire flicker: she keeps her aim on them this long after losing the shot
    private const float KeepAimFor = 1.2f;

    private static float _shotAt = -100f;
    private static object _shotEnemy;
    private static string _lastSwap;
    private static readonly Dictionary<string, int> Decided = new Dictionary<string, int>();

    /// <summary>
    /// What she does instead of what SAIN decided (asked ten times a second). With a shot she takes it from where she is,
    /// at any range. Without one she never searches, rushes, creeps or freezes: hit lately she gets to cover; with the
    /// player pushing she has no fight decision at all, so overwatch brings her up beside them; otherwise cover near the
    /// player, or with none, overwatch and following. Reloading, healing, dodging a grenade, fighting at arm's length and
    /// falling back with an empty gun stay SAIN's.
    /// </summary>
    internal static int Decide(BotOwner bot, int wanted, object enemy)
    {
        if (enemy == null || !Names.ContainsKey(wanted) || wanted == Retreat || wanted == RunAway)
        {
            return wanted;
        }

        var distance = Get(enemy, "RealDistance") is float d ? d : 0f;
        var shoots = Get(enemy, "IsVisible") is true && Get(enemy, "CanShoot") is true;
        if (shoots)
        {
            _shotAt = Time.time;
            _shotEnemy = enemy;
        }

        var keeps = !shoots && ReferenceEquals(enemy, _shotEnemy) && Time.time - _shotAt < KeepAimFor;
        int choice;
        string now;
        if (shoots || keeps)
        {
            if (Along.HitRecently(bot, HurtFor) && distance > CloseBy && CoverNearYou && Along.HealthShare(bot) < HurtBelow)
            {
                choice = SeekCover;
                now = "gets behind cover first: she's hit and hurt";
            }
            else
            {
                choice = distance > DistantFrom ? Distant : Stand;
                now = choice == Distant ? "takes the long shot from where she is" : "shoots from where she is";
            }
        }
        else if (wanted == None)
        {
            return wanted;
        }
        else if (Along.HitRecently(bot, HitFor))
        {
            choice = SeekCover;
            now = "gets to cover: she's been hit";
        }
        else if (Along.EnemyPlace(bot) is { } place && Along.PlayerLeads(place))
        {
            choice = None;
            now = "moves up beside you";
        }
        else if (CoverNearYou)
        {
            choice = SeekCover;
            now = "takes cover near you";
        }
        else
        {
            choice = None;
            now = "keeps watch near you";
        }

        if (choice == wanted)
        {
            return choice;
        }

        var swap = $"{Names[wanted]} -> {now}";
        Decided[swap] = Decided.TryGetValue(swap, out var times) ? times + 1 : 1;
        if (swap != _lastSwap)
        {
            _lastSwap = swap;
            Now("decision " + swap, 3f, () => $"SAIN wanted her to {Names[wanted]}; she {now} ({distance:0} m)");
        }

        return choice;
    }

    /// <summary>At the raid's end, with the detailed log: how often each of SAIN's decisions was changed for her, a tenth of a second each.</summary>
    internal static void Summary()
    {
        if (Trace && Decided.Count > 0)
        {
            Line("her fight, SAIN's wish and what she did (seconds): "
                 + string.Join("; ", Decided.OrderByDescending(e => e.Value).Take(12).Select(e => $"{e.Key} {e.Value / 10f:0.0}")));
        }
    }

    internal const string Decision = Classes + "Decision.BotDecisionManager";
    internal const string Enemies = Classes + "EnemyClasses.EnemyListController";
    internal const string AimTarget = Classes + "EnemyClasses.EnemyAimTarget";
    internal const string Cover = Classes + "SAINCoverClass";
    internal const string DogFight = Classes + "Mover.DogFight";
    internal const string FriendlyFire = Classes + "SAINFriendlyFireClass";
    internal const string Tactics = Classes + "TacticalRoleScope";
    internal const string Weapon = Classes + "WeaponFunction.";
    internal const string Solo = "SAIN.Layers.Combat.Solo.";
}

/// <summary>
/// SAIN 5.0's combat tactics (freezes, fire pauses, door work, flanks, prowling after a contact) are off for her, as SAIN's
/// own "tactics for PMCs" switch does for all of them. They came with 5.0, and her second raid was mostly those: she
/// froze 20 m from the player, or went searching alone.
/// </summary>
public class SainTacticsPatch : SainPatch
{
    protected override string Where => SainFight.Tactics;
    protected override string What => "MatchesRole";

    // SAIN asks this many times a frame for every bot, so hers is remembered once found
    private static object _hers;

    [PatchPrefix]
    public static bool Prefix(object bot, ref bool __result)
    {
        if (bot == null || !SainFight.On || (_hers != null && !ReferenceEquals(bot, _hers)))
        {
            return true;
        }

        if (_hers == null)
        {
            if (!SainFight.Hers(bot))
            {
                return true;
            }

            _hers = bot;
        }

        __result = false;
        return false;
    }

    internal static void Clear() => _hers = null;
}

/// <summary>
/// Every decision SAIN makes for a bot comes through here, a run to cover already under way included. (SAIN marks it as
/// the place for other mods to have their say.)
/// </summary>
public class SainDecisionPatch : SainPatch
{
    protected override string Where => SainFight.Decision;
    protected override string What => "SetDecisions";

    protected override MethodBase GetTargetMethod()
    {
        var type = AccessTools.TypeByName(Where) ?? throw new InvalidOperationException($"SAIN has no {Where}");
        var method = AccessTools.GetDeclaredMethods(type).Single(m => m.Name == What && m.GetParameters().Length == 4);
        SainFight.CheckDecisions(method.GetParameters()[0].ParameterType);
        return method;
    }

    [PatchPrefix]
    public static void Prefix(object __instance, ref int solo, ref int squad, int self, object enemy)
    {
        try
        {
            // Reloading or treating herself goes with cover: that is SAIN's
            if (self != 0 || enemy == null || !SainFight.On)
            {
                return;
            }

            var bot = SainFight.BotOf(__instance);
            if (Along.IsHer(bot))
            {
                squad = 0;
                solo = SainFight.Decide(bot, solo, enemy);
            }
        }
        catch (Exception ex)
        {
            SainFight.Failed("her fight decisions", ex);
        }
    }
}

/// <summary>Whoever leaves the player and her alone is no enemy of hers: Santa and his helpers, and other mods' neutrals.</summary>
public class SainEnemyPatch : SainPatch
{
    protected override string Where => SainFight.Enemies;
    protected override string What => "tryAddEnemy";

    [PatchPrefix]
    public static bool Prefix(object __instance, IPlayer enemyPlayer)
    {
        try
        {
            return !SainFight.Hers(__instance) || !Hostility.LeavesUsAlone(enemyPlayer);
        }
        catch (Exception ex)
        {
            SainFight.Failed("who her enemies are", ex);
            return true;
        }
    }
}

/// <summary>After each of SAIN's searches for cover: hers keeps only what is near the player, or with none, the one nearest them.</summary>
public class SainCoverSortPatch : SainPatch
{
    protected override string Where => "SAIN.Components.CoverFinder.CoverFinderComponent";
    protected override string What => "sort";

    private static int _dropped;

    [PatchPostfix]
    public static void Postfix(object __instance, IList __1)
    {
        try
        {
            if (__1 == null || !SainFight.Hers(__instance))
            {
                return;
            }

            var bot = SainFight.BotOf(__instance);
            var near = SainFight.CoverNear(bot);
            object nearest = null;
            var best = float.MaxValue;
            for (var i = __1.Count - 1; i >= 0; i--)
            {
                var far = SainFight.FromPlayer(__1[i]);
                var front = SainFight.InFront(bot, __1[i], 2f);
                if (far <= near && !front)
                {
                    continue;
                }

                if (far < best && !front)
                {
                    best = far;
                    nearest = __1[i];
                }

                __1.RemoveAt(i);
                _dropped++;
            }

            if (__1.Count == 0 && nearest != null && best <= SainFight.CoverLast(bot))
            {
                __1.Add(nearest);
                _dropped--;
            }

            SainFight.CoverFound(__1.Count);
            if (_dropped > 0)
            {
                var left = __1.Count;
                SainFight.Now("cover", 8f, () =>
                {
                    var line = $"SAIN's cover: {_dropped} point(s) more than {near:0} m from {SainFight.FromWhom}, or in front of you, left out; {left} near {SainFight.FromWhom}";
                    _dropped = 0;
                    return line;
                });
            }
        }
        catch (Exception ex)
        {
            SainFight.Failed("cover near you", ex);
        }
    }
}

/// <summary>Cover she holds, or is on her way to, that the player has left behind is given up: SAIN picks again from what is near them.</summary>
public class SainCoverKeepPatch : SainPatch
{
    protected override string Where => SainFight.Cover;
    protected override string What => "UpdateCover";

    private static readonly string[] Points = { "CoverInUse", "CoverPoint_MovingTo" };
    private static object _givenUp;

    [PatchPrefix]
    public static void Prefix(object __instance)
    {
        try
        {
            if (!SainFight.Hers(__instance))
            {
                return;
            }

            var bot = SainFight.BotOf(__instance);
            var keep = SainFight.CoverKeep(bot);
            foreach (var name in Points)
            {
                var property = SainFight.Property(__instance, name);
                var point = property?.GetValue(__instance);
                if (point == null || (SainFight.FromPlayer(point) is var far && far <= keep && !SainFight.InFront(bot, point, 5f)))
                {
                    continue;
                }

                property.SetValue(__instance, null);
                if (!ReferenceEquals(point, _givenUp))
                {
                    _givenUp = point;
                    SainFight.Now("cover given up", 2f, () => $"she gives up cover {far:0} m from {SainFight.FromWhom}, to stay near {SainFight.FromWhom}");
                }
            }
        }
        catch (Exception ex)
        {
            SainFight.Failed("cover kept near you", ex);
        }
    }

    internal static void Clear() => _givenUp = null;
}

/// <summary>At arm's length SAIN walks a bot up to its enemy; she backs off and strafes, and closes in only while the player pushes.</summary>
public class SainDogFightPatch : SainPatch
{
    protected override string Where => SainFight.DogFight;
    protected override string What => "DogFightMove";

    [PatchPrefix]
    public static void Prefix(object __instance, ref bool aggressive)
    {
        try
        {
            if (!aggressive || !SainFight.Hers(__instance))
            {
                return;
            }

            if (Along.EnemyPlace(SainFight.BotOf(__instance)) is { } place && Along.PlayerLeads(place) && !Along.TakesPoint(place))
            {
                return;
            }

            aggressive = false;
            SainFight.Now("dogfight", 20f, () => "SAIN's close fighting would walk her up to the enemy; she holds her ground instead");
        }
        catch (Exception ex)
        {
            SainFight.Failed("her close fighting", ex);
        }
    }
}

/// <summary>Past 50 m SAIN 5.0 has a shooting bot step aside every so often and hold its fire meanwhile. She holds still and shoots.</summary>
public class SainSidestepPatch : SainPatch
{
    protected override string Where => SainFight.Solo + "StandAndShootAction";
    protected override string What => "UpdateLongRangeSidestep";

    [PatchPrefix]
    public static bool Prefix(object __instance) => !SainFight.Hers(__instance);
}

/// <summary>Opening fire within 50 m SAIN walks a bot up to 6 m sideways. She does that only close in, where standing still gets her shot.</summary>
public class SainSwingMovePatch : SainPatch
{
    private const float MovesWithin = 20f;

    protected override string Where => SainFight.Solo + "StandAndShootAction";
    protected override string What => "moveShoot";

    [PatchPrefix]
    public static bool Prefix(object __instance, object enemy, ref bool __result)
    {
        try
        {
            if (enemy == null || !SainFight.Hers(__instance) || !(SainFight.Get(enemy, "RealDistance") is float distance) || distance <= MovesWithin)
            {
                return true;
            }

            __result = false;
            return false;
        }
        catch (Exception ex)
        {
            SainFight.Failed("standing still to shoot", ex);
            return true;
        }
    }
}

/// <summary>
/// Suppressing fire (shooting at where an enemy was) only while the player pushes: then she covers them. Otherwise she
/// holds her fire until she sees one.
/// </summary>
public class SainSuppressPatch : SainPatch
{
    protected override string Where => SainFight.Weapon + "SAINBotSuppressClass";
    protected override string What => "TrySuppressAnyEnemy";

    [PatchPrefix]
    public static bool Prefix(object __instance, ref bool __result)
    {
        try
        {
            if (!SainFight.Hers(__instance))
            {
                return true;
            }

            if (Along.EnemyPlace(SainFight.BotOf(__instance)) is { } place && Along.PlayerLeads(place))
            {
                SainFight.Now("suppress", 10f, () => "you're pushing; she may cover you with suppressing fire");
                return true;
            }

            if (SainFight.Field(__instance, "SuppressingTarget")?.GetValue(__instance) is true)
            {
                AccessTools.Method(__instance.GetType(), "ResetSuppressing")?.Invoke(__instance, null);
            }

            __result = false;
            return false;
        }
        catch (Exception ex)
        {
            SainFight.Failed("holding her fire", ex);
            return true;
        }
    }
}

/// <summary>
/// Where she aims, with "Her aim" on Marksman: for each enemy a fresh pick every 1.5 s, the head two times in five when it
/// can be shot, otherwise the chest. When neither can be, SAIN's point stands.
/// </summary>
public class SainAimPointPatch : SainPatch
{
    private const float PickEvery = 1.5f;
    private const float HeadChance = 0.4f;

    protected override string Where => SainFight.AimTarget;
    protected override string What => "GetPointToShoot";

    private static MethodInfo _canShoot;
    private static MethodInfo _point;
    private static readonly object[] Head = new object[1];
    private static readonly object[] Chest = new object[1];
    private static object _for;
    private static float _until;
    private static bool _head;

    protected override MethodBase GetTargetMethod()
    {
        var method = base.GetTargetMethod();
        _canShoot = AccessTools.Method(method.DeclaringType, "CanShoot") ?? throw new InvalidOperationException("SAIN's EnemyAimTarget has no CanShoot");
        _point = AccessTools.Method(method.DeclaringType, "AimPoint") ?? throw new InvalidOperationException("SAIN's EnemyAimTarget has no AimPoint");
        var part = _canShoot.GetParameters()[0].ParameterType;
        Head[0] = Enum.Parse(part, "Head");
        Chest[0] = Enum.Parse(part, "Chest");
        return method;
    }

    [PatchPostfix]
    public static void Postfix(object __instance, ref Vector3? __result)
    {
        try
        {
            if (Along.Aim != HerAim.Marksman || !SainFight.Hers(__instance))
            {
                return;
            }

            if (!ReferenceEquals(_for, __instance) || Time.time >= _until)
            {
                _for = __instance;
                _until = Time.time + PickEvery;
                _head = UnityEngine.Random.value < HeadChance;
            }

            var at = _head ? At(__instance, Head) ?? At(__instance, Chest) : At(__instance, Chest) ?? At(__instance, Head);
            if (at.HasValue)
            {
                __result = at;
            }
        }
        catch (Exception ex)
        {
            SainFight.Failed("aiming for the head or chest", ex);
        }
    }

    private static Vector3? At(object target, object[] part) => _canShoot.Invoke(target, part) is true ? _point.Invoke(target, part) as Vector3? : null;

    internal static void Clear() => _for = null;
}

/// <summary>Her shots kick less: what "Her aim" leaves of SAIN's recoil.</summary>
public class SainRecoilPatch : SainPatch
{
    protected override string Where => SainFight.Weapon + "Recoil";
    protected override string What => "calculateRecoil";

    private static readonly string[] Angles = { "_currentRecoilVertAngle", "_currentRecoilHorizAngle" };

    [PatchPostfix]
    public static void Postfix(object __instance)
    {
        try
        {
            var factor = Along.RecoilFactor;
            if (factor >= 1f || !SainFight.Hers(__instance))
            {
                return;
            }

            foreach (var name in Angles)
            {
                var angle = SainFight.Field(__instance, name);
                angle?.SetValue(__instance, (float)angle.GetValue(__instance) * factor);
            }
        }
        catch (Exception ex)
        {
            SainFight.Failed("her recoil", ex);
        }
    }
}

/// <summary>
/// SAIN looks for friends in the line of fire only for a bot with a squad, and hers is her alone: she could shoot through
/// the player. For her the check is always made; it stops a shot for anyone in the way who isn't her enemy.
/// </summary>
public class SainLineOfFirePatch : SainPatch
{
    private const int Blocked = 1;

    protected override string Where => SainFight.FriendlyFire;
    protected override string What => "UpdateFriendlyFireStatus";

    private static MethodInfo _check;
    private static PropertyInfo _status;

    protected override MethodBase GetTargetMethod()
    {
        var type = AccessTools.TypeByName(Where) ?? throw new InvalidOperationException($"SAIN has no {Where}");
        _check = AccessTools.Method(type, "CheckFriendlyFire") ?? throw new InvalidOperationException("SAIN's line of fire check wasn't found");
        _status = AccessTools.Property(type, "FriendlyFireStatus") ?? throw new InvalidOperationException("SAIN's line of fire result wasn't found");
        if (Enum.GetName(_status.PropertyType, Blocked) != "FriendlyBlock")
        {
            throw new InvalidOperationException("SAIN's line of fire results have changed");
        }

        return AccessTools.GetDeclaredMethods(type).Single(m => m.Name == What && m.GetParameters()[0].ParameterType == typeof(float));
    }

    [PatchPostfix]
    public static void Postfix(object __instance, float distance, Vector3 weaponFirePort, Vector3 weaponPointDirection, object bot, ref bool __result)
    {
        try
        {
            if (!__result || !SainFight.Hers(__instance))
            {
                return;
            }

            var status = _check.Invoke(null, new[] { weaponFirePort, distance, weaponPointDirection, bot });
            if (Convert.ToInt32(status) != Blocked)
            {
                return;
            }

            _status.SetValue(__instance, status);
            __result = false;
            SainFight.Now("line of fire", 5f, () => "you (or someone who isn't an enemy) are in her line of fire; she holds the shot");
        }
        catch (Exception ex)
        {
            SainFight.Failed("keeping you out of her line of fire", ex);
        }
    }
}

/// <summary>Her grenades: none while the player pushes or is near where it would land, none when she has a shot, and not one after another.</summary>
public class SainThrowPatch : SainPatch
{
    private const float ClearOfPlayer = 15f;
    private const float Every = 30f;

    protected override string Where => SainFight.Weapon + "GrenadeThrowDecider";
    protected override string What => "GetDecision";

    private static float _next;

    [PatchPrefix]
    public static bool Prefix(object __instance, object enemy, ref string reason, ref bool __result)
    {
        try
        {
            if (enemy == null || !SainFight.Hers(__instance))
            {
                return true;
            }

            var bot = SainFight.BotOf(__instance);
            // One already leaving her hand is finished
            if (bot.WeaponManager?.Grenades?.ThrowindNow == true)
            {
                return true;
            }

            var main = Along.Main;
            var place = SainFight.Get(enemy, "LastKnownPosition") as Vector3?;
            var why = Time.time < _next ? "she threw one a moment ago"
                : SainFight.Get(enemy, "IsVisible") is true && SainFight.Get(enemy, "CanShoot") is true ? "she has a shot"
                : place == null || main == null ? "she doesn't know where"
                : Vector3.Distance(place.Value, main.Position) < ClearOfPlayer ? "you're too near them"
                : Along.PlayerLeads(place.Value) ? "you're pushing"
                : null;
            if (why == null)
            {
                return true;
            }

            reason = why;
            __result = false;
            return false;
        }
        catch (Exception ex)
        {
            SainFight.Failed("her grenades", ex);
            return true;
        }
    }

    [PatchPostfix]
    public static void Postfix(object __instance, string reason, bool __result)
    {
        if (__result && reason == "startThrow" && SainFight.Hers(__instance))
        {
            _next = Time.time + Every;
            SainFight.Now("throw", 1f, () => "she throws a grenade");
        }
    }

    internal static void Clear() => _next = 0f;
}

/// <summary>
/// SAIN keeps a grenade as a danger until its object is gone, so a dud is one for good: on 4.1 one held her in place for
/// five minutes, deaf to everything. For her: no dodging one thrown long ago (a fuse is about 3.5 s), nor one she is already clear of.
/// </summary>
public class SainGrenadeAvoidPatch : SainPatch
{
    internal const float Safe = 10f;
    private const float Stale = 7f;

    protected override string Where => SainFight.Weapon + "GrenadeReactionClass";
    protected override string What => "ShallAvoidGrenade";

    private static object _dropped;

    [PatchPostfix]
    public static void Postfix(object __instance, ref bool __result)
    {
        try
        {
            if (!__result || !SainFight.Hers(__instance))
            {
                return;
            }

            var grenade = SainFight.Get(__instance, "DangerGrenade");
            var age = SainFight.Get(grenade, "TimeSinceThrown") is float seconds ? seconds : 0f;
            var away = SainFight.Get(__instance, "GrenadeDangerPoint") is Vector3 danger ? Vector3.Distance(SainFight.BotOf(__instance).Position, danger) : 0f;
            if (grenade == null || (age < Stale && away < Safe))
            {
                return;
            }

            __result = false;
            if (!ReferenceEquals(grenade, _dropped))
            {
                _dropped = grenade;
                SainFight.Line(age >= Stale
                    ? $"SAIN still had her dodging a grenade thrown {age:0} s ago, {away:0} m from her (it never went off); she stops"
                    : $"a grenade {away:0} m from her; she is clear of it, so she doesn't dodge and keeps fighting");
            }
        }
        catch (Exception ex)
        {
            SainFight.Failed("grenades she is clear of", ex);
        }
    }

    internal static void Clear() => _dropped = null;
}

/// <summary>SAIN picks a new spot to dodge to every second and a half, from where the bot is by then: one grenade took her 39 m off. She moves once for each.</summary>
public class SainGrenadePickPatch : SainPatch
{
    protected override string Where => SainFight.Solo + "AvoidGrenadeAction";
    protected override string What => "ShallPickNewDestination";

    [PatchPrefix]
    public static bool Prefix(object __instance, Vector3 dangerPoint, ref bool __result)
    {
        try
        {
            if (!SainFight.Hers(__instance))
            {
                return true;
            }

            var goes = SainFight.Field(__instance, "_destination")?.GetValue(__instance) is Vector3;
            var same = SainFight.Field(__instance, "_committedDanger")?.GetValue(__instance) is Vector3 committed && (dangerPoint - committed).sqrMagnitude <= 16f;
            if (goes && same)
            {
                __result = false;
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            SainFight.Failed("one move for each grenade", ex);
            return true;
        }
    }
}

/// <summary>With the player further from the grenade than she is, her dodge leans toward them.</summary>
public class SainGrenadeEscapePatch : SainPatch
{
    protected override string Where => SainFight.Weapon + "GrenadeReactionClass";
    protected override string What => "GetEscapeDirection";

    [PatchPrefix]
    public static bool Prefix(object __instance, ref Vector3 __result)
    {
        try
        {
            var main = Along.Main;
            if (main == null || !SainFight.Hers(__instance) || !(SainFight.Get(__instance, "GrenadeDangerPoint") is Vector3 danger))
            {
                return true;
            }

            var from = SainFight.BotOf(__instance).Position;
            var away = from - danger;
            var toPlayer = main.Position - from;
            away.y = 0f;
            toPlayer.y = 0f;
            if (away.sqrMagnitude < 0.01f || toPlayer.magnitude < 2f || Vector3.Distance(main.Position, danger) < away.magnitude + 2f)
            {
                return true;
            }

            var lean = (away.normalized + toPlayer.normalized).normalized;
            if (Vector3.Dot(lean, away.normalized) < 0.2f)
            {
                return true;
            }

            __result = lean;
            SainFight.Now("dodge", 3f, () => $"a grenade {away.magnitude:0} m from her; she dodges toward you");
            return false;
        }
        catch (Exception ex)
        {
            SainFight.Failed("dodging toward you", ex);
            return true;
        }
    }
}
