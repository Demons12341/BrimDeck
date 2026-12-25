using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;

namespace BrimDeck;

// The notices page shares its width between the notice in front and the list (DeckSettings.NoticeListShare). The list stands
// at the right, or at the left (DeckSettings.NoticeListLeft). The hairline between the two can be dragged to give either column more of the width, within NoticeColumns' range and the columns' least
// widths; the share is saved when the drag ends, and a double-click on the line gives back the default. As the clipboard page's
// divider (MainWindow.ShelfArrange.cs), the line widens and brightens under the pointer and takes the accent while dragged.
public partial class MainWindow
{
    // While the line is dragged: the list's share it gives, and how far from the line it was taken.
    private double? _listShareDrag;
    private double _listShareGrab;
    private bool _listShareWatching;
    // The line last built and how it is drawn lit or at rest, for the end of a drag.
    private (Border Grip, Action<bool> Show)? _listDivider;

    // The list at the left of the notice in front: the columns change places, and the hairline, its button and the paddings beside it
    // are mirrored.
    private bool ListLeft => Settings.NoticeListLeft;
    private int ListIndex => ListLeft ? 0 : 1;
    private int FocusIndex => ListLeft ? 1 : 0;
    // The list column's room beside its hairline, and the focus's: 20 from the hairline, and at the page's right edge the 6 that the
    // page's margin leaves out for the list's scroll bar (PageMargin).
    private Thickness ListInset => ListLeft ? new(0, 0, ListLead, 0) : new(ListLead, 0, 0, 0);
    private Thickness FocusInset => ListLeft ? new(20, 4, 6, 0) : new(0, 4, 20, 0);

    private double ListShare => _listShareDrag ?? Settings.NoticeListShare;

    // The list folded into a strip of icons (DeckSettings.NoticeListCollapsed). A session's turns, shown in the list's place, unfold it
    // while they are shown.
    private bool ListCompact => Settings.NoticeListCollapsed && _turnsOf is null;

    // The strip's width: its hairline, the column's padding, and the rows' icons with as much room on their right as on their left
    // (the rows' fill reaches 8 out of the padding, and the icon sits 8 into the fill).
    // At the page's left the page's own margin is the room beyond the icons.
    private double RailWidth => ListLeft ? 24 + ListLead : ListLead + 24 + ListPadding;

    // The list's width on a page of this inner width, as the columns' star widths and least widths give it.
    private double NoticeListWidth(double total) => ListCompact ? RailWidth : UnfoldedListWidth(total);
    private double UnfoldedListWidth(double total) => Math.Max(ListMinimum, Math.Min(total - FocusMinimum, total * ListShare / 100));

    private void AddNoticeColumns()
    {
        NoticesContent.ColumnDefinitions.Add(new ColumnDefinition());
        NoticesContent.ColumnDefinitions.Add(new ColumnDefinition());
        NoticesContent.ColumnDefinitions[FocusIndex].MinWidth = FocusMinimum;
        FitListColumn();
    }

    // The columns' widths for the list as it is now: shared by proportion, or the strip at its own width.
    private void FitListColumn()
    {
        if (NoticesContent.ColumnDefinitions.Count != 2) return;
        var (focus, list) = (NoticesContent.ColumnDefinitions[FocusIndex], NoticesContent.ColumnDefinitions[ListIndex]);
        focus.Width = ListCompact ? new GridLength(1, GridUnitType.Star) : new GridLength(100 - ListShare, GridUnitType.Star);
        list.Width = ListCompact ? new GridLength(RailWidth) : new GridLength(ListShare, GridUnitType.Star);
        list.MinWidth = ListCompact ? 0 : ListMinimum;
    }

    // The list column's padding inside its hairline (ListColumn, TurnsColumn).
    private const double ListPadding = 14;
    // From the list column's edge at the focus to its content: the hairline (drawn by NoticeListDivider) and the padding.
    private const double ListLead = 1 + ListPadding;

    // A line down the column's height, of this width, in two parts with the button's height left out of its middle, where the
    // button sits; set paints both parts (null draws nothing).
    private (Grid Line, Action<Brush?> Set) ToggleGapLine(double width, double offset)
    {
        var (upper, lower) = (new Border { Width = width }, new Border { Width = width });
        Grid.SetRow(lower, 2);
        var line = new Grid
        {
            HorizontalAlignment = LineSide, Margin = FromLineSide(offset), IsHitTestVisible = false,
            RowDefinitions = { new RowDefinition(), new RowDefinition { Height = new GridLength(ToggleSize) }, new RowDefinition() },
            Children = { upper, lower }
        };
        return (line, brush => { upper.Background = brush; lower.Background = brush; });
    }

    // The side of the list column its hairline is on, and a margin of this much from that side.
    private HorizontalAlignment LineSide => ListLeft ? HorizontalAlignment.Right : HorizontalAlignment.Left;
    private Thickness FromLineSide(double offset) => ListLeft ? new(0, 0, offset, 0) : new(offset, 0, 0, 0);

    // Laid in the list column (whose content begins ListLead in), drawing its hairline: the part that takes the pointer is 12 DIP
    // wide, 6 to each side of the column's edge, reaching out of the column's padding (a grid does not clip
    // what lies beyond it). At rest it draws nothing over the hairline. Folded into the strip, the line is not dragged. Over its
    // middle sits the button that folds the list and unfolds it (NoticeListToggle), with a part around it where the line is not
    // dragged. The hairline and the lit line stop at the button, whose fill lets the panel show through.
    private Grid NoticeListDivider() => NoticeListDivider(out _);

    private Grid NoticeListDivider(out FrameworkElement arrow)
    {
        bool compact = ListCompact;
        var toggle = NoticeListToggle(compact, out arrow);
        var (hairline, setHairline) = ToggleGapLine(1, -ListLead);
        setHairline(UI.Brush(UI.Hairline));
        var (line, setLine) = ToggleGapLine(2, DividerGrip / 2);
        var grip = new Border
        {
            Width = DividerGrip, Margin = FromLineSide(-(ListLead + DividerGrip / 2)), HorizontalAlignment = LineSide,
            Background = Brushes.Transparent, Cursor = compact ? null : Cursors.SizeWE, Child = line
        };
        if (compact) return new Grid { Children = { hairline, grip, toggle } };
        // Around the button the line is not taken: a still part over the grip, ToggleQuiet above and below the button, keeps the
        // arrow pointer there and the line unlit, so that coming to the button does not first turn the pointer into the drag's.
        var quiet = new Border
        {
            Width = DividerGrip, Height = ToggleSize + 2 * ToggleQuiet, Margin = grip.Margin,
            HorizontalAlignment = LineSide, VerticalAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent, Cursor = Cursors.Arrow
        };
        quiet.MouseLeftButtonDown += (_, e) => e.Handled = true;
        var divider = new Grid { Children = { hairline, grip, quiet, toggle } };
        AutomationProperties.SetName(grip, Loc.T("两栏宽度", "Column widths"));
        void Show(bool lit) => setLine(_listShareDrag is not null ? UI.Brush(Look.Hex("accent")) : lit ? UI.Brush(Look.Hex("track")) : null);
        _listDivider = (grip, Show);
        grip.MouseEnter += (_, _) => Show(true);
        grip.MouseLeave += (_, _) => { if (_listShareDrag is null) Show(false); };
        grip.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (_listMoving) return;
            if (e.ClickCount == 2) { _listShareDrag = null; SaveListShare(NoticeColumns.DefaultShare); return; }
            WatchListShareDrag();
            _listShareGrab = PixelClip.Position(e, grip).X - DividerGrip / 2;
            _listShareDrag = Settings.NoticeListShare;
            Show(true);
            // The page's grid takes the pointer, not the line: the page may be built again during the drag (new data), and the
            // new line would not have it.
            NoticesContent.CaptureMouse();
        };
        return divider;
    }

    // The round button on the hairline's middle: an arrow toward the side the line moves to: with the list at the right, right to
    // fold it into the strip and left to unfold it; at the left, the other way round.
    private static readonly Geometry RightMark = FrozenGeometry("M 9,5 L 16,12 L 9,19"), LeftMark = FrozenGeometry("M 15,5 L 8,12 L 15,19");
    private const double ToggleSize = 22;
    // How far above and below the button the line cannot be dragged.
    private const double ToggleQuiet = 16;

    private Button NoticeListToggle(bool compact, out FrameworkElement arrow)
    {
        string name = compact ? Loc.T("展开通知列表", "Show the notice list") : Loc.T("收起通知列表", "Fold the notice list");
        var mark = new Path { Data = compact == ListLeft ? RightMark : LeftMark, Stroke = UI.Brush(UI.Primary), StrokeThickness = 2.4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
        var icon = new Viewbox { Width = 10, Height = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = new Canvas { Width = 24, Height = 24, Children = { mark } } };
        arrow = icon;
        // Drawn as the focus's buttons (PillButton): round, and square in a pixel theme (PanelTheme.Corner); the fill at rest, the
        // selected fill under the pointer, the pressed fill pressed, and no ring (the accent ring is the keyboard's alone). The fills
        // are see-through, as the other buttons', so that the panel's grain, glow and glass show through; the hairline stops at the
        // button (ToggleGapLine). No tip: the arrow says it.
        var face = new SmoothBorder { Width = ToggleSize, Height = ToggleSize, CornerRadius = new CornerRadius(PanelTheme.Corner(ToggleSize / 2)), Child = icon };
        var button = new Button
        {
            Content = face, Cursor = Cursors.Hand, Template = NoticeButtonTemplate, FocusVisualStyle = (Style)Application.Current.FindResource("PanelKeyboardFocus"),
            HorizontalAlignment = LineSide, VerticalAlignment = VerticalAlignment.Center,
            // Centered on the hairline, which lies ListLead out of the column's content.
            Margin = FromLineSide(-(ListLead - .5 + ToggleSize / 2))
        };
        void Paint(bool over, bool down)
        {
            face.Background = UI.Brush(down ? PanelTheme.Hex("pressed") : over ? UI.FillSelected : UI.Fill);
        }
        Paint(false, false);
        Feel(button, Paint);
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => ToggleNoticeList();
        return button;
    }

    private NoticeListReveal? _listReveal;
    private bool _listMoving;
    private Action? _finishListMove;
    private const double ListMoveLength = 240;

    private void ToggleNoticeList()
    {
        if (BeginListMove() is not { } move) return;
        var reveal = _listReveal;
        var column = NoticesContent.ColumnDefinitions[ListIndex];
        // Timed from the first frame drawn: BeginListMove rebuilds the list column and lays it out, and timed from before that
        // the move would begin part of the way through.
        long start = 0;
        void Step(object? sender, EventArgs e)
        {
            if (start == 0) start = System.Diagnostics.Stopwatch.GetTimestamp();
            double ms = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (ms < ListMoveLength && reveal == _listReveal && NoticesContent.ColumnDefinitions.Count == 2 && NoticesContent.ColumnDefinitions[ListIndex] == column)
            {
                move.Draw(ms);
                return;
            }
            CompositionTarget.Rendering -= Step;
            move.Finish();
        }
        _finishListMove = () =>
        {
            CompositionTarget.Rendering -= Step;
            move.Finish();
        };
        CompositionTarget.Rendering += Step;
    }

    // The offscreen renderer sets the elapsed time and can inspect the last frame before the strip takes over.
    private (Action<double> Draw, Action Finish)? BeginListMove()
    {
        if (_listMoving || _app.Notices is not { } center) return null;
        bool fold = !Settings.NoticeListCollapsed || _turnsOf is not null;
        double total = NoticesContent.ActualWidth;
        if (_turnsOf is not null) { _turnsOf = null; _turnShown = 0; }
        if (!Animates || total <= 0 || NoticesContent.ColumnDefinitions.Count != 2 || NoticesContent.Children.Count != 2 || _listReveal is null || _pageScroll is null)
        {
            SaveListFold(fold);
            ChangeNoticeList(FitListColumn);
            return null;
        }

        _listMoving = true;
        double railWidth = RailWidth;
        var column = NoticesContent.ColumnDefinitions[ListIndex];
        double wide = fold ? column.ActualWidth : UnfoldedListWidth(total);
        void Replace(bool collapsed)
        {
            double offset = _pageScroll?.VerticalOffset ?? 0;
            SaveListFold(collapsed);
            ChangeNoticeList(FitListColumn);
            if (offset > 0) _pageScroll?.ScrollToVerticalOffset(offset);
        }
        if (!fold)
        {
            Replace(false);
            if (_listReveal is null || _pageScroll is null || NoticesContent.ColumnDefinitions.Count != 2) { _listMoving = false; return null; }
            column = NoticesContent.ColumnDefinitions[ListIndex];
            column.Width = new GridLength(railWidth);
        }
        column.MinWidth = 0;
        var reveal = _listReveal;
        reveal.ContentWidth = wide - ListLead;
        var turn = new RotateTransform(0, reveal.Arrow.Width / 2, reveal.Arrow.Height / 2);
        reveal.Arrow.RenderTransform = turn;
        var scroll = _pageScroll;
        var (rail, number, word) = RailHead(center, moving: true);
        var host = (Grid)reveal.Parent;
        rail.VerticalAlignment = VerticalAlignment.Top;
        rail.Margin = new Thickness(rail.Margin.Left, ((FrameworkElement)reveal.Child).Margin.Top, rail.Margin.Right, 0);
        rail.IsHitTestVisible = false;
        host.Children.Insert(0, rail);
        NoticesContent.UpdateLayout();
        var head = reveal.Head;
        var title = (TextBlock)head.Children[0];
        var count = (TextBlock)head.Children[1];
        var tools = head.Children[2];
        var moveNumber = reveal.Unread > 0 ? MoveUnread(title, count, number, rail, reveal.Unread, reveal.CountLead) : null;
        var edge = new LinearGradientBrush(Colors.Black, Colors.Transparent, 0) { MappingMode = BrushMappingMode.Absolute };
        var rows = MoveListRows(scroll, edge, railWidth - wide);
        var summary = reveal.Summary;
        bool finished = false;
        void Draw(double ms)
        {
            if (finished) return;
            double q = MotionCurve.Ease(ms / ListMoveLength);
            if (!fold) q = 1 - q;
            double width = wide + (railWidth - wide) * q;
            column.Width = new GridLength(width);
            turn.Angle = 180 * q;
            double words = fold ? 1 - MotionCurve.Linear(ms, 110) : MotionCurve.Linear(ms - 30, 120);
            double detail = fold ? 1 - MotionCurve.Linear(ms, 90) : MotionCurve.Linear(ms - 60, 120);
            double heading = fold ? 1 - MotionCurve.Linear(ms, 60) : MotionCurve.Linear(ms - 120, 90);
            double strip = fold ? MotionCurve.Linear(ms - 110, 110) : 1 - MotionCurve.Linear(ms, 70);
            rail.Opacity = q == 0 ? 0 : 1;
            // A long line reaches the shrinking fill before its fade has finished.
            double lost = wide - width;
            double end = Math.Max(30, width - ListLead - Math.Min(12, lost));
            edge.StartPoint = new Point(Math.Max(28, end - Math.Min(28, lost)), 0);
            edge.EndPoint = new Point(end, 0);
            head.OpacityMask = q == 0 ? null : edge;
            rows.Draw(q, words, fold ? MotionCurve.Linear(ms - 90, 150) : 1 - MotionCurve.Linear(ms, 90));
            title.Opacity = fold && moveNumber == null ? detail : heading;
            tools.Opacity = detail;
            // The words before the moving number ("共 ") are gone before it crosses them, and come back once it is home.
            count.Opacity = moveNumber != null && reveal.CountLead.Length > 0
                ? fold ? 1 - MotionCurve.Linear(ms, 40) : MotionCurve.Linear(ms - 170, 80)
                : detail;
            if (summary != null) { summary.Opacity = detail; summary.OpacityMask = head.OpacityMask; }
            word.Opacity = strip;
            if (moveNumber == null) number.Opacity = strip;
            else
            {
                double n = Curves.Bezier(.4, 0, .2, 1, ms / 220);
                moveNumber(fold ? n : 1 - n);
            }
        }
        void Finish()
        {
            if (finished) return;
            finished = true;
            _finishListMove = null;
            rows.Clear();
            host.Children.Remove(rail);
            head.OpacityMask = null;
            title.Opacity = count.Opacity = tools.Opacity = 1;
            title.ClearValue(RenderTransformProperty);
            count.Clip = null;
            if (summary != null) { summary.Opacity = 1; summary.OpacityMask = null; }
            reveal.Arrow.ClearValue(RenderTransformProperty);
            reveal.ContentWidth = double.NaN;
            if (fold) Replace(true);
            else if (NoticesContent.ColumnDefinitions.Count == 2 && NoticesContent.ColumnDefinitions[ListIndex] == column) FitListColumn();
            _listMoving = false;
        }
        _finishListMove = Finish;
        Draw(0);
        return (Draw, Finish);
    }

    // The count can wrap below the title. Only the digits on its first line leave it, after the words before them (lead: "共 ").
    private Action<double> MoveUnread(TextBlock title, TextBlock count, TextBlock number, Grid rail, int unread, string lead)
    {
        double digits = TextWidth(unread.ToString(System.Globalization.CultureInfo.CurrentCulture), count.FontSize, count.FontWeight);
        double before = lead.Length == 0 ? 0 : TextWidth(lead, count.FontSize, count.FontWeight);
        var cut = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(count.RenderSize)),
            new RectangleGeometry(new Rect(Math.Max(0, before - .5), 0, digits + 1, count.LineHeight)));
        var start = count.TranslatePoint(new Point(before, count.LineHeight / 2), number);
        // A wide title can still be visible when the number reaches its last letter.
        var away = new TranslateTransform();
        title.RenderTransform = away;
        var shift = new MatrixTransform();
        var dim = UI.Fixed(number.Text, 13, NoticeLines.HeadLine, UI.Tertiary, FontWeights.SemiBold);
        ((BrowserLabel)dim).Silent = true;
        dim.HorizontalAlignment = HorizontalAlignment.Center;
        dim.VerticalAlignment = VerticalAlignment.Top;
        dim.Margin = new Thickness(0, -RailHeadLift, 0, 0);
        rail.Children.Insert(0, dim);
        number.RenderTransform = dim.RenderTransform = shift;
        return n =>
        {
            count.Clip = n == 0 ? null : cut;
            if (title.Opacity > 0) away.X = Math.Min(0, NoticeLines.Gap - 2 - start.X * n);
            double scale = (11.5 + 1.5 * n) / 13;
            shift.Matrix = new Matrix(scale, 0, 0, scale, start.X * (1 - n), start.Y * (1 - n) + (n - scale) * NoticeLines.HeadLine / 2);
            dim.Opacity = n is > 0 and < 1 ? 1 : 0;
            number.Opacity = n;
        };
    }

    // change: how much wider the column is at the end of a fold (less than 0), by which the scroll bar moves with the column's edge.
    private static (Action<double, double, double> Draw, Action Clear) MoveListRows(ScrollViewer scroll, Brush edge, double change)
    {
        var list = (Panel)scroll.Content;
        var bar = scroll.Template.FindName("PART_VerticalScrollBar", scroll) as FrameworkElement;
        var slide = new TranslateTransform();
        // A wrapped count, a session summary or a pixel of tool centring can lower the first row.
        double lift = PixelClip.Offset(scroll).Y - NoticeLines.HeadLine - NoticeListGap;
        var margin = scroll.Margin;
        if (lift > 1)
        {
            scroll.Margin = new Thickness(margin.Left, margin.Top, margin.Right, margin.Bottom - lift);
            scroll.UpdateLayout();
        }
        var shift = new TranslateTransform();
        scroll.RenderTransform = shift;
        var foot = new TranslateTransform();
        if (bar != null) bar.RenderTransform = slide;
        double top = scroll.VerticalOffset, bottom = top + scroll.ViewportHeight;
        var rows = new List<(Border Row, double Radius, DrawingBrush Paint, GeometryDrawing Fill, FrameworkElement Words, double Opacity, UIElement Bin)>();
        foreach (FrameworkElement row in list.Children)
        {
            double y = PixelClip.Offset(row).Y;
            if (y >= bottom) break;
            if (y + row.ActualHeight <= top || row is not Border { Child: Grid grid } border || !RowParts.TryGetValue(row, out var parts)) continue;
            double radius = border.CornerRadius.TopRight;
            // Changing UIElement.Clip invalidates arrange, even when only the geometry changes.
            var shape = new GeometryDrawing(border.Background, null, null);
            var paint = new DrawingBrush(shape)
            {
                ViewboxUnits = BrushMappingMode.Absolute, ViewportUnits = BrushMappingMode.Absolute,
                Viewbox = new Rect(row.RenderSize), Viewport = new Rect(row.RenderSize)
            };
            if (row.OpacityMask is LinearGradientBrush fade) fade.Transform = foot;
            rows.Add((border, radius, paint, shape, parts.Words, parts.Words.Opacity, grid.Children[^1]));
        }
        void Draw(double q, double opacity, double raised)
        {
            shift.Y = -lift * (lift > 1 ? raised : q);
            foot.Y = -shift.Y - (lift > 1 ? lift : 0);
            if (bar != null) { bar.Opacity = opacity; slide.X = change * q; }
            if (rows.Count == 0) list.Opacity = opacity;
            foreach (var (row, radius, paint, fill, words, rest, bin) in rows)
            {
                row.Child.OpacityMask = q > 0 && opacity > 0 ? edge : null;
                if (row.Background != paint) fill.Brush = row.Background;
                if (fill.Brush is not SolidColorBrush { Color.A: 0 })
                {
                    double width = row.ActualWidth + (RailRowWidth - row.ActualWidth) * q;
                    // The corners on the right, as the row's own; those on the left are the row's, so the shape begins beyond them.
                    double before = 2 * radius;
                    fill.Geometry = SmoothCorners.Outline(new Rect(-before, 0, width + before, row.ActualHeight), radius, keep: false);
                    row.Background = q == 0 ? fill.Brush : paint;
                }
                words.Opacity = rest * opacity;
                bin.Opacity = opacity;
            }
        }
        void Clear()
        {
            if (bar != null) { bar.ClearValue(RenderTransformProperty); bar.Opacity = 1; }
            scroll.ClearValue(RenderTransformProperty);
            list.Opacity = 1;
            scroll.Margin = margin;
            foreach (var (row, _, paint, fill, words, rest, bin) in rows)
            {
                if (row.Background == paint) row.Background = fill.Brush;
                if (row.OpacityMask is LinearGradientBrush fade) fade.ClearValue(Brush.TransformProperty);
                row.Child.OpacityMask = null;
                words.Opacity = rest;
                bin.Opacity = 1;
            }
        }
        return (Draw, Clear);
    }

    // The fold is kept with the panel's other settings, without building the page again (as the page chosen is, PanelSettingsEdited).
    private void SaveListFold(bool fold)
    {
        if (Settings.NoticeListCollapsed == fold) return;
        Settings.NoticeListCollapsed = fold;
        _app.PanelSettingsEdited(this);
    }

    private void ShareColumns(double share)
    {
        NoticesContent.ColumnDefinitions[FocusIndex].Width = new GridLength(100 - share, GridUnitType.Star);
        NoticesContent.ColumnDefinitions[ListIndex].Width = new GridLength(share, GridUnitType.Star);
    }

    private void WatchListShareDrag()
    {
        if (_listShareWatching) return;
        _listShareWatching = true;
        NoticesContent.MouseMove += (_, e) =>
        {
            if (_listShareDrag is null || !NoticesContent.IsMouseCaptured) return;
            e.Handled = true;
            double total = NoticesContent.ActualWidth;
            if (total <= 0 || NoticesContent.ColumnDefinitions.Count != 2) return;
            double share = NoticeColumns.ShareAt(PixelClip.Position(e, NoticesContent).X - _listShareGrab, total, ListLeft, ListMinimum, FocusMinimum);
            if (Math.Abs(share - _listShareDrag.Value) < .05) return;
            _listShareDrag = share;
            ShareColumns(share);
        };
        NoticesContent.MouseLeftButtonUp += (_, e) =>
        {
            if (_listShareDrag is null) return;
            e.Handled = true;
            NoticesContent.ReleaseMouseCapture();
        };
        // Released, or the capture taken away (another window, Esc): the share is saved where it stands.
        NoticesContent.LostMouseCapture += (_, _) =>
        {
            if (_listShareDrag is not { } share) return;
            _listShareDrag = null;
            if (_listDivider is { } divider) divider.Show(divider.Grip.IsMouseOver);
            SaveListShare(share);
            if (_expanded && !_pointerInside && !ShelfHolds) PointerChanged(false);
        };
    }

    private void SaveListShare(double share)
    {
        share = NoticeColumns.Clamp(share);
        if (Math.Abs(share - Settings.NoticeListShare) < .05)
        {
            // Back where it started: the columns go back to the saved share.
            if (NoticesContent.ColumnDefinitions.Count == 2) ShareColumns(share);
            return;
        }
        // The page already shows the new widths: it is fitted to the settings that come back rather than built again, unless
        // something on it was laid out for the old widths (the planner's editor, which may cover the list on a narrow focus; a
        // search's marks, cut to the old preview's room).
        _noticeResizeSaved = _noticeForm is null && _searchTerms.Count == 0;
        try { _app.UpdateSettingsFor(Profile, SettingsWith(s => s.NoticeListShare = share)); }
        finally { _noticeResizeSaved = false; }
    }
}
