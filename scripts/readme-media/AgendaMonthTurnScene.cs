using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;

namespace ReadmeMedia;

// The planner's month turned by the wheel and by the arrows: which month each comes to, that the wheel never goes on to the panel from
// there (and still does from the day's side), how one leaves before the next arrives, months turned faster than that,
// and no motion with animations off. Pictures of the frames of one turn are written as well. For checking; runs only when named (agenda-month).
internal sealed partial class Renderer
{
    private async Task AgendaMonthTurnScene()
    {
        var folder = Path.Combine(Path.GetTempPath(), "BrimDeck.AgendaMonthTurnScene." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var center = Activator.CreateInstance(Type.GetType("BrimDeck.AgendaCenter, BrimDeck")!, Program.Any, null, [folder, Dispatcher.CurrentDispatcher], null)!;
        Program.SetProperty(app, "Agenda", center);
        for (int i = 0; i < 200 && Program.GetProperty(center, "ReadState") is null; i++) await Task.Delay(20);
        var now = new DateTime(2026, 12, 25, 15, 4, 0);
        Program.SetProperty(_deck, "AgendaClock", (Func<DateTime>)(() => now));
        _settings.Animations = true; _settings.AgendaPage = true; _settings.MouseWheel = MouseWheelAction.None;
        _settings.AgendaView = AgendaView.Note; _settings.AgendaWidth = 760; _settings.AgendaHeight = 420;
        DeckTime.Use("China Standard Time"); AgendaLocale.Use(_settings, "CN");
        SelectPage(DeckPage.Agenda); Refresh();
        _deck.SetExpanded(true, true);
        // Long enough for the panel's own opening to be over.
        await Settle(); await Task.Delay(700); await Settle();

        var page = (Grid)Program.Field(_deck, "_agenda")!;
        bool failed = false;
        void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS: " : "FAIL: ") + what); failed |= !ok; }
        DateOnly Month() => (DateOnly)Program.Field(page, "_month")!;
        Grid Shown() => (Grid)Program.Field(page, "_monthGrid")!;
        Grid Place() => (Grid)Program.Field(page, "_monthPlace")!;
        Panel Column() => (Panel)page.Children[0];
        // Where a month is, from the left edge of the months' place.
        double X(Grid month) => month.RenderTransform.Value.OffsetX;
        // Whether the wheel's turn there was kept from the panel.
        bool Wheel(UIElement at, int delta)
        {
            var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta) { RoutedEvent = UIElement.MouseWheelEvent };
            at.RaiseEvent(wheel);
            return wheel.Handled;
        }
        bool AtRest() => !(bool)Program.Field(page, "_monthTurning")! && X(Shown()) == 0 && Shown().Opacity == 1 && Place().Children.Cast<Grid>().All(month => month == Shown() || Math.Abs(X(month)) == Place().ActualWidth) && Shown().Children.Count == 42;
        string State() => $"{Place().Children.Count} months, the shown one at {X(Shown()):0.##} with {Shown().Children.Count} days";
        // Until the turn is over: a busy computer draws its first frames late. A turn not over after three seconds never ends.
        async Task Over()
        {
            var watch = Stopwatch.StartNew();
            do await Task.Delay(50); while (!AtRest() && watch.ElapsedMilliseconds < 3000);
            await Settle();
        }

        void Hover(bool on) => Column().RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = on ? Mouse.MouseEnterEvent : Mouse.MouseLeaveEvent });
        async Task Ahead() { for (int i = 0; i < 60 && !(Place().Children.Count == 3 && Place().Children.Cast<Grid>().All(month => month.Children.Count == 42)); i++) await Task.Delay(30); await Task.Delay(150); await Settle(); }

        Check(Month() == new DateOnly(2026, 12, 1) && AtRest() && Place().Children.Count == 1, "the month starts at rest, alone");
        var before = (DateOnly)Program.Field(page, "_day")!;
        Check(Wheel(Shown(), -120) && Month() == new DateOnly(2027, 1, 1), "a notch down over a day goes to the next month");
        await Over(); Check(AtRest(), $"the month turned to is in place, alone ({State()})");
        Check(Wheel(Column(), 120) && Month() == new DateOnly(2026, 12, 1), "a notch up beside the days goes back");
        await Over(); Check(AtRest() && (DateOnly)Program.Field(page, "_day")! == before, $"the chosen day stays ({State()})");
        Check(!Wheel(page.Children[2], -120) && Month() == new DateOnly(2026, 12, 1), "the wheel over the day's side is left to the panel");
        Check(Wheel(Shown(), -30) && Wheel(Shown(), -30) && Month() == new DateOnly(2026, 12, 1) && Wheel(Shown(), -60) && Month() == new DateOnly(2027, 1, 1)
            && Wheel(Shown(), -90) && Wheel(Shown(), -90) && Month() == new DateOnly(2027, 1, 1), "a touchpad's swipe turns one month, and all of it is kept");
        await Over();

        var labels = Type.GetType("BrimDeck.BrowserLabel, BrimDeck")!;
        IEnumerable<DependencyObject> Within(DependencyObject at) { for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++) { var child = VisualTreeHelper.GetChild(at, i); yield return child; foreach (var deeper in Within(child)) yield return deeper; } }
        int Undrawn() => Within(Shown()).Count(part => part.GetType() == labels && part is TextBlock { IsVisible: true, Text.Length: > 0 } && !(bool)Program.Field(part, "_painted")!);
        // The words of the month shown that are drawn, but without the panel's surface known: in grayscale.
        int Gray() => Within(Shown()).Count(part => part.GetType() == labels && part is TextBlock { IsVisible: true, Text.Length: > 0 } && (bool)Program.Field(part, "_painted")! && Program.Field(part, "_ground") is null);

        // One turn by each way, frame by frame.
        async Task Turn(string name, Action turn, int direction, bool pictures)
        {
            UseScale(2); await Settle();
            var old = Shown();
            using var time = new AnimationTime(Dispatcher.CurrentDispatcher);
            turn();
            var fresh = Shown();
            // Where each is while it can be seen, and how much of it.
            var path = new List<(double OldX, double Old, double NewX, double New)>(); int gray = 0;
            for (int frame = 0; frame <= 24; frame++)
            {
                await time.At(frame / 60.0);
                bool leaving = old.Parent is not null && Math.Abs(X(old)) < 100;
                path.Add((leaving ? X(old) : -direction * 16, leaving ? old.Opacity : 0, X(fresh), fresh.Opacity));
                gray = Math.Max(gray, Gray());
                if (pictures && frame is 0 or 2 or 4 or 6 or 8 or 10 or 13 or 24) Write(Capture(2), Path.Combine(output, $"agenda-month-{name}-{frame:00}.png"));
            }
            // "休" and "班" reach into the dates' room and are drawn so at rest as well.
            Program.Call(page, "Show", [typeof(bool)], true); int resting = -1;
            for (int i = 0; i < 20 && resting != Gray(); i++) { resting = Gray(); await Settle(); }
            bool apart = path.All(p => Math.Min(p.Old, p.New) < .15), onward = path.Zip(path.Skip(1)).All(p => (p.Second.OldX - p.First.OldX) * direction <= 0 && (p.Second.NewX - p.First.NewX) * direction <= 0
                && p.Second.Old <= p.First.Old && p.Second.New >= p.First.New);
            Check(!ReferenceEquals(old, fresh) && apart && onward && gray <= resting && AtRest(),
                $"{name}: the old month is gone before the new one comes, {gray} words without their sharp drawing, {resting} at rest ({string.Join(" ", path.Where((_, i) => i % 2 == 0).Select(p => $"{p.OldX:0.#}/{p.Old:0.##}>{p.NewX:0.#}/{p.New:0.##}"))})");
        }
        Button Arrow(bool next)
        {
            var tools = (Panel)((Panel)Program.Field(page, "_monthHead")!).Children[1];
            return tools.Children.OfType<Button>().TakeLast(2).ElementAt(next ? 1 : 0);
        }
        void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Turn("wheel-next", () => Wheel(Shown(), -120), 1, true);
        await Turn("arrow-next", () => Click(Arrow(true)), 1, false);
        await Turn("arrow-previous", () => Click(Arrow(false)), -1, true);
        await Turn("today", () => Program.Call(page, "GoToday", []), -1, false);

        // Notches faster than a month comes in, then back the other way.
        double faintest = 1; int most = 0, turned = 0;
        void Frame(object? sender, EventArgs e)
        {
            // From the second notch on; the first begins as any turn does.
            if (turned > 1) faintest = Math.Min(faintest, Shown().Opacity);
            most = Math.Max(most, Place().Children.Cast<Grid>().Count(month => Math.Abs(X(month)) < 100 && month.Opacity > .02));
        }
        var from = Month();
        CompositionTarget.Rendering += Frame;
        for (int i = 0; i < 12; i++) { Wheel(Shown(), -120); turned++; await Task.Delay(45); }
        for (int i = 0; i < 5; i++) { Wheel(Shown(), 120); await Task.Delay(45); }
        CompositionTarget.Rendering -= Frame;
        await Over();
        Check(Month() == from.AddMonths(7) && AtRest() && faintest > .4 && most <= 2, $"seventeen quick notches: each counts, a month is always there (faintest {faintest:0.##}), at most {most} seen at once");

        // How long the interface thread is held up at a stretch during a turn, and whether the month that comes in is drawn from
        // its first frame: turned with nothing built ahead, with the pointer over the month a moment before, and notch after notch.
        async Task<(double Turn, double Longest, int Undrawn)> Cost(int notches, int apart, int direction)
        {
            var turns = new List<double>(); var held = new List<double>(); int undrawn = 0; long began = 0;
            void Began(object? sender, DispatcherHookEventArgs e) => began = Stopwatch.GetTimestamp();
            void Ended(object? sender, DispatcherHookEventArgs e) => held.Add(Stopwatch.GetElapsedTime(began).TotalMilliseconds);
            var hooks = Dispatcher.CurrentDispatcher.Hooks;
            for (int i = 0; i < notches; i++)
            {
                var watch = Stopwatch.StartNew(); Wheel(Shown(), -120 * direction); page.UpdateLayout(); turns.Add(watch.Elapsed.TotalMilliseconds);
                undrawn = Math.Max(undrawn, Undrawn());
                hooks.OperationStarted += Began; hooks.OperationCompleted += Ended;
                await Task.Delay(apart);
                hooks.OperationStarted -= Began; hooks.OperationCompleted -= Ended;
            }
            await Over();
            return (turns.Order().ElementAt(turns.Count / 2), held.OrderDescending().ElementAtOrDefault(2), undrawn);
        }
        async Task Report(string name, bool hover, int notches, int apart, bool check)
        {
            var costs = new List<(double Turn, double Longest, int Undrawn)>();
            for (int i = 0; i < 5; i++)
            {
                Hover(false); Program.Call(page, "RestMonths", [typeof(bool)], false);
                if (hover) { Hover(true); await Ahead(); }
                costs.Add(await Cost(notches, apart, i % 2 == 0 ? 1 : -1));
            }
            double turn = costs.Select(cost => cost.Turn).Order().ElementAt(2), longest = costs.Select(cost => cost.Longest).Order().ElementAt(2);
            string said = $"{name}: a turn takes {turn:0.0} ms, then the thread is held {longest:0.0} ms at a stretch, {costs.Max(cost => cost.Undrawn)} words not drawn yet as it starts";
            if (check) Check(turn < 8 && costs.Max(cost => cost.Undrawn) == 0, said); else Console.WriteLine(said);
        }
        await Report("nothing built ahead", false, 1, 320, false);
        await Report("built ahead", true, 1, 320, true);
        await Report("a notch every 400 ms", true, 5, 400, true);
        await Report("a notch every 120 ms", true, 6, 120, false);
        Program.Call(page, "Choose", [typeof(DateOnly)], new DateOnly(2027, 3, 31)); await Over(); await Ahead();
        Program.Call(page, "Choose", [typeof(DateOnly)], new DateOnly(2027, 4, 2)); await Over();
        var chosen = ((System.Collections.IDictionary)Program.Field(page, "_calendarCells")!).Keys.Cast<DateOnly>().ToList();
        var filled = Shown().Children.Cast<Grid>().Select((slot, i) => (i, On: ((Button)slot.Children[0]).Content is Border { Background: SolidColorBrush { Color.A: > 0 } })).Where(cell => cell.On).Select(cell => chosen[cell.i]).ToList();
        Check(Month() == new DateOnly(2027, 4, 1) && filled is [var only] && only == new DateOnly(2027, 4, 2), $"a month built ahead shows the day chosen since ({string.Join(", ", filled)})");
        _settings.AgendaHeight = 330; Refresh(); await Settle();
        Check(AtRest() && Place().Children.Count == 1, $"a new size drops the months beside it ({State()})");

        Wheel(Shown(), -120);
        _settings.Animations = false;
        var kept = Shown();
        Wheel(Shown(), -120);
        Check(ReferenceEquals(kept, Shown()) && AtRest(), "without animations the month changes at once, also in the middle of a turn");
        await Settle();
        if (failed) throw new InvalidOperationException("The month's turn failed a check.");
    }
}
