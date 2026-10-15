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
/// The Companions screen: roster on the left, the selected companion's dossier in the middle,
/// and TALK / PROFILE / LOOT RUNS tabs on the right. Built once, then shown and hidden.
/// </summary>
public class CompanionScreen : MonoBehaviour
{
    private enum Tab
    {
        Talk,
        Profile,
        Runs,
    }

    private class RosterItem
    {
        public Button Button;
        public Image Marker;
        public PortraitView Portrait;
        public TextMeshProUGUI Name;
        public TextMeshProUGUI Sub;
    }

    private const string NewRecruitPersonality =
        "{{char}} is a ... (who are they? age, nationality, what they did before the Contract Wars)\n\n" +
        "How they ended up in Tarkov, and why they stick with {{user}}:\n...\n\n" +
        "Personality, habits and quirks:\n...\n\n" +
        "Likes / dislikes / fears:\n...";

    private const string NewRecruitGreeting = "*looks up from cleaning a rifle* Took you long enough. So, what's the plan?";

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
    private RectTransform _rosterList;
    private readonly Dictionary<string, RosterItem> _rosterItems = new Dictionary<string, RosterItem>();

    private GameObject _dossier;
    private GameObject _dossierEmpty;
    private PortraitView _dossierPortrait;
    private TextMeshProUGUI _dossierName;
    private TextMeshProUGUI _dossierCallsign;
    private TextMeshProUGUI _dossierTagline;
    private TextMeshProUGUI _dossierTraits;
    private Button _makeActiveButton;
    private TextMeshProUGUI _activeBadge;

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

    public static void Open()
    {
        if (IsOpen || Time.unscaledTime - _lastOpenTime < 0.3f)
        {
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

        Refresh(_openTo ?? _selectedId);
    }

    private void RequestClose(bool force)
    {
        if (!force && _profile.IsDirty)
        {
            Modal.Show("Unsaved changes", $"Discard your changes to {Current?.Name}?", 560,
                ("Keep editing", ButtonStyle.Ghost, null),
                ("Discard", ButtonStyle.Danger, () =>
                {
                    _profile.Load(Current);
                    RequestClose(true);
                }));
            return;
        }

        Modal.Hide();
        _canvasRoot.SetActive(false);
        _closedFrame = Time.frameCount;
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
        _profile.BuildTraits(_boot.Traits);
        RenderRoster();

        var target = _boot.Companions.Any(c => c.Id == preferId) ? preferId
            : _boot.Companions.Any(c => c.Id == _boot.ActiveCompanionId) ? _boot.ActiveCompanionId
            : _boot.Companions.FirstOrDefault()?.Id;

        if (target == null)
        {
            ShowEmpty();
        }
        else
        {
            Select(target, force: true);
        }
    }

    private void Select(string id, bool force = false)
    {
        if (!force && id == _selectedId)
        {
            return;
        }

        if (!force && _profile.IsDirty)
        {
            Modal.Show("Unsaved changes", $"Discard your changes to {Current?.Name}?", 560,
                ("Keep editing", ButtonStyle.Ghost, null),
                ("Discard", ButtonStyle.Danger, () => Select(id, force: true)));
            return;
        }

        LoadCompanion(id);
    }

    private async void LoadCompanion(string id)
    {
        var token = ++_selectToken;
        _selectedId = id;
        RenderRosterSelection();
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
            _profile.Load(Current);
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

    public async Task<Companion> SaveCompanion(Companion companion)
    {
        try
        {
            var response = await CompanionApi.Save(companion);
            Current = response.Companion;
            UpdateSummary(Current);
            RenderDossier();
            return Current;
        }
        catch (ApiException ex)
        {
            ShowToast(ex.Message, error: true);
            return null;
        }
    }

    private async void Recruit()
    {
        if (_profile.IsDirty)
        {
            Modal.Show("Unsaved changes", $"Discard your changes to {Current?.Name}?", 560,
                ("Keep editing", ButtonStyle.Ghost, null),
                ("Discard", ButtonStyle.Danger, () =>
                {
                    _profile.Load(Current);
                    Recruit();
                }));
            return;
        }

        try
        {
            var response = await CompanionApi.Save(new Companion
            {
                Name = "New Recruit",
                Personality = NewRecruitPersonality,
                Greeting = NewRecruitGreeting,
            });
            _tab = Tab.Profile;
            Refresh(response.Companion.Id);
            ShowToast("New recruit added. Fill in their profile and save.");
        }
        catch (ApiException ex)
        {
            ShowToast(ex.Message, error: true);
        }
    }

    public void ConfirmDeleteCurrent()
    {
        if (Current == null)
        {
            return;
        }

        var companion = Current;
        Modal.Show($"Dismiss {companion.Name}?",
            "This permanently deletes their profile, portrait, chat history and memories.", 600,
            ("Cancel", ButtonStyle.Ghost, null),
            ("Dismiss", ButtonStyle.Danger, async () =>
            {
                try
                {
                    await CompanionApi.Delete(companion.Id);
                    _profile.Load(null);
                    _selectedId = null;
                    Current = null;
                    ShowToast($"{companion.Name} has left.");
                    Refresh(null);
                }
                catch (ApiException ex)
                {
                    ShowToast(ex.Message, error: true);
                }
            }));
    }

    private async void MakeActive()
    {
        if (Current == null)
        {
            return;
        }

        try
        {
            await CompanionApi.SetActive(Current.Id);
            _boot.ActiveCompanionId = Current.Id;
            RenderDossier();
            RenderRosterSelection();
            ShowToast($"{Current.Name} is now your active companion.");
        }
        catch (ApiException ex)
        {
            ShowToast(ex.Message, error: true);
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

        if (_rosterItems.TryGetValue(companionId, out var item))
        {
            var name = _boot?.Companions.FirstOrDefault(c => c.Id == companionId)?.Name;
            item.Portrait.Set(texture, name);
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

    private void RenderRoster()
    {
        UIKit.DestroyChildren(_rosterList);
        _rosterItems.Clear();
        foreach (var summary in _boot.Companions)
        {
            _rosterItems[summary.Id] = BuildRosterItem(summary);
            LoadRosterPortrait(summary);
        }

        RenderRosterSelection();
    }

    private async void LoadRosterPortrait(CompanionSummary summary)
    {
        var texture = await PortraitCache.Get(summary.Id, summary.PortraitVersion);
        if (_rosterItems.TryGetValue(summary.Id, out var item) && item.Portrait != null)
        {
            item.Portrait.Set(texture, summary.Name);
        }
    }

    private RosterItem BuildRosterItem(CompanionSummary summary)
    {
        var id = summary.Id;
        var button = UIKit.Button(_rosterList, "", () => Select(id), ButtonStyle.Ghost, height: 72);
        UnityEngine.Object.DestroyImmediate(button.transform.Find("Label").gameObject); // custom content instead
        UIKit.HStack(button, 12, UIKit.Pad(14, 10, 10, 10), controlHeight: true, expandHeight: false);
        UIKit.Layout(button, minHeight: 72, preferredHeight: 72, flexibleWidth: 1);

        var marker = UIKit.Box(button.transform, "Marker", Theme.Accent);
        var markerLayout = marker.gameObject.AddComponent<LayoutElement>();
        markerLayout.ignoreLayout = true;
        marker.rectTransform.anchorMin = new Vector2(0, 0);
        marker.rectTransform.anchorMax = new Vector2(0, 1);
        marker.rectTransform.pivot = new Vector2(0, 0.5f);
        marker.rectTransform.sizeDelta = new Vector2(3, 0);
        marker.rectTransform.anchoredPosition = Vector2.zero;

        var portrait = PortraitView.Create(button.transform, "Portrait", 18);
        UIKit.Layout(portrait, 52, 52, 52, 52, 0, 0);
        portrait.Set(PortraitCache.Peek(id, summary.PortraitVersion), summary.Name);

        var text = UIKit.Node("Text", button.transform);
        UIKit.VStack(text, 2, null, align: TextAnchor.MiddleLeft);
        UIKit.Layout(text, flexibleWidth: 1);
        var name = UIKit.Text(text, summary.Name, Theme.FontM, Theme.Text, wrap: false);
        var sub = UIKit.Text(text, "", Theme.FontXS, Theme.TextDim, wrap: false);

        var item = new RosterItem { Button = button, Marker = marker, Portrait = portrait, Name = name, Sub = sub };
        SetSubLine(item, summary);
        return item;
    }

    /// <summary>Second line of a roster entry: an ACTIVE tag, then the callsign (or tagline).</summary>
    private void SetSubLine(RosterItem item, CompanionSummary s)
    {
        var detail = !string.IsNullOrWhiteSpace(s.Callsign) ? s.Callsign.ToUpperInvariant()
            : !string.IsNullOrWhiteSpace(s.Tagline) ? s.Tagline
            : "";
        if (s.Id == _boot?.ActiveCompanionId)
        {
            var active = $"<color=#{Theme.ToHex(Theme.Good)}>ACTIVE</color>";
            detail = detail.Length > 0 ? $"{active}   {detail}" : active;
        }

        item.Sub.text = detail;
        item.Sub.gameObject.SetActive(detail.Length > 0); // an empty line would push the name off-center
    }

    private void RenderRosterSelection()
    {
        foreach (var pair in _rosterItems)
        {
            var selected = pair.Key == _selectedId;
            pair.Value.Marker.enabled = selected;
            UIKit.ApplyStyle(pair.Value.Button, ButtonStyle.Ghost);
            if (selected)
            {
                var colors = pair.Value.Button.colors;
                colors.normalColor = Theme.PanelRaised;
                colors.selectedColor = Theme.PanelRaised;
                pair.Value.Button.colors = colors;
            }

            pair.Value.Name.color = selected ? Theme.AccentBright : Theme.Text;
            var summary = _boot?.Companions.FirstOrDefault(c => c.Id == pair.Key);
            if (summary != null)
            {
                SetSubLine(pair.Value, summary);
            }
        }
    }

    private void UpdateSummary(Companion c)
    {
        var summary = _boot?.Companions.FirstOrDefault(s => s.Id == c.Id);
        if (summary == null)
        {
            return;
        }

        summary.Name = c.Name;
        summary.Callsign = c.Callsign;
        summary.Tagline = c.Tagline;
        if (_rosterItems.TryGetValue(c.Id, out var item))
        {
            item.Name.text = c.Name;
            SetSubLine(item, summary);
        }
    }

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

        var isActive = _boot?.ActiveCompanionId == Current.Id;
        _activeBadge.gameObject.SetActive(isActive);
        _makeActiveButton.gameObject.SetActive(!isActive);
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
        _tab = tab;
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
        else if (Current != null && Current.Name == "New Recruit")
        {
            _profile.FocusName();
        }
    }

    /// <summary>The Loot Runs tab is only there for a character who has runs.</summary>
    public void ShowRunsTab(bool available)
    {
        _runsTab.gameObject.SetActive(available);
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

        BuildRoster(body);
        VerticalRule(body);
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

    private void BuildRoster(Transform parent)
    {
        var column = UIKit.Box(parent, "Roster", Theme.Hex(0x0B0D0D, 0.98f));
        UIKit.Layout(column, minWidth: 320, preferredWidth: 320, flexibleHeight: 1);
        UIKit.VStack(column, 10, UIKit.Pad(14, 14, 20, 18));

        var caption = UIKit.Caption(column.transform, "Roster");
        caption.margin = new Vector4(10, 0, 0, 4);

        var scroll = UIKit.Scroll(column.transform, out var content);
        UIKit.Layout(scroll, flexibleHeight: 1, flexibleWidth: 1);
        UIKit.VStack(content, 4, null);
        _rosterList = content;

        UIKit.Button(column.transform, "Recruit", Recruit, ButtonStyle.Primary, height: 46);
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

        _activeBadge = UIKit.Text(dossier, "ACTIVE COMPANION  |  gets raid notes in chat", Theme.FontXS, Theme.Good, wrap: true);
        _activeBadge.characterSpacing = 2f;
        _makeActiveButton = UIKit.Button(dossier, "Make active companion", MakeActive, ButtonStyle.Secondary, height: 38);

        // Empty state
        var empty = UIKit.Stretch(UIKit.Node("Empty", column));
        UIKit.VStack(empty, 12, UIKit.Pad(32), align: TextAnchor.MiddleCenter);
        UIKit.Text(empty, "No companions yet.", Theme.FontM, Theme.TextDim, TextAlignmentOptions.Center);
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
        var heading = UIKit.Text(empty, "Recruit your first companion", Theme.FontL, Theme.AccentBright, TextAlignmentOptions.Center);
        UIKit.Layout(heading, preferredWidth: 700);
        var blurb = UIKit.Text(empty,
            "Give them a name, a face and a personality. They'll remember your conversations and hear about every raid you come back from.",
            Theme.FontS, Theme.TextDim, TextAlignmentOptions.Center);
        UIKit.Layout(blurb, preferredWidth: 640);
        UIKit.Button(empty, "Recruit", Recruit, ButtonStyle.Primary, height: 48, width: 220);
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
