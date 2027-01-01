using System;
using System.Reflection;
using EFT;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace SPTCompanions.Client.Raid;

/// <summary>
/// The little her following needs of SAIN (me.sol.sain), all found by name: it isn't needed to build or to run. Without
/// it she fights as the game's own bots do.
/// </summary>
internal static class Sain
{
    private const string Tag = "Rhea in raid";

    private static bool _looked;
    private static MethodInfo _get;
    private static PropertyInfo _layer;
    private static object _none;
    private static PropertyInfo _goal;
    private static PropertyInfo _lastKnown;
    private static PropertyInfo _knownAge;
    private static float _nextLine;
    private static int _clears;

    private static void Look()
    {
        if (_looked)
        {
            return;
        }

        _looked = true;
        var enable = AccessTools.TypeByName("SAIN.SAINEnableClass");
        var component = AccessTools.TypeByName("SAIN.Components.BotComponent");
        if (enable == null || component == null)
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: SAIN isn't loaded; she fights as the game's own bots do.");
            return;
        }

        _get = AccessTools.Method(enable, "GetSAIN", new[] { typeof(IPlayer), component.MakeByRefType() });
        _layer = AccessTools.Property(component, "ActiveLayer");
        _none = _layer == null ? null : Enum.ToObject(_layer.PropertyType, 0);
        _goal = AccessTools.Property(component, "GoalEnemy");
        var enemy = AccessTools.TypeByName("SAIN.SAINComponent.Classes.EnemyClasses.Enemy");
        _lastKnown = enemy == null ? null : AccessTools.Property(enemy, "LastKnownPosition");
        _knownAge = enemy == null ? null : AccessTools.Property(enemy, "TimeSinceLastKnownUpdated");
        CompanionsPlugin.Log.LogInfo(_get == null || _layer == null
            ? $"{Tag}: SAIN's layer mark not found; if she stands still after a fight, this is why."
            : $"{Tag}: found SAIN's layer mark; her follow orders clear it.");
        if (_goal == null || _lastKnown == null || _knownAge == null)
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: SAIN's enemy knowledge not found; she looks only for enemies the game itself has placed.");
        }
    }

    private static object Of(BotOwner bot)
    {
        Look();
        if (_get == null || bot == null)
        {
            return null;
        }

        var args = new object[] { bot, null };
        return (bool)_get.Invoke(null, args) ? args[1] : null;
    }

    /// <summary>
    /// Where SAIN last knew her enemy to be (seen, heard, or told by her group) and how many seconds ago; false
    /// without SAIN or without such a place.
    /// </summary>
    internal static bool Known(BotOwner bot, out Vector3 place, out float age)
    {
        place = default;
        age = float.MaxValue;
        try
        {
            var sain = Of(bot);
            var enemy = sain == null || _goal == null ? null : _goal.GetValue(sain);
            if (enemy == null || _lastKnown == null || !(_lastKnown.GetValue(enemy) is Vector3 known))
            {
                return false;
            }

            place = known;
            age = _knownAge?.GetValue(enemy) is float seconds ? seconds : 0f;
            return true;
        }
        catch (Exception ex)
        {
            _goal = null;
            CompanionsPlugin.Log.LogWarning($"{Tag}: couldn't read SAIN's enemy knowledge: {ex.Message}");
            return false;
        }
    }

    private static bool _markLooked;
    private static PropertyInfo _enemies;
    private static MethodInfo _checkAdd;
    private static PropertyInfo _knownPlaces;
    private static MethodInfo _seenPlace;

    /// <summary>False once SAIN's enemy list wasn't found: a mark then only makes the target her enemy.</summary>
    internal static bool TakesMarks => !_markLooked || _seenPlace != null;

    /// <summary>
    /// The player's mark, for SAIN: the target in its list of her enemies with that place as her last sighting of it, so
    /// her fight turns her toward it. False without SAIN, or when SAIN wouldn't take it.
    /// </summary>
    internal static bool Mark(BotOwner bot, IPlayer target, Vector3 place)
    {
        try
        {
            if (!_markLooked)
            {
                _markLooked = true;
                var component = AccessTools.TypeByName("SAIN.Components.BotComponent");
                _enemies = component == null ? null : AccessTools.Property(component, "EnemyController");
                _checkAdd = _enemies == null ? null : AccessTools.Method(_enemies.PropertyType, "CheckAddEnemy", new[] { typeof(IPlayer) });
                _knownPlaces = _checkAdd == null ? null : AccessTools.Property(_checkAdd.ReturnType, "KnownPlaces");
                _seenPlace = _knownPlaces == null ? null : AccessTools.Method(_knownPlaces.PropertyType, "UpdateSeenPlace", new[] { typeof(Vector3), typeof(float) });
                if (_seenPlace == null)
                {
                    CompanionsPlugin.Log.LogInfo($"{Tag}: SAIN's enemy list not found; a mark only makes the target her enemy.");
                }
            }

            var sain = _seenPlace == null ? null : Of(bot);
            var enemies = sain == null ? null : _enemies.GetValue(sain);
            var known = enemies == null ? null : _checkAdd.Invoke(enemies, new object[] { target });
            var where = known == null ? null : _knownPlaces.GetValue(known);
            if (where == null)
            {
                return false;
            }

            _seenPlace.Invoke(where, new object[] { place, Time.time });
            return true;
        }
        catch (Exception ex)
        {
            _seenPlace = null;
            CompanionsPlugin.Log.LogWarning($"{Tag}: couldn't tell SAIN about your mark: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Clears SAIN's mark that one of its layers has her. A SAIN layer takes its mark back only when the brain asks it
    /// again, and the brain stops asking lower layers once a higher one (our catch-up, over its combat) is on. Left
    /// marked, SAIN counts her as in a fight and skips the game's own path-following, which is what our follow orders
    /// use: she stood still while the player walked on.
    /// </summary>
    internal static void Release(BotOwner bot)
    {
        try
        {
            var sain = Of(bot);
            if (sain == null || _layer == null)
            {
                return;
            }

            var layer = _layer.GetValue(sain);
            if (Equals(layer, _none))
            {
                return;
            }

            _layer.SetValue(sain, _none);
            _clears++;
            if (CompanionsPlugin.RaidTrace.Value && Time.time >= _nextLine)
            {
                // At most a line every 3 s: while a fight flickers in and out of sight this happens every frame
                CompanionsPlugin.Log.LogInfo($"{Tag}: SAIN still had her in its {layer} layer; cleared, so she can follow{(_clears > 1 ? $" ({_clears} times since the last line)" : "")}.");
                _nextLine = Time.time + 3f;
                _clears = 0;
            }
        }
        catch (Exception ex)
        {
            _get = null;
            CompanionsPlugin.Log.LogWarning($"{Tag}: couldn't clear SAIN's layer mark: {ex.Message}");
        }
    }
}

/// <summary>SAIN has its bots leave the raid by an exit after a while: not her, she goes when the player goes.</summary>
public class SainExtractPatch : ModulePatch
{
    internal static bool Possible => AccessTools.TypeByName("SAIN.Layers.ExtractLayer") != null;

    protected override MethodBase GetTargetMethod() => AccessTools.Method(AccessTools.TypeByName("SAIN.Layers.ExtractLayer"), "IsActive");

    [PatchPrefix]
    public static bool Prefix(DrakiaXYZ.BigBrain.Brains.CustomLayer __instance, ref bool __result)
    {
        if (!Along.Active || !Along.IsHer(__instance.BotOwner))
        {
            return true;
        }

        __result = false;
        return false;
    }
}
