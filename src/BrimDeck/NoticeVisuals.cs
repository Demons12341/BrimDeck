using System.Windows;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace BrimDeck;

// A notice in the panel theme the user chose: it is the island itself, dressed as PanelTheme dresses the island (surface color,
// gradient, scan lines, rim, shadow or glow), with the theme's text, fill, hover and accent colors for its content. Each theme
// therefore gets its own notices without a setting of their own: a glowing theme's notice arrives with one flash of its glow,
// a theme with depth casts its shadow, and colors chosen outside the theme (an application's color, the status marks) are
// moved just far enough to read on its surface. High contrast replaces everything with system colors and drops glow.
internal sealed record NoticeLook(
    Color Surface, Brush? Gradient, Brush? Pattern, Brush Rim, double RimWidth,
    Color Shadow, double ShadowBlur, double ShadowDepth, double ShadowOpacity,
    string Primary, string Secondary, string Tertiary, string Fill, string Hover, string Pressed, string Accent, string OnAccent, string Danger,
    bool Glow, bool HighContrast)
{
    private static (int Generation, double Dpi, NoticeLook Look)? _cached;

    public static NoticeLook For(PanelLook panel, double dpiScale = 1)
    {
        if (SystemParameters.HighContrast) return HighContrastLook();
        if (_cached is { } cached && cached.Generation == panel.Generation && cached.Dpi == dpiScale) return cached.Look;
        var palette = panel.Current;
        var effects = palette.Effects;
        var look = new NoticeLook(
            panel.ColorOf("surface"), panel.SurfaceGradient(palette), panel.Texture(palette, dpiScale) ?? panel.Scanlines(palette, dpiScale), panel.RimBrush(palette), effects.RimWidth,
            panel.ColorOf("shadow"), effects.ShadowBlur, effects.ShadowDepth, effects.ShadowOpacity,
            panel.Hex("textPrimary"), panel.Hex("textSecondary"), panel.Hex("textTertiary"),
            panel.Hex("fill"), panel.Hex("hover"), panel.Hex("pressed"), panel.Hex("accent"), panel.Hex("onAccent"), panel.Hex("danger"),
            // A theme without depth whose shadow is drawn anyway gives its surface a glow rather than a shadow.
            Glow: effects.ShadowDepth <= 0 && effects.ShadowOpacity > 0, HighContrast: false);
        _cached = (panel.Generation, dpiScale, look);
        return look;
    }

    private static NoticeLook HighContrastLook()
    {
        static string Hex(Color c) => $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
        string text = Hex(SystemColors.WindowTextColor);
        return new(SystemColors.WindowColor, null, null, SystemColors.WindowTextBrush, 2, Colors.Transparent, 0, 0, 0,
            text, text, Hex(SystemColors.GrayTextColor), Hex(SystemColors.ControlColor), Hex(SystemColors.HighlightColor), Hex(SystemColors.HighlightColor),
            Hex(SystemColors.HighlightColor), Hex(SystemColors.HighlightTextColor), text, Glow: false, HighContrast: true);
    }
}
