using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using EFT;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.Matchmaker;
using EFT.UI.Ragfair;
using EFT.Trading;
using HarmonyLib;
using JsonType;
using SPT.Reflection.Patching;
using SPTCompanions.Client.Net;
using UnityEngine;
using UnityEngine.UI;
using SPTCompanions.Client.UI;
using EFT.UI.DragAndDrop;

namespace SPTCompanions.Client.Patches;

/// <summary>
/// Travel: away from home the server puts a purchase (and sale money that doesn't fit an existing
/// stack) into the backpack, rig or pockets. The game applies new items from the server only into its
/// top-level containers (the stash grid, the equipment slots, the quest and hideout stashes): a parent
/// inside a bag isn't found, the whole update fails and the next trade hangs. Here the new items whose
/// parent is an item the player already has (a bag, a rig) are taken out and put in that item's grid
/// the way the game puts the others; the rest go through the game's own code untouched.
/// </summary>
public class NewItemsInBagsPatch : ModulePatch
{
    private static readonly FieldInfo ProfileField = AccessTools.Field(typeof(ProfileUpdatesHandler), "_profile");
    private static readonly FieldInfo ControllerField = AccessTools.Field(typeof(ProfileUpdatesHandler), "_inventoryController");
    private static readonly FieldInfo FactoryField = AccessTools.Field(typeof(ProfileUpdatesHandler), "_itemFactory");

    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(ProfileUpdatesHandler), "ManageNewItems");

    [PatchPrefix]
    public static void Prefix(ProfileUpdatesHandler __instance, ref FlatItem[] __0)
    {
        try
        {
            if (__0 == null || __0.Length == 0 || ProfileField.GetValue(__instance) is not Profile { Inventory: { } inventory })
            {
                return;
            }

            var topLevel = new HashSet<string>(new ContainerCollection[] { inventory.Stash, inventory.Equipment, inventory.QuestRaidItems, inventory.QuestStashItems, inventory.SortingTable }
                .Concat(inventory.HideoutAreaStashes?.Values ?? Enumerable.Empty<ContainerCollection>())
                .Where(c => c != null)
                .Select(c => c.Id));
            var ids = new HashSet<MongoID>(__0.Select(i => i._id));
            var deep = __0.Where(i => i.parentId.HasValue && !ids.Contains(i.parentId.Value) && !topLevel.Contains(i.parentId.Value.ToString())).ToList();
            if (deep.Count == 0)
            {
                return;
            }

            // Each such item with whatever is attached to it
            var ours = new HashSet<MongoID>(deep.Select(i => i._id));
            for (var grew = true; grew;)
            {
                grew = false;
                foreach (var item in __0)
                {
                    if (item.parentId.HasValue && ours.Contains(item.parentId.Value) && ours.Add(item._id))
                    {
                        grew = true;
                    }
                }
            }

            var mine = __0.Where(i => ours.Contains(i._id)).ToArray();
            __0 = __0.Where(i => !ours.Contains(i._id)).ToArray();
            Place(__instance, inventory, mine);
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"New items in bags: {ex}");
        }
    }

    private static void Place(ProfileUpdatesHandler handler, Inventory inventory, FlatItem[] flat)
    {
        var factory = (ItemFactory)FactoryField.GetValue(handler);
        var controller = (ItemController)ControllerField.GetValue(handler);
        var have = inventory.Equipment.GetAllItems().Concat(inventory.Stash?.GetAllItems() ?? Enumerable.Empty<Item>()).ToList();
        foreach (var top in factory.FlatItemsToTree(flat, true).Items.Values.Where(item => item.CurrentAddress == null))
        {
            var item = flat.First(f => f._id == (MongoID)top.Id);
            var parent = have.FirstOrDefault(i => i.Id == item.parentId.Value.ToString()) as CompoundItem;
            var container = parent?.GetContainer(item.slotId);
            ItemAddress to;
            if (container is Grid grid)
            {
                to = grid.CreateItemAddress(ItemDeserializer.CreateItemLocation<LocationInGrid>(item.location));
            }
            else if (container is Slot slot)
            {
                to = slot.CreateItemAddress();
            }
            else
            {
                CompanionsPlugin.Log.LogError($"New items in bags: no container {item.slotId} in {item.parentId}");
                continue;
            }

            var added = ItemManipulator.AddWithoutRestrictions(top, to, controller);
            if (added.Succeeded)
            {
                added.Value.RaiseEvents(controller, CommandStatus.Begin);
                added.Value.RaiseEvents(controller, CommandStatus.Succeed);
            }
            else
            {
                CompanionsPlugin.Log.LogError($"New items in bags: couldn't add {top.Id}: {added.Error}");
            }
        }
    }
}

/// <summary>
/// Travel switches off the traders who aren't where the player is, Rhea among them away from home,
/// and she is first in the list. The game's trader screen opens on the trader it was given, or on the
/// first in the list, and when that one isn't available it stops halfway: the player's panel is left
/// unfilled and the trade screen's category panel never starts, so the next trader's stock fails to
/// show. The screen is pointed at the first trader who is available instead.
/// </summary>
public class TraderScreenOpenPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(TraderScreensGroup), nameof(TraderScreensGroup.Show), new[] { typeof(TraderScreensGroup.TraderScreenController) });

    private static readonly FieldInfo TradersListField = AccessTools.Field(typeof(TraderScreensGroup.TraderScreenController), nameof(TraderScreensGroup.TraderScreenController.TradersList));

    [PatchPrefix]
    public static void Prefix(TraderScreensGroup __instance, TraderScreensGroup.TraderScreenController controller)
    {
        try
        {
            // The roadside post is only listed while the player is at one
            if (controller.TradersList != null && controller.TradersList.Any(Travel.HiddenPost))
            {
                TradersListField.SetValue(controller, controller.TradersList.Where(t => !Travel.HiddenPost(t)).ToArray());
            }

            var wanted = controller.Trader ?? __instance.Trader ?? controller.TradersList?.FirstOrDefault();
            if (wanted == null || wanted.Info.Available)
            {
                return;
            }

            var open = controller.TradersList?.FirstOrDefault(t => t.Info.Available);
            if (open == null)
            {
                return;
            }

            controller.Trader = open;
            __instance.Trader = open;
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Trader screen: {ex}");
        }
    }
}

/// <summary>
/// Where the player is between raids, as the server says (travel), and the locks that follow from it.
/// Asked each time the menus come back; locks are checked every frame while away, because the game
/// switches its own buttons back on at times (coming back from a raid, the flea market's status).
/// </summary>
public static class Travel
{
    private static readonly FieldInfo TooltipAreasField = AccessTools.Field(typeof(MenuTaskBar), "_hoverTooltipAreas");
    private static readonly FieldInfo RagfairField = AccessTools.Field(typeof(MenuTaskBar), "_ragfair");

    private static bool _wasInMenus;
    private static bool _asking;
    private static bool _locked;
    private static TMPro.TextMeshProUGUI _where;
    private static GameObject _setOut;
    private static TMPro.TextMeshProUGUI _setOutLabel;
    private static GameObject _order;
    private static GameObject _camp;

    /// <summary>The last answer from the server; null until there is one (nothing is locked then).</summary>
    internal static TravelStateResponse State;

    /// <summary>True when travel is on and the player is away from home.</summary>
    internal static bool Away => State != null && State.Enabled && !State.Home;

    /// <summary>A trader away who is open at home for their tasks only: no trading, services or hand-ins here.</summary>
    internal static bool IsTasksOnly(string traderId) =>
        traderId != null && State is { Enabled: true } now && now.TasksOnly != null && now.TasksOnly.Contains(traderId);

    /// <summary>A trader who isn't where the player is (shut by travel, or open for tasks only): their task items are handed in where they are.</summary>
    internal static bool TraderElsewhere(string traderId) =>
        traderId != null && State is { Enabled: true } now && (IsTasksOnly(traderId) || (now.ClosedTraders?.Contains(traderId) ?? false));

    /// <summary>Trades come from what the player carries: away, or on a road (one set out from home too).</summary>
    internal static bool Carrying => Away || State is { Enabled: true, OnRoad: true };

    /// <summary>Away, with a radio at her end (the intelligence center, or "On the Net"): the Companions screen opens as the radio.</summary>
    internal static bool RadioOpen => Away && State.Radio;

    /// <summary>Rhea is out with the player on this trip (away or on a road): her chat opens in person, and she can be sent home.</summary>
    internal static bool Together => State != null && State.Enabled && State.Together;

    /// <summary>The player is at their camp (away): the character screen shows its storage where the stash would be.</summary>
    internal static bool CampHere => Away && State.CampHere;

    /// <summary>The camp's key under the inventory's hideout area stashes (her kit is 9401).</summary>
    internal const int CampArea = 9402;

    /// <summary>The camp's storage in this inventory; null when the save has none.</summary>
    internal static CompoundItem CampStorage(Inventory inventory) =>
        inventory?.HideoutAreaStashes?.FirstOrDefault(area => Convert.ToInt32(area.Key) == CampArea).Value;

    /// <summary>The Companions screen opens: at home, with the radio, or with her beside the player.</summary>
    internal static bool CompanionsOpen => !Away || RadioOpen || Together;

    /// <summary>What the locked things say.</summary>
    internal static string AwayLine => $"Away from home: you're at {State?.AtName ?? "somewhere else"}.";

    // The roadside post's trader, when the server hasn't said yet (its id in road.json)
    private const string PostTrader = "50e8c6dd86be5c022e376602";

    /// <summary>The roadside post, while the player isn't at one: left out of the trader lists.</summary>
    internal static bool HiddenPost(Trader trader) =>
        trader != null && trader.Id == (State?.PostTrader ?? PostTrader) && !trader.Info.Available;

    /// <summary>Asks the server again (after a road changed where the player is).</summary>
    internal static void Refresh()
    {
        if (!_asking)
        {
            Ask();
        }
    }

    /// <summary>Asks the server again and waits for the answer (or for the question already under way).</summary>
    internal static async System.Threading.Tasks.Task RefreshAsync()
    {
        if (!_asking)
        {
            Ask();
        }

        for (var waited = 0; _asking && waited < 100; waited++)
        {
            await System.Threading.Tasks.Task.Delay(50);
        }
    }

    /// <summary>The road can be opened from the taskbar line: a road can be set out on, or one is under way.</summary>
    private static bool RoadOpen => State is { Enabled: true, Road: true } now && (now.CanSetOut || now.OnRoad);

    internal static void Tick()
    {
        var inMenus = TaskBarHooks.Found ? TaskBarHooks.Visible : MenuHooks.IsMainMenuVisible;
        if (inMenus && !_wasInMenus && !_asking)
        {
            Ask();
        }

        _wasInMenus = inMenus;
        if (inMenus)
        {
            Apply();
            ShowWhere();
        }
    }

    /// <summary>
    /// "HOME" or "AT CUSTOMS" in the taskbar's empty middle (its "Spacer"), on every menu screen, so
    /// the player always knows where they are. Nothing when travel is off or the server didn't answer.
    /// </summary>
    private static void ShowWhere()
    {
        if (_where == null && !MakeWhere())
        {
            return;
        }

        var place = State is { Enabled: true } now ? now.Home ? "HOME" : $"AT {(now.AtName ?? now.At ?? "?").ToUpperInvariant()}" : string.Empty;

        // And the story clock beside it, so the hours a trip takes show wherever the player is
        var clock = place.Length > 0 && State.Clock is { } at
            ? $" <cspace=1><color=#{Theme.ToHex(Theme.TextDim)}>·  {RoadScreen.ClockText(at.Minutes)}{(at.Night ? "  ·  NIGHT" : "")}</color></cspace>"
            : string.Empty;
        var text = place + clock;
        if (_where.text != text)
        {
            _where.text = text;
            _where.color = Away ? Theme.AccentBright : Theme.TextDim;
        }

        // The road (when there is one to walk, or one under way), and orders from traders away at home (a road perk)
        var road = place.Length > 0 && RoadOpen;
        if (_setOut != null)
        {
            if (_setOut.activeSelf != road)
            {
                _setOut.SetActive(road);
            }

            var label = State?.OnRoad == true ? "ON THE ROAD" : "SET OUT";
            if (road && _setOutLabel != null && _setOutLabel.text != label)
            {
                _setOutLabel.text = label;
            }
        }

        var order = State is { Enabled: true, Home: true, Orders: true };
        if (_order != null && _order.activeSelf != order)
        {
            _order.SetActive(order);
        }

        // The camp page (make camp, your camp, a bed), away and off the road, whether or not the player is tired
        var camp = Away && State is { Road: true, OnRoad: false };
        if (_camp != null && _camp.activeSelf != camp)
        {
            _camp.SetActive(camp);
        }

        HoldWidth(_setOut);
        HoldWidth(_camp);
        HoldWidth(_order);
    }

    /// <summary>
    /// A tab keeps the width its label needs: when the middle of the taskbar runs short, the place and
    /// clock label gives way (it ends in "…"), never the buttons.
    /// </summary>
    private static void HoldWidth(GameObject tab)
    {
        if (tab == null || !tab.activeInHierarchy)
        {
            return;
        }

        var element = tab.GetComponent<LayoutElement>() ?? tab.AddComponent<LayoutElement>();
        var width = LayoutUtility.GetPreferredWidth((RectTransform)tab.transform);
        if (width > 0 && Math.Abs(element.minWidth - width) > 0.5f)
        {
            element.minWidth = width;
        }
    }

    private static bool MakeWhere()
    {
        var spacer = TaskBarHooks.TaskBar != null ? TaskBarHooks.TaskBar.transform.Find("Tabs/Spacer") : null;
        if (spacer == null)
        {
            return false;
        }

        var holder = new GameObject("TravelWhere", typeof(RectTransform));
        holder.transform.SetParent(spacer, false);
        holder.AddComponent<LayoutElement>().ignoreLayout = true;
        var rect = (RectTransform)holder.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(14, 0);
        rect.offsetMax = new Vector2(-14, 0);
        var row = holder.AddComponent<HorizontalLayoutGroup>();
        row.childAlignment = TextAnchor.MiddleLeft;
        row.childControlWidth = row.childControlHeight = true;
        row.childForceExpandWidth = false;
        row.childForceExpandHeight = true;
        row.spacing = 12;

        // Where the player is: a plain label in the HIDEOUT tab's font
        var whereGo = new GameObject("Where", typeof(RectTransform));
        whereGo.transform.SetParent(holder.transform, false);
        var template = TaskBarHooks.VisibleHideoutTab?.GetComponentInChildren<TMPro.TextMeshProUGUI>(true);
        Theme.EnsureFont();
        _where = whereGo.AddComponent<TMPro.TextMeshProUGUI>();
        _where.font = template != null ? template.font : Theme.Font;
        _where.fontSize = template != null ? template.fontSize : 14;
        _where.characterSpacing = 4;
        _where.alignment = TMPro.TextAlignmentOptions.MidlineLeft;
        _where.enableWordWrapping = false;
        _where.overflowMode = TMPro.TextOverflowModes.Ellipsis;
        _where.raycastTarget = false;
        _where.text = string.Empty;

        // The road and orders: copies of the game's own taskbar tabs (box, icon, hover)
        if (TaskBarHooks.CloneTab(holder.transform, -1, "TravelSetOut", "SET OUT", TaskBarHooks.SetOutIcon, () =>
            {
                if (RoadOpen)
                {
                    RoadScreen.Open();
                }
            }) is { } setOut)
        {
            _setOut = setOut.Tab;
            _setOutLabel = setOut.Label;
            _setOut.SetActive(false);
        }

        if (TaskBarHooks.CloneTab(holder.transform, -1, "TravelCamp", "CAMP", TaskBarHooks.CampIcon, () =>
            {
                if (Away && State is { Road: true, OnRoad: false })
                {
                    RoadScreen.OpenCamp();
                }
            }) is { } campTab)
        {
            _camp = campTab.Tab;
            _camp.SetActive(false);
        }

        if (TaskBarHooks.CloneTab(holder.transform, -1, "TravelOrder", "ORDER", TaskBarHooks.OrderIcon, () =>
            {
                if (State is { Home: true, Orders: true })
                {
                    OrderWindow.Open();
                }
            }) is { } order)
        {
            _order = order.Tab;
            _order.SetActive(false);
        }

        return true;
    }

    private static async void Ask()
    {
        _asking = true;
        try
        {
            State = await CompanionApi.TravelState();
            CompanionsPlugin.Log.LogInfo(State.Enabled ? $"Travel: {(State.Home ? "home" : "at " + State.AtName)}" : "Travel: off");
            SyncTraders();
        }
        catch (ApiException)
        {
            // An older server mod: nothing is locked
            State = null;
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Travel: {ex}");
        }
        finally
        {
            _asking = false;
        }
    }

    /// <summary>
    /// The game's own copy of which traders are switched off, made to match what the server says. It is
    /// normally updated by the server's answers, but a trader whose entry in the save came late (one this mod
    /// adds, on the first start) or an answer that was missed would otherwise stay wrong until the next raid.
    /// </summary>
    private static void SyncTraders()
    {
        try
        {
            var profile = RoadGame.Profile;
            if (profile == null || State == null)
            {
                return;
            }

            var changed = 0;
            foreach (var (ids, off) in new[] { (State.ClosedTraders, true), (State.Traders, false) })
            {
                foreach (var id in ids ?? new List<string>())
                {
                    if (profile.TryGetTraderInfo(id, out var info) && info.Disabled != off)
                    {
                        info.SetDisabled(off);
                        changed++;
                    }
                }
            }

            if (changed > 0)
            {
                CompanionsPlugin.Log.LogInfo($"Travel: {changed} trader(s) switched to match the server");
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"Travel: couldn't match the traders: {ex.Message}");
        }
    }

    /// <summary>Locks the taskbar's HIDEOUT and FLEA MARKET and the main menu's HIDEOUT and COMPANIONS away from home, and unlocks them once.</summary>
    private static void Apply()
    {
        var away = Away;
        if (!away && !_locked)
        {
            return;
        }

        var areas = TaskBarHooks.TaskBar != null ? TooltipAreasField?.GetValue(TaskBarHooks.TaskBar) as Dictionary<EMenuType, HoverTooltipArea> : null;
        if (away)
        {
            foreach (var menu in new[] { EMenuType.Hideout, EMenuType.RagFair })
            {
                if (areas != null && areas.TryGetValue(menu, out var area) && area != null && !area.enabled)
                {
                    area.SetUnlockStatus(false);
                    area.SetMessageText(AwayLine, true);
                }
            }

            SetInteractable(false, RadioOpen || Together);
            _locked = true;
            return;
        }

        // Home again: HIDEOUT opens, the flea market goes back to what the game says of it (level, bans)
        if (areas != null && areas.TryGetValue(EMenuType.Hideout, out var hideout) && hideout != null)
        {
            hideout.SetUnlockStatus(true);
            hideout.SetMessageText(string.Empty);
        }

        if (areas != null && areas.TryGetValue(EMenuType.RagFair, out var flea) && flea != null)
        {
            var ragfair = RagfairField?.GetValue(TaskBarHooks.TaskBar) as RagFair;
            flea.SetUnlockStatus(ragfair != null && !ragfair.Disabled);
            if (ragfair != null)
            {
                flea.SetMessageText(ragfair.GetFormattedStatusDescription);
            }
        }

        SetInteractable(true, true);
        _locked = false;
    }

    private static void SetInteractable(bool hideoutOpen, bool companionsOpen)
    {
        if (MenuHooks.HideoutButton is { } hideout && hideout.Interactable != hideoutOpen)
        {
            hideout.Interactable = hideoutOpen;
        }

        if (MenuHooks.CompanionButton != null && MenuHooks.CompanionButton.GetComponent<DefaultUIButton>() is { } companions && companions.Interactable != companionsOpen)
        {
            companions.Interactable = companionsOpen;
        }
    }

    /// <summary>True at home; away, says the flea market is at home and returns false.</summary>
    internal static bool AllowFlea()
    {
        if (!Away)
        {
            return true;
        }

        EFT.Communications.NotificationManager.DisplayWarningNotification($"The flea market is at home. {AwayLine}");
        return false;
    }

    /// <summary>True when the item lies in the stash or on the sorting table: at home, out of reach while away.</summary>
    internal static bool AtHome(Inventory inventory, Item item)
    {
        var home = new Item[] { inventory.Stash, inventory.SortingTable };
        return item.GetAllParentItems().Any(parent => home.Contains(parent));
    }

    /// <summary>The items the player carries in their backpack, rig, pockets and secure container (not those containers, nor what is worn).</summary>
    internal static List<Item> Carried(Inventory inventory)
    {
        var carried = new List<Item>();
        if (inventory?.Equipment == null)
        {
            return carried;
        }

        foreach (var slot in new[] { EquipmentSlot.Backpack, EquipmentSlot.TacticalVest, EquipmentSlot.Pockets, EquipmentSlot.SecuredContainer })
        {
            if (inventory.Equipment.GetSlot(slot).ContainedItem is { } container)
            {
                carried.AddRange(container.GetAllItems().Where(item => item != container));
            }
        }

        return carried;
    }
}

/// <summary>
/// The map select: at home a PMC raid can start only on the home maps (a Scav run anywhere); away
/// the server has already locked every map but the one the player is at. Each map's own "locked"
/// flag is what the game greys out and refuses to start, so it is set here for a PMC and put back
/// for a Scav.
/// </summary>
public class MapSelectPatch : ModulePatch
{
    private static object _seen;
    private static Dictionary<LocationSettings.Location, bool> _original = new Dictionary<LocationSettings.Location, bool>();

    /// <summary>The map is locked only because travel doesn't let a raid start there (the game itself would allow it).</summary>
    internal static bool LockedByTravel(LocationSettings.Location location) =>
        location != null && location.Locked && _original.TryGetValue(location, out var was) && !was;

    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(EFT.UI.Matchmaker.MatchMakerSelectionLocationScreen), nameof(EFT.UI.Matchmaker.MatchMakerSelectionLocationScreen.Show),
            new[] { typeof(IEftSession), typeof(RaidSettings), typeof(MatchmakerPlayersController) });

    [PatchPrefix]
    public static void Prefix(IEftSession session, RaidSettings raidSettings)
    {
        try
        {
            var locations = session?.LocationSettings?.locations;
            if (locations == null)
            {
                return;
            }

            if (!ReferenceEquals(locations, _seen))
            {
                // A new list from the server (it is asked again after every raid): its own flags are the originals
                _seen = locations;
                _original = locations.Values.Where(l => l != null).ToDictionary(l => l, l => l.Locked);
            }

            var state = Travel.State;
            var pmc = raidSettings?.Side == ESideType.Pmc;
            var open = state != null && state.Enabled && state.RaidMaps.Count > 0 ? new HashSet<string>(state.RaidMaps, StringComparer.OrdinalIgnoreCase) : null;
            foreach (var location in locations.Values.Where(l => l != null))
            {
                var original = _original.TryGetValue(location, out var was) ? was : location.Locked;
                location.Locked = original || (pmc && open != null && !open.Contains(location.Id));
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Travel map select: {ex}");
        }
    }
}

/// <summary>A Scav run starts from home only: away, the Scav side is greyed out with a line saying why.</summary>
public class ScavSidePatch : ModulePatch
{
    private static readonly FieldInfo ScavDisabledField = AccessTools.Field(typeof(EFT.UI.Matchmaker.MatchMakerSideSelectionScreen), "_scavDisabled");
    private static readonly FieldInfo BlockMessageField = AccessTools.Field(typeof(EFT.UI.Matchmaker.MatchMakerSideSelectionScreen), "_savageBlockMessage");

    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(EFT.UI.Matchmaker.MatchMakerSideSelectionScreen), "SetScavAvailable");

    [PatchPrefix]
    public static void Prefix(EFT.UI.Matchmaker.MatchMakerSideSelectionScreen __instance)
    {
        try
        {
            if (Travel.Away)
            {
                ScavDisabledField?.SetValue(__instance, true);
            }
            else
            {
                // What the game itself would say (a ban), in case we set it last time
                __instance.BanChangedHandler(EBanType.Online);
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Travel Scav: {ex}");
        }
    }

    [PatchPostfix]
    public static void Postfix(EFT.UI.Matchmaker.MatchMakerSideSelectionScreen __instance)
    {
        if (Travel.Away && BlockMessageField?.GetValue(__instance) is TMPro.TMP_Text message)
        {
            message.text = "Scav runs start from home.";
            message.gameObject.SetActive(true);
        }
    }
}

/// <summary>
/// Away from home the character screen (and the gear screen before a raid) shows no stash: the player has
/// what they carry. At their camp it shows the camp's storage in its place.
/// </summary>
public class NoStashAwayPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.GetDeclaredMethods(typeof(InventoryScreen)).First(m => m.Name == nameof(InventoryScreen.Show) && m.GetParameters().Length == 10);

    [PatchPrefix]
    public static void Prefix(InventoryController controller, ref CompoundItem lootItem)
    {
        if (Travel.Away && lootItem != null && ReferenceEquals(lootItem, controller?.Inventory?.Stash))
        {
            lootItem = Travel.CampHere ? Travel.CampStorage(controller.Inventory) : null;
        }
    }
}

/// <summary>Away from home the trade screen's AUTO fill pays with what the player carries, not what lies in the stash.</summary>
public class CarriedAutoFillPatch : ModulePatch
{
    private static readonly FieldInfo AssortmentField = AccessTools.Field(typeof(BarterSchemePanel), "_traderAssortment");
    private static readonly FieldInfo ControllerField = AccessTools.Field(typeof(BarterSchemePanel), "_inventoryController");

    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BarterSchemePanel), nameof(BarterSchemePanel.AutoFill));

    [PatchPrefix]
    public static bool Prefix(BarterSchemePanel __instance)
    {
        try
        {
            if (!Travel.Carrying || !(ControllerField?.GetValue(__instance) is InventoryController controller))
            {
                return true;
            }

            var assortment = AssortmentField?.GetValue(__instance) as EFT.Trading.Assortment;
            assortment?.CurrentRequisites?.AutoFill(Travel.Carried(controller.Inventory).Where(item => item.IsExchangeable()));
            return false;
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Travel auto fill: {ex}");
            return true;
        }
    }
}

/// <summary>Away from home the money shown on the trade screen is the money the player carries.</summary>
public class CarriedMoneyPatch : ModulePatch
{
    private static readonly FieldInfo MoneyField = AccessTools.Field(typeof(TradingPlayerPanel), "_moneyCountPanel");

    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(TradingPlayerPanel), nameof(TradingPlayerPanel.Set));

    [PatchPostfix]
    public static void Postfix(TradingPlayerPanel __instance, Profile profile)
    {
        if (Travel.Carrying && MoneyField?.GetValue(__instance) is DisplayMoneyPanelTMPText money)
        {
            money.Show(Travel.Carried(profile.Inventory));
        }
    }
}

/// <summary>
/// Away from home the trade screen's right side shows what the player carries in place of the stash:
/// a block per container (backpack, rig, pockets, secure container) with its name, stacked in the
/// stash's own scroll area (its content is a vertical layout). A rig is drawn in its own layout, the
/// one the character screen uses (<c>ContainedGridsView.CreateGrids</c>); anything else is drawn grid by
/// grid in a row with copies of the stash's grid view. Items dragged from them to the selling table are
/// the real items, as from the stash. The game rebuilds that side only when the trader changes
/// (<c>ShouldUpdateStashGrid</c>), and each grid view follows its own grid after that.
/// </summary>
public class CarriedTradeGridsPatch : ModulePatch
{
    private static readonly FieldInfo StashGridViewField = AccessTools.Field(typeof(TraderDealScreen), "_stashGridView");
    private static readonly FieldInfo StashPanelField = AccessTools.Field(typeof(TraderDealScreen), "_stashPanel");
    private static readonly FieldInfo StashField = AccessTools.Field(typeof(TraderDealScreen), "_stash");
    private static readonly FieldInfo ControllerField = AccessTools.Field(typeof(TraderDealScreen), "_stashController");
    private static readonly FieldInfo UiContextField = AccessTools.Field(typeof(TraderDealScreen), "_itemUiContext");
    private static readonly FieldInfo TraderField = AccessTools.Field(typeof(TraderDealScreen), "_trader");
    private static readonly FieldInfo FilterPanelField = AccessTools.Field(typeof(SimpleStashPanel), "_filterPanel");

    private static readonly EquipmentSlot[] Containers = { EquipmentSlot.Backpack, EquipmentSlot.TacticalVest, EquipmentSlot.Pockets, EquipmentSlot.SecuredContainer };

    // The blocks we added under the stash's scroll content
    private static readonly List<GameObject> Blocks = new List<GameObject>();
    private static readonly List<CompoundItem> Shown = new List<CompoundItem>();
    private static bool _showingCarried;

    // The category filter beside the player's side, driven by us while it shows the carried grids
    private static FilterPanel _filter;

    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(TraderDealScreen), nameof(TraderDealScreen.ShouldUpdateStashGrid));

    [PatchPostfix]
    public static void Postfix(TraderDealScreen __instance, ref bool __result)
    {
        try
        {
            if (!Travel.Carrying)
            {
                if (_showingCarried)
                {
                    // Home again with the screen still set up for the gear: the stash is drawn again
                    Clear();
                    _showingCarried = false;
                    __result = ((EFT.Trading.Trader)TraderField.GetValue(__instance))?.CurrentAssortment != null;
                }

                return;
            }

            if (!__result)
            {
                return;
            }

            // The game would show the stash now: show what the player carries instead
            __result = false;
            Show(__instance);
            _showingCarried = true;
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Travel trade screen: {ex}");
        }
    }

    private static void Show(TraderDealScreen screen)
    {
        var view = (TradingGridView)StashGridViewField.GetValue(screen);
        var panel = (SimpleStashPanel)StashPanelField.GetValue(screen);
        var stash = (Stash)StashField.GetValue(screen);
        var controller = (InventoryController)ControllerField.GetValue(screen);
        var ui = (ItemUiContext)UiContextField.GetValue(screen);
        var assortment = ((EFT.Trading.Trader)TraderField.GetValue(screen)).CurrentAssortment;

        Clear();
        if (view.gameObject.activeSelf)
        {
            view.Close();
        }

        if (panel.gameObject.activeSelf)
        {
            panel.Close();
        }

        var carried = Containers
            .Select(slot => controller.Inventory.Equipment.GetSlot(slot).ContainedItem as CompoundItem)
            .Where(item => item != null && item.Grids != null && item.Grids.Length > 0)
            .ToList();
        if (carried.Count == 0)
        {
            return;
        }

        var context = new TradingItemContext(stash, ETradeMode.Sale, ETradingSide.Player);
        panel.Show(carried[0], controller, context, false, null, SimpleStashPanel.EStashSearchAvailability.Unavailable);

        var content = view.transform.parent;
        var drawn = new List<string>();
        foreach (var container in carried)
        {
            var block = Block(content, container.ShortName.Localized().ToUpperInvariant());
            Blocks.Add(block);
            if (container.GetItemComponent<GridLayoutComponent>() != null)
            {
                try
                {
                    if (Layout(block.transform, container, context, controller, ui) is { } layout)
                    {
                        drawn.Add($"{container.ShortName.Localized()} in its layout ({layout.GridViews?.Length ?? 0} grids)");
                        continue;
                    }
                }
                catch (Exception ex)
                {
                    // A rig whose layout can't be had (a modded one without it): drawn grid by grid below
                    CompanionsPlugin.Log.LogWarning($"Travel trade screen: no layout for {container.ShortName.Localized()}: {ex.Message}");
                    foreach (var leftover in block.GetComponentsInChildren<ContainedGridsView>(true))
                    {
                        UnityEngine.Object.Destroy(leftover.gameObject);
                    }
                }
            }

            // A row of the container's grids, each a copy of the stash's view (made from it while it is closed)
            var row = new GameObject("Grids", typeof(RectTransform));
            row.transform.SetParent(block.transform, false);
            var rowLayout = row.AddComponent<HorizontalLayoutGroup>();
            rowLayout.spacing = 4;
            rowLayout.childAlignment = TextAnchor.UpperLeft;
            rowLayout.childControlWidth = rowLayout.childControlHeight = true;
            rowLayout.childForceExpandWidth = rowLayout.childForceExpandHeight = false;
            foreach (var grid in container.Grids)
            {
                var copy = UnityEngine.Object.Instantiate(view.gameObject, row.transform, false);
                copy.name = $"Carried {grid.ID}";
                var gridView = copy.GetComponent<TradingGridView>();
                gridView.IsMagnified = false;
                gridView.Show(grid, context, assortment, controller, ui);
                drawn.Add(DrawWhole(gridView, grid, ui));
            }
        }

        Shown.AddRange(carried);
        SendHomeButton(content, (EFT.Trading.Trader)TraderField.GetValue(screen));
        HookFilter(FilterPanelField?.GetValue(panel) as FilterPanel ?? view.FilterPanel);
        CompanionsPlugin.Log.LogInfo($"Travel trade screen: {string.Join(", ", drawn)}");
    }

    /// <summary>
    /// When the trader on screen is the one who lives here, a SEND HOME button above the gear: what is picked
    /// goes home by the trader's next run (<see cref="SendHomeWindow"/>). Rebuilt with the blocks.
    /// </summary>
    private static void SendHomeButton(Transform content, EFT.Trading.Trader trader)
    {
        if (trader == null || Travel.State?.SendHome == null || !Travel.State.SendHome.Contains(trader.Id))
        {
            return;
        }

        var block = new GameObject("SendHome", typeof(RectTransform));
        block.transform.SetParent(content, false);
        block.transform.SetAsFirstSibling();
        var layout = block.AddComponent<HorizontalLayoutGroup>();
        layout.padding = new RectOffset(0, 0, 4, 6);
        layout.childAlignment = TextAnchor.MiddleLeft;
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;
        var id = trader.Id;
        var name = trader.LocalizedName;
        UIKit.Button(block.transform, "SEND HOME ›", () => SendHomeWindow.Open(id, name), ButtonStyle.Primary, height: 34);
        Blocks.Add(block);
    }

    /// <summary>
    /// The category filter beside the gear (weapons, ammo, meds...). The game's grid views would feed it
    /// only from the stash, and each copy shown resets it, and a trade screen grid only filters when it
    /// is built from a list of items. So here it is fed every item in the carried grids, and a category
    /// picked hides the item views that aren't in it.
    /// </summary>
    private static void HookFilter(FilterPanel filter)
    {
        if (filter == null)
        {
            return;
        }

        _filter = filter;
        filter.ClearChoice();
        filter.Show();
        filter.CurrentFilterChanged += ApplyFilter;
        ApplyFilter();
    }

    private static void ApplyFilter()
    {
        try
        {
            if (_filter == null)
            {
                return;
            }

            // Fed afresh each time: trades since the screen opened change what is carried
            _filter.ClearItems();
            foreach (var item in Shown.SelectMany(container => container.Grids ?? Array.Empty<Grid>()).SelectMany(grid => grid.Items))
            {
                _filter.RegisterItem(item);
            }

            var rule = _filter.CurrentFilter;
            foreach (var view in Blocks.Where(b => b != null).SelectMany(b => b.GetComponentsInChildren<GridView>(true)))
            {
                foreach (var itemView in view.GridItemViews.Where(v => v != null))
                {
                    var show = rule == null || rule.Type == FilterPanel.EFilterItemType.All || rule.Check(itemView.Item);
                    if (itemView.gameObject.activeSelf != show)
                    {
                        itemView.gameObject.SetActive(show);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Travel trade screen filter: {ex}");
        }
    }

    /// <summary>A block for one container: its name, then whatever is drawn of it, sized by its contents.</summary>
    private static GameObject Block(Transform content, string name)
    {
        var block = new GameObject($"Carried {name}", typeof(RectTransform));
        block.transform.SetParent(content, false);
        var layout = block.AddComponent<VerticalLayoutGroup>();
        layout.spacing = 2;
        layout.padding = new RectOffset(0, 0, 4, 10);
        layout.childAlignment = TextAnchor.UpperLeft;
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;
        var fitter = block.AddComponent<ContentSizeFitter>();
        fitter.horizontalFit = fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        var label = new GameObject("Name", typeof(RectTransform));
        label.transform.SetParent(block.transform, false);
        var text = label.AddComponent<TMPro.TextMeshProUGUI>();
        if (Theme.Font != null)
        {
            text.font = Theme.Font;
        }

        text.text = name;
        text.fontSize = 14;
        text.color = new Color(0.72f, 0.74f, 0.70f);
        text.enableWordWrapping = false;
        label.AddComponent<LayoutElement>().preferredHeight = 20;
        return block;
    }

    /// <summary>The container drawn in its own layout (a rig's), as the character screen draws it; null when there is none.</summary>
    private static ContainedGridsView Layout(Transform block, CompoundItem container, ItemContext context, InventoryController controller, ItemUiContext ui)
    {
        var layout = ContainedGridsView.CreateGrids(container, null);
        if (layout == null)
        {
            return null;
        }

        layout.transform.SetParent(block, false);
        layout.Show(container, context, controller, null, ui);

        // Its size, for the block's layout: what its grids take up
        var rect = (RectTransform)layout.transform;
        LayoutRebuilder.ForceRebuildLayoutImmediate(rect);
        var size = rect.rect.size;
        if (size.x < 1 || size.y < 1)
        {
            var min = new Vector2(float.MaxValue, float.MaxValue);
            var max = new Vector2(float.MinValue, float.MinValue);
            var corners = new Vector3[4];
            foreach (var child in layout.GetComponentsInChildren<GridView>(true))
            {
                ((RectTransform)child.transform).GetWorldCorners(corners);
                foreach (var corner in corners)
                {
                    var local = rect.InverseTransformPoint(corner);
                    min = Vector2.Min(min, local);
                    max = Vector2.Max(max, local);
                }
            }

            size = max.x > min.x ? max - min : new Vector2(63, 63);
        }

        var element = layout.gameObject.GetComponent<LayoutElement>() ?? layout.gameObject.AddComponent<LayoutElement>();
        element.preferredWidth = element.minWidth = size.x;
        element.preferredHeight = element.minHeight = size.y;
        return layout;
    }

    /// <summary>
    /// A trade screen grid view makes no item views of its own when shown (its <c>PrepareItems</c> only
    /// registers items with the filter panel; the views come from the magnifier, which knows only the
    /// stash's view). So each item of the carried grid gets its view here, the way a plain grid view
    /// makes them. Returns what was drawn, for the log.
    /// </summary>
    private static string DrawWhole(TradingGridView view, Grid grid, ItemUiContext ui)
    {
        var items = 0;
        foreach (var pair in grid.ContainedItems.ToList())
        {
            items++;
            if (!view.GridItemViews.Any(v => v.Item == pair.Key))
            {
                view.CreateItemView(pair.Key, pair.Value, ui);
            }
        }

        return $"{grid.ParentItem?.ShortName.Localized()}/{grid.ID} {items} items, {view.GridItemViews.Count()} drawn";
    }

    /// <summary>Takes the blocks away again (home again, or the trade screen closing).</summary>
    internal static void Clear()
    {
        if (_filter != null)
        {
            _filter.CurrentFilterChanged -= ApplyFilter;
            _filter = null;
        }

        Shown.Clear();
        foreach (var block in Blocks.Where(b => b != null))
        {
            foreach (var element in block.GetComponentsInChildren<UIElement>(true))
            {
                try
                {
                    if (element is GridView || element is ContainedGridsView)
                    {
                        element.Close();
                    }
                }
                catch
                {
                    // Destroyed below either way
                }
            }

            UnityEngine.Object.Destroy(block);
        }

        Blocks.Clear();
    }
}

/// <summary>The trade screen closing for good takes the carried grid views with it.</summary>
public class CarriedTradeGridsClosePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(TraderDealScreen), nameof(TraderDealScreen.FullClose));

    [PatchPostfix]
    public static void Postfix() => CarriedTradeGridsPatch.Clear();
}

/// <summary>
/// Quest hand-ins away from home: the game offers every matching item in the stash and on the player
/// (<c>AllExceptHideoutStashes</c>), and the stash is at home. Away, what lies in the stash or on the
/// sorting table is taken out of what the hand-over button counts and the hand-over window lists;
/// what the player carries or wears, and quest items, are offered as before. The server takes a
/// handed-in item by its id wherever it is, and refuses one from the stash away as well.
/// </summary>
public class QuestHandoverItemsPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(EFT.Quests.ConditionsConnectorsManager<EFT.Quests.Quest>), "GetItemsForConditionIEnumerable");

    [PatchPostfix]
    public static void Postfix(Inventory inventory, ref IEnumerable<Item> __result)
    {
        if (Travel.Away && __result != null && inventory != null)
        {
            __result = __result.Where(item => !Travel.AtHome(inventory, item)).ToList();
        }
    }
}

/// <summary>The same for a weapon build handed in (Gunsmith-style tasks): away, only a gun on the player counts.</summary>
public class QuestHandoverWeaponsPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(Inventory), nameof(Inventory.GetWeaponAssembly));

    [PatchPostfix]
    public static void Postfix(ref List<Item> __result)
    {
        if (Travel.Away && __result != null)
        {
            __result = __result.Where(item => item.GetAllParentItems().Any(parent => parent is InventoryEquipment)).ToList();
        }
    }
}

/// <summary>
/// A task that asks for money shows its HAND OVER button by the money in the stash alone. Away, the
/// button follows the money the player carries instead (the hand-over itself already takes only that).
/// </summary>
public class QuestHandoverMoneyButtonPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(QuestObjectiveView), nameof(QuestObjectiveView.OnConditionChanged));

    [PatchPostfix]
    public static void Postfix(DefaultUIButton ____handoverButton, EFT.Quests.Quest ____quest, EFT.Quests.Condition ___Condition, Profile ___Profile)
    {
        try
        {
            if (!Travel.Away || ____handoverButton == null || ____quest == null || ___Profile == null
                || ___Condition is not EFT.Quests.ConditionHandoverItem handover || handover.target == null || handover.target.Length == 0
                || !CurrencyUtil.IsCurrencyId(handover.target[0]))
            {
                return;
            }

            var carried = EFT.Quests.ConditionalController<EFT.Quests.Quest>.GetItemsForCondition(___Profile.Inventory, handover).Length > 0;
            ____handoverButton.gameObject.SetActive(____quest.QuestStatus == EFT.Quests.EQuestStatus.Started && !____quest.IsConditionDone(___Condition) && carried);
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Travel hand-over button: {ex}");
        }
    }
}

/// <summary>
/// The flea market's side doors away from home: an item's "Filter by item", "Linked search" and
/// "Required search" (and anything else that searches the flea from outside it) go through
/// <c>RagFair.ExternalRagfairSearch</c>, which opens the flea market. Away, it says why and stays shut.
/// </summary>
public class FleaSearchAwayPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(RagFair), nameof(RagFair.ExternalRagfairSearch));

    [PatchPrefix]
    public static bool Prefix() => Travel.AllowFlea();
}

/// <summary>
/// Items the game caps in the menus (`RestrictionsInRaid` MaxInLobby: the four boss figurines are 0)
/// can't be moved into the player's gear there; at home they live in the stash. Away there is no stash,
/// so one left in the camp's storage could never come out again (seen 2026-12-23: "Exceeded the limit of
/// item Tagilla figurine in the inventory (0 max)"). Away, a move in the menus doesn't count the cap: the
/// player can carry it to a trader or send it home. Going into a raid with it is still refused by the
/// game's own check at Ready (see <see cref="RaidItemLimitAwayPatch"/>).
/// </summary>
public class CarryLimitAwayPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(ItemManipulator), nameof(ItemManipulator.CheckItemCountLimit));

    [PatchPrefix]
    public static bool Prefix(ItemController itemController, ref ItemManipulator.CountLimitError limitError, ref bool __result)
    {
        if (!Travel.Carrying || !(itemController is BackEndInventoryController)) return true;
        limitError = null;
        __result = true;
        return false;
    }
}

/// <summary>
/// The game's check at Ready (a PMC raid with an item over its menus cap) stays; away, its warning says
/// where such a thing can go.
/// </summary>
public class RaidItemLimitAwayPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(InventoryController), nameof(InventoryController.CheckInRaidItemsRestrictions));

    [PatchPostfix]
    public static void Postfix(ref Comfort.Common.IResult __result)
    {
        try
        {
            if (!Travel.Away || __result == null || __result.Succeed) return;
            __result = new Comfort.Common.FailedResult(__result.Error + ". Leave it at your camp, sell it, or send it home.");
        }
        catch (Exception e)
        {
            CompanionsPlugin.Log.LogWarning("Travel: the raid item limit's warning: " + e.Message);
        }
    }
}

/// <summary>An item's "Add offer" (selling it on the flea market from the character screen) away from home: refused the same way.</summary>
public class FleaOfferAwayPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(ItemUiContext), nameof(ItemUiContext.ShowAddOfferWindow));

    [PatchPrefix]
    public static bool Prefix() => Travel.AllowFlea();
}

/// <summary>The traders' overview screen (the game's "intermediate" trader list) leaves out the roadside post unless the player is at one.</summary>
public class MerchantsListPostPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(EFT.UI.MerchantsList), nameof(EFT.UI.MerchantsList.Show));

    [PatchPrefix]
    public static void Prefix(ref IEnumerable<Trader> tradersList)
    {
        try
        {
            if (tradersList != null && tradersList.Any(Travel.HiddenPost))
            {
                tradersList = tradersList.Where(t => !Travel.HiddenPost(t)).ToArray();
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Trader list: {ex}");
        }
    }
}

/// <summary>Leaving the trade screen that was opened at a roadside post goes back to the post's card.</summary>
public class PostTradeClosedPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(TraderScreensGroup), nameof(TraderScreensGroup.Close));

    [PatchPostfix]
    public static void Postfix() => RoadScreen.TradeClosed();
}

/// <summary>
/// A trader away open at home for their tasks only (the "tasks" road perk): their screen opens on TASKS,
/// with TRADE and SERVICES greyed out, the way the game greys SERVICES for a trader without any. The
/// server refuses trades, services and hand-ins with them anyway.
/// </summary>
public class TraderTasksOnlyPatch : ModulePatch
{
    private static readonly FieldInfo TradingTabField = AccessTools.Field(typeof(TraderScreensGroup), "_tradingTab");
    private static readonly FieldInfo ServicesTabField = AccessTools.Field(typeof(TraderScreensGroup), "_servicesTab");

    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(TraderScreensGroup), nameof(TraderScreensGroup.SelectTrader));

    [PatchPostfix]
    public static void Postfix(TraderScreensGroup __instance)
    {
        try
        {
            var only = Travel.IsTasksOnly(__instance.Trader?.Id);
            SetTab(TradingTabField?.GetValue(__instance) as Tab, !only);
            if (!only)
            {
                return;
            }

            SetTab(ServicesTabField?.GetValue(__instance) as Tab, false);
            if (__instance.TraderMode != TraderScreensGroup.ETraderMode.Tasks)
            {
                __instance.TraderMode = TraderScreensGroup.ETraderMode.Tasks;
                __instance.SetMode(TraderScreensGroup.ETraderMode.Tasks);
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Travel tasks-only trader: {ex}");
        }
    }

    private static void SetTab(Tab tab, bool on)
    {
        if (tab == null)
        {
            return;
        }

        var group = tab.GetComponent<CanvasGroup>() ?? tab.gameObject.AddComponent<CanvasGroup>();
        group.alpha = on ? 1f : 0.3f;
        group.interactable = on;
        group.blocksRaycasts = on;
        tab.Interactable = on;
    }
}

/// <summary>
/// A task of a trader who isn't where the player is (shut by travel, or open at home for tasks only):
/// no HAND OVER button, on their trader screen or the character screen's TASKS tab. Items are handed in
/// where the trader is; the server refuses the rest.
/// </summary>
public class QuestHandoverElsewherePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(QuestObjectiveView), nameof(QuestObjectiveView.OnConditionChanged));

    [PatchPostfix]
    public static void Postfix(DefaultUIButton ____handoverButton, EFT.Quests.Quest ____quest)
    {
        if (____handoverButton != null && Travel.TraderElsewhere(____quest?.Template?.TraderId))
        {
            ____handoverButton.gameObject.SetActive(false);
        }
    }
}

/// <summary>The game's list of traders who insure: not those open for tasks only.</summary>
public class InsurersTasksOnlyPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.PropertyGetter(typeof(ClientBackendSession), nameof(ClientBackendSession.Insurers));

    [PatchPostfix]
    public static void Postfix(ref IEnumerable<Trader> __result)
    {
        if (__result != null && Travel.State?.TasksOnly is { Count: > 0 })
        {
            __result = __result.Where(t => !Travel.IsTasksOnly(t.Id)).ToList();
        }
    }
}

/// <summary>
/// Before a PMC raid the game always opens the insurance screen. Away from home the insurers are
/// usually elsewhere (Prapor on Reserve, Therapist on the Streets), and with no insurer at all the
/// screen shows its placeholder trader and locks up on the first click. With nobody here to insure
/// with, the screen is skipped: the menu goes on to the step the screen's NEXT leads to.
/// The step is found by what it does (the one method of the menu flow that makes the insurance
/// screen's controller, and what it hands that controller's OnShowNextScreen), not by generated names.
/// </summary>
public class SkipInsuranceWithNoInsurersPatch : ModulePatch
{
    private static readonly FieldInfo SessionField = AccessTools.Field(typeof(MainMenuShowOperation), "iEftSession");
    private static MethodInfo _next;

    protected override MethodBase GetTargetMethod()
    {
        foreach (var method in AccessTools.GetDeclaredMethods(typeof(MainMenuShowOperation)))
        {
            if (method.IsStatic || method.ReturnType != typeof(void) || method.GetParameters().Length != 0)
            {
                continue;
            }
            List<KeyValuePair<System.Reflection.Emit.OpCode, object>> body;
            try
            {
                body = PatchProcessor.ReadMethodBody(method).ToList();
            }
            catch
            {
                continue;
            }
            if (!body.Any(i => i.Key == System.Reflection.Emit.OpCodes.Newobj
                    && i.Value is ConstructorInfo c && c.DeclaringType == typeof(MatchmakerInsuranceScreen.InsuranceScreenController)))
            {
                continue;
            }
            // controller.OnShowNextScreen += step: the method loaded just before the event's add
            MethodInfo step = null;
            foreach (var i in body)
            {
                if (i.Key == System.Reflection.Emit.OpCodes.Ldftn)
                {
                    step = i.Value as MethodInfo;
                }
                else if (i.Value is MethodInfo { Name: "add_OnShowNextScreen" } && step is { IsStatic: false }
                    && step.DeclaringType == typeof(MainMenuShowOperation) && step.GetParameters().Length == 0)
                {
                    _next = step;
                    return method;
                }
            }
        }
        return null;
    }

    [PatchPrefix]
    public static bool Prefix(MainMenuShowOperation __instance)
    {
        try
        {
            if (Travel.State is not { Enabled: true } || _next == null
                || SessionField?.GetValue(__instance) is not ITradingSession session || session.Insurers.Any())
            {
                return true;
            }
            EFT.Communications.NotificationManager.DisplayWarningNotification("Nobody here insures: you go in uninsured.");
            _next.Invoke(__instance, null);
            return false;
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"Travel: couldn't skip the insurance screen: {ex.Message}");
            return true;
        }
    }
}

/// <summary>The game's list of traders who repair: not those open for tasks only.</summary>
public class RepairersTasksOnlyPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.PropertyGetter(typeof(ClientBackendSession), nameof(ClientBackendSession.Repairers));

    [PatchPostfix]
    public static void Postfix(ref IEnumerable<Trader> __result)
    {
        if (__result != null && Travel.State?.TasksOnly is { Count: > 0 })
        {
            __result = __result.Where(t => !Travel.IsTasksOnly(t.Id)).ToList();
        }
    }
}
