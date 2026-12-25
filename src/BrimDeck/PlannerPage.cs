using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;

namespace BrimDeck;

// The planner page ("计划"): a month on the left and, on the right, the chosen day's events, to-dos or note, one at a time
// (AgendaCalendar.LayoutFor gives the narrower forms). It reads and changes the shared AgendaBook (App.Agenda) only.
//
// The page keeps what the user is typing in through every redraw: the note's box, the to-do box, a to-do being changed and the
// event form are kept and put back in the new rows, and the lists keep their scroll positions. It is drawn again only when what it
// shows changed (ShownKey): the data, the day, the minute where times are shown, the size step, the theme, the language, or the
// settings it follows (the calendar, the week's first day and the festivals, AgendaLocale; where ticked to-dos go,
// AgendaCenter.Habits).
internal sealed partial class PlannerPage : ClipGrid
{
    private readonly MainWindow _deck;
    private PanelLook Look => _deck.Look;
    private AgendaCenter Center => _deck.AgendaData;
    private AgendaBook Book => Center.Book;
    // The clock the page reads; the README renderer gives it a fixed time.
    public Func<DateTime> Clock { get; set; } = () => DeckTime.Clock;
    private DateTime Now => AgendaTime.Minute(Clock());
    private DateOnly Today => DateOnly.FromDateTime(Clock());

    private DateOnly _day, _month;
    private AgendaView _view;
    private bool _blocks;
    private bool _started;
    // How the page is laid out now, and what its frame was built for.
    private AgendaLayout _layout;
    private string _frameKey = "", _shownKey = "", _lookKey = "";
    private double _panelWidth, _width, _height, _cell = AgendaCalendar.CellHeight, _weekHeight = AgendaCalendar.WeekHeight;
    private static AgendaLocale Locale => AgendaLocale.Current;
    // The locale the page was last drawn for, and the calendar its month was chosen in: another one begins its months on other days.
    private int _localeSeen = -1;
    private CalendarSystem _monthSystem;
    private (int Revision, DateOnly Month, DateOnly Day, DateOnly Today, int Locale, double Cell)? _calendarDrawn;
    // Fit: the width of the cell's fill, which what stands under its date is cut to.
    private sealed record CalendarCell(Action<bool> Select, Action<double> Resize, Action<double> Fit);
    private readonly Dictionary<DateOnly, CalendarCell> _calendarCells = [];
    private (DayOfWeek First, string Language, int LookGen)? _weekdaysDrawn;
    private (string BaseKey, string BlockState)? _blocksFast;

    // The frame's parts; their contents are set by Show.
    private Grid _monthHead = null!, _monthGrid = null!, _dayHead = null!, _week = null!;
    // The wide month's row of weekday names, filled by ShowMonth for the week's first day.
    private Grid? _weekdays;
    private Border _status = null!, _body = null!, _footer = null!;

    // An item just added from a notice ("刚加入"), marked on its day until the mark times out or the day is left.
    private string? _marked;
    private DateOnly _markedDay;
    private readonly DispatcherTimer _markTimer;
    private static readonly TimeSpan MarkTime = TimeSpan.FromSeconds(8);

    public PlannerPage(MainWindow deck)
    {
        _deck = deck;
        ClipToBounds = false;
        _markTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = MarkTime };
        _markTimer.Tick += (_, _) => { _markTimer.Stop(); _marked = null; Show(); };
        _noteSave = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = NoteDelay };
        _noteSave.Tick += (_, _) => { _noteSave.Stop(); SaveNote(); };
    }

    // ---- Drawing ----

    // panelWidth: the page's whole width; width and height: what the page itself has, inside the panel's margins.
    public void Render(double panelWidth, double width, double height)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0) return;
        var settings = _deck.PanelSettings;
        if (!_started)
        {
            _started = true;
            _day = Today; _month = Locale.MonthStart(_day);
            _view = settings.AgendaView; _blocks = settings.AgendaBlocks;
        }
        _panelWidth = panelWidth; _width = width; _height = height;
        _layout = AgendaCalendar.LayoutFor(panelWidth, height);
        double cell = _layout == AgendaLayout.Wide ? AgendaCalendar.CellHeightFor(height) : AgendaCalendar.CellHeight;
        bool cellChanged = cell != _cell;
        _cell = cell;
        string look = string.Join('|', Look.Generation, Loc.Language, SystemParameters.HighContrast);
        if (look != _lookKey) { _lookKey = look; _fitted.Clear(); Restyle(); }
        // A resize keeps the frame and the contents: the cells' height redraws the month alone, the width only sets the columns.
        string frame = string.Join('|', _layout, look);
        // A new frame is empty, so it is filled at once, even while a press holds the contents (a drag of the panel's edge across
        // the width or height where the layout changes is such a press).
        bool rebuilt = frame != _frameKey;
        if (rebuilt) { _frameKey = frame; BuildFrame(); _shownKey = ""; }
        else if (cellChanged && _layout == AgendaLayout.Wide && _shownKey.Length > 0) ShowCalendar();
        SizeCalendar();
        Show(force: rebuilt);
    }

    // The wide month's columns and the narrow week's height for the page's size, with room for what stands under the dates.
    private void SizeCalendar()
    {
        if (_layout == AgendaLayout.Wide && ColumnDefinitions.Count == 3)
        {
            var (month, divider) = AgendaCalendar.WideColumns(_panelWidth, Locale.HasUnder);
            if (ColumnDefinitions[0].Width.Value != month) ColumnDefinitions[0].Width = new GridLength(month);
            if (ColumnDefinitions[1].Width.Value != divider) ColumnDefinitions[1].Width = new GridLength(divider);
        }
        else if (_layout == AgendaLayout.Narrow)
        {
            double week = AgendaCalendar.WeekHeightFor(_height, Locale.HasUnder);
            if (week != _weekHeight) { _weekHeight = week; foreach (var cell in _calendarCells.Values) cell.Resize(week); }
            _week.Height = week;
        }
        double fill = FillWidth;
        if (fill != _fill) { _fill = fill; foreach (var cell in _calendarCells.Values) cell.Fit(fill); }
    }
    // The width of a day's fill in the month or the week.
    private double _fill;
    private double FillWidth => _layout == AgendaLayout.Wide
        ? AgendaCalendar.WideColumns(_panelWidth, Locale.HasUnder).Month / 7 - DayInset.Left - DayInset.Right
        : Math.Min(MaxDayFill, _width / 7 - DayInset.Left - DayInset.Right);

    private string ShownBaseKey()
    {
        var habits = AgendaCenter.Habits;
        return string.Join('|', Book.Revision, _day, _month, _view, _blocks, Today, Center.ReadState, Center.SaveFailed, _marked,
            _editorFor, _editingTodo, _addDayPicked, _addDay, _noteTyping, Locale.Generation, habits.AgendaDoneTodos);
    }

    // What the page shows besides its frame; a change of any of it draws the page's contents again.
    private string ShownKey(string baseKey, DateTime now)
    {
        bool timed = _view == AgendaView.Events && _day == Today;
        // Today's events follow the time by the minute; a finer key drew the whole page again on every step of a resize.
        return baseKey + "|" + (timed ? now.Ticks / TimeSpan.TicksPerMinute : 0);
    }

    // Draws the contents again if anything they show changed.
    public void Show(bool force = false)
    {
        if (!_started || _body is null) return;
        if (_marked is not null && _markedDay != _day) { _marked = null; _markTimer.Stop(); }
        if (_localeSeen != Locale.Generation)
        {
            if (_localeSeen >= 0)
            {
                // The months that are open were drawn in the calendar before it, with its first day of a week.
                _dayPopup?.Close(); _monthPopup?.Close(); _addChip?.Popup.Close();
                _editor?.ClosePopups(); _editor?.WriteDays();
                if (_monthSystem != Locale.Main) _month = Locale.MonthStart(_day);
                SizeCalendar();
            }
            _localeSeen = Locale.Generation; _monthSystem = Locale.Main;
        }
        var now = Now;
        string baseKey = ShownBaseKey();
        string key = ShownKey(baseKey, now);
        if (!force && key == _shownKey) return;
        // While a press is under way (the button down, or a pressed button holding the mouse), changed contents wait for its end.
        if (!force && _pressing && (Mouse.LeftButton == MouseButtonState.Pressed || Mouse.Captured is not null)) { _showAfterPress = true; return; }
        if (!force && _view == AgendaView.Events && _blocks && _day == Today && _blocksFast is { } fast && fast.BaseKey == baseKey
            && _blockScroll?.Content is PlannerTimeline timeline && BlocksState(Book.Segments(_day), now) == fast.BlockState)
        {
            timeline.MoveNow(now.TimeOfDay.TotalMinutes);
            _shownKey = key;
            return;
        }
        _shownKey = key;
        if (_view != AgendaView.Note) SaveNote();
        ShowHeads();
        ShowStatus();
        ShowBody(baseKey, now);
        ShowFooter();
    }

    private void BuildFrame()
    {
        _calendarDrawn = null;
        _calendarCells.Clear();
        _weekdaysDrawn = null;
        _blocksFast = null;
        Children.Clear(); RowDefinitions.Clear(); ColumnDefinitions.Clear();
        _monthHead = new Grid { Height = 24 };
        _dayHead = new Grid { Height = 24 };
        _monthGrid = new Grid();
        _weekdays = null;
        _week = new Grid { Height = _weekHeight, Margin = new Thickness(0, 6, 0, 0) };
        _status = new Border { Visibility = Visibility.Collapsed };
        _body = new ClipBorder { ClipToBounds = true };
        _footer = new Border { Margin = new Thickness(0, 6, 0, 0) };
        // The lists are made anew for the new frame; what is being typed is kept (the boxes move into it).
        _eventScroll = null; _todoScroll = null; _blockScroll = null;
        DetachTyping();
        switch (_layout)
        {
            case AgendaLayout.Wide:
            {
                // Render sets the month's and the gap's widths for the page's width (AgendaCalendar.WideColumns).
                ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(AgendaCalendar.MonthWidth) });
                ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(AgendaCalendar.Divider) });
                ColumnDefinitions.Add(new ColumnDefinition());
                var month = new Grid();
                month.RowDefinitions.Add(new RowDefinition { Height = new GridLength(24) });
                month.RowDefinitions.Add(new RowDefinition { Height = new GridLength(22) });
                month.RowDefinitions.Add(new RowDefinition());
                month.Children.Add(_monthHead);
                var weekdays = _weekdays = new Grid { Height = 18, Margin = new Thickness(0, 4, 0, 0) }; Grid.SetRow(weekdays, 1); month.Children.Add(weekdays);
                _monthGrid.Margin = new Thickness(0, AgendaCalendar.MonthGap, 0, 0);
                Grid.SetRow(_monthGrid, 2); month.Children.Add(_monthGrid);
                Children.Add(month);
                var line = new Border { Width = 1, Background = UI.Brush(Look.Hairline), HorizontalAlignment = HorizontalAlignment.Center };
                Grid.SetColumn(line, 1); Children.Add(line);
                var day = DayStack(_dayHead, null, 8);
                Grid.SetColumn(day, 2); Children.Add(day);
                break;
            }
            case AgendaLayout.Narrow:
                Children.Add(DayStack(_monthHead, _week, 6));
                break;
            default:
                Children.Add(DayStack(_dayHead, null, 8));
                break;
        }
    }

    // The day's column: its head, the week under it in the narrow form, the line about the file, the contents and the add bar.
    private Grid DayStack(FrameworkElement head, FrameworkElement? week, double gap)
    {
        var grid = new Grid();
        foreach (var height in new[] { GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto })
            grid.RowDefinitions.Add(new RowDefinition { Height = height });
        grid.Children.Add(head);
        if (week is not null) { Grid.SetRow(week, 1); grid.Children.Add(week); }
        _status.Margin = new Thickness(0, gap, 0, 0);
        Grid.SetRow(_status, 2); grid.Children.Add(_status);
        _body.Margin = new Thickness(0, gap, 0, 0);
        Grid.SetRow(_body, 3); grid.Children.Add(_body);
        Grid.SetRow(_footer, 4); grid.Children.Add(_footer);
        return grid;
    }

    // The weekday names over the wide month, in the order its weeks have (AgendaCalendar.Weekdays).
    private void FillWeekdays(Grid row, DayOfWeek first)
    {
        row.Children.Clear(); row.ColumnDefinitions.Clear();
        var days = AgendaCalendar.Weekdays(first);
        for (int i = 0; i < 7; i++)
        {
            row.ColumnDefinitions.Add(new ColumnDefinition());
            var name = AgendaDraw.Words(Weekday(days[i]), 11, 18, Look.Tertiary);
            name.TextAlignment = TextAlignment.Center;
            Grid.SetColumn(name, i); row.Children.Add(name);
        }
    }

    // A weekday's short name: "一" … "日" / "Mon" … "Sun" (the narrow week's small names too).
    private static string Weekday(DayOfWeek day) => Loc.IsEnglish ? AgendaText.Weekday(day) : "日一二三四五六"[(int)day].ToString();

    // ---- The heads ----

    private void ShowHeads()
    {
        var today = Today;
        switch (_layout)
        {
            case AgendaLayout.Wide:
                Head(_monthHead, MonthTitle(_month), null, _month != Locale.MonthStart(today), Loc.T("上个月", "Previous month"), Loc.T("下个月", "Next month"), -1, false);
                Head(_dayHead, DayTitle(), Switches(), false, null, null, 0, false);
                ShowCalendar();
                break;
            case AgendaLayout.Narrow when _noteTyping:
                // Typing in the note: the week folds away and the head names the day, with "完成" to stop typing.
                var label = AgendaDraw.Label(Loc.T("完成", "Done"), 11.5, Look.Primary, FontWeights.SemiBold);
                var done = AgendaDraw.Face(Look, label, Loc.T("完成", "Done"), EndNote, 20, 6, new Thickness(8, 0, 8, 0), Look.Fill);
                AgendaDraw.Fit(done, label, 20);
                Head(_monthHead, DayTitle(), done, false, null, null, 0, false);
                _week.Visibility = Visibility.Collapsed;
                break;
            case AgendaLayout.Narrow:
                _week.Visibility = Visibility.Visible;
                var first = Locale.WeekStart;
                Head(_monthHead, MonthTitle(_day), null, AgendaCalendar.WeekStart(_day, first) != AgendaCalendar.WeekStart(today, first), Loc.T("上一周", "Previous week"), Loc.T("下一周", "Next week"), -7, true);
                ShowCalendar();
                break;
            default:
                Head(_dayHead, DayTitle(), null, _day != today, Loc.T("前一天", "Previous day"), Loc.T("后一天", "Next day"), -1, true, days: true);
                break;
        }
    }

    // A head's title, centred in the head's height by its letters as drawn (InkCentredText), as the switches' words beside it are.
    private InkCentredText Title(string text) => AgendaDraw.Label(text, 15, Look.Primary, FontWeights.SemiBold);

    // The month's title, which opens the year's months and the years to go to one.
    private AgendaDatePopup? _monthPopup;
    private Button MonthTitle(DateOnly month) => AgendaDraw.HeadButton(Look, AgendaText.Month(month), 15, Loc.T("选择年月", "Choose a month"), () =>
    {
        _monthPopup ??= new AgendaDatePopup(Look);
        // From the head, which stays while its contents are drawn again.
        _monthPopup.ShowMonths(_monthHead, month, Today, GoToMonth);
    });

    // The wide month turns to it as by the arrows, and the day stays; the narrow week goes to its first day, or to today in today's month.
    private void GoToMonth(DateOnly first)
    {
        // A month picked just before the calendar changed is taken as the one its first day is in now.
        first = Locale.MonthStart(first);
        if (_layout == AgendaLayout.Wide) { _month = first; Show(); return; }
        Choose(first == Locale.MonthStart(Today) ? Today : first);
    }

    // The day's title, its festivals and how far it is from today: "11月22日 周日  今天", "2月17日 周二  春节  放假第 3 天，共 9 天", one line
    // that ends in an ellipsis where the head is short of room; the whole of it is in the tooltip.
    private FrameworkElement DayTitle()
    {
        // Beside a Persian month the year stands in the month's title already: the room goes to the festival and the Gregorian date.
        var title = Title(AgendaText.DayTitle(_day, Locale.Main == CalendarSystem.Persian && _layout == AgendaLayout.Wide ? _month : Today));
        // The letters centred are the title's (InkCentredText measures its text in the title's size); the smaller words follow
        // on the same baseline.
        void Add(string words, double size, string color)
        {
            title.Text.Inlines.Add(new System.Windows.Documents.Run(" "));
            title.Text.Inlines.Add(new System.Windows.Documents.Run(words) { FontSize = size, FontWeight = FontWeights.Normal, Foreground = UI.Brush(color) });
        }
        string? festivals = Locale.Festivals(_day);
        if (festivals is not null) Add(festivals, 12.5, Look.Primary);
        if (DayNote(festivals is not null) is { Length: > 0 } note) Add(note, 11.5, Look.Tertiary);
        title.Text.TextWrapping = TextWrapping.NoWrap;
        title.ToolTip = Locale.Details(_day);
        return title;
    }

    // The small words after the title: the day's place in a break, or how far it is from today; beside a month that is not laid out in
    // the Gregorian calendar, the Gregorian date. An English festival's name leaves no room for more than that date.
    private string DayNote(bool festival)
    {
        string? note = festival && Loc.IsEnglish ? null : Locale.Holidays?.Break(_day) is { } days ? days.Note(Locale.Holidays.On(_day).Any(named => days.Festival.Split('、').Contains(named.Chinese))) : AgendaText.Relative(_day, Today);
        string? date = Locale.Main == CalendarSystem.Persian ? Loc.T($"{_day.Month}月{_day.Day}日", _day.ToString("d MMM", CultureInfo.InvariantCulture)) : null;
        return string.Join(" · ", new[] { note, date }.Where(part => part is not null));
    }

    // A head row: its title on the left; on the right "今天" when away from today, the two arrows (when step is not 0) and the switches.
    // step: what an arrow moves by, months (-1 with days false and the wide month), or days.
    private void Head(Grid head, FrameworkElement title, FrameworkElement? right, bool away, string? back, string? forward, int step, bool switches, bool days = false)
    {
        head.Children.Clear(); head.ColumnDefinitions.Clear();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 40 });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (title is TextBlock text) text.TextTrimming = TextTrimming.CharacterEllipsis;
        else if (title is InkCentredText inked) inked.Text.TextTrimming = TextTrimming.CharacterEllipsis;
        head.Children.Add(title);
        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (away)
        {
            var label = AgendaDraw.Label(Loc.T("今天", "Today"), 11.5, Look.Secondary);
            var today = AgendaDraw.Face(Look, label, Loc.T("回到今天", "Go to today"), GoToday, 20, 6, new Thickness(8, 0, 8, 0), Look.Fill);
            AgendaDraw.Fit(today, label, 20);
            today.Margin = new Thickness(0, 0, 4, 0);
            tools.Children.Add(today);
        }
        if (step != 0)
        {
            bool weeks = step == -7;
            // The arrows keep their names for screen readers but show no tooltip.
            var previous = AgendaDraw.IconButton(Look, AgendaDraw.Left, back!, () => Step(-1, weeks, days));
            previous.ToolTip = null;
            tools.Children.Add(previous);
            var next = AgendaDraw.IconButton(Look, AgendaDraw.Right, forward!, () => Step(1, weeks, days));
            next.ToolTip = null;
            next.Margin = new Thickness(2, 0, 0, 0);
            tools.Children.Add(next);
        }
        if (switches) { var group = Switches(); group.Margin = new Thickness(8, 0, 0, 0); tools.Children.Add(group); }
        if (right is not null) tools.Children.Add(right);
        Grid.SetColumn(tools, 1);
        head.Children.Add(tools);
    }

    // The three switches: 日程 with the day's events, 待办 with its open to-dos, 便签 with a dot when it has a note. One segmented
    // control (AgendaDraw.Segments): the chosen one has the fill, the others brighten under the pointer.
    private FrameworkElement Switches()
    {
        var counts = Book.Counts(_day, Today);
        var views = new[] { (AgendaView.Events, Loc.T("日程", "Events")), (AgendaView.Todos, Loc.T("待办", "To-dos")), (AgendaView.Note, Loc.T("便签", "Note")) };
        var names = views.Select(view => view.Item2).ToArray();
        var segments = new List<Button>();
        foreach (var (view, name) in views)
        {
            bool on = view == _view;
            var label = new StackPanel { Orientation = Orientation.Horizontal };
            var words = AgendaDraw.Label(name, 12, on ? Look.Primary : Look.Secondary);
            label.Children.Add(words);
            int count = view switch { AgendaView.Events => counts.Events, AgendaView.Todos => counts.OpenTodos, _ => 0 };
            string spoken = name;
            CompactWords? figure = null;
            Ellipse? dot = null;
            if (count > 0)
            {
                // The figure's middle on the words' (CompactWords.ExactMiddle): placed on whole pixels as a label is, a figure 8
                // pixels tall beside words 11 pixels tall stood half a pixel low at 100 %.
                figure = new CompactWords(count.ToString(CultureInfo.InvariantCulture), 12, on ? Look.Secondary : Look.Tertiary) { ExactMiddle = true, Margin = new Thickness(5, 0, 0, 0) };
                label.Children.Add(figure);
                spoken += " " + count.ToString(CultureInfo.InvariantCulture);
            }
            else if (view == AgendaView.Note && counts.Note)
            {
                dot = new Ellipse { Width = 4, Height = 4, Fill = UI.Brush(on ? Look.Secondary : Look.Tertiary), Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, UseLayoutRounding = false };
                label.Children.Add(dot);
                spoken += Loc.T("，已写", ", written");
            }
            var chosen = view;
            var button = AgendaDraw.Segment(Look, label, spoken, on, () => SetView(chosen), bright =>
            {
                words.Text.Foreground = UI.Brush(bright ? Look.Primary : Look.Secondary);
                figure?.Recolor(bright ? Look.Secondary : Look.Tertiary);
                if (dot is not null) dot.Fill = UI.Brush(bright ? Look.Secondary : Look.Tertiary);
            }, SwitchHeight, new Thickness(10, 0, 10, 0));
            AgendaDraw.Fit(button, words, SwitchHeight, names);
            segments.Add(button);
        }
        int chosenAt = Array.FindIndex(views, view => view.Item1 == _view);
        int? from = _switchDrawn is { } drawn && drawn != _view ? Array.FindIndex(views, view => view.Item1 == drawn) : null;
        _switchDrawn = _view;
        return AgendaDraw.Segments(Look, segments, chosenAt, from, Soft.For(_deck.PanelSettings));
    }
    private const double SwitchHeight = 20;
    // The view the switches were last drawn for: drawn for another, their fill glides from it.
    private AgendaView? _switchDrawn;

    // ---- Moving about ----

    private void Step(int direction, bool weeks, bool days)
    {
        _monthPopup?.Close();
        if (days) { Choose(_day.AddDays(direction)); return; }
        if (weeks) { Choose(_day.AddDays(7 * direction)); return; }
        _month = Locale.AddMonths(_month, direction);
        Show();
    }

    private void GoToday() { _monthPopup?.Close(); Choose(Today); }

    // Chooses a day: the month turns to it; what was typed for the day left is kept first.
    private void Choose(DateOnly day)
    {
        if (day == _day && _month == Locale.MonthStart(day)) return;
        SaveNote();
        CommitTodo();
        DropEditor();
        _day = day;
        _month = Locale.MonthStart(day);
        // A day picked for a to-do that is being written stays that to-do's.
        if (_todoInput is not { } input || input.Text.Trim().Length == 0) _addDayPicked = false;
        _eventOffset = _todoOffset = 0; _blockMinute = null;
        Show();
    }

    private void SetView(AgendaView view)
    {
        if (view == _view) return;
        SaveNote();
        CommitTodo();
        DropEditor();
        _view = view;
        _eventOffset = _todoOffset = 0; _blockMinute = null;
        var settings = _deck.PanelSettings;
        if (settings.AgendaView != view) { settings.AgendaView = view; _deck.AgendaSettingsEdited(); }
        Show();
    }

    private void SetBlocks(bool blocks)
    {
        if (blocks == _blocks) return;
        _blocks = blocks;
        _blockMinute = null;
        var settings = _deck.PanelSettings;
        if (settings.AgendaBlocks != blocks) { settings.AgendaBlocks = blocks; _deck.AgendaSettingsEdited(); }
        Show();
    }

    // "查看" from a notice: the day, switched to the view, with the item marked "刚加入" for a while.
    public void Reveal(AgendaReveal reveal)
    {
        if (!_started) { _started = true; _blocks = _deck.PanelSettings.AgendaBlocks; }
        SaveNote(); CommitTodo(); DropEditor();
        _day = reveal.Day; _month = Locale.MonthStart(reveal.Day);
        _addDayPicked = false;
        _view = reveal.View;
        var settings = _deck.PanelSettings;
        if (settings.AgendaView != reveal.View) { settings.AgendaView = reveal.View; _deck.AgendaSettingsEdited(); }
        _eventOffset = _todoOffset = 0; _blockMinute = null;
        _marked = reveal.ItemId; _markedDay = reveal.Day;
        _markTimer.Stop();
        if (_marked is not null) _markTimer.Start();
        _revealPending = _marked is not null;
        Show(force: true);
    }
    private bool _revealPending;

    // Brings the marked row into view once it is laid out.
    private void RevealMarked(FrameworkElement row)
    {
        if (!_revealPending) return;
        _revealPending = false;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { if (row.IsLoaded) row.BringIntoView(); });
    }

    // ---- The month and the week ----

    // Changing the day's view, editing a row, or ticking to the next minute leaves the calendar cells in place.
    // Picking another day within the same month (or same week in narrow layout) updates only the old and new selected cells.
    // A new layout, theme or language builds a new frame, which clears _calendarDrawn.
    private void ShowCalendar()
    {
        var first = Locale.WeekStart;
        var today = Today;
        var key = (Book.Revision, Month: _month, Day: _day, Today: today, Locale: Locale.Generation, Cell: _cell);
        if (_calendarDrawn == key) return;
        if (_calendarDrawn is { } prev && prev.Revision == key.Revision && prev.Month == key.Month && prev.Today == key.Today && prev.Locale == key.Locale
            && _calendarCells.Count > 0
            && (_layout == AgendaLayout.Wide || AgendaCalendar.WeekStart(prev.Day, first) == AgendaCalendar.WeekStart(_day, first)))
        {
            if (_layout == AgendaLayout.Wide && prev.Cell != key.Cell)
            {
                // All 42 dates and their marks stay the same as the grip changes the row height.
                foreach (var row in _monthGrid.RowDefinitions) row.Height = new GridLength(_cell);
                foreach (var cell in _calendarCells.Values) cell.Resize(_cell);
            }
            if (prev.Day != _day)
            {
                if (_calendarCells.TryGetValue(prev.Day, out var oldCell)) oldCell.Select(false);
                if (_calendarCells.TryGetValue(_day, out var newCell)) newCell.Select(true);
            }
            _calendarDrawn = key;
            return;
        }
        if (_layout == AgendaLayout.Wide) ShowMonth(first);
        else ShowWeek(first);
        _calendarDrawn = key;
    }

    private void ShowMonth(DayOfWeek weekStart)
    {
        _calendarCells.Clear();
        _monthGrid.Children.Clear(); _monthGrid.RowDefinitions.Clear(); _monthGrid.ColumnDefinitions.Clear();
        for (int i = 0; i < 7; i++) _monthGrid.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < 6; i++) _monthGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(_cell) });
        if (_weekdays is not null)
        {
            var weekKey = (weekStart, Loc.Language, Look.Generation);
            if (_weekdaysDrawn != weekKey) { FillWeekdays(_weekdays, weekStart); _weekdaysDrawn = weekKey; }
        }
        var first = AgendaCalendar.FirstShown(_month, weekStart);
        // Always six weeks, the month's days padded with the days before and after it, so every month fills the column alike.
        var marks = Book.Marks(first, 42);
        var end = Locale.AddMonths(_month, 1);
        for (int i = 0; i < 42; i++)
        {
            var cell = DayCell(marks[i], marks[i].Day >= _month && marks[i].Day < end, i == 0, _cell, week: false);
            Grid.SetRow(cell, i / 7); Grid.SetColumn(cell, i % 7);
            _monthGrid.Children.Add(cell);
        }
    }

    private void ShowWeek(DayOfWeek weekStart)
    {
        _calendarCells.Clear();
        _week.Children.Clear(); _week.ColumnDefinitions.Clear();
        var start = AgendaCalendar.WeekStart(_day, weekStart);
        var marks = Book.Marks(start, 7);
        for (int i = 0; i < 7; i++)
        {
            _week.ColumnDefinitions.Add(new ColumnDefinition());
            var cell = DayCell(marks[i], true, i == 0, _weekHeight, week: true);
            Grid.SetColumn(cell, i);
            _week.Children.Add(cell);
        }
    }

    // A day of the month or the week: its date (today's in the accent, bold), the marks under it, then its festival or its day in another
    // calendar (AgendaLocale.Under), the line of a longer event along its foot, and the chosen day's fill. At the top right "休" on a day
    // off a notice gives and "班" on one worked instead. week: the narrow form's cell, with the weekday's name over the date. first:
    // the first day shown.
    private FrameworkElement DayCell(AgendaDayMark mark, bool inMonth, bool first, double height, bool week)
    {
        var day = mark.Day;
        bool chosen = day == _day, today = day == Today;
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
        if (week)
        {
            var name = AgendaDraw.Words(Weekday(day.DayOfWeek), 10.5, 14, Look.Tertiary);
            name.TextAlignment = TextAlignment.Center;
            stack.Children.Add(name);
            stack.Margin = new Thickness(0, 3 - DayInset.Top, 0, 0);
        }
        var figure = AgendaDraw.Words(Locale.Date(day).Day.ToString(CultureInfo.InvariantCulture), 12.5, 17, today ? Look.Accent : inMonth ? Look.Primary : Look.Tertiary, today ? FontWeights.Bold : null);
        figure.TextAlignment = TextAlignment.Center;
        stack.Children.Add(figure);
        var marks = new StackPanel { Orientation = Orientation.Horizontal, Height = 5, Margin = new Thickness(0, 2, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
        void Add(FrameworkElement shape) { if (marks.Children.Count > 0) shape.Margin = new Thickness(3, 0, 0, 0); marks.Children.Add(shape); }
        if (mark.DayEvents) Add(new Ellipse { Width = 5, Height = 5, Fill = UI.Brush(Look.Accent) });
        if (mark.OpenTodos) Add(new Ellipse { Width = 5, Height = 5, Stroke = UI.Brush(AgendaDraw.Tint(Look.Primary, .8)), StrokeThickness = 1.2 });
        if (mark.Note) Add(new Border { Width = 6, Height = 1.5, CornerRadius = new CornerRadius(1), Background = UI.Brush(AgendaDraw.Tint(Look.Primary, .7)), VerticalAlignment = VerticalAlignment.Center });
        stack.Children.Add(marks);
        var cell = new Grid();
        cell.Children.Add(stack);
        TextBlock? under = null;
        var below = Locale.Under(day, first);
        double underSize = Loc.IsEnglish ? 9 : 10;
        if (below is { } text)
        {
            under = AgendaDraw.Words(text.Text, underSize, 12, !inMonth ? Look.Tertiary : text.Kind switch { AgendaUnderKind.Festival => Look.Primary, AgendaUnderKind.Term => Look.Secondary, _ => Look.Tertiary });
            under.TextAlignment = TextAlignment.Center; under.TextTrimming = TextTrimming.None; under.Margin = new Thickness(0, 1, 0, 0);
            stack.Children.Add(under);
        }
        var off = Locale.Holidays?.Break(day);
        TextBlock? badge = null;
        if (off is not null)
        {
            badge = AgendaDraw.Words(off.Off ? "休" : "班", 9, 11, BreakColor(off.Off));
            badge.HorizontalAlignment = HorizontalAlignment.Right; badge.VerticalAlignment = VerticalAlignment.Top;
            if (week) badge.Margin = new Thickness(0, 16, 7, 0);
            badge.Opacity = inMonth ? 1 : .55;
            cell.Children.Add(badge);
        }
        string name2 = AgendaText.DayTitle(day, Today) + (today ? Loc.T("，今天", ", today") : "") + (Locale.Details(day) is { } details ? Loc.T("，", ", ") + details.Replace("\n", Loc.T("，", ", ")) : "");
        // The chosen day's fill and the hover's keep DayInset from the cell's edges, so two fills side by side or one under the other
        // never touch, and a week's wide cell keeps its fill to MaxDayFill.
        bool selected = chosen, isOver = false, isDown = false;
        var face = new SmoothBorder { CornerRadius = new CornerRadius(Look.Corner(8)), Padding = new Thickness(0), Child = cell, Background = selected ? UI.Brush(Look.FillSelected) : Brushes.Transparent };
        void Paint() => face.Background = isDown ? UI.Brush(Look.Hex("pressed")) : selected ? UI.Brush(Look.FillSelected) : isOver ? UI.Brush(Look.Hex("hover")) : Brushes.Transparent;
        var button = AgendaDraw.Bare(face, name2, () => Choose(day), (over, down) => { isOver = over; isDown = down; Paint(); });
        // The cell cuts a festival's name to three characters or so; the whole of it is in the tooltip.
        if (Locale.Festivals(day) is not null) button.ToolTip = Locale.Details(day);
        button.IsEnabledChanged += (_, _) => button.Opacity = button.IsEnabled ? 1 : .4;
        button.Margin = DayInset;
        if (week) button.MaxWidth = MaxDayFill;
        var slot = new Grid { Children = { button } };
        // A longer event's line, unbroken from one day to the next over the fills. With words under the dates it runs between the two, at the
        // height of the marks and with a gap where the day has some; without them it runs along the cells' feet.
        Grid? line = null;
        var gapInLine = new ColumnDefinition { Width = new GridLength(0) };
        if (mark.InSpan)
        {
            line = new Grid { Height = 2, IsHitTestVisible = false };
            line.ColumnDefinitions.Add(new ColumnDefinition()); line.ColumnDefinitions.Add(gapInLine); line.ColumnDefinitions.Add(new ColumnDefinition());
            var before = new Border { Background = UI.Brush(Look.Accent), Margin = new Thickness(mark.SpanStart ? 9 : 0, 0, 0, 0), CornerRadius = new CornerRadius(mark.SpanStart ? 1 : 0, 0, 0, mark.SpanStart ? 1 : 0) };
            var after = new Border { Background = UI.Brush(Look.Accent), Margin = new Thickness(0, 0, mark.SpanEnd ? 9 : 0, 0), CornerRadius = new CornerRadius(0, mark.SpanEnd ? 1 : 0, mark.SpanEnd ? 1 : 0, 0) };
            Grid.SetColumn(after, 2); line.Children.Add(before); line.Children.Add(after);
            slot.Children.Add(line);
        }
        void PlaceLine(bool room, double marksTop)
        {
            if (line is null) return;
            line.VerticalAlignment = room ? VerticalAlignment.Top : VerticalAlignment.Bottom;
            line.Margin = new Thickness(0, room ? marksTop + 1.5 : 0, 0, 0);
            double taken = room && marks.Children.Count > 0 ? marks.Children.Cast<FrameworkElement>().Sum(shape => shape.Width + shape.Margin.Left) + 6 : 0;
            gapInLine.Width = new GridLength(taken);
            // On the day it begins or ends the marks stand at its end: no stub is left on their far side.
            line.Children[0].Visibility = mark.SpanStart && taken > 0 ? Visibility.Hidden : Visibility.Visible;
            line.Children[1].Visibility = mark.SpanEnd && taken > 0 ? Visibility.Hidden : Visibility.Visible;
        }
        void Resize(double rowHeight)
        {
            slot.Height = rowHeight;
            face.Height = cell.Height = rowHeight - DayInset.Top - DayInset.Bottom;
            bool room = Locale.HasUnder && rowHeight >= (week ? AgendaCalendar.UnderWeekHeight : AgendaCalendar.MinUnderCell);
            // With a line under them, the date, the marks and that line are centred in the fill together, every cell of the month alike; in a
            // low cell the two gaps between them give way first.
            double inside = rowHeight - DayInset.Top - DayInset.Bottom, spare = Math.Max(0, inside - UnderStack), gap = spare >= 3 ? 1 : 0;
            if (under is not null) { under.Visibility = room ? Visibility.Visible : Visibility.Collapsed; if (!week) under.Margin = new Thickness(0, gap, 0, 0); }
            // A week's cell: the weekday (14) from 3 down, the date (17) and 2.
            if (week) { PlaceLine(room, 3 + 14 + 17 + 2); return; }
            figure.LineHeight = room ? 16 : 17;
            marks.Margin = new Thickness(0, room ? 1 + gap : 2, 0, 0);
            double top = room ? Math.Floor((spare - 2 * gap) / 2) : 6 - DayInset.Top + Math.Floor((rowHeight - AgendaCalendar.CellHeight) / 2);
            stack.Margin = new Thickness(0, top, 0, 0);
            PlaceLine(room, DayInset.Top + top + 16 + 1 + gap);
            // A little over the date's figures, which reach almost to it.
            if (badge is not null) badge.Margin = new Thickness(0, Math.Max(0, top - 1), 1.5, 0);
        }
        void Fit(double fill)
        {
            if (under is not null) under.Text = Fitted(below!.Value.Text, underSize, fill - 7);
            // In a month too narrow for the two side by side the date stands alone; the title names the break.
            if (badge is not null) badge.Visibility = fill >= MinBadgeFill ? Visibility.Visible : Visibility.Collapsed;
        }
        Resize(height);
        Fit(_fill);
        _calendarCells[day] = new CalendarCell(on => { selected = on; Paint(); }, Resize, Fit);
        return slot;
    }
    private static readonly Thickness DayInset = new(3, 1, 3, 1);
    // UnderStack: the date (16), its marks (1 + 5) and the line under them (12), without the gaps a higher cell has. MinBadgeFill: two digits and "休" beside them.
    private const double MaxDayFill = 64, UnderStack = 34, MinBadgeFill = 34;

    // Blue for a day off, orange for one worked; darker on a light panel, and plain text in high contrast.
    private string BreakColor(bool off) => SystemParameters.HighContrast ? Look.Primary : LightPanel ? off ? "#2F6BD6" : "#B8571B" : off ? "#6FA0F2" : "#E8986A";

    // Dark letters mean a light panel.
    private bool LightPanel => ((SolidColorBrush)UI.Brush(Look.Primary)).Color is var ink && ink.R + ink.G + ink.B < 384;

    // text cut to a width with an ellipsis: "退伍军人节" is "退伍…" in a month's cell. Cut here and not by TextTrimming, which leaves the
    // rest of a cut line off the middle. The month asks for the same few words again and again, so they are kept for the theme's font.
    private readonly Dictionary<(string Text, double Size, double Width), string> _fitted = [];
    private string Fitted(string text, double size, double width)
    {
        if (_fitted.TryGetValue((text, size, width), out var kept)) return kept;
        string shown = text;
        // A name that fits whole may come a little nearer the fill's edges than a cut one.
        if (AgendaDraw.Width(text, size) > width + 3)
        {
            int[] starts = StringInfo.ParseCombiningCharacters(text);
            int count = starts.Length - 1;
            do shown = text[..starts[count]].TrimEnd() + "…"; while (AgendaDraw.Width(shown, size) > width && --count > 0);
        }
        return _fitted[(text, size, width)] = shown;
    }

    // ---- The line about the file ----

    private void ShowStatus()
    {
        string? said = Center.ReadState switch
        {
            AgendaReadState.Unavailable => Loc.T("暂时无法读取计划文件，稍后会重试", "The planner file cannot be read now; trying again shortly"),
            AgendaReadState.Denied => Loc.T("没有读取计划文件的权限", "No permission to read the planner file"),
            _ => Center.SaveFailed ? Loc.T("计划未能保存，稍后会重试", "The planner could not be saved; trying again shortly") : null
        };
        if (said is null) { _status.Visibility = Visibility.Collapsed; _status.Child = null; return; }
        var line = AgendaDraw.Words(said, 11.5, 16, Look.Hex("danger"));
        line.ToolTip = Center.FolderPath;
        _status.Child = line;
        _status.Visibility = Visibility.Visible;
    }
}
