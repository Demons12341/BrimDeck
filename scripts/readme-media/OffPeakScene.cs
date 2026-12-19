using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

// The off-peak time at the end of an expanded application row ("配额与统计" settings page), in each of its states: none yet,
// DeepSeek's hours painted, an older file's every-night period, a rectangle being dragged, and one marked from the keyboard. Each in
// the light and the dark theme. For checking, not for the README.
internal sealed partial class Renderer
{
    private async Task OffPeakScene()
    {
        const int Weekdays = 0b001_1111, Weekend = 0b110_0000;
        List<OffPeakPeriod> deepSeek = [new() { Start = 0, End = 9 * 60, Days = Weekdays }, new() { Start = 12 * 60, End = 14 * 60, Days = Weekdays },
            new() { Start = 18 * 60, End = 0, Days = Weekdays }, new() { Start = 0, End = 0, Days = Weekend }];
        var states = new (string Name, List<OffPeakPeriod> Periods, Action<FrameworkElement>? Touch)[]
        {
            ("offpeak-none", [], null),
            ("offpeak-deepseek", deepSeek, null),
            ("offpeak-old", [new() { Start = 22 * 60 + 15, End = 7 * 60 + 45 }], null),
            ("offpeak-drag", deepSeek, grid => { Program.SetField(grid, "_anchor", (0, 20)); Program.SetField(grid, "_cursor", (4, 27)); Program.SetField(grid, "_paint", true);
                Program.SetField(grid, "_marking", true); Program.SetField(grid, "_dragging", true); Program.Call(grid, "Report", []); }),
            ("offpeak-keys", deepSeek, grid => { Program.SetField(grid, "_anchor", (5, 0)); Program.SetField(grid, "_cursor", (6, 47)); Program.SetField(grid, "_paint", false);
                Program.SetField(grid, "_marking", true); Program.Call(grid, "Report", []); }),
        };
        foreach (var (name, periods, touch) in states)
            foreach (var theme in new[] { SettingsTheme.Dark, SettingsTheme.Light })
            {
                var entry = new AppEntry { QuotaSource = ProviderId.DeepSeek, OffPeak = [.. periods.Select(p => p.Copy())] };
                _settings.Apps = [new AppEntry { QuotaSource = ProviderId.Claude }, entry];
                _settings.Normalize();
                await OffPeakShot($"{name}-{(theme == SettingsTheme.Dark ? "dark" : "light")}", theme, _settings.Apps[1].InstanceId, touch);
            }
    }

    private async Task OffPeakShot(string name, SettingsTheme theme, Guid id, Action<FrameworkElement>? touch)
    {
        const double width = 960, height = 1250, scale = 1.5;
        _settings.Theme = theme;
        var window = new SettingsWindow(app);
        window.ShowPage(3);
        Program.Call(window, "ToggleSourceRow", [typeof(Guid)], id);
        var root = window.RootVisual;
        var resources = window.Resources; window.Content = null; root.Resources = resources;
        TextOptions.SetTextFormattingMode(root, TextFormattingMode.Ideal);
        root.Measure(new Size(width, height)); root.Arrange(new Rect(0, 0, width, height));
        await Settle(); root.UpdateLayout();
        if (touch is not null && FindNamed(root, "OffPeakGrid") is { } grid) { touch(grid); grid.InvalidateVisual(); await Settle(); root.UpdateLayout(); }
        var bitmap = new RenderTargetBitmap((int)(width * scale), (int)(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(root); bitmap.Freeze();
        Write(bitmap, System.IO.Path.Combine(output, name + ".png"));
        Console.WriteLine(name);
        try { window.Close(); } catch (ArgumentOutOfRangeException) { }
    }

    // The settings' off-peak grid is internal to BrimDeck, so it is found by its type's name.
    private static FrameworkElement? FindNamed(DependencyObject parent, string type)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is FrameworkElement element && element.GetType().Name == type) return element;
            if (FindNamed(child, type) is { } deeper) return deeper;
        }
        return null;
    }
}
