using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck.Core.Mail;
using BrimDeck.Core.Notices;

namespace BrimDeck;

public partial class MainWindow
{
    // The document is a sequence of siblings in the same ViewportStack as the plain notice.
    // Offsets into the masked text include list markers and the newline between text blocks.
    private sealed class MailRichView
    {
        private static readonly FontFamily Mono = new("Cascadia Mono, Consolas");
        private readonly List<FrameworkElement> _blocks = [];
        private readonly List<Line> _lines = [];
        private readonly string _spoken;
        private readonly FlowDirection _direction;
        private int _start, _end;
        public string Text { get; }
        public string Selected => Text[_start.._end];

        private MailRichView(string title, string subject, MailRichText document, bool hideCodes, Dictionary<string, BitmapSource> images)
        {
            string full = document.Text.Length == 0 ? subject : subject + "\n" + document.Text;
            var masked = hideCodes ? NoticeCodes.Words(title, full) : null;
            Text = masked?.Body ?? full;
            _spoken = masked?.SpokenBody ?? full;
            _direction = NoticeText.RightToLeft(document.Text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            Add(new MailBlock(MailBlockKind.Paragraph, [new(subject)]), 0, images);
            int at = subject.Length + 1;
            foreach (var block in document.Blocks)
            {
                Add(block, at, images);
                if (block.Text.Length > 0) at += block.Text.Length + 1;
            }
        }

        public static async Task<MailRichView?> CreateAsync(ViewportStack words, TextBox body, string title, string subject,
            MailRichBody rich, bool hideCodes, CancellationToken stop)
        {
            var images = new Dictionary<string, BitmapSource>();
            if (rich.Document.Blocks.Any(b => b.Source != null))
            {
                // A cached body can arrive before the column has its final width and inherited DPI.
                await words.Dispatcher.InvokeAsync(() => words.UpdateLayout(), System.Windows.Threading.DispatcherPriority.Loaded, stop);
                int width = Math.Clamp((int)(Math.Max(words.ActualWidth, body.ActualWidth) * ImageScale(words)), 1, 1200);
                images = await Task.Run(() => Decode(rich, width, stop), stop);
            }
            if (rich.Document.Text.Length == 0 && images.Count == 0) return null;
            return new(title, subject, rich.Document, hideCodes, images);
        }

        private static Dictionary<string, BitmapSource> Decode(MailRichBody rich, int width, CancellationToken stop)
        {
            var decoded = new Dictionary<string, BitmapSource>();
            long pixels = 16_000_000;
            foreach (var source in rich.Document.Blocks.Select(b => b.Source).OfType<string>().Distinct())
            {
                stop.ThrowIfCancellationRequested();
                try
                {
                    // Only byte streams reach WIC. Never hand an email URL to an image loader.
                    byte[] bytes;
                    if (source.StartsWith("cid:", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!rich.Images.TryGetValue(Uri.UnescapeDataString(source[4..]).Trim('<', '>'), out var data)) continue;
                        bytes = data;
                    }
                    else if (source.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
                        bytes = Convert.FromBase64String(source[(source.IndexOf(',') + 1)..]);
                    else continue;
                    using var stream = new MemoryStream(bytes, writable: false);
                    var info = BitmapFrame.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnDemand);
                    if (info.PixelWidth <= 2 || info.PixelHeight <= 2 || (long)info.PixelWidth * info.PixelHeight > 48_000_000) continue;
                    int target = Math.Min(width, info.PixelWidth);
                    long height = (long)target * info.PixelHeight / info.PixelWidth;
                    if (height > 8192 || target * height > pixels) continue;
                    stream.Position = 0;
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                    image.DecodePixelWidth = target;
                    image.StreamSource = stream;
                    image.EndInit();
                    image.Freeze();
                    pixels -= (long)image.PixelWidth * image.PixelHeight;
                    decoded[source] = image;
                }
                catch (Exception) when (!stop.IsCancellationRequested) { }
            }
            return decoded;
        }

        private static double ImageScale(FrameworkElement element)
            => VisualTreeHelper.GetDpi((Visual?)Window.GetWindow(element) ?? element).DpiScaleX * UI.GetScale(element);

        // Painting the rounded background directly avoids a clip layer per image in the transparent window.
        private sealed class Picture(BitmapSource source) : Border
        {
            protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi) => InvalidateMeasure();

            protected override Size MeasureOverride(Size constraint)
            {
                double width = Math.Min(source.PixelWidth / ImageScale(this), constraint.Width);
                return new(width, width * source.PixelHeight / source.PixelWidth);
            }
        }

        private void Add(MailBlock block, int at, Dictionary<string, BitmapSource> images)
        {
            FrameworkElement part;
            if (block.Source is { } source)
            {
                if (!images.TryGetValue(source, out var bitmap)) return;
                part = new Picture(bitmap)
                {
                    Background = new ImageBrush(bitmap) { Stretch = Stretch.Fill }, CornerRadius = new(4),
                    HorizontalAlignment = HorizontalAlignment.Left, FlowDirection = FlowDirection.LeftToRight
                };
                if (block.Link != null) { part.Tag = block.Link; part.Cursor = Cursors.Hand; part.ToolTip = block.Link; }
            }
            else if (block.Kind == MailBlockKind.Rule)
                part = new Border { Background = UI.Brush(UI.Secondary), Height = 1, Opacity = .24 };
            else
            {
                var row = new Grid();
                if (block.Marker.Length > 0)
                {
                    var marker = Label(block, at, [new(block.Marker)], marker: true);
                    marker.HorizontalAlignment = HorizontalAlignment.Left;
                    marker.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    row.Children.Add(marker);
                    at += block.Marker.Length;
                }
                var line = Label(block, at, block.Spans);
                if (block.Indent > 0)
                {
                    double indent = row.Children.Count == 0 ? 16 : Math.Max(16, row.Children[0].DesiredSize.Width);
                    line.Margin = new(indent, 0, 0, 0);
                }
                row.Children.Add(line);
                part = row;
            }
            var host = new Grid { Margin = new(0, _blocks.Count == 0 ? 0 : 8, 0, 0), Background = Brushes.Transparent };
            int depth = Math.Min(6, block.Quote);
            for (int i = 0; i < depth; i++)
                host.Children.Add(new Border { Background = UI.Brush(UI.Secondary), Opacity = .45, Width = 2,
                    HorizontalAlignment = HorizontalAlignment.Left, Margin = new(i * 12, 0, 0, 0) });
            part.Margin = new(depth * 12 + Math.Clamp(block.Indent - 1, 0, 5) * 16, 0, 0, 0);
            host.Children.Add(part);
            _blocks.Add(host);
        }

        private Grid Label(MailBlock block, int at, IReadOnlyList<MailSpan> spans, bool marker = false)
        {
            var label = new BrowserLabel
            {
                FontFamily = UI.PanelFont, FontSize = block.Heading switch { 1 => 17, 2 => 15, _ => 13 },
                FontWeight = block.Heading == 0 ? FontWeights.Normal : FontWeights.SemiBold,
                Foreground = UI.Brush(block.Quote > 0 ? UI.Secondary : UI.Primary), Cursor = Cursors.IBeam,
                TextWrapping = TextWrapping.Wrap, LineHeight = 21, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                VerticalAlignment = VerticalAlignment.Top, Silent = true
            };
            int start = at;
            foreach (var span in spans)
            {
                var run = new Run(Text.Substring(at, span.Text.Length));
                at += span.Text.Length;
                if (span.Style.HasFlag(MailStyle.Bold)) run.FontWeight = FontWeights.Bold;
                if (span.Style.HasFlag(MailStyle.Italic)) run.FontStyle = FontStyles.Italic;
                if (span.Style.HasFlag(MailStyle.Mono)) run.FontFamily = Mono;
                if (span.Style.HasFlag(MailStyle.Alternative)) run.Foreground = UI.Brush(UI.Secondary);
                if (span.Style.HasFlag(MailStyle.Underline) && span.Link == null) run.TextDecorations = TextDecorations.Underline.Clone();
                if (span.Style.HasFlag(MailStyle.Strike))
                {
                    var decorations = run.TextDecorations?.Clone() ?? new();
                    decorations.Add(TextDecorations.Strikethrough[0]);
                    run.TextDecorations = decorations;
                }
                if (span.Link is { } link)
                {
                    run.Tag = link;
                    run.Foreground = UI.Brush(UI.Accent);
                    run.Cursor = Cursors.Hand;
                    if (link != span.Text && run.Text == span.Text) run.ToolTip = link;
                }
                label.Inlines.Add(run);
            }
            var shade = new System.Windows.Shapes.Path { Opacity = .4, IsHitTestVisible = false };
            shade.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "PanelAccent");
            var line = new Line(label, shade, start, at, marker);
            _lines.Add(line);
            label.SizeChanged += (_, _) => line.Paint(_start, _end);
            return new Grid { Children = { new Canvas { Children = { shade } }, label } };
        }

        private sealed record Line(BrowserLabel Label, System.Windows.Shapes.Path Shade, int Start, int End, bool Marker)
        {
            public int Hit(Point point)
            {
                var position = Label.GetPositionFromPoint(point, true);
                if (position == null) return Start;
                int at = Start;
                foreach (Run run in Label.Inlines)
                {
                    if (position.CompareTo(run.ContentStart) <= 0) return at;
                    if (position.CompareTo(run.ContentEnd) < 0) return at + run.ContentStart.GetOffsetToPosition(position);
                    at += run.Text.Length;
                }
                return End;
            }

            public void Paint(int start, int end)
            {
                if (start == end || end <= Start || start >= End) { Shade.Data = null; return; }
                if (!Label.IsArrangeValid) return;
                var area = new GeometryGroup { FillRule = FillRule.Nonzero };
                int at = Start;
                foreach (Run run in Label.Inlines)
                {
                    int length = run.Text.Length;
                    int from = Math.Max(start - at, 0), to = Math.Min(end - at, length);
                    at += length;
                    if (from >= to) continue;
                    var first = run.ContentStart.GetPositionAtOffset(from);
                    var last = run.ContentStart.GetPositionAtOffset(to);
                    while (first.CompareTo(last) < 0)
                    {
                        var next = first.GetLineStartPosition(1);
                        var limit = next == null || next.CompareTo(last) >= 0 || next.CompareTo(first) <= 0 ? last : next;
                        var a = first.GetCharacterRect(LogicalDirection.Forward);
                        var b = limit.GetCharacterRect(LogicalDirection.Backward);
                        if (!a.IsEmpty && !b.IsEmpty) area.Children.Add(new RectangleGeometry(Rect.Union(a, b)));
                        first = limit;
                    }
                }
                area.Freeze();
                Shade.Data = area;
            }
        }

        public void Clear() => Select(0, 0);

        private void Select(int anchor, int caret)
        {
            int start = Math.Min(anchor, caret), end = Math.Max(anchor, caret);
            if (_start == start && _end == end) return;
            foreach (var line in _lines)
            {
                if (line.Start >= Math.Max(_end, end) || line.End <= Math.Min(_start, start)) continue;
                if (_start <= line.Start && start <= line.Start && _end >= line.End && end >= line.End) continue;
                line.Paint(start, end);
            }
            _start = start;
            _end = end;
        }

        private int Hit(ViewportStack words, Point point)
        {
            foreach (var line in _lines)
            {
                var local = PixelClip.FromAncestor(line.Label, words, point);
                if (local.Y >= line.Label.ActualHeight) continue;
                if (local.Y < 0) return line.Start;
                if (line.Marker && local.X > line.Label.ActualWidth) continue;
                return line.Hit(local);
            }
            return Text.Length;
        }

        public void Show(MainWindow window, ViewportStack words, TextBox body)
        {
            int index = words.Children.IndexOf(body);
            words.Children.RemoveAt(index);
            words.FlowDirection = _direction;
            words.Tag = this;
            words.Background = Brushes.Transparent;
            words.Focusable = true;
            words.FocusVisualStyle = null;
            // Panel itself has no automation peer. Let the subject speak for the entire document.
            _lines[0].Label.Silent = false;
            AutomationProperties.SetName(_lines[0].Label, _spoken);
            foreach (var part in _blocks) words.Children.Insert(index++, part);
            if (window.Animates) PageFrame.Reveal(words);

            Point down = default;
            int anchor = 0;
            bool dragged = false;
            string? link = null;
            words.PreviewMouseLeftButtonDown += (_, e) =>
            {
                down = PixelClip.Position(e, words);
                if (down.Y < PixelClip.Offset(_blocks[0]).Y || down.Y > PixelClip.Offset(_blocks[^1]).Y + _blocks[^1].ActualHeight) return;
                window.TakeKeyboardForWords();
                words.Focus();
                anchor = Hit(words, down);
                dragged = false;
                link = e.OriginalSource switch { Run r => r.Tag as string, Picture p => p.Tag as string, _ => null };
                words.CaptureMouse();
                e.Handled = true;
            };
            void Extend(MouseEventArgs e)
            {
                var point = PixelClip.Position(e, words);
                if (!dragged && Math.Abs(point.X - down.X) < SystemParameters.MinimumHorizontalDragDistance
                    && Math.Abs(point.Y - down.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                dragged = true;
                Select(anchor, Hit(words, point));
                if (window._focusScroll is { } scroll)
                {
                    double y = PixelClip.Position(e, scroll).Y;
                    if (y < 0 || y > scroll.ActualHeight)
                        scroll.ScrollToVerticalOffset(scroll.VerticalOffset + (y < 0 ? y : y - scroll.ActualHeight));
                }
            }
            words.MouseMove += (_, e) => { if (words.IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed) Extend(e); };
            words.PreviewMouseLeftButtonUp += (_, e) =>
            {
                if (!words.IsMouseCaptured) return;
                Extend(e);
                words.ReleaseMouseCapture();
                e.Handled = true;
                if (!dragged && link != null)
                    try { UI.OpenUrl(link); }
                    catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            };
            words.PreviewKeyDown += (_, e) =>
            {
                if (Keyboard.Modifiers != ModifierKeys.Control) return;
                if (e.Key == Key.C && _start < _end) { CopyWords(Selected); e.Handled = true; }
                if (e.Key == Key.A) { Select(0, Text.Length); e.Handled = true; }
            };
        }
    }
}
