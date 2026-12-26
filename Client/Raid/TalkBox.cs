using System.Collections.Generic;
using SPTCompanions.Client.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SPTCompanions.Client.Raid;

/// <summary>
/// The dialogue box of <see cref="Talk"/>: her line, a paragraph at a time, and under the last one the replies, the
/// picked one lit up with a bar beside it. Also the small "she has something to say" prompt. Its own overlay canvas, kept across raids.
/// </summary>
internal static class TalkBox
{
    private const int Rows = 6;

    private static GameObject _host;
    private static RectTransform _box;
    private static TextMeshProUGUI _name;
    private static TextMeshProUGUI _line;
    private static Image _rule;
    private static readonly Image[] Row = new Image[Rows];
    private static readonly Image[] Bar = new Image[Rows];
    private static readonly TextMeshProUGUI[] RowText = new TextMeshProUGUI[Rows];
    private static TextMeshProUGUI _hint;

    // Her actions and the player's: dimmer than speech, but read over a raid
    private static readonly Color Actions = Theme.Hex(0xB3AE9C);
    private static RectTransform _prompt;
    private static TextMeshProUGUI _promptText;
    private static string _promptShown;

    internal static void Show(string name, string line, List<string> replies, int picked)
    {
        Build();
        _name.text = name.ToUpperInvariant();
        _line.text = ChatView.Format(line ?? "", Actions);
        _line.gameObject.SetActive(!string.IsNullOrEmpty(line));
        var count = replies?.Count ?? 0;
        _rule.gameObject.SetActive(count > 0 && !string.IsNullOrEmpty(line));
        for (var i = 0; i < Rows; i++)
        {
            Row[i].gameObject.SetActive(i < count);
            if (i < count)
            {
                RowText[i].text = ChatView.Format(replies[i], Actions);
            }
        }

        _hint.text = count > 0
            ? $"{Key("W")} {Key("S")} or arrows  Choose      {Key("SPACE")}  Say it      {Key("ESC")}  Step away"
            : $"{Key("SPACE")} or {Key("ENTER")}  Continue      {Key("ESC")}  Step away";
        _box.gameObject.SetActive(true);
        Pick(count > 0 ? picked : -1);
        LayoutRebuilder.ForceRebuildLayoutImmediate(_box);
    }

    private static string Key(string name) => $"<b><color=#{Theme.ToHex(Theme.AccentBright)}>[{name}]</color></b>";

    internal static void Pick(int picked)
    {
        for (var i = 0; i < Rows; i++)
        {
            var on = i == picked;
            Row[i].color = on ? new Color(Theme.Accent.r, Theme.Accent.g, Theme.Accent.b, 0.28f) : Color.clear;
            Bar[i].color = on ? Theme.AccentBright : Color.clear;
            RowText[i].color = on ? Color.white : Theme.Text;
        }
    }

    internal static void Hide()
    {
        if (_box != null)
        {
            _box.gameObject.SetActive(false);
        }
    }

    /// <summary>The prompt at a spot. <paramref name="waiting"/>: it can't start yet, so it is drawn dim.</summary>
    internal static void ShowPrompt(string text, string key, bool waiting = false)
    {
        Build();
        _promptText.color = waiting ? Theme.TextDim : Theme.Text;
        var shown = key == null ? text : $"{text}   <color=#{Theme.ToHex(Theme.AccentBright)}>[{key}]</color>";
        if (_promptShown == shown)
        {
            return;
        }

        _promptShown = shown;
        _promptText.text = shown;
        _prompt.gameObject.SetActive(true);
    }

    internal static void HidePrompt()
    {
        if (_promptShown != null)
        {
            _promptShown = null;
            _prompt.gameObject.SetActive(false);
        }
    }

    private static void Build()
    {
        if (_host != null)
        {
            return;
        }

        Theme.EnsureFont();
        _host = new GameObject("CompanionsTalkBox");
        Object.DontDestroyOnLoad(_host);

        var canvasRt = UIKit.Node("Canvas", _host.transform);
        var canvas = canvasRt.gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 486;
        var scaler = canvasRt.gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 1f;

        var box = Panel(canvasRt, "Talk", 1140f, 70f, new RectOffset(30, 30, 20, 16), 10f, out _box);
        box.color = new Color(0.03f, 0.03f, 0.03f, 0.82f);
        box.GetComponent<Outline>().effectColor = Theme.Accent;
        box.GetComponent<Outline>().effectDistance = new Vector2(2f, -2f);

        _name = UIKit.Text(_box, "", 16f, Theme.Accent, TextAlignmentOptions.Left, FontStyles.Bold);
        _name.characterSpacing = 5f;
        _line = UIKit.Text(_box, "", 25f, Theme.Text, TextAlignmentOptions.TopLeft);
        _rule = UIKit.Rule(_box, Theme.AccentDim);
        for (var i = 0; i < Rows; i++)
        {
            var row = UIKit.Box(_box, $"Reply{i}", Color.clear);
            var bar = UIKit.Box(row.transform, "Bar", Color.clear);
            bar.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            bar.rectTransform.anchorMin = Vector2.zero;
            bar.rectTransform.anchorMax = new Vector2(0f, 1f);
            bar.rectTransform.pivot = new Vector2(0f, 0.5f);
            bar.rectTransform.sizeDelta = new Vector2(5f, 0f);
            bar.rectTransform.anchoredPosition = Vector2.zero;
            Bar[i] = bar;
            var stack = row.gameObject.AddComponent<VerticalLayoutGroup>();
            stack.padding = new RectOffset(20, 16, 8, 8);
            stack.childControlWidth = true;
            stack.childControlHeight = true;
            stack.childForceExpandWidth = true;
            stack.childForceExpandHeight = false;
            Row[i] = row;
            RowText[i] = UIKit.Text(row.rectTransform, "", 23f, Theme.Text, TextAlignmentOptions.TopLeft);
        }

        _hint = UIKit.Text(_box, "", 19f, Theme.Text, TextAlignmentOptions.Right);
        _box.gameObject.SetActive(false);

        Panel(canvasRt, "Prompt", 460f, 190f, new RectOffset(16, 16, 12, 12), 0f, out _prompt);
        _promptText = UIKit.Text(_prompt, "", 18f, Theme.Text, TextAlignmentOptions.Center);
        _prompt.gameObject.SetActive(false);
    }

    /// <summary>A panel low in the middle of the screen, as high as what is in it.</summary>
    private static Image Panel(RectTransform canvas, string name, float width, float up, RectOffset padding, float spacing, out RectTransform rt)
    {
        var panel = UIKit.Box(canvas, name, Theme.Panel);
        UIKit.Border(panel, Theme.AccentDim);
        rt = panel.rectTransform;
        rt.anchorMin = new Vector2(0.5f, 0f);
        rt.anchorMax = new Vector2(0.5f, 0f);
        rt.pivot = new Vector2(0.5f, 0f);
        rt.anchoredPosition = new Vector2(0f, up);
        rt.sizeDelta = new Vector2(width, 0f);
        var stack = rt.gameObject.AddComponent<VerticalLayoutGroup>();
        stack.padding = padding;
        stack.spacing = spacing;
        stack.childControlWidth = true;
        stack.childControlHeight = true;
        stack.childForceExpandWidth = true;
        stack.childForceExpandHeight = false;
        var fitter = rt.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        return panel;
    }
}
