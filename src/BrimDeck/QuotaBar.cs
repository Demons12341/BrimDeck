using System.Windows;
using System.Windows.Media;
using BrimDeck.Core;

namespace BrimDeck;

// A quota's track on the usage page, drawn as the system monitor's bars are: the share eases to each new reading (Eased, Motion)
// instead of jumping. The page is built again when its data changes, so the share each quota last showed is kept by its key
// (the app and the quota) and a new bar starts from there.
internal sealed class QuotaBar : FrameworkElement
{
    // The look of the panel this element is drawn in (PanelLook.Of); the main look outside a panel.
    private PanelLook Look => PanelLook.Of(this);
    // Shares last shown, by quota. Bounded: a quota that no longer exists is forgotten once the table fills.
    private static readonly Dictionary<string, double> Shown = [];
    internal static void ClearStaticCaches() => Shown.Clear();
    private readonly string _color;
    private Eased _share;
    // The even pace (UsageMetric.Pace), in the bar's own direction, and how far its line reaches above and below the track.
    private readonly double? _pace;
    private readonly double _reach;

    // animate: the panel's own "enable animations" (MainWindow.Animates); the bar is not in a window yet.
    public QuotaBar(string key, double share, string color, bool animate, double? pace = null, double reach = 0)
    {
        _color = color;
        _pace = pace is { } p && double.IsFinite(p) ? Math.Clamp(p, 0, 1) : null;
        _reach = Math.Max(0, reach);
        share = Math.Clamp(double.IsFinite(share) ? share : 0, 0, 1);
        _share = new Eased(Shown.TryGetValue(key, out var last) ? last : share);
        if (Shown.Count > 256) Shown.Clear();
        Shown[key] = share;
        SnapsToDevicePixels = true;
        if (_share.Set(share, animate)) Loaded += (_, _) => { if (IsVisible) Motion.Start(this, Step); };
    }

    private bool Step(double now)
    {
        if (!IsVisible) return false;
        InvalidateVisual();
        return _share.Moving(now);
    }

    protected override Size MeasureOverride(Size availableSize) => new(0, 0);

    protected override void OnRender(DrawingContext drawing)
    {
        double w = ActualWidth, h = ActualHeight, radius = h / 2;
        if (w <= 0 || h <= 0) return;
        drawing.DrawRoundedRectangle(UI.Brush(Look.Track), null, new Rect(0, 0, w, h), radius, radius);
        double share = Math.Clamp(_share.At(Eased.Now), 0, 1);
        // A sliver keeps its rounded ends, as the old bar's star column did.
        if (share > 0) drawing.DrawRoundedRectangle(UI.Brush(_color), null, new Rect(0, 0, Math.Max(Math.Min(h, w), w * share), h), radius, radius);
        if (_pace is not { } pace) return;
        // The pace line: about 1.5 DIP wide on whole device pixels, never thinner than two, aligned to device pixels inside the track
        // ends and reaching slightly above and below it.
        double dpi = UI.PixelsPerDip(this);
        double linePixels = Math.Max(2, Math.Round(1.5 * dpi));
        double maxPixels = Math.Max(0, Math.Floor(w * dpi) - linePixels);
        double x = Math.Clamp(Math.Round(w * pace * dpi - linePixels / 2), 0, maxPixels) / dpi;
        double line = linePixels / dpi;
        drawing.DrawRoundedRectangle(UI.Brush(Look.Primary), null, new Rect(x, -_reach, line, h + 2 * _reach), line / 2, line / 2);
    }
}
