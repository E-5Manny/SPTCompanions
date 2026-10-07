using System.Collections.Generic;
using System.Linq;
using SPTCompanions.Client.Net;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SPTCompanions.Client.UI;

/// <summary>The PROFILE tab: identity, traits and the character card that drives the AI.</summary>
public class ProfileView
{
    private const int MaxTraits = 8;

    private readonly CompanionScreen _screen;
    private RectTransform _root;
    private ScrollRect _scroll;

    private TMP_InputField _name;
    private TMP_InputField _callsign;
    private TMP_InputField _tagline;
    private TMP_InputField _personality;
    private TMP_InputField _scenario;
    private TMP_InputField _speech;
    private TMP_InputField _greeting;
    private TMP_InputField _examples;
    private TMP_InputField _memory;

    private RectTransform _traitGrid;
    private TextMeshProUGUI _traitHint;
    private readonly Dictionary<string, Button> _traitButtons = new Dictionary<string, Button>();
    private readonly HashSet<string> _selectedTraits = new HashSet<string>();

    private TextMeshProUGUI _dirtyLabel;
    private Button _saveButton;
    private Button _revertButton;

    private Companion _loaded;
    private bool _suppress;
    private bool _saving;

    public ProfileView(CompanionScreen screen)
    {
        _screen = screen;
    }

    public GameObject Root => _root.gameObject;

    public bool IsDirty { get; private set; }

    public void Build(Transform parent)
    {
        _root = UIKit.Stretch(UIKit.Node("Profile", parent));
        UIKit.VStack(_root, 0);

        _scroll = UIKit.Scroll(_root, out var content);
        UIKit.Layout(_scroll, flexibleHeight: 1, flexibleWidth: 1);
        UIKit.VStack(content, 10, UIKit.Pad(28, 44, 22, 28));

        // Identity
        var identity = UIKit.Node("Identity", content);
        UIKit.HStack(identity, 16, null, controlHeight: true, expandWidth: true, expandHeight: false, align: TextAnchor.UpperLeft);
        _name = Field(identity, "Name", null, multiline: false, height: 44, limit: 40, flexible: 2);
        _callsign = Field(identity, "Callsign", null, multiline: false, height: 44, limit: 30, flexible: 1);
        _tagline = Field(content, "Tagline", "One line under the portrait, e.g. \"Ex-USEC field medic\".", multiline: false, height: 44, limit: 90);

        // Traits
        Section(content, "Traits", null);
        _traitHint = UIKit.Text(content, "Pick up to 8. Hover a trait to see how it shapes them.", Theme.FontXS, Theme.TextDim);
        _traitGrid = UIKit.Node("TraitGrid", content);
        var grid = _traitGrid.gameObject.AddComponent<GridLayoutGroup>();
        grid.cellSize = new Vector2(190, 40);
        grid.spacing = new Vector2(8, 8);
        grid.startAxis = GridLayoutGroup.Axis.Horizontal;
        grid.childAlignment = TextAnchor.UpperLeft;

        // Character card
        _personality = Field(content, "Personality",
            "This is the AI context for your companion, written like a character card: who they are, their past, how they act, " +
            "what they want, and how they feel about you. Use {{char}} for their name and {{user}} for yours.",
            multiline: true, height: 280, limit: 12000);
        _scenario = Field(content, "Scenario",
            "Optional. The situation you two are in, e.g. \"{{char}} has been running raids with {{user}} for a few weeks.\"",
            multiline: true, height: 110, limit: 4000);
        _speech = Field(content, "Speech style",
            "Optional. How they talk: accent, slang, swearing, short or long answers.",
            multiline: false, height: 44, limit: 1000);
        _greeting = Field(content, "First message",
            "Optional. What they say when a new conversation starts.",
            multiline: true, height: 110, limit: 3000);
        _examples = Field(content, "Example dialogue",
            "Optional. Sample lines showing their voice. Used as style reference only.",
            multiline: true, height: 150, limit: 6000);
        _memory = Field(content, "Long-term memory",
            "Written automatically as you talk, so they remember older conversations. You can edit or clear it.",
            multiline: true, height: 150, limit: 8000);

        // Footer
        UIKit.Rule(_root);
        var footer = UIKit.Node("Footer", _root);
        UIKit.HStack(footer, 10, UIKit.Pad(28, 28, 14, 14), expandHeight: false);
        UIKit.Layout(footer, minHeight: 70, preferredHeight: 70);
        UIKit.Button(footer, "Dismiss companion", _screen.ConfirmDeleteCurrent, ButtonStyle.Danger, height: 40);
        UIKit.Spacer(footer);
        _dirtyLabel = UIKit.Text(footer, "", Theme.FontS, Theme.AccentBright, TextAlignmentOptions.MidlineRight, FontStyles.Italic, wrap: false);
        _revertButton = UIKit.Button(footer, "Revert", Revert, ButtonStyle.Ghost, height: 40);
        _saveButton = UIKit.Button(footer, "Save", Save, ButtonStyle.Primary, height: 40, width: 140);
        SetDirty(false);
    }

    public void BuildTraits(IEnumerable<TraitDefinition> traits)
    {
        UIKit.DestroyChildren(_traitGrid);
        _traitButtons.Clear();
        foreach (var trait in traits)
        {
            var id = trait.Id;
            var button = UIKit.Button(_traitGrid, trait.Label, () => ToggleTrait(id), ButtonStyle.Secondary, height: 40);
            UIKit.OnHover(button.gameObject,
                () => _traitHint.text = $"<color=#{Theme.ToHex(Theme.AccentBright)}>{trait.Label}</color>  {trait.Description}",
                () => _traitHint.text = "Pick up to 8. Hover a trait to see how it shapes them.");
            _traitButtons[id] = button;
        }

        RenderTraits();
    }

    public void Load(Companion companion)
    {
        _loaded = companion?.Clone();
        _suppress = true;
        try
        {
            _name.text = companion?.Name ?? "";
            _callsign.text = companion?.Callsign ?? "";
            _tagline.text = companion?.Tagline ?? "";
            _personality.text = companion?.Personality ?? "";
            _scenario.text = companion?.Scenario ?? "";
            _speech.text = companion?.SpeechStyle ?? "";
            _greeting.text = companion?.Greeting ?? "";
            _examples.text = companion?.ExampleDialogue ?? "";
            _memory.text = companion?.Memory ?? "";
            _selectedTraits.Clear();
            foreach (var id in companion?.Traits ?? new List<string>())
            {
                _selectedTraits.Add(id);
            }

            RenderTraits();
        }
        finally
        {
            _suppress = false;
        }

        SetDirty(false);
        _scroll.verticalNormalizedPosition = 1f;
    }

    public void FocusName()
    {
        _name.ActivateInputField();
        _name.selectionAnchorPosition = 0;
        _name.selectionFocusPosition = _name.text.Length;
    }

    private Companion Collect()
    {
        var c = _loaded?.Clone() ?? new Companion();
        c.Name = _name.text.Trim();
        c.Callsign = _callsign.text.Trim();
        c.Tagline = _tagline.text.Trim();
        c.Personality = _personality.text;
        c.Scenario = _scenario.text;
        c.SpeechStyle = _speech.text;
        c.Greeting = _greeting.text;
        c.ExampleDialogue = _examples.text;
        c.Memory = _memory.text;
        c.Traits = _traitButtons.Keys.Where(_selectedTraits.Contains).ToList(); // keep catalog order
        return c;
    }

    private async void Save()
    {
        if (_saving || _loaded == null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(_name.text))
        {
            _screen.ShowToast("Give them a name first.", error: true);
            return;
        }

        _saving = true;
        _saveButton.interactable = false;
        try
        {
            var saved = await _screen.SaveCompanion(Collect());
            if (saved != null)
            {
                Load(saved);
                _screen.ShowToast($"{saved.Name} saved.");
            }
        }
        finally
        {
            _saving = false;
            _saveButton.interactable = IsDirty;
        }
    }

    private void Revert()
    {
        Load(_loaded);
    }

    private void ToggleTrait(string id)
    {
        if (_selectedTraits.Contains(id))
        {
            _selectedTraits.Remove(id);
        }
        else if (_selectedTraits.Count >= MaxTraits)
        {
            _screen.ShowToast($"Up to {MaxTraits} traits. Remove one first.", error: true);
            return;
        }
        else
        {
            _selectedTraits.Add(id);
        }

        RenderTraits();
        SetDirty(true);
    }

    private void RenderTraits()
    {
        foreach (var pair in _traitButtons)
        {
            UIKit.ApplyStyle(pair.Value, _selectedTraits.Contains(pair.Key) ? ButtonStyle.Primary : ButtonStyle.Secondary);
        }
    }

    private void SetDirty(bool dirty)
    {
        if (_suppress)
        {
            return;
        }

        IsDirty = dirty;
        _dirtyLabel.text = dirty ? "Unsaved changes" : "";
        _saveButton.interactable = dirty && !_saving;
        _revertButton.interactable = dirty;
    }

    private void Section(Transform parent, string title, string help)
    {
        var spacer = UIKit.Node("Gap", parent);
        UIKit.Layout(spacer, minHeight: 8, preferredHeight: 8);
        UIKit.Caption(parent, title);
        if (!string.IsNullOrEmpty(help))
        {
            UIKit.Text(parent, help, Theme.FontXS, Theme.TextDim);
        }
    }

    private TMP_InputField Field(Transform parent, string title, string help, bool multiline, float height, int limit, float flexible = -1)
    {
        var column = UIKit.Node(title, parent);
        UIKit.VStack(column, 6);
        if (flexible > 0)
        {
            UIKit.Layout(column, flexibleWidth: flexible);
        }

        Section(column, title, help);
        var input = UIKit.Input(column, "", multiline, height, limit);
        input.onValueChanged.AddListener(_ => SetDirty(true));
        return input;
    }
}
