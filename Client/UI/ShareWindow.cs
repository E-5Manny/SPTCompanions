using System;
using System.Collections.Generic;
using System.Linq;
using SPTCompanions.Client.Net;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SPTCompanions.Client.UI;

/// <summary>
/// The camp: something shared with her by the fire, a drink or cigarettes. This window lists what the player has
/// on them or in the camp's storage, with the game's own pictures; a click hands it over (the server uses it up
/// and posts the moment in her chat), and the window shows what she said and what it earned. Once an evening.
/// Opened from the camp page; the camp page is told of the new state through <c>done</c>.
/// </summary>
public class ShareWindow : MonoBehaviour
{
    public ShareWindow(IntPtr pointer) : base(pointer)
    {
    }

    private static ShareWindow Instance;
    private static int _closedFrame = -100;

    private GameObject _canvasRoot;
    private TextMeshProUGUI _title;
    private RectTransform _body;
    private Toast _toast;

    private CampView _camp;
    private Action<RoadStateResponse> _done;
    private Action _talk;
    private bool _busy;

    public static bool IsOpen => Instance != null && Instance._canvasRoot != null && Instance._canvasRoot.activeSelf;

    public static bool BlocksInput => IsOpen || Time.frameCount - _closedFrame <= 1;

    /// <param name="camp">The camp as the road state has it: what can be shared, or what was.</param>
    /// <param name="done">Called with the road state after something was shared.</param>
    /// <param name="talk">TALK TO HER: the camp page's talk by the fire.</param>
    public static void Open(CampView camp, Action<RoadStateResponse> done, Action talk)
    {
        if (Instance == null)
        {
            var go = new GameObject("RheaShareWindow");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<ShareWindow>();
            Instance.Build();
        }

        Instance._camp = camp;
        Instance._done = done;
        Instance._talk = talk;
        Instance._canvasRoot.SetActive(true);
        Instance.Render();
    }

    public static void Close()
    {
        if (!IsOpen)
        {
            return;
        }

        Instance._canvasRoot.SetActive(false);
        _closedFrame = Time.frameCount;
    }

    private void Update()
    {
        if (IsOpen && Input.GetKeyDown(KeyCode.Escape))
        {
            Close();
        }
    }

    // ---------- building ----------

    private void Build()
    {
        Theme.EnsureFont();
        var canvasRt = UIKit.Node("Canvas", transform);
        _canvasRoot = canvasRt.gameObject;
        var canvas = _canvasRoot.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 510;
        var scaler = _canvasRoot.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 1f;
        _canvasRoot.AddComponent<GraphicRaycaster>();

        var dim = UIKit.Box(canvasRt, "Backdrop", new Color(0, 0, 0, 0.72f), raycast: true);
        UIKit.Stretch(dim.rectTransform);

        var panel = UIKit.Box(dim.transform, "Panel", Theme.Panel, raycast: true);
        var panelRt = panel.rectTransform;
        panelRt.anchorMin = panelRt.anchorMax = panelRt.pivot = new Vector2(0.5f, 0.5f);
        UIKit.Border(panel, Theme.AccentDim);
        UIKit.VStack(panel, 12, UIKit.Pad(28, 28, 22, 24));
        var fitter = panel.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        UIKit.Layout(panel, preferredWidth: 680);
        panelRt.sizeDelta = new Vector2(680, 0);

        var header = UIKit.Node("Header", panel.transform);
        UIKit.HStack(header, 12, expandHeight: false, align: TextAnchor.MiddleLeft);
        _title = UIKit.Text(header, "SHARE WITH HER", Theme.FontL, Theme.AccentBright, wrap: false);
        _title.characterSpacing = 3f;
        UIKit.Layout(_title, flexibleWidth: 1);
        UIKit.Button(header, "CLOSE", Close, ButtonStyle.Ghost, height: 34);
        UIKit.Rule(panel.transform);

        _body = UIKit.Node("Body", panel.transform);
        UIKit.VStack(_body, 10);

        _toast = new Toast();
        _toast.Build(canvasRt, this);
        _canvasRoot.SetActive(false);
    }

    // ---------- drawing ----------

    private string Name => _camp?.HerName is { Length: > 0 } full ? full.Split(' ')[0] : "Rhea";

    private void Render()
    {
        UIKit.DestroyChildren(_body);
        var camp = _camp;
        if (camp == null)
        {
            return;
        }

        _title.text = $"BY THE FIRE  ·  {Name.ToUpperInvariant()}";
        if (!string.IsNullOrEmpty(camp.Shared))
        {
            Shared(camp);
            return;
        }

        UIKit.Text(_body, $"Something to pass round by the fire. It's used up, and it's enough for {Name} to stay up and talk.",
            Theme.FontS, Theme.TextDim);
        var shares = camp.Shares ?? new List<CampItem>();
        if (shares.Count == 0)
        {
            UIKit.Text(_body, "You've nothing on you to share: a bottle or cigarettes, carried or in the camp's storage.", Theme.FontS, Theme.TextDim);
            return;
        }

        var scroll = UIKit.Scroll(_body, out var list);
        var height = Mathf.Min(shares.Count, 6) * 64;
        UIKit.Layout(scroll, preferredHeight: height, minHeight: height);
        UIKit.VStack(list, 6);
        foreach (var item in shares)
        {
            Row(list, item);
        }
    }

    private void Row(RectTransform list, CampItem item)
    {
        var bg = UIKit.Box(list, "Row", Theme.PanelRaised, raycast: true);
        UIKit.Layout(bg, minHeight: 58, preferredHeight: 58);
        UIKit.HStack(bg, 14, UIKit.Pad(10, 6), expandHeight: false, align: TextAnchor.MiddleLeft);
        Picture(bg.transform, item.Tpl, 46);

        var name = UIKit.Text(bg.transform, item.Name, Theme.FontS, Theme.Text, wrap: false);
        UIKit.Layout(name, flexibleWidth: 1);
        UIKit.Text(bg.transform, item.Kind == "smoke" ? "a smoke" : "a drink", Theme.FontXS, Theme.TextDim, wrap: false);
        UIKit.Text(bg.transform, item.Where == "camp" ? "in camp" : "on you", Theme.FontXS, item.Where == "camp" ? Theme.AccentBright : Theme.TextDim, wrap: false);

        var button = bg.gameObject.AddComponent<Button>();
        button.targetGraphic = bg;
        button.transition = Selectable.Transition.None;
        UIKit.OnHover(bg.gameObject, () => bg.color = Theme.AccentDim, () => bg.color = Theme.PanelRaised);
        button.onClick.AddListener(() => Share(item.Id));
    }

    /// <summary>Shared tonight: the item, what she said, and what it earned.</summary>
    private void Shared(CampView camp)
    {
        var row = UIKit.Node("Shared", _body);
        UIKit.HStack(row, 18, expandHeight: false, align: TextAnchor.UpperLeft);
        if (!string.IsNullOrEmpty(camp.SharedTpl))
        {
            Picture(row, camp.SharedTpl, 96);
        }

        var words = UIKit.Node("Words", row);
        UIKit.VStack(words, 8);
        UIKit.Layout(words, flexibleWidth: 1);
        UIKit.Text(words, $"You shared the {camp.Shared}.", Theme.FontS, Theme.TextDim);
        if (!string.IsNullOrEmpty(camp.SharedLine))
        {
            UIKit.Text(words, $"<b>{Name}:</b> {ChatView.Format(camp.SharedLine)}", Theme.FontM, Theme.Text);
        }

        var watch = camp.Conditions?.FirstOrDefault(c => c.Needs == "her");
        if (watch != null)
        {
            UIKit.Text(_body, $"<color=#{Theme.ToHex(Theme.Good)}>✓</color>  <b>{watch.Name.ToUpperInvariant()}</b>   for your next raid, once you've slept.",
                Theme.FontXS, Theme.Text);
        }

        UIKit.Rule(_body);
        var buttons = UIKit.Node("Buttons", _body);
        UIKit.HStack(buttons, 10, expandHeight: false, align: TextAnchor.MiddleLeft);
        UIKit.Button(buttons, "TALK TO HER  ›", () =>
        {
            Close();
            _talk?.Invoke();
        }, ButtonStyle.Primary, height: 40, width: 240);
        UIKit.Button(buttons, "BACK TO CAMP", Close, ButtonStyle.Secondary, height: 40, width: 220);
    }

    private static void Picture(Transform parent, string tpl, float size)
    {
        var picture = UIKit.Node("Picture", parent).gameObject.AddComponent<Image>();
        picture.preserveAspect = true;
        picture.color = new Color(1, 1, 1, 0);
        picture.raycastTarget = false;
        UIKit.Layout(picture, minWidth: size, minHeight: size, preferredWidth: size, preferredHeight: size);
        ItemPictures.Load(tpl, sprite =>
        {
            if (picture != null)
            {
                picture.sprite = sprite;
                picture.color = Color.white;
            }
        });
    }

    // ---------- the server ----------

    private async void Share(string itemId)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        try
        {
            await RoadGame.Flush();
            var state = await CompanionApi.CampShare(itemId);
            RoadGame.Apply(state);
            if (state.Camp != null)
            {
                _camp = state.Camp;
            }

            _done?.Invoke(state);
            Render();
        }
        catch (ApiException ex)
        {
            _toast.Show(ex.Message, error: true);
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Camp share: {ex}");
            _toast.Show("Something went wrong. See BepInEx/LogOutput.log.", error: true);
        }
        finally
        {
            _busy = false;
        }
    }
}
