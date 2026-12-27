using System;
using System.Threading.Tasks;
using EFT;
using EFT.Hideout;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.Screens;
using SPTCompanions.Client.Patches;
using UnityEngine;
using KitController = EFT.UI.HideoutMannequinEquipmentScreen.HideoutMannequinEquipmentScreenController;

namespace SPTCompanions.Client.UI;

/// <summary>
/// Opens the game's own equipment screen on a story character's kit, so the player dresses her with
/// real items the same way they dress a mannequin of the hideout's Gear rack. Her kit is stored like
/// one of those mannequins (see RunKitService on the server), under a hideout area number no real
/// area has; the screen only needs an area to look the stash up by, so it gets one made here.
/// </summary>
public static class KitScreen
{
    private static AreaData _areaData;
    private static int _area = -1;
    private static KitController _controller;
    private static Action _closed;
    private static string _title;
    private static int _reopenFrame = -1;
    private static bool _patched;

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
            var menu = RoadGame.Menu;
            var session = menu?._session;
            var health = menu?.HealthController;
            var inventory = menu?.InventoryController;
            if (session == null || health == null || inventory == null)
            {
                return "The game's menus aren't ready for this yet.";
            }

            if (inventory.Inventory.HideoutAreaStashes?.ContainsKey((EAreaType)area) != true)
            {
                return "Her kit isn't loaded in this session. Restart the game once.";
            }

            var controller = new KitController(Area(area), session, inventory, health);
            Patch();
            _controller = controller;
            _closed = closed;
            _title = title;
            _reopenFrame = -1;
            KitClothes.Current = wardrobe;

            CompanionScreen.Close(force: true);
            controller.ShowScreen(EScreenState.Queued);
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
            await RoadGame.Flush();
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"Couldn't send the game's pending inventory changes: {ex.Message}");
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
            var controller = RoadGame.Menu?.InventoryController;
            var item = Find(controller, itemId);
            if (item == null)
            {
                return "The game doesn't have that item any more. Look again.";
            }

            // The game's own check first: its discard says nothing when it refuses
            if (!ItemManipulator.Discard(item, controller, simulate: true).Succeeded)
            {
                return "The game won't let that item go from where it is.";
            }

            controller.ThrowItem(item);
            return Find(controller, itemId) == null ? null : "The game kept that item, so nothing was done with it.";
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Couldn't hand an item over: {ex}");
            return "Couldn't hand that over. The reason is in BepInEx/LogOutput.log.";
        }
    }

    /// <summary>An item in the player's stash or in a hideout area's stash (her kit is one), by its id.</summary>
    private static Item Find(InventoryController controller, string itemId)
    {
        var inventory = controller?.Inventory;
        if (inventory?.Stash != null && inventory.Stash.TryFindItem(itemId, out var found))
        {
            return found;
        }

        if (inventory?.HideoutAreaStashes != null)
        {
            foreach (var stash in inventory.HideoutAreaStashes)
            {
                if (stash.Value != null && stash.Value.TryFindItem(itemId, out found))
                {
                    return found;
                }
            }
        }

        return null;
    }

    /// <summary>Called when the game closes that screen; <paramref name="movingOn"/> is true when it only made way for another one (presets).</summary>
    internal static void OnClosed(KitController controller, bool movingOn)
    {
        if (controller != null && controller == _controller)
        {
            KitClothes.Hide();
        }

        if (!movingOn && controller != null && controller == _controller)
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
    internal static void OnTabs(HideoutMannequinEquipmentScreen screen)
    {
        if (_areaData == null || string.IsNullOrEmpty(_title) || screen._mainAreaData != _areaData)
        {
            KitClothes.Hide();
            return;
        }

        KitClothes.Show(screen);
        foreach (var tab in screen._tabs)
        {
            if (tab != null && tab.gameObject.activeSelf && tab.LocalizedText != null)
            {
                tab.LocalizedText.SetLabelText(_title);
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
    private static AreaData Area(int area)
    {
        if (_areaData == null || _area != area)
        {
            var template = ScriptableObject.CreateInstance<AreaTemplate>();
            template.name = "CompanionKit";
            template.Type = (EAreaType)area;

            // Nothing in the game's scenes holds it, so it would be cleaned up when a raid loads
            template.hideFlags = HideFlags.HideAndDontSave;
            _areaData = new AreaData(template);
            _area = area;
        }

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
}
