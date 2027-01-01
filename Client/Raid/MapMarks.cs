using System;
using System.Collections;
using System.Reflection;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using SPTCompanions.Client.UI;
using SPTushonka.Reflection.Patching;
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
    internal static void Hook()
    {
        if (!IL2CPPChainloader.Instance.Plugins.TryGetValue(MapGuid, out var map) || map.Instance == null)
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: Dynamic Maps isn't loaded; her spots are only told and marked on screen.");
            return;
        }

        try
        {
            Hook(map.Instance.GetType().Assembly);
            CompanionsPlugin.Log.LogInfo($"{Tag}: Dynamic Maps found; the places she wants to stop at are marked on it.");
        }
        catch (Exception ex)
        {
            _refresh = null;
            CompanionsPlugin.Log.LogWarning($"{Tag}: Dynamic Maps has changed, so her spots aren't on its map: {(ex.InnerException ?? ex).Message}");
        }
    }

    internal static void Hook(Assembly maps)
    {
        Type Of(string name) => maps.GetType(name) ?? throw new MissingMemberException(name);
        _mark = Of("DynamicMaps.Data.MapMarkerDef");
        _toMap = AccessTools.Method(Of("DynamicMaps.Utils.MathUtils"), "ConvertToMapPosition", new[] { typeof(Vector3) })
                 ?? throw new MissingMethodException("ConvertToMapPosition");
        _refresh = AccessTools.Method(Of("DynamicMaps.QuestMarkerProvider"), "RefreshMarkers") ?? throw new MissingMethodException("RefreshMarkers");
        Marks = AccessTools.Method(Of("DynamicMaps.Utils.QuestUtils"), "GetMarkerDefsForPlayer") ?? throw new MissingMethodException("GetMarkerDefsForPlayer");
        new MapMarksRefreshPatch().Enable();
        new MapMarksListPatch().Enable();
    }

    internal static MethodInfo Refresh => _refresh;
    internal static MethodInfo Marks { get; private set; }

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

    internal static void Drawn(object provider) => _provider = provider;

    internal static void Add(object marks)
    {
        var spots = Talk.OnMap;
        if (_failed || spots.Count == 0 || marks is not IList list || list.IsReadOnly)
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

/// <summary>Which of its objects draws the quest marks, kept so it can be asked to draw them again.</summary>
public class MapMarksRefreshPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => MapMarks.Refresh;

    [PatchPrefix]
    public static void Prefix(object __instance) => MapMarks.Drawn(__instance);
}

/// <summary>The list of quest marks for the map, with hers added.</summary>
public class MapMarksListPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => MapMarks.Marks;

    [PatchPostfix]
    public static void Postfix(object __result) => MapMarks.Add(__result);
}
