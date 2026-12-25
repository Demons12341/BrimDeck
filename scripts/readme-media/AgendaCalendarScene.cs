using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;

namespace ReadmeMedia;

// The planner's month with festivals and the calendars: a break and a make-up workday, a long name, two festivals on one day, the narrow
// week, a cell too low for a third line, the narrowest month, everything off, the Persian and the Buddhist calendar with the day picker, and
// the light theme. For checking, not for the README; runs only when named (agenda-calendar).
internal sealed partial class Renderer
{
    private async Task AgendaCalendarScene()
    {
        const double scale = 2;
        var folder = Path.Combine(Path.GetTempPath(), "BrimDeck.AgendaCalendarScene." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var center = Activator.CreateInstance(Type.GetType("BrimDeck.AgendaCenter, BrimDeck")!, Program.Any, null, [folder, Dispatcher.CurrentDispatcher], null)!;
        Program.SetProperty(app, "Agenda", center);
        for (int i = 0; i < 200 && Program.GetProperty(center, "ReadState") is null; i++) await Task.Delay(20);
        var book = (AgendaBook)Program.GetProperty(center, "Book")!;
        var now = new DateTime(2026, 11, 9, 15, 4, 0);
        Program.SetProperty(_deck, "AgendaClock", (Func<DateTime>)(() => now));
        void Event(string title, string start, double hours) => book.AddEvent(title, DateTime.Parse(start), DateTime.Parse(start).AddHours(hours), false, now);
        Event(Loc.T("去外婆家拜年", "Family visit"), "2026-02-17 10:00", 2); Event(Loc.T("周会", "Weekly meeting"), "2026-11-11 10:00", 1);
        Event(Loc.T("出差", "Business trip"), "2026-11-17 09:00", 60); Event(Loc.T("家庭午餐", "Family lunch"), "2027-03-21 12:00", 3);
        _settings.Animations = false; _settings.NoticesPage = true; _settings.AgendaPage = true;
        _settings.AgendaView = AgendaView.Events; _settings.AgendaBlocks = false;

        object Page() => Program.Field(_deck, "_agenda")!;
        void Use(string region) { AgendaLocale.Use(_settings, region); Refresh(); }
        async Task Resize(double width, double height) { _settings.AgendaWidth = width; _settings.AgendaHeight = height; Refresh(); await Settle(); }
        async Task Shot(string day, string name)
        {
            Program.Call(Page(), "Choose", [typeof(DateOnly)], DateOnly.Parse(day));
            Program.Call(Page(), "Show", [typeof(bool)], true);
            await Settle(); await Save("agenda-calendar-" + name + (Loc.IsEnglish ? "-en" : ""), scale);
        }

        SelectPage(DeckPage.Agenda);
        DeckTime.Use("China Standard Time"); Use("CN");
        await Resize(760, 330);
        _deck.SetExpanded(true, true);
        await Shot("2026-02-17", "spring"); await Shot("2026-02-28", "workday");
        _settings.AgendaHolidayRegions = ["", "US"]; Use("CN");
        await Shot("2026-11-11", "long"); await Shot("2031-10-01", "two");
        // Events over several days: a line alone, beside a dot, a ring and a note's dash, from one week into the next and under a festival.
        Event(Loc.T("评审", "Review"), "2026-11-18 14:00", 1); Event(Loc.T("旅行", "Holiday trip"), "2026-11-26 08:00", 110);
        book.AddTodo(Loc.T("整理行李", "Pack"), new DateOnly(2026, 11, 28), now); book.SetNote(new DateOnly(2026, 11, 28), "a"); Event(Loc.T("聚餐", "Dinner"), "2026-11-28 18:00", 2);
        await Shot("2026-11-18", "span"); await Shot("2026-11-11", "span-other");
        await Resize(460, 300); await Shot("2026-11-18", "span-week"); await Resize(760, 330);
        // Marks on the days a line begins and ends on: two on the first, one on the last; then all three on both.
        foreach (int day in new[] { 17, 19 }) book.AddTodo(Loc.T("订酒店", "Book hotel"), new DateOnly(2026, 11, day), now);
        book.SetNote(new DateOnly(2026, 11, 17), "a");
        await Shot("2026-11-18", "span-ends");
        book.SetNote(new DateOnly(2026, 11, 19), "a"); Event(Loc.T("早会", "Stand-up"), "2026-11-17 08:00", 1); Event(Loc.T("晚餐", "Supper"), "2026-11-19 21:30", 1);
        await Shot("2026-11-18", "span-full"); await Resize(460, 300); await Shot("2026-11-18", "span-full-week"); await Resize(760, 330);
        // Four days in a row with all three.
        Event(Loc.T("培训", "Training"), "2026-11-19 09:00", 32); Event(Loc.T("复盘", "Retro"), "2026-11-20 18:00", 1);
        foreach (int day in new[] { 18, 20 }) { book.AddTodo(Loc.T("报销", "Expenses"), new DateOnly(2026, 11, day), now); book.SetNote(new DateOnly(2026, 11, day), "a"); }
        await Shot("2026-11-11", "span-four"); await Resize(460, 300); await Shot("2026-11-18", "span-four-week"); await Resize(760, 330);
        // Two longer events that share days, then three.
        Event(Loc.T("出差", "Business trip"), "2026-12-07 09:00", 56); Event(Loc.T("展会", "Trade fair"), "2026-12-08 10:00", 55);
        Event(Loc.T("培训", "Training"), "2026-12-15 09:00", 56); Event(Loc.T("值班", "On call"), "2026-12-16 10:00", 55); Event(Loc.T("巡检", "Inspection"), "2026-12-17 09:00", 32);
        book.AddTodo(Loc.T("报销", "Expenses"), new DateOnly(2026, 12, 8), now); book.SetNote(new DateOnly(2026, 12, 9), "a");
        await Shot("2026-12-08", "span-two"); await Resize(460, 300); await Shot("2026-12-08", "span-two-week"); await Resize(760, 330);
        await Resize(760, 380); await Shot("2026-02-17", "tall"); await Resize(760, 290); await Shot("2026-02-17", "low");
        await Resize(560, 330); await Shot("2026-02-17", "slim");
        await Resize(460, 300); await Shot("2026-02-17", "week"); await Shot("2026-11-11", "week-long");
        await Resize(460, 232); await Shot("2026-02-17", "week-low");
        await Resize(760, 330);
        _settings.AgendaHolidays = false; _settings.AgendaSecondCalendar = AgendaSecondCalendar.None; Use("CN"); await Shot("2026-02-17", "off");
        _settings.AgendaHolidays = true; _settings.AgendaSecondCalendar = AgendaSecondCalendar.Region; _settings.AgendaHolidayRegions = [""];
        DeckTime.Use("Eastern Standard Time"); Use("US"); await Shot("2026-11-26", "us");
        DeckTime.Use("Iran Standard Time"); Use("IR"); await Shot("2027-03-21", "persian");
        await Resize(460, 300); await Shot("2027-03-21", "persian-week"); await Resize(760, 330);
        DeckTime.Use("SE Asia Standard Time"); Use("TH"); await Shot("2026-11-11", "buddhist");
        DeckTime.Use("Arab Standard Time"); Use("SA"); await Shot("2026-11-11", "islamic");
        DeckTime.Use("Israel Standard Time"); Use("IL"); await Shot("2026-11-11", "hebrew");
        DeckTime.Use("Korea Standard Time"); Use("KR"); await Shot("2027-02-07", "korean");
        DeckTime.Use("Iran Standard Time"); Use("IR"); await DatePickerShot(new DateOnly(2027, 3, 21));
        await DatePickerShot(new DateOnly(2027, 3, 21), "Choosing"); await DatePickerShot(new DateOnly(2027, 3, 21), "Months");
        DeckTime.Use("China Standard Time"); _settings.AgendaHolidayRegions = ["", "US"]; Use("CN");
        _settings.PanelTheme = PanelThemes.Light; Type.GetType("BrimDeck.PanelTheme, BrimDeck")!.GetMethod("Use", [typeof(DeckSettings), typeof(bool), typeof(bool)])!.Invoke(null, [_settings, false, false]); Refresh();
        await Shot("2026-02-17", "light");
        await DatePickerShot(new DateOnly(2027, 2, 1), "Months", "-light"); await DatePickerShot(new DateOnly(2027, 2, 1), "Choosing", "-light");
        // Gone to by the month's title: the wide month turns and keeps its day, the narrow week goes to the month's first day.
        Program.Call(Page(), "GoToMonth", [typeof(DateOnly)], new DateOnly(2044, 1, 1)); await Settle(); await Save("agenda-calendar-goto" + (Loc.IsEnglish ? "-en" : ""), scale);
        await YearClickCheck(Page());
        await KeptCheck(Page(), Use);
        await Resize(460, 300); Program.Call(Page(), "GoToMonth", [typeof(DateOnly)], new DateOnly(2027, 2, 1)); await Settle(); await Save("agenda-calendar-goto-week" + (Loc.IsEnglish ? "-en" : ""), scale); await Resize(760, 330);
        await SettingsPage("agenda-calendar-settings" + (Loc.IsEnglish ? "-en" : ""), 23, height: 1100, theme: SettingsTheme.Light);
        await RegionMenuShot("menu", ""); await RegionMenuShot("menu-search", Loc.T("韩", "united"));
        DeckTime.Use("");
        try { Directory.Delete(folder, true); } catch (IOException) { }
    }

    // "添加" beside the countries, opened, with words searched for.
    private async Task RegionMenuShot(string name, string search)
    {
        const double width = 960, height = 1100, scale = 1.5;
        _settings.Theme = SettingsTheme.Dark;
        var window = new BrimDeck.SettingsWindow(app);
        window.ShowPage(23);
        var root = window.RootVisual;
        var resources = window.Resources; window.Content = null; root.Resources = resources;
        TextOptions.SetTextFormattingMode(root, TextFormattingMode.Ideal);
        void Lay() { root.Measure(new Size(width, height)); root.Arrange(new Rect(0, 0, width, height)); root.UpdateLayout(); }
        Lay(); await Settle(); Lay();
        Button? Find(DependencyObject at)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
            {
                var child = VisualTreeHelper.GetChild(at, i);
                if (child is Button button && System.Windows.Automation.AutomationProperties.GetAutomationId(button) == "holiday-region-add") return button;
                if (Find(child) is { } found) return found;
            }
            return null;
        }
        Find(root)!.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Lay(); await Settle();
        var surface = ((Canvas)Program.Field(window, "_sourceLayer")!).Children.OfType<Border>().Last();
        if (search.Length > 0) ((TextBox)FindNamed(surface, "LetterBox")!).Text = search;
        Lay(); await Settle(); Lay();
        var bitmap = new RenderTargetBitmap((int)(width * scale), (int)(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(root); bitmap.Freeze();
        Write(bitmap, Path.Combine(output, "agenda-calendar-" + name + (Loc.IsEnglish ? "-en" : "") + ".png"));
        try { window.Close(); } catch (ArgumentOutOfRangeException) { }
    }

    // A click on a year in the month title's pop-up goes to that year's same month and leaves the pop-up's lists in place; one on a month ends it.
    private static async Task YearClickCheck(object page)
    {
        var look = Type.GetType("BrimDeck.PanelTheme, BrimDeck")!.GetProperty("Main", Program.Any)!.GetValue(null);
        var picker = Activator.CreateInstance(Type.GetType("BrimDeck.AgendaDatePopup, BrimDeck")!, Program.Any, null, [look], null)!;
        Program.SetField(picker, "_month", new DateOnly(2044, 1, 1)); Program.SetField(picker, "_today", new DateOnly(2026, 11, 9)); Program.SetField(picker, "_monthOnly", true);
        Program.SetField(picker, "_picked", (Action<DateOnly?>)(day => Program.Call(page, "GoToMonth", [typeof(DateOnly)], day!.Value)));
        Program.Call(picker, "Build", []);
        var frame = (Border)Program.Field(picker, "_frame")!;
        var body = frame.Child;
        void Click(string name) => PickerButtons(frame).Single(button => System.Windows.Automation.AutomationProperties.GetName(button) == name).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        DateOnly Shown() => (DateOnly)Program.Field(page, "_month")!;
        Click("2042"); await Settle();
        bool year = Shown() == new DateOnly(2042, 1, 1) && ReferenceEquals(frame.Child, body);
        Click(CalendarSystems.MonthName(new(2042, 5, 1), CalendarSystem.Gregorian)); await Settle(); await Task.Delay(300);
        Console.WriteLine($"year click: {(year && Shown() == new DateOnly(2042, 5, 1) ? "PASS" : "FAIL")} {Shown()}");
    }

    // What another theme and other calendar settings leave as it was: an editor's fields, a time not finished among them; the month gone to
    // while its calendar stays; and the day picked for a to-do being written, in the narrow week.
    private async Task KeptCheck(object page, Action<string> use)
    {
        var types = new[] { typeof(AgendaEvent), typeof(FrameworkElement) };
        Program.Call(page, "OpenEvent", types, null, (FrameworkElement)Program.Field(page, "_footer")!); await Settle();
        object Editor() => Program.Field(page, "_editor")!;
        TextBox Part(string name) => (TextBox)Program.Field(Editor(), name)!;
        TextBox End() => (TextBox)Program.GetProperty(Program.GetProperty(Editor(), "EndTime")!, "Box")!;
        var old = Editor();
        Part("_title").Text = "Draft"; Part("_body").Text = "Words"; End().Text = "7:";
        var theme = _settings.PanelTheme;
        void Theme(string id) { _settings.PanelTheme = id; Type.GetType("BrimDeck.PanelTheme, BrimDeck")!.GetMethod("Use", [typeof(DeckSettings), typeof(bool), typeof(bool)])!.Invoke(null, [_settings, false, false]); Refresh(); }
        Theme(PanelThemes.Dark); await Settle();
        bool draft = !ReferenceEquals(old, Editor()) && Part("_title").Text == "Draft" && Part("_body").Text == "Words" && End().Text == "7:" && Part("_title").IsVisible;
        await Save("agenda-calendar-draft" + (Loc.IsEnglish ? "-en" : ""), 2);
        Program.Call(page, "DropEditor", []); Theme(theme);
        Program.Call(page, "GoToMonth", [typeof(DateOnly)], new DateOnly(2042, 5, 1));
        DateOnly Month() => (DateOnly)Program.Field(page, "_month")!;
        _settings.AgendaWeekStart = AgendaWeekStart.Sunday; use("CN"); await Settle();
        bool month = Month() == new DateOnly(2042, 5, 1);
        _settings.AgendaMainCalendar = AgendaMainCalendar.Persian; use("CN"); await Settle();
        month &= Month() == AgendaLocale.Current.MonthStart((DateOnly)Program.Field(page, "_day")!);
        _settings.AgendaWeekStart = AgendaWeekStart.Region; _settings.AgendaMainCalendar = AgendaMainCalendar.Region; use("CN");
        Program.Call(page, "SetView", [typeof(AgendaView)], AgendaView.Todos); await Settle();
        var box = (TextBox)Program.Field(page, "_todoInput")!;
        DateOnly? For() => (DateOnly?)Program.GetProperty(page, "AddDay");
        void Pick() { Program.SetField(page, "_addDay", new DateOnly(2030, 1, 2)); Program.SetField(page, "_addDayPicked", true); }
        Pick(); box.Text = "a"; Program.Call(page, "Choose", [typeof(DateOnly)], new DateOnly(2027, 2, 3)); bool day = For() == new DateOnly(2030, 1, 2);
        box.Text = ""; Program.Call(page, "Choose", [typeof(DateOnly)], new DateOnly(2027, 2, 4)); day &= For() == new DateOnly(2027, 2, 4);
        Program.Call(page, "SetView", [typeof(AgendaView)], AgendaView.Events); await Settle();
        Console.WriteLine($"kept: {(draft && month && day ? "PASS" : "FAIL")} draft {draft}, month {month}, to-do's day {day}");
    }

    private static IEnumerable<Button> PickerButtons(DependencyObject at)
        => LogicalTreeHelper.GetChildren(at).OfType<DependencyObject>().SelectMany(child => child is Button button ? [button] : PickerButtons(child));

    // The day picker's month, or its months or years, drawn without opening its pop-up: the days, the years and months in their place (Choosing), or those alone (Months).
    private async Task DatePickerShot(DateOnly day, string level = "Days", string suffix = "")
    {
        var look = Type.GetType("BrimDeck.PanelTheme, BrimDeck")!.GetProperty("Main", Program.Any)!.GetValue(null);
        var picker = Activator.CreateInstance(Type.GetType("BrimDeck.AgendaDatePopup, BrimDeck")!, Program.Any, null, [look], null)!;
        Program.SetField(picker, "_month", AgendaLocale.Current.MonthStart(day)); Program.SetField(picker, "_chosen", day); Program.SetField(picker, "_today", day.AddDays(3));
        Program.SetField(picker, "_choosingMonth", level == "Choosing"); Program.SetField(picker, "_monthOnly", level == "Months");
        Program.Call(picker, "Build", []);
        var frame = (Border)Program.Field(picker, "_frame")!;
        ((Popup)Program.Field(picker, "_popup")!).Child = null;
        frame.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); frame.Arrange(new Rect(frame.DesiredSize)); frame.UpdateLayout();
        await Settle();
        var bitmap = new RenderTargetBitmap((int)(frame.ActualWidth * 2), (int)(frame.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(frame);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(output, "agenda-calendar-picker" + (level == "Days" ? "" : "-" + level.ToLowerInvariant()) + suffix + (Loc.IsEnglish ? "-en" : "") + ".png")); encoder.Save(file);
    }
}
