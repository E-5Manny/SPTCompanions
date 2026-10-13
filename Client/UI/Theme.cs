using System;
using System.Linq;
using TMPro;
using UnityEngine;

namespace SPTCompanions.Client.UI;

/// <summary>
/// Colors and fonts. The palette follows the game's own menus: near-black panels, khaki accents,
/// warm off-white text. The font is taken from the game's own menu buttons at runtime.
/// </summary>
public static class Theme
{
    public static TMP_FontAsset Font;

    /// <summary>Uses the font captured from the main menu, or finds the game's Bender font.</summary>
    public static void EnsureFont()
    {
        if (Font != null)
        {
            return;
        }

        Font = Resources.FindObjectsOfTypeAll<TMP_FontAsset>()
                   .FirstOrDefault(f => f.name.IndexOf("bender", StringComparison.OrdinalIgnoreCase) >= 0)
               ?? TMP_Settings.defaultFontAsset;
    }

    public static readonly Color Backdrop = Hex(0x050606, 0.94f);
    public static readonly Color Panel = Hex(0x0E1011, 0.97f);
    public static readonly Color PanelRaised = Hex(0x16191A);
    public static readonly Color PanelHover = Hex(0x20241F);
    public static readonly Color Border = Hex(0x2C2F2A);
    public static readonly Color Divider = Hex(0x23261F);

    public static readonly Color Accent = Hex(0x9A8866);
    public static readonly Color AccentBright = Hex(0xC5B48A);
    public static readonly Color AccentDim = Hex(0x4A4234);

    public static readonly Color Text = Hex(0xD6D3C5);
    public static readonly Color TextDim = Hex(0x8C897D);
    public static readonly Color TextFaint = Hex(0x5C5A52);
    public static readonly Color TextOnAccent = Hex(0x0E1011);

    public static readonly Color Good = Hex(0x7E9A5A);
    public static readonly Color Danger = Hex(0xB0473A);
    public static readonly Color DangerDim = Hex(0x3A1E1A);

    public static readonly Color BubbleUser = Hex(0x262921);
    public static readonly Color BubbleCompanion = Hex(0x15181A);
    public static readonly Color BubbleVoice = Hex(0x111712);
    public static readonly Color BorderVoice = Hex(0x34422C);
    public static readonly Color InputBg = Hex(0x0A0B0B);

    public const float FontXS = 15f;
    public const float FontS = 17f;
    public const float FontM = 20f;
    public const float FontL = 26f;
    public const float FontXL = 38f;

    public static Color Hex(int rgb, float alpha = 1f) =>
        new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, alpha);

    public static string ToHex(Color c) => ColorUtility.ToHtmlStringRGB(c);
}
