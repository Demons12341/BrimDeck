using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;

namespace BrimDeck;

// The notices part (CompactPart.Notices) on a notch at a side edge (MainWindow.CompactColumn.cs). What the row shows side by side
// stands one below the other, centred across the column: the icons in lines, as many side by side as the width the other parts
// ask for allows (one to a line with no other part), and their words on the lines under them. Apart
// (the default), the coding agents' group and the notices' group are two groups, one below the other. The notices' group: the
// applications' icons, the unread total, then the newest unread notice (DeckSettings.NoticeStripSummary): its sender on up to
// ColumnTitleLines lines and its words on up to ColumnBodyLines, no wider than the icons' line above them (at least
// ColumnSummaryLeast), so that the notice reads as a narrow block under its icons; the notice's words never widen the column. The agents' group: the sessions' icons in their states' rings, then what they are doing. Merged
// (DeckSettings.NoticeAgentsMerged), one group: the icons stacked as on the row, then the words the row says, a line each.
// Words that do not fit in their lines end in an ellipsis.
public partial class MainWindow
{
    // The lines of a group, under each other with this gap at the row's scale 1.
    private const double ColumnGroupGap = 2;
    // The newest notice's lines: at most this many for its sender and for its words, and at least this wide at scale 1.
    private const int ColumnTitleLines = 2, ColumnBodyLines = 3;
    private const double ColumnSummaryLeast = 48;

    // The column's notices: one element per group, each as wide as the column. others: the width the column's other parts ask
    // for (CompactColumn.Width without the notices), which sets how many icons stand side by side; with no other part, one to a
    // line. readings: the widths of the words that keep one line (the total, a running time), which the column's width follows
    // up to its cap for readings; icons: one icon's room, the least the column must give them.
    private List<FrameworkElement> ColumnAttention(double scale, double column, double others, out double icons, out List<double> readings)
    {
        double s = CompactMusicLayout.SafeScale(scale), dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var groups = new List<FrameworkElement>();
        double widest = 0;
        var words = new List<double>();
        if (Settings.NoticeAgentsMerged)
        {
            _noticeStripIcons.Clear(); _agentStripIcons.Clear();
            if (MergedColumn(s, dpi, column, Math.Min(column, others), ref widest, words) is { } merged) groups.Add(merged);
        }
        else
        {
            if (AgentColumn(s, dpi, column, Math.Min(column, others), ref widest, words) is { } agents) groups.Add(agents);
            if (NoticeColumn(s, dpi, column, Math.Min(column, others), ref widest, words) is { } notices) groups.Add(notices);
        }
        icons = widest; readings = words;
        return groups;
    }

    // The agents' group: the sessions' icons, then what they are doing.
    private FrameworkElement? AgentColumn(double s, double dpi, double column, double rows, ref double widest, List<double> readings)
    {
        _agentStripIcons.Clear();
        var sessions = AgentStripContent();
        _agentStripShown = AgentStripKey(sessions); _compactAgents = null; _agentElapsed = null;
        if (AgentStacks.Of(sessions) is not { } stack) { StopAgentClock(); return null; }
        var lines = new List<FrameworkElement>();
        var icons = ColumnIcons([.. stack.Shown.Select(session => (Func<(FrameworkElement, double)>)(() => (CompactStacks.State(AgentIcon(session, s), session.State, s, Look, Animates, RowCycles), CompactStacks.RingPad(s))))], s, rows);
        widest = Math.Max(widest, icons.Tag is double cell ? cell : 0);
        lines.Add(icons);
        bool waits = stack.Label is AgentLabel.Approval or AgentLabel.Question or AgentLabel.Waiting;
        string color = stack.Label == AgentLabel.Failed ? Look.Hex("danger") : waits ? Look.Hex("caution") : Look.Secondary;
        // A running time stays on one line, which the clock sets (CompactWords.Text) and which keeps the width of the widest time;
        // other words wrap under the icons as the newest notice's do.
        if (stack.Label != AgentLabel.Elapsed) lines.AddRange(ColumnWrap(AgentWords(stack), s, FontWeights.SemiBold, color, SummaryWidth(icons, null, s, column), ColumnTitleLines));
        else if (ColumnWords(AgentWords(stack), s, color, column, readings) is { } said)
        {
            lines.Add(said);
            _agentElapsed = said; _agentSince = stack.Front.Since;
            _agentElapsedPattern = AgentStacks.ElapsedPattern(DateTimeOffset.UtcNow - _agentSince);
            said.Width = Math.Min(column, DevicePixels.Up(Math.Max(said.WordsWidth, CompactStacks.Words(_agentElapsedPattern, s, "#000000").WordsWidth), dpi));
        }
        if (_agentElapsed is null) StopAgentClock(); else StartAgentClock();
        var group = ColumnGroup(lines, s, dpi, column);
        string tip = string.Join("; ", sessions.Select(session => session.Name + (session.Project.Length > 0 ? " · " + session.Project : "") + " · " + AgentStateName(session.State)));
        AutomationProperties.SetName(group, tip);
        _compactAgents = group;
        return group;
    }

    // The notices' group: the applications' icons, the unread total and the newest notice.
    private FrameworkElement? NoticeColumn(double s, double dpi, double column, double rows, ref double widest, List<double> readings)
    {
        _noticeStripIcons.Clear();
        var (count, apps) = NoticeStripContent();
        _noticeStripShown = NoticeStripKey(count, apps); _compactNotices = null;
        if (count == 0) return null;
        var marks = new List<Func<(FrameworkElement, double)>>();
        if (apps.Count == 0) marks.Add(() => (CompactStacks.Bell(CompactStacks.Diameter(s), s, Look), 0));
        // Oldest of those shown at the left, the newest at the right, on top.
        else foreach (var notice in Enumerable.Reverse(apps)) marks.Add(() => (NoticeStripIcon(notice, s), 0));
        var lines = new List<FrameworkElement>();
        var icons = ColumnIcons(marks, s, rows);
        widest = Math.Max(widest, icons.Tag is double cell ? cell : 0);
        lines.Add(icons);
        var number = ColumnWords(count > 99 ? "99+" : count.ToString(CultureInfo.InvariantCulture), s, Look.Primary, column, readings);
        if (number is not null) lines.Add(number);
        var newest = NewestUnread();
        if (newest is not null) ColumnSummary(newest, s, SummaryWidth(icons, number, s, column), lines);
        var group = ColumnGroup(lines, s, dpi, column);
        AutomationProperties.SetName(group, Loc.T($"{count} 条未读通知", Loc.Count(count, "unread notice", "unread notices"))
            + (apps.Count > 0 ? Loc.T("：", ": ") + string.Join(Loc.T("、", ", "), apps.Select(notice => notice.AppName)) : "") + NoticeSummaryTip(newest));
        _compactNotices = group;
        return group;
    }

    // One group of the sessions and the applications, in the order of the row's (MergedAttention), then its words a line each.
    private FrameworkElement? MergedColumn(double s, double dpi, double column, double rows, ref double widest, List<double> readings)
    {
        var sessions = AgentStripContent();
        var (count, apps) = NoticeStripContent();
        _agentStripShown = AgentStripKey(sessions); _noticeStripShown = NoticeStripKey(count, apps);
        _compactAgents = null; _compactNotices = null; _agentElapsed = null;
        var stack = AgentStacks.Of(sessions);
        if (stack is null && count == 0) { StopAgentClock(); return null; }
        var order = AgentStacks.Order(sessions);
        var items = new List<Func<(FrameworkElement, double)>>();
        void Session(AgentSession session) => items.Add(() => (CompactStacks.State(AgentIcon(session, s), session.State, s, Look, Animates, RowCycles), CompactStacks.RingPad(s)));
        foreach (var session in order.Where(AgentStacks.Waits)) Session(session);
        if (count > 0)
        {
            if (apps.Count == 0) items.Add(() => (CompactStacks.Bell(CompactStacks.Diameter(s), s, Look), 0));
            foreach (var notice in apps) items.Add(() => (NoticeStripIcon(notice, s), 0));
        }
        foreach (var session in order.Where(session => !AgentStacks.Waits(session))) Session(session);
        // The front first in the order, laid out last, at the right.
        var front = items.Take(AgentStacks.MaxShown).Reverse().ToList();
        var lines = new List<FrameworkElement>();
        var icons = ColumnIcons(front, s, rows);
        widest = Math.Max(widest, icons.Tag is double cell ? cell : 0);
        lines.Add(icons);
        bool waits = stack is { Label: AgentLabel.Approval or AgentLabel.Question or AgentLabel.Waiting };
        double wrap = SummaryWidth(icons, null, s, column);
        if (waits) lines.AddRange(ColumnWrap(AgentWords(stack!), s, FontWeights.SemiBold, Look.Hex("caution"), wrap, ColumnTitleLines));
        Notice? newest = null;
        if (count > 0)
        {
            var number = ColumnWords(count > 99 ? "99+" : count.ToString(CultureInfo.InvariantCulture), s, Look.Primary, column, readings);
            if (number is not null) lines.Add(number);
            newest = waits ? null : NewestUnread();
            if (newest is not null) ColumnSummary(newest, s, SummaryWidth(icons, number, s, column), lines);
        }
        else if (!waits && stack is not null)
        {
            string doingColor = stack.Label == AgentLabel.Failed ? Look.Hex("danger") : Look.Secondary;
            if (stack.Label != AgentLabel.Elapsed) lines.AddRange(ColumnWrap(AgentWords(stack), s, FontWeights.SemiBold, doingColor, wrap, ColumnTitleLines));
            else if (ColumnWords(AgentWords(stack), s, doingColor, column, readings) is { } doing)
            {
                lines.Add(doing);
                _agentElapsed = doing; _agentSince = stack.Front.Since;
                _agentElapsedPattern = AgentStacks.ElapsedPattern(DateTimeOffset.UtcNow - _agentSince);
                doing.Width = Math.Min(column, DevicePixels.Up(Math.Max(doing.WordsWidth, CompactStacks.Words(_agentElapsedPattern, s, "#000000").WordsWidth), dpi));
            }
        }
        if (_agentElapsed is null) StopAgentClock(); else StartAgentClock();
        var group = ColumnGroup(lines, s, dpi, column);
        var tips = new List<string>();
        if (count > 0) tips.Add(Loc.T($"{count} 条未读通知", Loc.Count(count, "unread notice", "unread notices")) + (apps.Count > 0 ? Loc.T("：", ": ") + string.Join(Loc.T("、", ", "), apps.Select(notice => notice.AppName)) : "") + NoticeSummaryTip(newest));
        tips.AddRange(sessions.Select(session => session.Name + (session.Project.Length > 0 ? " · " + session.Project : "") + " · " + AgentStateName(session.State)));
        AutomationProperties.SetName(group, string.Join(Loc.T("；", "; "), tips));
        _compactNotices = group;
        return group;
    }

    // The icons stacked as on the row (CompactStacks.Stack), in lines across the column, each line centred: as many in a line as
    // the width the other parts ask for allows, the front ones in the first line; the icons widen the column only as far as one
    // of them needs. icons come front last, as the row lays them out. The element is as wide as its widest line, and its Tag is
    // one icon's room.
    private static FrameworkElement ColumnIcons(IReadOnlyList<Func<(FrameworkElement, double)>> icons, double s, double column)
    {
        var made = icons.Reverse().Select(make => make()).ToList();
        double size = CompactStacks.Diameter(s), pad = made.Count == 0 ? 0 : made.Max(item => item.Item2), gap = CompactMusicLayout.Whole(3 * s);
        int perLine = made.Count == 0 ? 1 : Math.Clamp((int)Math.Floor((column - size - 2 * pad) / CompactStacks.Step(s) + 1e-9) + 1, 1, made.Count);
        var lines = made.Chunk(perLine).Select(line => CompactStacks.Stack([.. line.Reverse()], s)).ToList();
        double width = lines.Count == 0 ? 0 : lines.Max(line => line.Width), y = 0;
        var canvas = new Canvas { Width = width, IsHitTestVisible = false, Tag = size + 2 * pad };
        foreach (var line in lines)
        {
            Canvas.SetLeft(line, Math.Round((width - line.Width) / 2)); Canvas.SetTop(line, y);
            canvas.Children.Add(line);
            y += line.Height + gap;
        }
        canvas.Height = Math.Max(0, y - gap);
        return canvas;
    }

    // A line of words at the row's size (CompactStacks.Words), ended with an ellipsis where it is wider than the column; null
    // when nothing is left of it. readings: takes the words' whole width, which the column's width follows up to its cap.
    private static CompactWords? ColumnWords(string text, double s, string color, double column, List<double>? readings, FontWeight? weight = null)
    {
        if (text.Length == 0) return null;
        var words = new CompactWords(text, CompactMusicLayout.Half(11.5 * s), color, weight ?? FontWeights.SemiBold) { Height = CompactMusicLayout.Whole(16 * s) };
        readings?.Add(words.WordsWidth);
        words.TrimRun(0, column);
        if (words.WordsWidth <= 0) return null;
        words.Width = Math.Min(column, Math.Ceiling(words.WordsWidth));
        return words;
    }

    // How wide the newest notice's lines may be: as wide as the icons' line, or the total under it, never narrower than
    // ColumnSummaryLeast nor wider than the column.
    private static double SummaryWidth(FrameworkElement icons, CompactWords? number, double s, double column)
        => Math.Min(column, Math.Max(Math.Max(icons.Width, number?.Width ?? 0), CompactMusicLayout.Whole(ColumnSummaryLeast * s)));

    // The newest notice under the total, in lines at most width wide: its sender, then its words (ColumnWrap).
    private void ColumnSummary(Notice notice, double s, double width, List<FrameworkElement> lines)
    {
        if (NoticeSummaryParts(notice) is not var (title, body, bodyColor)) return;
        lines.AddRange(ColumnWrap(title, s, FontWeights.SemiBold, Look.Primary, width, ColumnTitleLines));
        lines.AddRange(ColumnWrap(body, s, FontWeights.Normal, bodyColor, width, ColumnBodyLines));
    }

    // Words in lines at most width wide at the row's size, at most most of them (CompactColumnText.Wrap).
    private static List<CompactWords> ColumnWrap(string text, double s, FontWeight weight, string color, double width, int most)
        => CompactColumnText.Wrap(text, CompactMusicLayout.Half(11.5 * s), weight, color, width, most, CompactMusicLayout.Whole(16 * s));

    // The lines of a group one below the other, each centred across the column, the next on a whole device pixel.
    private static Grid ColumnGroup(IReadOnlyList<FrameworkElement> lines, double s, double dpi, double column)
    {
        var group = new Grid { Width = column, Background = Brushes.Transparent };
        double y = 0, gap = CompactMusicLayout.Whole(ColumnGroupGap * s);
        foreach (var line in lines)
        {
            if (y > 0) y = DevicePixels.Up(y + gap, dpi);
            line.HorizontalAlignment = HorizontalAlignment.Center; line.VerticalAlignment = VerticalAlignment.Top;
            line.Margin = new Thickness(0, y, 0, 0);
            group.Children.Add(line);
            y += line.Height;
        }
        group.Height = Math.Ceiling(y);
        return group;
    }
}
