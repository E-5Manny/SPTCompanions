using System;
using System.Linq;
using Il2CppInterop.Runtime;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Events;
using UnityEngine.UI;

namespace SPTCompanions.Client.UI;

public enum ButtonStyle
{
    Primary,
    Secondary,
    Ghost,
    Danger,
}

/// <summary>Small helpers for building uGUI from code with the Companions look.</summary>
public static class UIKit
{
    private const int UiLayer = 5;

    public static RectTransform Node(string name, Transform parent)
    {
        var go = NewObject(name);
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        return rt;
    }

    /// <summary>An empty UI object on the UI layer: a RectTransform instead of a plain Transform.</summary>
    public static GameObject NewObject(string name) => new GameObject(name, Il2CppType.Of<RectTransform>()) { layer = UiLayer };

    public static RectTransform Stretch(RectTransform rt, float left = 0, float top = 0, float right = 0, float bottom = 0)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = new Vector2(left, bottom);
        rt.offsetMax = new Vector2(-right, -top);
        return rt;
    }

    public static Image Box(Transform parent, string name, Color color, bool raycast = false)
    {
        var rt = Node(name, parent);
        var image = rt.gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = raycast;
        return image;
    }

    public static Outline Border(Graphic graphic, Color? color = null)
    {
        var outline = graphic.gameObject.AddComponent<Outline>();
        outline.effectColor = color ?? Theme.Border;
        outline.effectDistance = new Vector2(1f, -1f);
        outline.useGraphicAlpha = false;
        return outline;
    }

    public static TextMeshProUGUI Text(
        Transform parent,
        string text,
        float size,
        Color color,
        TextAlignmentOptions align = TextAlignmentOptions.TopLeft,
        FontStyles style = FontStyles.Normal,
        bool wrap = true)
    {
        var rt = Node("Text", parent);
        var tmp = rt.gameObject.AddComponent<TextMeshProUGUI>();
        if (Theme.Font != null)
        {
            tmp.font = Theme.Font;
        }

        tmp.text = text ?? "";
        tmp.fontSize = size;
        tmp.color = color;
        tmp.alignment = align;
        tmp.fontStyle = style;
        tmp.enableWordWrapping = wrap;
        tmp.overflowMode = wrap ? TextOverflowModes.Overflow : TextOverflowModes.Ellipsis;
        tmp.raycastTarget = false;
        tmp.richText = true;
        return tmp;
    }

    /// <summary>
    /// Sizes an element inside a layout group. Min and preferred sizes left at -1 come from the
    /// element's content. Flexible defaults to 0 on purpose: at -1, uGUI would ask the element's own
    /// layout group instead, and any group that stretches its children reports itself as flexible,
    /// so a "fixed" bar would grab a share of its parent's spare space.
    /// </summary>
    public static LayoutElement Layout(
        Component c,
        float minWidth = -1,
        float minHeight = -1,
        float preferredWidth = -1,
        float preferredHeight = -1,
        float flexibleWidth = 0,
        float flexibleHeight = 0)
    {
        var le = c.GetComponent<LayoutElement>() ?? c.gameObject.AddComponent<LayoutElement>();
        le.minWidth = minWidth;
        le.minHeight = minHeight;
        le.preferredWidth = preferredWidth;
        le.preferredHeight = preferredHeight;
        le.flexibleWidth = flexibleWidth;
        le.flexibleHeight = flexibleHeight;
        return le;
    }

    public static VerticalLayoutGroup VStack(
        Component c,
        float spacing = 0,
        RectOffset padding = null,
        bool controlWidth = true,
        bool controlHeight = true,
        bool expandWidth = true,
        bool expandHeight = false,
        TextAnchor align = TextAnchor.UpperLeft)
    {
        ContentSized(c);
        var g = c.gameObject.AddComponent<VerticalLayoutGroup>();
        g.spacing = spacing;
        g.padding = padding ?? new RectOffset();
        g.childControlWidth = controlWidth;
        g.childControlHeight = controlHeight;
        g.childForceExpandWidth = expandWidth;
        g.childForceExpandHeight = expandHeight;
        g.childAlignment = align;
        return g;
    }

    public static HorizontalLayoutGroup HStack(
        Component c,
        float spacing = 0,
        RectOffset padding = null,
        bool controlWidth = true,
        bool controlHeight = true,
        bool expandWidth = false,
        bool expandHeight = true,
        TextAnchor align = TextAnchor.MiddleLeft)
    {
        ContentSized(c);
        var g = c.gameObject.AddComponent<HorizontalLayoutGroup>();
        g.spacing = spacing;
        g.padding = padding ?? new RectOffset();
        g.childControlWidth = controlWidth;
        g.childControlHeight = controlHeight;
        g.childForceExpandWidth = expandWidth;
        g.childForceExpandHeight = expandHeight;
        g.childAlignment = align;
        return g;
    }

    /// <summary>A stack takes the size of its content unless <see cref="Layout"/> says otherwise.</summary>
    private static void ContentSized(Component c)
    {
        if (c.GetComponent<LayoutElement>() == null)
        {
            Layout(c);
        }
    }

    public static RectOffset Pad(int all) => new RectOffset(all, all, all, all);

    public static RectOffset Pad(int horizontal, int vertical) => new RectOffset(horizontal, horizontal, vertical, vertical);

    public static RectOffset Pad(int left, int right, int top, int bottom) => new RectOffset(left, right, top, bottom);

    /// <summary>A flexible empty element that pushes siblings apart in a layout group.</summary>
    public static RectTransform Spacer(Transform parent, float flexible = 1)
    {
        var rt = Node("Spacer", parent);
        Layout(rt, flexibleWidth: flexible, flexibleHeight: flexible);
        return rt;
    }

    public static Button Button(Transform parent, string label, Action onClick, ButtonStyle style = ButtonStyle.Secondary, float height = 40, float width = -1)
    {
        var bg = Box(parent, "Button", Color.white, raycast: true);
        var button = bg.gameObject.AddComponent<Button>();
        button.targetGraphic = bg;
        ApplyStyle(button, style);
        Layout(bg, minHeight: height, preferredHeight: height, preferredWidth: width, minWidth: width > 0 ? width : -1);

        var text = Text(bg.transform, label, Theme.FontS, LabelColor(style), TextAlignmentOptions.Center, FontStyles.UpperCase, wrap: false);
        text.name = "Label";
        text.characterSpacing = 4f;
        Stretch(text.rectTransform, 14, 0, 14, 0);

        if (width <= 0)
        {
            FitToLabel(button);
        }

        if (onClick != null)
        {
            button.onClick.AddListener(() => onClick());
        }

        return button;
    }

    /// <summary>Sizes a button to its label, and never lets a layout squeeze it below that.</summary>
    public static void FitToLabel(Button button)
    {
        var text = button.transform.Find("Label")?.GetComponent<TextMeshProUGUI>();
        if (text == null)
        {
            return;
        }

        // Text on a hidden object can't be measured yet; estimate so the label still fits
        var label = text.text ?? "";
        var width = text.gameObject.activeInHierarchy ? text.GetPreferredValues(label).x : 0f;
        if (width < 1f)
        {
            width = label.Length * text.fontSize * 0.72f;
        }

        var le = button.GetComponent<LayoutElement>();
        le.preferredWidth = Mathf.Ceil(width + 40);
        le.minWidth = le.preferredWidth;
    }

    public static void ApplyStyle(Button button, ButtonStyle style)
    {
        var (normal, hover, pressed) = style switch
        {
            ButtonStyle.Primary => (Theme.Accent, Theme.AccentBright, Theme.AccentDim),
            ButtonStyle.Danger => (Theme.DangerDim, Theme.Danger, Theme.DangerDim),
            ButtonStyle.Ghost => (new Color(0, 0, 0, 0), Theme.PanelHover, Theme.PanelRaised),
            _ => (Theme.PanelRaised, Theme.PanelHover, Theme.Divider),
        };

        var colors = button.colors;
        colors.normalColor = normal;
        colors.highlightedColor = hover;
        colors.selectedColor = normal;
        colors.pressedColor = pressed;
        colors.disabledColor = new Color(normal.r, normal.g, normal.b, normal.a * 0.35f);
        colors.colorMultiplier = 1f;
        colors.fadeDuration = 0.08f;
        button.colors = colors;

        var outline = button.GetComponent<Outline>();
        if (style == ButtonStyle.Secondary)
        {
            if (outline == null)
            {
                Border(button.targetGraphic);
            }
        }
        else if (outline != null)
        {
            UnityEngine.Object.Destroy(outline);
        }

        var label = button.transform.Find("Label")?.GetComponent<TextMeshProUGUI>();
        if (label != null)
        {
            label.color = LabelColor(style);
        }
    }

    private static Color LabelColor(ButtonStyle style) => style switch
    {
        ButtonStyle.Primary => Theme.TextOnAccent,
        ButtonStyle.Ghost => Theme.TextDim,
        _ => Theme.Text,
    };

    public static void SetLabel(Button button, string label)
    {
        var text = button.transform.Find("Label")?.GetComponent<TextMeshProUGUI>();
        if (text != null)
        {
            text.text = label;
        }
    }

    public static TMP_InputField Input(Transform parent, string placeholder, bool multiline, float height, int characterLimit = 0)
    {
        var root = Node("Input", parent);
        root.gameObject.SetActive(false); // configure fully before TMP_InputField.OnEnable runs

        var bg = root.gameObject.AddComponent<Image>();
        bg.color = Theme.InputBg;
        Border(bg);
        Layout(bg, minHeight: height, preferredHeight: height, flexibleWidth: 1);

        var viewport = Node("Viewport", root);
        Stretch(viewport, 12, multiline ? 10 : 4, 12, multiline ? 10 : 4);
        viewport.gameObject.AddComponent<RectMask2D>();

        var align = multiline ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.MidlineLeft;
        var text = Text(viewport, "", Theme.FontS, Theme.Text, align, wrap: multiline);
        text.richText = false;
        text.overflowMode = TextOverflowModes.Overflow;
        Stretch(text.rectTransform);

        var hint = Text(viewport, placeholder, Theme.FontS, Theme.TextFaint, align, FontStyles.Italic, wrap: true);
        Stretch(hint.rectTransform);

        var input = root.gameObject.AddComponent<TMP_InputField>();
        input.textViewport = viewport;
        input.textComponent = text;
        input.placeholder = hint;
        input.targetGraphic = bg;
        if (Theme.Font != null)
        {
            input.fontAsset = Theme.Font;
        }

        input.pointSize = Theme.FontS;
        input.lineType = multiline ? TMP_InputField.LineType.MultiLineNewline : TMP_InputField.LineType.SingleLine;
        input.characterLimit = characterLimit;
        input.richText = false;
        input.customCaretColor = true;
        input.caretColor = Theme.AccentBright;
        input.caretWidth = 2;
        input.selectionColor = new Color(Theme.Accent.r, Theme.Accent.g, Theme.Accent.b, 0.35f);
        input.scrollSensitivity = 24f;
        input.restoreOriginalTextOnEscape = false;

        var colors = input.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = new Color(1.15f, 1.15f, 1.15f);
        colors.selectedColor = Color.white;
        input.colors = colors;

        root.gameObject.SetActive(true);
        return input;
    }

    public static ScrollRect Scroll(Transform parent, out RectTransform content)
    {
        var root = Node("Scroll", parent);
        var scroll = root.gameObject.AddComponent<ScrollRect>();

        var viewport = Node("Viewport", root);
        Stretch(viewport, 0, 0, 12, 0);
        viewport.gameObject.AddComponent<RectMask2D>();
        var catcher = viewport.gameObject.AddComponent<Image>(); // makes empty space scrollable
        catcher.color = new Color(0, 0, 0, 0.001f);

        content = Node("Content", viewport);
        content.anchorMin = new Vector2(0, 1);
        content.anchorMax = new Vector2(1, 1);
        content.pivot = new Vector2(0.5f, 1);
        content.anchoredPosition = Vector2.zero;
        content.sizeDelta = Vector2.zero;
        var fitter = content.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;

        scroll.viewport = viewport;
        scroll.content = content;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 40f;
        scroll.inertia = true;
        scroll.decelerationRate = 0.12f;

        var barRt = Node("Scrollbar", root);
        barRt.anchorMin = new Vector2(1, 0);
        barRt.anchorMax = new Vector2(1, 1);
        barRt.pivot = new Vector2(1, 0.5f);
        barRt.sizeDelta = new Vector2(5, 0);
        barRt.anchoredPosition = Vector2.zero;
        var track = barRt.gameObject.AddComponent<Image>();
        track.color = Theme.Divider;
        var bar = barRt.gameObject.AddComponent<Scrollbar>();
        bar.direction = Scrollbar.Direction.BottomToTop;
        var sliding = Stretch(Node("Sliding", barRt));
        var handle = Stretch(Node("Handle", sliding));
        var handleImage = handle.gameObject.AddComponent<Image>();
        handleImage.color = Theme.AccentDim;
        bar.handleRect = handle;
        bar.targetGraphic = handleImage;

        scroll.verticalScrollbar = bar;
        scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
        return scroll;
    }

    /// <summary>Thin horizontal rule.</summary>
    public static Image Rule(Transform parent, Color? color = null, float thickness = 1)
    {
        var line = Box(parent, "Rule", color ?? Theme.Divider);
        Layout(line, minHeight: thickness, preferredHeight: thickness, flexibleWidth: 1);
        return line;
    }

    /// <summary>Small uppercase section label.</summary>
    public static TextMeshProUGUI Caption(Transform parent, string text, Color? color = null)
    {
        var t = Text(parent, text, Theme.FontXS, color ?? Theme.Accent, style: FontStyles.UpperCase, wrap: false);
        t.characterSpacing = 6f;
        return t;
    }

    public static void OnHover(GameObject go, Action enter, Action exit)
    {
        var hover = go.GetComponent<Hover>() ?? go.AddComponent<Hover>();
        hover.Entered += enter;
        hover.Left += exit;
    }

    public static void DestroyChildren(Transform t)
    {
        for (var i = t.childCount - 1; i >= 0; i--)
        {
            UnityEngine.Object.Destroy(t.GetChild(i).gameObject);
        }
    }
}

/// <summary>
/// Tells when the pointer is over something. An EventTrigger would do it too, but it also swallows
/// the mouse wheel, so a scroll view stops scrolling wherever one sits.
/// </summary>
public class Hover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    public Hover(IntPtr pointer) : base(pointer)
    {
    }

    public event Action Entered;
    public event Action Left;

    public void OnPointerEnter(PointerEventData eventData) => Entered?.Invoke();

    public void OnPointerExit(PointerEventData eventData) => Left?.Invoke();
}
