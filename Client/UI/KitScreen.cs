using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using SPT.Reflection.Utils;
using SPTCompanions.Client.Patches;
using UnityEngine;

namespace SPTCompanions.Client.UI;

/// <summary>
/// Opens the game's own equipment screen on a story character's kit, so the player dresses her with
/// real items the same way they dress a mannequin of the hideout's Gear rack. Her kit is stored like
/// one of those mannequins (see RunKitService on the server), under a hideout area number no real
/// area has; the screen only needs an area to look the stash up by, so it gets one made here.
/// Everything is reached by reflection, as elsewhere in this plugin.
/// </summary>
public static class KitScreen
{
    private const string ScreenTypeName = "EFT.UI.HideoutMannequinEquipmentScreen";
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static object _areaData;
    private static int _area = -1;
    private static object _controller;
    private static Action _closed;
    private static string _title;
    private static int _reopenFrame = -1;
    private static bool _patched;

    /// <summary>The screen's controller class: the one the game creates to show it.</summary>
    internal static Type ControllerType
    {
        get
        {
            var screen = AccessTools.TypeByName(ScreenTypeName);
            return screen?.BaseType?.GetGenericArguments().FirstOrDefault(t => t != screen);
        }
    }

    /// <summary>The game's screen class, whose tabs we relabel.</summary>
    internal static Type ScreenType => AccessTools.TypeByName(ScreenTypeName);

    /// <summary>
    /// Closes the Companions screen and shows the kit stored under <paramref name="area"/>, with
    /// <paramref name="title"/> where the game would say "MANNEQUIN 1".
    /// <paramref name="wardrobe"/> is what she can wear, for the dropdowns put on the screen (none without it).
    /// <paramref name="closed"/> runs once the player backs out of it. Returns null when the screen
    /// opened, otherwise what to tell the player.
    /// </summary>
    internal static string Open(int area, string title, Action closed, KitClothes.Wardrobe wardrobe = null)
    {
        try
        {
            var menu = Field(ClientAppUtils.GetMainApp(), "_menuOperation");
            var session = Field(menu, "iEftSession");
            var health = Field(menu, "_healthController");
            var inventory = Property(menu, "InventoryController");
            if (session == null || health == null || inventory == null)
            {
                return "The game's menus aren't ready for this yet.";
            }

            var stashes = Field(Property(inventory, "Inventory"), "HideoutAreaStashes") as IDictionary;
            var areaType = stashes == null ? null : Enum.ToObject(stashes.GetType().GetGenericArguments()[0], area);
            if (areaType == null || !stashes.Contains(areaType))
            {
                return "Her kit isn't loaded in this session. Restart the game once.";
            }

            var controllerType = ControllerType ?? throw new MissingMemberException(ScreenTypeName);
            var constructor = controllerType.GetConstructors(Any).First();
            var areaData = AreaData(constructor.GetParameters()[0].ParameterType, area, areaType);
            var controller = constructor.Invoke(constructor.GetParameters()
                .Select(p => new[] { areaData, session, inventory, health }.First(p.ParameterType.IsInstanceOfType))
                .ToArray());

            Patch();
            _controller = controller;
            _closed = closed;
            _title = title;
            _reopenFrame = -1;
            KitClothes.Current = wardrobe;

            CompanionScreen.Close(force: true);
            var show = AccessTools.Method(controllerType, "ShowScreen");
            show.Invoke(controller, new[] { Enum.Parse(show.GetParameters()[0].ParameterType, "Queued") });
            return null;
        }
        catch (Exception ex)
        {
            _controller = null;
            _closed = null;
            CompanionsPlugin.Log.LogError($"Couldn't open the kit screen: {ex}");
            return "Couldn't open the kit screen. The reason is in BepInEx/LogOutput.log.";
        }
    }

    /// <summary>
    /// Has the game send the server whatever inventory changes it is still holding. The game queues
    /// them and can sit on them for a minute, so without this the server would score, or send out,
    /// a kit that is no longer what the player sees.
    /// </summary>
    public static async Task SendPendingChanges()
    {
        try
        {
            var session = Field(Field(ClientAppUtils.GetMainApp(), "_menuOperation"), "iEftSession");
            var flush = session == null ? null : AccessTools.Method(session.GetType(), "FlushOperationQueue", Type.EmptyTypes);
            if (flush?.Invoke(session, null) is Task sending)
            {
                await sending;
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"Couldn't send the game's pending inventory changes: {(ex.InnerException ?? ex).Message}");
        }
    }

    /// <summary>
    /// Destroys one of the player's items, in their stash or in her kit, the way the game's own
    /// "Discard" does: the game takes it out of its copy of the inventory and tells the server, so
    /// the two never disagree. Returns null when the item is gone, otherwise what to tell the player.
    /// </summary>
    public static string Discard(string itemId)
    {
        try
        {
            var controller = Property(Field(ClientAppUtils.GetMainApp(), "_menuOperation"), "InventoryController");
            var item = Find(controller, itemId);
            if (item == null)
            {
                return "The game doesn't have that item any more. Look again.";
            }

            // The game's own check first: its discard says nothing when it refuses
            var discard = AccessTools.TypeByName("EFT.InventoryLogic.ItemManipulator")?.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                .FirstOrDefault(m => m.Name == "Discard" && m.GetParameters().Length == 3);
            var allowed = discard?.Invoke(null, new[] { item, controller, true });
            if (allowed != null && Property(allowed, "Succeeded") is false)
            {
                return "The game won't let that item go from where it is.";
            }

            var throwItem = AccessTools.Method(controller.GetType(), "ThrowItem") ?? throw new MissingMethodException("ThrowItem");
            throwItem.Invoke(controller, new[] { item, false, null });
            return Find(controller, itemId) == null ? null : "The game kept that item, so nothing was done with it.";
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Couldn't hand an item over: {ex}");
            return "Couldn't hand that over. The reason is in BepInEx/LogOutput.log.";
        }
    }

    /// <summary>An item in the player's stash or in a hideout area's stash (her kit is one), by its id.</summary>
    private static object Find(object controller, string itemId)
    {
        var inventory = Property(controller, "Inventory");
        var places = new[] { Field(inventory, "Stash") }
            .Concat((Field(inventory, "HideoutAreaStashes") as IDictionary)?.Values.Cast<object>() ?? Enumerable.Empty<object>());
        var itemType = AccessTools.TypeByName("EFT.InventoryLogic.Item");
        foreach (var place in places.Where(p => p != null))
        {
            var find = AccessTools.Method(place.GetType(), "TryFindItem", new[] { typeof(string), itemType.MakeByRefType() });
            var found = new object[] { itemId, null };
            if (find?.Invoke(place, found) is true)
            {
                return found[1];
            }
        }

        return null;
    }

    /// <summary>Called when the game closes that screen; <paramref name="movingOn"/> is true when it only made way for another one (presets).</summary>
    internal static void OnClosed(object controller, bool movingOn)
    {
        if (controller != null && ReferenceEquals(controller, _controller))
        {
            KitClothes.Hide();
        }

        if (!movingOn && controller != null && ReferenceEquals(controller, _controller))
        {
            _controller = null;

            // Not in this frame: the Escape that closed the game's screen would close ours as well
            _reopenFrame = Time.frameCount + 2;
        }
    }

    /// <summary>
    /// Called after the game has labelled the screen's tabs, one per mannequin of a Gear rack. On her
    /// kit that label is put right; the real Gear rack uses the same screen and keeps its own.
    /// </summary>
    internal static void OnTabs(object screen)
    {
        if (_areaData == null || string.IsNullOrEmpty(_title) || !ReferenceEquals(Field(screen, "_mainAreaData"), _areaData))
        {
            KitClothes.Hide();
            return;
        }

        if (screen is Component shown)
        {
            KitClothes.Show(shown);
        }

        if (Field(screen, "_tabs") is not IEnumerable tabs)
        {
            return;
        }

        foreach (var tab in tabs)
        {
            var label = Field(tab, "LocalizedText");
            if (tab is Component { gameObject: { activeSelf: true } } && label != null)
            {
                AccessTools.Method(label.GetType(), "SetLabelText", new[] { typeof(string) })?.Invoke(label, new object[] { _title });
            }
        }
    }

    internal static void Tick()
    {
        KitClothes.Tick();
        if (_reopenFrame < 0 || Time.frameCount < _reopenFrame)
        {
            return;
        }

        _reopenFrame = -1;
        var closed = _closed;
        _closed = null;
        closed?.Invoke();
    }

    /// <summary>
    /// A hideout area that exists only to carry the kit's number. Left disabled, which is what keeps
    /// the screen from reaching for the hideout cameras a real area has.
    /// </summary>
    private static object AreaData(Type areaDataType, int area, object areaType)
    {
        if (_areaData != null && _area == area)
        {
            return _areaData;
        }

        var constructor = areaDataType.GetConstructors(Any).First(c => c.GetParameters().Length == 1);
        var template = ScriptableObject.CreateInstance(constructor.GetParameters()[0].ParameterType);
        template.name = "CompanionKit";
        AccessTools.Field(template.GetType(), "Type").SetValue(template, areaType);
        _areaData = constructor.Invoke(new object[] { template });
        _area = area;
        return _areaData;
    }

    private static void Patch()
    {
        if (_patched)
        {
            return;
        }

        _patched = true;
        try
        {
            new KitScreenClosePatch().Enable();
        }
        catch (Exception ex)
        {
            // The kit screen still works; the player just has to reopen Companions by hand
            CompanionsPlugin.Log.LogWarning($"Couldn't hook the kit screen closing: {ex.Message}");
        }

        try
        {
            new KitScreenTabsPatch().Enable();
        }
        catch (Exception ex)
        {
            // The kit screen still works; its tab keeps the game's name for it
            CompanionsPlugin.Log.LogWarning($"Couldn't hook the kit screen's tabs: {ex.Message}");
        }
    }

    private static object Field(object target, string name) =>
        target == null ? null : AccessTools.Field(target.GetType(), name)?.GetValue(target);

    private static object Property(object target, string name) =>
        target == null ? null : AccessTools.Property(target.GetType(), name)?.GetValue(target);
}
