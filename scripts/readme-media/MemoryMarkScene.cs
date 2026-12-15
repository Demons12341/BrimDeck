using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

// The open panel's clock after three clicks on it (MainWindow.MemoryMark.cs): the time, the cleaning brush of a release that waits
// for the panel to close, and the timer of one turned down; at the default width and at the narrowest. Written out with where
// the clock, the mark and the page switch lie, so a mark off centre or a switch that moved shows. For checking.
internal sealed partial class Renderer
{
    private async Task MemoryMarkScene()
    {
        const double scale = 3;
        _settings.Animations = false;
        double width = _settings.Width;
        foreach (var (name, panelWidth) in new[] { ("default", width), ("narrow", 320.0) })
        {
            _settings.Width = panelWidth; _settings.Height = Math.Max(_settings.Height, 200);
            _deck.SetExpanded(true, true);
            SelectPage(DeckPage.Usage);
            await Settle();
            await Save($"memory-mark-{name}-time", scale);
            Report($"{name} time");
            foreach (var asked in new[] { true, false })
            {
                Program.Call(_deck, "ShowMemoryMark", [typeof(bool)], asked);
                await Settle();
                await Save($"memory-mark-{name}-{(asked ? "brush" : "timer")}", scale);
                Report($"{name} {(asked ? "brush" : "timer")}");
            }
            Program.Call(_deck, "SwapClockAndMark", [typeof(bool)], false);
            _deck.SetExpanded(false, true);
            await Settle();
        }
        _settings.Width = width;
        _settings.Animations = true;
    }

    private void Report(string state)
    {
        var toolbar = (FrameworkElement)Program.Field(_deck, "Toolbar")!;
        var clock = (FrameworkElement)Program.Field(_deck, "ClockLabel")!;
        var mark = (FrameworkElement?)Program.Field(_deck, "_memoryMark");
        var pageSwitch = (FrameworkElement)Program.Field(_deck, "PageSwitch")!;
        Rect Box(FrameworkElement element) => element.TransformToAncestor(toolbar).TransformBounds(new Rect(element.RenderSize));
        var c = Box(clock); var s = Box(pageSwitch);
        string markText = mark is null ? "none" : $"{Box(mark)} centre {Box(mark).X + Box(mark).Width / 2:0.##},{Box(mark).Y + Box(mark).Height / 2:0.##} opacity {mark.Opacity}";
        Console.WriteLine($"{state}: toolbar {toolbar.ActualWidth:0.##}x{toolbar.ActualHeight:0.##}; clock {c} centre {c.X + c.Width / 2:0.##},{c.Y + c.Height / 2:0.##} opacity {clock.Opacity}; mark {markText}; switch {s}");
    }
}
