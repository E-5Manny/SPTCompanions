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
/// Portrait chooser: a gallery of images from the plugin's Portraits folder, plus a Windows file
/// browser for anything else. Images are resized client-side before uploading.
/// </summary>
public class PortraitPicker
{
    private const int MaxGallery = 48;
    private static readonly string[] Extensions = { ".png", ".jpg", ".jpeg" };

    private readonly CompanionScreen _screen;
    private readonly List<Texture2D> _thumbnails = new List<Texture2D>();
    private Companion _companion;
    private bool _busy;

    public PortraitPicker(CompanionScreen screen)
    {
        _screen = screen;
    }

    public void Open(Companion companion)
    {
        _companion = companion;
        var hasPortrait = companion.PortraitFile != null;

        var actions = new List<(string, ButtonStyle, Action)>
        {
            ("Cancel", ButtonStyle.Ghost, null),
            ("Open folder", ButtonStyle.Secondary, OpenFolder),
        };
        if (hasPortrait)
        {
            actions.Add(("Remove portrait", ButtonStyle.Danger, Remove));
        }

        actions.Add(("Browse files...", ButtonStyle.Primary, Browse));

        var extra = _screen.Modal.Show(
            $"Portrait for {companion.Name}",
            "Pick an image from your Portraits folder, or browse for any PNG or JPG. Tall images (3:4) look best.",
            980,
            actions.ToArray());
        _screen.Modal.OnHidden = ReleaseThumbnails;

        BuildGallery(extra);
    }

    private void BuildGallery(RectTransform parent)
    {
        ReleaseThumbnails();
        var files = ListImages();
        if (files.Count == 0)
        {
            var hint = UIKit.Text(parent,
                $"Your Portraits folder is empty. Drop images into:\n<color=#{Theme.ToHex(Theme.AccentBright)}>{CompanionsPlugin.PortraitFolder}</color>",
                Theme.FontS, Theme.TextDim);
            hint.lineSpacing = 8f;
            return;
        }

        var scroll = UIKit.Scroll(parent, out var content);
        UIKit.Layout(scroll, minHeight: 460, preferredHeight: 460, flexibleWidth: 1);
        var grid = content.gameObject.AddComponent<GridLayoutGroup>();
        grid.cellSize = new Vector2(144, 192);
        grid.spacing = new Vector2(12, 12);
        grid.padding = UIKit.Pad(2, 14, 2, 2);

        foreach (var file in files)
        {
            Texture2D texture = null;
            try
            {
                var info = new FileInfo(file);
                if (info.Length <= 12 * 1024 * 1024)
                {
                    texture = ImageTools.Decode(File.ReadAllBytes(file));
                }
            }
            catch (Exception ex)
            {
                CompanionsPlugin.Log.LogWarning($"Skipping portrait {file}: {ex.Message}");
            }

            if (texture == null)
            {
                continue;
            }

            _thumbnails.Add(texture);
            var path = file;
            var cell = UIKit.Box(content, "Cell", Theme.Border, raycast: true);
            var button = cell.gameObject.AddComponent<Button>();
            button.targetGraphic = cell;
            var colors = button.colors;
            colors.normalColor = Theme.Border;
            colors.highlightedColor = Theme.AccentBright;
            colors.pressedColor = Theme.Accent;
            colors.selectedColor = Theme.Border;
            button.colors = colors;
            button.onClick.AddListener(() => Upload(path));

            var view = PortraitView.Create(cell.transform, "Thumb", 24);
            UIKit.Stretch((RectTransform)view.transform, 2, 2, 2, 2);
            view.Set(texture, Path.GetFileNameWithoutExtension(file));
        }
    }

    private static List<string> ListImages()
    {
        try
        {
            return Directory.GetFiles(CompanionsPlugin.PortraitFolder)
                .Where(f => Extensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .Take(MaxGallery)
                .ToList();
        }
        catch
        {
            return new List<string>();
        }
    }

    private async void Browse()
    {
        var path = await FileDialog.PickImageAsync("Choose a portrait", CompanionsPlugin.PortraitFolder);
        if (!string.IsNullOrEmpty(path))
        {
            Upload(path);
        }
    }

    private static void OpenFolder()
    {
        Application.OpenURL("file:///" + CompanionsPlugin.PortraitFolder.Replace('\\', '/'));
    }

    private async void Upload(string path)
    {
        if (_busy || _companion == null)
        {
            return;
        }

        _busy = true;
        _screen.Modal.Hide();
        var companion = _companion;
        Texture2D preview = null;
        try
        {
            var original = await Task.Run(() => File.ReadAllBytes(path));
            var data = ImageTools.PrepareUpload(original, out preview);
            var ext = data.Length > 1 && data[0] == 0x89 ? ".png" : ".jpg";
            var response = await CompanionApi.SetPortrait(companion.Id, Path.GetFileNameWithoutExtension(path) + ext, data);
            _screen.OnPortraitChanged(companion.Id, response.Version, preview);
            preview = null; // now owned by the cache
            _screen.ShowToast("Portrait updated.");
        }
        catch (ApiException ex)
        {
            _screen.ShowToast(ex.Message, error: true);
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"Portrait upload failed: {ex}");
            _screen.ShowToast("Couldn't read that image.", error: true);
        }
        finally
        {
            if (preview != null)
            {
                UnityEngine.Object.Destroy(preview);
            }

            _busy = false;
        }
    }

    private async void Remove()
    {
        var companion = _companion;
        try
        {
            var response = await CompanionApi.ClearPortrait(companion.Id);
            _screen.OnPortraitChanged(companion.Id, response.Version, null);
            _screen.ShowToast("Portrait removed.");
        }
        catch (ApiException ex)
        {
            _screen.ShowToast(ex.Message, error: true);
        }
    }

    private void ReleaseThumbnails()
    {
        foreach (var texture in _thumbnails)
        {
            if (texture != null)
            {
                UnityEngine.Object.Destroy(texture);
            }
        }

        _thumbnails.Clear();
    }
}
