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

// Repeating by another calendar's months and days: the list of ways to repeat and the day picker with the calendar's dates, in each calendar,
// an event's editor and row that repeat so, the narrowest editor beside the month, and a start date changed and taken back. For checking, not for the README; runs only when named (agenda-repeat).
internal sealed partial class Renderer
{
    private async Task AgendaRepeatScene()
    {
        var folder = Path.Combine(Path.GetTempPath(), "BrimDeck.AgendaRepeatScene." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var center = Activator.CreateInstance(Type.GetType("BrimDeck.AgendaCenter, BrimDeck")!, Program.Any, null, [folder, Dispatcher.CurrentDispatcher], null)!;
        Program.SetProperty(app, "Agenda", center);
        for (int i = 0; i < 200 && Program.GetProperty(center, "ReadState") is null; i++) await Task.Delay(20);
        var book = (AgendaBook)Program.GetProperty(center, "Book")!;
        var now = new DateTime(2026, 12, 25, 15, 4, 0);
        Program.SetProperty(_deck, "AgendaClock", (Func<DateTime>)(() => now));
        _settings.Animations = false; _settings.AgendaPage = true; _settings.AgendaView = AgendaView.Events; _settings.AgendaBlocks = false;
        (_settings.AgendaWidth, _settings.AgendaHeight) = (760, 330);
        string english = Loc.IsEnglish ? "-en" : "";

        SelectPage(DeckPage.Agenda);
        void Use(string zone, string region) { DeckTime.Use(zone); AgendaLocale.Use(_settings, region); Refresh(); }
        Use("China Standard Time", "CN");
        var eve = new DateTime(2027, 2, 5);
        var dinner = book.AddEvent(Loc.T("年夜饭", "New Year's Eve dinner"), eve.AddHours(18), eve.AddHours(20), false, now, remind: 60,
            rule: AgendaRule.By(CalendarSystem.Chinese, AgendaFrequency.Yearly, DateOnly.FromDateTime(eve), lastDay: true))!;
        _deck.SetExpanded(true, true);
        var page = Program.Field(_deck, "_agenda")!;
        Program.Call(page, "Choose", [typeof(DateOnly)], new DateOnly(2030, 2, 2)); await Settle(); await Save("agenda-repeat-row" + english, 2);
        Program.Call(page, "OpenEvent", [typeof(AgendaEvent), typeof(FrameworkElement)], dinner, (FrameworkElement)Program.Field(page, "_footer")!);
        await Settle(); await Save("agenda-repeat-editor" + english, 2);
        _settings.AgendaWidth = 540; Refresh(); await Settle(); await Save("agenda-repeat-editor-narrow" + english, 2);
        _settings.AgendaWidth = 760; Refresh(); await Settle();
        RepeatKeptCheck();

        foreach (var (name, zone, region, day) in new[]
        {
            ("chinese", "China Standard Time", "CN", new DateOnly(2026, 12, 25)), ("eve", "China Standard Time", "CN", new DateOnly(2027, 2, 5)), ("korean", "Korea Standard Time", "KR", new DateOnly(2026, 12, 25)),
            ("persian", "Iran Standard Time", "IR", new DateOnly(2026, 12, 25)), ("islamic", "Arab Standard Time", "SA", new DateOnly(2026, 12, 25)), ("hebrew", "Israel Standard Time", "IL", new DateOnly(2026, 12, 25)),
            ("none", "Eastern Standard Time", "US", new DateOnly(2026, 12, 25))
        })
        {
            Use(zone, region);
            var look = Type.GetType("BrimDeck.PanelTheme, BrimDeck")!.GetProperty("Main", Program.Any)!.GetValue(null);
            var field = Activator.CreateInstance(Type.GetType("BrimDeck.AgendaRepeatField, BrimDeck")!, Program.Any, null, [look], null)!;
            Program.SetProperty(field, "First", day);
            Program.Call(field, "Set", [typeof(AgendaRepeat), typeof(AgendaRule)], AgendaRepeat.None, AgendaLocale.Current.RepeatCalendars.SelectMany(system => AgendaRule.Offered(system, day)).LastOrDefault());
            var list = Program.GetProperty(field, "Popup")!;
            var choices = Program.Call(field, "Choices", [])!;
            Program.Call(list, "Fill", [choices.GetType().GetInterface("IReadOnlyList`1")!], choices);
            PopupShot(list, "agenda-repeat-" + name + english);
            await DatePickerShot(day, "Days", "-" + name);
            if (name == "chinese") await DatePickerShot(day, "Choosing", "-" + name);
        }
        DeckTime.Use("");
        try { Directory.Delete(folder, true); } catch (IOException) { }
    }

    // Another start date chosen and taken back leaves the rule as it was: the last day of a month, one another application wrote its own way, and in
    // an editor made anew for another theme.
    private static void RepeatKeptCheck()
    {
        var look = Type.GetType("BrimDeck.PanelTheme, BrimDeck")!.GetProperty("Main", Program.Any)!.GetValue(null);
        object Field() => Activator.CreateInstance(Type.GetType("BrimDeck.AgendaRepeatField, BrimDeck")!, Program.Any, null, [look], null)!;
        static string? Rule(object field) => ((AgendaRule?)Program.GetProperty(field, "Rule"))?.Text;
        bool pass = true;
        foreach (var (day, rule) in new[]
        {
            (new DateOnly(2027, 2, 5), AgendaRule.By(CalendarSystem.Chinese, AgendaFrequency.Yearly, new DateOnly(2027, 2, 5), lastDay: true)!),
            (new DateOnly(2025, 7, 27), AgendaRule.Parse("FREQ=YEARLY;RSCALE=CHINESE;BYMONTHDAY=3;BYMONTH=6L")!.Value.Rule)
        })
        {
            var field = Field();
            Program.SetProperty(field, "First", day);
            Program.Call(field, "Set", [typeof(AgendaRepeat), typeof(AgendaRule)], AgendaRepeat.None, rule);
            Program.SetProperty(field, "First", day.AddDays(-1)); pass &= Rule(field) != rule.Text;
            var anew = Field();
            Program.Call(anew, "TakeFrom", [field.GetType()], field);
            foreach (var each in new[] { field, anew }) { Program.SetProperty(each, "First", day); pass &= Rule(each) == rule.Text; }
        }
        Console.WriteLine($"rule kept: {(pass ? "PASS" : "FAIL")}");
    }

    // A pop-up's frame drawn without opening it.
    private void PopupShot(object popup, string name)
    {
        var frame = (Border)Program.Field(popup, "_frame")!;
        ((Popup)Program.Field(popup, "_popup")!).Child = null;
        frame.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); frame.Arrange(new Rect(frame.DesiredSize)); frame.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)(frame.ActualWidth * 2), (int)(frame.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(frame); bitmap.Freeze();
        Write(bitmap, Path.Combine(output, name + ".png"));
    }
}
