using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;
using Fonts = BrimDeck.Fonts;

// Run with "monitor-grid". Use the same drawing element for a grid cell and the readings beside the process list.
internal static class MonitorPowerChecks
{
    public static void Run(string? folder)
    {
        var colors = MonitorColors.For(MonitorPalette.Sea);
        var options = new PowerOptions(PowerStyle.For(colors), 20, true);
        var charging = new BatterySample(3, BatteryState.Charging, 1) { TimeToFull = TimeSpan.FromMinutes(320), AcOnline = true };
        var draining = new BatterySample(88, BatteryState.Discharging, 1) { TimeLeft = TimeSpan.FromHours(10) };
        var full = new BatterySample(100, BatteryState.Full, 1);
        var empty = MonitorSnapshot.Empty(8, "test");
        var installed = Fonts.Installed();
        string originalFont = Fonts.Custom, originalLanguage = Loc.Language;
        int count = 0;
        if (folder is not null) Directory.CreateDirectory(folder);
        try
        {
            foreach (var (pixels, dpi) in new[] { (1366, 1d), (1920, 1.25), (2560, 1.5), (2880, 1.75), (3840, 2d), (3840, 2.25), (5120, 2.5), (7680, 3d) })
            foreach (int panel in PanelScales.Choices)
            {
                double scale = panel / 100d;
                double maxPage = DeckPages.MaxWidthOn(pixels / dpi, scale);
                double Cell(int span, double page = 460) => (page - 2 * PanelHeader.ForPanel(200).ContentSide) * span / ExpandedGrid.ColumnCount - 14;
                var block = new PowerBlock(colors, options, 12, 10.5, 18);
                var host = new Border { Child = block };
                VisualTreeHelper.SetRootDpi(host, new DpiScale(dpi, dpi));
                UI.Scale(block, scale);
                string context = $"{pixels}px, DPI {dpi}, panel {panel}%";
                void Check(bool ok, string what)
                {
                    if (!ok) throw new Exception($"{context}, {Fonts.Custom}, {Loc.Language}, {block.ActualWidth} DIP: {what} ({block.LastLine})");
                }
                PowerBlock.PowerLine Render(double width, BatterySample? battery, double watts = 14, string? save = null)
                {
                    var sample = new PowerSample(watts, PowerOrigin.Estimated, PowerSource.Components, [new("cpu", "CPU", watts, "test")]);
                    block.Set(battery is null ? empty : empty with { Power = sample, Battery = battery }, false);
                    var size = new Size(width * scale, 18 * scale);
                    host.Measure(size);
                    host.Arrange(new Rect(size));
                    host.UpdateLayout();
                    var image = new RenderTargetBitmap((int)Math.Ceiling(size.Width * dpi), (int)Math.Ceiling(size.Height * dpi),
                        dpi * 96, dpi * 96, PixelFormats.Pbgra32);
                    image.Render(host);
                    if (folder is not null && save is not null)
                    {
                        var png = new PngBitmapEncoder();
                        png.Frames.Add(BitmapFrame.Create(image));
                        using var file = File.Create(Path.Combine(folder, $"power-{save}-{pixels}-{dpi}-{panel}.png"));
                        png.Save(file);
                    }
                    count++;
                    var line = block.LastLine;
                    Check(Math.Abs(MonitorDraw.PixelsPerDip(block) - dpi * scale) < .001, "wrong drawing scale");
                    if (line.Battery is not { } b) return line;
                    Check(line.End + 1.99 <= b.Left && b.Left <= b.Drawing && b.Drawing < b.NumberRight && b.NumberRight < b.Unit,
                        "power and battery must be separated");
                    Check(!block.OverBattery(new Point(line.End * line.Scale, 9)) && block.OverBattery(new Point(b.Left * line.Scale, 9)),
                        "click boundary should be in the gap");
                    double unit = MonitorDraw.Text("%", 10.5, "#FFFFFF", dpi * scale).WidthIncludingTrailingWhitespace;
                    Check(Math.Abs((b.Unit + unit) * line.Scale - block.ActualWidth) < .01, "percentage should end at the right edge");
                    // A gap alone isn't enough: check the left edge of the actual battery outline is painted.
                    double x = b.Drawing * line.Scale * dpi * scale;
                    var strip = new Int32Rect((int)Math.Floor(x), 0, (int)Math.Ceiling(dpi * scale * 4), image.PixelHeight);
                    var ink = new int[strip.Width * strip.Height];
                    image.CopyPixels(strip, ink, strip.Width * 4, 0);
                    Check(ink.Any(pixel => pixel != 0), "battery icon is missing");
                    return line;
                }

                Loc.Use(Loc.Chinese);
                Fonts.Use(installed.Contains("Microsoft YaHei") ? "Microsoft YaHei" : "");
                Render(Cell(1), null);
                Render(Cell(2), charging);
                block.NextView(); // CPU
                var two = Render(Cell(2), charging, save: "two");
                Check(two is { Bolt: true, Label: not null, Battery: { Compact: false, Text.Length: 0 }, Scale: 1 }, "drop time first");
                var one = Render(Cell(1), charging, save: "one");
                Check(one is { Bolt: false, Label: not null, Battery: { Compact: true, Text.Length: 0 }, Scale: 1 }, "keep CPU and a small battery");
                var wide = Render(Cell(3), charging, save: "three");
                Check(wide is { Bolt: true, Battery: { Compact: false, Text: "充满 5:20" } }, "restore the time on resize");
                double threshold = Cell(3) - (wide.Battery!.Value.Left - wide.End - 8);
                Check(Render(threshold - 1, charging).Battery!.Value.Text == "" &&
                    Render(threshold + 1, charging).Battery!.Value.Text.Length > 0, "time visibility at the fit boundary");
                Check(Render(Cell(1), draining, 8.4).Battery is { Compact: true }, "two-digit charge still has the icon");
                var narrow = Render(86, full, 9999, "long");
                Check(narrow.Label is null && !narrow.Bolt, "hide the source before scaling the readings");
                if (installed.Contains("Wide Latin"))
                {
                    Fonts.Use("Wide Latin");
                    Check(Render(312.04, draining, save: "side").Battery!.Value.Text == "", "side list with a wide font");
                    Check(Render(86, full, 9999).Scale < 1, "fit two long numbers even in a wide font");
                }
                Fonts.Use("");
                Loc.Use(Loc.English);
                block.NextView(); // Whole machine
                Render(Cell(1), draining, 105);
                Check(Render(420, draining).Battery!.Value.Text == "10:00 left", "room for English remaining time");
                Render(Cell(1, maxPage), draining, 123);
                block = new PowerBlock(colors, options with { Battery = false }, 12, 10.5, 18);
                host = new Border { Child = block };
                VisualTreeHelper.SetRootDpi(host, new DpiScale(dpi, dpi));
                UI.Scale(block, scale);
                var desktop = Render(Cell(1), full, 105);
                Check(desktop.Battery is null && desktop.End <= block.ActualWidth && !block.OverBattery(new Point(90, 9)),
                    "a desktop gives the whole cell to power");
            }
        }
        finally
        {
            Fonts.Use(originalFont);
            Loc.Use(originalLanguage);
        }
        Console.WriteLine($"PASS: {count} power and battery renders across desktop and panel scales");
    }
}
