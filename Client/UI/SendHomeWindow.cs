using System;
using System.Collections.Generic;
using System.Linq;
using SPTCompanions.Client.Net;
using SPTCompanions.Client.Patches;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SPTCompanions.Client.UI;

/// <summary>
/// Travel: away from home, the trader of the place can send things home, as the BTR driver does in a raid.
/// This window lists what the player carries in their bags, with what each costs to send (the BTR's own
/// price, by size); the player picks, sees the total, and sends. The server takes the money and the items
/// and mails them home from the trader; what left the bags comes back in the game's own format and is
/// handed to the game. Opened from the SEND HOME button on the trade screen.
/// </summary>
public class SendHomeWindow : MonoBehaviour
{
    public SendHomeWindow(IntPtr pointer) : base(pointer)
    {
    }

    private static SendHomeWindow Instance;
    private static int _closedFrame = -100;

    private GameObject _canvasRoot;
    private TextMeshProUGUI _title;
    private TextMeshProUGUI _intro;
    private RectTransform _list;
    private TextMeshProUGUI _total;
    private Button _send;
    private Toast _toast;

    private string _trader;
    private SendableResponse _state;
    private readonly HashSet<string> _picked = new HashSet<string>();
    private bool _busy;

    public static bool IsOpen => Instance != null && Instance._canvasRoot != null && Instance._canvasRoot.activeSelf;

    public static bool BlocksInput => IsOpen || Time.frameCount - _closedFrame <= 1;

    public static void Open(string traderId, string traderName)
    {
        if (Instance == null)
        {
            var go = new GameObject("RheaSendHomeWindow");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<SendHomeWindow>();
            Instance.Build();
        }

        Instance._trader = traderId;
        Instance._title.text = $"SEND HOME  ·  {traderName.ToUpperInvariant()}";
        Instance._picked.Clear();
        Instance._state = null;
        Instance._canvasRoot.SetActive(true);
        Instance.Render();
        Instance.Load();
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
        canvas.sortingOrder = 500;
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
        UIKit.Layout(panel, preferredWidth: 760);
        panelRt.sizeDelta = new Vector2(760, 0);

        var header = UIKit.Node("Header", panel.transform);
        UIKit.HStack(header, 12, expandHeight: false, align: TextAnchor.MiddleLeft);
        _title = UIKit.Text(header, "SEND HOME", Theme.FontL, Theme.AccentBright, wrap: false);
        _title.characterSpacing = 3f;
        UIKit.Layout(_title, flexibleWidth: 1);
        UIKit.Button(header, "CLOSE", Close, ButtonStyle.Ghost, height: 34);
        UIKit.Rule(panel.transform);

        _intro = UIKit.Text(panel.transform, "", Theme.FontS, Theme.TextDim);
        var scroll = UIKit.Scroll(panel.transform, out _list);
        UIKit.Layout(scroll, preferredHeight: 440, minHeight: 440);
        UIKit.VStack(_list, 6);

        var footer = UIKit.Node("Footer", panel.transform);
        UIKit.HStack(footer, 12, expandHeight: false, align: TextAnchor.MiddleLeft);
        _total = UIKit.Text(footer, "", Theme.FontS, Theme.Text, wrap: false);
        UIKit.Layout(_total, flexibleWidth: 1);
        _send = UIKit.Button(footer, "SEND", Send, ButtonStyle.Primary, height: 42);

        _toast = new Toast();
        _toast.Build(canvasRt, this);
        _canvasRoot.SetActive(false);
    }

    // ---------- the server ----------

    private async void Load()
    {
        try
        {
            await RoadGame.Flush();
            _state = await CompanionApi.Sendable(_trader);
            Render();
        }
        catch (ApiException ex)
        {
            _toast.Show(ex.Message, error: true);
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Send home: {ex}");
            _toast.Show("Something went wrong. See BepInEx/LogOutput.log.", error: true);
        }
    }

    private async void Send()
    {
        if (_busy || _picked.Count == 0)
        {
            return;
        }

        _busy = true;
        try
        {
            await RoadGame.Flush();
            var sent = await CompanionApi.SendHome(_trader, _picked.ToList());
            if (sent.Changes != null)
            {
                RoadGame.ApplyChanges(sent.Changes);
            }

            Close();
            EFT.Communications.NotificationManager.DisplayMessageNotification(sent.Notice ?? "Sent home.");
        }
        catch (ApiException ex)
        {
            _toast.Show(ex.Message, error: true);
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Send home: {ex}");
            _toast.Show("Something went wrong. See BepInEx/LogOutput.log.", error: true);
        }
        finally
        {
            _busy = false;
        }
    }

    // ---------- drawing ----------

    private void Render()
    {
        UIKit.DestroyChildren(_list);
        var state = _state;
        if (state == null)
        {
            _intro.text = "Looking at what you carry...";
            UpdateTotal();
            return;
        }

        if (!state.Sends)
        {
            _intro.text = state.Reason ?? "This trader doesn't send things home.";
            UpdateTotal();
            return;
        }

        var perCell = state.Items.FirstOrDefault(i => i.Cells > 0) is { } any ? any.Price / (double)any.Cells : 0;
        _intro.text = $"What you pick goes home with the trader's next run, to collect from the messenger at home. " +
                      $"{Math.Round(perCell):N0} ₽ a cell, at least {state.Minimum:N0} ₽, paid from the money you carry.";
        if (state.Items.Count == 0)
        {
            UIKit.Text(_list, "Nothing in your bags can be sent.", Theme.FontS, Theme.TextDim);
        }

        foreach (var item in state.Items)
        {
            Row(item);
        }

        UpdateTotal();
    }

    private void Row(SendableItem item)
    {
        var bg = UIKit.Box(_list, "Row", _picked.Contains(item.Id) ? Theme.AccentDim : Theme.PanelRaised, raycast: true);
        UIKit.Layout(bg, minHeight: 58, preferredHeight: 58);
        UIKit.HStack(bg, 14, UIKit.Pad(10, 6), expandHeight: false, align: TextAnchor.MiddleLeft);

        var picture = UIKit.Node("Picture", bg.transform).gameObject.AddComponent<Image>();
        picture.preserveAspect = true;
        picture.color = new Color(1, 1, 1, 0);
        picture.raycastTarget = false;
        UIKit.Layout(picture, minWidth: 46, minHeight: 46, preferredWidth: 46, preferredHeight: 46);
        ItemPictures.Load(item.Tpl, sprite =>
        {
            if (picture != null)
            {
                picture.sprite = sprite;
                picture.color = Color.white;
            }
        });

        var name = UIKit.Text(bg.transform, item.Count > 1 ? $"{item.Name}  ×{item.Count}" : item.Name, Theme.FontS, Theme.Text, wrap: false);
        UIKit.Layout(name, flexibleWidth: 1);
        UIKit.Text(bg.transform, item.Cells == 1 ? "1 cell" : $"{item.Cells} cells", Theme.FontXS, Theme.TextDim, wrap: false);
        UIKit.Text(bg.transform, $"{item.Price:N0} ₽", Theme.FontS, Theme.AccentBright, TextAlignmentOptions.Right, wrap: false);

        var button = bg.gameObject.AddComponent<Button>();
        button.targetGraphic = bg;
        button.transition = Selectable.Transition.None;
        button.onClick.AddListener(() =>
        {
            if (!_picked.Remove(item.Id))
            {
                _picked.Add(item.Id);
            }

            bg.color = _picked.Contains(item.Id) ? Theme.AccentDim : Theme.PanelRaised;
            UpdateTotal();
        });
    }

    private void UpdateTotal()
    {
        var state = _state;
        var picked = state?.Items.Where(i => _picked.Contains(i.Id)).ToList() ?? new List<SendableItem>();
        var total = picked.Count == 0 ? 0 : Math.Max(state.Minimum, picked.Sum(i => i.Price));
        var money = state?.Money ?? 0;
        _total.text = picked.Count == 0
            ? $"Pick what to send.   On you: {money:N0} ₽"
            : $"{picked.Count} item{(picked.Count == 1 ? "" : "s")}: {total:N0} ₽   On you: {money:N0} ₽";
        _total.color = total > money ? Theme.Danger : Theme.Text;
        _send.interactable = picked.Count > 0 && total <= money && !_busy;
    }
}
