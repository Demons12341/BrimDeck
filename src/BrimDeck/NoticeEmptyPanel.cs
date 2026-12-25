using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck.Core.Notices;

namespace BrimDeck;

// The empty notices page, laid out by the height there is (NoticeEmptyFit); its children are the parts in NoticeEmptyPart's order.
// While the panel is dragged past a height where a part comes or goes, that part fades and the others move (NoticeEmptyMotion).
internal sealed class NoticeEmptyPanel : Panel
{
    // The space kept free at each side of the parts; and the narrowest they are laid out for.
    private const double Side = 16, Narrowest = 200;

    private readonly NoticeEmptyMotion _motion = new();
    // Arranged since it came on screen: only then is a change seen.
    private bool _seen, _hooked;

    public NoticeEmptyPanel(params FrameworkElement[] parts)
    {
        foreach (var part in parts)
        {
            part.HorizontalAlignment = HorizontalAlignment.Center;
            Children.Add(part);
        }
        // Out of sight nothing moves, and what comes back is in place.
        IsVisibleChanged += (_, _) => { _motion.Finish(); _seen = false; Unhook(); InvalidateArrange(); };
        Unloaded += (_, _) => { _motion.Finish(); Unhook(); };
    }

    protected override Size MeasureOverride(Size available)
    {
        var room = new Size(Math.Max(Narrowest, available.Width - 2 * Side), double.PositiveInfinity);
        double width = 0, height = 0;
        foreach (UIElement part in InternalChildren)
        {
            part.Measure(room);
            width = Math.Max(width, part.DesiredSize.Width); height += part.DesiredSize.Height;
        }
        return new Size(Math.Min(width, available.Width), Math.Min(height, available.Height));
    }

    protected override Size ArrangeOverride(Size size)
    {
        var heights = InternalChildren.Cast<UIElement>().Select(part => part.DesiredSize.Height).ToArray();
        bool moved = _motion.Moving;
        var places = _motion.At(size.Height, heights, Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency, _seen && Soft.At(this));
        _seen = IsVisible;
        for (int i = 0; i < places.Count; i++)
        {
            var part = InternalChildren[i];
            // As OpacityFade: close enough to 0 or 1 is 0 or 1, which draws no surface of its own.
            double opacity = places[i].Opacity <= OpacityFade.Near ? 0 : places[i].Opacity >= 1 - OpacityFade.Near ? 1 : places[i].Opacity;
            // A part that is not shown is hidden, so neither the keyboard nor a screen reader finds it.
            part.Visibility = opacity > 0 ? Visibility.Visible : Visibility.Hidden;
            part.Opacity = opacity > 0 ? opacity : 1;
            part.Arrange(new Rect(0, places[i].Y, size.Width, heights[i]));
        }
        if (_motion.Moving) Hook();
        else if (moved)
        {
            Unhook();
            // Text that moved or faded is drawn again for what it came to rest on.
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => BrowserLabel.RefreshBackground(this));
        }
        return size;
    }

    private void Hook() { if (!_hooked) { _hooked = true; CompositionTarget.Rendering += Step; } }
    private void Unhook() { if (_hooked) { _hooked = false; CompositionTarget.Rendering -= Step; } }
    private void Step(object? sender, EventArgs e) => InvalidateArrange();
}
