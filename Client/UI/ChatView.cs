using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using SPTCompanions.Client.Net;
using SPTCompanions.Client.Patches;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SPTCompanions.Client.UI;

/// <summary>The TALK tab: message history, typing indicator and the composer.</summary>
public class ChatView
{
    private const float PollSeconds = 1.0f;
    private const float GiveUpSeconds = 240f;
    private const float ComposerMinHeight = 72f;
    private const float ComposerMaxHeight = 240f;

    private readonly CompanionScreen _screen;
    private RectTransform _root;
    private ScrollRect _scroll;
    private RectTransform _content;
    private GameObject _banner;
    private Image _bannerBackground;
    private TextMeshProUGUI _bannerText;
    private GameObject _choicePanel;
    private RectTransform _choiceList;
    private GameObject _composerRow;
    private GameObject _actionsRow;
    private GameObject _typingRow;
    private TextMeshProUGUI _typingText;
    private GameObject _errorRow;
    private TextMeshProUGUI _errorText;
    private Button _retryButton;
    private TMP_InputField _input;
    private LayoutElement _composerSize;
    private Button _sendButton;
    private Button _regenerateButton;
    private Button _resetButton;
    private Coroutine _typingRoutine;

    // What she is doing at the hideout, and the buttons that change it
    private GameObject _presenceRow;
    private TextMeshProUGUI _presenceText;
    private Button _debriefButton;
    private Button _restButton;
    private Button _workButton;
    private Button _skipButton;
    private Button _askButton;
    private Button _eveningButton;
    private Button _checkInButton;
    private Button _sendHomeButton;
    private PresenceResponse _presence;

    // Open as the radio: the player is away from home, she is at the hideout
    private bool _radio;

    private readonly List<(ChatMessage Message, GameObject Row)> _rows = new List<(ChatMessage, GameObject)>();
    private Companion _companion;
    private int _loadToken;
    private bool _busy;
    private bool _sendRequested;
    private ServiceStatus _status;
    private SceneView _scene;
    private bool _loading;

    // Sitting by the fire with her: what can be talked about, and whether the player chose to say something of their own
    private FireTalkView _fire;
    private bool _ownWords;

    // The message being rewritten in place, if any
    private ChatMessage _editMessage;
    private GameObject _editRow;
    private TMP_InputField _editInput;
    private bool _saveEditRequested;

    public ChatView(CompanionScreen screen)
    {
        _screen = screen;
    }

    public GameObject Root => _root.gameObject;

    public void Build(Transform parent)
    {
        _root = UIKit.Stretch(UIKit.Node("Talk", parent));
        UIKit.VStack(_root, 10, UIKit.Pad(28, 28, 18, 20));

        // "AI not configured" banner
        var banner = UIKit.Box(_root, "Banner", Theme.DangerDim);
        UIKit.HStack(banner, 0, UIKit.Pad(16, 10), expandWidth: true);
        _bannerText = UIKit.Text(banner.transform, "", Theme.FontS, Theme.Text);
        _bannerBackground = banner;
        _banner = banner.gameObject;
        _banner.SetActive(false);

        _scroll = UIKit.Scroll(_root, out _content);
        UIKit.Layout(_scroll, flexibleHeight: 1, flexibleWidth: 1);
        UIKit.VStack(_content, 16, UIKit.Pad(4, 14, 10, 10), controlWidth: true, controlHeight: true, expandWidth: true);

        // Typing indicator
        var typing = UIKit.Node("Typing", _root);
        UIKit.HStack(typing, 0, UIKit.Pad(62, 0, 0, 0), expandHeight: false);
        UIKit.Layout(typing, minHeight: 24, preferredHeight: 24);
        _typingText = UIKit.Text(typing, "", Theme.FontS, Theme.TextDim, style: FontStyles.Italic, wrap: false);
        _typingRow = typing.gameObject;
        _typingRow.SetActive(false);

        // Error row with retry
        var error = UIKit.Box(_root, "Error", Theme.DangerDim);
        UIKit.HStack(error, 12, UIKit.Pad(16, 8), expandHeight: false);
        _errorText = UIKit.Text(error.transform, "", Theme.FontS, Theme.Text);
        UIKit.Layout(_errorText, flexibleWidth: 1);
        _retryButton = UIKit.Button(error.transform, "Retry", Retry, ButtonStyle.Secondary, height: 34);
        _errorRow = error.gameObject;
        _errorRow.SetActive(false);

        // What she is doing: awake, asleep, at work somewhere. Works without AI, like the scenes
        var presence = UIKit.Box(_root, "Presence", Theme.PanelRaised);
        UIKit.HStack(presence, 8, UIKit.Pad(14, 8, 6, 6), expandHeight: false);
        _presenceText = UIKit.Text(presence.transform, "", Theme.FontXS, Theme.TextDim);
        UIKit.Layout(_presenceText, flexibleWidth: 1);
        _checkInButton = UIKit.Button(presence.transform, "Check in", CheckIn, ButtonStyle.Secondary, height: 30);
        _checkInButton.gameObject.SetActive(false);
        _sendHomeButton = UIKit.Button(presence.transform, "Send her home", AskSendHome, ButtonStyle.Ghost, height: 30);
        _sendHomeButton.gameObject.SetActive(false);
        _debriefButton = UIKit.Button(presence.transform, "Debrief her", Debrief, ButtonStyle.Secondary, height: 30);
        _askButton = UIKit.Button(presence.transform, "Bring it up again", Ask, ButtonStyle.Secondary, height: 30);
        _askButton.gameObject.SetActive(false);
        _eveningButton = UIKit.Button(presence.transform, "Spend the evening with her", SpendEvening, ButtonStyle.Secondary, height: 30);
        _eveningButton.gameObject.SetActive(false);
        _restButton = UIKit.Button(presence.transform, "Let her rest", ToggleRest, ButtonStyle.Ghost, height: 30);
        _workButton = UIKit.Button(presence.transform, "Put her to work", ToggleWork, ButtonStyle.Ghost, height: 30);
        _skipButton = UIKit.Button(presence.transform, "Skip time", AskSkip, ButtonStyle.Ghost, height: 30);
        _presenceRow = presence.gameObject;
        _presenceRow.SetActive(false);

        // Replies to pick from during a scripted scene (takes the composer's place)
        var choices = UIKit.Node("Choices", _root);
        UIKit.VStack(choices, 8);
        UIKit.Caption(choices, "Your reply");
        _choiceList = UIKit.Node("List", choices);
        UIKit.VStack(_choiceList, 6);
        _choicePanel = choices.gameObject;
        _choicePanel.SetActive(false);

        // Composer
        var composer = UIKit.Node("Composer", _root);
        _composerRow = composer.gameObject;
        UIKit.HStack(composer, 10, null, controlHeight: true, expandHeight: true);
        _composerSize = UIKit.Layout(composer, minHeight: ComposerMinHeight, preferredHeight: ComposerMinHeight);
        _input = UIKit.Input(composer, "Say something...", multiline: true, height: ComposerMinHeight, characterLimit: 4000);
        _input.onValidateInput = new Func<string, int, char, char>(OnValidateInput);
        _input.onValueChanged.AddListener(_ => ResizeComposer());
        _sendButton = UIKit.Button(composer, "Send", () => _sendRequested = true, ButtonStyle.Primary, height: ComposerMinHeight, width: 132);

        var actions = UIKit.Node("Actions", _root);
        _actionsRow = actions.gameObject;
        UIKit.HStack(actions, 6, null, expandHeight: false);
        _regenerateButton = UIKit.Button(actions, "Regenerate", Regenerate, ButtonStyle.Ghost, height: 32);
        _resetButton = UIKit.Button(actions, "New conversation", ConfirmReset, ButtonStyle.Ghost, height: 32);
        UIKit.Spacer(actions);
        UIKit.Text(actions, "Enter to send  |  Shift+Enter for a new line", Theme.FontXS, Theme.TextFaint,
            TextAlignmentOptions.MidlineRight, wrap: false);
    }

    /// <summary>Called every frame by the screen while open.</summary>
    public void Tick()
    {
        if (_sendRequested)
        {
            _sendRequested = false;
            Send();
        }

        if (_saveEditRequested)
        {
            _saveEditRequested = false;
            SaveEdit();
        }
    }

    public void FocusInput()
    {
        if (_input != null && _root.gameObject.activeInHierarchy)
        {
            _input.ActivateInputField();
        }
    }

    /// <summary>Grows the input box with its text, up to a limit, so a long message stays readable while typing.</summary>
    private void ResizeComposer()
    {
        var width = _input.textViewport.rect.width;
        if (width <= 1f)
        {
            return; // not laid out yet
        }

        // A trailing newline has no height of its own until something is typed after it
        var text = _input.text ?? "";
        var probe = text.EndsWith("\n") ? text + "." : text;
        var needed = _input.textComponent.GetPreferredValues(probe, width, 0).y + 28f;
        var height = Mathf.Clamp(needed, ComposerMinHeight, ComposerMaxHeight);
        if (!Mathf.Approximately(height, _composerSize.preferredHeight))
        {
            _composerSize.minHeight = height;
            _composerSize.preferredHeight = height;
            ScrollToBottom(force: false);
        }
    }

    // Enter sends, Shift+Enter inserts a newline. Pasted newlines are kept (no Enter key down).
    private char OnValidateInput(string text, int charIndex, char added)
    {
        if (added == '\n' || added == '\r')
        {
            var enterPressed = Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);
            var shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            if (enterPressed && !shift)
            {
                _sendRequested = true;
                return '\0';
            }

            return '\n';
        }

        return added;
    }

    public void UpdateStatus(ServiceStatus status)
    {
        _status = status;
        RefreshInput();
    }

    /// <summary>
    /// Decides what sits under the messages: reply buttons during a scripted scene, the text box
    /// when free chat is available, or a line saying there is nothing more to say without AI.
    /// </summary>
    private void RefreshInput()
    {
        var inScene = _scene != null && _scene.Choices.Count > 0;
        var aiReady = _status == null || _status.AiConfigured;
        var byFire = !inScene && !_loading && FireChoices;

        // Until the history arrives we don't know whether a scene is waiting, so show nothing yet
        var free = !inScene && !_loading && !byFire;
        _choicePanel.SetActive(inScene || byFire);
        _composerRow.SetActive(free && aiReady);
        _actionsRow.SetActive(free && aiReady);
        _resetButton.gameObject.SetActive(!_radio);
        _presenceRow.SetActive(free && _presence != null && (_presence.Available || _radio));

        _banner.SetActive(free && !aiReady);
        if (free && !aiReady && _radio)
        {
            _bannerBackground.color = Theme.PanelRaised;
            _bannerText.text = $"You're on the net with {Escape(FirstName())}. <color=#{Theme.ToHex(Theme.TextDim)}>Check in to let her know you're alive. " +
                               "To talk freely, add an AI key in the Companions config.</color>";
        }
        else if (free && !aiReady && _fire != null)
        {
            _bannerBackground.color = Theme.PanelRaised;
            _bannerText.text = $"{Escape(_fire.Line is { Length: > 0 } line ? line : "There's nothing more to talk about tonight.")} " +
                               $"<color=#{Theme.ToHex(Theme.TextDim)}>To talk on freely, add an AI key in the Companions config.</color>";
        }
        else if (free && !aiReady)
        {
            var story = _companion != null && !string.IsNullOrEmpty(_companion.BuiltIn);
            _bannerBackground.color = story ? Theme.PanelRaised : Theme.DangerDim;
            _bannerText.text = story
                ? $"{Escape(_companion.Name)} has nothing more to say for now. Her story continues as you play. " +
                  $"<color=#{Theme.ToHex(Theme.TextDim)}>To talk freely, add an AI key in the Companions config.</color>"
                : $"<b>AI chat is off.</b> {_status?.Problem}";
        }
    }

    private void ShowScene(SceneView scene)
    {
        _scene = scene;
        UIKit.DestroyChildren(_choiceList);
        RefreshInput();
        if (scene == null || scene.Choices.Count == 0)
        {
            ShowFire();
            return;
        }

        foreach (var choice in scene.Choices)
        {
            var id = choice.Id;
            ChoiceButton(choice.Text, () => Choose(scene, id));
        }

        ScrollToBottom(force: true);
    }

    /// <summary>By the fire, with things still to talk about and the player not typing their own.</summary>
    private bool FireChoices => _fire != null && _fire.Options.Count > 0 && !_ownWords;

    /// <summary>
    /// By the fire with no scene waiting: what the player can bring up (her fire scene, the written talks not yet had),
    /// and, with AI on, a way to say something of their own instead.
    /// </summary>
    private void ShowFire()
    {
        if (!FireChoices || (_scene != null && _scene.Choices.Count > 0))
        {
            return;
        }

        UIKit.DestroyChildren(_choiceList);
        foreach (var option in _fire.Options)
        {
            var id = option.Id;
            ChoiceButton(option.Text, () => FireChoose(id));
        }

        if (_status == null || _status.AiConfigured)
        {
            ChoiceButton("*Say something of your own...*", () =>
            {
                _ownWords = true;
                UIKit.DestroyChildren(_choiceList);
                RefreshInput();
                _input.ActivateInputField();
            });
        }

        RefreshInput();
        ScrollToBottom(force: true);
    }

    /// <summary>Something picked to talk about by the fire: her fire scene begins, or a written talk is had, one line at a time.</summary>
    private async void FireChoose(string id)
    {
        if (_busy || _companion == null)
        {
            return;
        }

        var token = _loadToken;
        SetBusy(true);
        HideError();
        try
        {
            // A scene about a thing the player has may use it up: the server has to know of every move first
            if (id.StartsWith("item:", StringComparison.Ordinal))
            {
                await RoadGame.Flush();
            }

            var result = await CompanionApi.CampTalk(id);
            if (result.Changes != null)
            {
                try
                {
                    RoadGame.ApplyChanges(result.Changes);
                }
                catch (Exception ex)
                {
                    CompanionsPlugin.Log.LogWarning($"By the fire: what was used up shows after the next raid: {ex}");
                }
            }

            if (token != _loadToken)
            {
                return;
            }

            _choicePanel.SetActive(false);
            _fire = result.Fire;
            if (!await Reveal(result.Messages, token))
            {
                return;
            }

            SetBusy(false);
            ShowScene(result.Scene);
        }
        catch (ApiException ex)
        {
            if (token != _loadToken)
            {
                return;
            }

            SetTyping(false);
            SetBusy(false);
            if (ex.Code == "fire_gone" || ex.Code == "not_together")
            {
                Load(_companion);
            }
            else
            {
                ShowError(ex.Message, canRetry: false);
            }
        }
    }

    /// <summary>
    /// New lines one at a time: the player's own at once, each voice in hers after a beat as if she were answering
    /// (only her own parts show her typing), notes and dividers between them. False when the chat was reloaded meanwhile.
    /// </summary>
    private async Task<bool> Reveal(IEnumerable<ChatMessage> messages, int token)
    {
        foreach (var message in messages)
        {
            if (message.Role == Roles.Event)
            {
                AddRow(message);
                ScrollToBottom(force: true);
                continue;
            }

            foreach (var (voice, text) in Parts(message))
            {
                if (message.Role == Roles.Companion)
                {
                    SetTyping(voice == null);
                    await Task.Delay(TimeSpan.FromMilliseconds(Mathf.Clamp(400 + text.Length * 3, 600, 1600)));
                    if (token != _loadToken)
                    {
                        return false;
                    }

                    SetTyping(false);
                }

                _rows.Add((message, BuildBubbleRow(message, text, voice)));
                ScrollToBottom(force: true);
            }
        }

        return true;
    }

    /// <summary>A full-width button whose text can wrap, for a written reply.</summary>
    private void ChoiceButton(string text, Action onClick)
    {
        var background = UIKit.Box(_choiceList, "Choice", Color.white, raycast: true);
        var button = background.gameObject.AddComponent<Button>();
        button.targetGraphic = background;
        UIKit.ApplyStyle(button, ButtonStyle.Secondary);
        UIKit.VStack(background, 0, UIKit.Pad(18, 18, 11, 11));
        UIKit.Layout(background, minHeight: 44, flexibleWidth: 1);
        UIKit.Text(background.transform, Format(text), Theme.FontS + 1, Theme.Text);
        button.onClick.AddListener(() => onClick());
    }

    private void Choose(SceneView scene, string choiceId) => PlayScene(id => CompanionApi.ChooseReply(id, scene, choiceId));

    /// <summary>The player brings up what the bar's button names: their line, hers, and the replies to pick.</summary>
    private void Ask()
    {
        if (_presence?.Asks?.Count > 0 && _scene == null)
        {
            var id = _presence.Asks[0].Id;
            _askButton.gameObject.SetActive(false);
            PlayScene(companion => CompanionApi.SceneAsk(companion, id));
        }
    }

    private void SpendEvening()
    {
        if (_presence?.Evening != null && _scene == null)
        {
            var id = _presence.Evening.Id;
            _eveningButton.gameObject.SetActive(false);
            PlayScene(companion => CompanionApi.SceneAsk(companion, id));
        }
    }

    private async void PlayScene(Func<string, Task<SceneChooseResponse>> call)
    {
        if (_busy || _companion == null)
        {
            return;
        }

        var token = _loadToken;
        SetBusy(true);
        HideError();
        try
        {
            var result = await call(_companion.Id);
            if (token != _loadToken)
            {
                return;
            }

            // Your reply appears at once; hers follows after a beat, as if she were answering
            _choicePanel.SetActive(false);
            if (!await Reveal(result.Messages, token))
            {
                return;
            }

            SetBusy(false);
            ShowScene(result.Scene);
            if (result.Scene == null)
            {
                await LoadPresence(_companion, token);
            }
        }
        catch (ApiException ex)
        {
            if (token != _loadToken)
            {
                return;
            }

            // The scene moved on without us (e.g. answered from another window): resync
            SetTyping(false);
            SetBusy(false);
            if (ex.Code == "scene_stale")
            {
                Load(_companion);
            }
            else
            {
                ShowError(ex.Message, canRetry: false);
            }
        }
    }

    public async void Load(Companion companion)
    {
        _companion = companion;
        var token = ++_loadToken;
        Clear();
        SetBusy(false);
        HideError();
        SetTyping(false);
        _loading = companion != null;
        _presence = null;
        _radio = _screen.Radio;
        _fire = null;
        _ownWords = false;
        ShowScene(null);
        if (companion == null)
        {
            return;
        }

        try
        {
            var history = await CompanionApi.History(companion.Id);
            if (token != _loadToken)
            {
                return;
            }

            await LoadPresence(companion, token);

            // What a scene posted as it began just now comes one line at a time; the rest is history
            var fresh = Mathf.Clamp(history.Fresh, 0, history.Messages.Count);
            foreach (var message in history.Messages.Take(history.Messages.Count - fresh))
            {
                AddRow(message);
            }

            ScrollToBottom(force: true);
            if (fresh > 0)
            {
                SetBusy(true);
                var revealed = await Reveal(history.Messages.Skip(history.Messages.Count - fresh), token);
                if (!revealed)
                {
                    return;
                }

                SetBusy(false);
            }

            _fire = history.Fire;
            _loading = false;
            ShowScene(history.Scene);
            ScrollToBottom(force: true);

            if (!string.IsNullOrEmpty(history.PendingClientMessageId))
            {
                SetBusy(true);
                await WaitForReply(history.PendingClientMessageId, token);
            }
        }
        catch (ApiException ex)
        {
            if (token == _loadToken)
            {
                _loading = false;
                RefreshInput();
                ShowError(ex.Message, canRetry: false);
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError(ex);
        }
    }

    private async Task LoadPresence(Companion companion, int token)
    {
        if (string.IsNullOrEmpty(companion.BuiltIn))
        {
            return;
        }

        try
        {
            var presence = await CompanionApi.PresenceState(companion.Id);
            if (token == _loadToken)
            {
                ShowPresence(presence);
            }
        }
        catch (ApiException)
        {
            // An older server mod: no presence controls
        }
    }

    /// <summary>Shows what she is doing, and which buttons make sense for it.</summary>
    private void ShowPresence(PresenceResponse presence)
    {
        _presence = presence;
        CraftSpeed.Apply(presence);
        _sendHomeButton.gameObject.SetActive(false);
        var ask = presence != null && !_radio && !_screen.Together && presence.Asks?.Count > 0 ? presence.Asks[0] : null;
        _askButton.gameObject.SetActive(ask != null);
        if (ask != null)
        {
            UIKit.SetLabel(_askButton, ask.Text);
        }

        var evening = presence != null && !_radio && !_screen.Together ? presence.Evening : null;
        _eveningButton.gameObject.SetActive(evening != null);
        if (evening != null)
        {
            UIKit.SetLabel(_eveningButton, evening.Text);
        }

        if (presence != null && _screen.Together)
        {
            // Out on the trip together: where they are, and what she is up to beside the player
            var name = Escape(FirstName());
            var faint = Theme.ToHex(Theme.TextFaint);
            var asleep = presence.State == PresenceStates.Resting;
            var clock = presence.Day > 0 ? $"<color=#{Theme.ToHex(Theme.Accent)}>DAY {presence.Day} · {Escape(presence.Time)}</color>   " : "";
            var where = Patches.Travel.State is { OnRoad: true } ? "ON THE ROAD"
                : Patches.Travel.Away ? $"AT {Escape((Patches.Travel.State?.AtName ?? "").ToUpperInvariant())}" : "SETTING OUT";
            _presenceText.text = clock + $"<b>WITH YOU</b> <color=#{faint}>·</color> {where}   " +
                                 (asleep ? $"<b>{name} is asleep.</b>"
                                  : !string.IsNullOrEmpty(presence.IdleLine) ? $"{name} is {Escape(presence.IdleLine)}."
                                  : $"{name} is with you.");
            _checkInButton.gameObject.SetActive(false);
            _debriefButton.gameObject.SetActive(false);
            _workButton.gameObject.SetActive(false);
            _skipButton.gameObject.SetActive(false);
            _restButton.gameObject.SetActive(true);
            UIKit.SetLabel(_restButton, asleep ? "Wake her" : "Let her rest");
            _sendHomeButton.gameObject.SetActive(true);
            if (_input.placeholder is TextMeshProUGUI togetherPlaceholder)
            {
                togetherPlaceholder.text = asleep ? $"{name} is asleep. Say something anyway..." : "Say something...";
            }
        }
        else if (presence != null && _radio)
        {
            // On the radio: where the player is, whether she can answer, and the one thing to do
            var name = Escape(FirstName());
            var asleep = presence.State == PresenceStates.Resting;
            var clock = presence.Day > 0 ? $"<color=#{Theme.ToHex(Theme.Accent)}>DAY {presence.Day} · {Escape(presence.Time)}</color>   " : "";
            var at = Escape(Patches.Travel.State?.AtName ?? "away");
            _presenceText.text = clock + $"<b>ON THE NET</b>  You're at {at}; {name} is at the hideout." +
                                 (asleep ? $"  <color=#{Theme.ToHex(Theme.TextFaint)}>She's asleep.</color>" : "");
            _checkInButton.gameObject.SetActive(true);
            _debriefButton.gameObject.SetActive(false);
            _restButton.gameObject.SetActive(false);
            _workButton.gameObject.SetActive(false);
            _skipButton.gameObject.SetActive(false);
            if (_input.placeholder is TextMeshProUGUI radioPlaceholder)
            {
                radioPlaceholder.text = asleep ? $"{name} is asleep: nobody will answer." : $"Key the handset: say something to {name}...";
            }
        }
        else if (presence != null && presence.Available)
        {
            _checkInButton.gameObject.SetActive(false);
            _restButton.gameObject.SetActive(true);
            _skipButton.gameObject.SetActive(true);
            var name = Escape(FirstName());
            var faint = Theme.ToHex(Theme.TextFaint);
            var held = presence.Held > 0
                ? $"  <color=#{faint}>{presence.Held} {(presence.Held == 1 ? "thing" : "things")} to tell her</color>"
                : "";
            var resting = presence.State == PresenceStates.Resting;
            var working = presence.State == PresenceStates.Working && !string.IsNullOrEmpty(presence.AreaName);
            var percent = working ? presence.Areas.Find(a => a.Area == presence.Area)?.Percent ?? 0 : 0;
            var clock = presence.Day > 0 ? $"<color=#{Theme.ToHex(Theme.Accent)}>DAY {presence.Day} · {Escape(presence.Time)}</color>   " : "";
            var cat = !string.IsNullOrEmpty(presence.CatLine) ? $"  <color=#{faint}>{Escape(presence.CatLine)}</color>" : "";
            _presenceText.text = clock + (resting ? $"<b>{name} is asleep.</b>{cat}{held}"
                : working ? $"<b>{name} is at the {Escape(presence.AreaName)}:</b> {Escape(presence.Line)}." +
                            (percent > 0 ? $"  <color=#{faint}>Crafts there take {percent}% less time.</color>" : "") + cat + held
                : !string.IsNullOrEmpty(presence.IdleLine) ? $"<b>{name}</b> is {Escape(presence.IdleLine)}.{cat}{held}"
                : $"<b>{name} is up and about.</b>{cat}{held}");

            UIKit.SetLabel(_debriefButton, presence.Held > 0 ? $"Debrief her ({presence.Held})" : "Debrief her");
            _debriefButton.gameObject.SetActive(presence.Debriefable);
            UIKit.SetLabel(_restButton, resting ? "Wake her" : "Let her rest");
            UIKit.SetLabel(_workButton, working ? "Stop work" : "Put her to work");
            _workButton.gameObject.SetActive(!resting && presence.WorkEnabled && (working || presence.Areas.Count > 0));
            if (_input.placeholder is TextMeshProUGUI placeholder)
            {
                placeholder.text = resting ? $"{name} is asleep. Say something anyway..." : "Say something...";
            }
        }

        RefreshInput();
    }

    private string FirstName()
    {
        var name = (_companion?.Name ?? "").Trim();
        var space = name.IndexOf(' ');
        return space > 0 ? name.Substring(0, space) : name.Length > 0 ? name : "She";
    }

    private void ToggleRest()
    {
        if (_presence?.State == PresenceStates.Resting)
        {
            // Waking her can start a scene that waited, or her own word about it: the chat is read again
            ChangePresence(id => CompanionApi.PresenceWake(id), reload: true);
        }
        else
        {
            ChangePresence(id => CompanionApi.PresenceRest(id), reload: false);
        }
    }

    private void ToggleWork()
    {
        if (_presence == null || _busy)
        {
            return;
        }

        if (_presence.State == PresenceStates.Working)
        {
            ChangePresence(id => CompanionApi.PresenceStop(id), reload: false);
            return;
        }

        var actions = new List<(string Label, ButtonStyle Style, Action Action)> { ("Cancel", ButtonStyle.Ghost, null) };
        var closed = new List<string>();
        foreach (var area in _presence.Areas)
        {
            var id = area.Area;
            if (area.Open)
            {
                actions.Add(($"{area.Name} ({area.Percent}%)", ButtonStyle.Primary, () => ChangePresence(c => CompanionApi.PresenceWork(c, id), reload: false)));
            }
            else
            {
                closed.Add($"{Escape(area.Name)}: {Escape(area.Reason)}");
            }
        }

        var body = $"While {Escape(FirstName())} works at an area, crafts there take less time (the percentage). " +
                   "She can't work and go out on a loot run at once." +
                   (closed.Count > 0 ? $"\n\n<color=#{Theme.ToHex(Theme.TextDim)}>{string.Join("\n", closed)}</color>" : "");
        _screen.Modal.Show("Put her to work", body, 720, actions.ToArray());
    }

    private void AskSkip()
    {
        if (_presence == null || _busy)
        {
            return;
        }

        _screen.Modal.Show(
            "Skip time",
            $"Let some time pass. {Escape(FirstName())} wakes up if she was asleep, and hears what you did while you were out.",
            760,
            ("Cancel", ButtonStyle.Ghost, null),
            ("A while later", ButtonStyle.Secondary, () => Skip(TimeSkips.Later)),
            ("That evening", ButtonStyle.Secondary, () => Skip(TimeSkips.Evening)),
            ("The next morning", ButtonStyle.Primary, () => Skip(TimeSkips.Morning)));
    }

    private void Skip(string kind) => ChangePresence(id => CompanionApi.PresenceSkip(id, kind), reload: true);

    // Telling her starts her answer, and any hideout scene that waited for the news: the chat is read again
    /// <summary>Sends her back to the bunker from the trip, after asking: the screen then follows where she is.</summary>
    private void AskSendHome()
    {
        if (_companion == null || _busy)
        {
            return;
        }

        var name = Escape(FirstName());
        _screen.Modal.Show("Send her home", $"{name} walks back to the bunker on her own and waits for you there. " +
                                            "She won't come on your raids or roads for the rest of this trip.", 640,
            ("Keep her with you", ButtonStyle.Ghost, null),
            ("Send her home", ButtonStyle.Primary, SendHome));
    }

    private async void SendHome()
    {
        var companion = _companion;
        if (companion == null || _busy)
        {
            return;
        }

        SetBusy(true);
        try
        {
            var state = await CompanionApi.AlongSendHome(companion.Id);
            _screen.OnPortraitVersion(companion.Id, state.PortraitVersion);
            if ((state.Said ?? state.Notice) is { Length: > 0 } said)
            {
                _screen.ShowToast($"{FirstName()}: {said}");
            }

            await Patches.Travel.RefreshAsync();
            SetBusy(false);
            _screen.AfterSentHome();
        }
        catch (ApiException ex)
        {
            SetBusy(false);
            ShowError(ex.Message, canRetry: false);
        }
    }

    private void Debrief() => ChangePresence(id => CompanionApi.PresenceDebrief(id), reload: true);

    /// <summary>A written check-in on the radio: the player's call and her answer (or silence, asleep).</summary>
    private async void CheckIn()
    {
        if (_companion == null || _busy)
        {
            return;
        }

        var token = _loadToken;
        SetBusy(true);
        HideError();
        try
        {
            var response = await CompanionApi.RadioCheckIn(_companion.Id);
            if (token != _loadToken)
            {
                return;
            }

            foreach (var message in response.Messages)
            {
                AddRow(message);
            }

            ScrollToBottom(force: true);
            await LoadPresence(_companion, token);
        }
        catch (ApiException ex)
        {
            if (token == _loadToken)
            {
                ShowError(ex.Message, canRetry: false);
            }
        }
        finally
        {
            if (token == _loadToken)
            {
                SetBusy(false);
            }
        }
    }

    private async void ChangePresence(Func<string, Task<PresenceResponse>> call, bool reload)
    {
        if (_busy || _companion == null)
        {
            return;
        }

        var companion = _companion;
        var token = _loadToken;
        SetBusy(true);
        try
        {
            var presence = await call(companion.Id);
            if (token != _loadToken)
            {
                return;
            }

            SetBusy(false);
            if (!string.IsNullOrEmpty(presence.Notice))
            {
                _screen.ShowToast(presence.Notice);
            }

            if (reload)
            {
                Load(companion);
                return;
            }

            if (presence.Message != null)
            {
                AddRow(presence.Message);
                ScrollToBottom(force: true);
            }

            ShowPresence(presence);
        }
        catch (ApiException ex)
        {
            if (token == _loadToken)
            {
                SetBusy(false);
                _screen.ShowToast(ex.Message, error: true);
            }
        }
    }

    /// <summary>Re-renders avatars after a portrait change.</summary>
    public void RefreshAvatars(Texture texture)
    {
        foreach (var (message, row) in _rows)
        {
            if (message.Role == Roles.Companion && row != null && row.name != "Voice")
            {
                row.GetComponentInChildren<PortraitView>(true)?.Set(texture, _companion?.Name);
            }
        }
    }

    private async void Send()
    {
        if (_busy || _companion == null)
        {
            return;
        }

        var text = (_input.text ?? "").Trim();
        if (text.Length == 0)
        {
            return;
        }

        var token = _loadToken;
        var clientId = CompanionApi.NewClientId();
        var local = new ChatMessage
        {
            Id = "local-" + clientId,
            Role = Roles.User,
            Text = text,
            CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ClientMessageId = clientId,
            StoryAt = PresenceClock(),
        };

        var row = AddRow(local, pending: true);
        _input.text = "";
        _input.ActivateInputField();
        SetBusy(true);
        HideError();
        ScrollToBottom(force: true);

        try
        {
            var job = await CompanionApi.Send(_companion.Id, clientId, text);
            if (token != _loadToken)
            {
                return;
            }

            SetPending(row, false);
            if (job.UserMessage != null)
            {
                local.Id = job.UserMessage.Id; // so it can be edited or deleted from now on
            }

            await HandleJob(job, token);

            // Talk moves her clock a little
            if (token == _loadToken)
            {
                await LoadPresence(_companion, token);
            }
        }
        catch (ApiException ex)
        {
            if (token != _loadToken)
            {
                return;
            }

            // Not accepted: take the message back so nothing is lost
            RemoveRow(row);
            if (string.IsNullOrWhiteSpace(_input.text))
            {
                _input.text = text;
            }

            ShowError(ex.Message, canRetry: false);
            SetBusy(false);
        }
    }

    private async void Regenerate()
    {
        if (_busy || _companion == null || _rows.Count == 0)
        {
            return;
        }

        var token = _loadToken;
        if (_rows[_rows.Count - 1].Message.Role == Roles.Companion)
        {
            RemoveRow(_rows[_rows.Count - 1].Row);
        }

        SetBusy(true);
        HideError();
        try
        {
            var job = await CompanionApi.Regenerate(_companion.Id, CompanionApi.NewClientId());
            if (token == _loadToken)
            {
                await HandleJob(job, token);
            }
        }
        catch (ApiException ex)
        {
            if (token == _loadToken)
            {
                _screen.ShowToast(ex.Message, error: true);
                Load(_companion); // resync with the server
            }
        }
    }

    private void Retry()
    {
        HideError();
        Regenerate();
    }

    private void ConfirmReset()
    {
        if (_companion == null || _busy)
        {
            return;
        }

        _screen.Modal.Show(
            "New conversation",
            $"Start over with {_companion.Name}? The chat history is cleared. Long-term memory is kept unless you also wipe it.",
            620,
            ("Cancel", ButtonStyle.Ghost, null),
            ("Wipe memory too", ButtonStyle.Danger, () => Reset(clearMemory: true)),
            ("Clear chat", ButtonStyle.Primary, () => Reset(clearMemory: false)));
    }

    private async void Reset(bool clearMemory)
    {
        var companion = _companion;
        try
        {
            await CompanionApi.ResetChat(companion.Id, clearMemory);
            _screen.ShowToast(clearMemory ? "Conversation and memory wiped." : "Conversation cleared.");
            if (clearMemory)
            {
                _screen.ReloadCurrent();
            }
            else
            {
                Load(companion);
            }
        }
        catch (ApiException ex)
        {
            _screen.ShowToast(ex.Message, error: true);
        }
    }

    private async Task HandleJob(ChatJobResponse job, int token)
    {
        switch (job.State)
        {
            case JobStates.Pending:
                await WaitForReply(job.ClientMessageId, token);
                break;
            case JobStates.Done:
                if (job.Reply != null)
                {
                    AddRow(job.Reply);
                    ScrollToBottom(force: true);
                }

                SetBusy(false);
                break;
            default:
                ShowError(job.Error ?? "The reply failed.", canRetry: true);
                SetBusy(false);
                break;
        }
    }

    private async Task WaitForReply(string clientMessageId, int token)
    {
        SetTyping(true);
        var started = Time.realtimeSinceStartup;
        var networkFailures = 0;
        try
        {
            while (token == _loadToken)
            {
                await Task.Delay(TimeSpan.FromSeconds(PollSeconds));
                if (token != _loadToken || _companion == null)
                {
                    return;
                }

                ChatJobResponse job;
                try
                {
                    job = await CompanionApi.Poll(_companion.Id, clientMessageId);
                    networkFailures = 0;
                }
                catch (ApiException ex) when (ex.Code == "network" && ++networkFailures < 5)
                {
                    continue;
                }

                if (token != _loadToken)
                {
                    return;
                }

                if (job.State == JobStates.Done)
                {
                    if (job.Reply != null)
                    {
                        AddRow(job.Reply);
                        ScrollToBottom(force: false);
                    }

                    return;
                }

                if (job.State == JobStates.Failed)
                {
                    ShowError(job.Error ?? "The reply failed.", canRetry: true);
                    return;
                }

                if (Time.realtimeSinceStartup - started > GiveUpSeconds)
                {
                    ShowError("No reply after several minutes. The AI provider may be down.", canRetry: true);
                    return;
                }
            }
        }
        catch (ApiException ex)
        {
            if (token == _loadToken)
            {
                ShowError(ex.Message, canRetry: true);
            }
        }
        finally
        {
            if (token == _loadToken)
            {
                SetTyping(false);
                SetBusy(false);
            }
        }
    }

    // ---------- rendering ----------

    private GameObject AddRow(ChatMessage message, bool pending = false)
    {
        GameObject row = null;
        if (message.Role == Roles.Event)
        {
            row = BuildEventRow(message);
            _rows.Add((message, row));
        }
        else
        {
            foreach (var (voice, text) in Parts(message))
            {
                row = BuildBubbleRow(message, text, voice);
                _rows.Add((message, row));
            }
        }

        if (pending)
        {
            SetPending(row, true);
        }

        return row;
    }

    private GameObject BuildEventRow(ChatMessage message)
    {
        if (message.Debrief)
        {
            return BuildDebriefRow(message);
        }

        // A divider marks time passing ("Day 12 · 21:40"): it stands out from the notes, like a new page
        var divider = message.Divider;
        var row = UIKit.Node(divider ? "Divider" : "Event", _content);
        UIKit.HStack(row, 14, divider ? UIKit.Pad(24, 24, 18, 10) : UIKit.Pad(40, 40, 6, 6), controlWidth: true, expandWidth: false,
            expandHeight: false, align: TextAnchor.MiddleCenter);

        var lineColor = divider ? Theme.AccentDim : Theme.Divider;
        var left = UIKit.Box(row, "Line", lineColor);
        UIKit.Layout(left, minHeight: 1, preferredHeight: 1, flexibleWidth: 1);
        var text = UIKit.Text(row, divider ? Escape(message.Text).ToUpperInvariant() : Escape(message.Text), Theme.FontXS,
            divider ? Theme.Accent : Theme.TextDim, TextAlignmentOptions.Center);
        if (divider)
        {
            text.characterSpacing = 3f;
        }

        var width = Mathf.Min(text.GetPreferredValues(text.text, 9999, 0).x + 4, MaxBubbleWidth());
        UIKit.Layout(text, preferredWidth: width);
        var right = UIKit.Box(row, "Line", lineColor);
        UIKit.Layout(right, minHeight: 1, preferredHeight: 1, flexibleWidth: 1);
        return row.gameObject;
    }

    /// <param name="voice">Someone other than her talking in a scene (a voice on the radio), or null.</param>
    private GameObject BuildBubbleRow(ChatMessage message, string text, string voice)
    {
        var mine = message.Role == Roles.User;
        var row = UIKit.Node(mine ? "Mine" : voice != null ? "Voice" : "Theirs", _content);
        UIKit.HStack(row, 12, null, controlWidth: true, controlHeight: true, expandWidth: false, expandHeight: false,
            align: mine ? TextAnchor.UpperRight : TextAnchor.UpperLeft);

        if (!mine)
        {
            var avatar = PortraitView.Create(row, "Avatar", 18);
            UIKit.Layout(avatar, 48, 48, 48, 48, 0, 0);
            avatar.Set(voice != null ? null : _screen.CurrentPortrait, voice ?? _companion?.Name);
        }

        var bubble = UIKit.Box(row, "Bubble", mine ? Theme.BubbleUser : voice != null ? Theme.BubbleVoice : Theme.BubbleCompanion);
        UIKit.Border(bubble, mine ? Theme.AccentDim : voice != null ? Theme.BorderVoice : Theme.Border);
        UIKit.VStack(bubble, 6, UIKit.Pad(18, 18, 12, 14));

        // Free chat can be rewritten, the player's own lines also deleted; scenes are the story as written
        var editable = voice == null && !message.Scripted;
        var headerParent = bubble.transform;
        if (editable)
        {
            var headerRow = UIKit.Node("Header", bubble.transform);
            UIKit.HStack(headerRow, 16, null, controlWidth: true, expandHeight: false);
            headerParent = headerRow;
        }

        var speaker = mine ? (_screen.PlayerName ?? "You") : (voice ?? _companion?.Name ?? "Companion");
        var channel = voice != null || message.Radio ? $"<color=#{Theme.ToHex(Theme.TextFaint)}>RADIO</color>   " : "";
        var header = UIKit.Text(headerParent,
            $"{Escape(speaker).ToUpperInvariant()}   {channel}<color=#{Theme.ToHex(Theme.TextFaint)}>{StoryTime(message.StoryAt)}</color>",
            Theme.FontXS, mine ? Theme.TextDim : voice != null ? Theme.Good : Theme.Accent, wrap: false);
        header.characterSpacing = 3f;

        var toolsWidth = 0f;
        if (editable)
        {
            UIKit.Layout(header, flexibleWidth: 1);
            var tools = UIKit.Node("Tools", headerParent);
            UIKit.HStack(tools, 14, null, expandHeight: false);
            var group = tools.gameObject.AddComponent<CanvasGroup>();
            ShowTools(group, false);
            var edit = Tool(tools, "Edit", () => BeginEdit(message, row.gameObject));
            toolsWidth = edit.GetPreferredValues(edit.text, 9999, 0).x;
            if (mine)
            {
                var delete = Tool(tools, "Delete", () => ConfirmDelete(message, row.gameObject));
                toolsWidth += 14 + delete.GetPreferredValues(delete.text, 9999, 0).x;
            }

            toolsWidth += 16;
            bubble.raycastTarget = true;
            UIKit.OnHover(bubble.gameObject, () => ShowTools(group, _editRow != row.gameObject), () => ShowTools(group, false));
        }

        var body = UIKit.Text(bubble.transform, Format(text), Theme.FontS + 1, Theme.Text);
        body.name = "Body";
        body.lineSpacing = 6f;

        // Size the bubble to its text, up to a readable maximum width
        var max = MaxBubbleWidth();
        var textWidth = body.GetPreferredValues(body.text, max - 38, 0).x;
        var headerWidth = header.GetPreferredValues(header.text, 9999, 0).x + toolsWidth;
        var width = Mathf.Clamp(Mathf.Max(textWidth, headerWidth) + 40, 160, max);
        UIKit.Layout(bubble, preferredWidth: width);
        return row.gameObject;
    }

    /// <summary>A small word in a bubble's header that acts as a button.</summary>
    private static TextMeshProUGUI Tool(Transform parent, string label, Action onClick)
    {
        var text = UIKit.Text(parent, label, Theme.FontXS - 1, Color.white, TextAlignmentOptions.MidlineRight, FontStyles.UpperCase, wrap: false);
        text.characterSpacing = 3f;
        text.raycastTarget = true;
        var button = text.gameObject.AddComponent<Button>();
        button.targetGraphic = text;
        var colors = button.colors;
        colors.normalColor = Theme.TextDim;
        colors.highlightedColor = Theme.AccentBright;
        colors.selectedColor = Theme.TextDim;
        colors.pressedColor = Theme.Accent;
        colors.colorMultiplier = 1f;
        colors.fadeDuration = 0.08f;
        button.colors = colors;
        button.onClick.AddListener(() => onClick());
        return text;
    }

    private static void ShowTools(CanvasGroup group, bool show)
    {
        if (group == null)
        {
            return;
        }

        group.alpha = show ? 1f : 0f;
        group.interactable = show;
        group.blocksRaycasts = show;
    }

    /// <summary>Turns a bubble into a text box with the message in it, to be saved or put back.</summary>
    private void BeginEdit(ChatMessage message, GameObject row)
    {
        if (!CanChange(message))
        {
            return;
        }

        CancelEdit();
        var bubble = row.transform.Find("Bubble");
        var body = bubble?.Find("Body");
        if (body == null)
        {
            return;
        }

        body.gameObject.SetActive(false);
        ShowTools(bubble.GetComponentInChildren<CanvasGroup>(), false);
        UIKit.Layout(bubble.GetComponent<Image>(), preferredWidth: MaxBubbleWidth());

        var input = UIKit.Input(bubble, "", multiline: true, height: ComposerMinHeight, characterLimit: 4000);
        input.text = message.Text;
        input.onValidateInput = new Func<string, int, char, char>(OnValidateEdit);
        input.onValueChanged.AddListener(_ => FitInput(input, ComposerMinHeight, 420f));

        var buttons = UIKit.Node("EditButtons", bubble);
        UIKit.HStack(buttons, 8, null, expandHeight: false, align: TextAnchor.MiddleRight);
        UIKit.Spacer(buttons);
        UIKit.Text(buttons, "Enter to save", Theme.FontXS, Theme.TextFaint, TextAlignmentOptions.MidlineRight, wrap: false);
        UIKit.Button(buttons, "Cancel", CancelEdit, ButtonStyle.Ghost, height: 32);
        UIKit.Button(buttons, "Save", () => _saveEditRequested = true, ButtonStyle.Primary, height: 32);

        _editMessage = message;
        _editRow = row;
        _editInput = input;
        _screen.StartCoroutine(FocusEditNextFrame(input));
    }

    private IEnumerator FocusEditNextFrame(TMP_InputField input)
    {
        yield return null;
        if (input == null || input != _editInput)
        {
            yield break;
        }

        FitInput(input, ComposerMinHeight, 420f);
        input.ActivateInputField();
        input.MoveTextEnd(false);
    }

    // Enter saves the edit, Shift+Enter is a new line, as in the composer
    private char OnValidateEdit(string text, int charIndex, char added)
    {
        if (added == '\n' || added == '\r')
        {
            var enterPressed = Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);
            var shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            if (enterPressed && !shift)
            {
                _saveEditRequested = true;
                return '\0';
            }

            return '\n';
        }

        return added;
    }

    /// <summary>Puts the bubble being edited back as it was.</summary>
    private void CancelEdit()
    {
        if (_editRow != null && _editMessage != null)
        {
            ReplaceRow(_editRow, _editMessage);
        }

        _editMessage = null;
        _editRow = null;
        _editInput = null;
    }

    private async void SaveEdit()
    {
        var message = _editMessage;
        var input = _editInput;
        if (message == null || input == null || _companion == null || !CanChange(message))
        {
            return;
        }

        var text = (input.text ?? "").Trim();
        if (text.Length == 0)
        {
            _screen.ShowToast("A message can't be empty. Delete it instead.", error: true);
            return;
        }

        if (text == message.Text)
        {
            CancelEdit();
            return;
        }

        var token = _loadToken;
        input.interactable = false;
        try
        {
            var result = await CompanionApi.EditMessage(_companion.Id, message.Id, text);
            if (token != _loadToken || message != _editMessage)
            {
                return;
            }

            message.Text = result.Message?.Text ?? text;
            CancelEdit(); // rebuilds the bubble with the new text
        }
        catch (ApiException ex)
        {
            if (token != _loadToken)
            {
                return;
            }

            _screen.ShowToast(ex.Message, error: true);
            if (input != null)
            {
                input.interactable = true;
            }
        }
    }

    private void ConfirmDelete(ChatMessage message, GameObject row)
    {
        if (!CanChange(message))
        {
            return;
        }

        _screen.Modal.Show(
            "Delete message",
            "Take this message out of the conversation? It can't be brought back.",
            560,
            ("Cancel", ButtonStyle.Ghost, null),
            ("Delete", ButtonStyle.Danger, () => Delete(message, row)));
    }

    private async void Delete(ChatMessage message, GameObject row)
    {
        var token = _loadToken;
        try
        {
            await CompanionApi.DeleteMessage(_companion.Id, message.Id);
            if (token == _loadToken)
            {
                if (message == _editMessage)
                {
                    _editMessage = null;
                    _editRow = null;
                    _editInput = null;
                }

                RemoveRow(row);
            }
        }
        catch (ApiException ex)
        {
            if (token == _loadToken)
            {
                _screen.ShowToast(ex.Message, error: true);
            }
        }
    }

    /// <summary>False, with a word to the player, while a message can't be touched yet.</summary>
    private bool CanChange(ChatMessage message)
    {
        if (_companion == null || message == null)
        {
            return false;
        }

        if (_busy)
        {
            _screen.ShowToast($"Wait for {_companion.Name} to finish first.");
            return false;
        }

        // Still on its way to the server: it has no id there yet
        return !string.IsNullOrEmpty(message.Id) && !message.Id.StartsWith("local-");
    }

    /// <summary>Draws a message's bubble again in the same place.</summary>
    private void ReplaceRow(GameObject old, ChatMessage message)
    {
        var index = _rows.FindIndex(r => r.Row == old);
        if (index < 0 || old == null)
        {
            return;
        }

        var row = BuildBubbleRow(message, message.Text, null);
        row.transform.SetSiblingIndex(old.transform.GetSiblingIndex());
        _rows[index] = (message, row);
        UnityEngine.Object.Destroy(old);
    }

    /// <summary>Grows a text box with its text, up to a limit.</summary>
    private void FitInput(TMP_InputField input, float min, float max)
    {
        var width = input.textViewport.rect.width;
        if (width <= 1f)
        {
            return; // not laid out yet
        }

        var text = input.text ?? "";
        var probe = text.EndsWith("\n") ? text + "." : text;
        var height = Mathf.Clamp(input.textComponent.GetPreferredValues(probe, width, 0).y + 28f, min, max);
        var size = input.GetComponent<LayoutElement>();
        if (!Mathf.Approximately(height, size.preferredHeight))
        {
            size.minHeight = height;
            size.preferredHeight = height;
        }
    }

    private float MaxBubbleWidth()
    {
        var viewport = _scroll.viewport.rect.width;
        return viewport > 200 ? Mathf.Min(viewport * 0.74f, 980f) : 820f;
    }

    private static void SetPending(GameObject row, bool pending)
    {
        if (row == null)
        {
            return;
        }

        var group = row.GetComponent<CanvasGroup>() ?? row.AddComponent<CanvasGroup>();
        group.alpha = pending ? 0.55f : 1f;
    }

    private void RemoveRow(GameObject row)
    {
        if (row != null && row == _editRow)
        {
            _editMessage = null;
            _editRow = null;
            _editInput = null;
        }

        _rows.RemoveAll(r => r.Row == row);
        if (row != null)
        {
            UnityEngine.Object.Destroy(row);
        }
    }

    private void Clear()
    {
        _editMessage = null;
        _editRow = null;
        _editInput = null;
        _rows.Clear();
        UIKit.DestroyChildren(_content);
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        foreach (var choice in _choiceList.GetComponentsInChildren<Button>(true))
        {
            choice.interactable = !busy;
        }

        _sendButton.interactable = !busy;
        _regenerateButton.interactable = !busy;
        _resetButton.interactable = !busy;
        _restButton.interactable = !busy;
        _workButton.interactable = !busy;
        _skipButton.interactable = !busy;
        _debriefButton.interactable = !busy;
        _checkInButton.interactable = !busy;
        _sendHomeButton.interactable = !busy;
        _askButton.interactable = !busy;
        _eveningButton.interactable = !busy;
    }

    private void SetTyping(bool on)
    {
        if (_typingRoutine != null)
        {
            _screen.StopCoroutine(_typingRoutine);
            _typingRoutine = null;
        }

        _typingRow.SetActive(on);
        if (on)
        {
            _typingRoutine = _screen.StartCoroutine(AnimateTyping());
        }
    }

    private IEnumerator AnimateTyping()
    {
        var name = _companion?.Name ?? "Companion";
        var dots = 0;
        while (true)
        {
            _typingText.text = $"{Escape(name)} is typing{new string('.', dots + 1)}";
            dots = (dots + 1) % 3;
            yield return new WaitForSecondsRealtime(0.4f);
        }
    }

    private void ShowError(string message, bool canRetry)
    {
        _errorText.text = message;
        _retryButton.gameObject.SetActive(canRetry);
        _errorRow.SetActive(true);
    }

    private void HideError() => _errorRow.SetActive(false);

    private void ScrollToBottom(bool force)
    {
        // Only follow new messages if the player hasn't scrolled up to read
        if (!force && _scroll.verticalNormalizedPosition > 0.08f)
        {
            return;
        }

        _screen.StartCoroutine(ScrollNextFrame());
    }

    private IEnumerator ScrollNextFrame()
    {
        yield return null;
        Canvas.ForceUpdateCanvases();
        _scroll.verticalNormalizedPosition = 0f;
    }

    /// <summary>When it was said, on her clock: "DAY 2 · 12:06". Nothing for messages from before the clock.</summary>
    private static string StoryTime(long? storyAt)
    {
        if (storyAt is not { } at || at < 0)
        {
            return "";
        }

        var minute = at % 1440;
        return $"DAY {at / 1440 + 1} · {minute / 60:00}:{minute % 60:00}";
    }

    /// <summary>The clock as the bar last showed it, in minutes since Day 1, for a message not yet stored.</summary>
    private long? PresenceClock()
    {
        if (_presence == null || _presence.Day <= 0 || string.IsNullOrEmpty(_presence.Time))
        {
            return null;
        }

        var parts = _presence.Time.Split(':');
        return parts.Length == 2 && int.TryParse(parts[0], out var h) && int.TryParse(parts[1], out var m)
            ? (_presence.Day - 1) * 1440L + h * 60 + m
            : (long?)null;
    }

    /// <summary>The player's debrief: a bordered card with a heading and one line per thing told.</summary>
    private GameObject BuildDebriefRow(ChatMessage message)
    {
        var row = UIKit.Node("Debrief", _content);
        UIKit.HStack(row, 0, UIKit.Pad(72, 72, 8, 8), controlWidth: true, expandWidth: true, expandHeight: false);

        var card = UIKit.Box(row, "Card", Theme.PanelRaised);
        UIKit.Border(card, Theme.AccentDim);
        UIKit.VStack(card, 4, UIKit.Pad(18, 18, 10, 12));
        UIKit.Layout(card, flexibleWidth: 1);

        var lines = (message.Text ?? "").Split('\n');
        var heading = UIKit.Text(card.transform, "DEBRIEF" + (StoryTime(message.StoryAt) is { Length: > 0 } when ? $"   <color=#{Theme.ToHex(Theme.TextFaint)}>{when}</color>" : ""),
            Theme.FontXS, Theme.Accent, wrap: false);
        heading.characterSpacing = 3f;
        UIKit.Text(card.transform, Escape(lines[0]), Theme.FontS, Theme.TextDim, style: FontStyles.Italic);
        for (var i = 1; i < lines.Length; i++)
        {
            if (lines[i].Trim().Length > 0)
            {
                UIKit.Text(card.transform, "·  " + Escape(lines[i].Trim()), Theme.FontS, Theme.Text);
            }
        }

        return row.gameObject;
    }

    // ---------- text formatting ----------

    private static readonly Regex VoiceRegex = new Regex(@"^\[([^\]\n]+)\][ \t]*", RegexOptions.Compiled);

    /// <summary>
    /// Splits a scripted line into who says what: a paragraph opening with "[Tower]" is that voice,
    /// any other paragraph is hers (voice null). Free chat is never split, so the model can't put
    /// words in someone else's mouth.
    /// </summary>
    private static List<(string Voice, string Text)> Parts(ChatMessage message)
    {
        var parts = new List<(string Voice, string Text)>();
        if (message.Role != Roles.Companion || !message.Scripted)
        {
            parts.Add((null, message.Text));
            return parts;
        }

        foreach (var paragraph in message.Text.Split(new[] { "\n\n" }, StringSplitOptions.None))
        {
            var match = VoiceRegex.Match(paragraph);
            var voice = match.Success ? match.Groups[1].Value.Trim() : null;
            var text = paragraph.Substring(match.Length);
            var last = parts.Count - 1;
            if (last >= 0 && parts[last].Voice == voice)
            {
                parts[last] = (voice, parts[last].Text + "\n\n" + text);
            }
            else
            {
                parts.Add((voice, text));
            }
        }

        return parts;
    }

    private static readonly Regex BoldRegex = new Regex(@"\*\*([^*\n]+?)\*\*", RegexOptions.Compiled);
    private static readonly Regex ActionRegex = new Regex(@"\*([^*\n]+?)\*", RegexOptions.Compiled);

    /// <summary>Plain text in, TMP rich text out: escapes tags, renders **bold** and *actions*.</summary>
    internal static string Format(string raw, Color? actions = null)
    {
        var text = Escape(raw);
        text = BoldRegex.Replace(text, "<b>$1</b>");
        text = ActionRegex.Replace(text, $"<i><color=#{Theme.ToHex(actions ?? Theme.TextDim)}>$1</color></i>");
        return text;
    }

    private static string Escape(string raw) =>
        string.IsNullOrEmpty(raw) ? "" : Normalize(raw).Replace("<", "<noparse><</noparse>");

    /// <summary>
    /// Models love typographic punctuation the game's font may not have; map it to plain ASCII.
    /// </summary>
    private static string Normalize(string s) => s
        .Replace('\u2018', '\'').Replace('\u2019', '\'')
        .Replace('\u201C', '"').Replace('\u201D', '"')
        .Replace("\u2014", " - ").Replace('\u2013', '-')
        .Replace("\u2026", "...")
        .Replace('\u00A0', ' ');
}
