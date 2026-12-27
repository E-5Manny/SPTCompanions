using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SPTCompanions.Client.UI;

/// <summary>A small dropdown of ours: a button with what is picked, and a list that opens above it.</summary>
internal class PickList
{
    private const float RowHeight = 32f;
    private const float MostHigh = 320f;

    private readonly RectTransform _root;
    private readonly Button _button;
    private readonly TextMeshProUGUI _label;
    private readonly RectTransform _list;
    private readonly RectTransform _rows;
    private readonly ScrollRect _scroll;
    private readonly List<Button> _choices = new List<Button>();

    private List<string> _names = new List<string>();
    private Action<int> _picked;
    private int _now;

    /// <summary>Made in <paramref name="parent"/>, with <paramref name="caption"/> over it; the caller places <see cref="Root"/>.</summary>
    public PickList(Transform parent, string caption)
    {
        _root = UIKit.Node(caption, parent);
        _button = UIKit.Button(_root, "", Toggle, height: RowHeight);
        UIKit.Stretch((RectTransform)_button.transform);
        _label = _button.GetComponentInChildren<TextMeshProUGUI>(true);
        Fit(_label);

        var over = UIKit.Text(_root, caption, 12f, Theme.TextDim, TextAlignmentOptions.BottomLeft, wrap: false).rectTransform;
        over.anchorMin = new Vector2(0f, 1f);
        over.anchorMax = Vector2.one;
        over.pivot = Vector2.zero;
        over.offsetMin = new Vector2(2f, 2f);
        over.offsetMax = new Vector2(0f, 18f);

        var back = UIKit.Box(_root, "List", Theme.Panel, raycast: true);
        UIKit.Border(back, Theme.Border);
        _list = back.rectTransform;
        _list.anchorMin = new Vector2(0f, 1f);
        _list.anchorMax = Vector2.one;
        _list.pivot = new Vector2(0.5f, 0f);
        _list.anchoredPosition = new Vector2(0f, 4f);
        _scroll = UIKit.Scroll(_list, out _rows);
        UIKit.Stretch((RectTransform)_scroll.transform, 2, 2, 2, 2);
        UIKit.VStack(_rows, 0);
        _list.gameObject.SetActive(false);
    }

    public RectTransform Root => _root;

    public bool Open => _list != null && _list.gameObject.activeSelf;

    /// <summary>What there is to pick, which one it is now, and what to do when another is picked.</summary>
    public void Show(List<string> names, int now, Action<int> picked)
    {
        Close();
        foreach (var old in _choices)
        {
            UnityEngine.Object.Destroy(old.gameObject);
        }

        _choices.Clear();
        _names = names;
        _picked = picked;
        for (var i = 0; i < names.Count; i++)
        {
            var index = i;
            var row = UIKit.Button(_rows, names[i], () => Pick(index), ButtonStyle.Ghost, height: RowHeight);
            Fit(row.GetComponentInChildren<TextMeshProUGUI>(true));
            _choices.Add(row);
        }

        _list.sizeDelta = new Vector2(0f, Mathf.Min(MostHigh, names.Count * RowHeight + 4f));
        _button.interactable = names.Count > 1;
        Mark(now);
    }

    public void Close()
    {
        if (_list != null)
        {
            _list.gameObject.SetActive(false);
        }
    }

    /// <summary>Called every frame while it is on screen: a click anywhere else closes the list.</summary>
    public void Tick()
    {
        if (!Open || !Input.GetMouseButtonDown(0))
        {
            return;
        }

        var canvas = _root.GetComponentInParent<Canvas>();
        var camera = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        if (!RectTransformUtility.RectangleContainsScreenPoint(_list, Input.mousePosition, camera)
            && !RectTransformUtility.RectangleContainsScreenPoint(_root, Input.mousePosition, camera))
        {
            Close();
        }
    }

    private void Toggle()
    {
        if (Open)
        {
            Close();
            return;
        }

        // Over whatever its neighbours draw
        _root.SetAsLastSibling();
        _list.gameObject.SetActive(true);
        _scroll.verticalNormalizedPosition = _names.Count < 2 ? 1f : 1f - (float)_now / (_names.Count - 1);
    }

    private void Pick(int index)
    {
        Close();
        if (index != _now)
        {
            Mark(index);
            _picked?.Invoke(index);
        }
    }

    private void Mark(int index)
    {
        _now = index;
        _label.text = index >= 0 && index < _names.Count ? _names[index] : "";
        for (var i = 0; i < _choices.Count; i++)
        {
            _choices[i].GetComponentInChildren<TextMeshProUGUI>(true).color = i == index ? Theme.AccentBright : Theme.Text;
        }
    }

    /// <summary>Names as they are written, cut with dots when there is no room for them.</summary>
    private static void Fit(TextMeshProUGUI label)
    {
        label.fontStyle = FontStyles.Normal;
        label.characterSpacing = 0f;
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.overflowMode = TextOverflowModes.Ellipsis;
        UIKit.Stretch(label.rectTransform, 10, 0, 10, 0);
    }
}
