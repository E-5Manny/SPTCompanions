using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using SPTCompanions.Client.Net;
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

    private readonly List<(ChatMessage Message, GameObject Row)> _rows = new List<(ChatMessage, GameObject)>();
    private Companion _companion;
    private int _loadToken;
    private bool _busy;
    private bool _sendRequested;
    private ServiceStatus _status;
    private SceneView _scene;
    private bool _loading;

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
        _input.onValidateInput = OnValidateInput;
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

        // Until the history arrives we don't know whether a scene is waiting, so show nothing yet
        var free = !inScene && !_loading;
        _choicePanel.SetActive(inScene);
        _composerRow.SetActive(free && aiReady);
        _actionsRow.SetActive(free && aiReady);

        _banner.SetActive(free && !aiReady);
        if (free && !aiReady)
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
        if (scene == null)
        {
            return;
        }

        foreach (var choice in scene.Choices)
        {
            var id = choice.Id;
            ChoiceButton(choice.Text, () => Choose(scene, id));
        }

        ScrollToBottom(force: true);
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

    private async void Choose(SceneView scene, string choiceId)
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
            var result = await CompanionApi.ChooseReply(_companion.Id, scene, choiceId);
            if (token != _loadToken)
            {
                return;
            }

            // Your reply appears at once; hers follows after a beat, as if she were answering
            _choicePanel.SetActive(false);
            foreach (var message in result.Messages)
            {
                // Each voice in her line gets its own beat; only her own parts show her typing
                foreach (var (voice, text) in Parts(message))
                {
                    if (message.Role == Roles.Companion)
                    {
                        SetTyping(voice == null);
                        await Task.Delay(TimeSpan.FromMilliseconds(Mathf.Clamp(400 + text.Length * 3, 600, 1600)));
                        if (token != _loadToken)
                        {
                            return;
                        }

                        SetTyping(false);
                    }

                    _rows.Add((message, BuildBubbleRow(message, text, voice)));
                    ScrollToBottom(force: true);
                }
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

            foreach (var message in history.Messages)
            {
                AddRow(message);
            }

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
        var row = UIKit.Node("Event", _content);
        UIKit.HStack(row, 14, UIKit.Pad(40, 40, 6, 6), controlWidth: true, expandWidth: false, expandHeight: false,
            align: TextAnchor.MiddleCenter);

        var left = UIKit.Box(row, "Line", Theme.Divider);
        UIKit.Layout(left, minHeight: 1, preferredHeight: 1, flexibleWidth: 1);
        var text = UIKit.Text(row, Escape(message.Text), Theme.FontXS, Theme.TextDim, TextAlignmentOptions.Center);
        var width = Mathf.Min(text.GetPreferredValues(text.text, 9999, 0).x + 4, MaxBubbleWidth());
        UIKit.Layout(text, preferredWidth: width);
        var right = UIKit.Box(row, "Line", Theme.Divider);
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
        var channel = voice != null ? $"<color=#{Theme.ToHex(Theme.TextFaint)}>RADIO</color>   " : "";
        var header = UIKit.Text(headerParent,
            $"{Escape(speaker).ToUpperInvariant()}   {channel}<color=#{Theme.ToHex(Theme.TextFaint)}>{FormatTime(message.CreatedAt)}</color>",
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
        input.onValidateInput = OnValidateEdit;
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

    private static string FormatTime(long unixSeconds)
    {
        if (unixSeconds <= 0)
        {
            return "";
        }

        var time = DateTimeOffset.FromUnixTimeSeconds(unixSeconds).ToLocalTime();
        return time.Date == DateTime.Today ? time.ToString("HH:mm") : time.ToString("dd MMM HH:mm");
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
    private static string Format(string raw)
    {
        var text = Escape(raw);
        text = BoldRegex.Replace(text, "<b>$1</b>");
        text = ActionRegex.Replace(text, $"<i><color=#{Theme.ToHex(Theme.TextDim)}>$1</color></i>");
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
