using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using BrimDeck.Core;

namespace BrimDeck;

// A row's off-peak week painted on seven bars of half hours, Monday at the top: off-peak minutes in Off, the rest (peak) in
// Peak. Pressing a cell and dragging marks a rectangle of days and half hours; letting go makes it off-peak, or peak again
// when the pressed cell was off-peak already. With the grid focused, the arrows move a cell, Shift and the arrows mark a
// rectangle, Space or Enter paints it and Escape lets it go. Changing reports the pending change while one is marked
// (null when none), Committed the week once it is painted. The cell under the pointer is framed thinly and reported
// with its time and state, so a press can be aimed.
internal sealed class OffPeakGrid : RasterTextElement
{
    public const int Cell = 30, Cells = OffPeakWeek.Day / Cell;
    private const double Labels = 18, Scale = 15, Row = 12, Gap = 4;
    private static readonly int[] Hours = [0, 6, 12, 18, 24];
    private readonly OffPeakWeek _week;
    private (int Day, int Cell) _cursor, _anchor;
    private (int Day, int Cell)? _hover;
    // Keys shows the keyboard's cell, as the focus came from the keyboard; a click leaves no frame behind.
    private bool _marking, _dragging, _paint, _keys;
    private Pen? _outlinePen, _focusPen, _hoverPen;
    private static Pen Frozen(Pen pen) { pen.Freeze(); return pen; }
    private double _cachedDip = -1;
    private FontFamily? _cachedFont;
    private FormattedText[]? _cachedDays, _cachedHours;
    public Brush Off { get; init; } = Brushes.Plum;
    public Brush Peak { get; init; } = Brushes.DimGray;
    public Brush Outline { get; init; } = Brushes.White;
    public Brush FocusRing { get; init; } = Brushes.DodgerBlue;
    public Brush Ink { get; init; } = Brushes.Gray;
    public event Action<string?>? Changing;
    public event Action? Committed;
    public OffPeakWeek Week => _week;

    public OffPeakGrid(OffPeakWeek week)
    {
        _week = week;
        Height = Scale + 7 * Row + 6 * Gap; MinWidth = Labels + Cells * 5;
        Focusable = true; Cursor = Cursors.Cross; FocusVisualStyle = null;
    }

    private double CellWidth => Math.Max(1, ActualWidth - Labels) / Cells;
    private static double Top(int day) => Scale + day * (Row + Gap);
    private (int Day, int Cell) Hit(Point point) => (Math.Clamp((int)Math.Floor((point.Y - Scale + Gap / 2) / (Row + Gap)), 0, 6),
        Math.Clamp((int)Math.Floor((point.X - Labels) / CellWidth), 0, Cells - 1));
    private (int FirstDay, int LastDay, int From, int To) Marked => (Math.Min(_anchor.Day, _cursor.Day), Math.Max(_anchor.Day, _cursor.Day),
        Math.Min(_anchor.Cell, _cursor.Cell) * Cell, (Math.Max(_anchor.Cell, _cursor.Cell) + 1) * Cell);

    // Marking starts at a cell; what it paints is the opposite of that cell, a cell partly off-peak counting as peak.
    private void Mark()
    {
        _anchor = _cursor; _marking = true;
        _paint = !_week.AllOff(_anchor.Day, _anchor.Cell * Cell, (_anchor.Cell + 1) * Cell);
        Report();
    }
    private void Report()
    {
        if (!_marking && _hover is { } hover)
        {
            int start = hover.Cell * Cell, end = start + Cell;
            bool off = _week.AllOff(hover.Day, start, end);
            Changing?.Invoke(OffPeakWeek.DaysText(1 << hover.Day) + " " + OffPeakWeek.Span(start, end) + (off ? Loc.T(" 低峰", ": off-peak") : Loc.T(" 高峰", ": peak")));
            return;
        }
        if (!_marking) { Changing?.Invoke(null); return; }
        var (first, last, from, to) = Marked;
        int days = 0; for (int day = first; day <= last; day++) days |= 1 << day;
        Changing?.Invoke(OffPeakWeek.DaysText(days) + (from == 0 && to == OffPeakWeek.Day ? Loc.T("全天", " all day") : " " + OffPeakWeek.Span(from, to)) + (_paint ? Loc.T(" 设为低峰", " to off-peak") : Loc.T(" 设为高峰", " to peak")));
    }
    private void Paint()
    {
        var (first, last, from, to) = Marked;
        _week.Set(first, last, from, to, _paint);
        _marking = false; InvalidateVisual(); Report(); Committed?.Invoke();
    }
    private void Release() { if (!_marking) return; _marking = false; InvalidateVisual(); Report(); }

    // The mouse handlers pass their position on to Press, Track and Lift, which the render checks call directly.
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Press(e.GetPosition(this));
        e.Handled = true;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Track(e.GetPosition(this));
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (Lift(e.GetPosition(this))) e.Handled = true;
    }
    internal void Press(Point at)
    {
        _keys = false; Focus();
        _cursor = Hit(at); _hover = null; Mark();
        _dragging = CaptureMouse();
        InvalidateVisual();
    }
    internal void Track(Point at)
    {
        var cell = Hit(at);
        if (!_dragging)
        {
            if (_hover == cell) return;
            _hover = cell; InvalidateVisual(); Report(); return;
        }
        if (cell == _cursor) return;
        _cursor = cell; InvalidateVisual(); Report();
    }
    internal bool Lift(Point at)
    {
        if (!_dragging) return false;
        _dragging = false;
        if (IsMouseCaptured) ReleaseMouseCapture();
        _hover = Hit(at); Paint();
        return true;
    }
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover is null || _dragging) return;
        _hover = null; InvalidateVisual(); Report();
    }
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_dragging) { _dragging = false; Paint(); }
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        _keys = true;
        (int day, int cell) step = e.Key switch { Key.Left => (0, -1), Key.Right => (0, 1), Key.Up => (-1, 0), Key.Down => (1, 0), _ => (0, 0) };
        if (step != (0, 0))
        {
            bool extend = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            if (extend && !_marking) Mark();
            else if (!extend) _marking = false;
            _cursor = (Math.Clamp(_cursor.Day + step.day, 0, 6), Math.Clamp(_cursor.Cell + step.cell, 0, Cells - 1));
            InvalidateVisual(); Report();
        }
        else if (e.Key is Key.Space or Key.Enter) { if (!_marking) Mark(); Paint(); }
        else if (e.Key == Key.Escape && _marking) Release();
        else return;
        e.Handled = true;
    }
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnGotKeyboardFocus(e); _keys = InputManager.Current.MostRecentInputDevice is KeyboardDevice; InvalidateVisual(); }
    // Losing focus ends a marking made with the keys, not a drag: the press that activates the window can move focus away
    // right after it, and the drag goes on under the mouse capture.
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnLostKeyboardFocus(e); if (!_dragging) Release(); InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth, cell = CellWidth, left = Labels;
        // A transparent fill makes the whole grid answer the mouse, not just the drawn parts.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, ActualHeight));
        var shown = _week;
        if (_marking && _dragging)
        {
            shown = _week.Copy();
            var (first, last, from, to) = Marked;
            shown.Set(first, last, from, to, _paint);
        }
        double minute = cell * Cells / OffPeakWeek.Day;
        for (int day = 0; day < 7; day++)
        {
            var bar = new Rect(left, Top(day), cell * Cells, Row);
            dc.PushClip(new RectangleGeometry(bar, 2, 2));
            dc.DrawRectangle(Peak, null, bar);
            foreach (var (start, end) in shown.Runs(day))
                dc.DrawRectangle(Off, null, new Rect(left + start * minute, bar.Top, (end - start) * minute, Row));
            dc.Pop();
        }

        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var font = (Window.GetWindow(this) as SettingsWindow)?.SettingsFont(UiFontRole.Label) ?? Fonts.PlainOf(UiFontRole.Label);
        if (_cachedDays is null || _cachedDip != dip || !Equals(_cachedFont, font))
        {
            _cachedDip = dip; _cachedFont = font;
            var typeface = new Typeface(font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            FormattedText Text(string text) => new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, 10.5, Ink, dip);
            _cachedDays = [.. Loc.T("一 二 三 四 五 六 日", "M T W T F S S").Split(' ').Select(Text)];
            _cachedHours = [.. Hours.Select(hour => Text(hour.ToString(CultureInfo.InvariantCulture)))];
        }
        for (int day = 0; day < 7; day++)
        {
            var text = _cachedDays[day];
            GlyphPaint.Draw(dc, text, new Point(0, Top(day) + Row / 2 - text.Height / 2), this);
        }
        for (int i = 0; i < Hours.Length; i++)
        {
            var text = _cachedHours![i];
            double x = left + Hours[i] * 60 * minute - text.Width / 2;
            GlyphPaint.Draw(dc, text, new Point(Math.Clamp(x, left, width - text.Width), 0), this);
        }

        if (_outlinePen is null) { _outlinePen = new Pen(Outline, 1.5); _outlinePen.Freeze(); }
        if (_focusPen is null) { _focusPen = new Pen(FocusRing, 2); _focusPen.Freeze(); }
        // The marked rectangle while dragging or extending, else the keyboard's cell while the grid has focus.
        (int First, int Last, int From, int To)? frame = _marking ? Marked : IsKeyboardFocused && _keys ? (_cursor.Day, _cursor.Day, _cursor.Cell * Cell, (_cursor.Cell + 1) * Cell) : null;
        if (frame is null && _hover is { } h && !_dragging)
        {
            var cellBox = new Rect(left + h.Cell * Cell * minute - 1, Top(h.Day) - 1, Cell * minute + 2, Row + 2);
            dc.DrawRoundedRectangle(null, _hoverPen ??= Frozen(new Pen(Outline, 1)), cellBox, 2, 2);
        }
        if (frame is { } f)
        {
            var box = new Rect(left + f.From * minute - 2, Top(f.First) - 2, (f.To - f.From) * minute + 4, Top(f.Last) - Top(f.First) + Row + 4);
            dc.DrawRoundedRectangle(null, _keys && IsKeyboardFocused ? _focusPen : _outlinePen, box, 3, 3);
        }
    }
}
