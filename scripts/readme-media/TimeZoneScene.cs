using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;
using BrimDeck.Core.Notices;

namespace ReadmeMedia;

// "时区" on the general settings page: following Windows and with a long name chosen, its list open, searched, and with nothing
// found, in both themes. Then the planner's centre through a change of zone with an edit not written yet, one that cannot be
// written, reminders and an open editor: what each event says before and after, and what the files hold. For checking, not for the README; runs only when named (time-zone).
internal sealed partial class Renderer
{
    private const string LongZone = "Central Europe Standard Time";

    private async Task TimeZoneScene()
    {
        _settings.Animations = false;
        string tail = Loc.IsEnglish ? "-en" : "";
        await TimeZoneShot("zone-follow" + tail, SettingsTheme.Light, "", null);
        await TimeZoneShot("zone-long" + tail, SettingsTheme.Dark, LongZone, null);
        await TimeZoneShot("zone-open" + tail, SettingsTheme.Light, "", "");
        await TimeZoneShot("zone-open-long" + tail, SettingsTheme.Dark, LongZone, "");
        await TimeZoneShot("zone-search" + tail, SettingsTheme.Light, "Tokyo Standard Time", Loc.T("纽约", "new york"));
        await TimeZoneShot("zone-offset" + tail, SettingsTheme.Dark, "", "+9");
        await TimeZoneShot("zone-none" + tail, SettingsTheme.Light, "", "zzz");
        _settings.TimeZone = "";
        await PlannerThroughZones();
        await RemindersThroughZones();
    }

    private async Task TimeZoneShot(string name, SettingsTheme theme, string zone, string? search)
    {
        const double scale = 1.5, width = 960, height = 1100;
        _settings.Theme = theme; _settings.TimeZone = zone;
        var window = new SettingsWindow(app);
        window.ShowPage(0);
        var root = window.RootVisual;
        var resources = window.Resources; window.Content = null; root.Resources = resources;
        TextOptions.SetTextFormattingMode(root, TextFormattingMode.Ideal);
        void Lay() { root.Measure(new Size(width, height)); root.Arrange(new Rect(0, 0, width, height)); root.UpdateLayout(); }
        Lay(); await Settle(); Lay();
        if (search is not null)
        {
            var select = (Button)FindNamed(root, "DropDownButton")!;
            var list = TimeZoneList.Read(Loc.Culture);
            var open = (Action)typeof(SettingsWindow).GetMethod("TimeZoneMenu", Program.Any)!.Invoke(window, [select, list, Loc.T("跟随 Windows", "Follow Windows"), (Action)(() => { })])!;
            open(); Lay(); await Settle();
            var surface = ((Canvas)Program.Field(window, "_sourceLayer")!).Children.OfType<Border>().Last();
            if (search.Length > 0) ((TextBox)FindNamed(surface, "LetterBox")!).Text = search;
            Lay(); await Settle(); Lay();
            Console.WriteLine($"  list {surface.ActualWidth:0.#} x {surface.ActualHeight:0.#}, right edge {surface.TranslatePoint(new Point(surface.ActualWidth, 0), root).X:0.#}, button's {select.TranslatePoint(new Point(select.ActualWidth, 0), root).X:0.#}");
        }
        var bitmap = new RenderTargetBitmap((int)(width * scale), (int)(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(root); bitmap.Freeze();
        Write(bitmap, Path.Combine(output, name + ".png"));
        Console.WriteLine(name);
        try { window.Close(); } catch (ArgumentOutOfRangeException) { }
    }

    private static async Task PlannerThroughZones()
    {
        var folder = Path.Combine(Path.GetTempPath(), "BrimDeck.TimeZoneScene." + Guid.NewGuid().ToString("N"));
        var work = Path.Combine(folder, "agenda", "work");
        Directory.CreateDirectory(work);
        File.WriteAllText(Path.Combine(work, "utc.ics"), "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:x\r\nBEGIN:VEVENT\r\nUID:utc\r\nSUMMARY:utc\r\nDTSTART:20261224T000000Z\r\nDURATION:PT1H\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n");
        DeckTime.Use("China Standard Time");
        var center = Activator.CreateInstance(Type.GetType("BrimDeck.AgendaCenter, BrimDeck")!, Program.Any, null, [folder, Dispatcher.CurrentDispatcher], null)!;
        for (int i = 0; i < 200 && Program.GetProperty(center, "ReadState") is null; i++) await Task.Delay(20);
        var book = (AgendaBook)Program.GetProperty(center, "Book")!;
        var own = book.AddEvent("own", new DateTime(2026, 12, 24, 8, 0, 0), null, false, new DateTime(2026, 12, 23, 9, 0, 0))!;
        string Says() => $"own {book.FindEvent(own.Id)!.Start:MM-dd HH:mm}, utc \"{book.FindEvent("utc")!.Title}\" {book.FindEvent("utc")!.Start:MM-dd HH:mm}";
        string Holds() => File.ReadLines(Path.Combine(work, "utc.ics")).First(line => line.StartsWith("DTSTART"));
        Console.WriteLine("planner in China: " + Says());
        // Changed and not written yet as the zone changes.
        var utc = book.FindEvent("utc")!;
        book.UpdateEvent("utc", "renamed", utc.Start, utc.End, false, null);
        DeckTime.Use("Tokyo Standard Time");
        Program.Call(center, "ZoneChanged", []);
        await Task.Delay(700);
        Console.WriteLine("planner in Tokyo: " + Says() + "; file " + Holds());
        // Two changes at once: the last one counts.
        DeckTime.Use("Hawaiian Standard Time"); Program.Call(center, "ZoneChanged", []);
        DeckTime.Use("China Standard Time"); Program.Call(center, "ZoneChanged", []);
        await Task.Delay(1000);
        Console.WriteLine("planner in China again: " + Says() + "; file " + Holds());
        ((IDisposable)center).Dispose();
        DeckTime.Use("");
        Directory.Delete(folder, true);
    }

    // The clock stands at a moment set here. "moved" is kept as a moment in UTC, "own" as BrimDeck keeps its own.
    private async Task RemindersThroughZones()
    {
        const string China = "China Standard Time", Tokyo = "Tokyo Standard Time", Hawaii = "Hawaiian Standard Time";
        var folder = Path.Combine(Path.GetTempPath(), "BrimDeck.TimeZoneScene." + Guid.NewGuid().ToString("N"));
        var events = Path.Combine(folder, "agenda", "events");
        Directory.CreateDirectory(events);
        string file = Path.Combine(events, "moved.ics");
        File.WriteAllText(file, "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:x\r\nBEGIN:VEVENT\r\nUID:moved\r\nSUMMARY:moved\r\nDTSTART:20261224T010000Z\r\nDURATION:PT4H\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n");
        _settings.NoticesPage = _settings.AgendaPage = true; _settings.NoticeSoundVolume = 0; _settings.Animations = false;
        DeckTime.Use(China);
        var center = Activator.CreateInstance(Type.GetType("BrimDeck.AgendaCenter, BrimDeck")!, Program.Any, null, [folder, Dispatcher.CurrentDispatcher], null)!;
        var moment = new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero);
        Program.SetProperty(center, "Clock", (Func<DateTime>)(() => TimeZoneInfo.ConvertTime(moment, (TimeZoneInfo)Program.Field(center, "_zone")!).DateTime));
        Program.SetProperty(app, "Agenda", center);
        for (int i = 0; i < 200 && Program.GetProperty(center, "ReadState") is null; i++) await Task.Delay(20);
        var book = (AgendaBook)Program.GetProperty(center, "Book")!;
        var notices = Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!;
        Program.SetProperty(app, "Notices", notices);
        Program.SetField(notices, "_enabled", true);
        var hub = (NoticeHub)Program.GetProperty(notices, "Hub")!;
        Program.SetProperty(center, "Notices", notices);
        AgendaEvent Moved() => book.FindEvent("moved")!;
        void Is(string what, bool good) => Console.WriteLine((good ? "ok: " : "WRONG: ") + what);
        async Task Zone(string id) { DeckTime.Use(id); Program.Call(center, "ZoneChanged", []); await Task.Delay(500); }
        string[] Given() => [.. hub.Notices.Where(AgendaReminders.Owns).Select(notice => notice.Title + " " + AgendaReminders.Parse(notice.InstanceKey)!.Value.Start.ToString("dd HH:mm"))];
        Notice Last() => hub.Notices.Where(AgendaReminders.Owns).MaxBy(notice => notice.CreatedAt)!;
        void Clear() { foreach (var notice in hub.Notices.ToList()) hub.Delete(notice.Id); }
        void Check() => Program.Call(center, "ScheduleReminders", []);

        // An open editor of the planner page and its deck follow the centre.
        Program.SetProperty(_deck, "AgendaClock", null);
        SelectPage(DeckPage.Agenda); _deck.SetExpanded(true, true); await Settle();
        var rezoned = center.GetType().GetEvent("Rezoned")!;
        rezoned.AddEventHandler(center, (Action<IReadOnlyDictionary<string, TimeSpan>>)(moved => Program.Call(_deck, "AgendaRezoned", [typeof(IReadOnlyDictionary<string, TimeSpan>)], moved)));
        book.UpdateEvent("moved", "moved", Moved().Start, Moved().End, false, null, AgendaRepeat.None, 0);
        var page = Program.Field(_deck, "_agenda")!;
        Program.Call(page, "OpenEvent", [typeof(AgendaEvent), typeof(FrameworkElement)], Moved(), page);
        var editor = Program.Field(page, "_editor")!;
        ((TextBox)Program.Field(editor, "_title")!).Text = "typed";
        await Zone(Hawaii);
        var fields = ((string Title, string? Body, DateTime Start, DateTime End, bool AllDay, AgendaRepeat Repeat, int? Remind)?)Program.GetProperty(editor, "Event");
        Is($"open editor {fields?.Start:dd HH:mm} to {fields?.End:dd HH:mm}, day {Program.Field(page, "_editorTime")}", fields is { Title: "typed" } typed && typed.Start == Moved().Start && typed.End == Moved().End
            && Moved().Start == new DateTime(2026, 12, 23, 15, 0, 0) && (DateOnly)Program.Field(page, "_editorTime")! == new DateOnly(2026, 12, 23));
        Program.Call(page, "SubmitEditor", [editor.GetType()], editor);
        await Zone(China);
        Is($"saved from it: {Moved().Title} {Moved().Start:dd HH:mm}", Moved().Title == "typed" && Moved().Start == new DateTime(2026, 12, 24, 9, 0, 0));

        // Due while nothing was checked, and the zone moved west before the check.
        moment = moment.AddMinutes(65);
        await Zone(Hawaii);
        Is("due before a change to the west: " + string.Join(", ", Given()), Given() is ["typed 23 15:00"]);
        // Its notice, given in Hawaii, used in China.
        await Zone(China);
        Is("not given twice: " + string.Join(", ", Given()), Given().Length == 1);
        var reveal = Program.Call(center, "RevealFor", [typeof(Notice), typeof(object)], Last(), null);
        Is("shown on " + Program.GetProperty(reveal!, "Day"), (DateOnly)Program.GetProperty(reveal!, "Day")! == new DateOnly(2026, 12, 24));
        Is("put off", (bool)Program.Call(center, "Snooze", [typeof(Notice), typeof(TimeSpan), typeof(bool)], Last(), TimeSpan.FromMinutes(5), false)!);
        await Zone(Tokyo);
        moment = moment.AddMinutes(4); Check(); int early = Given().Length;
        moment = moment.AddMinutes(1); Check();
        Is("given again after 5 minutes: " + string.Join(", ", Given()), early == 0 && Given() is ["typed 24 10:00"]);
        Clear();

        // 10:10 in Tokyo is 09:10 in China: "own" at 09:40 there, jumped over on the way to Tokyo (10:10).
        await Zone(China);
        book.AddEvent("own", new DateTime(2026, 12, 24, 9, 40, 0), null, false, new DateTime(2026, 12, 24, 9, 0, 0), remind: 0);
        await Zone(Tokyo);
        Is("jumped over to the east: " + string.Join(", ", Given()), Given() is ["own 24 09:40"]);
        Clear();
        // Put off to its start, 12:00 wherever the clock is.
        book.AddEvent("noon", new DateTime(2026, 12, 24, 12, 0, 0), null, false, new DateTime(2026, 12, 24, 9, 0, 0), remind: 105);
        moment = moment.AddMinutes(5); Check();
        Is("before noon: " + string.Join(", ", Given()), Given() is ["noon 24 12:00"]);
        Is("put off to the start", (bool)Program.Call(center, "Snooze", [typeof(Notice), typeof(TimeSpan), typeof(bool)], Last(), TimeSpan.Zero, true)!);
        await Zone(China);
        moment = new DateTimeOffset(2026, 12, 24, 3, 30, 0, TimeSpan.Zero); Check(); Clear(); // 11:30 in China, 12:30 in Tokyo.
        early = ((System.Collections.ICollection)Program.Field(center, "_snoozed")!).Count;
        moment = new DateTimeOffset(2026, 12, 24, 4, 0, 0, TimeSpan.Zero); Check();
        Is("at noon in China: " + string.Join(", ", Given()), early == 1 && Given() is ["noon 24 12:00"]);

        // A file that cannot be written: the planner waits in the zone it was in.
        File.SetAttributes(file, FileAttributes.ReadOnly);
        book.UpdateEvent("moved", "kept", Moved().Start, Moved().End, false, null);
        await Zone(Tokyo);
        Is($"not written, zone {((TimeZoneInfo)Program.Field(center, "_zone")!).Id}: {Moved().Title} {Moved().Start:dd HH:mm}",
            Moved().Title == "kept" && Moved().Start == new DateTime(2026, 12, 24, 9, 0, 0) && ((TimeZoneInfo)Program.Field(center, "_zone")!).Id == China && ((DispatcherTimer)Program.Field(center, "_rezone")!).IsEnabled);
        File.SetAttributes(file, FileAttributes.Normal);
        Program.Call(center, "ZoneChanged", []); await Task.Delay(500);
        Is($"written after: {Moved().Title} {Moved().Start:dd HH:mm}, {File.ReadLines(file).First(line => line.StartsWith("DTSTART"))}",
            Moved().Title == "kept" && Moved().Start == new DateTime(2026, 12, 24, 10, 0, 0) && File.ReadAllText(file) is var text && text.Contains("DTSTART:20261224T010000Z") && text.Contains("SUMMARY:kept"));
        ((IDisposable)center).Dispose();
        DeckTime.Use("");
        Directory.Delete(folder, true);
    }
}
