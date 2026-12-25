using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Protocol;
using BrimDeck.Core.Notices;

namespace BrimDeck;

// The coding agents' sessions on the notices page. A session takes one row, which changes in place as the session moves on
// (working, waiting for the user, finished), in place of the notices its hooks send for each moment: those still show on the
// island, and the page hides them while their session is known. "Agent" lists the sessions, the most urgent first; "全部" puts
// each among the other notices by when it last changed. A session keeps its time in the mixed list until the
// page comes back into view, but follows its state in the ranked list.
//
// A session's row is a notice of the page's own, never in the hub (and never saved): its words and its revision follow the
// session, so the list and the focus are built again by the page's usual comparison of rows. The focus of a session shows its
// state, its name, and what it waits for (the approval's or the question's own notice, with its buttons), what it was asked, or
// what it said last; its clock button lists the session's turns in place of the notices.
public partial class MainWindow
{
    private const string SessionKeyPrefix = "agent-session:";
    // The page's notice of each session, by the notice's key, with what it was last drawn from.
    private readonly Dictionary<string, (Notice Notice, string Look, AgentSession Source, bool English)> _sessionNotices = new(StringComparer.Ordinal);
    // The mixed list holds each session at the time it was first listed.
    private readonly Dictionary<string, long> _sessionPlaces = new(StringComparer.Ordinal);
    // The session whose turns the list shows in place of the notices, and the turn in the focus (0: the newest).
    private string? _turnsOf;
    private int _turnShown;
    private bool _sessionsSubscribed;

    private void SubscribeSessions()
    {
        if (_sessionsSubscribed || _app.Agents is null) return;
        _sessionsSubscribed = true;
        _app.Agents.Changed += NoticesChanged;
    }

    private void UnsubscribeSessions()
    {
        if (_sessionsSubscribed && _app.Agents is not null) _app.Agents.Changed -= NoticesChanged;
        _sessionsSubscribed = false;
        _sessionNotices.Clear();
        _indexedSessions = null; _sessionIndex = null;
        _sessionPlaces.Clear();
    }

    // The page comes into view, or the panel closed: the rows are placed afresh, and the turns give way to the list.
    private void ResetSessionPlaces()
    {
        _sessionPlaces.Clear();
        _turnsOf = null; _turnShown = 0;
    }

    private static bool IsSession(Notice notice) => notice.ReplaceKey is { } key && key.StartsWith(SessionKeyPrefix, StringComparison.Ordinal);

    private static string SessionNoticeKey(AgentSession session) => SessionKeyPrefix + session.Key;

    // The sessions the page knows of, by their notices' keys.
    // AgentSessions replaces All whenever a session changes. Badge, focus and list read the same snapshot.
    private IReadOnlyList<AgentSession>? _indexedSessions;
    private Dictionary<string, AgentSession>? _sessionIndex;
    private Dictionary<string, AgentSession> PageSessions()
    {
        var all = Settings.NoticesEnabled ? _app.Agents?.All : null;
        if (_sessionIndex is not null && ReferenceEquals(_indexedSessions, all)) return _sessionIndex;
        var sessions = new Dictionary<string, AgentSession>(all?.Count ?? 0, StringComparer.Ordinal);
        if (all is not null)
            foreach (var session in all) sessions[SessionNoticeKey(session)] = session;
        _indexedSessions = all;
        _sessionIndex = sessions;
        foreach (var gone in _sessionNotices.Keys.Where(key => !sessions.ContainsKey(key)).ToList()) _sessionNotices.Remove(gone);
        return sessions;
    }

    private AgentSession? SessionOf(Notice notice)
        => IsSession(notice) && notice.ReplaceKey is { } rk && _app.Agents is { } agents
            ? agents.Find(rk[SessionKeyPrefix.Length..])
            : null;

    // The session a notice of an agent's hook belongs to (an approval, a question, a finished turn, a start), while the page knows
    // it; such a notice is not listed, its session's row stands for it. A test notice (an example sent from the settings) has none.
    private static AgentSession? SessionOfHook(Notice notice, Dictionary<string, AgentSession> sessions)
    {
        if (notice.Origin == NoticeOrigin.Test || sessions.Count == 0) return null;
        if (!string.IsNullOrEmpty(notice.AgentSessionKey))
            return sessions.GetValueOrDefault(SessionKeyPrefix + notice.AgentSessionKey);
        var owner = AgentKeys.Ask(notice.ReplaceKey) ?? AgentKeys.Done(notice.ReplaceKey) ?? AgentKeys.Started(notice.ReplaceKey);
        if (owner is not var (harness, id)) return null;
        string scoped = SessionKeyPrefix + AgentIdentity.FormatKey(harness, string.IsNullOrWhiteSpace(notice.Distro) ? BrimDeck.Protocol.AgentEnvironments.Windows : BrimDeck.Protocol.AgentEnvironments.Wsl, notice.Distro, id);
        return sessions.GetValueOrDefault(scoped);
    }

    // The page's notice of a session, the same object for as long as the session is known, its revision moved on with each change.
    private Notice SessionNotice(AgentSession session)
        => SessionNotice(SessionNoticeKey(session), session);

    private Notice SessionNotice(string key, AgentSession session)
    {
        // Paging revisits every session. AgentSessions replaces the record on change, so unchanged
        // sessions can skip formatting the context, prompt, reply and token counts again.
        if (_sessionNotices.TryGetValue(key, out var kept) && ReferenceEquals(kept.Source, session) && kept.English == Loc.IsEnglish)
            return kept.Notice;
        var state = session.State;
        string envBadge = session.Identity.EnvironmentBadge;
        string hostLabel = BrimDeck.Protocol.ProcessAncestry.DisplayName(session.HostApp);
        string contextText = string.Join(" · ", new[] { session.Project, envBadge, hostLabel, session.IsReadOnly ? Loc.T("只读", "Read-only") : "", session.Pinned ? Loc.T("置顶", "Pinned") : "" }.Where(x => !string.IsNullOrWhiteSpace(x)));
        string look = string.Join('\u0001', session.Shown, session.Name, contextText, state, session.UpdatedAt.UtcTicks, session.Since.UtcTicks, session.Prompt,
            session.Message, session.Turns.Count, session.Turns.Count > 0 ? session.Turns[^1].End : AgentTurnEnd.Running, session.Icon,
            session.PendingAskCount, session.HandedBack, session.Pinned, session.Muted, session.ActiveTool, SessionSpeed(session)?.Text,
            session.HostPid, session.HostHwnd, session.HostSourceKind, SessionSpeed(session), session.Turns.Count > 1 ? session.Turns[^2].Speed : null, session.Model, session.TokenInput, session.TokenOutput, AgentFigures.SessionCost(session));
        if (kept.Look == look)
        {
            _sessionNotices[key] = (kept.Notice, look, session, Loc.IsEnglish);
            return kept.Notice;
        }
        var notice = kept.Notice ?? new Notice { Id = key, ReplaceKey = key, InstanceKey = key, Origin = NoticeOrigin.Internal, Viewed = true, Category = NoticeCategory.Info };
        notice.AppKey = NoticeKeys.Cli(session.Distro, session.Name); notice.AppName = session.Name; notice.AppId = session.Harness;
        notice.Title = session.Shown; notice.Context = contextText; notice.Body = "";
        notice.IconRef = session.Icon ?? AgentIcons.Ref(session.Harness);
        notice.CreatedAt = session.StartedAt; notice.ReceivedAt = notice.UpdatedAt = session.UpdatedAt;
        notice.Revision++;
        _sessionNotices[key] = (notice, look, session, Loc.IsEnglish);
        return notice;
    }

    // The list's notices with the sessions among them: none while another family is chosen, only those with unread notices while
    // only unread notices are listed (Listed's _sessionsUnread); under "Agent" first, the most urgent first; under "全部" by when
    // each last changed. A search finds a session by its name, its tool and its folder.
    private List<Notice> WithSessions(List<Notice> heads, NoticeListFilter filter, IReadOnlyList<string> terms, Dictionary<string, AgentSession> sessions)
    {
        if (sessions.Count == 0 || filter.Family is not (NoticeFamily.All or NoticeFamily.Agents)) return heads;
        var listed = new List<(Notice Notice, int Rank, bool Pinned, long Time)>();
        foreach (var (key, session) in sessions)
        {
            if (filter.UnreadOnly && !_sessionsUnread.GetValueOrDefault(key).Listed) continue;
            if (filter.Family == NoticeFamily.Agents && !ShownRank(session)) continue;
            var notice = SessionNotice(key, session);
            if (terms.Count > 0 && !NoticeSearch.Matches(notice, terms, filter.CodesHidden)) continue;
            if (!_sessionPlaces.TryGetValue(key, out var place)) _sessionPlaces[key] = place = session.UpdatedAt.UtcTicks;
            listed.Add((notice, SessionRank(session), session.Pinned, place));
        }
        if (filter.Family == NoticeFamily.Agents)
            return [.. listed.OrderBy(s => s.Rank).ThenByDescending(s => s.Pinned).ThenByDescending(s => s.Time).Select(s => s.Notice), .. StatesChosen ? [] : heads];
        // Both are newest first: the sessions go in among the notices by time.
        var merged = new List<Notice>(heads.Count + listed.Count);
        var queue = new Queue<(Notice Notice, int Rank, bool Pinned, long Time)>(listed.OrderByDescending(s => s.Time));
        foreach (var head in heads)
        {
            while (queue.Count > 0 && queue.Peek().Time >= head.ReceivedAt.UtcTicks) merged.Add(queue.Dequeue().Notice);
            merged.Add(head);
        }
        while (queue.Count > 0) merged.Add(queue.Dequeue().Notice);
        return merged;
    }

    private static int SessionRank(AgentSession session) => session.State switch
    {
        AgentState.Approval or AgentState.Question => 0,
        AgentState.Failed => 1,
        AgentState.Working => 2,
        AgentState.Done => 3,
        AgentState.Ended => 5,
        _ => 4
    };

    private (string Text, string Color) SessionWord(AgentSession session) => session.HandedBack
        ? (Loc.T($"已交回 {session.Name}", $"Handed back to {session.Name}"), WaitColor)
        : SessionWord(session.State);

    private (string Text, string Color) SessionWord(AgentState state) => (AgentStateName(state), state switch
    {
        AgentState.Approval or AgentState.Question => WaitColor,
        AgentState.Failed => Look.Hex("danger"),
        AgentState.Working => WorkColor,
        AgentState.Done => CallColor,
        _ => UI.Tertiary
    });

    private (string Text, string Color) TurnWord(AgentTurn turn, AgentSession session) => turn.End switch
    {
        AgentTurnEnd.Done => (AgentStateName(AgentState.Done), CallColor),
        AgentTurnEnd.Failed => (Loc.T("出错停止", "Failed"), Look.Hex("danger")),
        AgentTurnEnd.Stopped => (Loc.T("已停止", "Stopped"), UI.Tertiary),
        AgentTurnEnd.Unknown => (Loc.T("结果未知", "Ending unknown"), UI.Tertiary),
        _ => SessionWord(session.State is AgentState.Done or AgentState.Idle or AgentState.Ended ? AgentState.Working : session.State)
    };

    // A length of time in whole minutes: "不到 1 分钟", "9 分钟", "1 小时 5 分钟", and from a day on "3 天 4 小时".
    private static string Minutes(TimeSpan span)
    {
        if (span < TimeSpan.FromMinutes(1)) return Loc.T("不到 1 分钟", "under a minute");
        if (span < TimeSpan.FromHours(1)) return Loc.T($"{(int)span.TotalMinutes} 分钟", $"{(int)span.TotalMinutes} min");
        if (span < TimeSpan.FromDays(1)) return Loc.T($"{(int)span.TotalHours} 小时 {span.Minutes} 分钟", $"{(int)span.TotalHours} h {span.Minutes} min");
        return Loc.T($"{(int)span.TotalDays} 天 {span.Hours} 小时", $"{(int)span.TotalDays} d {span.Hours} h");
    }

    // What the focus's status line says on the right: how long it has waited, worked, or took.
    private string SessionMeta(AgentSession session, DateTimeOffset now) => session.State switch
    {
        AgentState.Approval or AgentState.Question => Loc.T("已等待 ", "Waiting for ") + Minutes(now - session.UpdatedAt),
        AgentState.Working => Loc.T("已运行 ", "Running for ") + Minutes(now - session.Since),
        AgentState.Done or AgentState.Idle or AgentState.Ended when session.Turns.Count > 0 && session.Turns[^1] is { End: AgentTurnEnd.Done, EndedAt: { } ended } => Loc.T("用时 ", "Took ") + Minutes(ended - session.Turns[^1].StartedAt),
        _ => ""
    };


    // How fast the model wrote in the session's last turn (AgentSpeedWatch), so far while it runs; null when nothing timed it.
    internal static AgentSpeed? SessionSpeed(AgentSession session) => session.Turns.Count > 0 ? session.Turns[^1].Speed : null;

    // The figures ticked in the settings for a turn of the session, null when there are none to show.
    private SessionFigures? FiguresOf(AgentSession session, AgentSpeed? speed, bool past = false, bool below = false)
        => SessionFigures.Create(AgentFigures.Of(Settings.AgentFiguresShown, speed, session, past), Settings.AgentFiguresTable, below);

    // The line over a session's name: its tool, the model that wrote the turn and how hard it was asked to think, its folder.
    internal static string SessionSource(AgentSession session, AgentSpeed? speed, bool past = false)
    {
        string? model = speed?.Model is { Length: > 0 } own ? own : past ? null : session.Model;
        // One effort beside two models would read as the second one's.
        if (model is not null && speed is { Model.Length: > 0, Effort.Length: > 0 } && !model.Contains(" / ", StringComparison.Ordinal)) model += " " + speed.Effort;
        return string.Join(" · ", new[] { session.Name, model, session.Project }.Where(part => !string.IsNullOrWhiteSpace(part)));
    }

    // Build the tooltip on opening. Show a dash when first-token timing is unavailable.
    private static void SpeedTip(FrameworkElement owner, AgentSpeed speed)
    {
        owner.ToolTip = "";
        owner.ToolTipOpening += (_, _) =>
        {
            if (owner.ToolTip is FrameworkElement) return;
            static string N(long n) => n.ToString("#,0", CultureInfo.InvariantCulture);
            var lines = new List<(string Name, string Figure)>();
            if (speed.Model is { Length: > 0 } model) lines.Add((Loc.T("模型", "Model"), model));
            if (speed.Input is { } input) lines.Add((Loc.T("输入", "Input"), N(input)));
            if (speed.CacheWrite is > 0 and { } write) lines.Add((Loc.T("缓存写入", "Cache write"), N(write)));
            if (speed.CacheRead is { } read) lines.Add((Loc.T("缓存读取", "Cache read"), N(read)));
            lines.Add((Loc.T("输出", "Output"), N(speed.Output)));
            lines.Add((AgentFigures.Name(AgentFigure.FirstToken),
                speed.AverageFirstTokenMs is { } first ? ShortDuration(first) : "—"));
            if (speed.Responses is { } responses) lines.Add((Loc.T("回应次数", "Responses"), N(responses)));
            if (speed.CostUsd is { } amount)
                lines.Add((Loc.T("预计费用", "Estimated cost"), amount is > 0 and < .0001m ? "<$0.0001" : "$" + amount.ToString("0.00##", CultureInfo.InvariantCulture)));
            var table = new Grid();
            table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            for (int i = 0; i < lines.Count; i++)
            {
                table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var name = new TextBlock { Text = lines[i].Name, Foreground = UI.Brush(UI.Secondary) };
                var figure = new TextBlock { Text = lines[i].Figure, Margin = new Thickness(16, 0, 0, 0), TextAlignment = TextAlignment.Right, MaxWidth = 280, TextWrapping = TextWrapping.Wrap };
                Grid.SetRow(name, i); Grid.SetRow(figure, i); Grid.SetColumn(figure, 1);
                table.Children.Add(name); table.Children.Add(figure);
            }
            owner.ToolTip = table;
        };
    }

    // The speed at the right end of a row's second line, drawn as that line is (the same font, size and line), so that both
    // stand on one baseline.
    internal static BrowserLabel SpeedLabel(AgentSpeed speed)
    {
        var label = new BrowserLabel
        {
            Text = speed.Text, FontFamily = UI.PanelFont, FontSize = 12, LineHeight = NoticeLines.RowPreviewLine, Foreground = UI.Brush(UI.Tertiary),
            TextWrapping = TextWrapping.NoWrap
        };
        SpeedTip(label, speed);
        return label;
    }

    private static string ShortDuration(double ms) => ms < 1000
        ? Loc.T($"{ms:0.##} 毫秒", $"{ms:0.##} ms") : Loc.T($"{ms / 1000:0.##} 秒", $"{ms / 1000:0.##} s");

    private static Border StatusDetail(string text) => StatusWords(AgendaDraw.Label(text, 11.5, UI.Tertiary), 20);

    private static TextBlock StatusAside(string aside)
    {
        var words = UI.Fixed(aside, 11.5, 20, UI.Tertiary);
        words.HorizontalAlignment = HorizontalAlignment.Right;
        return words;
    }

    // A session's time, at the right end of its status line.
    private static Border SessionAside(string aside)
    {
        var words = StatusDetail(aside);
        words.HorizontalAlignment = HorizontalAlignment.Right;
        return words;
    }

    private static string TurnTime(AgentTurn turn, DateTimeOffset now)
        => turn.EndedAt is { } ended ? Loc.T("用时 ", "took ") + Minutes(ended - turn.StartedAt) : Loc.T("已运行 ", "running for ") + Minutes(now - turn.StartedAt);

    private static string Clock(DateTimeOffset time, DateTimeOffset now)
    {
        var local = time.Here();
        return local.ToString(local.Date == now.Here().Date ? "HH:mm" : "MM-dd HH:mm", CultureInfo.InvariantCulture);
    }

    private static bool SameSessionDistro(string? a, string? b)
        => string.Equals(string.IsNullOrWhiteSpace(a) ? null : a.Trim(), string.IsNullOrWhiteSpace(b) ? null : b.Trim(), StringComparison.OrdinalIgnoreCase);

    private static bool MatchesSession(Notice notice, AgentSession session)
    {
        if (!string.IsNullOrEmpty(notice.AgentSessionKey))
            return string.Equals(notice.AgentSessionKey, session.Key, StringComparison.Ordinal);
        return session.Environment is BrimDeck.Protocol.AgentEnvironments.Windows or BrimDeck.Protocol.AgentEnvironments.Wsl
            && SameSessionDistro(notice.Distro, session.Distro)
            && (AgentKeys.Done(notice.ReplaceKey) ?? AgentKeys.Started(notice.ReplaceKey) ?? AgentKeys.Ask(notice.ReplaceKey)) is var (harness, id)
            && harness == session.Harness && id == session.Id;
    }

    // The session's active approval or question that the hub holds, while it waits and has not been handed back.
    private static Notice? AskOf(AgentSession session, NoticeCenter center)
        => AgentStacks.Waits(session) && !session.HandedBack && !session.IsReadOnly
            ? center.Hub.Notices.FirstOrDefault(n => (n.Awaited || n.SourcePresent)
                && AgentKeys.Ask(n.ReplaceKey) is not null && MatchesSession(n, session))
            : null;

    // ----- The focus of a session -----

    private FrameworkElement SessionColumn(Notice notice, AgentSession session, NoticeCenter center, DateTimeOffset now, bool allWords)
    {
        var turns = session.Turns;
        bool past = _turnsOf == SessionNoticeKey(session) && _turnShown > 0 && _turnShown < turns.Count;
        // Waiting for the user, its approval or its question with their buttons, under the session's name.
        if (!past && AskOf(session, center) is { } ask) return FocusColumn(ask, center, now, allWords, session);

        _focusScroll = null;
        var column = new Grid { Margin = FocusInset, ClipToBounds = false };
        var glow = NewGlow();
        PaintGlow(glow, notice);
        FitGlow(column, glow);
        _focusGlow = (glow, notice);
        column.Children.Add(glow);
        var stack = new DockPanel { LastChildFill = true };
        column.Children.Add(stack);

        var turn = past ? turns[^(1 + _turnShown)] : null;
        stack.Children.Add(SessionStatusLine(session, now, turn));
        stack.Children.Add(SessionHero(notice, session, center, turn));

        var buttons = SessionButtons(session, center);
        DockPanel.SetDock(buttons, System.Windows.Controls.Dock.Bottom); stack.Children.Add(buttons);

        // What the turn is about, the same for the current turn and an earlier one: its prompt, and once it finished or was stopped,
        // what it said last. A prompt no hook told and the transcript did not give (the turn began before BrimDeck saw the
        // session) is left out.
        var words = new StackPanel { Margin = new Thickness(0, 0, 0, WordsFadeHeight) };
        void Words(string label, string text, double gap = 0)
        {
            var head = UI.Fixed(label, 11.5, 16, UI.Tertiary); head.Margin = new Thickness(0, gap, 0, 4); words.Children.Add(head);
            words.Children.Add(SelectableWords(text, 13, 21, UI.Primary, line: false));
        }
        // The turn's figures come first, whatever the width; the words after them scroll with them.
        if (FiguresOf(session, turn is null ? SessionSpeed(session) : turn.Speed, past) is { } figures) words.Children.Add(figures);
        int before = words.Children.Count;
        var shown = turn ?? (turns.Count > 0 ? turns[^1] : null);
        if (session.HandedBack)
            Words(Loc.T("等待原工具处理", "Waiting in tool"), Loc.T($"该审批已交回 {session.Name} 处理。", $"This request was handed back to {session.Name}."));
        // The current turn's prompt: the session's last words from its tool may be what it asks ("需要你选择"), not the prompt.
        string prompt = shown?.Prompt is { Length: > 0 } asked ? asked : turn is null ? session.Prompt : "";
        bool ended = turn is not null ? turn.End != AgentTurnEnd.Running : session.State is AgentState.Done or AgentState.Failed or AgentState.Idle or AgentState.Ended;
        string reply = shown?.Reply is { Length: > 0 } said ? said : turn is null && ended ? (session.ErrorDetail ?? session.Message) : "";
        if (turn is null && session.State == AgentState.Started && prompt.Length == 0)
            words.Children.Add(SelectableWords(Loc.T("会话已开始，尚未收到指令。", "The session started; no prompt yet."), 13, 21, UI.Primary, line: false));
        if (prompt.Length > 0) Words(Loc.T("指令", "Prompt"), prompt, words.Children.Count > before ? 10 : 0);
        // What the turn is doing now, under what it was asked.
        if (session.ActiveTool is { Length: > 0 } toolName && turn is null && session.State is AgentState.Working or AgentState.Approval or AgentState.Question)
            Words(Loc.T("最近操作", "Latest action"), string.IsNullOrWhiteSpace(session.ToolSummary) ? toolName : session.ToolSummary, words.Children.Count > before ? 10 : 0);
        if (ended)
        {
            bool stopped = shown?.End == AgentTurnEnd.Stopped;
            // A turn picked from the session's history is judged by its own end; the current one by the session's state too.
            bool failedTurn = turn is not null ? turn.End == AgentTurnEnd.Failed : shown?.End == AgentTurnEnd.Failed || session.State == AgentState.Failed;
            string label = failedTurn ? Loc.T("错误信息", "Error") : stopped ? Loc.T("停止前的回复", "Last reply before it stopped") : Loc.T("回复", "Reply");
            Words(label, reply.Length > 0 ? reply : stopped ? Loc.T("这一轮在回复前被停止。", "The turn was stopped before any reply.")
                : shown?.End == AgentTurnEnd.Unknown ? Loc.T("这一轮没有报告结束，结果未知。", "The turn never reported its end.") : Loc.T("这一轮没有回复。", "No reply in this turn."), words.Children.Count > before ? 12 : 0);
        }
        var scroll = new ScrollViewer { Content = words, Margin = new Thickness(0, 14, 0, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false, PanningMode = PanningMode.VerticalOnly, Background = Brushes.Transparent };
        _focusScroll = PassWheel(Glide(scroll));
        NoticeFade.Foot(scroll, WordsFadeHeight);
        stack.Children.Add(scroll);
        return column;
    }

    // A dot and words beside it on one line, both centred in its height: the words by their letters as drawn (AgendaDraw.Label),
    // since the panel font's Chinese sits about 1 DIP low in its line box, which left the dot above the words' middle.
    internal static StackPanel DotWords(string text, double size, double height, string dot, string color, double gap, FontWeight? weight = null)
        => DotWords(StatusWords(AgendaDraw.Label(text, size, color, weight), height), dot, gap);

    private static StackPanel DotWords(FrameworkElement words, string dot, double gap)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        line.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = UI.Brush(dot), Margin = new Thickness(0, 0, gap, 0), VerticalAlignment = VerticalAlignment.Center });
        line.Children.Add(words);
        return line;
    }

    // Centre all parts of the status line by the visible letters, including the smaller time and rate.
    private static Border StatusWords(InkCentredText words, double height)
    {
        var box = new Border { Height = height, Child = words, VerticalAlignment = VerticalAlignment.Center };
        words.FitHeight(box, height);
        return box;
    }

    internal static string SessionUpdated(TimeSpan age)
    {
        if (age < TimeSpan.FromMinutes(1)) return Loc.T("刚刚更新", "Updated just now");
        if (age < TimeSpan.FromHours(1)) return Loc.T($"{age.Minutes} 分钟前更新", $"Updated {age.Minutes} min ago");
        if (age < TimeSpan.FromDays(1)) return Loc.T($"{age.Hours} 小时前更新", $"Updated {age.Hours} h ago");
        return Loc.T($"{age.Days} 天前更新", $"Updated {age.Days} d ago");
    }

    private DockPanel SessionStatusLine(AgentSession session, DateTimeOffset now, AgentTurn? past = null)
    {
        var meta = new DockPanel { Height = 20 };
        DockPanel.SetDock(meta, System.Windows.Controls.Dock.Top);
        var (status, color) = past is null ? SessionWord(session) : TurnWord(past, session);
        // Keep the baseline fixed when the state changes between short labels such as 运行中 and 待批准.
        var state = DotWords(new InkCentredText(UI.Centered(status, 12, color, FontWeights.SemiBold))
            { Band = 20, VerticalAlignment = VerticalAlignment.Top }, color, 6);
        if (past is not null)
        {
            meta.Children.Add(state);
            string start = Clock(past.StartedAt, now);
            meta.Children.Add(SessionAside(Loc.T($"{start} 开始 · ", $"Started {start} · ") + TurnTime(past, now)));
            return meta;
        }

        var right = SessionAside(SessionMeta(session, now));
        // A report can move UpdatedAt without changing the session's state or rebuilding the focus.
        string key = session.Key;
        string Updated(DateTimeOffset at) => " · " + SessionUpdated(at - (_app.Agents?.Find(key) ?? session).UpdatedAt);
        var label = AgendaDraw.Label(Updated(now), 11.5, UI.Tertiary);
        var updated = StatusWords(label, 20);
        var updatedText = label.Text;
        updated.Margin = new Thickness(0, 0, 8, 0);
        _focusTimes.Add(at =>
        {
            string text = Updated(at);
            if (updatedText.Text != text) updatedText.Text = text;
        });
        // Keep the elapsed time visible before the last update when space is tight.
        var left = new DroppingLine { ReserveFor = right };
        left.Children.Add(state);
        left.Children.Add(updated);
        meta.Children.Add(left);
        meta.Children.Add(right);
        return meta;
    }

    // The tool's icon as the cover, the tool with its model and the folder (past: of that turn), and the session's name.
    private Grid SessionHero(Notice notice, AgentSession session, NoticeCenter center, AgentTurn? past)
    {
        var hero = new Grid { Margin = new Thickness(0, 12, 0, 0), Background = Brushes.Transparent };
        DockPanel.SetDock(hero, System.Windows.Controls.Dock.Top);
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        hero.ColumnDefinitions.Add(new ColumnDefinition());
        var cover = new Viewbox { Width = 56, Height = 56, Stretch = Stretch.Uniform, Child = NoticePlate(notice, 56), VerticalAlignment = VerticalAlignment.Center };
        hero.Children.Add(cover);
        var who = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(who, 1); hero.Children.Add(who);
        who.Children.Add(TrimmedLine(SelectableWords(SessionSource(session, past is null ? SessionSpeed(session) : past.Speed, past is not null), 12, 17, UI.Secondary, line: true)));
        var title = SelectableWords(session.Shown, 19, 25, UI.Primary, line: true, FontWeights.SemiBold);
        title.Margin = new Thickness(0, 2, 0, 0);
        who.Children.Add(TrimmedLine(title));
        hero.SizeChanged += (_, e) =>
        {
            if (!e.WidthChanged) return;
            bool narrow = e.NewSize.Width < HeroNarrow;
            cover.Width = cover.Height = narrow ? 40 : 56;
            who.Margin = new Thickness(narrow ? 10 : 14, 0, 0, 0);
        };
        return hero;
    }

    private NoticeButtons SessionButtons(AgentSession session, NoticeCenter center)
    {
        var row = new NoticeButtons { Margin = new Thickness(0, 12, 0, 0) };
        row.Children.Add(SessionDeleteButton(session, center));
        row.Children.Add(TurnsButton(session));
        row.Children.Add(PinSessionButton(session));
        row.Children.Add(MuteSessionButton(session));
        if (AgentWindows.Host(session) is { } host) AddSessionWindowButton(row, session, host);
        return row;
    }

    private static void AddSessionWindowButton(NoticeButtons row, AgentSession session, string host)
    {
        string app = ProcessAncestry.DisplayName(host);
        string name = Loc.T($"打开 {app}", $"Open {app}");
        Button? button = null;
        button = PillButton(name, name, async () =>
        {
            var windows = new Native.AppWindowSystem();
            if (AgentWindows.TryFocus(session, windows, Native.AppWindowSystem.WindowTitle)) return;
            // The foreground change may complete after the click returns to the dispatcher.
            if (windows.RequestedWindow != 0)
            {
                await Task.Delay(180);
                if (windows.IsRequestedWindowActive) return;
            }
            if (button?.Content is not Border face) return;
            string failure = Loc.T("无法打开窗口", "Can't open window");
            var label = face.Child as InkCentredText;
            ToolTip? tip = null;
            if (label is not null) label.Text.Text = failure;
            else if (button.IsVisible) tip = new ToolTip { Content = failure, PlacementTarget = button, IsOpen = true };
            AutomationProperties.SetName(button, failure);
            await Task.Delay(2200);
            if (tip is not null) tip.IsOpen = false;
            if (label is not null) label.Text.Text = name;
            AutomationProperties.SetName(button, name);
        }, primary: true);
        row.MainLast = true;
        CompactToOpenIcon(row, button, name);
        row.Children.Add(button);
    }

    private Button PinSessionButton(AgentSession session)
    {
        string tip = session.Pinned ? Loc.T("取消置顶", "Unpin session") : Loc.T("置顶会话", "Pin session");
        var button = PillButton(session.Pinned ? Loc.T("已置顶", "Pinned") : Loc.T("置顶", "Pin"), tip, () =>
        {
            _app.Agents?.SetPinned(session, !session.Pinned);
            if (!UpdateNoticeRows()) RenderNotices();
        }, fill: session.Pinned ? UI.FillSelected : null);
        button.Margin = new Thickness(0);
        return button;
    }

    private Button MuteSessionButton(AgentSession session)
    {
        string tip = session.Muted ? Loc.T("取消静音", "Unmute session") : Loc.T("静音此会话", "Mute session");
        var button = PillButton(session.Muted ? Loc.T("已静音", "Muted") : Loc.T("静音", "Mute"), tip, () =>
        {
            _app.Agents?.SetMuted(session, !session.Muted);
            if (!UpdateNoticeRows()) RenderNotices();
        }, fill: session.Muted ? UI.FillSelected : null);
        button.Margin = new Thickness(0);
        return button;
    }

    // Delete, the same in every state of a session: it takes the session off the list with the notices of its moments (an
    // approval or a question it waits on is handed back to the tool, which asks in its own window). Its next report brings it back.
    private Button SessionDeleteButton(AgentSession session, NoticeCenter center)
    {
        string name = Loc.T("从列表中删除这个会话", "Delete this session from the list");
        var delete = GlyphPill("", name, () => ForgetSession(session, center));
        delete.Margin = new Thickness(0);
        return delete;
    }

    // The clock: lists the session's turns in place of the notices, or the notices again.
    private Button TurnsButton(AgentSession session)
    {
        string key = SessionNoticeKey(session);
        bool on = _turnsOf == key;
        string name = on ? Loc.T("返回列表", "Back to the list") : Loc.T("查看各轮记录", "Show the turns");
        var button = PillButton("", name, () => { _turnsOf = on ? null : key; _turnShown = 0; RenderNotices(); }, fill: on ? UI.FillSelected : null);
        var face = (Border)button.Content;
        face.Child = new BrowserLabel { Text = "", FontFamily = NoticeIconFont, FontSize = 13, Foreground = UI.Brush(UI.Primary), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        face.Padding = new Thickness(0); button.Width = 32; button.ToolTip = name;
        if (on) AutomationProperties.SetItemStatus(button, Loc.T("已打开", "On"));
        return button;
    }

    // Takes the session off the page with the notices of its moments that the hub keeps; an approval or a question it waits on is
    // deleted too, which hands it back to the tool.
    private void ForgetSession(AgentSession session, NoticeCenter center)
    {
        // A hook that waits for the answer hears that it was dismissed, and the tool asks in its own window.
        center.CloseAsk(AgentKeys.For(session.Harness, session.Id), distro: session.Distro, sessionKey: session.Key);
        center.Delete(SessionHookNotices(session, center.Hub.Notices).ToList());
        _app.Agents?.Forget(session);
        _noticeFocus = null; _turnsOf = null; _turnShown = 0;
        if (!UpdateNoticeRows()) RenderNotices();
    }

    // The notices of a session's moments that the hub keeps (its approvals, questions, starts and finished turns).
    private static IEnumerable<Notice> SessionHookNotices(AgentSession session, IEnumerable<Notice> notices)
        => notices.Where(notice => MatchesSession(notice, session));

    // ----- The list's head and the turns -----

    // The state chosen in the head of "Agent" (a SessionRank from 0 to 3), or none. "Agent" then lists only the sessions in it, not
    // the agents' notices of no session; it lasts in memory, as "未读" does.
    private int? _sessionRank;

    private bool StatesChosen => _noticeFamily == NoticeFamily.Agents && _sessionRank is not null;

    private bool ShownRank(AgentSession session) => _sessionRank is not { } rank || SessionRank(session) == rank;

    // The states counted in the head, in their order (SessionRank) and colors.
    private (string Text, string Color) RankWord(int rank) => rank switch
    {
        0 => (Loc.T("待处理", "waiting"), WaitColor),
        1 => (AgentStateName(AgentState.Failed), Look.Hex("danger")),
        2 => (AgentStateName(AgentState.Working), WorkColor),
        3 => (AgentStateName(AgentState.Done), CallColor),
        _ => (AgentStateName(AgentState.Idle), UI.Tertiary)
    };

    // What the list says when a chosen state has no session to list.
    private string NoSessionsIn(int rank, bool unread)
    {
        string text = RankWord(rank).Text;
        return unread ? Loc.T($"没有未读的{text}会话", $"No unread {text.ToLowerInvariant()} sessions") : Loc.T($"没有{text}的会话", $"No {text.ToLowerInvariant()} sessions");
    }

    private string _sessionCounts = "";

    private static string SessionCounts(IEnumerable<AgentSession> sessions) =>
        string.Join(',', sessions.GroupBy(SessionRank).OrderBy(g => g.Key).Select(g => (g.Key, g.Count())));

    private void RefreshSessionSummary(ICollection<AgentSession> sessions)
    {
        if (_pageScroll?.Parent is not DockPanel column || _listReveal is not { } reveal || _sessionCounts == SessionCounts(sessions)) return;
        if (reveal.Summary is { } old) column.Children.Remove(old);
        reveal.Summary = sessions.Count > 0 ? SessionSummary(sessions) : null;
        if (reveal.Summary != null) column.Children.Insert(column.Children.Count - 1, reveal.Summary);
        else _sessionCounts = "";
    }

    // Under the head of "Agent": how many sessions are in each state, in the states' colors; only states that have any, and the
    // one chosen. A click on a state lists only its sessions, a click on it again all of them; the chosen one keeps the selected
    // fill, as "未读" does. The words keep their place: each state's fill reaches 4 beyond them on each side.
    private FrameworkElement SessionSummary(IEnumerable<AgentSession> sessions)
    {
        var line = new WrapPanel { Margin = new Thickness(-4, 2, 0, 0) };
        DockPanel.SetDock(line, System.Windows.Controls.Dock.Top);
        var all = sessions.ToList();
        _sessionCounts = SessionCounts(all);
        var spoken = new List<string>();
        for (int rank = 0; rank <= 4; rank++)
        {
            int count = all.Count(s => SessionRank(s) == rank);
            bool on = _sessionRank == rank;
            if (count == 0 && !on) continue;
            var (text, color) = RankWord(rank);
            string words = $"{count} {text}";
            var item = DotWords(words, 11, 16, color, on ? Look.Primary : UI.Secondary, 4);
            var face = new SmoothBorder { CornerRadius = new CornerRadius(5), Padding = new Thickness(4, 1, 4, 1), Background = on ? UI.Brush(Look.FillSelected) : Brushes.Transparent, Child = item };
            var button = new Button { Content = face, Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 2, 0), FocusVisualStyle = (Style)Application.Current.FindResource("PanelKeyboardFocus"), Template = NoticeButtonTemplate };
            Feel(button, (over, down) => face.Background = down ? UI.Brush(Look.Hex("pressed")) : on ? UI.Brush(Look.FillSelected) : over ? UI.Brush(Look.Hex("hover")) : Brushes.Transparent);
            int chosen = rank;
            button.Click += (_, _) => { _shownFilter = null; ChangeNoticeList(() => _sessionRank = on ? null : chosen); };
            if (rank == 4)
                button.ToolTip = Loc.T("已完成超过 10 分钟、运行中超过 30 分钟无响应，以及已停止或尚未收到指令的会话。超过 24 小时无响应后不再计入。",
                    "Finished over 10 minutes ago, silent for 30 minutes while working, stopped, or not prompted yet. After 24 hours of silence it is no longer counted.");
            AutomationProperties.SetName(button, words);
            if (on) AutomationProperties.SetItemStatus(button, Loc.T("已选中", "Selected"));
            line.Children.Add(button);
            spoken.Add(words);
        }
        AutomationProperties.SetName(line, string.Join(", ", spoken));
        return line;
    }

    // The session's turns in place of the notices: back to the list, how many turns and their time together, then a row a turn,
    // the newest first, with its prompt, when it started, how it ended and how long it took. A row puts its turn in the focus.
    private FrameworkElement TurnsColumn(AgentSession session, DateTimeOffset now)
    {
        var column = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        // The hairline between it and the focus can be dragged (NoticeListDivider).
        var border = new Border { Padding = ListInset, Child = new Grid { Children = { column, NoticeListDivider() } } };
        var turns = session.Turns;
        var head = new DroppingLine { Height = 22 };
        DockPanel.SetDock(head, System.Windows.Controls.Dock.Top); column.Children.Add(head);
        string backName = Loc.T("返回会话列表", "Back to the sessions");
        var back = IconToggle("", backName, () => { _turnsOf = null; _turnShown = 0; RenderNotices(); });
        back.Margin = new Thickness(-6, 0, 2, 0);
        head.Children.Add(back);
        head.Children.Add(UI.Fixed(Loc.T($"{turns.Count} 轮", Loc.Count(turns.Count, "turn", "turns")), 15, 20, UI.Primary, FontWeights.SemiBold));
        var total = TimeSpan.FromTicks(turns.Sum(t => ((t.EndedAt ?? now) - t.StartedAt).Ticks));
        var sum = UI.Fixed(Loc.T("合计 ", "") + Minutes(total) + Loc.T("", " in all"), 11.5, 20, UI.Tertiary);
        sum.Margin = new Thickness(8, 0, 0, 0);
        head.Children.Add(sum);
        // The total counts each turn from its start to its end; the time between turns is left out. After it, how long ago the
        // session's first turn began, which may be days; left out where the column is too narrow for it whole.
        var first = turns.Count > 0 && turns[0].StartedAt < session.StartedAt ? turns[0].StartedAt : session.StartedAt;
        head.Children.Add(UI.Fixed(Loc.T(" · 距第一轮开始 ", " · started ") + Minutes(now - first) + Loc.T("", " ago"), 11.5, 20, UI.Tertiary));

        if (turns.Count == 0)
        {
            var none = UI.Fixed(Loc.T("还没有记录到完整的一轮", "No turn recorded yet"), 12, 18, UI.Tertiary);
            none.Margin = new Thickness(0, NoticeListGap + 6, 0, 0);
            none.VerticalAlignment = VerticalAlignment.Top;
            column.Children.Add(none);
            return border;
        }
        // Newest first. The list realizes only the visible turns and a few on either side.
        var visible = new HashSet<FrameworkElement>();
        var list = new ShelfRowList(item =>
        {
            int index = (int)item;
            var row = TurnRow(turns[^(1 + index)], session, index, now);
            if (index == turns.Count - 1) row.Margin = new Thickness(0, 0, 0, FadeHeight);
            visible.Add(row);
            return row;
        }, (_, row) => visible.Remove(row))
        { ItemsSource = Enumerable.Range(0, turns.Count).ToArray(), Margin = new Thickness(-8, NoticeListGap, 0, 0) };
        list.Viewer.PanningMode = PanningMode.VerticalOnly;
        _pageScroll = PassWheel(Glide(list.Viewer));
        NoticeFade.Rows(list.Viewer, list, FadeHeight, visible);
        column.Children.Add(list);
        return border;
    }

    private FrameworkElement TurnRow(AgentTurn turn, AgentSession session, int index, DateTimeOffset now)
    {
        bool selected = index == _turnShown;
        var row = new SmoothBorder { CornerRadius = new CornerRadius(PanelTheme.Corner(10)), Padding = new Thickness(8, 7, 8, 7), Cursor = Cursors.Hand };
        var texts = new NoticeRowTexts();
        row.Child = texts;
        var prompt = UI.Fixed(turn.Prompt.Length > 0 ? turn.Prompt : Loc.T("（没有收到指令）", "(no prompt received)"), 12.5, NoticeLines.RowTitleLine, UI.Primary, FontWeights.SemiBold);
        prompt.TextTrimming = TextTrimming.CharacterEllipsis;
        texts.Children.Add(prompt);
        var when = UI.Fixed(Clock(turn.StartedAt, now), 11, NoticeLines.RowTitleLine, UI.Tertiary);
        texts.Children.Add(when);
        var (word, color) = TurnWord(turn, session);
        var second = new BrowserLabel { FontFamily = UI.PanelFont, FontSize = 12, LineHeight = NoticeLines.RowPreviewLine, Foreground = UI.Brush(UI.Secondary), TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
        second.Inlines.Add(new System.Windows.Documents.Run(word) { Foreground = UI.Brush(color) });
        second.Inlines.Add(new System.Windows.Documents.Run(" · " + TurnTime(turn, now)));
        texts.Children.Add(second);
        // How fast the model wrote in the turn, under its time.
        var rate = turn.Speed is { } speed ? SpeedLabel(speed) : null;
        if (rate is not null) texts.Children.Add(rate);
        bool over = false, down = false;
        void Paint()
        {
            string? fill = down ? "pressed" : selected ? "fillSelected" : over ? "hover" : null;
            row.Background = UI.Brush(fill is null ? "Transparent" : PanelTheme.Hex(fill));
            when.Foreground = UI.Brush(fill is null ? UI.Tertiary : UI.Secondary);
            rate?.Foreground = UI.Brush(fill is null ? UI.Tertiary : UI.Secondary);
            BrowserLabel.RefreshBackground(texts);
        }
        Paint();
        void Pick() { if (_turnShown == index) return; _turnShown = index; RenderNotices(); }
        row.MouseEnter += (_, _) => { over = true; Paint(); };
        row.MouseLeave += (_, _) => { over = false; down = false; Paint(); };
        row.PreviewMouseLeftButtonDown += (_, _) => { down = true; Paint(); };
        row.MouseLeftButtonUp += (_, e) => { down = false; Paint(); Pick(); e.Handled = true; };
        row.Focusable = true;
        row.FocusVisualStyle = (Style)Application.Current.FindResource("PanelRowKeyboardFocus");
        row.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space && e.OriginalSource == row) { Pick(); e.Handled = true; } };
        AutomationProperties.SetName(row, turn.Prompt + ", " + word + ", " + TurnTime(turn, now) + (turn.Speed is { } said ? ", " + said.Text : ""));
        return row;
    }
}
