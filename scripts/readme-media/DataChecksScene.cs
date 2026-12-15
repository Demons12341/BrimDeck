using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

// The checks of a new data place (SettingsData.CheckLine) as the move window shows them, at 100 % to 200 %: where each tick's
// or cross's middle sits against its first line's letters. The first line, "国中永", is the sample MarkedLine centres by
// (CompactText.Sample), so it should read 0; the others differ by their own letters' reach. Written to data-checks-<scale>.png and data-checks-align.txt. For
// checking, not for the README.
internal sealed partial class Renderer
{
    private async Task DataChecksScene()
    {
        var report = new StringBuilder();
        foreach (var theme in new[] { SettingsTheme.Light, SettingsTheme.Dark })
        foreach (double scale in new[] { 1.0, 1.25, 1.5, 1.75, 2.0 })
        {
            _settings.Theme = theme;
            var window = new SettingsWindow(app);
            // The move window takes the settings window's resources, font and surface (SyncDialog); it cannot be made here, as
            // its owner is never shown.
            var dialog = window;
            var checkType = typeof(SettingsWindow).GetNestedType("DataCheck", Program.Any)!;
            var lines = new StackPanel();
            foreach (var (ok, text) in new[]
            {
                (true, "国中永"), (true, "可用空间：需要 229 KB，D 盘剩余 732.1 GB"), (true, "可以写入"), (true, "不在数据位置之内，也不包含数据位置"),
                (false, "不能使用 BrimDeck 的安装目录本身，可以使用其中的文件夹"),
                (false, "新位置就是“日程、待办和便签”单独设置的位置"),
                (false, "文件夹中有其他文件。数据位置中的所有文件都会随数据迁移，卸载时也会一并删除，请选择空文件夹或新文件夹"),
                (true, "Not a link, and not BrimDeck's install folder"),
            })
                lines.Children.Add((FrameworkElement)Program.Call(window, "CheckLine", [checkType], Activator.CreateInstance(checkType, ok, text))!);
            var root = new Border { Width = 420, Padding = new Thickness(14, 10, 14, 10), Child = lines, Background = dialog.Background };
            foreach (var key in dialog.Resources.MergedDictionaries) root.Resources.MergedDictionaries.Add(key);
            foreach (var key in dialog.Resources.Keys) root.Resources[key] = dialog.Resources[key];
            TextOptions.SetTextFormattingMode(root, TextFormattingMode.Display);
            root.UseLayoutRounding = true;
            TextElement.SetFontFamily(root, dialog.FontFamily);
            VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
            root.Measure(new Size(420, double.PositiveInfinity)); root.Arrange(new Rect(root.DesiredSize));
            await Settle();
            root.UpdateLayout();
            int width = (int)Math.Ceiling(root.ActualWidth * scale), height = (int)Math.Ceiling(root.ActualHeight * scale);
            var bitmap = new RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(root); bitmap.Freeze();
            string name = $"data-checks-{(theme == SettingsTheme.Dark ? "dark-" : "")}{scale * 100:0}";
            Write(bitmap, Path.Combine(output, name + ".png"));
            var pixels = new byte[width * height * 4];
            bitmap.CopyPixels(pixels, width * 4, 0);
            double Light(int i) => (0.2126 * pixels[i + 2] + 0.7152 * pixels[i + 1] + 0.0722 * pixels[i]) / 255;
            // The first run of rows, from the top, with ink: each row weighs as its strongest pixel against the strongest of all,
            // so the edges come to a fraction of a row (as CompactText measures).
            (double First, double Last) Ink(Rect r)
            {
                int x0 = (int)Math.Floor(r.X * scale), x1 = Math.Min(width, (int)Math.Ceiling(r.Right * scale));
                int y0 = (int)Math.Floor(r.Y * scale), y1 = Math.Min(height, (int)Math.Ceiling(r.Bottom * scale));
                double back = Light((y0 * width + x0) * 4), strongest = 0;
                var rows = new double[y1 - y0];
                for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++) rows[y - y0] = Math.Max(rows[y - y0], Math.Abs(Light((y * width + x) * 4) - back));
                strongest = rows.Max();
                int first = -1, last = -1;
                for (int y = 0; y < rows.Length; y++)
                {
                    if (rows[y] > strongest * .08) { if (first < 0) first = y; last = y; }
                    else if (first >= 0) break;
                }
                if (first < 0) return (0, 0);
                return (y0 + first + 1 - Math.Min(1, rows[first] / strongest), y0 + last + Math.Min(1, rows[last] / strongest));
            }
            report.AppendLine(name);
            foreach (FrameworkElement line in lines.Children)
            {
                var mark = (FrameworkElement)VisualTreeHelper.GetChild(line, 0);
                var text = (FrameworkElement)VisualTreeHelper.GetChild(line, 1);
                // The tick and the cross are drawn about (7, 7) of their path: its middle on the picture, in device pixels.
                double middle = mark.TransformToAncestor(root).Transform(new Point(7, 7)).Y * scale;
                var markInk = Ink(mark.TransformToAncestor(root).TransformBounds(new Rect(mark.RenderSize)));
                var textInk = Ink(text.TransformToAncestor(root).TransformBounds(new Rect(text.RenderSize)));
                double off = middle - (textInk.First + textInk.Last) / 2.0;
                report.AppendLine($"  {(Math.Abs(off) > 0.5 ? "!" : " ")} mark middle {middle:0.00} (ink {markInk.First:0.00}-{markInk.Last:0.00}), letters {textInk.First:0.00}-{textInk.Last:0.00}, off {off:+0.00;-0.00;0} px  {((TextBlock)text).Text}");
            }
            try { window.Close(); } catch (ArgumentOutOfRangeException) { }
            Console.WriteLine(name);
        }
        File.WriteAllText(Path.Combine(output, "data-checks-align.txt"), report.ToString());
        Console.Write(report);
    }
}
