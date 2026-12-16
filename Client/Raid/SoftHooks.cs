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
/// - SAIN's fight decisions: she is the medic, not the point man. When SAIN would send her to search for
///   an enemy, rush one or move up to engage, she holds where she is instead (and shoots, if she sees them).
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
    private static int _search = -1, _rush = -1, _engage = -1, _stand = -1, _freeze = -1;
    private static PropertyInfo _decisionBot;
    private static PropertyInfo _enemyVisible;
    private static string _lastSwap;

    // SAIN's own mark of which of its layers is on (see ReleaseSain)
    private static bool _sainLooked;
    private static MethodInfo _sainGet;
    private static PropertyInfo _sainLayer;
    private static object _sainNone;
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
            _freeze = Value("Freeze");
            _decisionBot = AccessTools.Property(type, "BotOwner");
            Harmony.Patch(target, postfix: new HarmonyMethod(AccessTools.Method(typeof(SoftHooks), nameof(DecisionPostfix))));
            CompanionsPlugin.Log.LogInfo($"{Tag}: hooked {type.FullName}.GetDecision (she holds rather than searches, rushes or moves up).");
        }
        catch (Exception ex)
        {
            _search = -1;
            CompanionsPlugin.Log.LogWarning($"{Tag}: couldn't hook {what}: {ex.Message}");
        }
    }

    // GetDecision(out ECombatDecision result, Enemy enemy, EnemyList knownEnemies): the enum is an int underneath
    private static void DecisionPostfix(object __instance, ref int result, object enemy)
    {
        if (!Along.Active || _search < 0 || (result != _search && result != _rush && result != _engage) || !CompanionsPlugin.RaidFollow.Value)
        {
            return;
        }

        try
        {
            if (!Along.IsHer(_decisionBot?.GetValue(__instance) as BotOwner))
            {
                return;
            }

            if (enemy != null && (_enemyVisible == null || _enemyVisible.DeclaringType != enemy.GetType()))
            {
                _enemyVisible = AccessTools.Property(enemy.GetType(), "IsVisible");
            }

            var sees = enemy != null && _enemyVisible?.GetValue(enemy) is true;
            var was = result == _search ? "search" : result == _rush ? "rush" : "move up";
            result = sees ? _stand : _freeze;
            var swap = $"{was} -> {(sees ? "shoot from where she is" : "hold and watch")}";
            if (CompanionsPlugin.RaidTrace.Value && swap != _lastSwap)
            {
                _lastSwap = swap;
                CompanionsPlugin.Log.LogInfo($"{Tag}: SAIN wanted her to {was}; she holds instead ({(sees ? "shooting from where she is" : "watching where they are")}).");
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
    internal static void ReleaseSain(BotOwner bot)
    {
        try
        {
            if (!_sainLooked)
            {
                _sainLooked = true;
                var enable = AccessTools.TypeByName("SAIN.SAINEnableClass");
                var component = AccessTools.TypeByName("SAIN.Components.BotComponent");
                _sainGet = enable == null || component == null ? null
                    : AccessTools.Method(enable, "GetSAIN", new[] { typeof(string), component.MakeByRefType() });
                _sainLayer = component == null ? null : AccessTools.Property(component, "ActiveLayer");
                _sainNone = _sainLayer == null ? null : Enum.ToObject(_sainLayer.PropertyType, 0);
                CompanionsPlugin.Log.LogInfo(_sainGet == null || _sainLayer == null
                    ? $"{Tag}: SAIN's layer mark not found; if she stands still after a fight, this is why."
                    : $"{Tag}: found SAIN's layer mark; her follow orders clear it.");
            }

            if (_sainGet == null || _sainLayer == null || bot == null)
            {
                return;
            }

            var args = new object[] { bot.ProfileId, null };
            if (!(bool)_sainGet.Invoke(null, args) || args[1] == null)
            {
                return;
            }

            var layer = _sainLayer.GetValue(args[1]);
            if (Equals(layer, _sainNone))
            {
                return;
            }

            _sainLayer.SetValue(args[1], _sainNone);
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
