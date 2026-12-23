using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SPTCompanions.Client.Net;
using SPTCompanions.Client.Util;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SPTCompanions.Client.UI;

/// <summary>
/// The Companions screen: her portrait and dossier on the left, and TALK / PROFILE / LOOT RUNS on
/// the right (PROFILE is the player's own). Built once, then shown and hidden.
/// </summary>
public class CompanionScreen : MonoBehaviour
{
    private enum Tab
    {
        Talk,
        Profile,
        Runs,
    }

    public static CompanionScreen Instance { get; private set; }

    public static bool IsOpen => Instance != null && Instance._canvasRoot != null && Instance._canvasRoot.activeSelf;

    /// <summary>
    /// True while open and for a frame after closing, so the Escape that closes this screen isn't
    /// also handled by the game screen underneath (e.g. backing out of the stash).
    /// </summary>
    public static bool BlocksInput => IsOpen || Time.frameCount - _closedFrame <= 1;

    private static float _lastOpenTime = -10f;
    private static int _closedFrame = -10;
    private static string _openTo;
    private static bool _openToRuns;

    private GameObject _canvasRoot;
    private TextMeshProUGUI _statusText;
    private Image _statusDot;

    private GameObject _dossier;
    private GameObject _dossierEmpty;
    private PortraitView _dossierPortrait;
    private TextMeshProUGUI _dossierName;
    private TextMeshProUGUI _dossierCallsign;
    private TextMeshProUGUI _dossierTagline;
    private TextMeshProUGUI _dossierTraits;

    private GameObject _main;
    private GameObject _mainEmpty;
    private Button _talkTab;
    private Button _profileTab;
    private Button _runsTab;
    private Image _talkUnderline;
    private Image _profileUnderline;
    private Image _runsUnderline;
    private Tab _tab = Tab.Talk;

    private ChatView _chat;
    private ProfileView _profile;
    private RunsView _runs;
    private PortraitPicker _picker;
    private Toast _toast;

    private BootstrapResponse _boot;
    private string _selectedId;
    private int _selectToken;

    public Modal Modal { get; private set; }

    /// <summary>Full record of the selected companion, as last loaded/saved.</summary>
    public Companion Current { get; private set; }

    public Texture2D CurrentPortrait => Current == null ? null : PortraitCache.Peek(Current.Id, EffectiveVersion(Current));

    public string PlayerName => _boot?.PlayerName;

    /// <summary>True while the screen is open as the radio (the player away from home): only her chat.</summary>
    public bool Radio { get; private set; }

    /// <summary>She is out with the player on this trip: the chat is in person, away from the hideout.</summary>
    public bool Together { get; private set; }

    public static void Open()
    {
        if (IsOpen || Time.unscaledTime - _lastOpenTime < 0.3f)
        {
            return;
        }

        // Travel: she is at the hideout, and so is this screen, except for the radio once they have one
        if (!Patches.Travel.CompanionsOpen)
        {
            EFT.Communications.NotificationManager.DisplayWarningNotification(Patches.Travel.AwayLine);
            return;
        }

        _lastOpenTime = Time.unscaledTime;
        try
        {
            if (Instance == null)
            {
                var go = new GameObject("CompanionsScreen");
                DontDestroyOnLoad(go);
                Instance = go.AddComponent<CompanionScreen>();
                Instance.Build();
            }

            Instance.Show();
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Failed to open Companions: {ex}");
        }
    }

    /// <summary>Opens the screen on one companion's conversation, whoever was selected last time.</summary>
    public static void OpenTo(string companionId)
    {
        _openTo = companionId;
        Open();
        _openTo = null;
    }

    /// <summary>Opens the screen on one companion's Loot Runs page.</summary>
    public static void OpenToRuns(string companionId)
    {
        _openToRuns = true;
        OpenTo(companionId);
        _openToRuns = false;
    }

    public static void Close(bool force = false)
    {
        if (Instance != null)
        {
            Instance.RequestClose(force);
        }
    }

    // ---------- lifecycle ----------

    private void Show()
    {
        _canvasRoot.SetActive(true);
        if (_openTo != null)
        {
            _tab = _openToRuns ? Tab.Runs : Tab.Talk;
        }

        // Away from home only her chat is there, as the radio. With her out on the trip with the player they talk in person, and her runs page says she is with them
        Together = Patches.Travel.Together;
        Radio = Patches.Travel.RadioOpen && !Together;
        _profileTab.gameObject.SetActive(!Radio && !Patches.Travel.Away);
        _runsTab.gameObject.SetActive(!Radio);
        if (Radio || (Patches.Travel.Away && _tab == Tab.Profile))
        {
            _tab = Tab.Talk;
        }

        Refresh(_openTo ?? _selectedId);
    }

    /// <summary>
    /// After she was sent home from a trip: away with no radio the screen shuts (she is at the hideout, and
    /// so is it); otherwise it shows again as things now stand (the radio, or home).
    /// </summary>
    public void AfterSentHome()
    {
        if (!Patches.Travel.CompanionsOpen)
        {
            RequestClose(true);
            return;
        }

        Show();
    }

    private void RequestClose(bool force)
    {
        if (!force && _profile.IsDirty)
        {
            Modal.Show("Unsaved changes", "Discard the changes to your profile?", 560,
                ("Keep editing", ButtonStyle.Ghost, null),
                ("Discard", ButtonStyle.Danger, () =>
                {
                    _profile.Discard();
                    RequestClose(true);
                }));
            return;
        }

        Modal.Hide();
        _canvasRoot.SetActive(false);
        _closedFrame = Time.frameCount;
        Patches.RoadMap.ChatClosed();
        RoadScreen.ChatClosed();
    }

    private void Update()
    {
        if (!IsOpen)
        {
            return;
        }

        _chat.Tick();

        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (Modal.IsOpen)
            {
                Modal.Hide();
            }
            else
            {
                RequestClose(false);
            }
        }
    }

    // ---------- data ----------

    private async void Refresh(string preferId)
    {
        try
        {
            _boot = await CompanionApi.Bootstrap();
        }
        catch (ApiException ex)
        {
            SetStatus(false, ex.Message);
            ShowToast(ex.Message, error: true);
            return;
        }

        SetStatus(_boot.Status?.AiConfigured ?? false,
            _boot.Status?.AiConfigured == true
                ? $"AI online  |  {_boot.Status.Model}  |  {_boot.Status.Provider}"
                : _boot.Status?.Problem ?? "AI not configured");
        _chat.UpdateStatus(_boot.Status);
        if (!_profile.IsDirty)
        {
            _profile.Load(_boot.Player, _boot.Nickname);
        }

        // She is the one companion; the server makes her the active one
        var target = _boot.Companions.Any(c => c.Id == preferId) ? preferId
            : _boot.Companions.Any(c => c.Id == _boot.ActiveCompanionId) ? _boot.ActiveCompanionId
            : _boot.Companions.FirstOrDefault()?.Id;

        if (target == null)
        {
            ShowEmpty();
        }
        else
        {
            LoadCompanion(target);
        }
    }

    private async void LoadCompanion(string id)
    {
        var token = ++_selectToken;
        _selectedId = id;
        try
        {
            var response = await CompanionApi.Get(id);
            if (token != _selectToken)
            {
                return;
            }

            Current = response.Companion;
            _dossier.SetActive(true);
            _dossierEmpty.SetActive(false);
            _main.SetActive(true);
            _mainEmpty.SetActive(false);
            RenderDossier();
            _chat.Load(Current);
            _runs.Load(Current);
            SetTab(_tab);
            LoadPortrait(Current);
        }
        catch (ApiException ex)
        {
            ShowToast(ex.Message, error: true);
        }
    }

    /// <summary>Re-fetches the selected companion (e.g. after memory was wiped).</summary>
    public void ReloadCurrent()
    {
        if (_selectedId != null)
        {
            LoadCompanion(_selectedId);
        }
    }

    // ---------- portraits ----------

    private static int EffectiveVersion(Companion c) => c?.PortraitFile == null ? 0 : c.PortraitVersion;

    private async void LoadPortrait(Companion companion)
    {
        var version = EffectiveVersion(companion);
        var texture = await PortraitCache.Get(companion.Id, version);
        if (Current == null || Current.Id != companion.Id)
        {
            return;
        }

        ApplyPortrait(companion.Id, texture);
    }

    private void ApplyPortrait(string companionId, Texture2D texture)
    {
        if (Current != null && Current.Id == companionId)
        {
            _dossierPortrait.Set(texture, Current.Name);
            _chat.RefreshAvatars(texture);
        }
    }

    public void OpenPortraitPicker()
    {
        if (Current != null)
        {
            _picker.Open(Current);
        }
    }

    /// <summary>Called by the picker after a successful upload or removal.</summary>
    public void OnPortraitChanged(string companionId, int version, Texture2D texture)
    {
        if (Current != null && Current.Id == companionId)
        {
            Current.PortraitVersion = version;
            Current.PortraitFile = texture != null ? "set" : null;
        }

        var summary = _boot?.Companions.FirstOrDefault(c => c.Id == companionId);
        if (summary != null)
        {
            summary.PortraitVersion = texture != null ? version : 0;
        }

        PortraitCache.Store(companionId, texture != null ? version : 0, texture);
        ApplyPortrait(companionId, texture);
    }

    /// <summary>
    /// The server moved a portrait on by itself (a story character dressed for a loot run, or back
    /// from one): picks up the new picture everywhere it shows.
    /// </summary>
    public async void OnPortraitVersion(string companionId, int version)
    {
        var changed = false;
        if (Current != null && Current.Id == companionId && Current.PortraitFile != null && Current.PortraitVersion != version)
        {
            Current.PortraitVersion = version;
            changed = true;
        }

        var summary = _boot?.Companions.FirstOrDefault(c => c.Id == companionId);
        if (summary != null && summary.PortraitVersion > 0 && summary.PortraitVersion != version)
        {
            summary.PortraitVersion = version;
            changed = true;
        }

        if (!changed || version <= 0)
        {
            return;
        }

        var texture = await PortraitCache.Get(companionId, version);
        if (texture != null)
        {
            ApplyPortrait(companionId, texture);
        }
    }

    // ---------- rendering ----------

    private void RenderDossier()
    {
        if (Current == null)
        {
            return;
        }

        _dossierName.text = Current.Name;
        _dossierCallsign.text = string.IsNullOrWhiteSpace(Current.Callsign) ? "" : $"\"{Current.Callsign.ToUpperInvariant()}\"";
        _dossierCallsign.gameObject.SetActive(!string.IsNullOrWhiteSpace(Current.Callsign));
        _dossierTagline.text = Current.Tagline;
        _dossierTagline.gameObject.SetActive(!string.IsNullOrWhiteSpace(Current.Tagline));

        var labels = (Current.Traits ?? new List<string>())
            .Select(id => _boot?.Traits.FirstOrDefault(t => t.Id == id)?.Label)
            .Where(l => !string.IsNullOrEmpty(l))
            .ToList();
        _dossierTraits.text = labels.Count > 0
            ? string.Join($"  <color=#{Theme.ToHex(Theme.AccentDim)}>/</color>  ", labels).ToUpperInvariant()
            : $"<color=#{Theme.ToHex(Theme.TextFaint)}>NO TRAITS YET</color>";

        _dossierPortrait.Set(CurrentPortrait, Current.Name);
    }

    private void ShowEmpty()
    {
        Current = null;
        _selectedId = null;
        _dossier.SetActive(false);
        _dossierEmpty.SetActive(true);
        _main.SetActive(false);
        _mainEmpty.SetActive(true);
    }

    private void SetTab(Tab tab)
    {
        _tab = tab = Radio ? Tab.Talk : tab;
        _chat.Root.SetActive(tab == Tab.Talk);
        _profile.Root.SetActive(tab == Tab.Profile);
        _runs.Root.SetActive(tab == Tab.Runs);
        _talkUnderline.enabled = tab == Tab.Talk;
        _profileUnderline.enabled = tab == Tab.Profile;
        _runsUnderline.enabled = tab == Tab.Runs;
        _talkTab.GetComponentInChildren<TextMeshProUGUI>().color = tab == Tab.Talk ? Theme.AccentBright : Theme.TextDim;
        _profileTab.GetComponentInChildren<TextMeshProUGUI>().color = tab == Tab.Profile ? Theme.AccentBright : Theme.TextDim;
        _runsTab.GetComponentInChildren<TextMeshProUGUI>().color = tab == Tab.Runs ? Theme.AccentBright : Theme.TextDim;

        if (!IsOpen)
        {
            return;
        }

        if (tab == Tab.Talk)
        {
            _chat.FocusInput();
        }
    }

    /// <summary>The Loot Runs tab is only there for a character who has runs.</summary>
    public void ShowRunsTab(bool available)
    {
        _runsTab.gameObject.SetActive(available && !Radio);
        if (!available && _tab == Tab.Runs)
        {
            SetTab(Tab.Talk);
        }
    }

    private void SetStatus(bool ok, string text)
    {
        _statusDot.color = ok ? Theme.Good : Theme.Danger;
        _statusText.text = text;
    }

    public void ShowToast(string message, bool error = false) => _toast.Show(message, error);

    /// <summary>The player saved their profile: the name she uses for them may have changed, so the chat is drawn again.</summary>
    public void OnPlayerSaved(PlayerProfile player, string playerName)
    {
        if (_boot != null)
        {
            _boot.Player = player;
            _boot.PlayerName = playerName;
        }

        if (Current != null)
        {
            _chat.Load(Current);
        }
    }

    // ---------- construction ----------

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

        var backdrop = UIKit.Box(canvasRt, "Backdrop", Theme.Backdrop, raycast: true);
        UIKit.Stretch(backdrop.rectTransform);

        var window = UIKit.Box(canvasRt, "Window", Theme.Panel, raycast: true);
        UIKit.Stretch(window.rectTransform, 56, 40, 56, 40);
        UIKit.Border(window, Theme.Border);
        UIKit.VStack(window, 0);

        BuildHeader(window.transform);
        UIKit.Rule(window.transform, Theme.Border);

        var body = UIKit.Node("Body", window.transform);
        UIKit.HStack(body, 0, null, controlWidth: true, controlHeight: true, expandWidth: false, expandHeight: true);
        UIKit.Layout(body, flexibleHeight: 1, flexibleWidth: 1);

        BuildDossier(body);
        VerticalRule(body);
        BuildMain(body);

        Modal = new Modal();
        Modal.Build(canvasRt);
        _picker = new PortraitPicker(this);
        _toast = new Toast();
        _toast.Build(canvasRt, this);

        SetTab(Tab.Talk);
        _canvasRoot.SetActive(false);
    }

    private void BuildHeader(Transform parent)
    {
        var header = UIKit.Node("Header", parent);
        UIKit.HStack(header, 16, UIKit.Pad(32, 24, 0, 0), expandHeight: false);
        UIKit.Layout(header, minHeight: 76, preferredHeight: 76);

        var titles = UIKit.Node("Titles", header);
        UIKit.VStack(titles, 4, null, align: TextAnchor.MiddleLeft);
        var title = UIKit.Text(titles, "COMPANIONS", Theme.FontL, Theme.AccentBright, wrap: false);
        title.characterSpacing = 10f;

        var status = UIKit.Node("Status", titles);
        UIKit.HStack(status, 8, null, controlWidth: true, controlHeight: true, expandHeight: false);
        _statusDot = UIKit.Box(status, "Dot", Theme.TextFaint);
        UIKit.Layout(_statusDot, 8, 8, 8, 8, 0, 0);
        _statusText = UIKit.Text(status, "Connecting...", Theme.FontXS, Theme.TextDim, wrap: false);

        UIKit.Spacer(header);
        UIKit.Button(header, "Close", () => RequestClose(false), ButtonStyle.Ghost, height: 40);
    }

    private void BuildDossier(Transform parent)
    {
        var column = UIKit.Node("Dossier", parent);
        UIKit.Layout(column, minWidth: 400, preferredWidth: 400, flexibleHeight: 1);

        // Populated state
        var dossier = UIKit.Stretch(UIKit.Node("Content", column));
        UIKit.VStack(dossier, 10, UIKit.Pad(32, 32, 28, 24));
        _dossier = dossier.gameObject;

        var frame = UIKit.Box(dossier, "Frame", Theme.Border);
        UIKit.Layout(frame, minHeight: 448, preferredHeight: 448, flexibleWidth: 1);
        _dossierPortrait = PortraitView.Create(frame.transform, "Portrait", 64);
        UIKit.Stretch((RectTransform)_dossierPortrait.transform, 1, 1, 1, 1);

        UIKit.Button(dossier, "Change portrait", OpenPortraitPicker, ButtonStyle.Secondary, height: 38);

        var gap = UIKit.Node("Gap", dossier);
        UIKit.Layout(gap, minHeight: 4, preferredHeight: 4);

        // One line that shrinks to fit, so a long name can't push the rest of the column off the window
        _dossierName = UIKit.Text(dossier, "", Theme.FontXL, Theme.Text, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, wrap: false);
        _dossierName.enableAutoSizing = true;
        _dossierName.fontSizeMin = Theme.FontM;
        _dossierName.fontSizeMax = Theme.FontXL;
        UIKit.Layout(_dossierName, minHeight: 48, preferredHeight: 48);
        _dossierCallsign = UIKit.Text(dossier, "", Theme.FontS, Theme.Accent, wrap: false);
        _dossierCallsign.characterSpacing = 6f;
        _dossierTagline = UIKit.Text(dossier, "", Theme.FontS, Theme.TextDim);

        UIKit.Rule(dossier);
        UIKit.Caption(dossier, "Traits");
        _dossierTraits = UIKit.Text(dossier, "", Theme.FontXS, Theme.Text);
        _dossierTraits.lineSpacing = 18f;
        _dossierTraits.characterSpacing = 3f;

        UIKit.Spacer(dossier);

        // Empty state: she is seeded into every save, so this only shows when the server couldn't say so
        var empty = UIKit.Stretch(UIKit.Node("Empty", column));
        UIKit.VStack(empty, 12, UIKit.Pad(32), align: TextAnchor.MiddleCenter);
        UIKit.Text(empty, "Nobody here yet.", Theme.FontM, Theme.TextDim, TextAlignmentOptions.Center);
        _dossierEmpty = empty.gameObject;
        _dossierEmpty.SetActive(false);
    }

    private void BuildMain(Transform parent)
    {
        var column = UIKit.Node("Main", parent);
        UIKit.Layout(column, flexibleWidth: 1, flexibleHeight: 1);

        var main = UIKit.Stretch(UIKit.Node("Content", column));
        UIKit.VStack(main, 0);
        _main = main.gameObject;

        var tabs = UIKit.Node("Tabs", main);
        UIKit.HStack(tabs, 4, UIKit.Pad(20, 20, 0, 0), expandHeight: true);
        UIKit.Layout(tabs, minHeight: 60, preferredHeight: 60);
        (_talkTab, _talkUnderline) = TabButton(tabs, "Talk", () => SetTab(Tab.Talk));
        (_profileTab, _profileUnderline) = TabButton(tabs, "Profile", () => SetTab(Tab.Profile));
        (_runsTab, _runsUnderline) = TabButton(tabs, "Loot Runs", () => SetTab(Tab.Runs));
        _runsTab.gameObject.SetActive(false);
        UIKit.Rule(main);

        var pages = UIKit.Node("Pages", main);
        UIKit.Layout(pages, flexibleHeight: 1, flexibleWidth: 1);
        _chat = new ChatView(this);
        _chat.Build(pages);
        _profile = new ProfileView(this);
        _profile.Build(pages);
        _runs = new RunsView(this);
        _runs.Build(pages);

        // Empty state
        var empty = UIKit.Stretch(UIKit.Node("Empty", column));
        UIKit.VStack(empty, 18, UIKit.Pad(60), controlWidth: true, expandWidth: false, align: TextAnchor.MiddleCenter);
        var heading = UIKit.Text(empty, "Couldn't load this save's companion", Theme.FontL, Theme.AccentBright, TextAlignmentOptions.Center);
        UIKit.Layout(heading, preferredWidth: 700);
        var blurb = UIKit.Text(empty, "Close this screen and open it again. If it stays empty, the reason is in the server log.",
            Theme.FontS, Theme.TextDim, TextAlignmentOptions.Center);
        UIKit.Layout(blurb, preferredWidth: 640);
        _mainEmpty = empty.gameObject;
        _mainEmpty.SetActive(false);
    }

    private static (Button, Image) TabButton(Transform parent, string label, Action onClick)
    {
        var button = UIKit.Button(parent, label, onClick, ButtonStyle.Ghost, height: 60);
        var text = button.GetComponentInChildren<TextMeshProUGUI>();
        text.fontSize = Theme.FontM;
        text.characterSpacing = 8f;
        UIKit.FitToLabel(button);

        var underline = UIKit.Box(button.transform, "Underline", Theme.Accent);
        underline.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        var rt = underline.rectTransform;
        rt.anchorMin = new Vector2(0, 0);
        rt.anchorMax = new Vector2(1, 0);
        rt.pivot = new Vector2(0.5f, 0);
        rt.sizeDelta = new Vector2(-24, 3);
        rt.anchoredPosition = Vector2.zero;
        return (button, underline);
    }

    private static void VerticalRule(Transform parent)
    {
        var line = UIKit.Box(parent, "Rule", Theme.Border);
        UIKit.Layout(line, minWidth: 1, preferredWidth: 1, flexibleHeight: 1);
    }
}
