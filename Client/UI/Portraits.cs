using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using SPTCompanions.Client.Net;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SPTCompanions.Client.UI;

/// <summary>
/// A RawImage that crops its texture to fill the box ("object-fit: cover"), biased toward the top
/// so faces stay in frame. Shows initials when there is no texture.
/// </summary>
public class PortraitView : MonoBehaviour
{
    private RawImage _image;
    private TextMeshProUGUI _initials;
    private Image _background;
    private Texture _texture;

    public static PortraitView Create(Transform parent, string name, float fontSize)
    {
        var root = UIKit.Node(name, parent);
        var view = root.gameObject.AddComponent<PortraitView>();

        view._background = root.gameObject.AddComponent<Image>();
        view._background.color = Theme.PanelRaised;
        view._background.raycastTarget = false;

        var imageRt = UIKit.Stretch(UIKit.Node("Image", root));
        view._image = imageRt.gameObject.AddComponent<RawImage>();
        view._image.raycastTarget = false;
        view._image.enabled = false;

        view._initials = UIKit.Text(root, "", fontSize, Theme.AccentDim, TextAlignmentOptions.Center, FontStyles.Bold, wrap: false);
        UIKit.Stretch(view._initials.rectTransform);
        return view;
    }

    public void Set(Texture texture, string displayName)
    {
        _texture = texture;
        _image.texture = texture;
        _image.enabled = texture != null;
        _initials.enabled = texture == null;
        _initials.text = Initials(displayName);
        Refit();
    }

    private void OnRectTransformDimensionsChange() => Refit();

    private void Refit()
    {
        if (_image == null || _texture == null)
        {
            return;
        }

        var rect = ((RectTransform)transform).rect;
        if (rect.width <= 1 || rect.height <= 1 || _texture.height == 0)
        {
            _image.uvRect = new Rect(0, 0, 1, 1);
            return;
        }

        var textureAspect = _texture.width / (float)_texture.height;
        var boxAspect = rect.width / rect.height;
        if (textureAspect > boxAspect)
        {
            var w = boxAspect / textureAspect;
            _image.uvRect = new Rect((1 - w) / 2f, 0, w, 1);
        }
        else
        {
            var h = textureAspect / boxAspect;
            // uv origin is bottom-left; keep more of the top of the image
            _image.uvRect = new Rect(0, (1 - h) * 0.85f, 1, h);
        }
    }

    private static string Initials(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "?";
        }

        var parts = name.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 1
            ? parts[0].Substring(0, 1).ToUpperInvariant()
            : (parts[0].Substring(0, 1) + parts[parts.Length - 1].Substring(0, 1)).ToUpperInvariant();
    }
}

/// <summary>Downloads and caches portrait textures by companion id + version.</summary>
public static class PortraitCache
{
    private static readonly Dictionary<string, (int Version, Texture2D Texture)> Cache = new Dictionary<string, (int, Texture2D)>();
    private static readonly Dictionary<string, Task<Texture2D>> InFlight = new Dictionary<string, Task<Texture2D>>();

    public static Texture2D Peek(string companionId, int version) =>
        companionId != null && Cache.TryGetValue(companionId, out var entry) && entry.Version == version ? entry.Texture : null;

    public static Task<Texture2D> Get(string companionId, int version)
    {
        if (string.IsNullOrEmpty(companionId) || version <= 0)
        {
            return Task.FromResult<Texture2D>(null);
        }

        var cached = Peek(companionId, version);
        if (cached != null)
        {
            return Task.FromResult(cached);
        }

        var key = companionId + "#" + version;
        if (InFlight.TryGetValue(key, out var running))
        {
            return running;
        }

        var task = Load(companionId, version, key);
        InFlight[key] = task;
        return task;
    }

    private static async Task<Texture2D> Load(string companionId, int version, string key)
    {
        try
        {
            var response = await CompanionApi.GetPortrait(companionId);
            if (string.IsNullOrEmpty(response.DataBase64))
            {
                Store(companionId, response.Version, null);
                return null;
            }

            var bytes = Convert.FromBase64String(response.DataBase64);
            var texture = ImageTools.Decode(bytes);
            Store(companionId, response.Version, texture);
            return texture;
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"Portrait load failed: {ex.Message}");
            return null;
        }
        finally
        {
            InFlight.Remove(key);
        }
    }

    /// <summary>Puts an already-decoded texture in the cache (used right after uploading).</summary>
    public static void Store(string companionId, int version, Texture2D texture)
    {
        if (Cache.TryGetValue(companionId, out var old) && old.Texture != null && old.Texture != texture)
        {
            UnityEngine.Object.Destroy(old.Texture);
        }

        Cache[companionId] = (version, texture);
    }
}

/// <summary>Image decoding and resizing (main thread only).</summary>
public static class ImageTools
{
    public const int MaxUploadSide = 1024;
    public const int MaxUploadBytes = 1536 * 1024;

    public static Texture2D Decode(byte[] bytes)
    {
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear,
            anisoLevel = 2,
        };

        if (!texture.LoadImage(bytes))
        {
            UnityEngine.Object.Destroy(texture);
            return null;
        }

        return texture;
    }

    /// <summary>
    /// Returns bytes ready to upload: the original file when it's already small, otherwise a JPG
    /// scaled so the long side is at most <see cref="MaxUploadSide"/>.
    /// </summary>
    public static byte[] PrepareUpload(byte[] original, out Texture2D preview)
    {
        preview = Decode(original);
        if (preview == null)
        {
            throw new ApiException("That file isn't a PNG or JPG image Unity can read.");
        }

        var isPngOrJpg = original.Length > 3 &&
                         ((original[0] == 0x89 && original[1] == 0x50) || (original[0] == 0xFF && original[1] == 0xD8));
        if (isPngOrJpg && original.Length <= MaxUploadBytes && preview.width <= MaxUploadSide && preview.height <= MaxUploadSide)
        {
            return original;
        }

        var scale = Mathf.Min(1f, MaxUploadSide / (float)Mathf.Max(preview.width, preview.height));
        var w = Mathf.Max(1, Mathf.RoundToInt(preview.width * scale));
        var h = Mathf.Max(1, Mathf.RoundToInt(preview.height * scale));

        var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        var previous = RenderTexture.active;
        try
        {
            Graphics.Blit(preview, rt);
            RenderTexture.active = rt;
            var resized = new Texture2D(w, h, TextureFormat.RGB24, true);
            resized.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            resized.Apply(true);
            var jpg = resized.EncodeToJPG(90);

            UnityEngine.Object.Destroy(preview);
            resized.wrapMode = TextureWrapMode.Clamp;
            resized.filterMode = FilterMode.Trilinear;
            preview = resized;
            return jpg;
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(rt);
        }
    }
}
