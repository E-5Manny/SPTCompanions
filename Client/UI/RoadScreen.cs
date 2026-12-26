using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using EFT;
using EFT.HealthSystem;
using EFT.InventoryLogic;
using EFT.Trading;
using EFT.UI;
using EFT.UI.Screens;
using HarmonyLib;
using JsonType;
using Newtonsoft.Json.Linq;
using SPT.Reflection.Utils;
using SPTCompanions.Client.Net;
using SPTCompanions.Client.Patches;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SPTCompanions.Client.UI;

/// <summary>
/// The road (travel): after a raid the player may set out once for a neighbouring place, or home, and
/// arrive there without raiding it. This screen picks where to, then shows what happens on the way as
/// a card with choices; at a roadside post it also offers a rest and the post's shop. Everything is
/// decided by the server; the screen shows its answer and hands the game what changed.
/// Opened from the taskbar's "AT CUSTOMS" line, or from the map select's WALK button (<see cref="RoadMap"/>),
/// which sets out at once; closing it then draws the map again for where the player now is.
/// </summary>
public class RoadScreen : MonoBehaviour
{
    private static RoadScreen Instance;
    private static int _closedFrame = -100;
    private static bool _reopenAfterTrade;

    private GameObject _canvasRoot;
    private RectTransform _body;
    private ScrollRect _scroll;
    private LayoutElement _scrollSize;

    // The panel grows with its page; past this the page scrolls (the user, 2026-12-23: the camp page ran off the
    // screen). The canvas is 1080 high; the panel's padding, header and rule take about 115 of it.
    private const float MaxBody = 880f;
    private TextMeshProUGUI _route;
    private TextMeshProUGUI _clock;
    private TextMeshProUGUI _money;
    private Coroutine _roll;
    private Toast _toast;
    private RoadStateResponse _state;
    private bool _busy;

    public static bool IsOpen => Instance != null && Instance._canvasRoot != null && Instance._canvasRoot.activeSelf;

    /// <summary>True while open and a frame after, so the Escape that closes it isn't also the game's.</summary>
    public static bool BlocksInput => IsOpen || Time.frameCount - _closedFrame <= 1;

    public static void Open() => Open(null);

    /// <summary>Opens on the camp page (the map select's MAKE CAMP OR FIND A BED).</summary>
    public static void OpenCamp()
    {
        Open(null);
        if (Instance != null)
        {
            Instance._page = Page.Camp;
        }
    }

    /// <summary>Opens the road and sets out for a place at once (the map select's WALK, LONG WAY and TAXI buttons).</summary>
    public static void SetOut(string place, bool taxi = false, bool detour = false) => Open(place, taxi, detour);

    private static void Open(string setOut, bool taxi = false, bool detour = false)
    {
        if (IsOpen)
        {
            return;
        }

        if (Instance == null)
        {
            var go = new GameObject("RheaRoadScreen");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<RoadScreen>();
            Instance.Build();
        }

        Instance._canvasRoot.SetActive(true);
        Instance._page = Page.Where;
        if (setOut == null)
        {
            Instance.Load();
            return;
        }

        UIKit.DestroyChildren(Instance._body);
        UIKit.Text(Instance._body, "Setting out...", Theme.FontS, Theme.TextDim);
        _ = Instance.SetOutNow(setOut, taxi, detour);
    }

    private async Task SetOutNow(string place, bool taxi, bool detour)
    {
        await Run(() => CompanionApi.RoadSetOut(place, taxi, detour));
        if (_state?.Road == null)
        {
            // Refused (the toast says why): show the where-to page as it stands
            await Run(CompanionApi.RoadState);
        }
    }

    public static void Close()
    {
        if (!IsOpen)
        {
            return;
        }

        Instance._canvasRoot.SetActive(false);
        _closedFrame = Time.frameCount;
        Travel.Refresh();
        RoadMap.AfterRoad();
    }

    /// <summary>The trade screen closed: back to the post if it was opened from there.</summary>
    internal static void TradeClosed()
    {
        if (_reopenAfterTrade)
        {
            _reopenAfterTrade = false;
            Open();
        }
    }

    /// <summary>The page's own height, up to MaxBody; a longer page scrolls. Checked every frame, so pages drawn
    /// anywhere (and pictures or text that change size) are fitted.</summary>
    private void FitBody()
    {
        if (_scrollSize == null || _body == null)
        {
            return;
        }

        var want = Mathf.Min(LayoutUtility.GetPreferredHeight(_body), MaxBody);
        if (Mathf.Abs(_scrollSize.preferredHeight - want) > 0.5f)
        {
            _scrollSize.preferredHeight = want;
            _scrollSize.minHeight = want;
        }
    }

    private void LateUpdate()
    {
        if (_canvasRoot != null && _canvasRoot.activeSelf)
        {
            FitBody();
        }
    }

    private void Update()
    {
        if (IsOpen && !ShareWindow.BlocksInput && Input.GetKeyDown(KeyCode.Escape))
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
        UIKit.VStack(panel, 14, UIKit.Pad(30, 30, 24, 26));
        var fitter = panel.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        UIKit.Layout(panel, preferredWidth: 992);
        panelRt.sizeDelta = new Vector2(992, 0);

        var header = UIKit.Node("Header", panel.transform);
        UIKit.HStack(header, 12, expandHeight: false, align: TextAnchor.MiddleLeft);
        var title = UIKit.Text(header, "THE ROAD", Theme.FontL, Theme.AccentBright, style: FontStyles.UpperCase, wrap: false);
        title.characterSpacing = 3f;
        _route = UIKit.Text(header, "", Theme.FontS, Theme.TextDim, wrap: false);
        UIKit.Layout(_route, flexibleWidth: 1);
        _clock = UIKit.Text(header, "", Theme.FontS, Theme.AccentBright, TextAlignmentOptions.Right, wrap: false);
        _clock.characterSpacing = 2f;
        _money = UIKit.Text(header, "", Theme.FontS, Theme.TextDim, TextAlignmentOptions.Right, wrap: false);
        UIKit.Button(header, "CLOSE", Close, ButtonStyle.Ghost, height: 34);
        UIKit.Rule(panel.transform);

        _scroll = UIKit.Scroll(panel.transform, out _body);
        _scrollSize = UIKit.Layout(_scroll, preferredHeight: 200);
        UIKit.VStack(_body, 14);

        _toast = new Toast();
        _toast.Build(canvasRt, this);
        _canvasRoot.SetActive(false);
    }

    // ---------- the server ----------

    private async void Load()
    {
        await Run(CompanionApi.RoadState);
    }

    /// <summary>One action at a time: ask, hand the game what changed, draw the answer.</summary>
    private async Task Run(Func<Task<RoadStateResponse>> action)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        try
        {
            await RoadGame.Flush();
            var state = await action();
            RoadGame.Apply(state);
            RoadMap.Took(state);
            _state = state;
            if (!string.IsNullOrEmpty(state.Notice))
            {
                _toast.Show(state.Notice);
            }

            Render();
        }
        catch (ApiException ex)
        {
            _toast.Show(ex.Message, error: true);
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Road: {ex}");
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
        RenderPage();
        Fitted();
    }

    /// <summary>After a page is drawn: its height now, and back to the top.</summary>
    private void Fitted()
    {
        if (_body == null)
        {
            return;
        }

        LayoutRebuilder.ForceRebuildLayoutImmediate(_body);
        FitBody();
        if (_scroll != null)
        {
            _scroll.verticalNormalizedPosition = 1f;
        }
    }

    private void RenderPage()
    {
        UIKit.DestroyChildren(_body);
        var state = _state;
        if (state == null)
        {
            return;
        }

        _money.text = $"On you: {state.Money:N0} ₽";
        _clock.text = ClockText(state.Clock?.Minutes ?? 0) + (state.Clock?.Night == true ? "  ·  NIGHT" : "");
        if (state.Arrived != null)
        {
            RenderArrived(state);
        }
        else if (state.Road != null)
        {
            RenderCard(state.Road, state.Money);
        }
        else if (state.Slept > 0 && state.ArrivedAt != null)
        {
            RenderWoke(state);
        }
        else if (_page == Page.Camp && state.At != null)
        {
            RenderCamp(state);
        }
        else
        {
            RenderWhere(state);
        }
    }

    /// <summary>"DAY 3 · 22:10" from minutes since Day 1, 00:00.</summary>
    internal static string ClockText(long minutes)
    {
        var inDay = (int)(((minutes % 1440) + 1440) % 1440);
        return $"DAY {minutes / 1440 + 1} · {inDay / 60:00}:{inDay % 60:00}";
    }

    /// <summary>"2 h 40", "45 min", "7 h".</summary>
    internal static string Duration(long minutes)
    {
        if (minutes < 60)
        {
            return $"{minutes} min";
        }

        return minutes % 60 == 0 ? $"{minutes / 60} h" : $"{minutes / 60} h {minutes % 60:00}";
    }

    /// <summary>A big clock that runs from when the road (or the night) began to now, so the hours are felt.</summary>
    private void ClockRoll(long from, long to)
    {
        var text = UIKit.Text(_body, ClockText(from), Theme.FontXL, Theme.AccentBright, TextAlignmentOptions.Center, wrap: false);
        text.characterSpacing = 4f;
        if (_roll != null)
        {
            StopCoroutine(_roll);
        }

        _roll = StartCoroutine(Roll(text, from, to));
    }

    private static IEnumerator Roll(TextMeshProUGUI text, long from, long to)
    {
        const float seconds = 1.6f;
        var start = Time.unscaledTime;
        while (text != null)
        {
            var t = Mathf.Clamp01((Time.unscaledTime - start) / seconds);
            var eased = 1f - (1f - t) * (1f - t);
            text.text = ClockText(from + (long)Math.Round((to - from) * (double)eased));
            if (t >= 1f)
            {
                yield break;
            }

            yield return null;
        }
    }

    // A click on "Send her home" asks first: the second click within a few seconds sends her
    private float _sendHomeAsked = -10f;

    /// <summary>The line that she is out with the player, and the way to send her home from the trip.</summary>
    private void WithHer()
    {
        var name = Travel.State?.TogetherName is { Length: > 0 } full ? full.Split(' ')[0] : "Rhea";
        var row = UIKit.Node("WithHer", _body);
        UIKit.HStack(row, 12, expandHeight: false, align: TextAnchor.MiddleLeft);
        var text = UIKit.Text(row, $"<b>{name} is with you.</b> She walks the roads and comes on your raids until you're both home.", Theme.FontXS, Theme.AccentBright);
        UIKit.Layout(text, flexibleWidth: 1);
        var asking = Time.unscaledTime - _sendHomeAsked < 4f;
        UIKit.Button(row, asking ? "Sure? Send her home" : "Send her home", () =>
        {
            if (Time.unscaledTime - _sendHomeAsked >= 4f)
            {
                _sendHomeAsked = Time.unscaledTime;
                Render();
                return;
            }

            _sendHomeAsked = -10f;
            _ = SendHerHome();
        }, ButtonStyle.Ghost, height: 32, width: 210);
    }

    private async Task SendHerHome()
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        try
        {
            // No companion id: the server takes the story character
            var sent = await CompanionApi.AlongSendHome("");
            if ((sent.Said ?? sent.Notice) is { Length: > 0 } said)
            {
                _toast.Show($"{(Travel.State?.TogetherName ?? "Rhea").Split(' ')[0]}: {said}");
            }

            await Travel.RefreshAsync();
        }
        catch (ApiException ex)
        {
            _toast.Show(ex.Message, error: true);
        }
        finally
        {
            _busy = false;
        }

        Render();
    }

    private void RenderWhere(RoadStateResponse state)
    {
        _page = Page.Where;
        _route.text = state.At == null ? "from home" : $"from {state.AtName}";
        Picture(state.At == null ? "Home" : state.AtName, null, state.Here, null);
        if (!state.Enabled || state.Destinations.Count == 0)
        {
            UIKit.Text(_body, state.Reason ?? "The road isn't open.", Theme.FontM, Theme.Text);
            CampButtonRow(state);
            return;
        }

        // How the player is: one strip of bars, and who walks with them
        var bars = UIKit.Node("Bars", _body);
        UIKit.HStack(bars, 16, expandHeight: false);
        Bar(bars, "ENERGY", state.Energy, state.EnergyMax);
        Bar(bars, "HYDRATION", state.Hydration, state.HydrationMax);
        TiredBar(bars, state);
        if (Travel.Together)
        {
            WithHer();
        }

        HerScene(state);

        var cost = $"A road costs {Math.Round(state.Cost.Energy)} energy and {Math.Round(state.Cost.Hydration)} water.";
        if (state.Destinations.Any(d => d.Night) && state.NightGear != null)
        {
            UIKit.Text(_body, $"{cost} A night road: {state.NightGear.Effect}", Theme.FontXS, state.NightGear.Tier == "none" ? Theme.Danger : Theme.TextDim);
        }
        else
        {
            UIKit.Text(_body, cost, Theme.FontXS, Theme.TextDim);
        }

        if (!state.CanSetOut && !string.IsNullOrEmpty(state.Reason))
        {
            UIKit.Text(_body, state.Reason, Theme.FontS, Theme.Danger);
        }

        Heading("Where to");
        var row = UIKit.Node("Places", _body);
        UIKit.HStack(row, 10, expandHeight: false, align: TextAnchor.UpperLeft);
        foreach (var place in state.Destinations)
        {
            var key = place.Key;
            var cell = UIKit.Box(row, place.Key, Theme.InputBg);
            UIKit.VStack(cell, 4, UIKit.Pad(10, 10, 10, 10));
            UIKit.Layout(cell, flexibleWidth: 1);
            var button = UIKit.Button(cell.transform, place.Home ? "HOME" : place.Name.ToUpperInvariant(), () => _ = Run(() => CompanionApi.RoadSetOut(key)),
                place.Home ? ButtonStyle.Primary : ButtonStyle.Secondary, height: 42);
            button.interactable = state.CanSetOut;
            if (!string.IsNullOrEmpty(place.Arrive))
            {
                UIKit.Text(cell.transform, $"{(place.WalkMinutes > 0 ? $"about {Duration(place.WalkMinutes)} · " : "")}arrive {place.Arrive}{(place.Night ? " · night" : "")}",
                    Theme.FontXS, Theme.TextDim);
            }

            if (!string.IsNullOrEmpty(place.Her))
            {
                // She saw it, not the scouts: her words say what is there
                UIKit.Text(cell.transform, place.Her, Theme.FontXS, Theme.AccentBright);
            }
            else if (ScoutLine(place.Scouted) is { } scouted)
            {
                UIKit.Text(cell.transform, scouted, Theme.FontXS, place.Scouted == "trouble" ? Theme.Danger : Theme.TextDim);
            }

            if (place.Detour is { } detour)
            {
                var longWay = UIKit.Button(cell.transform, "or the long way round", () => _ = Run(() => CompanionApi.RoadSetOut(key, detour: true)), ButtonStyle.Ghost, height: 30);
                longWay.interactable = state.CanSetOut && string.IsNullOrEmpty(detour.Reason);
                UIKit.Text(cell.transform, LongWayLine(detour), Theme.FontXS, Theme.TextDim);
                if (state.CanSetOut && !string.IsNullOrEmpty(detour.Reason))
                {
                    UIKit.Text(cell.transform, detour.Reason, Theme.FontXS, Theme.Danger);
                }
            }
        }

        RenderTaxis(state);
        CampButtonRow(state);
    }

    /// <summary>The foot of the road page: the camp page (sleep, the camp, the evening) and what helps on the road.</summary>
    private void CampButtonRow(RoadStateResponse state)
    {
        var hasSleep = state.Sleeps != null && state.Sleeps.Count > 0;
        if (!hasSleep && state.Camp == null && (state.Perks == null || state.Perks.Count == 0))
        {
            return;
        }

        UIKit.Rule(_body);
        var row = UIKit.Node("Foot", _body);
        UIKit.HStack(row, 10, expandHeight: false, align: TextAnchor.MiddleLeft);
        if (hasSleep || state.Camp != null)
        {
            var label = state.Camp?.Here == true ? "YOUR CAMP  ›" : "MAKE CAMP OR SLEEP  ›";
            var tired = state.Fatigue >= state.Tired;
            UIKit.Button(row, label, () =>
            {
                _page = Page.Camp;
                Render();
            }, tired ? ButtonStyle.Primary : ButtonStyle.Secondary, height: 42, width: 300);
        }

        if (state.Perks != null && state.Perks.Count > 0)
        {
            UIKit.Button(row, $"ON YOUR SIDE  ({state.Perks.Count(p => p.Earned)})  ›", RenderPerks, ButtonStyle.Ghost, height: 42);
        }
    }

    private void Heading(string text)
    {
        var heading = UIKit.Text(_body, text, Theme.FontXS, Theme.AccentBright, style: FontStyles.UpperCase, wrap: false);
        heading.characterSpacing = 3f;
    }

    // ---------- the camp ----------

    private enum Page { Where, Camp }

    private Page _page = Page.Where;

    // The evening as the player has set it up on the camp page
    private string _watch = "her";
    private string _meal;
    private static bool _reopenCamp;
    private static bool _reopenRoad;

    /// <summary>
    /// The camp page: the player's camp (pitch, strike, its storage), what the night has (a fire, bedding, a
    /// meal), the evening with her (who keeps watch, something shared, a talk by the fire), what the night
    /// will give for the next raid, and the beds.
    /// </summary>
    private void RenderCamp(RoadStateResponse state)
    {
        var camp = state.Camp;
        _route.text = $"at {state.AtName}";
        Picture("Camp", null, state.Here, null, 170);
        if (camp == null)
        {
            UIKit.Text(_body, "Sleep first. The tiredness goes, and the clock moves on.", Theme.FontS, Theme.TextDim);
            SleepButtons(_body, state.Sleeps);
            UIKit.Button(_body, "BACK", BackToRoad, ButtonStyle.Ghost, height: 36);
            return;
        }

        if (camp.Together && !string.IsNullOrEmpty(camp.HerLine))
        {
            var name = camp.HerName is { Length: > 0 } full ? full.Split(' ')[0] : "Rhea";
            UIKit.Text(_body, $"<b>{name}:</b> {camp.HerLine}", Theme.FontS, Theme.AccentBright, style: FontStyles.Italic);
        }

        // Your camp
        Heading("Your camp");
        var campRow = UIKit.Node("Camp", _body);
        UIKit.HStack(campRow, 12, expandHeight: false, align: TextAnchor.MiddleLeft);
        var where = camp.Here
            ? $"Pitched here.{(camp.Stored > 0 ? $" {camp.Stored} thing{(camp.Stored == 1 ? "" : "s")} in its storage." : " Its storage is empty.")} {camp.StorageLine}"
            : camp.Pitched != null ? $"Your camp is at {camp.Pitched}{(camp.Stored > 0 ? $", with {camp.Stored} thing{(camp.Stored == 1 ? "" : "s")} in it" : "")}."
            : "No camp. Pitch one to leave things here while you raid; they wait for you.";
        var whereText = UIKit.Text(campRow, where, Theme.FontXS, Theme.Text);
        UIKit.Layout(whereText, flexibleWidth: 1);
        if (camp.Here)
        {
            var strike = UIKit.Button(campRow, "STRIKE CAMP", () => _ = Run(CompanionApi.CampStrike), ButtonStyle.Ghost, height: 36, width: 200);
            strike.interactable = camp.CanStrike;
        }
        else
        {
            var pitch = UIKit.Button(campRow, "PITCH CAMP HERE", () => _ = Run(CompanionApi.CampPitch), ButtonStyle.Secondary, height: 36, width: 220);
            pitch.interactable = camp.CanPitch;
            if (!camp.CanPitch)
            {
                // The button's dark box hardly changes when disabled; its label has to say so too
                pitch.gameObject.AddComponent<CanvasGroup>().alpha = 0.4f;
            }
        }

        var refusal = camp.Here ? (camp.CanStrike ? null : camp.StrikeReason) : (camp.CanPitch ? null : camp.PitchReason);
        if (!string.IsNullOrEmpty(refusal) && !(camp.Here && camp.Stored > 0))
        {
            UIKit.Text(_body, refusal, Theme.FontXS, Theme.TextDim);
        }

        // The night: what it has
        Heading("For the night");
        Need("Fire", camp.Fire);
        Need("Bedding", camp.Bedding);
        if (camp.Meals.Count > 0)
        {
            Chips("A meal first", camp.Meals, _meal, id =>
            {
                _meal = id;
                Render();
            });
        }

        // The evening with her
        if (camp.Together)
        {
            var name = camp.HerName is { Length: > 0 } full ? full.Split(' ')[0] : "Rhea";
            Heading($"The evening, with {name}");
            var watch = UIKit.Node("Watch", _body);
            UIKit.HStack(watch, 8, expandHeight: false, align: TextAnchor.MiddleLeft);
            UIKit.Text(watch, "Watch", Theme.FontXS, Theme.TextDim, wrap: false);
            UIKit.Button(watch, "SHE KEEPS WATCH", () => { _watch = "her"; Render(); }, _watch == "her" ? ButtonStyle.Primary : ButtonStyle.Secondary, height: 32, width: 220);
            UIKit.Button(watch, "YOU KEEP WATCH", () => { _watch = "you"; Render(); }, _watch == "you" ? ButtonStyle.Primary : ButtonStyle.Secondary, height: 32, width: 220);
            UIKit.Text(_body, _watch == "her" ? "Nothing gets near the camp while she watches." : "She sleeps the night through; a wound of hers mends a little.",
                Theme.FontXS, Theme.TextDim);
            var share = UIKit.Node("Share", _body);
            UIKit.HStack(share, 12, expandHeight: false, align: TextAnchor.MiddleLeft);
            if (!string.IsNullOrEmpty(camp.Shared))
            {
                UIKit.Button(share, "WHAT YOU SHARED  ›", () => ShareWindow.Open(camp, Shared, () => _ = TalkByTheFire()), ButtonStyle.Secondary, height: 34, width: 260);
                UIKit.Text(share, $"✓  You shared the {camp.Shared} with her tonight.", Theme.FontXS, Theme.Good);
            }
            else
            {
                var open = UIKit.Button(share, "SHARE SOMETHING WITH HER  ›", () => ShareWindow.Open(camp, Shared, () => _ = TalkByTheFire()), ButtonStyle.Secondary, height: 34, width: 320);
                open.interactable = camp.Shares.Count > 0;
                UIKit.Text(share, camp.Shares.Count > 0 ? "A drink or a smoke." : "Nothing on you to share: a bottle or cigarettes.", Theme.FontXS, Theme.TextDim);
            }

            var talk = UIKit.Node("Talk", _body);
            UIKit.HStack(talk, 12, expandHeight: false, align: TextAnchor.MiddleLeft);
            UIKit.Button(talk, "TALK BY THE FIRE  ›", () => _ = TalkByTheFire(), ButtonStyle.Secondary, height: 34, width: 320);
            UIKit.Text(talk, camp.Talked ? "✓  You've talked by the fire tonight." : "Sit with her a while: her chat opens.", Theme.FontXS, camp.Talked ? Theme.Good : Theme.TextDim);
        }

        // What the night will give
        Heading("For your next raid");
        foreach (var condition in camp.Conditions)
        {
            var ready = condition.Ready;
            var mark = ready ? $"<color=#{Theme.ToHex(Theme.Good)}>✓</color>" : $"<color=#{Theme.ToHex(Theme.TextDim)}>✗</color>";
            var why = ready ? condition.Blurb : condition.Why ?? condition.Blurb;
            UIKit.Text(_body, $"{mark}  <b>{condition.Name.ToUpperInvariant()}</b>   {why}", Theme.FontXS, ready ? Theme.Text : Theme.TextDim);
        }

        if (camp.Earned.Count > 0)
        {
            UIKit.Text(_body, $"Already earned: {string.Join(" · ", camp.Earned.Select(c => c.Name))}. A night here replaces it.", Theme.FontXS, Theme.AccentBright);
        }

        UIKit.Rule(_body);
        SleepButtons(_body, state.Sleeps);
        UIKit.Button(_body, "BACK TO THE ROAD", BackToRoad, ButtonStyle.Ghost, height: 36);
    }

    private void BackToRoad()
    {
        _page = Page.Where;
        Render();
    }

    private void Need(string label, CampNeed need)
    {
        var mark = need.Ok ? $"<color=#{Theme.ToHex(Theme.Good)}>✓</color>" : $"<color=#{Theme.ToHex(Theme.Danger)}>✗</color>";
        UIKit.Text(_body, $"{mark}  <b>{label.ToUpperInvariant()}</b>   {need.Line}", Theme.FontXS, need.Ok ? Theme.Text : Theme.TextDim);
    }

    /// <summary>A row of picks, "nothing" first; the picked one lit.</summary>
    private void Chips(string label, List<CampItem> items, string picked, Action<string> pick)
    {
        UIKit.Text(_body, label, Theme.FontXS, Theme.TextDim);
        var row = UIKit.Node(label, _body);
        var grid = row.gameObject.AddComponent<GridLayoutGroup>();
        grid.cellSize = new Vector2(224, 32);
        grid.spacing = new Vector2(8, 8);
        var shown = items.Take(11).ToList();
        UIKit.Layout(row, preferredHeight: 40 * ((shown.Count + 1 + 3) / 4));
        UIKit.Button(row, "NOTHING", () => pick(null), picked == null ? ButtonStyle.Primary : ButtonStyle.Secondary, height: 32);
        foreach (var item in shown)
        {
            var id = item.Id;
            var text = item.Name.Length > 22 ? item.Name.Substring(0, 21) + "…" : item.Name;
            UIKit.Button(row, item.Where == "camp" ? $"{text} (camp)" : text, () => pick(id), picked == id ? ButtonStyle.Primary : ButtonStyle.Secondary, height: 32);
        }
    }

    /// <summary>A talk by the fire: the server sits the player down with her, and her chat opens with what to talk about; closing it brings the camp page back.</summary>
    private async Task TalkByTheFire()
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        try
        {
            await RoadGame.Flush();
            await CompanionApi.CampSit();
            _reopenCamp = true;
            Close();
            CompanionScreen.Open();
        }
        catch (ApiException ex)
        {
            _toast.Show(ex.Message, error: true);
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>She has something to say about the place they are at: the way into her chat, where the scene plays.</summary>
    private void HerScene(RoadStateResponse state)
    {
        if (string.IsNullOrEmpty(state.HerScene))
        {
            return;
        }

        UIKit.Button(_body, $"{state.HerScene.ToUpperInvariant()} HAS SOMETHING TO SAY  ›", () =>
        {
            _reopenRoad = true;
            Close();
            CompanionScreen.Open();
        }, ButtonStyle.Primary, height: 46);
    }

    /// <summary>Something was shared in the share window: the camp page follows.</summary>
    private void Shared(RoadStateResponse state)
    {
        RoadMap.Took(state);
        _state = state;
        Render();
    }

    /// <summary>Her chat closed: back to the camp page if it was opened from there.</summary>
    internal static void ChatClosed()
    {
        if (_reopenRoad)
        {
            _reopenRoad = false;
            Open();
            return;
        }

        if (!_reopenCamp)
        {
            return;
        }

        _reopenCamp = false;
        Open();
        if (Instance != null)
        {
            Instance._page = Page.Camp;
        }
    }

    /// <summary>Tiredness as a bar that warns as it fills: dim, then amber past tired, red past exhausted.</summary>
    private static void TiredBar(RectTransform parent, RoadStateResponse state)
    {
        var cell = UIKit.Node("TIRED", parent);
        UIKit.VStack(cell, 4);
        UIKit.Layout(cell, flexibleWidth: 1);
        var exhausted = state.Fatigue >= state.Exhausted;
        var tired = state.Fatigue >= state.Tired;
        var word = exhausted ? "  EXHAUSTED" : tired ? "  TIRED" : "";
        UIKit.Text(cell, $"TIREDNESS  {Math.Round(state.Fatigue)}/{Math.Round(state.FatigueMax)}{word}", Theme.FontXS,
            exhausted ? Theme.Danger : tired ? Theme.AccentBright : Theme.TextDim, wrap: false);
        var track = UIKit.Box(cell, "Track", Theme.InputBg);
        UIKit.Layout(track, preferredHeight: 10, minHeight: 10);
        var fill = UIKit.Box(track.transform, "Fill", exhausted ? Theme.Danger : tired ? Theme.Accent : Theme.TextDim);
        var rt = fill.rectTransform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = new Vector2(state.FatigueMax > 0 ? Mathf.Clamp01((float)(state.Fatigue / state.FatigueMax)) : 0, 1);
        rt.offsetMin = rt.offsetMax = Vector2.zero;
    }

    private void SleepButtons(RectTransform parent, List<RoadSleep> sleeps)
    {
        var row = UIKit.Node("Sleeps", parent);
        UIKit.HStack(row, 10, expandHeight: false, align: TextAnchor.UpperLeft);
        foreach (var sleep in sleeps)
        {
            var kind = sleep.Kind;
            var cell = UIKit.Node(kind, row);
            UIKit.VStack(cell, 4);
            var label = $"{sleep.Label.ToUpperInvariant()} · {Duration((long)Math.Round(sleep.Hours * 60))}{(sleep.Price > 0 ? $" · {sleep.Price:N0} ₽" : "")}";
            var button = UIKit.Button(cell, label, () => _ = Run(() => kind == "camp"
                    ? CompanionApi.RoadSleep(kind, _state?.Camp?.Together == true ? _watch : null, _meal)
                    : CompanionApi.RoadSleep(kind)),
                kind == "camp" ? ButtonStyle.Primary : ButtonStyle.Secondary, height: 40);
            button.interactable = sleep.Open;
            if (!sleep.Open && !string.IsNullOrEmpty(sleep.Reason))
            {
                UIKit.Text(cell, sleep.Reason, Theme.FontXS, Theme.Danger);
            }
            else if (kind == "camp")
            {
                UIKit.Text(cell, _state?.Camp?.Together == true ? "Under the stars, the two of you." : "Free, and you're not the only one out there.", Theme.FontXS, Theme.TextDim);
            }
        }
    }

    /// <summary>The taxi: every place it goes from here, with the fare.</summary>
    private void RenderTaxis(RoadStateResponse state)
    {
        if (state.Taxis == null || state.Taxis.Count == 0)
        {
            return;
        }

        UIKit.Rule(_body);
        var paid = state.At == null ? "from your stash" : "from what you carry";
        UIKit.Text(_body, $"Or by car, in one go: {Math.Round(state.TaxiCost.Energy)} energy and {Math.Round(state.TaxiCost.Hydration)} hydration, "
                          + $"nothing on the way, paid {paid} (you have {state.TaxiMoney:N0} ₽).", Theme.FontXS, Theme.TextDim);
        if (!string.IsNullOrEmpty(state.TaxiReason))
        {
            UIKit.Text(_body, state.TaxiReason, Theme.FontS, Theme.Danger);
        }

        var row = UIKit.Node("Taxis", _body);
        var grid = row.gameObject.AddComponent<GridLayoutGroup>();
        grid.cellSize = new Vector2(300, 40);
        grid.spacing = new Vector2(8, 8);
        UIKit.Layout(row, preferredHeight: 48 * ((state.Taxis.Count + 2) / 3));
        foreach (var taxi in state.Taxis)
        {
            var key = taxi.Place.Key;
            var label = $"{(taxi.Place.Home ? "HOME" : taxi.Place.Name.ToUpperInvariant())} · {taxi.Price:N0} ₽";
            var button = UIKit.Button(row, label, () => _ = Run(() => CompanionApi.RoadSetOut(key, true)), ButtonStyle.Secondary, height: 40);
            button.interactable = taxi.Affordable && string.IsNullOrEmpty(state.TaxiReason);
        }
    }

    /// <summary>The long way round: what it adds, when it arrives, and what scouting saw on it.</summary>
    public static string LongWayLine(RoadDetour detour)
    {
        var extra = $"+{Duration(detour.ExtraMinutes)}"
                    + (detour.Fatigue > 0 ? $" · +{Math.Round(detour.Fatigue)} tiredness" : "")
                    + $" · {Math.Round(detour.Energy)} energy, {Math.Round(detour.Hydration)} water more";
        var seen = ScoutLine(detour.Scouted)?.Replace("Scouted: ", " · on it: ") ?? "";
        return $"{extra}\narrive {detour.Arrive}{(detour.Night ? " · night" : "")}{seen}";
    }

    /// <summary>With scouting, what is on a road, in a few words; null without.</summary>
    public static string ScoutLine(string scouted) => scouted switch
    {
        null => null,
        "quiet" => "Scouted: quiet",
        "post" => "Scouted: a Fence post",
        "btr" => "Scouted: the BTR",
        "pmc" => "Scouted: friendly PMCs",
        "trouble" => "Scouted: trouble",
        "find" => "Scouted: something left behind",
        "trader" => "Scouted: a trader's people",
        "local" => "Scouted: locals",
        "friend" => "Scouted: a friend",
        "radio" => "Scouted: Rhea on the net",
        "camp" => "Scouted: a camp",
        "rhea" => "Scouted: nothing to worry about",
        _ => "Scouted: something",
    };

    /// <summary>What helps on the road: earned perks first, then what the hideout, Fence and the story could still give.</summary>
    private void RenderPerks()
    {
        UIKit.DestroyChildren(_body);
        var heading = UIKit.Text(_body, "ON YOUR SIDE", Theme.FontM, Theme.AccentBright, style: FontStyles.UpperCase);
        heading.characterSpacing = 2f;
        UIKit.Text(_body, "What makes the road easier. Build up the hideout, earn Fence's trust, and see Rhea's story through.",
            Theme.FontXS, Theme.TextDim);
        UIKit.Rule(_body);
        var list = UIKit.Node("Perks", _body);
        UIKit.VStack(list, 10);
        foreach (var perk in _state.Perks.OrderBy(p => p.Earned ? 0 : 1))
        {
            var block = UIKit.Node(perk.Id, list);
            UIKit.VStack(block, 2);
            var tag = perk.Earned
                ? $"<color=#{Theme.ToHex(Theme.Good)}>ON YOUR SIDE</color>"
                : $"<color=#{Theme.ToHex(Theme.TextDim)}>needs {perk.Needs}</color>";
            UIKit.Text(block, $"{perk.Name.ToUpperInvariant()}   {tag}", Theme.FontXS, perk.Earned ? Theme.AccentBright : Theme.Text);
            UIKit.Text(block, perk.Blurb, Theme.FontXS, Theme.TextDim);
        }

        UIKit.Button(_body, "BACK", Render, ButtonStyle.Secondary, height: 40);
        Fitted();
    }

    private void RenderCard(RoadCard card, long money)
    {
        _route.text = $"{card.From.Name} → {card.To.Name}";

        // On top, what is there: the card's own picture, or where the road goes with the trader met there
        var trader = card.Kind == "post" ? card.Post?.Trader ?? Travel.State?.PostTrader
            : card.Kind == "btr" ? RoadPictures.BtrTrader
            : card.Kind == "taxi" ? RoadPictures.FenceTrader
            : card.Trader;
        Picture(KindLabel(card.Kind), card.Picture, card.To, trader);

        var heading = UIKit.Text(_body, card.Title, Theme.FontM, Theme.AccentBright, style: FontStyles.UpperCase);
        heading.characterSpacing = 2f;
        if (!string.IsNullOrEmpty(card.SetOut))
        {
            UIKit.Text(_body, card.SetOut, Theme.FontXS, Theme.TextDim);
        }

        if (!string.IsNullOrEmpty(card.Night))
        {
            UIKit.Text(_body, card.Night, Theme.FontXS, Theme.AccentBright, style: FontStyles.Italic);
        }

        if (!string.IsNullOrEmpty(card.Text))
        {
            var text = UIKit.Text(_body, card.Text, Theme.FontS, Theme.Text);
            text.lineSpacing = 8f;
        }

        if (!string.IsNullOrEmpty(card.Her))
        {
            var her = UIKit.Text(_body, card.Her, Theme.FontS, Theme.AccentBright);
            her.lineSpacing = 8f;
        }

        foreach (var result in card.Results ?? new List<RoadResult>())
        {
            UIKit.Text(_body, result.Text, Theme.FontS, result.Bad ? Theme.Danger : Theme.Good);
        }

        if (card.Post != null)
        {
            RenderPost(_body, card.Post, money);
        }

        if (card.Over)
        {
            var go = card.Camp ? "MORNING ›"
                : card.TurnedBack ? $"BACK TO {card.From.Name.ToUpperInvariant()}" : card.To.Home ? "GO ON HOME" : $"GO ON TO {card.To.Name.ToUpperInvariant()}";
            UIKit.Button(_body, go, () => _ = Run(CompanionApi.RoadFinish), ButtonStyle.Primary, height: 46);
            return;
        }

        UIKit.Rule(_body);
        var choices = UIKit.Node("Choices", _body);
        UIKit.VStack(choices, 8);
        foreach (var choice in card.Choices)
        {
            var label = choice.Pay > 0 ? $"›  {choice.Text}   ({choice.Pay:N0} ₽)" : $"›  {choice.Text}";
            if (!choice.Affordable && !string.IsNullOrEmpty(choice.Wants) && choice.Pay <= 0)
            {
                label += $"   (you have no {choice.Wants})";
            }
            var picked = choice;
            var button = UIKit.Button(choices, label, () =>
            {
                if (picked.Ride != null)
                {
                    RenderRide(choices, picked);
                }
                else
                {
                    _ = Run(() => CompanionApi.RoadChoose(picked.Index, null));
                }
            }, ButtonStyle.Secondary, height: 44);
            button.interactable = choice.Affordable;
            if (button.transform.Find("Label")?.GetComponent<TextMeshProUGUI>() is { } text)
            {
                text.alignment = TextAlignmentOptions.MidlineLeft;
                text.fontStyle = FontStyles.Normal;
                text.characterSpacing = 1f;
            }
        }
    }

    /// <summary>The picture strip on top of the page.</summary>
    private void Picture(string tag, string picture, RoadPlace place, string trader, float height = 300)
    {
        var strip = RoadPicture.Create(_body, height);
        strip.Tag(tag);
        strip.Show(picture, place, trader);
    }

    /// <summary>A ride: the choices make way for the places it can go to.</summary>
    private void RenderRide(RectTransform choices, RoadChoice ride)
    {
        UIKit.DestroyChildren(choices);
        UIKit.Text(choices, $"Where to? ({ride.Pay:N0} ₽)", Theme.FontS, Theme.TextDim);
        var row = UIKit.Node("Ride", choices);
        UIKit.HStack(row, 8, expandHeight: false, align: TextAnchor.MiddleLeft);
        foreach (var place in ride.Ride)
        {
            var key = place.Key;
            UIKit.Button(row, place.Home ? "HOME" : place.Name.ToUpperInvariant(), () => _ = Run(() => CompanionApi.RoadChoose(ride.Index, key)),
                ButtonStyle.Secondary, height: 40);
        }

        UIKit.Button(choices, "Not that", Render, ButtonStyle.Ghost, height: 36);
    }

    /// <summary>The post: energy and hydration as bars, a rest that fills both, and the post's shop.</summary>
    private void RenderPost(RectTransform side, RoadPost post, long money)
    {
        var bars = UIKit.Node("Bars", side);
        UIKit.HStack(bars, 16, expandHeight: false);
        Bar(bars, "ENERGY", post.Energy, post.EnergyMax);
        Bar(bars, "HYDRATION", post.Hydration, post.HydrationMax);

        var actions = UIKit.Node("PostActions", side);
        UIKit.HStack(actions, 10, expandHeight: false, align: TextAnchor.MiddleLeft);
        var rest = UIKit.Button(actions, post.RestPrice > 0 ? $"EAT, DRINK AND REST  ({post.RestPrice:N0} ₽)" : "RESTED",
            () => _ = Run(CompanionApi.RoadRest), ButtonStyle.Primary, height: 42);
        rest.interactable = post.RestPrice > 0 && money >= post.RestPrice;
        UIKit.Button(actions, "ITEMS FOR SALE", () => OpenShop(post.Trader), ButtonStyle.Secondary, height: 42);
        if (_state?.Sleeps is { Count: > 0 } sleeps)
        {
            SleepButtons(side, sleeps);
        }
    }

    private static void Bar(RectTransform parent, string label, double value, double max)
    {
        var cell = UIKit.Node(label, parent);
        UIKit.VStack(cell, 4);
        UIKit.Layout(cell, flexibleWidth: 1);
        UIKit.Text(cell, $"{label}  {Math.Round(value)}/{Math.Round(max)}", Theme.FontXS, Theme.TextDim, wrap: false);
        var track = UIKit.Box(cell, "Track", Theme.InputBg);
        UIKit.Layout(track, preferredHeight: 10, minHeight: 10);
        var fill = UIKit.Box(track.transform, "Fill", value >= max ? Theme.Good : Theme.Accent);
        var rt = fill.rectTransform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = new Vector2(max > 0 ? Mathf.Clamp01((float)(value / max)) : 0, 1);
        rt.offsetMin = rt.offsetMax = Vector2.zero;
    }

    private void RenderArrived(RoadStateResponse state)
    {
        _route.text = "";
        Picture(state.Arrived.Home ? "Home" : "Arrived", null, state.Arrived, null);
        var where = state.Arrived.Home ? "You're home." : $"You've arrived at {state.Arrived.Name}.";
        UIKit.Text(_body, where, Theme.FontL, Theme.AccentBright);
        Elapsed(state, "on the road");
        UIKit.Text(_body, state.Arrived.Home ? "The hideout, the stash and the flea market are yours again."
            : "Its traders are open to you.", Theme.FontS, Theme.TextDim);
        HerScene(state);
        UIKit.Button(_body, RoadMap.Live ? "BACK TO THE MAP" : "CLOSE", Close, ButtonStyle.Primary, height: 46);
    }

    /// <summary>After a night in a camp or a bed: where, the clock running on, and back to the road.</summary>
    private void RenderWoke(RoadStateResponse state)
    {
        _route.text = "";
        Picture("Morning", null, state.Here, null);
        UIKit.Text(_body, $"You wake at {state.AtName}.", Theme.FontL, Theme.AccentBright);
        Elapsed(state, null);
        UIKit.Text(_body, $"Tiredness {Math.Round(state.Fatigue)}/{Math.Round(state.FatigueMax)}.", Theme.FontS, Theme.TextDim);
        if (state.Camp?.Earned is { Count: > 0 } earned)
        {
            UIKit.Text(_body, $"For your next raid: {string.Join(" · ", earned.Select(c => c.Name))}", Theme.FontM, Theme.Good, TextAlignmentOptions.Center);
            foreach (var condition in earned)
            {
                UIKit.Text(_body, condition.Blurb, Theme.FontXS, Theme.TextDim, TextAlignmentOptions.Center);
            }
        }

        UIKit.Button(_body, "BACK TO THE ROAD", () =>
        {
            _state.Slept = 0;
            _state.ArrivedAt = null;
            _page = Page.Where;
            _meal = null;
            Render();
        }, ButtonStyle.Primary, height: 46);
    }

    /// <summary>The clock running from when it began to now, and how long it was: "2 h 40 on the road, 8 h of it asleep".</summary>
    private void Elapsed(RoadStateResponse state, string what)
    {
        if (state.DepartedAt is not { } from || state.ArrivedAt is not { } to)
        {
            return;
        }

        ClockRoll(from, to);
        var spent = Duration(to - from);
        var line = what == null ? $"Slept {spent}."
            : state.Slept > 0 ? $"{spent} {what}, {Duration(state.Slept)} of it asleep at the post."
            : $"{spent} {what}.";
        var nightFell = what != null && Clock(from) is var start && Clock(to) is var end && !start.Night && end.Night;
        UIKit.Text(_body, line + (nightFell ? " Night fell on the way." : ""), Theme.FontS, Theme.Text, TextAlignmentOptions.Center);
        if (what != null && !string.IsNullOrEmpty(state.NightLine))
        {
            UIKit.Text(_body, state.NightLine, Theme.FontXS, Theme.AccentBright, TextAlignmentOptions.Center, style: FontStyles.Italic);
        }
    }

    /// <summary>Whether a moment falls in the night (21:00 to 05:00, as the server's night roads count it).</summary>
    private static (bool Night, int Minute) Clock(long minutes)
    {
        var inDay = (int)(((minutes % 1440) + 1440) % 1440);
        return (inDay >= 21 * 60 || inDay < 5 * 60, inDay);
    }

    private static string KindLabel(string kind) => kind switch
    {
        "post" => "Fence post",
        "btr" => "BTR",
        "pmc" => "Friendly PMCs",
        "trouble" => "Trouble",
        "taxi" => "Taxi",
        "find" => "Something left behind",
        "trader" => "A trader's people",
        "local" => "Locals",
        "friend" => "A friend",
        "radio" => "On the net",
        "camp" => "Camp",
        "rhea" => "The two of you",
        _ => "The road",
    };

    private void OpenShop(string trader)
    {
        var problem = RoadGame.OpenTrader(trader);
        if (problem != null)
        {
            _toast.Show(problem, error: true);
            return;
        }

        _reopenAfterTrade = true;
        _canvasRoot.SetActive(false);
        _closedFrame = Time.frameCount;
    }
}

/// <summary>
/// What the road changes in the game's own copy of the profile while in the menus: items (paid,
/// given), traders switched on and off, energy and hydration after a rest; and the post's shop.
/// The server sends its changes in the game's item event format, and they are handed to the game's
/// own profile updater, which is what a trade does.
/// </summary>
public static class RoadGame
{
    private static readonly FieldInfo UpdatersField = AccessTools.Field(typeof(ClientBackendSession), "_profileUpdaters");

    private static object Menu => AccessTools.Field(ClientAppUtils.GetMainApp().GetType(), "_menuOperation")?.GetValue(ClientAppUtils.GetMainApp());

    private static MainMenuShowOperation MenuOperation => Menu as MainMenuShowOperation;

    /// <summary>The player's profile as the menus hold it; null outside the menus.</summary>
    internal static Profile Profile => MenuOperation?.iEftSession?.Profile;

    /// <summary>The menus' session; null outside the menus.</summary>
    internal static IEftSession Session => MenuOperation?.iEftSession;

    /// <summary>The game holds inventory changes for a while before sending them; send them first, so the server sees what the player has.</summary>
    public static async Task Flush()
    {
        if (MenuOperation?.iEftSession is { } session)
        {
            await session.FlushOperationQueue();
        }
    }

    public static void Apply(RoadStateResponse state)
    {
        if (state.Changes != null)
        {
            ApplyChanges(state.Changes);

            // A trader screen drawn before the traders changed would keep its old cards: close it, it opens fresh
            if (state.Changes["traderRelations"] != null)
            {
                CloseTraderScreen();
            }
        }

        if (state.Health)
        {
            SetBars(state.Energy, state.Hydration);
            SetLimbs(state.Limbs);
        }

        // Where the player is and whether a road is under way: the taskbar line and the trade screen follow it
        Travel.Refresh();
    }

    /// <summary>Hands the server's changes (the game's item event format: items, traders) to the game's own profile updater.</summary>
    internal static void ApplyChanges(JObject changes)
    {
        var menu = MenuOperation;
        var session = menu?.iEftSession as ClientBackendSession;
        var profile = session?.Profile;
        if (profile == null || UpdatersField?.GetValue(session) is not Dictionary<string, IProfileUpdatesHandler> updaters
            || !updaters.TryGetValue(profile.Id, out var updater) || updater is not ProfileUpdatesHandler handler)
        {
            CompanionsPlugin.Log.LogWarning("Road: the game's profile updater isn't there; the changes show after the next raid.");
            return;
        }

        if (changes["traderRelations"] is JObject traders)
        {
            handler.ApplyTradersChanges(traders.ToString().ParseJsonTo<Dictionary<string, TraderData>>());
        }

        if (changes["items"] is JObject items)
        {
            var stash = items.ToString().ParseJsonTo<StashChangesResponse>();
            var all = profile.Inventory.GetPlayerItems().ToList();
            handler.ManageDeletedItems(all, stash.del);
            handler.ManageChangedItems(all, stash.change);
            handler.ManageNewItems(stash.@new);
        }

        CompanionsPlugin.Log.LogInfo("Road: changes applied");
    }

    /// <summary>After a rest the server's energy and hydration are full: the game's bars are filled the way its treatment screen does it.</summary>
    /// <summary>The game's energy and hydration set to the server's numbers, the way its treatment screen changes them.</summary>
    private static void SetBars(double energy, double hydration)
    {
        if (MenuOperation?._healthController is not OfflineHealthController health)
        {
            return;
        }

        health.ChangeEnergy((float)energy - health.Energy.Current);
        health.ChangeHydration((float)hydration - health.Hydration.Current);
    }

    /// <summary>
    /// The game's body parts set to the server's numbers after a wound or a patch-up on the road, and a
    /// fracture added or set the way the game itself does it in the menus.
    /// </summary>
    private static void SetLimbs(List<RoadLimb> limbs)
    {
        if (limbs == null || MenuOperation?._healthController is not OfflineHealthController health)
        {
            return;
        }

        foreach (var limb in limbs)
        {
            if (!Enum.TryParse<EBodyPart>(limb.Part, out var part) || !health.BodyState.ContainsKey(part))
            {
                continue;
            }

            var now = health.GetBodyPartHealth(part).Current;
            if (Math.Abs(limb.Current - now) >= 0.5f)
            {
                health.ChangeHealth(part, (float)limb.Current - now, default);
            }

            var broken = health.FindActiveEffect<OfflineHealthController.Fracture>(part);
            if (limb.Fracture && broken == null)
            {
                health.DoFracture(part);
            }
            else if (!limb.Fracture && broken != null)
            {
                broken.Remove();
            }
        }
    }

    /// <summary>Closes the game's trader screen when it is the one on screen.</summary>
    private static void CloseTraderScreen()
    {
        try
        {
            var manager = EftScreenManager.Instance;
            var current = (object)manager.CurrentScreenController
                          ?? AccessTools.Property(manager.GetType(), "CurrentBaseScreenController")?.GetValue(manager);
            if (current is TraderScreensGroup.TraderScreenController trader)
            {
                trader.CloseScreen();
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"Road: couldn't close the trader screen: {ex.Message}");
        }
    }

    /// <summary>Opens the game's trade screen on one trader, as the game does from a trader's dialog. Null when it opened.</summary>
    public static string OpenTrader(string traderId)
    {
        var menu = MenuOperation;
        var session = menu?.iEftSession;
        var trader = session?.Traders.FirstOrDefault(t => t.Id == traderId);
        if (trader == null)
        {
            return "The post's trader isn't loaded. Restart the game once.";
        }

        if (!trader.Info.Available)
        {
            return "The post isn't open to you right now.";
        }

        new TraderScreensGroup.TraderScreenController(trader, new[] { trader }, session.Profile, menu.InventoryController, menu._healthController,
            menu._questController, menu.achievementsController, session).ShowScreen(EScreenState.Queued);
        return null;
    }
}
