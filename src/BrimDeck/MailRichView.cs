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
        private readonly MailRichBody? _rich;
        private int _start, _end;
        private readonly Dictionary<string, List<Picture>> _pictures = [];
        private PictureRow? _pictureRow;
        private CancellationTokenSource? _loading;
        private long _pixels = 16_000_000;
        public bool Showing { get; private set; }
        public string Text { get; }
        public string Spoken => _spoken;
        public string Selected => Text[_start.._end];

        private MailRichView(string text, string spoken, IReadOnlyList<MailSpan> spans)
        {
            Text = text;
            _spoken = spoken;
            _direction = NoticeText.RightToLeft(text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            Add(new MailBlock(MailBlockKind.Paragraph, spans), 0);
        }

        // Plain mail keeps its spacing and line breaks. No HTML parsing or remote content.
        public static MailRichView? Plain(TextBox body)
        {
            string text = body.Text.ReplaceLineEndings("\n");
            var spans = MailRichText.PlainSpans(text);
            if (!spans.Any(s => s.Link != null)) return null;
            var spoken = AutomationProperties.GetName(body);
            return new(text, string.IsNullOrEmpty(spoken) ? text : spoken, spans);
        }

        private MailRichView(string title, string subject, MailRichBody rich, bool hideCodes)
        {
            _rich = rich;
            var document = rich.Document;
            string full = document.Text.Length == 0 ? subject : subject + "\n" + document.Text;
            var masked = hideCodes ? NoticeCodes.Words(title, full) : null;
            Text = masked?.Body ?? full;
            _spoken = masked?.SpokenBody ?? full;
            _direction = NoticeText.RightToLeft(document.Text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            Add(new MailBlock(MailBlockKind.Paragraph, [new(subject)]), 0);
            int at = subject.Length + 1;
            foreach (var block in document.Blocks)
            {
                Add(block, at);
                if (block.Text.Length > 0) at += block.Text.Length + 1;
            }
        }

        // Show the HTML immediately. The caption stays in the document for copying and accessibility,
        // including when a picture replaces it on screen.
        public static MailRichView? Create(string title, string subject, MailRichBody rich, bool hideCodes)
            => rich.Document.Text.Length == 0 ? null : new(title, subject, rich, hideCodes);

        private async void LoadPictures(ViewportStack words, MailRichBody rich)
        {
            if (_pictures.Count == 0 || _loading != null) return;
            using var request = new CancellationTokenSource();
            _loading = request;
            var stop = request.Token;
            try
            {
                await words.Dispatcher.InvokeAsync(words.UpdateLayout, System.Windows.Threading.DispatcherPriority.Loaded, stop);
                int width = Math.Clamp((int)(words.ActualWidth * ImageScale(words)), 1, 1200);
                async Task Display(string source, byte[] bytes)
                {
                    if (_pixels <= 0) return;
                    var image = await Task.Run(() => Decode(bytes, width, _pixels), stop);
                    stop.ThrowIfCancellationRequested();
                    if (image == null) return;
                    _pixels -= (long)image.PixelWidth * image.PixelHeight;
                    foreach (var picture in _pictures[source]) picture.Display(image);
                }
                var missing = _pictures.Where(pair => pair.Value[0].Child != null).Select(pair => pair.Key).ToArray();
                foreach (var source in missing)
                {
                    stop.ThrowIfCancellationRequested();
                    if (source.StartsWith("cid:", StringComparison.OrdinalIgnoreCase)
                        && rich.Images.TryGetValue(Uri.UnescapeDataString(source[4..]).Trim('<', '>'), out var data))
                        await Display(source, data);
                    else if (source.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
                    {
                        try { await Display(source, Convert.FromBase64String(source[(source.IndexOf(',') + 1)..])); }
                        catch (FormatException) { }
                    }
                }
                await MailImages.LoadAsync(missing, Display, stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException) { }
            finally { if (_loading == request) _loading = null; }
        }

        private static BitmapSource? Decode(byte[] bytes, int width, long pixels)
        {
            try
            {
                using var stream = new MemoryStream(bytes, writable: false);
                var info = BitmapFrame.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnDemand);
                if (info.PixelWidth <= 2 || info.PixelHeight <= 2 || (long)info.PixelWidth * info.PixelHeight > 48_000_000) return null;
                int target = Math.Min(width, info.PixelWidth);
                long height = (long)target * info.PixelHeight / info.PixelWidth;
                if (height > 8192 || target * height > pixels) return null;
                stream.Position = 0;
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                image.DecodePixelWidth = target;
                image.StreamSource = stream;
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch (Exception) { return null; }
        }
        private static double ImageScale(FrameworkElement element)
            => VisualTreeHelper.GetDpi((Visual?)Window.GetWindow(element) ?? element).DpiScaleX * UI.GetScale(element);

        // Painting the rounded background directly avoids a clip layer per image in the transparent window.
        private sealed class Picture(MailImageLayout? layout) : Border
        {
            public double Spacing => layout?.Padding ?? 0;

            public void Display(BitmapSource image)
            {
                Child = null;
                Background = new ImageBrush(image) { Stretch = Stretch.Uniform };
                InvalidateMeasure();
            }

            protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi) => InvalidateMeasure();

            protected override Size MeasureOverride(Size constraint)
            {
                if (Background is not ImageBrush { ImageSource: BitmapSource source }) return base.MeasureOverride(constraint);
                double ratio = (double)source.PixelHeight / source.PixelWidth;
                double width = layout is { Width: > 0 } ? layout.Width
                    : layout is { Height: > 0 } ? layout.Height / ratio : source.PixelWidth / ImageScale(this);
                double height = layout is { Height: > 0 } ? layout.Height : width * ratio;
                double available = constraint.Width;
                if (layout is { WidthPercent: > 0 }) available *= layout.WidthPercent / 100;
                double scale = Math.Min(1, Math.Min(available / width, constraint.Height / height));
                return new(width * scale, height * scale);
            }
        }

        // Keep icons and badges in their original row. Reduce the gap before wrapping, and
        // center each resulting line independently when the reading column is narrow.
        private sealed class PictureRow(MailImageLayout layout) : Panel
        {
            public int Row => layout.Row;

            protected override Size MeasureOverride(Size available)
            {
                foreach (Picture picture in Children) picture.Measure(available);
                return Pack(available.Width, false);
            }

            protected override Size ArrangeOverride(Size finalSize)
            {
                Pack(finalSize.Width, true);
                return finalSize;
            }

            private Size Pack(double width, bool arrange)
            {
                double top = 0, widest = 0;
                for (int start = 0; start < Children.Count;)
                {
                    double used = 0, height = 0, gap = 8;
                    int end = start;
                    while (end < Children.Count)
                    {
                        var picture = (Picture)Children[end];
                        var size = picture.DesiredSize;
                        if (end > start && used + size.Width + (end - start) * 6 > width) break;
                        used += size.Width;
                        height = Math.Max(height, size.Height);
                        gap = Math.Max(gap, picture.Spacing * 2);
                        end++;
                    }
                    int spaces = end - start - 1;
                    if (spaces > 0) gap = Math.Min(gap, Math.Max(0, width - used) / spaces);
                    double line = used + spaces * gap;
                    widest = Math.Max(widest, line);
                    if (arrange)
                    {
                        double x = layout.Center ? Math.Max(0, (width - line) / 2) : 0;
                        for (int i = start; i < end; i++)
                        {
                            var size = Children[i].DesiredSize;
                            Children[i].Arrange(new Rect(x, top + (height - size.Height) / 2, size.Width, size.Height));
                            x += size.Width + gap;
                        }
                    }
                    top += height + (end < Children.Count ? 6 : 0);
                    start = end;
                }
                return new(widest, top);
            }
        }

        private void Add(MailBlock block, int at)
        {
            FrameworkElement part;
            if (block.Source == null) _pictureRow = null;
            if (block.Source is { } source)
            {
                if (!_pictures.TryGetValue(source, out var copies)) _pictures[source] = copies = [];
                var picture = new Picture(block.Layout)
                {
                    Child = Label(block, at, block.Spans), CornerRadius = new(4),
                    HorizontalAlignment = HorizontalAlignment.Left, FlowDirection = FlowDirection.LeftToRight
                };
                copies.Add(picture);
                if (block.Link != null) { picture.Tag = block.Link; picture.Cursor = Cursors.Hand; picture.ToolTip = block.Link; }
                part = picture;
                if (block.Layout is { } layout)
                {
                    bool append = _pictureRow?.Row == layout.Row;
                    if (!append) _pictureRow = new PictureRow(layout);
                    _pictureRow!.Children.Add(picture);
                    if (append) return;
                    part = _pictureRow;
                }
            }
            else if (block.Kind == MailBlockKind.Rule)
                part = new Border { Background = UI.Brush(AgendaDraw.Tint(UI.Secondary, .24)), Height = 1 };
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
                host.Children.Add(new Border { Background = UI.Brush(AgendaDraw.Tint(UI.Secondary, .45)), Width = 2,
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
                TextAlignment = block.Center ? TextAlignment.Center : TextAlignment.Left,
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
                    run.Foreground = UI.Brush(WorkColor);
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
            // Several image captions can occupy the same line. A point beyond one caption
            // may still be inside the next one.
            int? endOfLine = null;
            foreach (var line in _lines)
            {
                if (!line.Label.IsVisible) continue;
                var local = PixelClip.FromAncestor(line.Label, words, point);
                if (local.Y >= line.Label.ActualHeight) continue;
                if (local.Y < 0) return endOfLine ?? line.Start;
                if (line.Marker && local.X > line.Label.ActualWidth) continue;
                if (local.X > line.Label.ActualWidth && line.Label.Parent is Grid { Parent: Picture })
                {
                    endOfLine = line.End;
                    continue;
                }
                return line.Hit(local);
            }
            return endOfLine ?? Text.Length;
        }

        public static string? LinkAt(object source)
            => source switch { Run r => r.Tag as string, Picture p => p.Tag as string, _ => null };

        public Action Toggle { get; set; } = null!;

        // The saved text, a longer plain body and the HTML alternative share one set of input
        // handlers. Only the document currently in the column can handle selection and links.
        public static Action<MailRichView?> Bind(MainWindow window, ViewportStack words, TextBox body)
        {
            words.Background = Brushes.Transparent;
            words.FocusVisualStyle = null;
            MailRichView? current = null;
            void UpdatePictures()
            {
                if (current?._rich is not { } rich) return;
                if (words.IsVisible && window.Settings.MailLoadImages) current.LoadPictures(words, rich);
                else { current._loading?.Cancel(); current._loading = null; }
            }
            words.IsVisibleChanged += (_, _) => UpdatePictures();
            void Show(MailRichView? next)
            {
                if (current == next) return;
                if (words.IsMouseCaptured) words.ReleaseMouseCapture();
                int index;
                if (current != null)
                {
                    current.Clear();
                    current.Showing = false;
                    current._loading?.Cancel();
                    current._loading = null;
                    index = words.Children.IndexOf(current._blocks[0]);
                    words.Children.RemoveRange(index, current._blocks.Count);
                }
                else
                {
                    body.Select(0, 0);
                    index = words.Children.IndexOf(body);
                    words.Children.RemoveAt(index);
                }
                current = next;
                words.Tag = next;
                words.Focusable = next != null;
                if (next != null)
                {
                    next.Showing = true;
                    next._lines[0].Label.Silent = false;
                    AutomationProperties.SetName(next._lines[0].Label, next._spoken);
                    words.FlowDirection = next._direction;
                    foreach (var part in next._blocks) words.Children.Insert(index++, part);
                }
                else
                {
                    words.ClearValue(FrameworkElement.FlowDirectionProperty);
                    words.Children.Insert(index, body);
                }
                UpdatePictures();
                if (window._focusScroll?.Content == words) window._focusScroll.ScrollToTop();
                if (window.Animates) PageFrame.Reveal(words);
            }

            Point down = default;
            int anchor = 0;
            bool dragged = false;
            string? link = null;
            words.PreviewMouseLeftButtonDown += (_, e) =>
            {
                if (current == null) return;
                down = PixelClip.Position(e, words);
                var blocks = current._blocks;
                if (down.Y < PixelClip.Offset(blocks[0]).Y || down.Y > PixelClip.Offset(blocks[^1]).Y + blocks[^1].ActualHeight) return;
                window.TakeKeyboardForWords();
                words.Focus();
                anchor = current.Hit(words, down);
                dragged = false;
                link = LinkAt(e.OriginalSource);
                words.CaptureMouse();
                e.Handled = true;
            };
            void Extend(MouseEventArgs e)
            {
                if (current == null) return;
                var point = PixelClip.Position(e, words);
                if (!dragged && Math.Abs(point.X - down.X) < SystemParameters.MinimumHorizontalDragDistance
                    && Math.Abs(point.Y - down.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                dragged = true;
                current.Select(anchor, current.Hit(words, point));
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
                if (current == null || Keyboard.Modifiers != ModifierKeys.Control) return;
                if (e.Key == Key.C && current._start < current._end) { CopyWords(current.Selected); e.Handled = true; }
                if (e.Key == Key.A) { current.Select(0, current.Text.Length); e.Handled = true; }
            };
            return Show;
        }
    }
}
