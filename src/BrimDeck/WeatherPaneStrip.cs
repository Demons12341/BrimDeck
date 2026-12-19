using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck.Core;

namespace BrimDeck;

// Only the forecast moves. All visible panes share one render transform so their edges
// stay together even when a second click reverses the slide before it finishes.
internal sealed class WeatherPaneStrip : ClipGrid
{
    private const double Gutter = 8;
    private readonly TranslateTransform _shift = new();
    private readonly Grid _strip;
    private readonly Dictionary<WeatherPane, Border> _pages = [];
    private readonly double _outside;
    private WeatherPane _current;
    private int _motion;

    internal WeatherPaneStrip(WeatherPane initial, double width)
    {
        _current = initial;
        // Even a third click while two panes are visible travels less than two widths.
        _outside = 4 * Math.Ceiling(width + 2 * Gutter);
        // Allow for the daily forecast's highlight extending past the text on both sides.
        Margin = new Thickness(-Gutter, 0, -Gutter, 0);
        ClipToBounds = true;
        _strip = new Grid { RenderTransform = _shift };
        Children.Add(_strip);
        IsVisibleChanged += (_, _) => { if (!IsVisible && Moving) Settle(); };
    }

    internal bool Moving { get; private set; }

    internal void Add(WeatherPane pane, FrameworkElement content)
    {
        var slot = new Border
        {
            Padding = new Thickness(Gutter, 0, Gutter, 0), Child = content,
            IsHitTestVisible = pane == _current,
            RenderTransform = new TranslateTransform(pane == _current ? 0 : _outside, 0)
        };
        _pages.Add(pane, slot);
        _strip.Children.Add(slot);
    }

    // Outside the clip, but still measured and painted. Moving a prepared chart into
    // view must not create its labels or run its layout on the first animation frame.
    private static TranslateTransform Offset(Border slot) => (TranslateTransform)slot.RenderTransform;

    internal void Select(WeatherPane pane, bool animate)
    {
        if (_current == pane) return;
        bool forward = pane > _current;
        _current = pane;
        int motion = ++_motion;
        double width = ActualWidth;
        double x = _shift.X;
        _shift.BeginAnimation(TranslateTransform.XProperty, null);
        _shift.X = 0;
        if (!animate || width <= 0 || !IsVisible) { Settle(); return; }

        // Keep the portion of the old strip that is on screen. A jump across two tabs
        // brings the requested pane in directly, without flashing the tab in between.
        double left = 0, right = 0;
        foreach (var slot in _pages.Values)
        {
            slot.IsHitTestVisible = false;
            var offset = Offset(slot);
            double here = offset.X + x;
            if (Math.Abs(here) >= width) { offset.X = _outside; continue; }
            offset.X = here;
            left = Math.Min(left, here);
            right = Math.Max(right, here);
        }
        var target = Offset(_pages[pane]);
        if (target.X == _outside) target.X = forward ? right + width : left - width;
        if (Math.Abs(target.X) < .01) { Settle(); return; }
        Moving = true;
        var glide = new PixelMove(this, 0, -target.X, TimeSpan.FromMilliseconds(Soft.Choose), Soft.Follow);
        glide.Completed += (_, _) => { if (motion == _motion) Settle(); };
        _shift.BeginAnimation(TranslateTransform.XProperty, glide);
    }

    private void Settle()
    {
        Moving = false;
        _shift.BeginAnimation(TranslateTransform.XProperty, null);
        _shift.X = 0;
        foreach (var (pane, slot) in _pages)
        {
            Offset(slot).X = pane == _current ? 0 : _outside;
            slot.IsHitTestVisible = pane == _current;
        }
    }
}
