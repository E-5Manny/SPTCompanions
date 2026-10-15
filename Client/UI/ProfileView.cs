using System;
using SPTCompanions.Client.Net;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SPTCompanions.Client.UI;

/// <summary>
/// The PROFILE tab: the player, as they describe themselves. What they write here is given to the AI,
/// so she knows who she is talking to, and the name replaces the PMC's nickname in her chat and scenes.
/// Kept per save.
/// </summary>
public class ProfileView
{
    private static readonly string[] PronounChoices = { "she/her", "he/him", "they/them" };

    private readonly CompanionScreen _screen;
    private RectTransform _root;
    private ScrollRect _scroll;

    private TMP_InputField _name;
    private TMP_InputField _gender;
    private TMP_InputField _pronouns;
    private TMP_InputField _age;
    private TMP_InputField _appearance;
    private TMP_InputField _background;

    private TextMeshProUGUI _dirtyLabel;
    private Button _saveButton;
    private Button _revertButton;

    private PlayerProfile _loaded = new PlayerProfile();
    private string _nickname;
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

        UIKit.Text(content,
            "Who you are, for her: everything here is what she knows about you, beyond what happens between the two of you. " +
            "All of it is optional.",
            Theme.FontS, Theme.TextDim);

        // Short fields two to a row, at fixed proportions so their boxes line up
        var identity = Row(content, "Identity");
        _name = Field(identity, "Name", null, multiline: false, height: 44, limit: 40, flexible: 3);
        _age = Field(identity, "Age", null, multiline: false, height: 44, limit: 20, flexible: 1);

        var who = Row(content, "Who");
        _gender = Field(who, "Gender", null, multiline: false, height: 44, limit: 40, flexible: 1);

        // Common answers a click away, beside the box; anything else can be typed
        _pronouns = Field(who, "Pronouns", null, multiline: false, height: 44, limit: 30, flexible: 1, beside: row =>
        {
            foreach (var choice in PronounChoices)
            {
                var value = choice;
                UIKit.Button(row, choice, () => _pronouns.text = value, ButtonStyle.Secondary, height: 44);
            }
        });

        _appearance = Field(content, "Looks",
            "What she sees: build, face, hair, scars, tattoos, what you wear out of a raid.",
            multiline: true, height: 130, limit: 1500);
        _background = Field(content, "Background",
            "Who you were before Tarkov and how you ended up here, what you're like. Write it as plain facts.",
            multiline: true, height: 200, limit: 3000);

        UIKit.Rule(_root);
        var footer = UIKit.Node("Footer", _root);
        UIKit.HStack(footer, 10, UIKit.Pad(28, 28, 14, 14), expandHeight: false);
        UIKit.Layout(footer, minHeight: 70, preferredHeight: 70);
        UIKit.Spacer(footer);
        _dirtyLabel = UIKit.Text(footer, "", Theme.FontS, Theme.AccentBright, TextAlignmentOptions.MidlineRight, FontStyles.Italic, wrap: false);
        _revertButton = UIKit.Button(footer, "Revert", Revert, ButtonStyle.Ghost, height: 40);
        _saveButton = UIKit.Button(footer, "Save", Save, ButtonStyle.Primary, height: 40, width: 140);
        SetDirty(false);
    }

    /// <summary>Shows the profile as the server has it; <paramref name="nickname"/> is the PMC's name, used when no name is given.</summary>
    public void Load(PlayerProfile profile, string nickname)
    {
        _loaded = Copy(profile ?? new PlayerProfile());
        _nickname = nickname ?? _nickname;

        // Shown inside the empty box, so the Name and Age boxes stay level
        ((TMP_Text)_name.placeholder).text = string.IsNullOrWhiteSpace(_nickname)
            ? "Empty: your PMC's name"
            : $"Empty: your PMC's name, {_nickname}";
        _suppress = true;
        try
        {
            _name.text = _loaded.Name;
            _gender.text = _loaded.Gender;
            _pronouns.text = _loaded.Pronouns;
            _age.text = _loaded.Age;
            _appearance.text = _loaded.Appearance;
            _background.text = _loaded.Background;
        }
        finally
        {
            _suppress = false;
        }

        SetDirty(false);
        _scroll.verticalNormalizedPosition = 1f;
    }

    /// <summary>Drops unsaved edits.</summary>
    public void Discard() => Load(_loaded, null);

    private PlayerProfile Collect() => new PlayerProfile
    {
        Name = _name.text.Trim(),
        Gender = _gender.text.Trim(),
        Pronouns = _pronouns.text.Trim(),
        Age = _age.text.Trim(),
        Appearance = _appearance.text.Trim(),
        Background = _background.text.Trim(),
    };

    private async void Save()
    {
        if (_saving)
        {
            return;
        }

        _saving = true;
        _saveButton.interactable = false;
        try
        {
            var response = await CompanionApi.SavePlayer(Collect());
            _loaded = Copy(response.Player);
            Load(_loaded, null);
            _screen.OnPlayerSaved(response.Player, response.PlayerName);
            _screen.ShowToast("Saved. She'll know you by this from now on.");
        }
        catch (ApiException ex)
        {
            _screen.ShowToast(ex.Message, error: true);
        }
        finally
        {
            _saving = false;
            _saveButton.interactable = IsDirty;
        }
    }

    private void Revert() => Load(_loaded, null);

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

    private static PlayerProfile Copy(PlayerProfile p) => new PlayerProfile
    {
        Name = p.Name ?? "",
        Gender = p.Gender ?? "",
        Pronouns = p.Pronouns ?? "",
        Age = p.Age ?? "",
        Appearance = p.Appearance ?? "",
        Background = p.Background ?? "",
    };

    private static RectTransform Row(Transform parent, string name)
    {
        var row = UIKit.Node(name, parent);
        UIKit.HStack(row, 16, null, controlHeight: true, expandWidth: true, expandHeight: false, align: TextAnchor.UpperLeft);
        return row;
    }

    /// <summary>
    /// A caption, an optional line of help and the box. In a row, <paramref name="flexible"/> is the
    /// field's share of the width. <paramref name="beside"/> adds things on the box's own line.
    /// </summary>
    private TMP_InputField Field(Transform parent, string title, string help, bool multiline, float height, int limit,
        float flexible = -1, Action<Transform> beside = null)
    {
        var column = UIKit.Node(title, parent);
        UIKit.VStack(column, 6);
        if (flexible > 0)
        {
            // Preferred widths of zero, so the row splits by the shares alone and not by what is inside
            UIKit.Layout(column, minWidth: 0, preferredWidth: 0, flexibleWidth: flexible);
        }

        var gap = UIKit.Node("Gap", column);
        UIKit.Layout(gap, minHeight: 8, preferredHeight: 8);
        UIKit.Caption(column, title);
        if (!string.IsNullOrEmpty(help))
        {
            UIKit.Text(column, help, Theme.FontXS, Theme.TextDim);
        }

        Transform line = column;
        if (beside != null)
        {
            line = UIKit.Node("Line", column);
            UIKit.HStack(line, 8, null, controlWidth: true, controlHeight: true, expandWidth: false, expandHeight: false);
        }

        var input = UIKit.Input(line, "", multiline, height, limit);
        input.onValueChanged.AddListener(_ => SetDirty(true));
        if (beside != null)
        {
            UIKit.Layout(input, minWidth: 0, preferredWidth: 0, flexibleWidth: 1);
            beside(line);
        }

        return input;
    }
}
