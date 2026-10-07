using System;
using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SPTCompanions.Client.UI;

/// <summary>Centered dialog over a dimmed backdrop. One at a time.</summary>
public class Modal
{
    private GameObject _root;
    private TextMeshProUGUI _title;
    private TextMeshProUGUI _body;
    private RectTransform _extra;
    private RectTransform _buttons;
    private LayoutElement _panelSize;

    public bool IsOpen => _root != null && _root.activeSelf;

    public void Build(Transform canvas)
    {
        var dim = UIKit.Box(canvas, "Modal", new Color(0, 0, 0, 0.72f), raycast: true);
        UIKit.Stretch(dim.rectTransform);
        _root = dim.gameObject;

        // Centered panel whose size follows its content
        var panel = UIKit.Box(dim.transform, "Panel", Theme.Panel, raycast: true);
        var panelRt = panel.rectTransform;
        panelRt.anchorMin = panelRt.anchorMax = new Vector2(0.5f, 0.5f);
        panelRt.pivot = new Vector2(0.5f, 0.5f);
        panelRt.anchoredPosition = Vector2.zero;
        UIKit.Border(panel, Theme.AccentDim);
        UIKit.VStack(panel, 16, UIKit.Pad(32, 32, 28, 28));
        var fitter = panel.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        _panelSize = UIKit.Layout(panel, preferredWidth: 600);

        _title = UIKit.Text(panel.transform, "", Theme.FontL, Theme.AccentBright, style: FontStyles.UpperCase);
        _title.characterSpacing = 3f;
        _body = UIKit.Text(panel.transform, "", Theme.FontS, Theme.Text);
        _body.lineSpacing = 8f;

        _extra = UIKit.Node("Extra", panel.transform);
        UIKit.VStack(_extra, 10);

        _buttons = UIKit.Node("Buttons", panel.transform);
        UIKit.HStack(_buttons, 10, UIKit.Pad(0, 0, 8, 0), expandHeight: false, align: TextAnchor.MiddleRight);

        _root.SetActive(false);
    }

    /// <summary>Opens the dialog and returns an empty container for custom content.</summary>
    public RectTransform Show(string title, string body, float width, params (string Label, ButtonStyle Style, Action Action)[] actions)
    {
        _title.text = title ?? "";
        _body.text = body ?? "";
        _body.gameObject.SetActive(!string.IsNullOrEmpty(body));
        _panelSize.preferredWidth = width;

        // Show first: buttons size themselves to their labels, and text can't be measured while hidden
        _root.transform.SetAsLastSibling();
        _root.SetActive(true);

        UIKit.DestroyChildren(_extra);
        UIKit.DestroyChildren(_buttons);
        foreach (var (label, style, action) in actions)
        {
            UIKit.Button(_buttons, label, () =>
            {
                Hide();
                action?.Invoke();
            }, style, height: 42);
        }

        return _extra;
    }

    public void Hide()
    {
        if (_root != null)
        {
            _root.SetActive(false);
        }

        OnHidden?.Invoke();
        OnHidden = null;
    }

    /// <summary>One-shot callback when the dialog closes (by any button or Escape).</summary>
    public Action OnHidden;
}

/// <summary>Small transient message at the bottom of the screen.</summary>
public class Toast
{
    private GameObject _root;
    private CanvasGroup _group;
    private Image _background;
    private TextMeshProUGUI _text;
    private Coroutine _routine;
    private MonoBehaviour _host;

    public void Build(Transform canvas, MonoBehaviour host)
    {
        _host = host;
        var anchor = UIKit.Node("Toast", canvas);
        anchor.anchorMin = new Vector2(0.5f, 0);
        anchor.anchorMax = new Vector2(0.5f, 0);
        anchor.pivot = new Vector2(0.5f, 0);
        anchor.anchoredPosition = new Vector2(0, 70);
        _root = anchor.gameObject;
        _group = _root.AddComponent<CanvasGroup>();
        _group.blocksRaycasts = false;

        _background = _root.AddComponent<Image>();
        _background.raycastTarget = false;
        UIKit.HStack(anchor, 0, UIKit.Pad(22, 12), expandHeight: false);
        var fitter = _root.AddComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        _text = UIKit.Text(anchor, "", Theme.FontS, Theme.Text, TextAlignmentOptions.Center, wrap: false);
        _root.SetActive(false);
    }

    public void Show(string message, bool error = false)
    {
        _text.text = message;
        _text.color = error ? Color.white : Theme.Text;
        _background.color = error ? Theme.Danger : Theme.PanelRaised;
        _root.transform.SetAsLastSibling();
        _root.SetActive(true);
        if (_routine != null)
        {
            _host.StopCoroutine(_routine);
        }

        _routine = _host.StartCoroutine(Run(error ? 6f : 3.5f));
    }

    private IEnumerator Run(float seconds)
    {
        _group.alpha = 1f;
        yield return new WaitForSecondsRealtime(seconds);
        for (var t = 0f; t < 0.35f; t += Time.unscaledDeltaTime)
        {
            _group.alpha = 1f - t / 0.35f;
            yield return null;
        }

        _root.SetActive(false);
        _routine = null;
    }
}
