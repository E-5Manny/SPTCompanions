using System;
using System.Reflection;
using EFT;
using HarmonyLib;

namespace SPTCompanions.Client.Raid;

/// <summary>
/// Hooks into other mods she works with, found by name the first time a raid starts (every plugin is
/// loaded by then). Each is optional: one that isn't there is logged and left out.
/// - SAIN: its extract layer never takes her (she leaves with the player).
/// - Fem Reshape Everything: her body is reshaped like another player's, so its "PMC bots" switch, off by
///   default, doesn't decide it.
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
    private static int _search = -1, _rush = -1, _engage = -1, _stand = -1, _distant = -1, _cover = -1;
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
            _decisionBot = AccessTools.Property(type, "BotOwner");
            Harmony.Patch(target, postfix: new HarmonyMethod(AccessTools.Method(typeof(SoftHooks), nameof(DecisionPostfix))));
            CompanionsPlugin.Log.LogInfo($"{Tag}: hooked {type.FullName}.GetDecision (she pushes only when you lead).");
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
    private const float CoverNear = 20f;
    private const float CoverKeep = 24f;
    private const float CoverLast = 30f;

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

        return _coverPosition?.GetValue(point) is UnityEngine.Vector3 position ? UnityEngine.Vector3.Distance(position, main.Position) : 0f;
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

            object nearest = null;
            var best = float.MaxValue;
            for (var i = __1.Count - 1; i >= 0; i--)
            {
                var far = FromPlayer(__1[i]);
                if (far > CoverNear)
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

            if (__1.Count == 0 && nearest != null && best <= CoverLast)
            {
                __1.Add(nearest);
                _coverDropped--;
            }

            _coverNearCount = __1.Count;

            if (CompanionsPlugin.RaidTrace.Value && _coverDropped > 0 && UnityEngine.Time.time >= _nextCoverLine)
            {
                CompanionsPlugin.Log.LogInfo($"{Tag}: SAIN's cover: {_coverDropped} point(s) more than {CoverNear:0} m from you left out; {__1.Count} near you.");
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
            if (!Along.IsHer(BotOf(__instance)))
            {
                return;
            }

            foreach (var property in new[] { _coverInUse, _coverMovingTo })
            {
                var point = property?.GetValue(__instance);
                var far = FromPlayer(point);
                if (point != null && far > CoverKeep)
                {
                    property.SetValue(__instance, null);
                    if (CompanionsPlugin.RaidTrace.Value && !ReferenceEquals(point, _coverGivenUp))
                    {
                        _coverGivenUp = point;
                        CompanionsPlugin.Log.LogInfo($"{Tag}: she gives up cover {far:0} m from you, to stay near you.");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: SAIN's cover keeping: {ex.Message}");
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
    // While the player pushes toward a close enemy, SAIN's choice stands (she pushes with them). Otherwise:
    // close up (25 m) and able to shoot, she shoots from where she is; further off she fights from cover near the
    // player (SAIN's cover action shoots any enemy in sight, leans and takes a pose behind the cover), and only
    // with no cover near them does she stand and shoot (SAIN's long-range fire past 60 m). Never freeze. Standing
    // in the open trading shots with Raiders at 140 m is what got her killed in the raid of 2026-12-17.
    private const float CloseFight = 25f;
    // Hit this recently, a fight beyond close range is fought from cover
    private const float HitFor = 10f;

    private static void DecisionPostfix(object __instance, ref int result, object enemy)
    {
        if (!Along.Active || _search < 0 || !CompanionsPlugin.RaidFollow.Value)
        {
            return;
        }

        var pushes = result == _search || result == _rush || result == _engage;
        var holds = result == _stand || result == _distant;
        if (!pushes && !holds)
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

            var place = Along.EnemyPlace(bot);
            var ahead = false;
            if (place.HasValue && Along.PlayerLeads(place.Value))
            {
                // She pushes with the player, behind them: never past them toward the enemy
                if (!pushes || !Along.TakesPoint(place.Value))
                {
                    return;
                }

                ahead = true;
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
            // Shot at from range: get behind something, whatever cover there is, never stand there trading
            var hit = Along.HitRecently(bot, HitFor);
            if (shoots && distance <= CloseFight)
            {
                choice = _stand;
                now = "shoots from where she is";
            }
            else if (hit)
            {
                choice = _cover;
                now = "gets to cover: she's been hit";
            }
            else if (CoverNearYou)
            {
                choice = _cover;
                now = shoots ? $"fights from cover near you ({distance:0} m)" : "takes cover near you";
            }
            else if (shoots)
            {
                choice = distance > DistantFrom ? _distant : _stand;
                now = distance > DistantFrom ? "shoots at long range (no cover near you)" : "shoots from where she is (no cover near you)";
            }
            else
            {
                choice = _cover;
                now = "takes cover near you";
            }

            if (choice == result)
            {
                return;
            }

            var was = result == _search ? "search" : result == _rush ? "rush" : result == _engage ? "move up"
                : result == _stand ? "stand and shoot" : "shoot at long range";
            result = choice;
            var swap = $"{was} -> {choice}";
            if (CompanionsPlugin.RaidTrace.Value && swap != _lastSwap)
            {
                _lastSwap = swap;
                var why = ahead ? "you're pushing, but that would take her past you, so" : pushes ? "you aren't pushing, so" : "at this range";
                CompanionsPlugin.Log.LogInfo($"{Tag}: SAIN wanted her to {was}; {why} she {now}.");
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: her fight decision: {ex.Message}");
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
