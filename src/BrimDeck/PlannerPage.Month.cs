using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;

namespace BrimDeck;

// Turning the wide month: the wheel over it, and how one month gives way to another. However the month changes (the wheel, the
// arrows, "今天", a month picked, a day of the month before or after), the old one moves a little toward the side it is left for and
// is gone before the new one comes in from the other, as in the date picker (DatePickerMotion). Two months have the same rows and
// columns: fading over each other as the panel's pages do their figures ran together, and sliding side by side by a whole width it
// could not be seen where one ended and the next began. While the wheel turns on, each month takes the last one's place at once with a
// small move. The title changes at once, so it can be read all the while.
// A month takes about 20 ms to build and lay out, and its text is painted over several frames after that: built as the wheel turned, it
// held up the first frames of its way in and came in half empty. So once the pointer is over the month, the ones before and after it are
// built beside it, a week a frame, and a turn only moves them. They go as the page is hidden or its size changes.
internal sealed partial class PlannerPage
{
    // A month's days. Key: what they were drawn for besides the month and the chosen day.
    private sealed class MonthSheet : Grid
    {
        public DateOnly Month, Chosen;
        public MonthKey Key;
        public IReadOnlyList<AgendaDayMark> Marks = [];
        public readonly Dictionary<DateOnly, CalendarCell> Cells = [];
        // Its text keeps its sharp drawing as it fades: nothing but the panel is behind it.
        public MonthSheet() => TextSurface.SetFadesOnGround(this, true);
        // Puts it at rest at x, with no motion left.
        public void Place(double x)
        {
            BeginAnimation(OpacityProperty, null); Opacity = 1;
            if (RenderTransform is TranslateTransform { IsFrozen: false } || x != RenderTransform.Value.OffsetX) RenderTransform = x == 0 ? Transform.Identity : new TranslateTransform(x, 0);
        }
        // From x to another place and from an opacity to another, after a wait.
        public void Move(double x, double toX, double opacity, double toOpacity, int milliseconds, int wait, Action done)
        {
            var shift = new TranslateTransform(x, 0);
            Opacity = opacity; RenderTransform = shift;
            var begin = TimeSpan.FromMilliseconds(wait);
            var fade = Soft.FadeOpacity(opacity, toOpacity, milliseconds, Soft.Follow); fade.BeginTime = begin;
            fade.Completed += (_, _) => done();
            BeginAnimation(OpacityProperty, fade);
            shift.BeginAnimation(TranslateTransform.XProperty, new PixelMove(this, x, toX, TimeSpan.FromMilliseconds(milliseconds), Soft.Follow) { BeginTime = begin });
        }
        // Only the month shown takes the pointer and is there for screen readers.
        public bool Shown { get => IsHitTestVisible; set { if (value == IsHitTestVisible) return; IsHitTestVisible = value; UIElementAutomationPeer.FromElement(this)?.InvalidatePeer(); } }
        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
        private sealed class Peer(MonthSheet sheet) : FrameworkElementAutomationPeer(sheet)
        {
            protected override List<AutomationPeer>? GetChildrenCore() => sheet.Shown ? base.GetChildrenCore() : null;
            protected override bool IsControlElementCore() => false;
            protected override bool IsContentElementCore() => false;
        }
    }
    private readonly record struct MonthKey(int Revision, DateOnly Today, int Locale, double Cell, double Fill);

    private readonly WheelSteps _monthWheel = new();
    // _monthTurning: the month shown is on its way in, and the one before it perhaps still on its way out.
    private bool _monthTurning, _monthHovered, _buildingAhead;
    // The way the last turn went: the next is likely the same way, so that month is built first.
    private int _monthWay = 1;
    private const int Weeks = 6;
    // A month leaves in MonthLeave, and once hardly anything of it is left (MonthWait) the new one arrives in MonthArrive. One that takes
    // the place of a month still on its way starts at QuickOpacity, half as far away: with nothing seen in between, a wheel turning on
    // would make the month flicker.
    private const int MonthLeave = 110, MonthWait = 90, MonthArrive = 200;
    private const double QuickOpacity = .45;

    private MonthKey CurrentMonthKey => new(Book.Revision, Today, Locale.Generation, _cell, _fill);
    // How far the months built ahead lie beside the one shown, out of sight: the place's width, on whole pixels of the display.
    private double MonthStep { get { double scale = VisualTreeHelper.GetDpi(this).DpiScaleX; return Math.Round(_monthPlace.ActualWidth * scale) / scale; } }

    // Down goes to the next month and up to the one before. The wheel never goes on to the panel from here, where it would switch
    // the page: also a part of a swipe that turns nothing yet.
    private void MonthWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        if (_monthWheel.Feed(e.Delta, DateTimeOffset.UtcNow) is var steps and not 0) Step(-steps, weeks: false, days: false);
    }

    // The wide month turned to another: only the month and its title are drawn again. What else has changed, a press under way, and a
    // title of the day that depends on the month (DayTitle, beside a Persian month) leave it to Show.
    private void ToMonth(DateOnly month)
    {
        bool alone = _layout == AgendaLayout.Wide && !_pressing && _localeSeen == Locale.Generation && Locale.Main != CalendarSystem.Persian && _shownKey == ShownKey(ShownBaseKey(), Now);
        _month = month;
        if (!alone) { Show(); return; }
        _shownKey = ShownKey(ShownBaseKey(), Now);
        ShowMonthHead();
        ShowCalendar();
    }

    // direction: 1 when the month turned to a later one, -1 to an earlier one, 0 when the same month is drawn anew.
    private void ShowMonth(DayOfWeek weekStart, int direction)
    {
        if (_weekdays is not null)
        {
            var weekKey = (weekStart, Loc.Language, Look.Generation);
            if (_weekdaysDrawn != weekKey) { FillWeekdays(_weekdays, weekStart); _weekdaysDrawn = weekKey; }
        }
        var key = CurrentMonthKey;
        double width = MonthStep;
        PageToolTips.CloseWithin(_monthGrid);
        if (direction == 0 || !IsVisible || width < 1 || !Soft.For(_deck.PanelSettings))
        {
            RestMonths(ahead: false);
            Begin(_monthGrid, _month, key); Finish(_monthGrid);
            _calendarCells = _monthGrid.Cells;
            BuildAhead();
            return;
        }
        var old = _monthGrid;
        bool quick = _monthTurning;
        var month = _monthPlace.Children.Cast<MonthSheet>().FirstOrDefault(sheet => sheet != old && sheet.Month == _month && sheet.Key == key) ?? Begin(new MonthSheet(), _month, key);
        if (month.Parent is null) _monthPlace.Children.Add(month);
        Finish(month);
        if (month.Chosen != _day)
        {
            if (month.Cells.TryGetValue(month.Chosen, out var before)) before.Select(false);
            if (month.Cells.TryGetValue(_day, out var now)) now.Select(true);
            month.Chosen = _day;
        }
        old.Shown = false; month.Shown = true;
        _monthGrid = month; _calendarCells = month.Cells; _monthWay = direction; _monthTurning = true;
        if (quick) PlaceBeside();
        const double travel = DatePickerMotion.Travel;
        double from = direction * (quick ? travel / 2 : travel), faint = quick ? QuickOpacity : 0;
        // Held as it will start until it is laid out, so that its way in loses none of its beginning.
        month.Place(from); month.Opacity = faint;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (!ReferenceEquals(_monthGrid, month) || !_monthTurning) return;
            Native.FramePump.FollowSwitch(MonthWait + MonthArrive + 40);
            if (!quick) old.Move(0, -direction * travel, 1, 0, MonthLeave, 0, () => { if (ReferenceEquals(_monthGrid, month) && _monthTurning) PlaceBeside(); });
            month.Move(from, 0, faint, 1, MonthArrive, quick ? 0 : MonthWait, () => { if (ReferenceEquals(_monthGrid, month) && _monthTurning) { RestMonths(ahead: true); BuildAhead(); } });
            BuildAhead();
        });
    }

    // Always six weeks, the month's days padded with the days before and after it, so every month fills the column alike.
    private MonthSheet Begin(MonthSheet sheet, DateOnly month, MonthKey key)
    {
        sheet.Children.Clear(); sheet.RowDefinitions.Clear(); sheet.ColumnDefinitions.Clear(); sheet.Cells.Clear();
        for (int i = 0; i < 7; i++) sheet.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < Weeks; i++) sheet.RowDefinitions.Add(new RowDefinition { Height = new GridLength(_cell) });
        sheet.Month = month; sheet.Key = key; sheet.Chosen = _day;
        sheet.Marks = Book.Marks(AgendaCalendar.FirstShown(month, Locale.WeekStart), Weeks * 7);
        return sheet;
    }

    // Whether all of the month's weeks are there.
    private static bool Whole(MonthSheet sheet) => sheet.Children.Count == Weeks * 7;

    private void AddWeek(MonthSheet sheet)
    {
        var end = Locale.AddMonths(sheet.Month, 1);
        for (int start = sheet.Children.Count, i = start; i < start + 7; i++)
        {
            var mark = sheet.Marks[i];
            var cell = DayCell(sheet.Cells, mark, mark.Day >= sheet.Month && mark.Day < end, i == 0, _cell, week: false);
            Grid.SetRow(cell, i / 7); Grid.SetColumn(cell, i % 7);
            sheet.Children.Add(cell);
        }
    }

    private void Finish(MonthSheet sheet) { while (!Whole(sheet)) AddWeek(sheet); }

    // The months before and after the one shown, a week in each frame, the way of the last turn first.
    private void BuildAhead()
    {
        if (_buildingAhead || NextAhead() is null) return;
        _buildingAhead = true;
        PageFrame.Next(() =>
        {
            _buildingAhead = false;
            if (NextAhead() is not { } sheet) return;
            if (sheet.Parent is null) _monthPlace.Children.Add(sheet);
            AddWeek(sheet);
            BuildAhead();
        });
    }

    // The month to go on with, begun where it is not there yet; null when both are, or nothing is likely to turn.
    private MonthSheet? NextAhead()
    {
        if (_layout != AgendaLayout.Wide || !IsVisible || !_monthHovered || !Soft.For(_deck.PanelSettings)) return null;
        double width = MonthStep;
        // Changed data is drawn by Show first, which begins anew.
        var key = CurrentMonthKey;
        if (width < 1 || !Whole(_monthGrid) || _monthGrid.Key with { Cell = _cell, Fill = _fill } != key) return null;
        // A change of the page's size has fitted its cells in place (ShowCalendar, SizeCalendar).
        _monthGrid.Key = key;
        foreach (int way in new[] { _monthWay, -_monthWay })
        {
            var month = Locale.AddMonths(_monthGrid.Month, way);
            if (month == _monthGrid.Month) continue;
            if (_monthPlace.Children.Cast<MonthSheet>().FirstOrDefault(sheet => sheet.Month == month && sheet.Key == key) is { } there) { if (Whole(there)) continue; return there; }
            var next = Begin(new MonthSheet(), month, key);
            next.Place(way * width); next.Shown = false;
            return next;
        }
        return null;
    }

    // Every month but the one shown goes to its place beside it, out of sight, or away when it is not the one before or after.
    private void PlaceBeside()
    {
        double width = MonthStep;
        for (int i = _monthPlace.Children.Count - 1; i >= 0; i--)
        {
            if (_monthPlace.Children[i] is not MonthSheet sheet || sheet == _monthGrid) continue;
            int way = sheet.Month.CompareTo(_monthGrid.Month);
            if (way != 0 && sheet.Key == _monthGrid.Key && sheet.Month == Locale.AddMonths(_monthGrid.Month, way)) sheet.Place(way * width);
            else _monthPlace.Children.RemoveAt(i);
        }
    }

    // The month shown is in its place at once. ahead: the months beside it stay.
    private void RestMonths(bool ahead)
    {
        if (ahead) PlaceBeside();
        else for (int i = _monthPlace.Children.Count - 1; i >= 0; i--) if (_monthPlace.Children[i] != _monthGrid) _monthPlace.Children.RemoveAt(i);
        _monthTurning = false;
        _monthGrid.Place(0);
    }
}
