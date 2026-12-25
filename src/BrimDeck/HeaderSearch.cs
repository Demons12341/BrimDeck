using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using Path = System.Windows.Shapes.Path;

namespace BrimDeck;

// The search box in the panel's header, of the notices page and the clipboard page: it grows leftward out of the magnifier beside
// the gear, over what stands left of it (the source filter, the button that receives files), and shrinks back into it. What it
// covers stays where it is and is cut off by as much as the box reaches over it (Cover), so nothing appears or goes at once.
// The box is made once and only moved and sized, so that it keeps the keyboard and what an input method is composing. The page
// owns whether the search is open and what it looks for; it hides its magnifier while Covering.
internal sealed class HeaderSearch : Grid
{
    // How long the box takes to grow out of the magnifier and to shrink back into it, in milliseconds; the way back is quicker.
    private const int GrowTime = 200, ShrinkTime = Soft.Quick;
    // The gap kept between the box and the visible part of what it covers.
    private const double CoverGap = 4;

    private readonly TextBlock _hint;
    private readonly Path _glass, _cross;
    private readonly Border _clear;
    // Each opening, closing and stop takes the next number, so that a shrink that was overtaken does not finish.
    private int _motion;
    private bool _opening;

    public TextBox Box { get; }
    // The box is on its way back into the magnifier's place.
    public bool Shrinking { get; private set; }
    public bool Covering => Visibility == Visibility.Visible;

    // "×" on an empty box; a press on the box while it shrinks; the box is back in the magnifier's place.
    public event Action? Dismissed, Reopened, Shrunk;

    public HeaderSearch(Style boxStyle)
    {
        HorizontalAlignment = HorizontalAlignment.Right; VerticalAlignment = VerticalAlignment.Center; Visibility = Visibility.Collapsed;
        Box = new TextBox { Style = boxStyle, FontSize = 12.5, Padding = new Thickness(26, 0, 28, 0), VerticalContentAlignment = VerticalAlignment.Center };
        // The text starts 28 in (the box's padding 26 and the text box's own 2), where the caret blinks; the hint just after it, and
        // it ends before "×".
        _hint = new BrowserLabel { FontFamily = UI.PanelFont, FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap, Margin = new Thickness(30, 0, 20, 0), IsHitTestVisible = false };
        _glass = new Path { Data = Geometry.Parse("M 10.5,3.5 A 7,7 0 1 1 10.5,17.5 A 7,7 0 1 1 10.5,3.5 Z M 15.6,15.6 L 21,21"), StrokeThickness = 2, Stretch = Stretch.Uniform, Width = 12, Height = 12,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 0, 0), IsHitTestVisible = false };
        // "×": empties the box, or closes the search when the box is already empty. A cross drawn in a 20 DIP square about its
        // middle; the square is what takes the press.
        _cross = new Path { Data = Geometry.Parse("M 6.5,6.5 L 13.5,13.5 M 13.5,6.5 L 6.5,13.5"), StrokeThickness = 1.4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        _clear = new Border { Width = 20, Height = 20, Background = Brushes.Transparent, Child = _cross, Cursor = Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
        _clear.MouseEnter += (_, _) => PaintCross();
        _clear.MouseLeave += (_, _) => PaintCross();
        _clear.MouseLeftButtonDown += (_, e) => e.Handled = true;
        _clear.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (Box.Text.Length == 0) { Dismissed?.Invoke(); return; }
            Box.Text = ""; Box.Focus();
        };
        Box.TextChanged += (_, _) => _hint.Visibility = Box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        PreviewMouseLeftButtonDown += (_, _) => { if (Shrinking) Reopened?.Invoke(); };
        Children.Add(Box); Children.Add(_hint); Children.Add(_glass); Children.Add(_clear);
    }

    // The next Show grows the box out of the magnifier's place, or from where a shrink had brought it.
    public void Open() { _motion++; Shrinking = false; _opening = true; }

    // The open box as the page is now: its width and height, how far its right edge (the magnifier's) stands from the header's, and
    // what it looks through. Shown again for another reason (a notice or a copy arrived, the clock's minute), a box on its way
    // keeps going.
    public void Show(PanelLook look, double width, double height, double right, string hint, bool animate)
    {
        bool opening = _opening, shown = Covering;
        _opening = false;
        Visibility = Visibility.Visible;
        Height = height; Margin = new Thickness(0, 0, right, 0);
        _look = look;
        _hint.Foreground = _glass.Stroke = UI.Brush(look.Tertiary); _hint.FontFamily = UI.PanelFont;
        PaintCross();
        _clear.Visibility = Visibility.Visible;
        AutomationProperties.SetName(_clear, Loc.T("清空搜索", "Clear search"));
        Hint(hint);
        if (opening && !shown) { BeginAnimation(WidthProperty, null); Width = NoticeToolbarFit.SearchButton; }
        if (opening || (double)GetAnimationBaseValue(WidthProperty) != width) Soft.Glide(this, WidthProperty, width, opening && animate, GrowTime);
    }

    public void Hint(string hint)
    {
        _hint.Text = hint;
        AutomationProperties.SetName(Box, hint);
    }

    // The box shrinks back into the magnifier's place, as it grew out of it. It starts from the width it has now, so a box closed
    // while still growing turns round without a jump; opened again on the way, it grows from where it is. Not animated, it is gone
    // at once.
    public void Shrink(bool animate)
    {
        double from = ActualWidth, to = NoticeToolbarFit.SearchButton;
        if (!animate || !IsVisible || !(from > to + .5)) { Stop(); return; }
        int motion = ++_motion;
        _opening = false; Shrinking = true;
        // "×" would stand on the magnifier as the box gets narrow.
        _clear.Visibility = Visibility.Hidden;
        BeginAnimation(WidthProperty, null);
        Width = to;
        var shrink = Soft.Fade(from, to, ShrinkTime, Soft.Follow);
        shrink.FillBehavior = FillBehavior.Stop;
        shrink.Completed += (_, _) =>
        {
            if (motion != _motion) return;
            Stop();
            Shrunk?.Invoke();
        };
        BeginAnimation(WidthProperty, shrink);
    }

    // The box is gone at once: the panel closes, or another page or an entry's details show.
    public void Stop()
    {
        _motion++; _opening = false; Shrinking = false;
        BeginAnimation(WidthProperty, null);
        Visibility = Visibility.Collapsed;
    }

    // Shows only the part of an element left of the box: whole while the box is not there. Both stand at the header's right edge,
    // each its right margin away from it. Called as either changes its size. The element is one that PixelClip cuts (ClipGrid,
    // ClipBorder and their like): any other stays whole and shows through the box.
    public static void Cover(FrameworkElement covered, HeaderSearch? search)
    {
        if (search is not { Covering: true }) { PixelClip.SetWindow(covered, null); return; }
        double over = search.ActualWidth - (covered.Margin.Right - search.Margin.Right) + CoverGap;
        double shown = Math.Clamp(covered.ActualWidth - Math.Max(0, over), 0, covered.ActualWidth);
        PixelClip.SetWindow(covered, new RectangleGeometry(new Rect(0, 0, shown, Math.Max(1, covered.ActualHeight))));
    }

    private PanelLook? _look;
    private void PaintCross() { if (_look is { } look) _cross.Stroke = UI.Brush(_clear.IsMouseOver ? look.Primary : look.Tertiary); }
}
