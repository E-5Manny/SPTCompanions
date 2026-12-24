using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using EFT;
using HarmonyLib;
using Newtonsoft.Json.Linq;

namespace SPTCompanions.Client.Raid;

/// <summary>
/// Hooks into other mods she works with, found by name the first time a raid starts (every plugin is
/// loaded by then). Each is optional: one that isn't there is logged and left out.
/// - SAIN: its extract layer never takes her (she leaves with the player).
/// - Fem Reshape Everything: her body is reshaped like another player's, so its "PMC bots" switch, off by
///   default, doesn't decide it, and with a shape of her own: one of its saved presets ("Rhea"), given to her
///   profile the way it keeps a Fika player's own shape. Otherwise she would get its one set of sliders.
/// - ORBIT: she is kept out of its squads and never put to sleep far from the player.
/// - SAIN's fight decisions: she covers, the player leads. When SAIN would send her to search for an enemy,
///   rush one or move up to engage, she does so only while the player is pushing toward them; otherwise she
///   shoots from where she is if she sees them, or takes cover near the player.
/// </summary>
internal static class SoftHooks
{
    private const string Tag = "Rhea in raid";
    private static readonly Harmony Harmony = new Harmony(CompanionsPlugin.Guid + ".along");
    private static bool _done;

    private static Type _femGroup;
    private static FieldInfo _femPlayer;
    private static FieldInfo _femGroupField;
    private static object _femPlayers;
    private static MethodInfo _orbitExclude;
    private static MethodInfo _orbitSleep;

    // SAIN's combat decisions, as numbers (its enum isn't ours to name)
    private static int _search = -1, _rush = -1, _engage = -1, _stand = -1, _distant = -1, _cover = -1, _none = -1, _freeze = -1, _shift = -1;
    private static PropertyInfo _decisionBot;
    private static PropertyInfo _enemyVisible;
    private static PropertyInfo _enemyCanShoot;
    private static PropertyInfo _enemyDistance;
    private const float DistantFrom = 60f;
    private static string _lastSwap;

    // SAIN's own mark of which of its layers is on (see ReleaseSain)
    private static bool _sainLooked;
    private static MethodInfo _sainGet;
    private static PropertyInfo _sainLayer;
    private static object _sainNone;
    private static PropertyInfo _sainGoal;
    private static PropertyInfo _sainLastKnown;
    private static PropertyInfo _sainKnownAge;
    private static float _nextClearLine;
    private static int _clears;

    internal static void EnsureHooked()
    {
        if (_done)
        {
            return;
        }

        _done = true;
        Hook("SAIN.Layers.ExtractLayer", "IsActive", nameof(ExtractPrefix), prefix: true, "SAIN's extract (she might walk to an exit alone)");

        _femGroup = AccessTools.TypeByName("FemReshapeEverything.Group");
        Hook("FemReshapeEverything.GearReader", "Identify", nameof(FemPostfix), prefix: false,
            "Fem Reshape Everything (she is reshaped only with its \"PMC bots\" switch on)");

        HookDecisions();
        HookCover();
        HookShooting();
        HookGrenades();

        var orbit = AccessTools.TypeByName("Orbit.Api.OrbitBotControl");
        _orbitExclude = orbit == null ? null : AccessTools.Method(orbit, "ExcludeBot");
        _orbitSleep = orbit == null ? null : AccessTools.Method(orbit, "SetBotSleepAllowed");
        CompanionsPlugin.Log.LogInfo(orbit == null ? $"{Tag}: ORBIT isn't loaded; nothing to tell it." : $"{Tag}: ORBIT found; she is kept out of it.");
    }

    private static void Hook(string typeName, string methodName, string patch, bool prefix, string what)
    {
        var type = AccessTools.TypeByName(typeName);
        var target = type == null ? null : AccessTools.Method(type, methodName);
        if (target == null)
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: not hooked: {what}.");
            return;
        }

        try
        {
            var method = new HarmonyMethod(AccessTools.Method(typeof(SoftHooks), patch));
            Harmony.Patch(target, prefix: prefix ? method : null, postfix: prefix ? null : method);
            CompanionsPlugin.Log.LogInfo($"{Tag}: hooked {typeName}.{methodName}.");
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: couldn't hook {what}: {ex.Message}");
        }
    }

    private static void HookDecisions()
    {
        const string what = "SAIN's fight decisions (she may go after enemies instead of staying with you)";
        var type = AccessTools.TypeByName("SAIN.SAINComponent.Classes.Decision.EnemyDecisionClass");
        var target = type == null ? null : AccessTools.Method(type, "GetDecision");
        var decision = target?.GetParameters().Length > 0 ? target.GetParameters()[0].ParameterType.GetElementType() : null;
        if (target == null || decision == null || !decision.IsEnum || Enum.GetUnderlyingType(decision) != typeof(int))
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: not hooked: {what}.");
            return;
        }

        try
        {
            int Value(string name) => (int)Enum.Parse(decision, name);
            _search = Value("Search");
            _rush = Value("RushEnemy");
            _engage = Value("MoveToEngage");
            _stand = Value("StandAndShoot");
            _distant = Value("ShootDistantEnemy");
            _cover = Value("SeekCover");
            _none = Value("None");
            _freeze = Value("Freeze");
            _shift = Value("ShiftCover");
            _decisionBot = AccessTools.Property(type, "BotOwner");
            Harmony.Patch(target, postfix: new HarmonyMethod(AccessTools.Method(typeof(SoftHooks), nameof(DecisionPostfix))));
            CompanionsPlugin.Log.LogInfo($"{Tag}: hooked {type.FullName}.GetDecision (she shoots from where she is and never runs at the enemy).");
        }
        catch (Exception ex)
        {
            _search = -1;
            CompanionsPlugin.Log.LogWarning($"{Tag}: couldn't hook {what}: {ex.Message}");
        }
    }

    // Cover near the player: SAIN takes cover from any collider within 35 m of the bot, which took her 20-40 m off
    // against a far sniper. She fights within about 20 m of the player (the user's number), so cover past that is
    // left out; with none that near, the one nearest the player (up to CoverLast) is kept rather than none.
    // Holding a spot (the order wheel) the same is measured from the spot, closer: she fights from about there
    // 2026-12-22, the user: her running off "to get an angle" looks bad, so following it is 15/18/20 m (was 20/24/30; 12/15/16 was too close, the user)
    // 2026-12-23, the user: in a close fight with RUAF she ran 13 m back to cover while they fought it out at 24 m.
    // With her enemy within CloseFightRange of the player, cover (to reload or patch up) must be right by them.
    private static float CoverNear(BotOwner bot) => Command.Holding ? 10f : CloseFightNow(bot) ? 6f : 15f;
    private static float CoverKeep(BotOwner bot) => Command.Holding ? 12f : CloseFightNow(bot) ? 8f : 18f;
    private static float CoverLast(BotOwner bot) => Command.Holding ? 14f : CloseFightNow(bot) ? 9f : 20f;

    // A close fight: her enemy is, or was in the last few seconds, this near the player
    internal const float CloseFightRange = 35f;

    /// <summary>Her enemy is (or was in the last 8 s) within <see cref="CloseFightRange"/> of the player.</summary>
    internal static bool CloseFightNow(BotOwner bot)
    {
        var main = Along.Main;
        var place = Along.EnemyPlace(bot, out var age);
        return main != null && place.HasValue && age <= 8f && place.Value != UnityEngine.Vector3.zero
               && UnityEngine.Vector3.Distance(place.Value, main.Position) <= CloseFightRange;
    }
    private static string FromWhom => Command.Holding ? "her spot" : "you";

    // What SAIN's cover finder last left her near the player, and when: at range she fights from that cover
    private static float _coverSeenAt = -100f;
    private static int _coverNearCount;

    /// <summary>SAIN's cover finder left her cover near the player in the last few seconds (or hasn't looked yet).</summary>
    private static bool CoverNearYou => UnityEngine.Time.time - _coverSeenAt > 6f || _coverNearCount > 0;
    private static object _coverGivenUp;
    private static PropertyInfo _coverPosition;
    private static PropertyInfo _coverInUse;
    private static PropertyInfo _coverMovingTo;
    private static readonly System.Collections.Generic.Dictionary<Type, PropertyInfo> BotOwners = new System.Collections.Generic.Dictionary<Type, PropertyInfo>();
    private static float _nextCoverLine;
    private static int _coverDropped;
    private static bool _dogfightLined;

    private static void HookCover()
    {
        Hook("SAIN.Components.CoverFinder.CoverFinderComponent", "sort", nameof(CoverSortPostfix), prefix: false,
            "SAIN's cover finder (she may take cover far from you)");
        Hook("SAIN.SAINComponent.Classes.SAINCoverClass", "UpdateCover", nameof(CoverUpdatePrefix), prefix: true,
            "SAIN's cover keeping (she may stay in cover after you have moved on)");
        Hook("SAIN.SAINComponent.Classes.Mover.DogFight", "DogFightMove", nameof(DogFightPrefix), prefix: true,
            "SAIN's close fighting (she may walk up to the enemy when there is no cover)");
        Hook("SAIN.SAINComponent.Classes.Decision.BotDecisionManager", "ContinueMoveToCover", nameof(KeepRunningPrefix), prefix: true,
            "SAIN's run to cover (she may run on to cover with an enemy in her sights)");
        var cover = AccessTools.TypeByName("SAIN.SAINComponent.Classes.SAINCoverClass");
        _coverInUse = cover == null ? null : AccessTools.Property(cover, "CoverInUse");
        _coverMovingTo = cover == null ? null : AccessTools.Property(cover, "CoverPoint_MovingTo");
    }

    // Her shooting: SAIN's recoil per shot, and its suppressing fire at enemies nobody can see
    private static FieldInfo _recoilVert;
    private static FieldInfo _recoilHoriz;
    private static MethodInfo _suppressReset;
    private static FieldInfo _suppressing;
    private static float _nextHoldLine;
    private static int _holds;
    private static bool _coverLined;

    // Grenades (2026-12-22, the user: her running off to dodge one looks bad). SAIN's AvoidGrenadeAction picks a
    // spot 14-22 m away from the grenade, then picks another from where she is every 1.5 s and on arriving, for as
    // long as the grenade is within 18 m: one grenade took her 8 -> 17 -> 39 m from the player. For her: one move
    // per grenade, leaning toward the player when the player is on the safe side, and none at all when she is
    // already GrenadeSafe m from it (her limbs are 750).
    private const float GrenadeSafe = 10f;
    private static FieldInfo _grenadeDestination;
    private static FieldInfo _grenadeCommitted;
    private static PropertyInfo _grenadeDanger;
    private static int _grenadeHeld;
    private static float _nextGrenadeLine;
    private const float GrenadeStale = 7f;
    private static PropertyInfo _dangerGrenade;
    private static PropertyInfo _grenadeAge;
    private static object _grenadeDropped;

    private static void HookGrenades()
    {
        var action = AccessTools.TypeByName("SAIN.Layers.Combat.Solo.AvoidGrenadeAction");
        _grenadeDestination = action == null ? null : AccessTools.Field(action, "_destination");
        _grenadeCommitted = action == null ? null : AccessTools.Field(action, "_committedDanger");
        if (_grenadeDestination != null && _grenadeCommitted != null)
        {
            Hook("SAIN.Layers.Combat.Solo.AvoidGrenadeAction", "ShallPickNewDestination", nameof(GrenadePickPrefix), prefix: true,
                "SAIN's grenade dodging (she may run far from you, picking a new spot every second and a half)");
        }
        else
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: not hooked: SAIN's grenade dodging (its fields weren't found).");
        }

        var reaction = AccessTools.TypeByName("SAIN.SAINComponent.Classes.WeaponFunction.GrenadeReactionClass");
        _grenadeDanger = reaction == null ? null : AccessTools.Property(reaction, "GrenadeDangerPoint");
        Hook("SAIN.SAINComponent.Classes.WeaponFunction.GrenadeReactionClass", "GetEscapeDirection", nameof(GrenadeEscapePrefix), prefix: true,
            "SAIN's grenade escape direction (she may dodge away from you)");

        _dangerGrenade = reaction == null ? null : AccessTools.Property(reaction, "DangerGrenade");
        var tracker = AccessTools.TypeByName("SAIN.SAINComponent.SubComponents.GrenadeTrackerClass");
        _grenadeAge = tracker == null ? null : AccessTools.Property(tracker, "TimeSinceThrown");
        if (_dangerGrenade != null && _grenadeAge != null && _grenadeDanger != null)
        {
            Hook("SAIN.SAINComponent.Classes.WeaponFunction.GrenadeReactionClass", "ShallAvoidGrenade", nameof(GrenadeShallAvoidPostfix), prefix: false,
                "SAIN's grenade danger (a grenade that never goes off can hold her in place for the rest of the raid)");
        }
        else
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: not hooked: SAIN's grenade danger (its members weren't found).");
        }
    }

    // GrenadeReactionClass.ShallAvoidGrenade(): SAIN keeps a grenade on its list until the grenade object is
    // destroyed, so a dud stays a danger forever. Seen 2026-12-23: one 14 m from her held her in SAIN's Avoid Threat
    // layer (priority 80, over every layer of ours) for five minutes, standing still, deaf to Regroup and Search,
    // until the cut-off rule brought her to the player. For her: no dodging a grenade thrown more than GrenadeStale s
    // ago (SAIN itself reckons a fuse at 3.5 s), nor one she is already GrenadeSafe m clear of (she stays put there
    // anyway, see GrenadePickPrefix), so her other layers run: she shoots, follows and takes orders.
    private static void GrenadeShallAvoidPostfix(object __instance, ref bool __result)
    {
        if (!__result || !Along.Active || !CompanionsPlugin.RaidFollow.Value)
        {
            return;
        }

        try
        {
            var bot = BotOf(__instance);
            if (!Along.IsHer(bot))
            {
                return;
            }

            var grenade = _dangerGrenade.GetValue(__instance);
            if (grenade == null)
            {
                return;
            }

            var age = (float)_grenadeAge.GetValue(grenade);
            var danger = _grenadeDanger.GetValue(__instance) as UnityEngine.Vector3?;
            var away = danger.HasValue ? UnityEngine.Vector3.Distance(bot.Position, danger.Value) : 0f;
            if (age < GrenadeStale && away < GrenadeSafe)
            {
                return;
            }

            __result = false;
            if (!ReferenceEquals(grenade, _grenadeDropped))
            {
                _grenadeDropped = grenade;
                CompanionsPlugin.Log.LogInfo(age >= GrenadeStale
                    ? $"{Tag}: SAIN still had her dodging a grenade thrown {age:0} s ago, {away:0} m from her (it never went off); she stops."
                    : $"{Tag}: a grenade {away:0} m from her; she is clear of it, so she doesn't dodge and keeps fighting.");
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: SAIN's grenade danger: {ex.Message}");
        }
    }

    // AvoidGrenadeAction.ShallPickNewDestination(Vector3 dangerPoint): for her, a new spot only for a new grenade
    // (SAIN's own 4 m test), and none when she is already far enough from it.
    private static bool GrenadePickPrefix(object __instance, UnityEngine.Vector3 dangerPoint, ref bool __result)
    {
        if (!Along.Active || !CompanionsPlugin.RaidFollow.Value)
        {
            return true;
        }

        try
        {
            var bot = BotOf(__instance);
            if (!Along.IsHer(bot))
            {
                return true;
            }

            var destination = _grenadeDestination.GetValue(__instance) as UnityEngine.Vector3?;
            var committed = (UnityEngine.Vector3)_grenadeCommitted.GetValue(__instance);
            var sameGrenade = (dangerPoint - committed).sqrMagnitude <= 16f;
            if (destination.HasValue && sameGrenade)
            {
                __result = false;
                return false;
            }

            var away = UnityEngine.Vector3.Distance(bot.Position, dangerPoint);
            if (away >= GrenadeSafe)
            {
                __result = false;
                _grenadeHeld++;
                if (CompanionsPlugin.RaidTrace.Value && UnityEngine.Time.time >= _nextGrenadeLine)
                {
                    _nextGrenadeLine = UnityEngine.Time.time + 5f;
                    CompanionsPlugin.Log.LogInfo($"{Tag}: a grenade {away:0} m from her; far enough, she stays put ({_grenadeHeld} time(s)).");
                    _grenadeHeld = 0;
                }

                return false;
            }

            if (CompanionsPlugin.RaidTrace.Value && !sameGrenade)
            {
                CompanionsPlugin.Log.LogInfo($"{Tag}: a grenade {away:0} m from her; she moves once and stays there.");
            }

            return true;
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: SAIN's grenade dodging: {ex.Message}");
            return true;
        }
    }

    // GrenadeReactionClass.GetEscapeDirection(): straight away from the grenade. For her, when the player is on the
    // safe side (further from the grenade than she is), it leans toward the player, so the dodge brings her to them.
    private static bool GrenadeEscapePrefix(object __instance, ref UnityEngine.Vector3 __result)
    {
        if (!Along.Active || !CompanionsPlugin.RaidFollow.Value || _grenadeDanger == null)
        {
            return true;
        }

        try
        {
            var bot = BotOf(__instance);
            var main = Along.Main;
            if (!Along.IsHer(bot) || main == null || !(_grenadeDanger.GetValue(__instance) is UnityEngine.Vector3 danger))
            {
                return true;
            }

            var away = bot.Position - danger;
            var toPlayer = main.Position - bot.Position;
            away.y = 0f;
            toPlayer.y = 0f;
            if (away.sqrMagnitude < 0.01f || toPlayer.magnitude < 2f
                || UnityEngine.Vector3.Distance(main.Position, danger) < away.magnitude + 2f)
            {
                return true;
            }

            var lean = (away.normalized + toPlayer.normalized).normalized;
            if (UnityEngine.Vector3.Dot(lean, away.normalized) < 0.2f)
            {
                return true;
            }

            __result = lean;
            return false;
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: SAIN's grenade escape: {ex.Message}");
            return true;
        }
    }

    private static void HookShooting()
    {
        var recoil = AccessTools.TypeByName("SAIN.SAINComponent.Classes.WeaponFunction.Recoil");
        _recoilVert = recoil == null ? null : AccessTools.Field(recoil, "_currentRecoilVertAngle");
        _recoilHoriz = recoil == null ? null : AccessTools.Field(recoil, "_currentRecoilHorizAngle");
        if (_recoilVert != null && _recoilHoriz != null)
        {
            Hook("SAIN.SAINComponent.Classes.WeaponFunction.Recoil", "calculateRecoil", nameof(RecoilPostfix), prefix: false,
                "SAIN's recoil (her aim keeps all of it)");
        }
        else
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: not hooked: SAIN's recoil (her aim keeps all of it).");
        }

        var suppress = AccessTools.TypeByName("SAIN.SAINComponent.Classes.WeaponFunction.SAINBotSuppressClass");
        _suppressReset = suppress == null ? null : AccessTools.Method(suppress, "ResetSuppressing");
        _suppressing = suppress == null ? null : AccessTools.Field(suppress, "SuppressingTarget");
        Hook("SAIN.SAINComponent.Classes.WeaponFunction.SAINBotSuppressClass", "TrySuppressAnyEnemy", nameof(SuppressPrefix), prefix: true,
            "SAIN's suppressing fire (she may empty her magazines at enemies she can't see)");
    }

    /// <summary>Her shots kick less: what "Her aim" leaves of SAIN's recoil.</summary>
    private static void RecoilPostfix(object __instance)
    {
        try
        {
            var factor = Along.RecoilFactor;
            if (factor >= 1f || !Along.Active || !Along.IsHer(BotOf(__instance)))
            {
                return;
            }

            _recoilVert.SetValue(__instance, (float)_recoilVert.GetValue(__instance) * factor);
            _recoilHoriz.SetValue(__instance, (float)_recoilHoriz.GetValue(__instance) * factor);
        }
        catch
        {
            // SAIN's recoil stands
        }
    }

    /// <summary>
    /// Suppressing fire (SAIN shooting at where an enemy was, from cover) only while the player pushes: then she
    /// covers them. Otherwise she holds her fire until she sees one; at a far enemy it only emptied her magazines.
    /// </summary>
    private static bool SuppressPrefix(object __instance, ref bool __result)
    {
        if (!Along.Active || !CompanionsPlugin.RaidFollow.Value)
        {
            return true;
        }

        try
        {
            var bot = BotOf(__instance);
            if (!Along.IsHer(bot))
            {
                return true;
            }

            var place = Along.EnemyPlace(bot);
            if (place.HasValue && Along.PlayerLeads(place.Value))
            {
                if (!_coverLined && CompanionsPlugin.RaidTrace.Value)
                {
                    _coverLined = true;
                    CompanionsPlugin.Log.LogInfo($"{Tag}: you're pushing; she covers you with suppressing fire.");
                }

                return true;
            }

            _coverLined = false;
            if (_suppressing != null && (bool)_suppressing.GetValue(__instance))
            {
                _suppressReset?.Invoke(__instance, null);
            }

            _holds++;
            if (CompanionsPlugin.RaidTrace.Value && UnityEngine.Time.time >= _nextHoldLine)
            {
                _nextHoldLine = UnityEngine.Time.time + 10f;
                CompanionsPlugin.Log.LogInfo($"{Tag}: SAIN wanted her to lay down suppressing fire; you aren't pushing, so she holds fire until she sees one ({_holds} time(s)).");
                _holds = 0;
            }

            __result = false;
            return false;
        }
        catch
        {
            return true;
        }
    }

    /// <summary>The bot a SAIN object belongs to: every one of them has a BotOwner property.</summary>
    private static BotOwner BotOf(object instance)
    {
        if (instance == null)
        {
            return null;
        }

        var type = instance.GetType();
        if (!BotOwners.TryGetValue(type, out var property))
        {
            property = AccessTools.Property(type, "BotOwner");
            BotOwners[type] = property;
        }

        return property?.GetValue(instance) as BotOwner;
    }

    private static float FromPlayer(object point)
    {
        var main = Along.Main;
        if (point == null || main == null)
        {
            return 0f;
        }

        if (_coverPosition == null || _coverPosition.DeclaringType != point.GetType())
        {
            _coverPosition = AccessTools.Property(point.GetType(), "Position");
        }

        return _coverPosition?.GetValue(point) is UnityEngine.Vector3 position ? UnityEngine.Vector3.Distance(position, Command.Anchor(main)) : 0f;
    }

    // CoverFinderComponent.sort(int coverCount, List<CoverPoint> points), after each search: her list keeps only
    // cover close to the player. With none there, SAIN's own fallback is the close-fight step (made defensive below).
    private static void CoverSortPostfix(object __instance, System.Collections.IList __1)
    {
        if (!Along.Active || __1 == null || !CompanionsPlugin.RaidFollow.Value)
        {
            return;
        }

        try
        {
            if (!Along.IsHer(BotOf(__instance)))
            {
                return;
            }

            _coverSeenAt = UnityEngine.Time.time;
            _coverNearCount = 0;
            if (__1.Count == 0)
            {
                return;
            }

            var bot = BotOf(__instance);
            var near = CoverNear(bot);
            object nearest = null;
            var best = float.MaxValue;
            for (var i = __1.Count - 1; i >= 0; i--)
            {
                var far = FromPlayer(__1[i]);
                if (far > near)
                {
                    if (far < best)
                    {
                        best = far;
                        nearest = __1[i];
                    }

                    __1.RemoveAt(i);
                    _coverDropped++;
                }
            }

            if (__1.Count == 0 && nearest != null && best <= CoverLast(bot))
            {
                __1.Add(nearest);
                _coverDropped--;
            }

            _coverNearCount = __1.Count;

            if (CompanionsPlugin.RaidTrace.Value && _coverDropped > 0 && UnityEngine.Time.time >= _nextCoverLine)
            {
                CompanionsPlugin.Log.LogInfo($"{Tag}: SAIN's cover: {_coverDropped} point(s) more than {near:0} m from {FromWhom} left out; {__1.Count} near {FromWhom}.");
                _nextCoverLine = UnityEngine.Time.time + 5f;
                _coverDropped = 0;
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: SAIN's cover: {ex.Message}");
        }
    }

    // SAINCoverClass.UpdateCover(Enemy): cover she holds, or is on her way to, that the player has left behind is
    // given up, so SAIN picks again from what is near them.
    private static void CoverUpdatePrefix(object __instance)
    {
        if (!Along.Active || !CompanionsPlugin.RaidFollow.Value || _coverInUse == null)
        {
            return;
        }

        try
        {
            var bot = BotOf(__instance);
            if (!Along.IsHer(bot))
            {
                return;
            }

            var keep = CoverKeep(bot);
            foreach (var property in new[] { _coverInUse, _coverMovingTo })
            {
                var point = property?.GetValue(__instance);
                var far = FromPlayer(point);
                if (point != null && far > keep)
                {
                    property.SetValue(__instance, null);
                    if (CompanionsPlugin.RaidTrace.Value && !ReferenceEquals(point, _coverGivenUp))
                    {
                        _coverGivenUp = point;
                        CompanionsPlugin.Log.LogInfo($"{Tag}: she gives up cover {far:0} m from {FromWhom}, to stay near {FromWhom}.");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: SAIN's cover keeping: {ex.Message}");
        }
    }

    // BotDecisionManager.ContinueMoveToCover(): once SAIN sends her to a cover spot it keeps her running there
    // without asking its fight decisions again, so our "shoot from where she is" never had a say: in a close fight
    // (RUAF at 24 m, 2026-12-23) she ran off to cover with them in her sights. For her, with her enemy in sight, in
    // range of her gun and within CloseFightRange, she stops there and SAIN decides again (she shoots).
    private static float _nextRunLine;

    private static bool KeepRunningPrefix(object __instance, ref bool __result)
    {
        if (!Along.Active || !CompanionsPlugin.RaidFollow.Value)
        {
            return true;
        }

        try
        {
            var bot = BotOf(__instance);
            if (!Along.IsHer(bot))
            {
                return true;
            }

            var enemy = bot.Memory?.GoalEnemy;
            if (enemy?.Person == null || !enemy.IsVisible || !enemy.CanShoot)
            {
                return true;
            }

            var distance = UnityEngine.Vector3.Distance(bot.Position, enemy.Person.Position);
            if (distance > CloseFightRange)
            {
                return true;
            }

            __result = false;
            if (CompanionsPlugin.RaidTrace.Value && UnityEngine.Time.time >= _nextRunLine)
            {
                _nextRunLine = UnityEngine.Time.time + 5f;
                CompanionsPlugin.Log.LogInfo($"{Tag}: SAIN was running her on to cover with the enemy in her sights {distance:0} m off; she stops and shoots.");
            }

            return false;
        }
        catch
        {
            return true;
        }
    }

    // DogFight.DogFightMove(bool aggressive, Enemy enemy): "aggressive" walks the bot up to the enemy. For her it is
    // aggressive only while the player leads: otherwise she still backs off and strafes, but doesn't close in.
    private static void DogFightPrefix(object __instance, ref bool aggressive)
    {
        if (!aggressive || !Along.Active || !CompanionsPlugin.RaidFollow.Value)
        {
            return;
        }

        try
        {
            var bot = BotOf(__instance);
            var place = Along.IsHer(bot) ? Along.EnemyPlace(bot) : null;
            if (Along.IsHer(bot) && !(place.HasValue && Along.PlayerLeads(place.Value)))
            {
                aggressive = false;
                if (CompanionsPlugin.RaidTrace.Value && !_dogfightLined)
                {
                    _dogfightLined = true;
                    CompanionsPlugin.Log.LogInfo($"{Tag}: SAIN's close fighting would walk her up to the enemy; she holds her ground instead.");
                }
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: SAIN's close fighting: {ex.Message}");
        }
    }

    // GetDecision(out ECombatDecision result, Enemy enemy, EnemyList knownEnemies): the enum is an int underneath.
    // A marksman in support, like BirdEye (the user, 2026-12-21: "snipe enemies from afar", not run at them):
    // - an enemy in sight she can shoot: she shoots from where she is, SAIN's long-range fire past 60 m (aimed down
    //   the sights, held for as long as she has the shot, where SAIN alone fires two seconds in six). Only hit in
    //   the last few seconds and under half her health does she go behind cover near the player first. Sent to
    //   cover with a target in sight (the build before) she walked off and fired on the move, which read as
    //   suppressing fire, and a marked Scav sniper at 218 m never got an aimed shot.
    // - no shot: never SAIN's search, rush or move-up, which walked her at the enemy in odd lines. Hit lately, she
    //   gets to cover; with the player pushing, her following takes her along behind them; otherwise cover near
    //   the player, or with none, no fight decision at all: her overwatch and her following take over.
    private const float CloseFight = 25f;
    // Hit this recently and with no shot, she gets to cover
    private const float HitFor = 10f;
    // Hit this recently and under this share of her health, she gets to cover even with a shot
    private const float HurtFor = 4f;
    private const float HurtBelow = 0.5f;

    private static void DecisionPostfix(object __instance, ref int result, object enemy)
    {
        if (!Along.Active || _search < 0 || !CompanionsPlugin.RaidFollow.Value)
        {
            return;
        }

        var pushes = result == _search || result == _rush || result == _engage;
        var holds = result == _stand || result == _distant;
        var waits = result == _cover || result == _freeze || result == _shift;
        if (!pushes && !holds && !waits)
        {
            return;
        }

        try
        {
            var bot = _decisionBot?.GetValue(__instance) as BotOwner;
            if (!Along.IsHer(bot))
            {
                return;
            }

            if (enemy != null && (_enemyVisible == null || _enemyVisible.DeclaringType != enemy.GetType()))
            {
                var type = enemy.GetType();
                _enemyVisible = AccessTools.Property(type, "IsVisible");
                _enemyCanShoot = AccessTools.Property(type, "CanShoot");
                _enemyDistance = AccessTools.Property(type, "RealDistance");
            }

            var sees = enemy != null && _enemyVisible?.GetValue(enemy) is true;
            var shoots = sees && (_enemyCanShoot == null || _enemyCanShoot.GetValue(enemy) is true);
            var distance = enemy != null && _enemyDistance?.GetValue(enemy) is float d ? d : 0f;
            int choice;
            string now;
            if (shoots)
            {
                if (Along.HitRecently(bot, HurtFor) && distance > CloseFight && HealthShare(bot) < HurtBelow && CoverNearYou)
                {
                    choice = _cover;
                    now = $"gets behind cover first: she's hit and hurt ({distance:0} m)";
                }
                else if (distance > DistantFrom)
                {
                    choice = _distant;
                    now = $"takes the long shot from where she is ({distance:0} m)";
                }
                else
                {
                    choice = _stand;
                    now = $"shoots from where she is ({distance:0} m)";
                }
            }
            else if (pushes)
            {
                var place = Along.EnemyPlace(bot);
                if (Along.HitRecently(bot, HitFor))
                {
                    choice = _cover;
                    now = "gets to cover: she's been hit";
                }
                else if (place.HasValue && Along.PlayerLeads(place.Value))
                {
                    choice = _none;
                    now = "moves up beside you instead";
                }
                else if (CoverNearYou)
                {
                    choice = _cover;
                    now = "takes cover near you";
                }
                else
                {
                    choice = _none;
                    now = "keeps watch near you";
                }
            }
            else
            {
                return;
            }

            if (choice == result)
            {
                return;
            }

            var was = result == _search ? "search" : result == _rush ? "rush" : result == _engage ? "move up"
                : result == _stand ? "stand and shoot" : result == _distant ? "shoot at long range"
                : result == _freeze ? "freeze" : result == _shift ? "shift cover" : "take cover";
            result = choice;
            var swap = $"{was} -> {choice}";
            if (CompanionsPlugin.RaidTrace.Value && swap != _lastSwap)
            {
                _lastSwap = swap;
                CompanionsPlugin.Log.LogInfo($"{Tag}: SAIN wanted her to {was}; she {now}.");
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: her fight decision: {ex.Message}");
        }
    }

    /// <summary>Her health now as a share of its most (1 when it can't be read).</summary>
    private static float HealthShare(BotOwner bot)
    {
        try
        {
            var health = bot.GetPlayer.ActiveHealthController.GetBodyPartHealth(EBodyPart.Common, true);
            return health.Maximum > 0f ? health.Current / health.Maximum : 1f;
        }
        catch
        {
            return 1f;
        }
    }

    /// <summary>
    /// When one of our layers takes over from SAIN's, tells SAIN its layer is no longer on. A SAIN layer clears
    /// its mark only when the brain asks it again, and the brain stops asking lower layers once a higher one (our
    /// catch-up, 23, over its combat, 20) is on. Left marked, SAIN counts her as in a fight and skips the game's
    /// own path-following, which is what our follow orders use: she stood still while the player walked on.
    /// </summary>
    private static void LookSain()
    {
        if (_sainLooked)
        {
            return;
        }

        _sainLooked = true;
        var enable = AccessTools.TypeByName("SAIN.SAINEnableClass");
        var component = AccessTools.TypeByName("SAIN.Components.BotComponent");
        _sainGet = enable == null || component == null ? null
            : AccessTools.Method(enable, "GetSAIN", new[] { typeof(string), component.MakeByRefType() });
        _sainLayer = component == null ? null : AccessTools.Property(component, "ActiveLayer");
        _sainNone = _sainLayer == null ? null : Enum.ToObject(_sainLayer.PropertyType, 0);
        _sainGoal = component == null ? null : AccessTools.Property(component, "GoalEnemy");
        var enemy = AccessTools.TypeByName("SAIN.SAINComponent.Classes.EnemyClasses.Enemy");
        _sainLastKnown = enemy == null ? null : AccessTools.Property(enemy, "LastKnownPosition");
        _sainKnownAge = enemy == null ? null : AccessTools.Property(enemy, "TimeSinceLastKnownUpdated");
        CompanionsPlugin.Log.LogInfo(_sainGet == null || _sainLayer == null
            ? $"{Tag}: SAIN's layer mark not found; if she stands still after a fight, this is why."
            : $"{Tag}: found SAIN's layer mark; her follow orders clear it.");
        if (_sainGoal == null || _sainLastKnown == null || _sainKnownAge == null)
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: SAIN's enemy knowledge not found; she watches only enemies the game itself has placed.");
        }
    }

    private static object SainOf(BotOwner bot)
    {
        LookSain();
        if (_sainGet == null || bot == null)
        {
            return null;
        }

        var args = new object[] { bot.ProfileId, null };
        return (bool)_sainGet.Invoke(null, args) ? args[1] : null;
    }

    /// <summary>
    /// Where SAIN last knew her enemy to be (seen, heard, or told by her group) and how many seconds ago; false
    /// without SAIN or without such a place.
    /// </summary>
    internal static bool SainKnown(BotOwner bot, out UnityEngine.Vector3 place, out float age)
    {
        place = default;
        age = float.MaxValue;
        try
        {
            var sain = SainOf(bot);
            var enemy = sain == null || _sainGoal == null ? null : _sainGoal.GetValue(sain);
            if (enemy == null || _sainLastKnown == null || !(_sainLastKnown.GetValue(enemy) is UnityEngine.Vector3 known))
            {
                return false;
            }

            place = known;
            age = _sainKnownAge?.GetValue(enemy) is float seconds ? seconds : 0f;
            return true;
        }
        catch (Exception ex)
        {
            _sainGoal = null;
            CompanionsPlugin.Log.LogWarning($"{Tag}: couldn't read SAIN's enemy knowledge: {ex.Message}");
            return false;
        }
    }

    private static bool _markLooked;
    private static System.Reflection.PropertyInfo _sainEnemies;
    private static System.Reflection.MethodInfo _sainCheckAdd;
    private static System.Reflection.PropertyInfo _sainKnownPlaces;
    private static System.Reflection.MethodInfo _sainSeenPlace;

    /// <summary>
    /// A mark of the player's, told to SAIN: the target goes into her enemy list and its place is her last
    /// sighting of it, so SAIN counts it as known (its known checker wants a last known place updated within
    /// its forget time) and her fight turns her toward it. False without SAIN, or if SAIN wouldn't take it.
    /// </summary>
    internal static bool SainMark(BotOwner bot, IPlayer target, UnityEngine.Vector3 place)
    {
        try
        {
            if (!_markLooked)
            {
                _markLooked = true;
                var component = AccessTools.TypeByName("SAIN.Components.BotComponent");
                var controller = AccessTools.TypeByName("SAIN.SAINComponent.Classes.EnemyClasses.SAINEnemyController");
                var enemy = AccessTools.TypeByName("SAIN.SAINComponent.Classes.EnemyClasses.Enemy");
                var places = AccessTools.TypeByName("SAIN.SAINComponent.Classes.EnemyClasses.EnemyKnownPlaces");
                _sainEnemies = component == null ? null : AccessTools.Property(component, "EnemyController");
                _sainCheckAdd = controller == null ? null : AccessTools.Method(controller, "CheckAddEnemy", new[] { typeof(IPlayer) });
                _sainKnownPlaces = enemy == null ? null : AccessTools.Property(enemy, "KnownPlaces");
                _sainSeenPlace = places == null ? null : AccessTools.Method(places, "UpdateSeenPlace", new[] { typeof(UnityEngine.Vector3), typeof(float) });
                if (_sainEnemies == null || _sainCheckAdd == null || _sainKnownPlaces == null || _sainSeenPlace == null)
                {
                    CompanionsPlugin.Log.LogInfo($"{Tag}: SAIN's enemy list not found; a mark only makes the target her enemy.");
                }
            }

            if (_sainEnemies == null || _sainCheckAdd == null || _sainKnownPlaces == null || _sainSeenPlace == null)
            {
                return false;
            }

            var sain = SainOf(bot);
            var enemies = sain == null ? null : _sainEnemies.GetValue(sain);
            var known = enemies == null ? null : _sainCheckAdd.Invoke(enemies, new object[] { target });
            var where = known == null ? null : _sainKnownPlaces.GetValue(known);
            if (where == null)
            {
                return false;
            }

            _sainSeenPlace.Invoke(where, new object[] { place, UnityEngine.Time.time });
            return true;
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: couldn't tell SAIN about your mark: {ex.Message}");
            return false;
        }
    }

    internal static void ReleaseSain(BotOwner bot)
    {
        try
        {
            var sain = SainOf(bot);
            if (sain == null || _sainLayer == null)
            {
                return;
            }

            var layer = _sainLayer.GetValue(sain);
            if (Equals(layer, _sainNone))
            {
                return;
            }

            _sainLayer.SetValue(sain, _sainNone);
            _clears++;
            if (CompanionsPlugin.RaidTrace.Value && UnityEngine.Time.time >= _nextClearLine)
            {
                // At most a line every 3 s: while a fight flickers in and out of sight this happens every frame
                var times = _clears > 1 ? $" ({_clears} times since the last line)" : "";
                CompanionsPlugin.Log.LogInfo($"{Tag}: SAIN still had her in its {layer} layer; cleared, so she can follow{times}.");
                _nextClearLine = UnityEngine.Time.time + 3f;
                _clears = 0;
            }
        }
        catch (Exception ex)
        {
            _sainGet = null;
            CompanionsPlugin.Log.LogWarning($"{Tag}: couldn't clear SAIN's layer mark: {ex.Message}");
        }
    }

    /// <summary>Tells ORBIT to leave her alone, when it is there.</summary>
    internal static void KeepAwake(BotOwner bot)
    {
        try
        {
            if (_orbitExclude == null || !CompanionsPlugin.RaidOrbit.Value)
            {
                Along.Trace(_orbitExclude == null ? "no ORBIT to tell" : "ORBIT left alone (switched off in the settings)");
                return;
            }

            Along.Trace("telling ORBIT to leave her out");
            _orbitExclude.Invoke(null, new object[] { bot, "rhea-companion" });
            _orbitSleep?.Invoke(null, new object[] { bot, false, "rhea-companion" });
            Along.Trace("ORBIT told");
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: ORBIT: {ex.Message}");
        }
    }

    // SAIN's layers are BigBrain layers: their bot is the BotOwner property
    private static bool ExtractPrefix(object __instance, ref bool __result)
    {
        if (Along.Active && Along.IsHer(Traverse.Create(__instance).Property("BotOwner").GetValue<BotOwner>()))
        {
            __result = false;
            return false;
        }

        return true;
    }

    /// <summary>
    /// Gives her profile its own shape in Fem Reshape: the saved preset named in the settings, read from its
    /// presets file each time she comes in. Fem Reshape uses such a shape for a body sorted as another player
    /// (which <see cref="FemPostfix"/> makes her), as it does for a Fika player who shares theirs.
    /// </summary>
    internal static void FemShape(string profileId)
    {
        if (!CompanionsPlugin.RaidReshape.Value || string.IsNullOrEmpty(profileId))
        {
            return;
        }

        var name = CompanionsPlugin.RaidReshapePreset.Value?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: her body: Fem Reshape's own sliders (no preset named in the settings).");
            return;
        }

        try
        {
            var shapes = AccessTools.TypeByName("FemReshapeEverything.SharedShapes");
            var shapeType = AccessTools.TypeByName("FemReshapeEverything.SharedShape");
            var regions = AccessTools.TypeByName("FemReshapeEverything.Regions");
            var set = shapes == null ? null : AccessTools.Method(shapes, "Set");
            if (shapeType == null || regions == null || set == null)
            {
                if (shapes != null || AccessTools.TypeByName("FemReshapeEverything.Plugin") != null)
                {
                    CompanionsPlugin.Log.LogWarning($"{Tag}: her body: this Fem Reshape has no shape per character; she gets its own sliders.");
                }

                return;
            }

            var file = Path.Combine(BepInEx.Paths.ConfigPath, "com.trappuss.femreshapeeverything.presets.json");
            var values = FemPreset(file, name);
            if (values == null)
            {
                CompanionsPlugin.Log.LogWarning($"{Tag}: her body: no Fem Reshape preset named \"{name}\" (saved presets are in {file}); she gets its own sliders.");
                return;
            }

            float Num(string key, float fallback) =>
                values.TryGetValue(key, out var text) && float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;

            var names = (string[])AccessTools.Field(regions, "Names").GetValue(null);
            var looks = (string[])AccessTools.Field(regions, "LookNames").GetValue(null);
            var shape = Activator.CreateInstance(shapeType, true);
            AccessTools.Field(shapeType, "Enabled").SetValue(shape, true);
            AccessTools.Field(shapeType, "Intensity").SetValue(shape, Num("1. General/Intensity", 1f));
            var sliders = (float[])AccessTools.Field(shapeType, "Sliders").GetValue(shape);
            var tuning = (float[])AccessTools.Field(shapeType, "Tuning").GetValue(shape);
            var unlocked = values.TryGetValue("3. Body shape/Unlocked", out var u) && u.Equals("true", StringComparison.OrdinalIgnoreCase);
            for (var i = 0; i < names.Length && i < sliders.Length; i++)
            {
                var v = Num("3. Body shape/" + names[i], 50f);
                // Fem Reshape keeps the region sliders between 30 and 70 unless they are unlocked
                sliders[i] = unlocked ? Math.Max(0f, Math.Min(100f, v)) : Math.Max(30f, Math.Min(70f, v));
            }

            for (var i = 0; i < looks.Length && names.Length + i < sliders.Length; i++)
            {
                sliders[names.Length + i] = Math.Max(0f, Math.Min(100f, Num("3. Body shape/" + looks[i], 50f)));
            }

            // How clothes sit over the bust, as the preset has it; what armour and rigs do stays Fem Reshape's (-1)
            tuning[2] = Num("3. Body shape/Bust kept inside the torso sides (%)", -1f);
            tuning[3] = Num("3. Body shape/Clothing bridges the cleavage (%)", -1f);
            tuning[4] = Num("3. Body shape/Clothing hangs from the bust (%)", -1f);

            set.Invoke(null, new[] { profileId, shape });

            var why = FemWontUse();
            var summary = string.Join(", ", new[] { 0, 2, 3, 11, 4, 10 }.Where(i => i < names.Length).Select(i => $"{names[i].ToLowerInvariant()} {sliders[i]:0}"));
            CompanionsPlugin.Log.LogInfo($"{Tag}: her body: Fem Reshape preset \"{name}\" ({summary}, intensity {Num("1. General/Intensity", 1f):0.##})"
                + (why == null ? "." : $", but {why}."));
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: her body: couldn't give her the Fem Reshape preset \"{name}\": {ex.GetBaseException().Message}");
        }
    }

    /// <summary>The values of the saved preset with that name (case ignored), or null.</summary>
    private static Dictionary<string, string> FemPreset(string file, string name)
    {
        if (!File.Exists(file))
        {
            return null;
        }

        var preset = JArray.Parse(File.ReadAllText(file)).OfType<JObject>()
            .LastOrDefault(p => string.Equals(p.Value<string>("Name")?.Trim(), name, StringComparison.OrdinalIgnoreCase));
        return (preset?["Values"] as JObject)?.Properties().ToDictionary(p => p.Name, p => p.Value.ToString());
    }

    /// <summary>A Fem Reshape setting that keeps her own shape from being used, or null.</summary>
    private static string FemWontUse()
    {
        try
        {
            var plugin = AccessTools.TypeByName("FemReshapeEverything.Plugin");
            if (AccessTools.Field(plugin, "Reshape")?.GetValue(null) is BepInEx.Configuration.ConfigEntry<bool> on && !on.Value)
            {
                return "Fem Reshape itself is switched off (its \"Reshape\" setting, F7), so nobody is reshaped";
            }

            if (AccessTools.Field(plugin, "UseSharedShapes")?.GetValue(null) is BepInEx.Configuration.ConfigEntry<bool> shared && !shared.Value)
            {
                return "Fem Reshape's \"Show Fika players with their own shape\" is off, so it uses its own sliders on her";
            }

            if (AccessTools.Field(plugin, "ReshapeGroups")?.GetValue(null) is Array groups && _femGroup != null
                && groups.GetValue((int)Enum.Parse(_femGroup, "Players")) is BepInEx.Configuration.ConfigEntry<bool> players && !players.Value)
            {
                return "Fem Reshape's \"Other players (Fika)\" is off, so she isn't reshaped";
            }
        }
        catch
        {
            // Only for the log line
        }

        return null;
    }

    private static void FemPostfix(object info)
    {
        try
        {
            if (!Along.Active || info == null || _femGroup == null)
            {
                return;
            }

            var type = info.GetType();
            if (_femPlayer == null || _femPlayer.DeclaringType != type)
            {
                _femPlayer = AccessTools.Field(type, "Player");
                _femGroupField = AccessTools.Field(type, "Group");
                _femPlayers = Enum.Parse(_femGroup, "Players");
            }

            if (Along.IsHer(_femPlayer?.GetValue(info) as Player))
            {
                if (!CompanionsPlugin.RaidReshape.Value)
                {
                    Along.TraceOnce("Fem Reshape looks at her body: left as it sorts her (switched off in the settings)");
                    return;
                }

                Along.TraceOnce("Fem Reshape looks at her body: reshaped like a player");
                _femGroupField?.SetValue(info, _femPlayers);
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: Fem Reshape: {ex.Message}");
        }
    }
}
