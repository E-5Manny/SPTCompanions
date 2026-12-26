using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using SPTCompanions.Client.UI;
using UnityEngine;

namespace SPTCompanions.Client.Raid;

/// <summary>
/// Her spots on Dynamic Maps' map and minimap, when that mod is installed: the places she wants to stop at are added to
/// the marks it makes for the player's quests, in her own colour, so they follow its "Show Quests In Raid" setting.
/// Found by name; without the mod, or if it has changed, there are no marks and nothing else is different.
/// </summary>
internal static class MapMarks
{
    internal const string MapGuid = "com.mpstark.dynamicmaps";
    private const string Tag = "Rhea in raid";

    private static Type _mark;
    private static MethodInfo _toMap;
    private static MethodInfo _refresh;
    private static object _provider;
    private static bool _logged;
    private static bool _failed;

    /// <summary>From the plugin's start: that mod is loaded by then (a soft dependency).</summary>
    internal static void Hook(Harmony harmony)
    {
        var quests = AccessTools.TypeByName("DynamicMaps.Utils.QuestUtils");
        if (quests == null)
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: Dynamic Maps isn't loaded; her spots are only told and marked on screen.");
            return;
        }

        try
        {
            var provider = AccessTools.TypeByName("DynamicMaps.QuestMarkerProvider") ?? throw new MissingMemberException("QuestMarkerProvider");
            _mark = AccessTools.TypeByName("DynamicMaps.Data.MapMarkerDef") ?? throw new MissingMemberException("MapMarkerDef");
            _toMap = AccessTools.Method(AccessTools.TypeByName("DynamicMaps.Utils.MathUtils"), "ConvertToMapPosition", new[] { typeof(Vector3) })
                     ?? throw new MissingMethodException("ConvertToMapPosition");
            _refresh = AccessTools.Method(provider, "RefreshMarkers") ?? throw new MissingMethodException("RefreshMarkers");
            var marks = AccessTools.Method(quests, "GetMarkerDefsForPlayer") ?? throw new MissingMethodException("GetMarkerDefsForPlayer");
            harmony.Patch(_refresh, prefix: new HarmonyMethod(AccessTools.Method(typeof(MapMarks), nameof(RefreshPrefix))));
            harmony.Patch(marks, postfix: new HarmonyMethod(AccessTools.Method(typeof(MapMarks), nameof(MarksPostfix))));
            CompanionsPlugin.Log.LogInfo($"{Tag}: Dynamic Maps found; the places she wants to stop at are marked on it.");
        }
        catch (Exception ex)
        {
            _refresh = null;
            CompanionsPlugin.Log.LogWarning($"{Tag}: Dynamic Maps has changed, so her spots aren't on its map: {(ex.InnerException ?? ex).Message}");
        }
    }

    /// <summary>Where she wants to go has changed: the map draws its quest marks again, hers among them.</summary>
    internal static void Changed()
    {
        _logged = false;
        if (_refresh == null || _provider == null)
        {
            return;
        }

        try
        {
            _refresh.Invoke(_provider, null);
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: Dynamic Maps couldn't redraw its marks: {(ex.InnerException ?? ex).Message}");
        }
    }

    private static void RefreshPrefix(object __instance) => _provider = __instance;

    private static void MarksPostfix(object __result)
    {
        var spots = Talk.OnMap;
        if (_failed || spots.Count == 0 || __result is not IList list || list.IsReadOnly)
        {
            return;
        }

        try
        {
            foreach (var spot in spots)
            {
                var mark = Activator.CreateInstance(_mark);
                Set(mark, "Text", $"{Along.Name}: {spot.Label}");
                Set(mark, "Category", "Quest");
                Set(mark, "ImagePath", "Markers/quest.png");
                Set(mark, "Color", Theme.AccentBright);
                Set(mark, "Pivot", new Vector2(0.5f, 0f));
                Set(mark, "Position", _toMap.Invoke(null, new object[] { Talk.PlaceOf(spot) }));
                list.Add(mark);
            }

            if (!_logged)
            {
                _logged = true;
                CompanionsPlugin.Log.LogInfo($"{Tag}: {spots.Count} spot(s) of hers marked on Dynamic Maps.");
            }
        }
        catch (Exception ex)
        {
            _failed = true;
            CompanionsPlugin.Log.LogWarning($"{Tag}: couldn't mark her spots on Dynamic Maps: {(ex.InnerException ?? ex).Message}");
        }
    }

    private static void Set(object mark, string name, object value) =>
        (AccessTools.Property(_mark, name) ?? throw new MissingMemberException(name)).SetValue(mark, value);
}
