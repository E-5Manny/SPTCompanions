using System;
using System.Collections.Generic;
using System.Reflection;
using EFT.InputSystem;
using EFT.UI;
using HarmonyLib;
using SPT.Reflection.Patching;
using SPTCompanions.Client.UI;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace SPTCompanions.Client.Patches;

/// <summary>Shared state for the main-menu integration.</summary>
public static class MenuHooks
{
    private static readonly FieldInfo HideoutButtonField = AccessTools.Field(typeof(MenuScreen), "_hideoutButton");
    private static readonly FieldInfo TradeButtonField = AccessTools.Field(typeof(MenuScreen), "_tradeButton");
    private static readonly FieldInfo ExitButtonField = AccessTools.Field(typeof(MenuScreen), "_exitButton");
    private static readonly FieldInfo HeaderLabelField = AccessTools.Field(typeof(DefaultUIButton), "_headerLabel");
    private static readonly FieldInfo OnClickField = AccessTools.Field(typeof(DefaultUIButton), "OnClick");
    private static readonly FieldInfo FontSizeField = AccessTools.Field(typeof(DefaultUIButton), "_fontSize");
    private static readonly MethodInfo SetRawTextMethod =
        AccessTools.Method(typeof(DefaultUIButton), "SetRawText", new[] { typeof(string), typeof(int) });

    internal static MenuScreen Menu;
    internal static GameObject CompanionButton;
    private static DefaultUIButton _hideoutButton;

    /// <summary>The main menu's HIDEOUT button (travel disables it away from home).</summary>
    internal static DefaultUIButton HideoutButton => _hideoutButton;

    // The game hides HIDEOUT when this screen is reused as the in-raid escape menu (and while a
    // reconnect is pending), so its visibility tells the full main menu apart from those.
    public static bool IsMainMenuVisible =>
        Menu != null && Menu.gameObject.activeInHierarchy && _hideoutButton != null && _hideoutButton.gameObject.activeSelf;

    /// <summary>
    /// Clones the game's own HIDEOUT button so ours looks, sounds and animates exactly like the rest
    /// of the menu, then retargets it to open the Companions screen.
    /// </summary>
    internal static void InjectButton(MenuScreen menu)
    {
        Menu = menu;
        var template = HideoutButtonField?.GetValue(menu) as DefaultUIButton;
        if (template == null)
        {
            CompanionsPlugin.Log.LogWarning("Hideout button not found; use the hotkey to open Companions.");
            return;
        }

        _hideoutButton = template;
        CaptureFont(template);

        if (!CompanionsPlugin.ShowMenuButton.Value || CompanionButton != null)
        {
            return;
        }

        var clone = UnityEngine.Object.Instantiate(template.gameObject, template.transform.parent, false);
        clone.name = "CompanionsButton";
        clone.transform.SetSiblingIndex(template.transform.GetSiblingIndex() + 1);

        // Detach anything the template was wired to outside of itself (e.g. "open hideout").
        // Listeners pointing inside the clone (hover sounds, animations) are kept.
        // Members are accessed by reflection so this compiles against the stock (non-publicized) game assembly.
        var button = clone.GetComponent<DefaultUIButton>();
        if (OnClickField?.GetValue(button) is UnityEvent onClick)
        {
            Retarget(onClick, clone);
            onClick.AddListener(CompanionScreen.Open); // Open() is idempotent, so double wiring is harmless
        }

        foreach (var unityButton in clone.GetComponentsInChildren<Button>(true))
        {
            Retarget(unityButton.onClick, clone);
            unityButton.onClick.AddListener(CompanionScreen.Open);
        }

        SetLabel(button, "COMPANIONS");

        MakeRoom(menu, template, clone);
        clone.SetActive(true);
        CompanionButton = clone;
    }

    /// <summary>
    /// The menu buttons sit at fixed positions rather than in a layout group, so ours takes the slot
    /// under HIDEOUT and EXIT, which was in that slot, moves down by one. EXIT lives inside its own
    /// ExitButtonGroup whose layout re-centres the button, so it is the group that has to move.
    /// </summary>
    private static void MakeRoom(MenuScreen menu, DefaultUIButton template, GameObject clone)
    {
        var hideout = (RectTransform)template.transform;
        var grouped = hideout.parent.GetComponent<LayoutGroup>() != null;
        var trade = (TradeButtonField?.GetValue(menu) as DefaultUIButton)?.transform;
        var exit = (ExitButtonField?.GetValue(menu) as DefaultUIButton)?.transform;

        // One slot = the distance from TRADERS to HIDEOUT. If they aren't stacked the way we expect,
        // fall back to the button's own height plus a small gap.
        var height = hideout.rect.height * hideout.lossyScale.y;
        var step = trade != null ? hideout.position - trade.position : Vector3.zero;
        if (step.y > -height * 0.5f || Mathf.Abs(step.x) > Mathf.Abs(step.y))
        {
            step = new Vector3(0f, -(height + 8f * hideout.lossyScale.y), 0f);
        }

        var movedExit = false;
        if (!grouped)
        {
            clone.transform.position = hideout.position + step;

            // Only move EXIT if it really is the next button down, not something parked elsewhere
            if (exit != null)
            {
                var offset = exit.position - hideout.position;
                var slotsBelow = offset.y / step.y;
                if (slotsBelow > 0.5f && slotsBelow < 1.5f && Mathf.Abs(offset.x) < Mathf.Abs(step.y))
                {
                    var holder = exit;
                    while (holder.parent != null && holder.parent != hideout.parent)
                    {
                        holder = holder.parent;
                    }

                    if (holder.parent != null)
                    {
                        holder.position += step;
                        movedExit = true;
                    }
                }
            }
        }

        CompanionsPlugin.Log.LogInfo(
            $"Menu button: parent={hideout.parent.name} layoutGroup={grouped} hideout={hideout.position} step={step} " +
            $"trade={(trade != null ? trade.position.ToString() : "none")} exit={(exit != null ? exit.position.ToString() : "none")} movedExit={movedExit}");
    }

    internal static void SetLabel(DefaultUIButton button, string text)
    {
        var size = FontSizeField?.GetValue(button) is int fontSize ? fontSize : 0;
        if (SetRawTextMethod != null && size > 0)
        {
            SetRawTextMethod.Invoke(button, new object[] { text, size });
            return;
        }

        // Fallback: write the label directly
        var label = HeaderLabelField?.GetValue(button) as TextMeshProUGUI ?? button.GetComponentInChildren<TextMeshProUGUI>(true);
        if (label != null)
        {
            label.text = text;
        }
    }

    /// <summary>
    /// A copy of one of the game's buttons next to it (at <paramref name="index"/> among its siblings), with
    /// only our click on it: the copy's own serialized listeners that point outside it are switched off.
    /// </summary>
    internal static DefaultUIButton CloneButton(DefaultUIButton template, string name, int index, UnityAction click)
    {
        var clone = UnityEngine.Object.Instantiate(template.gameObject, template.transform.parent, false);
        clone.name = name;
        clone.transform.SetSiblingIndex(index);
        var button = clone.GetComponent<DefaultUIButton>();
        Retarget(button.OnClick, clone);
        button.OnClick.AddListener(click);
        foreach (var unityButton in clone.GetComponentsInChildren<Button>(true))
        {
            Retarget(unityButton.onClick, clone);
            unityButton.onClick.AddListener(click);
        }

        return button;
    }

    /// <summary>Disables serialized listeners whose target lives outside the cloned button.</summary>
    internal static void Retarget(UnityEventBase unityEvent, GameObject cloneRoot)
    {
        if (unityEvent == null)
        {
            return;
        }

        for (var i = 0; i < unityEvent.GetPersistentEventCount(); i++)
        {
            var target = unityEvent.GetPersistentTarget(i);
            var targetTransform = target is Component component ? component.transform
                : target is GameObject go ? go.transform
                : null;

            if (targetTransform == null || !targetTransform.IsChildOf(cloneRoot.transform))
            {
                unityEvent.SetPersistentListenerState(i, UnityEventCallState.Off);
            }
        }
    }

    private static void CaptureFont(DefaultUIButton template)
    {
        if (Theme.Font != null)
        {
            return;
        }

        var label = HeaderLabelField?.GetValue(template) as TextMeshProUGUI ?? template.GetComponentInChildren<TextMeshProUGUI>(true);
        Theme.Font = label != null ? label.font : null;

        Theme.EnsureFont();
    }

    /// <summary>
    /// Called every frame: shows our button only alongside the HIDEOUT button, and closes the screen
    /// if the menu turns into the in-raid escape menu underneath it.
    /// </summary>
    internal static void SyncWithMenu()
    {
        if (Menu == null || _hideoutButton == null)
        {
            return;
        }

        var mainMenu = _hideoutButton.gameObject.activeSelf;
        if (CompanionButton != null)
        {
            var show = mainMenu && CompanionsPlugin.ShowMenuButton.Value;
            if (CompanionButton.activeSelf != show)
            {
                CompanionButton.SetActive(show);
            }
        }

        if (!mainMenu && Menu.gameObject.activeInHierarchy && CompanionScreen.IsOpen)
        {
            CompanionScreen.Close(force: true);
        }
    }
}

public class MenuScreenAwakePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(MenuScreen), "Awake");

    [PatchPostfix]
    public static void Postfix(MenuScreen __instance)
    {
        try
        {
            MenuHooks.InjectButton(__instance);
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Couldn't add the Companions menu button: {ex}");
        }
    }
}

/// <summary>
/// While the Companions screen is open, swallow game hotkeys so typing a message doesn't also
/// trigger menu shortcuts behind it.
/// </summary>
public class InputBlockPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(AccessTools.TypeByName("EFT.InputSystem.InputNodeAbstract"), "TranslateInput");

    [PatchPrefix]
    public static void Prefix(object __instance, List<ECommand> commands, ref float[] axes)
    {
        if ((CompanionScreen.BlocksInput || RoadScreen.BlocksInput || SendHomeWindow.BlocksInput || ShareWindow.BlocksInput || OrderWindow.BlocksInput) && commands != null && IsInputTree(__instance))
        {
            commands.Clear();
        }
        else if (Raid.Talk.SwallowsInput && IsInputTree(__instance))
        {
            // Talking with her, the raid paused: the keys and the mouse answer her, nothing reaches the player
            commands?.Clear();
            if (axes != null)
            {
                System.Array.Clear(axes, 0, axes.Length);
            }
        }
        else if (Raid.CommandWheel.BlocksInput && IsInputTree(__instance))
        {
            // Rhea's order wheel: the mouse picks an order, so the camera stays still and the gun doesn't fire; the
            // player can still walk
            Raid.CommandWheel.Filter(commands, axes);
        }
    }

    /// <summary>Only act at the root of the input tree (InputTree), not on every child node.</summary>
    private static bool IsInputTree(object instance)
    {
        for (var type = instance?.GetType(); type != null; type = type.BaseType)
        {
            if (type.Name == "InputTree")
            {
                return true;
            }
        }

        return false;
    }
}
