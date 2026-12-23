using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using EFT.UI;
using HarmonyLib;
using SPT.Reflection.Patching;
using SPTCompanions.Client.UI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SPTCompanions.Client.Patches;

/// <summary>
/// Adds a COMPANIONS tab to the bottom taskbar, right after HIDEOUT.
///
/// The taskbar's row ("Tabs") is a horizontal layout group, and each tab is a wrapper object
/// (tooltip + dimming) around an AnimatedToggle with an Icon and a Text. We copy the HIDEOUT wrapper,
/// so ours matches the others, and the row lays it out by itself.
/// </summary>
public static class TaskBarHooks
{
    private static readonly FieldInfo ToggleButtonsField = AccessTools.Field(typeof(MenuTaskBar), "_toggleButtons");

    private static GameObject _tab;
    private static CanvasGroup _tabGroup;
    private static GameObject _hideoutTab;
    private static CanvasGroup _hideoutGroup;
    private static Sprite _icon;

    /// <summary>The game's taskbar, once it has woken up (travel locks its buttons).</summary>
    internal static MenuTaskBar TaskBar;

    internal static void InjectTab(MenuTaskBar taskBar)
    {
        TaskBar = taskBar;
        if (_tab != null)
        {
            return;
        }

        var toggles = ToggleButtonsField?.GetValue(taskBar) as Dictionary<EMenuType, AnimatedToggle>;
        if (toggles == null || !toggles.TryGetValue(EMenuType.Hideout, out var hideoutToggle) || hideoutToggle == null)
        {
            CompanionsPlugin.Log.LogWarning("Taskbar hideout tab not found; no Companions tab added.");
            return;
        }

        var template = hideoutToggle.transform.parent;

        // Kept even when our own tab is turned off: HIDEOUT also tells where the menus can be used
        _hideoutTab = template.gameObject;
        _hideoutGroup = template.GetComponent<CanvasGroup>();
        if (!CompanionsPlugin.ShowTaskBarButton.Value)
        {
            return;
        }

        var made = CloneTab(template.parent, template.GetSiblingIndex() + 1, "Companions", "COMPANIONS", _icon ??= BuildIcon(), CompanionScreen.Open);
        if (made == null)
        {
            CompanionsPlugin.Log.LogWarning("Taskbar tab has an unexpected structure; no Companions tab added.");
            return;
        }

        _tab = made.Value.Tab;
        _tabGroup = _tab.GetComponent<CanvasGroup>();
        CompanionsPlugin.Log.LogInfo($"Taskbar tab added after '{template.name}' in '{template.parent.name}'.");
    }

    /// <summary>
    /// Called every frame: our tab is shown, dimmed and disabled exactly when HIDEOUT is, which is how
    /// the game marks things that aren't available (in raid, while matching, ...).
    /// </summary>
    internal static void Sync()
    {
        if (_tab == null || _hideoutTab == null)
        {
            return;
        }

        var show = CompanionsPlugin.ShowTaskBarButton.Value && _hideoutTab.activeSelf;
        if (_tab.activeSelf != show)
        {
            _tab.SetActive(show);
        }

        if (show && _tabGroup != null && _hideoutGroup != null)
        {
            // Away from home HIDEOUT is locked, but with the radio our tab opens her chat on the net
            var radio = Travel.RadioOpen || Travel.Together;
            _tabGroup.alpha = radio ? 1f : _hideoutGroup.alpha;
            _tabGroup.interactable = radio || _hideoutGroup.interactable;
            _tabGroup.blocksRaycasts = radio || _hideoutGroup.blocksRaycasts;
        }
    }

    /// <summary>False when the taskbar was never found, so nothing below can be answered from it.</summary>
    internal static bool Found => _hideoutTab != null;

    /// <summary>
    /// True while the out-of-raid menus can be used: the taskbar is on screen and HIDEOUT isn't
    /// disabled. The same rule that decides whether our tab can be clicked.
    /// </summary>
    internal static bool MenusAvailable =>
        _hideoutTab != null && _hideoutTab.activeInHierarchy && (_hideoutGroup == null || _hideoutGroup.interactable);

    /// <summary>True while the taskbar is on screen, whether or not HIDEOUT is enabled (travel disables it away from home).</summary>
    internal static bool Visible => _hideoutTab != null && _hideoutTab.activeInHierarchy;

    /// <summary>Our tab while it is on screen, for things that point at it.</summary>
    internal static RectTransform VisibleTab => _tab != null && _tab.activeInHierarchy ? _tab.transform as RectTransform : null;

    /// <summary>The HIDEOUT tab while it is on screen: where the taskbar is, when our own tab is turned off.</summary>
    internal static RectTransform VisibleHideoutTab =>
        _hideoutTab != null && _hideoutTab.activeInHierarchy ? _hideoutTab.transform as RectTransform : null;

    /// <summary>
    /// A copy of the HIDEOUT tab with our label, icon and click, put into <paramref name="parent"/> at
    /// <paramref name="index"/> (-1: last). It looks and reacts like the game's own tabs. Null when HIDEOUT
    /// isn't known yet or isn't built as expected.
    /// </summary>
    internal static (GameObject Tab, TextMeshProUGUI Label)? CloneTab(Transform parent, int index, string name, string label, Sprite icon, Action click)
    {
        if (_hideoutTab == null)
        {
            return null;
        }

        // Copy it into an inactive holder first, so nothing in the copy wakes up while it still is a
        // hideout tab (a live toggle would join the taskbar's toggle group and could switch screens).
        var holder = new GameObject(name + "TabHolder");
        holder.SetActive(false);
        var tab = UnityEngine.Object.Instantiate(_hideoutTab, holder.transform, false);
        tab.name = name;

        var toggle = tab.GetComponentInChildren<AnimatedToggle>(true);
        if (toggle == null)
        {
            UnityEngine.Object.Destroy(holder);
            return null;
        }

        // Drop what belongs to the hideout: its craft counters, its tooltip and its localized label
        foreach (var child in tab.transform.Cast<Transform>().Where(c => c != toggle.transform).ToList())
        {
            UnityEngine.Object.DestroyImmediate(child.gameObject);
        }

        foreach (var tooltip in tab.GetComponentsInChildren<HoverTooltipArea>(true))
        {
            UnityEngine.Object.DestroyImmediate(tooltip);
        }

        foreach (var localized in tab.GetComponentsInChildren<LocalizedText>(true))
        {
            UnityEngine.Object.DestroyImmediate(localized);
        }

        // Swap the toggle for a plain button that keeps the same hover/press look
        var buttonObject = toggle.gameObject;
        var offTrigger = toggle.OffTrigger;
        var graphic = toggle.targetGraphic;
        var transition = toggle.transition;
        var triggers = toggle.animationTriggers;
        var colors = toggle.colors;
        var sprites = toggle.spriteState;
        UnityEngine.Object.DestroyImmediate(toggle);

        var button = buttonObject.AddComponent<Button>();
        button.targetGraphic = graphic;
        button.transition = transition;
        button.animationTriggers = triggers;
        button.colors = colors;
        button.spriteState = sprites;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(() =>
        {
            // Don't leave the tab looking pressed after the screen closes
            EventSystem.current?.SetSelectedGameObject(null);
            click();
        });

        var text = buttonObject.GetComponentInChildren<TextMeshProUGUI>(true);
        if (text != null)
        {
            text.text = label;
        }

        var image = buttonObject.transform.Find("Icon")?.GetComponent<Image>();
        if (image != null)
        {
            image.sprite = icon;
            image.preserveAspect = true;
        }

        // In case the hideout tab's width was pinned to its own label
        var size = buttonObject.GetComponent<LayoutElement>();
        if (size != null)
        {
            size.minWidth = -1;
            size.preferredWidth = -1;
        }

        // HIDEOUT may have been dimmed (away from home) when it was copied
        if (tab.GetComponent<CanvasGroup>() is { } group)
        {
            group.alpha = 1f;
            group.interactable = true;
            group.blocksRaycasts = true;
        }

        tab.transform.SetParent(parent, false);
        if (index >= 0)
        {
            tab.transform.SetSiblingIndex(index);
        }

        tab.SetActive(true);
        UnityEngine.Object.Destroy(holder);

        // Without a toggle nothing tells the animator to start in the unselected look
        var animator = buttonObject.GetComponent<Animator>();
        if (animator != null && animator.isActiveAndEnabled && animator.runtimeAnimatorController != null && !string.IsNullOrEmpty(offTrigger))
        {
            animator.SetTrigger(offTrigger);
        }

        return (tab, text);
    }

    /// <summary>An arrow pointing right, for SET OUT.</summary>
    internal static Sprite SetOutIcon => _setOutIcon ??= Glyph("SetOutTabIcon", (x, y) =>
    {
        var shaft = Mathf.Clamp01(Mathf.Min(Mathf.Min(x - 8f, 27f - x), Mathf.Min(y - 20.5f, 27.5f - y)) + 0.5f);
        var head = Mathf.Clamp01(Mathf.Min(x - 25f, ((41f - x) * 13f / 16f - Mathf.Abs(y - 24f)) * 0.78f) + 0.5f);
        return Mathf.Max(shaft, head);
    });

    /// <summary>A crate with a strap, for ORDER.</summary>
    internal static Sprite OrderIcon => _orderIcon ??= Glyph("OrderTabIcon", (x, y) =>
    {
        var outer = Mathf.Clamp01(Mathf.Min(Mathf.Min(x - 9f, 39f - x), Mathf.Min(y - 10f, 38f - y)) + 0.5f);
        var inner = Mathf.Clamp01(Mathf.Min(Mathf.Min(x - 12.5f, 35.5f - x), Mathf.Min(y - 13.5f, 34.5f - y)) + 0.5f);
        var strap = Mathf.Clamp01(1.75f - Mathf.Abs(y - 24f) + 0.5f) * outer;
        var lid = Mathf.Clamp01(1.75f - Mathf.Abs(x - 24f) + 0.5f) * (y > 24f ? outer : 0f);
        return Mathf.Max(outer * (1f - inner), Mathf.Max(strap, lid));
    });

    /// <summary>A tent with its door open, for CAMP.</summary>
    internal static Sprite CampIcon => _campIcon ??= Glyph("CampTabIcon", (x, y) =>
    {
        var tent = Mathf.Clamp01(Mathf.Min(y - 11f, ((37f - y) * 0.62f - Mathf.Abs(x - 24f)) * 0.85f) + 0.5f);
        var door = Mathf.Clamp01(Mathf.Min(y - 10f, ((23f - y) * 0.4f - Mathf.Abs(x - 24f)) * 0.93f) + 0.5f);
        return tent * (1f - door);
    });

    private static Sprite _campIcon;
    private static Sprite _setOutIcon;
    private static Sprite _orderIcon;

    /// <summary>A white 48 px glyph from a coverage function (0 to 1 per pixel centre), tinted by the tab like the other icons.</summary>
    internal static Sprite Glyph(string name, Func<float, float, float> coverage)
    {
        const int size = 48;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = name,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave,
        };

        var pixels = new Color32[size * size];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(coverage(x + 0.5f, y + 0.5f)) * 255f));
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 200f);
    }

    /// <summary>A small white "person" glyph (head and shoulders), tinted by the tab like the other icons.</summary>
    private static Sprite BuildIcon()
    {
        const int size = 48;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "CompanionsTabIcon",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave,
        };

        var pixels = new Color32[size * size];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var px = x + 0.5f;
                var py = y + 0.5f;

                // Head: a circle. Shoulders: the top half of an ellipse resting near the bottom edge.
                var head = Mathf.Clamp01(9f - Vector2.Distance(new Vector2(px, py), new Vector2(24f, 33.5f)));
                var dx = (px - 24f) / 18f;
                var dy = (py - 4f) / 15f;
                var shoulders = py >= 4f ? Mathf.Clamp01((1f - Mathf.Sqrt(dx * dx + dy * dy)) * 15f) : 0f;

                var alpha = (byte)Mathf.RoundToInt(Mathf.Max(head, shoulders) * 255f);
                pixels[y * size + x] = new Color32(255, 255, 255, alpha);
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        // The tab's layout takes the icon's size from the sprite: 48 px at 200 px/unit = 24 units, like its neighbours
        return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 200f);
    }
}

public class MenuTaskBarAwakePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(MenuTaskBar), "Awake");

    [PatchPostfix]
    public static void Postfix(MenuTaskBar __instance)
    {
        try
        {
            TaskBarHooks.InjectTab(__instance);
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Couldn't add the Companions taskbar tab: {ex}");
        }
    }
}
