using System;
using System.Collections.Generic;
using SPTCompanions.Client.Net;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SPTCompanions.Client.UI;

/// <summary>
/// "Change portrait": her own portraits, the ones in clothes she can wear by now. The first choice has none picked,
/// so her portrait goes with what she wears.
/// </summary>
public class PortraitPicker
{
    private const float CellWidth = 180f;
    private const float PictureHeight = 240f;
    private const float CellHeight = 274f;
    private const float Gap = 14f;
    private const int PerRow = 4;

    private readonly CompanionScreen _screen;
    private readonly List<Texture2D> _pictures = new List<Texture2D>();
    private bool _busy;

    public PortraitPicker(CompanionScreen screen)
    {
        _screen = screen;
    }

    public async void Open(Companion companion)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        try
        {
            var response = await CompanionApi.PortraitChoices(companion.Id);
            if (CompanionScreen.IsOpen && _screen.Current?.Id == companion.Id)
            {
                Show(companion, response.Choices);
            }
        }
        catch (ApiException ex)
        {
            _screen.ShowToast(ex.Message, error: true);
        }
        finally
        {
            _busy = false;
        }
    }

    private void Show(Companion companion, List<PortraitChoice> choices)
    {
        var body = _screen.Modal.Show(
            $"{companion.Name}'s portrait",
            "Her portrait goes with what she wears, when there is one in it. Pick one to keep it whatever she has on.",
            2 * 32 + PerRow * CellWidth + (PerRow - 1) * Gap + 20f,
            ("Close", ButtonStyle.Ghost, null));
        Release();
        _screen.Modal.OnHidden = Release;

        var rows = Mathf.Min(2, (choices.Count + PerRow - 1) / PerRow);
        var height = rows * CellHeight + (rows - 1) * Gap + 4f;
        var scroll = UIKit.Scroll(body, out var content);
        UIKit.Layout(scroll, minHeight: height, preferredHeight: height, flexibleWidth: 1);
        var grid = content.gameObject.AddComponent<GridLayoutGroup>();
        grid.cellSize = new Vector2(CellWidth, CellHeight);
        grid.spacing = new Vector2(Gap, Gap);
        grid.padding = UIKit.Pad(2, 2, 2, 2);
        foreach (var choice in choices)
        {
            Cell(content, companion, choice);
        }
    }

    private void Cell(Transform parent, Companion companion, PortraitChoice choice)
    {
        var cell = UIKit.Node("Portrait", parent);
        var frame = UIKit.Box(cell, "Frame", Color.white, raycast: true);
        Top(frame.rectTransform, 0f, PictureHeight);
        var button = frame.gameObject.AddComponent<Button>();
        button.targetGraphic = frame;
        var colors = button.colors;
        colors.normalColor = colors.selectedColor = choice.Picked ? Theme.Accent : Theme.Border;
        colors.highlightedColor = Theme.AccentBright;
        colors.pressedColor = Theme.Accent;
        button.colors = colors;
        button.onClick.AddListener(() => Pick(companion, choice));

        Texture2D picture = null;
        try
        {
            picture = string.IsNullOrEmpty(choice.DataBase64) ? null : ImageTools.Decode(Convert.FromBase64String(choice.DataBase64));
        }
        catch (FormatException ex)
        {
            CompanionsPlugin.Log.LogWarning($"Portrait {choice.Id} can't be shown: {ex.Message}");
        }

        if (picture != null)
        {
            _pictures.Add(picture);
        }

        var view = PortraitView.Create(frame.transform, "Picture", 24);
        UIKit.Stretch((RectTransform)view.transform, 3, 3, 3, 3);
        view.Set(picture, companion.Name);

        var name = UIKit.Text(cell, choice.Name, Theme.FontXS, choice.Picked ? Theme.AccentBright : Theme.TextDim, TextAlignmentOptions.Top, wrap: false);
        Top(name.rectTransform, PictureHeight + 8f, CellHeight - PictureHeight - 8f);
    }

    /// <summary>A strip across the cell, so far from its top.</summary>
    private static void Top(RectTransform rect, float from, float height)
    {
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = Vector2.one;
        rect.pivot = new Vector2(0.5f, 1f);
        rect.offsetMin = new Vector2(0f, -from - height);
        rect.offsetMax = new Vector2(0f, -from);
    }

    private async void Pick(Companion companion, PortraitChoice choice)
    {
        if (_busy)
        {
            return;
        }

        _screen.Modal.Hide();
        if (choice.Picked)
        {
            return;
        }

        _busy = true;
        try
        {
            var response = await CompanionApi.PickPortrait(companion.Id, choice.Id);
            _screen.OnPortraitVersion(companion.Id, response.Version);
        }
        catch (ApiException ex)
        {
            _screen.ShowToast(ex.Message, error: true);
        }
        finally
        {
            _busy = false;
        }
    }

    private void Release()
    {
        foreach (var picture in _pictures)
        {
            if (picture != null)
            {
                UnityEngine.Object.Destroy(picture);
            }
        }

        _pictures.Clear();
    }
}
