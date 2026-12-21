using SPTCompanions.Client.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SPTCompanions.Client.Raid;

/// <summary>
/// A small panel low in the middle of the screen while she treats the player: what she is doing, with what, a bar for
/// the med under way and what is next. Also the list of her injectors when the "stim me" key is pressed. Its own
/// overlay canvas, made the first time it is shown, kept across raids.
/// </summary>
internal static class HealPanel
{
    private static GameObject _host;
    private static RectTransform _root;
    private static TextMeshProUGUI _title;
    private static TextMeshProUGUI _line;
    private static TextMeshProUGUI _foot;
    private static RectTransform _barBack;
    private static RectTransform _barFill;
    private static bool _shown;

    internal static void Show(string title, string line, float progress, string foot)
    {
        try
        {
            if (_host == null)
            {
                Build();
            }

            _title.text = title;
            _line.text = line ?? "";
            _foot.text = foot ?? "";
            _foot.gameObject.SetActive(!string.IsNullOrEmpty(foot));
            var bar = progress >= 0f;
            _barBack.gameObject.SetActive(bar);
            if (bar)
            {
                _barFill.anchorMax = new Vector2(Mathf.Clamp01(progress), 1f);
            }

            if (!_shown)
            {
                _root.gameObject.SetActive(true);
                _shown = true;
            }
        }
        catch (System.Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"Rhea in raid: the healing panel threw: {ex.Message}");
            CompanionsPlugin.RaidHealPanel.Value = false;
        }
    }

    internal static void Hide()
    {
        if (_shown && _root != null)
        {
            _root.gameObject.SetActive(false);
        }

        _shown = false;
    }

    private static void Build()
    {
        Theme.EnsureFont();
        _host = new GameObject("CompanionsHealPanel");
        Object.DontDestroyOnLoad(_host);

        var canvasRt = UIKit.Node("Canvas", _host.transform);
        var canvas = canvasRt.gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 480;
        var scaler = canvasRt.gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 1f;

        // Low in the middle, above the game's own hint line
        var panel = UIKit.Box(canvasRt, "Panel", Theme.Panel);
        UIKit.Border(panel, Theme.AccentDim);
        _root = panel.rectTransform;
        _root.anchorMin = new Vector2(0.5f, 0f);
        _root.anchorMax = new Vector2(0.5f, 0f);
        _root.pivot = new Vector2(0.5f, 0f);
        _root.anchoredPosition = new Vector2(0f, 190f);
        _root.sizeDelta = new Vector2(460f, 0f);
        var fitter = _root.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        var stack = UIKit.VStack(_root, 6, UIKit.Pad(16, 16, 12, 12));
        stack.childControlWidth = true;
        stack.childForceExpandWidth = true;

        _title = UIKit.Text(_root, "", 15f, Theme.AccentBright, TextAlignmentOptions.Left, FontStyles.Bold);
        _title.characterSpacing = 4f;
        _line = UIKit.Text(_root, "", 17f, Theme.Text, TextAlignmentOptions.Left);

        _barBack = UIKit.Box(_root, "Bar", Theme.PanelRaised).rectTransform;
        UIKit.Layout(_barBack, minHeight: 6f, preferredHeight: 6f, flexibleWidth: 1f);
        var fill = UIKit.Box(_barBack, "Fill", Theme.Accent);
        _barFill = fill.rectTransform;
        _barFill.anchorMin = Vector2.zero;
        _barFill.anchorMax = new Vector2(0f, 1f);
        _barFill.offsetMin = Vector2.zero;
        _barFill.offsetMax = Vector2.zero;

        _foot = UIKit.Text(_root, "", 13f, Theme.TextDim, TextAlignmentOptions.Left);
        _root.gameObject.SetActive(false);
        _shown = false;
    }
}
