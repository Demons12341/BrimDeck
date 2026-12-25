using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;

// dotnet run -c Release --project tests/BrimDeck.IslandChecks -- monitor-grid [folder]
internal static class MonitorGridChecks
{
    public static int Run(string? folder)
    {
        var app = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/BrimDeck;component/ShelfResources.xaml", UriKind.Relative) });
        PanelTheme.Main.PublishTo(app.Resources);
        MonitorPowerChecks.Run(folder);
        var layout = MonitorLayout.For(434, 330, false);
        foreach (var language in new[] { Loc.Chinese, Loc.English })
        {
            Loc.Use(language);
            ProcessSort? requested = null;
            var list = new ProcessListView(layout, ProcessSort.Cpu, sort => requested = sort, _ => { }, (_, _) => { }, grid: true);
            var gpu = new FigureGauge("G", "#FF86A9", layout.Figure, layout.Caption, grid: true);
            var panel = new StackPanel { Background = Brushes.Black, Children = { gpu, list } };
            list.Height = 145;
            ProcessSample[] rows = [new(1, "BrimDeck", 2.3, 104857600), new(2, "Codex", 2.2, 83886080),
                new(3, "System", 1.9, 1024000), new(4, "dwm", 1.6, 512000), new(5, "Explorer", 1.5, 2048000)];
            var samples = new ProcessList(rows, rows, rows);
            list.Set(samples, 1, false);
            var peer = UIElementAutomationPeer.CreatePeerForElement(list);
            void CheckSorts(int count)
            {
                var buttons = peer.GetChildren().OfType<DrawnPartPeer>().Select(p => p.Part)
                    .Where(p => p.Type == AutomationControlType.Button).ToArray();
                if (buttons.Length == 1)
                {
                    if (list.ActualWidth >= 165) throw new Exception("Wide list should show sort buttons.");
                    Rect button = buttons[0].Box;
                    var menu = list.PrepareSortMenu();
                    panel.UpdateLayout();
                    menu.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    menu.Arrange(new Rect(menu.DesiredSize));
                    menu.UpdateLayout();
                    var items = menu.Items.Cast<MenuItem>().ToArray();
                    if (menu.PlacementRectangle != button || Math.Abs(button.Right - list.ActualWidth) > .01 ||
                        Math.Abs(menu.ActualWidth - button.Width) > .01 || items.Length != count ||
                        !items[0].IsChecked || Math.Abs(items[0].ActualHeight - button.Height) > .01 ||
                        items.Any(item => Math.Abs(item.ActualWidth - button.Width) > .01))
                        throw new Exception($"Dropdown must open at the button and match its width: {button}, {menu.RenderSize}");
                    if (folder is not null && list.ActualWidth == 102)
                    {
                        var image = new RenderTargetBitmap(204, 290, 192, 192, PixelFormats.Pbgra32);
                        var visual = new DrawingVisual();
                        using (var dc = visual.RenderOpen())
                        {
                            dc.DrawRectangle(Brushes.Black, null, new Rect(list.RenderSize));
                            dc.DrawRectangle(new VisualBrush(panel) { ViewboxUnits = BrushMappingMode.Absolute,
                                Viewbox = new Rect(new Point(0, gpu.ActualHeight), list.RenderSize) }, null, new Rect(list.RenderSize));
                            dc.DrawRectangle(new VisualBrush(menu), null, new Rect(button.TopLeft, menu.RenderSize));
                        }
                        image.Render(visual);
                        var png = new PngBitmapEncoder();
                        png.Frames.Add(BitmapFrame.Create(image));
                        using var file = File.Create(Path.Combine(folder, $"{language}-dropdown.png"));
                        png.Save(file);
                    }
                    requested = null;
                    var memory = items.Single(item => AutomationProperties.GetName(item) == Loc.T("内存", "Memory"));
                    memory.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    if (requested != ProcessSort.Memory) throw new Exception("Dropdown should select memory.");
                    return;
                }
                if (list.ActualWidth <= 136 || buttons.Length != count) throw new Exception("Narrow grid must use a dropdown, wide grid must expose all sorts.");
                double right = 0;
                foreach (var button in buttons)
                {
                    if (button.Box.Left < right - .01 || button.Box.Right > list.ActualWidth + .01 ||
                        button.Box.Width < 12 || button.Box.Bottom > MonitorLayout.ListHead)
                        throw new Exception($"Sort button outside its header: {button.Name} {button.Box}");
                    right = button.Box.Right;
                }
                requested = null;
                buttons[2].Invoke!();
                if (requested != ProcessSort.Memory) throw new Exception("Memory sort should take just one click.");
            }
            byte[] Render(int width, string detail, string? output = null)
            {
                gpu.Set(.13, "13", "%", detail, "GPU · 56°C", false, compactDetail: detail.Contains('·') ? "56°C" : null);
                var size = new Size(width, 180);
                panel.Measure(size);
                panel.Arrange(new Rect(size));
                panel.UpdateLayout();
                var bitmap = new RenderTargetBitmap(width * 2, 360, 192, 192, PixelFormats.Pbgra32);
                bitmap.Render(panel);
                if (folder is not null && output is not null)
                {
                    Directory.CreateDirectory(folder);
                    var png = new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(bitmap));
                    using var file = File.Create(Path.Combine(folder, $"{language}-{output}.png"));
                    png.Save(file);
                }
                var pixels = new byte[width * 2 * 64 * 4];
                bitmap.CopyPixels(new Int32Rect(0, 0, width * 2, 64), pixels, width * 8, 0);
                return pixels;
            }

            var narrow = Render(95, "56°C", "single");
            CheckSorts(4);
            if (narrow.SequenceEqual(Render(95, "")))
                throw new Exception("The single column needs a visible temperature.");
            if (!narrow.SequenceEqual(Render(95, "独显 · 56°C")))
                throw new Exception("Keep the temperature when the adapter kind does not fit.");
            if (!Render(80, "56°C", "small").SequenceEqual(Render(80, "")))
                throw new Exception("A clipped temperature should appear only in the tooltip.");
            foreach (var width in new[] { 64, 80, 95, 102, 115, 136, 145, 165, 205 })
            {
                Render(width, "56°C", width.ToString());
                CheckSorts(4);
            }
            list.SetSort(ProcessSort.Gpu, false);
            list.Set(samples with { GpuReadable = false }, 1, false);
            Render(205, "56°C");
            CheckSorts(3);
            if (list.Sort != ProcessSort.Cpu) throw new Exception("Unreadable GPU sort must fall back to CPU.");
            Render(95, "56°C");
            CheckSorts(3);
            list.Set(samples, 1, false);
            Render(95, "56°C");
            CheckSorts(4);
            if (list.Sort != ProcessSort.Gpu) throw new Exception("Restore the user's GPU sort when readings return.");
            Console.WriteLine($"PASS: {language} monitor grid, temperature, sort choices and GPU fallback");
        }
        return 0;
    }
}
