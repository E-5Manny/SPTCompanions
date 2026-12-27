using System;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SPTCompanions.Client.Net;
using SPTCompanions.Client.Patches;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SPTCompanions.Client.UI;

/// <summary>
/// A chat bubble over the game's menus while a story character has something for the player: a
/// scripted scene, or the report of a loot run. Clicking it opens their conversation, or their Loot
/// Runs page. It points at the COMPANIONS taskbar tab, or sits in the bottom right corner when that
/// tab is turned off.
///
/// The server is only asked when something may have changed: on coming back to the menus, on closing
/// the Companions screen, a moment after a click (handing in a task is one), and otherwise twice a
/// minute. SPT logs every request, so asking on a short timer would fill its console.
/// </summary>
public static class AttentionBubble
{
    private const float ClickDelay = 1f;
    private const float MinGap = 5f;
    private const float Heartbeat = 30f;
    private const float RetryAfterError = 300f;

    // Menus swapping screens can hide the taskbar for a moment; that isn't worth a request
    private const float AwayLimit = 2f;

    private static readonly Il2CppStructArray<Vector3> Corners = new Il2CppStructArray<Vector3>(4);

    private static CompanionSummary _from;
    private static string _kind;
    private static string _key;
    private static string _dismissedKey;

    private static bool _wasUsable;
    private static bool _stale = true;
    private static bool _urgent;
    private static bool _checking;
    private static bool _broken;
    private static int _epoch;
    private static float _awaySince;
    private static float _nextCheck;
    private static float _lastCheck = -MinGap;
    private static float _quietUntil;

    private static Canvas _canvas;
    private static RectTransform _root;
    private static RectTransform _body;
    private static GameObject _tail;
    private static CanvasGroup _group;
    private static Outline _outline;
    private static PortraitView _portrait;
    private static TextMeshProUGUI _name;
    private static TextMeshProUGUI _what;

    // Away with her the HIDEOUT tab is locked, but she is there to talk to: the taskbar on screen is enough
    private static bool InMenus => (TaskBarHooks.Found ? TaskBarHooks.MenusAvailable : MenuHooks.IsMainMenuVisible)
                                   || (Travel.Away && Travel.Together && TaskBarHooks.Visible && !RoadScreen.IsOpen);

    /// <summary>Called every frame.</summary>
    internal static void Tick()
    {
        if (_broken)
        {
            return;
        }

        try
        {
            Run();
        }
        catch (Exception ex)
        {
            // This runs every frame: one report, then leave the menus alone
            _broken = true;
            CompanionsPlugin.Log.LogError($"The chat bubble failed and is off until the game restarts: {ex}");
        }
    }

    private static void Run()
    {
        var now = Time.unscaledTime;
        if (!CompanionsPlugin.ShowChatBubble.Value || !InMenus || CompanionScreen.IsOpen)
        {
            if (_wasUsable)
            {
                _wasUsable = false;
                _awaySince = now;
            }

            if (CompanionScreen.IsOpen && !_stale)
            {
                // Whatever she had is being dealt with in there; ask again when the screen closes
                _stale = true;
                _from = null;
                _epoch++;
            }

            SetVisible(false);
            return;
        }

        if (!_wasUsable)
        {
            _wasUsable = true;
            if (_stale || now - _awaySince > AwayLimit)
            {
                _urgent = true;
                _nextCheck = now + 0.5f;
            }
        }

        if (Input.GetMouseButtonUp(0) && now >= _quietUntil)
        {
            _nextCheck = Mathf.Min(_nextCheck, now + ClickDelay);
        }

        if (!_checking && now >= _nextCheck && (_urgent || now - _lastCheck >= MinGap))
        {
            Check();
        }

        if (_from == null || _key == _dismissedKey)
        {
            SetVisible(false);
            return;
        }

        SetVisible(true);
        Place();
        _group.alpha = Mathf.MoveTowards(_group.alpha, 1f, Time.unscaledDeltaTime * 4f);
        _outline.effectColor = Color.Lerp(Theme.Accent, Theme.AccentBright, 0.5f + 0.5f * Mathf.Sin(now * 3f));
    }

    private static async void Check()
    {
        _checking = true;
        _urgent = false;
        _stale = false;
        var epoch = _epoch;
        var wait = Heartbeat;
        try
        {
            var response = await CompanionApi.Attention();
            if (epoch == _epoch)
            {
                _from = response.From;
                _kind = response.Kind;

                // A server mod from before the bubble knew about runs only names the scene
                _key = response.Key ?? response.SceneId;
                if (_from != null && _root != null)
                {
                    Fill(_from);
                }
            }
        }
        catch (ApiException)
        {
            // An older server mod, or no server: don't keep knocking
            wait = RetryAfterError;
            if (epoch == _epoch)
            {
                _from = null;
            }
        }
        finally
        {
            _checking = false;
            _lastCheck = Time.unscaledTime;

            // The Companions screen was opened meanwhile: this answer is old and the next one is already asked for
            if (epoch == _epoch)
            {
                _nextCheck = _lastCheck + wait;
                _quietUntil = wait > Heartbeat ? _nextCheck : 0f;
            }
        }
    }

    private static void SetVisible(bool visible)
    {
        if (!visible)
        {
            if (_root != null && _root.gameObject.activeSelf)
            {
                _root.gameObject.SetActive(false);
            }

            return;
        }

        if (_root == null)
        {
            Build();
            Fill(_from);
        }

        if (!_root.gameObject.activeSelf)
        {
            _group.alpha = 0f;
            _root.gameObject.SetActive(true);
        }
    }

    private static async void Fill(CompanionSummary from)
    {
        _name.text = (from.Name ?? "").ToUpperInvariant();
        _what.text = _kind == AttentionKinds.Run ? "is back from a run" : "wants to talk to you";
        _portrait.Set(PortraitCache.Peek(from.Id, from.PortraitVersion), from.Name);
        var texture = await PortraitCache.Get(from.Id, from.PortraitVersion);
        if (texture != null && _from != null && _from.Id == from.Id && _from.PortraitVersion == from.PortraitVersion)
        {
            _portrait.Set(texture, from.Name);
        }
    }

    /// <summary>
    /// Puts the tail on the top edge of our taskbar tab and the bubble above it, pushed sideways when
    /// it would leave the screen. Positions on a screen-space overlay canvas are screen pixels.
    /// </summary>
    private static void Place()
    {
        var scale = _canvas.scaleFactor;
        var margin = 16f * scale;
        var tab = TaskBarHooks.VisibleTab;
        Vector2 point;
        if (tab != null)
        {
            point = TopOf(tab);
        }
        else
        {
            var bar = TaskBarHooks.VisibleHideoutTab;
            point = new Vector2(Screen.width, bar != null ? TopOf(bar).y : 64f * scale);
        }

        if (_tail.activeSelf != (tab != null))
        {
            _tail.SetActive(tab != null);
        }

        _root.position = new Vector3(point.x, point.y + 4f * scale, 0f);

        var half = _body.rect.width * scale * 0.5f;
        var centre = Screen.width > (half + margin) * 2f ? Mathf.Clamp(point.x, half + margin, Screen.width - half - margin) : point.x;
        _body.anchoredPosition = new Vector2((centre - point.x) / scale, _body.anchoredPosition.y);
    }

    private static Vector2 TopOf(RectTransform rect)
    {
        rect.GetWorldCorners(Corners);
        var canvas = rect.GetComponentInParent<Canvas>();
        var root = canvas != null ? canvas.rootCanvas : null;
        var camera = root != null && root.renderMode != RenderMode.ScreenSpaceOverlay ? root.worldCamera : null;
        return RectTransformUtility.WorldToScreenPoint(camera, (Corners[1] + Corners[2]) * 0.5f);
    }

    private static void Open()
    {
        // Don't leave the bubble selected for the keyboard after the screen closes
        EventSystem.current?.SetSelectedGameObject(null);
        if (_from == null)
        {
            return;
        }

        if (_kind == AttentionKinds.Run)
        {
            CompanionScreen.OpenToRuns(_from.Id);
        }
        else
        {
            CompanionScreen.OpenTo(_from.Id);
        }
    }

    private static void Build()
    {
        Theme.EnsureFont();
        var host = new GameObject("CompanionsAttention");
        UnityEngine.Object.DontDestroyOnLoad(host);

        var canvasRt = UIKit.Node("Canvas", host.transform);
        _canvas = canvasRt.gameObject.AddComponent<Canvas>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _canvas.sortingOrder = 490; // over the game's menus, under the Companions screen
        var scaler = canvasRt.gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 1f;
        canvasRt.gameObject.AddComponent<GraphicRaycaster>();

        // A point: the tip of the tail. The body hangs above it and can slide sideways.
        _root = UIKit.Node("Bubble", canvasRt);
        _root.anchorMin = Vector2.zero;
        _root.anchorMax = Vector2.zero;
        _root.sizeDelta = Vector2.zero;
        _group = _root.gameObject.AddComponent<CanvasGroup>();

        // Drawn first, so the body covers its upper half and only the point shows
        var tail = UIKit.Box(_root, "Tail", Theme.Accent);
        tail.rectTransform.sizeDelta = new Vector2(14, 14);
        tail.rectTransform.anchoredPosition = new Vector2(0, 10);
        tail.rectTransform.localRotation = Quaternion.Euler(0, 0, 45);
        _tail = tail.gameObject;

        var background = UIKit.Box(_root, "Body", Color.white, raycast: true);
        _body = background.rectTransform;
        _body.pivot = new Vector2(0.5f, 0f);
        _body.anchoredPosition = new Vector2(0, 10);
        _outline = UIKit.Border(background, Theme.Accent);
        var button = background.gameObject.AddComponent<Button>();
        button.targetGraphic = background;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        UIKit.ApplyStyle(button, ButtonStyle.Secondary);
        button.onClick.AddListener(Open);

        UIKit.HStack(_body, 12, UIKit.Pad(10, 8, 8, 8), expandHeight: false);
        var fitter = _body.gameObject.AddComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        _portrait = PortraitView.Create(_body, "Portrait", 16);
        UIKit.Layout(_portrait, 44, 44, 44, 44);

        var text = UIKit.Node("Text", _body);
        UIKit.VStack(text, 2, null, align: TextAnchor.MiddleLeft);
        _name = UIKit.Text(text, "", Theme.FontS, Theme.AccentBright, style: FontStyles.Bold, wrap: false);
        _name.characterSpacing = 4f;
        _what = UIKit.Text(text, "", Theme.FontXS, Theme.Text, wrap: false);

        // Not now: hidden until she has something else
        var dismiss = UIKit.Button(_body, "X", () => _dismissedKey = _key, ButtonStyle.Ghost, height: 28, width: 28);
        dismiss.navigation = new Navigation { mode = Navigation.Mode.None };
        UIKit.Stretch((RectTransform)dismiss.transform.Find("Label"));

        _root.gameObject.SetActive(false);
    }
}
