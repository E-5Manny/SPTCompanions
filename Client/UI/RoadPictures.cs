using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using EFT;
using SPTCompanions.Client.Net;
using SPTCompanions.Client.Patches;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SPTCompanions.Client.UI;

/// <summary>
/// The picture strip on top of a road card: the card's own picture when the mod ships one (road/images/,
/// by encounter id or kind), otherwise the game's own art: the banner of the place the road goes to,
/// with the trader's portrait in a corner for the post and the BTR. Fills its box by cropping.
/// </summary>
public class RoadPicture : MonoBehaviour
{
    public RoadPicture(IntPtr pointer) : base(pointer)
    {
    }

    private RawImage _image;
    private RectTransform _insetBox;
    private RawImage _inset;
    private TextMeshProUGUI _tag;
    private Rect _source = new Rect(0, 0, 1, 1);
    private int _ticket;

    public static RoadPicture Create(Transform parent, float height)
    {
        var box = UIKit.Box(parent, "Picture", Theme.PanelRaised);
        UIKit.Border(box, Theme.Border);
        UIKit.Layout(box, minHeight: height, preferredHeight: height, flexibleWidth: 1);
        var view = box.gameObject.AddComponent<RoadPicture>();

        view._image = UIKit.Stretch(UIKit.Node("Image", box.transform)).gameObject.AddComponent<RawImage>();
        view._image.raycastTarget = false;
        view._image.enabled = false;

        // A dark band along the bottom, so the tag and the portrait read on any picture
        var shade = UIKit.Box(box.transform, "Shade", new Color(0, 0, 0, 0.45f));
        var shadeRt = shade.rectTransform;
        shadeRt.anchorMin = Vector2.zero;
        shadeRt.anchorMax = new Vector2(1, 0);
        shadeRt.pivot = new Vector2(0.5f, 0);
        shadeRt.sizeDelta = new Vector2(0, 44);

        var tag = UIKit.Box(box.transform, "Tag", new Color(Theme.Panel.r, Theme.Panel.g, Theme.Panel.b, 0.92f));
        UIKit.Border(tag, Theme.Accent);
        var tagRt = tag.rectTransform;
        tagRt.anchorMin = tagRt.anchorMax = tagRt.pivot = Vector2.zero;
        tagRt.anchoredPosition = new Vector2(16, 10);
        UIKit.HStack(tag, 0, UIKit.Pad(12, 5));
        var fitter = tag.gameObject.AddComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        view._tag = UIKit.Text(tag.transform, "", Theme.FontS, Theme.AccentBright, TextAlignmentOptions.Center, FontStyles.UpperCase | FontStyles.Bold, wrap: false);
        view._tag.characterSpacing = 4f;

        var inset = UIKit.Box(box.transform, "Portrait", Theme.Panel);
        UIKit.Border(inset, Theme.Accent);
        view._insetBox = inset.rectTransform;
        view._insetBox.anchorMin = view._insetBox.anchorMax = view._insetBox.pivot = new Vector2(1, 0);
        view._insetBox.anchoredPosition = new Vector2(-16, 12);
        view._insetBox.sizeDelta = new Vector2(Mathf.Min(150, height - 40), Mathf.Min(150, height - 40));
        view._inset = UIKit.Stretch(UIKit.Node("Image", inset.transform), 3, 3, 3, 3).gameObject.AddComponent<RawImage>();
        view._inset.raycastTarget = false;
        inset.gameObject.SetActive(false);
        return view;
    }

    public void Tag(string text)
    {
        _tag.text = text;
        _tag.transform.parent.gameObject.SetActive(!string.IsNullOrEmpty(text));
    }

    /// <summary>Our picture by name if there is one; else the place's banner, and the trader's face when given.</summary>
    public async void Show(string picture, RoadPlace place, string trader)
    {
        var ticket = ++_ticket;
        try
        {
            var own = string.IsNullOrEmpty(picture) ? null : await RoadPictures.Get(picture);
            if (this == null || ticket != _ticket)
            {
                return;
            }

            if (own != null)
            {
                Set(own, new Rect(0, 0, 1, 1));
                return;
            }

            var banner = await RoadPictures.Banner(place);
            if (this == null || ticket != _ticket)
            {
                return;
            }

            if (banner != null)
            {
                Set(banner.texture, Normalized(banner));
            }

            var face = string.IsNullOrEmpty(trader) ? null : await RoadPictures.TraderFace(trader);
            if (this == null || ticket != _ticket || face == null)
            {
                return;
            }

            _inset.texture = face.texture;
            _inset.uvRect = Normalized(face);
            _insetBox.gameObject.SetActive(true);
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"Road picture: {ex.Message}");
        }
    }

    private static Rect Normalized(Sprite sprite)
    {
        var t = sprite.texture;
        var r = sprite.textureRect;
        return t == null || t.width == 0 || t.height == 0 ? new Rect(0, 0, 1, 1)
            : new Rect(r.x / t.width, r.y / t.height, r.width / t.width, r.height / t.height);
    }

    private void Set(Texture texture, Rect source)
    {
        _source = source;
        _image.texture = texture;
        _image.enabled = texture != null;
        Refit();
    }

    private void OnRectTransformDimensionsChange() => Refit();

    /// <summary>Crops the picture (within its part of the texture) to fill the box, keeping a little more of the top.</summary>
    private void Refit()
    {
        if (_image == null || _image.texture == null)
        {
            return;
        }

        var rect = ((RectTransform)transform).rect;
        var texture = _image.texture;
        var width = _source.width * texture.width;
        var height = _source.height * texture.height;
        if (rect.width <= 1 || rect.height <= 1 || width <= 0 || height <= 0)
        {
            _image.uvRect = _source;
            return;
        }

        var pictureAspect = width / height;
        var boxAspect = rect.width / rect.height;
        if (pictureAspect > boxAspect)
        {
            var w = _source.width * boxAspect / pictureAspect;
            _image.uvRect = new Rect(_source.x + (_source.width - w) / 2f, _source.y, w, _source.height);
        }
        else
        {
            var h = _source.height * pictureAspect / boxAspect;
            _image.uvRect = new Rect(_source.x, _source.y + (_source.height - h) * 0.6f, _source.width, h);
        }
    }
}

/// <summary>Loads and keeps, for the session, the road's pictures: ours from the server, the game's banners and trader portraits.</summary>
public static class RoadPictures
{
    /// <summary>The BTR driver's trader id (the game's).</summary>
    public const string BtrTrader = "656f0f98d80a697f855d34b1";

    /// <summary>Fence: his portrait goes on the taxi card (his drivers are hired Scavs).</summary>
    public const string FenceTrader = "579dc571d53a0658a154fbec";

    private static readonly Dictionary<string, Texture2D> Ours = new Dictionary<string, Texture2D>();
    private static readonly Dictionary<string, Sprite> Banners = new Dictionary<string, Sprite>();
    private static readonly Dictionary<string, Sprite> Faces = new Dictionary<string, Sprite>();

    /// <summary>A picture the mod ships; null when there is none by that name.</summary>
    public static async Task<Texture2D> Get(string name)
    {
        if (Ours.TryGetValue(name, out var known))
        {
            return known;
        }

        var response = await CompanionApi.RoadPicture(name);
        var texture = string.IsNullOrEmpty(response.DataBase64) ? null : ImageTools.Decode(Convert.FromBase64String(response.DataBase64));
        Ours[name] = texture;
        return texture;
    }

    /// <summary>The game's banner of the first of the place's maps that has one.</summary>
    public static async Task<Sprite> Banner(RoadPlace place)
    {
        var session = RoadGame.Session;
        var locations = session?.LocationSettings?.locations?.Values;
        if (place == null || locations == null)
        {
            return null;
        }

        var location = place.Maps
            .Select(id => locations.FirstOrDefault(l => l != null && string.Equals(l.Id, id, StringComparison.OrdinalIgnoreCase)))
            .FirstOrDefault(l => l?.Banners != null && l.Banners.Length > 0);
        if (location == null)
        {
            return null;
        }

        if (Banners.TryGetValue(location.Id, out var known) && known != null)
        {
            return known;
        }

        var sprite = await location.Banners.First().LoadBannerSprite(session);
        Banners[location.Id] = sprite;
        return sprite;
    }

    /// <summary>A trader's portrait, as the trader list shows it.</summary>
    public static async Task<Sprite> TraderFace(string traderId)
    {
        if (Faces.TryGetValue(traderId, out var known) && known != null)
        {
            return known;
        }

        var session = RoadGame.Session;
        var settings = RoadGame.Profile is { } profile && profile.TryGetTraderInfo(traderId, out var info) ? info.Settings : null;
        settings ??= session?.Traders?.FirstOrDefault(t => t.Id == traderId)?.Settings;
        if (settings == null)
        {
            return null;
        }

        var sprite = await settings.GetAvatar();
        Faces[traderId] = sprite;
        return sprite;
    }
}
