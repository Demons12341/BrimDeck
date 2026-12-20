using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace BrimDeck;

public partial class MainWindow
{
    private bool _noticeOpening, _noticeListDue;

    private void EndNoticeOpening()
    {
        _openingShown = null;
        _noticeOpening = false;
    }

    private void FinishNoticeOpening()
    {
        EndNoticeOpening();
        if (!_expanded || CurrentPage != DeckPage.Notices) return;
        if (_noticeListDue)
        {
            _noticeListDue = false;
            TakeArrivals(_app.Notices);
            if (!UpdateNoticeRows(opened: true)) { RenderNotices(fresh: true); return; }
        }
        else
        {
            _refreshListCount?.Invoke();
            RefreshAllRead();
        }
        if (_pageScroll?.VerticalOffset > 0) _pageScroll.ScrollToTop();
        BrowserLabel.RefreshAfterFade(NoticesContent);
        if (!_listAtFocus) ScrollListToFocus();
    }

    private void MatchNoticeRows(ViewportStack list, List<Notice> rows, DateTimeOffset now, bool move, List<Action> after)
    {
        var scroll = _pageScroll!;
        var old = _pageRows.ToArray();
        var order = NoticeRowOrder.Match(old.Select(r => r.Key.Group).ToArray(), rows.Select(Conversation).ToArray(),
            (from, to) => old[from].Notice != rows[to] || old[from].Revision != rows[to].Revision);
        var kept = order.Select(r => r.From).ToHashSet();
        var offset = scroll.VerticalOffset;
        move &= offset == 0 && scroll.ViewportHeight > 0;
        var top = old.Select(r => move ? DrawnY(r.Row) : RowMotion.Settle(r.Row)).ToArray();
        int built = rows.Count;
        if (_noticeBatches is { Pending: true })
        {
            built = Math.Min(rows.Count, Math.Max(InitialNoticeRows, Array.FindLastIndex(order, r => r.From >= 0) + 1));
            _noticeBatches.Cancel();
        }
        _noticeBatches = null;
        _pageListed = rows;
        _noticeShown = Math.Max(_noticeShown, rows.Count);
        _pageRows.Clear();
        if (old.Length == 0) list.Children.Clear();
        FrameworkElement? keyboard = old.FirstOrDefault(r => r.Row.IsKeyboardFocused).Row;
        for (int i = 0; i < old.Length; i++)
        {
            if (kept.Contains(i)) continue;
            var row = old[i].Row;
            ForgetPageParts(row);
            if (move && top[i] < scroll.ViewportHeight) LeaveRow(row);
            list.Children.Remove(row);
        }
        var anchor = -1;
        for (int i = 0; i < built; i++)
        {
            var (from, lift) = order[i];
            var notice = rows[i];
            var prior = from >= 0 ? old[from] : default;
            bool rebuild = from < 0 || prior.Notice != notice || prior.Revision != notice.Revision || prior.Key != RowKey(notice, now);
            if (from >= 0)
            {
                if (lift && move && prior.Row.RenderTransform is ScaleTransform or TransformGroup)
                {
                    lift = false;
                    order[i] = new(from, false);
                }
                if (!lift && offset > 0 && top[from] + prior.Row.ActualHeight > offset && (anchor < 0 || from < order[anchor].From))
                    anchor = i;
                if (move && lift && top[from] < scroll.ViewportHeight) LeaveRow(prior.Row);
                if (rebuild)
                {
                    ForgetPageParts(prior.Row);
                    list.Children.Remove(prior.Row);
                }
            }
            if (rebuild)
            {
                AddNoticeRow(list, i, notice, now);
                if (from >= 0 && prior.Row == keyboard) keyboard = _pageRows[i].Row;
                if (from >= 0 && move && !lift) RowMotion.Transfer(prior.Row, _pageRows[i].Row);
            }
            else
            {
                if (list.Children[i] != prior.Row)
                {
                    list.Children.Remove(prior.Row);
                    list.Children.Insert(i, prior.Row);
                }
                _pageRows.Add(prior);
                prior.Select(RowSelected(notice));
                RetimeRow(i, now);
            }
        }
        if (rows.Count == 0 && !ListCompact) AddNothingListed(list, _noticeFamily, _searchTerms.Count > 0, NoticeFamilies.Label(_noticeFamily));
        if (built < rows.Count)
        {
            _noticeBatches = new RowBatches<Notice>(rows.GetRange(built, rows.Count - built),
                (i, n) => AddNoticeRow(list, built + i, n, DateTimeOffset.UtcNow), PostNoticeRows, NoticeBatchSize,
                () => { WatchPageLive(); if (_noticeBatches is { Pending: false }) list.ClearValue(MinHeightProperty); });
            _noticeBatches.Start(0);
        }
        else list.ClearValue(MinHeightProperty);
        if (keyboard?.Parent == list && !keyboard.IsKeyboardFocused) keyboard.Focus();
        after.Add(() =>
        {
            if (anchor >= 0)
                scroll.ScrollToVerticalOffset(Math.Max(0, offset + LayoutY(_pageRows[anchor].Row) - top[order[anchor].From]));
            for (int i = 0; i < built; i++)
            {
                var row = _pageRows[i].Row;
                var (from, lift) = order[i];
                double y = LayoutY(row);
                double delta = from < 0 || lift || !move ? 0 : top[from] - y;
                FitRowFade(scroll, row, delta);
                if (!move || Math.Min(y, y + delta) >= scroll.ViewportHeight) continue;
                if (from < 0 || lift) RowMotion.For(row).Grow(20);
                else
                {
                    Slide(row, delta);
                    if (from == i && old[from].Notice.Id != rows[i].Id && old[from].Key.Body != rows[i].Body && RowParts.TryGetValue(row, out var parts))
                        FadeIn(parts.Preview, 120);
                }
            }
        });
    }

    private const int RowMove = 150, GrowAt = 90;
    private const double SmallRow = .6;

    private static double LayoutY(FrameworkElement row) => PixelClip.Offset(row).Y;
    private static double DrawnY(FrameworkElement row) => LayoutY(row) + (row.RenderTransform is TransformGroup group
        && group.Children[1] is TranslateTransform slide ? slide.Y : row.RenderTransform is TranslateTransform t ? t.Y : 0);

    private static DoubleAnimation RowAnimation(double from, double to, int length, int delay = 0, bool ease = false) =>
        new(from, to, TimeSpan.FromMilliseconds(length)) { BeginTime = TimeSpan.FromMilliseconds(delay), EasingFunction = ease ? Soft.Out : null };

    // An element's opacity: OpacityFade, so the last frames near 0 or 1 draw no surface of their own.
    private static OpacityFade RowFade(double from, double to, int length, int delay = 0) =>
        new(from, to, TimeSpan.FromMilliseconds(length)) { BeginTime = TimeSpan.FromMilliseconds(delay) };

    private static void FadeIn(FrameworkElement element, int length, int delay = 0)
    {
        element.Opacity = 0;
        var fade = RowFade(0, 1, length, delay);
        fade.Completed += (_, _) => { element.BeginAnimation(OpacityProperty, null); element.Opacity = 1; BrowserLabel.RefreshBackground(element); };
        element.BeginAnimation(OpacityProperty, fade);
    }

    // A click can rebuild a moving row to clear its dot. Transfer its running clocks to the replacement.
    private sealed class RowMotion(FrameworkElement row)
    {
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FrameworkElement, RowMotion> Moving = new();
        private FrameworkElement _row = row;
        private AnimationClock? _fade;

        public static RowMotion For(FrameworkElement row) => Moving.GetValue(row, static element => new(element));

        // Preserve the last drawn position for scroll anchoring, then measure the new layout without the old slide.
        public static double Settle(FrameworkElement row)
        {
            double y = DrawnY(row);
            if (!Moving.TryGetValue(row, out var motion)) return y;
            Moving.Remove(row);
            motion._fade = null;
            row.BeginAnimation(OpacityProperty, null);
            row.ClearValue(OpacityProperty);
            row.ClearValue(IsHitTestVisibleProperty);
            row.ClearValue(RenderTransformProperty);
            BrowserLabel.RefreshBackground(row);
            return y;
        }

        public static void Transfer(FrameworkElement old, FrameworkElement next)
        {
            if (!Moving.TryGetValue(old, out var motion)) return;
            Moving.Remove(old);
            Moving.Add(next, motion);
            motion._row = next;
            next.RenderTransform = old.RenderTransform;
            if (motion._fade is not { } clock) return;
            old.BeginAnimation(OpacityProperty, null);
            next.Opacity = 0;
            next.IsHitTestVisible = old.IsHitTestVisible;
            next.ApplyAnimationClock(OpacityProperty, clock);
        }

        private void Rest(Transform finished)
        {
            if (_row.RenderTransform is TransformGroup group && group.Children.Contains(finished))
            {
                _row.RenderTransform = group.Children.First(t => t != finished);
                return;
            }
            if (_row.RenderTransform != finished) return;
            Moving.Remove(_row);
            _row.ClearValue(RenderTransformProperty);
            BrowserLabel.RefreshBackground(_row);
            if (_row is DockPanel { Tag: Notice } line) line.Children[1].CoerceValue(Control.ForegroundProperty);
            if (_row.Parent is Panel { IsMouseOver: true }) Mouse.Synchronize();
        }

        public void Slide(double delta)
        {
            var shift = new TranslateTransform(0, delta);
            var scale = _row.RenderTransform is TransformGroup existing ? existing.Children[0] as ScaleTransform : _row.RenderTransform as ScaleTransform;
            _row.RenderTransform = scale == null ? shift : new TransformGroup { Children = { scale, shift } };
            var slide = RowAnimation(delta, 0, RowMove, ease: true);
            slide.Completed += (_, _) => Rest(shift);
            shift.BeginAnimation(TranslateTransform.YProperty, slide);
        }

        public void Grow(double x)
        {
            var scale = new ScaleTransform(SmallRow, SmallRow, x, _row.ActualHeight / 2);
            _row.RenderTransform = scale;
            var grow = RowAnimation(SmallRow, 1, RowMove, GrowAt, true);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            grow.Completed += (_, _) => Rest(scale);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            _row.Opacity = 0;
            _row.IsHitTestVisible = false;
            var fade = _fade = RowFade(0, 1, 100, GrowAt).CreateClock();
            fade.CurrentStateInvalidated += (_, _) =>
            {
                if (_fade == fade && fade.CurrentState == ClockState.Active) _row.ClearValue(IsHitTestVisibleProperty);
            };
            fade.Completed += (_, _) =>
            {
                if (_fade != fade) return;
                _fade = null;
                _row.BeginAnimation(OpacityProperty, null);
                _row.Opacity = 1;
                _row.ClearValue(IsHitTestVisibleProperty);
                BrowserLabel.RefreshBackground(_row);
            };
            _row.ApplyAnimationClock(OpacityProperty, fade);
        }
    }

    private static void Slide(FrameworkElement row, double delta)
    {
        if (Math.Abs(delta) > .001) RowMotion.For(row).Slide(delta);
    }

    private static void FadeSelection(Border row, Brush fill)
    {
        var rest = row.Background;
        var fading = fill.CloneCurrentValue();
        row.Background = fading;
        var fade = RowAnimation(1, 0, 120);
        fade.Completed += (_, _) =>
        {
            if (row.Background != fading) return;
            row.Background = rest;
            BrowserLabel.RefreshBackground(row);
        };
        fading.BeginAnimation(Brush.OpacityProperty, fade);
    }

    private void LeaveRow(FrameworkElement row)
    {
        if (_listReveal?.Parent is not Grid host || row.ActualHeight <= 0 || row.ActualWidth <= 0) return;
        var start = row.TranslatePoint(new Point(), host);
        double w = row.ActualWidth, h = row.ActualHeight;
        // BrowserLabel releases its drawing when detached. Keep only this visible row's last picture.
        var dpi = VisualTreeHelper.GetDpi(row);
        var picture = new RenderTargetBitmap((int)Math.Ceiling(w * dpi.DpiScaleX), (int)Math.Ceiling(h * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        var rect = new Rect(0, 0, w, h);
        using (var dc = visual.RenderOpen())
            dc.DrawRectangle(new VisualBrush((Visual)row.Parent) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, DrawnY(row), w, h), AutoLayoutContent = false }, null, rect);
        picture.Render(visual);
        var ghost = new Image { Source = picture };
        var layer = new Canvas { IsHitTestVisible = false };
        host.Children.Add(layer);
        ghost.Width = w; ghost.Height = h;
        Canvas.SetLeft(ghost, start.X); Canvas.SetTop(ghost, start.Y);
        layer.Children.Add(ghost);
        var scale = new ScaleTransform(1, 1, 20, h / 2);
        ghost.RenderTransform = scale;
        var shrink = RowAnimation(1, SmallRow, RowMove, ease: true);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, shrink);
        shrink.Completed += (_, _) => host.Children.Remove(layer);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, shrink);
        ghost.BeginAnimation(OpacityProperty, RowFade(ghost.Opacity, 0, 80));
    }

    // NoticeFade follows layout. While the row slides, its mask must stay at the viewer's foot.
    private static void FitRowFade(ScrollViewer scroll, FrameworkElement row, double delta)
    {
        double end = scroll.VerticalOffset + scroll.ViewportHeight - LayoutY(row);
        bool more = scroll.VerticalOffset < scroll.ScrollableHeight - 1;
        bool mask = more && end > 0 && end < row.ActualHeight + FadeHeight;
        bool crosses = more && end > Math.Min(0, delta) && end < row.ActualHeight + FadeHeight + Math.Max(0, delta);
        var old = row.OpacityMask;
        if (!crosses) row.OpacityMask = null;
        else
        {
            var brush = new LinearGradientBrush(Colors.Black, Colors.Transparent, 90) { MappingMode = BrushMappingMode.Absolute,
                StartPoint = new Point(0, end - FadeHeight), EndPoint = new Point(0, end) };
            row.OpacityMask = brush;
            if (delta != 0)
            {
                var shift = new TranslateTransform();
                brush.Transform = shift;
                var slide = RowAnimation(-delta, 0, RowMove, ease: true);
                slide.Completed += (_, _) =>
                {
                    brush.ClearValue(Brush.TransformProperty);
                    if (!mask && row.OpacityMask == brush) { row.OpacityMask = null; BrowserLabel.RefreshBackground(row); }
                };
                shift.BeginAnimation(TranslateTransform.YProperty, slide);
            }
        }
        if ((old is null) != (row.OpacityMask is null)) BrowserLabel.RefreshBackground(row);
    }

    private int _messageTimesAt;
    private Func<Notice, DateTimeOffset, bool, List<Action>, bool>? _newMessage;

    private static Border MessageRule() => new() { Height = 1, Background = UI.Brush(UI.Hairline), Margin = new Thickness(0, 8, 0, 2) };

    private DockPanel MessageLine(Notice notice, DateTimeOffset now, TextBox body, bool newest)
    {
        var line = new DockPanel { Tag = notice, Margin = new Thickness(0, newest ? 0 : 6, 0, 0) };
        var when = UI.Fixed(NoticeText.Relative(notice.ReceivedAt, now), 11, newest ? 22 : 20, UI.Tertiary);
        DockPanel.SetDock(when, System.Windows.Controls.Dock.Right);
        when.Margin = new Thickness(8, 0, 0, 0);
        when.VerticalAlignment = VerticalAlignment.Top;
        line.Children.Add(when);
        line.Children.Add(body);
        _focusTimes.Add(at => SetTime(when, notice, at));
        return line;
    }

    private void UpdateMessages(ScrollViewer scroll, ViewportStack words, Notice previous, List<Notice> group,
        DateTimeOffset now, bool move, List<Action> after)
    {
        double offset = scroll.VerticalOffset;
        var old = new Dictionary<Notice, (DockPanel Line, double Top)>();
        var rule = words.Children.OfType<Border>().FirstOrDefault(b => b.Height == 1) ?? MessageRule();
        _focusTimes.RemoveRange(_messageTimesAt, _focusTimes.Count - _messageTimesAt);
        foreach (var child in words.Children.OfType<FrameworkElement>().ToArray())
        {
            if (child is DockPanel { Tag: Notice item } line)
            {
                old[item] = (line, offset > 0 || !move ? RowMotion.Settle(line) : DrawnY(line));
                if (item == previous)
                {
                    line.Margin = new Thickness(0, 6, 0, 0);
                    var when = (TextBlock)line.Children[0];
                    when.LineHeight = when.Height = 20;
                    Earlier((TextBox)line.Children[1]);
                }
                continue;
            }
            double y = DrawnY(child);
            ForgetPageParts(child);
            words.Children.Remove(child);
            if (child is TextBox single && group.IndexOf(previous) is > 0 and <= 20)
            {
                Earlier(single);
                old[previous] = (MessageLine(previous, now, single, false), y);
            }
        }
        static void Earlier(TextBox text)
        {
            text.FontSize = 13; text.Foreground = UI.Brush(UI.Secondary);
            TextBlock.SetLineHeight(text, 20);
        }

        var newest = group[0];
        var shown = NoticeCodes.Words(newest, Settings.CodesHidden);
        int index = 0;
        if (NoticeTimeLine(newest, now) is { } time)
        {
            time.FontSize = 13; time.FontWeight = FontWeights.SemiBold; time.Margin = new Thickness(0, 0, 0, 4);
            words.Children.Insert(index++, time);
        }
        DockPanel? top = null;
        if (newest.Body.Length > 0)
        {
            var text = SelectableWords(shown.Body, 14, 22, UI.Primary, line: false);
            if (shown.HasCode) AutomationProperties.SetName(text, shown.SpokenBody);
            top = MessageLine(newest, now, text, true);
            words.Children.Insert(index++, top);
        }
        if (newest.Code.Length > 0) words.Children.Insert(index++, NoticeCodeBlock(newest.Code));
        if (newest.Progress is { } progress)
            words.Children.Insert(index++, ProgressTrack(progress, PanelTheme.Readable(_app.Notices.Icons.AccentFor(newest, Settings.NoticeRule(newest.AppKey)))));
        words.Children.Insert(index++, rule);
        var retained = new List<(DockPanel Line, double Top)>();
        var earlier = group.Skip(1).Take(20).ToList();
        // An arrival can interrupt the first set of batches. Only reconcile through the last
        // existing message, leaving the unbuilt tail on the same incremental path.
        int last = earlier.FindLastIndex(old.ContainsKey);
        if (last + 1 < earlier.Count)
        {
            _wordBatches = new RowBatches<Notice>(earlier.GetRange(last + 1, earlier.Count - last - 1),
                (_, item) => AddOtherWords(words, item, DateTimeOffset.UtcNow), PostNoticeRows, OtherWordsBatch);
            _wordBatches.Start(0);
        }
        foreach (var item in earlier.Take(last + 1))
        {
            if (item.Body.Length == 0) continue;
            DockPanel line;
            if (old.Remove(item, out var kept))
            {
                retained.Add(kept);
                line = kept.Line;
                if (line.Parent != null) _focusTimes.Add(at => SetTime((TextBlock)line.Children[0], item, at));
            }
            else
            {
                var other = NoticeCodes.Words(item, Settings.CodesHidden);
                var body = SelectableWords(other.Body, 13, 20, UI.Secondary, line: false);
                if (other.HasCode) AutomationProperties.SetName(body, other.SpokenBody);
                line = MessageLine(item, now, body, false);
            }
            if (line.Parent == null) words.Children.Insert(index, line);
            index++;
        }
        foreach (var gone in old.Values)
        {
            ForgetPageParts(gone.Line);
            words.Children.Remove(gone.Line);
        }
        RetimeFocus(now);
        if (!move && offset == 0) return;
        after.Add(() =>
        {
            if (offset > 0)
            {
                var anchor = retained.LastOrDefault(r => r.Top <= offset);
                if (anchor.Line is not null) scroll.ScrollToVerticalOffset(Math.Max(0, offset + LayoutY(anchor.Line) - anchor.Top));
                return;
            }
            foreach (var (line, y) in retained)
                if (y < scroll.ViewportHeight) Slide(line, y - LayoutY(line));
            if (top != null && LayoutY(top) < scroll.ViewportHeight) RowMotion.For(top).Grow(0);
            if (LayoutY(rule) >= scroll.ViewportHeight) return;
            var fade = new DoubleAnimationUsingKeyFrames();
            foreach (var (ms, value) in new[] { (0, 1), (50, 0), (100, 0), (180, 1) })
                fade.KeyFrames.Add(new LinearDoubleKeyFrame(value, TimeSpan.FromMilliseconds(ms)));
            fade.Completed += (_, _) => rule.BeginAnimation(OpacityProperty, null);
            rule.BeginAnimation(OpacityProperty, fade);
        });
    }
}
