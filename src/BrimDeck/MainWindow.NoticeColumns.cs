using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;

namespace BrimDeck;

// The notices page shares its width between the notice in front and the list (DeckSettings.NoticeListShare). The hairline at the
// list's left edge can be dragged to give either column more of the width, within NoticeColumns' range and the columns' least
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

    private double ListShare => _listShareDrag ?? Settings.NoticeListShare;

    // The list folded into a strip of icons (DeckSettings.NoticeListCollapsed). A session's turns, shown in the list's place, unfold it
    // while they are shown.
    private bool ListCompact => Settings.NoticeListCollapsed && _turnsOf is null;

    // The strip's width: its hairline, the column's padding, and the rows' icons with as much room on their right as on their left
    // (the rows' fill reaches 8 out of the padding, and the icon sits 8 into the fill).
    private const double RailWidth = 1 + ListPadding - 8 + 8 + 24 + ListPadding;

    // The list's width on a page of this inner width, as the columns' star widths and least widths give it.
    private double NoticeListWidth(double total) => ListCompact ? RailWidth : UnfoldedListWidth(total);
    private double UnfoldedListWidth(double total) => Math.Max(ListMinimum, Math.Min(total - FocusMinimum, total * ListShare / 100));

    private void AddNoticeColumns()
    {
        NoticesContent.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = FocusMinimum });
        NoticesContent.ColumnDefinitions.Add(new ColumnDefinition());
        FitListColumn();
    }

    // The columns' widths for the list as it is now: shared by proportion, or the strip at its own width.
    private void FitListColumn()
    {
        if (NoticesContent.ColumnDefinitions.Count != 2) return;
        var (focus, list) = (NoticesContent.ColumnDefinitions[0], NoticesContent.ColumnDefinitions[1]);
        focus.Width = ListCompact ? new GridLength(1, GridUnitType.Star) : new GridLength(100 - ListShare, GridUnitType.Star);
        list.Width = ListCompact ? new GridLength(RailWidth) : new GridLength(ListShare, GridUnitType.Star);
        list.MinWidth = ListCompact ? 0 : ListMinimum;
    }

    // The list column's padding inside its hairline (ListColumn, TurnsColumn).
    private const double ListPadding = 14;
    // Where the list column's content begins: the hairline (drawn by NoticeListDivider) and the padding.
    private const double ListLead = 1 + ListPadding;

    // A line down the column's height, of this width, in two parts with the button's height left out of its middle, where the
    // button sits; set paints both parts (null draws nothing).
    private static (Grid Line, Action<Brush?> Set) ToggleGapLine(double width)
    {
        var (upper, lower) = (new Border { Width = width }, new Border { Width = width });
        Grid.SetRow(lower, 2);
        var line = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false,
            RowDefinitions = { new RowDefinition(), new RowDefinition { Height = new GridLength(ToggleSize) }, new RowDefinition() },
            Children = { upper, lower }
        };
        return (line, brush => { upper.Background = brush; lower.Background = brush; });
    }

    // Laid in the list column (whose content begins ListLead in), drawing its hairline: the part that takes the pointer is 12 DIP
    // wide, from 6 left of the hairline to where the rows' fill begins, reaching out of the column's padding (a grid does not clip
    // what lies beyond it). At rest it draws nothing over the hairline. Folded into the strip, the line is not dragged. Over its
    // middle sits the button that folds the list and unfolds it (NoticeListToggle), with a part around it where the line is not
    // dragged. The hairline and the lit line stop at the button, whose fill lets the panel show through.
    private Grid NoticeListDivider()
    {
        bool compact = ListCompact;
        var (hairline, setHairline) = ToggleGapLine(1);
        hairline.Margin = new Thickness(-ListLead, 0, 0, 0);
        setHairline(UI.Brush(UI.Hairline));
        var (line, setLine) = ToggleGapLine(2);
        line.Margin = new Thickness(DividerGrip / 2, 0, 0, 0);
        var grip = new Border
        {
            Width = DividerGrip, Margin = new Thickness(-(ListLead + DividerGrip / 2), 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left,
            Background = Brushes.Transparent, Cursor = compact ? null : Cursors.SizeWE, Child = line
        };
        if (compact) return new Grid { Children = { hairline, grip, NoticeListToggle(compact) } };
        // Around the button the line is not taken: a still part over the grip, ToggleQuiet above and below the button, keeps the
        // arrow pointer there and the line unlit, so that coming to the button does not first turn the pointer into the drag's.
        var quiet = new Border
        {
            Width = DividerGrip, Height = ToggleSize + 2 * ToggleQuiet, Margin = grip.Margin,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent, Cursor = Cursors.Arrow
        };
        quiet.MouseLeftButtonDown += (_, e) => e.Handled = true;
        var divider = new Grid { Children = { hairline, grip, quiet, NoticeListToggle(compact) } };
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
            _listShareGrab = e.GetPosition(grip).X - DividerGrip / 2;
            _listShareDrag = Settings.NoticeListShare;
            Show(true);
            // The page's grid takes the pointer, not the line: the page may be built again during the drag (new data), and the
            // new line would not have it.
            NoticesContent.CaptureMouse();
        };
        return divider;
    }

    // The round button on the hairline's middle: an arrow toward the side the line moves to, right to fold the list into the strip,
    // left to unfold it.
    private static readonly Geometry FoldMark = FrozenGeometry("M 9,5 L 16,12 L 9,19"), UnfoldMark = FrozenGeometry("M 15,5 L 8,12 L 15,19");
    private const double ToggleSize = 22;
    // How far above and below the button the line cannot be dragged.
    private const double ToggleQuiet = 16;

    private Button NoticeListToggle(bool compact)
    {
        string name = compact ? Loc.T("展开通知列表", "Show the notice list") : Loc.T("收起通知列表", "Fold the notice list");
        var mark = new Path { Data = compact ? UnfoldMark : FoldMark, Stroke = UI.Brush(UI.Primary), StrokeThickness = 2.4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
        var icon = new Viewbox { Width = 10, Height = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = new Canvas { Width = 24, Height = 24, Children = { mark } } };
        // Drawn as the focus's buttons (PillButton): round, and square in a pixel theme (PanelTheme.Corner); the fill at rest, the
        // selected fill under the pointer, the pressed fill pressed, and no ring (the accent ring is the keyboard's alone). The fills
        // are see-through, as the other buttons', so that the panel's grain, glow and glass show through; the hairline stops at the
        // button (ToggleGapLine). No tip: the arrow says it.
        var face = new Border { Width = ToggleSize, Height = ToggleSize, CornerRadius = new CornerRadius(PanelTheme.Corner(ToggleSize / 2)), Child = icon };
        var button = new Button
        {
            Content = face, Cursor = Cursors.Hand, Template = NoticeButtonTemplate, FocusVisualStyle = (Style)Application.Current.FindResource("PanelKeyboardFocus"),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            // Centered on the hairline, which lies ListLead left of the column's content.
            Margin = new Thickness(-(ListLead - .5 + ToggleSize / 2), 0, 0, 0)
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

    // While the list folds or unfolds: the content it lays out at the whole list's width (NoticeListReveal), and whether the move
    // is under way, so that a second click waits for it to end.
    private NoticeListReveal? _listReveal;
    private bool _listMoving;
    private const double ListMoveLength = 260;

    // Folds the list into the strip of icons, or unfolds it. The list column's width moves between the two while its content keeps
    // its places, cut at the column's edge: folding, the whole list is cut down to its icons and the strip takes its place at the
    // end; unfolding, the whole list takes the strip's place at once and is uncovered. Only the list column is built again (as a
    // change of family builds it, ChangeNoticeList); without animations the change is made at once.
    private void ToggleNoticeList()
    {
        if (_listMoving || _app.Notices is null) return;
        bool fold = !Settings.NoticeListCollapsed || _turnsOf is not null;
        double total = NoticesContent.ActualWidth;
        bool moves = Animates && total > 0 && NoticesContent.ColumnDefinitions.Count == 2 && NoticesContent.Children.Count == 2 && _listReveal is not null;
        if (fold && _turnsOf is not null) { _turnsOf = null; _turnShown = 0; }
        if (!moves)
        {
            SaveListFold(fold);
            ChangeNoticeList(FitListColumn);
            return;
        }
        var column = NoticesContent.ColumnDefinitions[1];
        double from = column.ActualWidth;
        if (fold)
        {
            // The list as it is, laid out at its own width while the column narrows; the strip comes in at the end.
            _listReveal!.ContentWidth = _listReveal.ActualWidth;
            // Kept at the end, or when the page is built again before it (a notice arriving), which built the list unfolded.
            void Folded()
            {
                SaveListFold(true);
                ChangeNoticeList(FitListColumn);
            }
            MoveListColumn(column, from, RailWidth, Folded, cut: Folded);
        }
        else
        {
            double to = UnfoldedListWidth(total);
            SaveListFold(false);
            // The whole list in the strip's place, its width held at the column's while the column is narrower than that.
            column.Width = new GridLength(from); column.MinWidth = 0;
            ChangeNoticeList(() => { });
            column = NoticesContent.ColumnDefinitions.Count == 2 ? NoticesContent.ColumnDefinitions[1] : column;
            column.Width = new GridLength(from); column.MinWidth = 0;
            if (_listReveal is { } reveal) reveal.ContentWidth = to - ListLead;
            MoveListColumn(column, from, to, () =>
            {
                if (_listReveal is { } shown) shown.ContentWidth = double.NaN;
                FitListColumn();
            });
        }
    }

    // The list column's width eased from one width to another, a frame at a time; done once it has arrived. A page built again
    // meanwhile (new columns) ends the move with cut in place of done: the new page has its own widths.
    private void MoveListColumn(ColumnDefinition column, double from, double to, Action done, Action? cut = null)
    {
        _listMoving = true;
        long start = Environment.TickCount64;
        void Step(object? sender, EventArgs e)
        {
            bool gone = NoticesContent.ColumnDefinitions.Count != 2 || !ReferenceEquals(NoticesContent.ColumnDefinitions[1], column);
            double t = MotionCurve.Linear(Environment.TickCount64 - start, ListMoveLength);
            if (!gone) column.Width = new GridLength(from + (to - from) * MotionCurve.Ease(t));
            if (!gone && t < 1) return;
            CompositionTarget.Rendering -= Step;
            _listMoving = false;
            if (!gone) done(); else cut?.Invoke();
        }
        column.MinWidth = 0;
        CompositionTarget.Rendering += Step;
    }

    // The fold is kept with the panel's other settings, without building the page again (as the page chosen is, PanelSettingsEdited).
    private void SaveListFold(bool fold)
    {
        if (Settings.NoticeListCollapsed == fold) return;
        Settings.NoticeListCollapsed = fold;
        _app.PanelSettingsEdited(this);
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
            double list = total - (e.GetPosition(NoticesContent).X - _listShareGrab);
            list = Math.Clamp(list, ListMinimum, Math.Max(ListMinimum, total - FocusMinimum));
            double share = NoticeColumns.Clamp(list / total * 100);
            if (Math.Abs(share - _listShareDrag.Value) < .05) return;
            _listShareDrag = share;
            NoticesContent.ColumnDefinitions[0].Width = new GridLength(100 - share, GridUnitType.Star);
            NoticesContent.ColumnDefinitions[1].Width = new GridLength(share, GridUnitType.Star);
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
            if (NoticesContent.ColumnDefinitions.Count == 2)
            {
                NoticesContent.ColumnDefinitions[0].Width = new GridLength(100 - share, GridUnitType.Star);
                NoticesContent.ColumnDefinitions[1].Width = new GridLength(share, GridUnitType.Star);
            }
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
