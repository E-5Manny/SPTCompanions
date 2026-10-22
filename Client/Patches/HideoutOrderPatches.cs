using System;
using System.Linq;
using System.Reflection;
using System.Text;
using EFT.Hideout;
using EFT.UI;
using HarmonyLib;
using SPT.Reflection.Patching;
using SPTCompanions.Client.UI;
using UnityEngine;
using UnityEngine.UI;

namespace SPTCompanions.Client.Patches;

/// <summary>
/// Travel: the Intelligence center's window in the hideout gets an ORDER FROM TRADERS button (a road perk:
/// orders from traders away, see <see cref="OrderWindow"/>), a copy of the window's own action button next
/// to it. Shown only on that area, built, at home with orders open. The window comes from a prefab that
/// isn't in the level files, so the first time the button is made its surroundings are written to
/// BepInEx/LogOutput.log ("Hideout orders: ..."), the first thing to read if it shows up in the wrong place.
/// </summary>
public static class HideoutOrders
{
    private const int IntelligenceCenter = 11;

    private static readonly FieldInfo DataField = AccessTools.Field(typeof(AreaScreenSubstrate), "_dataToShow");
    private static readonly FieldInfo ActionField = AccessTools.Field(typeof(AreaScreenSubstrate), "_actionButton");

    private static DefaultUIButton _button;

    internal static void Shown(AreaScreenSubstrate screen)
    {
        var data = DataField?.GetValue(screen) as AreaData;
        var show = data != null && (int)data.Template.Type == IntelligenceCenter && data.CurrentLevel >= 1
                   && Travel.State is { Enabled: true, Home: true, Orders: true };
        if (_button == null || _button.transform.parent == null)
        {
            if (!show || ActionField?.GetValue(screen) is not DefaultUIButton action)
            {
                return;
            }

            _button = MenuHooks.CloneButton(action, "RheaOrderButton", action.transform.GetSiblingIndex() + 1, Click);
            MenuHooks.SetLabel(_button, "ORDER FROM TRADERS");
            _button.Interactable = true;
            Describe(action);
        }

        _button.gameObject.SetActive(show);
        if (show)
        {
            _button.Interactable = true;
        }
    }

    private static void Click()
    {
        if (Travel.State is { Home: true, Orders: true })
        {
            OrderWindow.Open();
        }
    }

    /// <summary>The action button's parents and their layout, once, for when the copy lands in the wrong place.</summary>
    private static void Describe(DefaultUIButton action)
    {
        var text = new StringBuilder("Hideout orders: the button is a copy of the area's action button. Its parents:");
        for (var t = action.transform; t != null && t.GetComponent<AreaScreenSubstrate>() == null; t = t.parent)
        {
            var rect = t as RectTransform;
            var layout = t.GetComponent<LayoutGroup>()?.GetType().Name ?? "-";
            var group = t.GetComponent<CanvasGroup>();
            text.Append($"\n  {t.name} active={t.gameObject.activeSelf} layout={layout} size={rect?.rect.size} pos={rect?.anchoredPosition}"
                        + (group != null ? $" alpha={group.alpha}" : "")
                        + $" children=[{string.Join(", ", t.Cast<Transform>().Select(c => c.name))}]");
        }

        CompanionsPlugin.Log.LogInfo(text.ToString());
    }
}

/// <summary>After the game shows an area's window: our order button follows the area shown.</summary>
public class HideoutAreaShownPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(AreaScreenSubstrate), nameof(AreaScreenSubstrate.SelectArea));

    [PatchPostfix]
    public static void Postfix(AreaScreenSubstrate __instance)
    {
        try
        {
            HideoutOrders.Shown(__instance);
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Hideout orders: {ex}");
        }
    }
}
