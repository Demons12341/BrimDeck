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
    private readonly Dictionary<string, (Notice Notice, string Look)> _sessionNotices = new(StringComparer.Ordinal);
    // The mixed list holds each session at the time it was first listed.
    private readonly Dictionary<string, long> _sessionPlaces = new(StringComparer.Ordinal);
    // The session whose turns the list shows in place of the notices, and the turn in the focus (0: the newest).
    private string? _turnsOf;
    private int _turnShown;
    private bool _sessionsSubscribed;
    // Last jump failure feedback for the focused session, shown inline when target window is no longer available.
    private (string SessionKey, string Message)? _jumpFeedback;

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
    private Dictionary<string, AgentSession> PageSessions()
    {
        var sessions = new Dictionary<string, AgentSession>(StringComparer.Ordinal);
        if (_app.Agents is { } agents && Settings.NoticesEnabled)
            foreach (var session in agents.All) sessions[SessionNoticeKey(session)] = session;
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
    {
        string key = SessionNoticeKey(session);
        var state = session.State;
        bool privacy = Settings.AgentPrivacyMode;
        string shownTitle = AgentPrivacy.SafeSessionTitle(session.Shown, session.Name, session.Project, privacy);
        string safeProject = AgentPrivacy.SafeProject(session.Project, privacy);
        string envBadge = session.Identity.EnvironmentBadge;
        string hostLabel = AgentPrivacy.SanitizeForDiagnostics(BrimDeck.Protocol.ProcessAncestry.DisplayName(session.HostApp));
        string contextText = string.Join(" · ", new[] { safeProject, envBadge, hostLabel, session.IsReadOnly ? Loc.T("只读", "Read-only") : "", session.Pinned ? Loc.T("置顶", "Pinned") : "" }.Where(x => !string.IsNullOrWhiteSpace(x)));
        string look = string.Join('\u0001', shownTitle, session.Name, contextText, state, session.UpdatedAt.UtcTicks, session.Since.UtcTicks,
            session.Prompt, session.Message, session.Turns.Count, session.Turns.Count > 0 ? session.Turns[^1].End : AgentTurnEnd.Running,
            session.Icon, session.PendingAskCount, session.HandedBack, session.Pinned, session.Muted, session.ActiveTool, SessionSpeed(session)?.Text, session.Model, session.TokenInput, session.TokenOutput, session.CostUsd, privacy);
        if (_sessionNotices.TryGetValue(key, out var kept) && kept.Look == look) return kept.Notice;
        var notice = kept.Notice ?? new Notice { Id = key, ReplaceKey = key, InstanceKey = key, Origin = NoticeOrigin.Internal, Viewed = true, Category = NoticeCategory.Info };
        notice.AppKey = NoticeKeys.Cli(session.Distro, session.Name); notice.AppName = session.Name; notice.AppId = session.Harness;
        notice.Title = shownTitle; notice.Context = contextText; notice.Body = "";
        notice.IconRef = session.Icon ?? AgentIcons.Ref(session.Harness);
        notice.CreatedAt = session.StartedAt; notice.ReceivedAt = notice.UpdatedAt = session.UpdatedAt;
        notice.Revision++;
        _sessionNotices[key] = (notice, look);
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
            var notice = SessionNotice(session);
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

    // The speed's tooltip, built when it opens: the turn's tokens as the token statistics split them, how long the model took
    // and in how many responses, a name on the left and its figure on the right of each line. The cache write line is left out when it is 0 (Codex),
    // and a figure a reported speed left out (NoticeTurnSpeed) has no line.
    internal static void SpeedTip(FrameworkElement owner, AgentSpeed speed)
    {
        owner.ToolTip = "";
        owner.ToolTipOpening += (_, _) =>
        {
            if (owner.ToolTip is FrameworkElement) return;
            static string N(long n) => n.ToString("#,0", CultureInfo.InvariantCulture);
            var lines = new List<(string Name, string Figure)>();
            if (speed.Input is { } input) lines.Add((Loc.T("输入", "Input"), N(input)));
            if (speed.CacheWrite is > 0 and { } write) lines.Add((Loc.T("缓存写入", "Cache write"), N(write)));
            if (speed.CacheRead is { } read) lines.Add((Loc.T("缓存读取", "Cache read"), N(read)));
            lines.Add((Loc.T("输出", "Output"), N(speed.Output)));
            lines.Add((Loc.T("生成用时", "Generation time"), GenerationTime(TimeSpan.FromMilliseconds(speed.Millis))));
            if (speed.Responses is { } responses) lines.Add((Loc.T("回应次数", "Responses"), N(responses)));
            var table = new Grid();
            table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            for (int i = 0; i < lines.Count; i++)
            {
                table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var name = new TextBlock { Text = lines[i].Name, Foreground = UI.Brush(UI.Secondary) };
                var figure = new TextBlock { Text = lines[i].Figure, Margin = new Thickness(16, 0, 0, 0), TextAlignment = TextAlignment.Right };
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

    // "8 秒", "2 分 8 秒", "1 小时 3 分".
    private static string GenerationTime(TimeSpan span)
    {
        int seconds = (int)Math.Round(span.TotalSeconds);
        if (seconds < 60) return Loc.T($"{seconds} 秒", $"{seconds} s");
        if (seconds < 3600) return seconds % 60 == 0 ? Loc.T($"{seconds / 60} 分钟", $"{seconds / 60} min") : Loc.T($"{seconds / 60} 分 {seconds % 60} 秒", $"{seconds / 60} min {seconds % 60} s");
        return Loc.T($"{seconds / 3600} 小时 {seconds % 3600 / 60} 分", $"{seconds / 3600} h {seconds % 3600 / 60} min");
    }

    // The right of the focus's status line: how long the turn shown waited, worked or took, then its speed. Where the column
    // is too narrow for both, the speed is left out whole (the list still shows it). Hovering over the speed shows the turn's tokens.
    internal static FrameworkElement StatusAside(string aside, AgentSpeed? speed)
    {
        if (speed is null)
        {
            var only = UI.Fixed(aside, 11.5, 20, UI.Tertiary); only.HorizontalAlignment = HorizontalAlignment.Right;
            return only;
        }
        var line = new DroppingLine { Height = 20, HorizontalAlignment = HorizontalAlignment.Right };
        if (aside.Length > 0) line.Children.Add(UI.Fixed(aside, 11.5, 20, UI.Tertiary));
        var rate = UI.Fixed((aside.Length > 0 ? " · " : "") + Loc.T("本轮 " + speed.Text, speed.Text + " this turn"), 11.5, 20, UI.Tertiary);
        SpeedTip(rate, speed);
        line.Children.Add(rate);
        return line;
    }

    private static string TurnTime(AgentTurn turn, DateTimeOffset now)
        => turn.EndedAt is { } ended ? Loc.T("用时 ", "took ") + Minutes(ended - turn.StartedAt) : Loc.T("已运行 ", "running for ") + Minutes(now - turn.StartedAt);

    private static string Clock(DateTimeOffset time, DateTimeOffset now)
    {
        var local = time.ToLocalTime();
        return local.ToString(local.Date == now.ToLocalTime().Date ? "HH:mm" : "MM-dd HH:mm", CultureInfo.InvariantCulture);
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

    // The session's turns, the newest first.
    private static List<AgentTurn> TurnsOf(AgentSession session) => [.. session.Turns.Reverse()];

    // ----- The focus of a session -----

    private FrameworkElement SessionColumn(Notice notice, AgentSession session, NoticeCenter center, DateTimeOffset now, bool allWords)
    {
        var turns = TurnsOf(session);
        bool past = _turnsOf == SessionNoticeKey(session) && _turnShown > 0 && _turnShown < turns.Count;
        // Waiting for the user, its approval or its question with their buttons, under the session's name.
        if (!past && AskOf(session, center) is { } ask) return FocusColumn(ask, center, now, allWords, session);

        _focusScroll = null;
        var column = new Grid { Margin = new Thickness(0, 4, 20, 0), ClipToBounds = false };
        var glow = new Border { Height = 300, Margin = new Thickness(-60, -64, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
        PaintGlow(glow, notice);
        FitGlow(column, glow);
        _focusGlow = (glow, notice);
        column.Children.Add(glow);
        var stack = new DockPanel { LastChildFill = true };
        column.Children.Add(stack);

        var turn = past ? turns[_turnShown] : null;
        var (status, color) = turn is not null ? TurnWord(turn, session) : SessionWord(session);
        string aside = turn is not null ? Loc.T($"{Clock(turn.StartedAt, now)} 开始 · ", $"Started {Clock(turn.StartedAt, now)} · ") + TurnTime(turn, now) : SessionMeta(session, now);
        stack.Children.Add(StatusLine(status, color, aside, turn is not null ? turn.Speed : SessionSpeed(session)));
        stack.Children.Add(SessionHero(notice, session, center, null));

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
        var shown = turn ?? (turns.Count > 0 ? turns[0] : null);
        bool privacy = Settings.AgentPrivacyMode;
        if (_jumpFeedback is { } fb && fb.SessionKey == session.Key)
            Words(Loc.T("窗口跳转", "Window jump"), fb.Message);
        if (session.HandedBack)
            Words(Loc.T("等待原工具处理", "Waiting in tool"), Loc.T($"该审批已交回 {session.Name} 处理，可点击下方按钮切回原窗口。", $"This request was handed back to {session.Name}. Use the jump button below to return to its window."));
        if (session.IsReadOnly && AgentStacks.Waits(session))
            Words(Loc.T("只读观测", "Read-only"), Loc.T($"当前来源为只读扩展状态，请在 {session.Name} 窗口内确认操作。", $"Observed via read-only local state. Confirm this action directly in {session.Name}."));
        if (session.ActiveTool is { Length: > 0 } toolName && turn is null && session.State is AgentState.Working or AgentState.Approval or AgentState.Question)
        {
            string summary = AgentPrivacy.MaskIfPrivate(session.ToolSummary, privacy, toolName);
            Words(Loc.T("当前工具", "Active tool"), summary);
        }
        var metaChips = BuildTelemetrySummary(session);
        if (metaChips.Length > 0 && turn is null)
            Words(Loc.T("用量与关联", "Telemetry"), metaChips, words.Children.Count > 0 ? 8 : 0);
        // The current turn's prompt: the session's last words from its tool may be what it asks ("需要你选择"), not the prompt.
        string rawPrompt = shown?.Prompt is { Length: > 0 } asked ? asked : turn is null ? session.Prompt : "";
        string prompt = AgentPrivacy.MaskIfPrivate(rawPrompt, privacy, rawPrompt.Length > 0 ? Loc.T("（已开启隐私脱敏）", "(Redacted by privacy mode)") : "");
        bool ended = turn is not null ? turn.End != AgentTurnEnd.Running : session.State is AgentState.Done or AgentState.Failed or AgentState.Idle or AgentState.Ended;
        string rawReply = shown?.Reply is { Length: > 0 } said ? said : turn is null && ended ? (session.ErrorDetail ?? session.Message) : "";
        string reply = AgentPrivacy.MaskIfPrivate(rawReply, privacy, rawReply.Length > 0 ? Loc.T("（已开启隐私脱敏）", "(Redacted by privacy mode)") : "");
        if (turn is null && session.State == AgentState.Started && prompt.Length == 0)
            words.Children.Add(SelectableWords(Loc.T("会话已开始，尚未收到指令。", "The session started; no prompt yet."), 13, 21, UI.Primary, line: false));
        if (prompt.Length > 0) Words(Loc.T("指令", "Prompt"), prompt, words.Children.Count > 0 ? 10 : 0);
        if (ended)
        {
            bool stopped = shown?.End == AgentTurnEnd.Stopped;
            // A turn picked from the session's history is judged by its own end; the current one by the session's state too.
            bool failedTurn = turn is not null ? turn.End == AgentTurnEnd.Failed : shown?.End == AgentTurnEnd.Failed || session.State == AgentState.Failed;
            string label = failedTurn ? Loc.T("错误信息", "Error") : stopped ? Loc.T("停止前的回复", "Last reply before it stopped") : Loc.T("回复", "Reply");
            Words(label, reply.Length > 0 ? reply : stopped ? Loc.T("这一轮在回复前被停止。", "The turn was stopped before any reply.")
                : shown?.End == AgentTurnEnd.Unknown ? Loc.T("这一轮没有报告结束，结果未知。", "The turn never reported its end.") : Loc.T("这一轮没有回复。", "No reply in this turn."), prompt.Length > 0 || words.Children.Count > 0 ? 12 : 0);
        }
        var scroll = new ScrollViewer { Content = words, Margin = new Thickness(0, 14, 0, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false, PanningMode = PanningMode.VerticalOnly, Background = Brushes.Transparent };
        _focusScroll = PassWheel(scroll);
        NoticeFade.Foot(scroll, WordsFadeHeight);
        stack.Children.Add(scroll);
        return column;
    }

    // A dot and words beside it on one line, both centred in its height: the words by their letters as drawn (AgendaDraw.Label),
    // since the panel font's Chinese sits about 1 DIP low in its line box, which left the dot above the words' middle.
    internal static StackPanel DotWords(string text, double size, double height, string dot, string color, double gap, FontWeight? weight = null)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        line.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = UI.Brush(dot), Margin = new Thickness(0, 0, gap, 0), VerticalAlignment = VerticalAlignment.Center });
        var words = AgendaDraw.Label(text, size, color, weight);
        var box = new Border { Height = height, Child = words, VerticalAlignment = VerticalAlignment.Center };
        words.FitHeight(box, height, text);
        line.Children.Add(box);
        return line;
    }

    // The status line of the focus: a dot and the state in its color, and on the right what goes with it.
    private static DockPanel StatusLine(string status, string color, string aside, AgentSpeed? speed)
    {
        var meta = new DockPanel { Height = 20 };
        DockPanel.SetDock(meta, System.Windows.Controls.Dock.Top);
        meta.Children.Add(DotWords(status, 12, 20, color, color, 6, FontWeights.SemiBold));
        meta.Children.Add(StatusAside(aside, speed));
        return meta;
    }

    // The tool's icon as the cover, the tool and the folder, the session's name, and (for an approval or a question) what it asks.
    private Grid SessionHero(Notice notice, AgentSession session, NoticeCenter center, string? asks)
    {
        var hero = new Grid { Margin = new Thickness(0, 12, 0, 0), Background = Brushes.Transparent };
        DockPanel.SetDock(hero, System.Windows.Controls.Dock.Top);
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        hero.ColumnDefinitions.Add(new ColumnDefinition());
        var cover = new Viewbox { Width = 56, Height = 56, Stretch = Stretch.Uniform, Child = NoticePlate(notice, 56), VerticalAlignment = VerticalAlignment.Center };
        hero.Children.Add(cover);
        var who = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(who, 1); hero.Children.Add(who);
        bool heroPrivacy = Settings.AgentPrivacyMode;
        string heroProject = AgentPrivacy.SafeProject(session.Project, heroPrivacy);
        who.Children.Add(TrimmedLine(SelectableWords(session.Name + (heroProject.Length > 0 ? " · " + heroProject : ""), 12, 17, UI.Secondary, line: true)));
        string heroTitle = AgentPrivacy.SafeSessionTitle(session.Shown, session.Name, session.Project, heroPrivacy);
        var title = SelectableWords(heroTitle, 19, 25, UI.Primary, line: true, FontWeights.SemiBold);
        title.Margin = new Thickness(0, 2, 0, 0);
        who.Children.Add(TrimmedLine(title));
        if (asks is { Length: > 0 }) { var line = SelectableWords(asks, 12, 17, UI.Tertiary, line: true); line.Margin = new Thickness(0, 2, 0, 0); who.Children.Add(TrimmedLine(line)); }
        hero.SizeChanged += (_, e) =>
        {
            if (!e.WidthChanged) return;
            bool narrow = e.NewSize.Width < HeroNarrow;
            cover.Width = cover.Height = narrow ? 40 : 56;
            who.Margin = new Thickness(narrow ? 10 : 14, 0, 0, 0);
        };
        return hero;
    }

    private string BuildTelemetrySummary(AgentSession session)
    {
        var parts = new List<string>();
        string env = session.Identity.EnvironmentBadge;
        if (env.Length > 0) parts.Add(env);
        string host = AgentPrivacy.SanitizeForDiagnostics(BrimDeck.Protocol.ProcessAncestry.DisplayName(session.HostApp));
        if (host.Length > 0) parts.Add(host);
        if (session.Model is { Length: > 0 } model)
        {
            string safeModel = AgentPrivacy.SanitizeForDiagnostics(model);
            if (safeModel.Length > 0) parts.Add(safeModel);
        }
        string tok = AgentUsageLinker.FormatTokens(session.TokenInput, session.TokenOutput);
        if (tok.Length > 0) parts.Add(tok);
        if (session.CostUsd is > 0 and var cost) parts.Add($"${cost:0.000}");
        var (rem, qLabel) = AgentUsageLinker.MatchProviderQuota(session, Snapshots, Settings);
        if (rem is { } pct)
            parts.Add(string.IsNullOrWhiteSpace(qLabel) ? Loc.T($"配额余 {pct:0}%", $"Quota {pct:0}% left") : $"{qLabel} {pct:0}%");
        if (_app.Agents is { } agents)
        {
            int children = agents.ChildrenOf(session.Key).Count;
            if (children > 0) parts.Add(Loc.T($"{children} 个子任务", $"{children} subagents"));
        }
        return string.Join(" · ", parts);
    }

    // The buttons of a session: delete, turns, pin, mute, and accurate jump-to-source window/IDE.
    private NoticeButtons SessionButtons(AgentSession session, NoticeCenter center)
    {
        var row = new NoticeButtons { Margin = new Thickness(0, 12, 0, 0) };
        row.Children.Add(SessionDeleteButton(session, center));
        row.Children.Add(TurnsButton(session));
        row.Children.Add(PinSessionButton(session));
        row.Children.Add(MuteSessionButton(session));
        if (session.HostHwnd is > 0 || session.HostPid is > 0 || !string.IsNullOrWhiteSpace(session.HostApp) || !string.IsNullOrWhiteSpace(session.WorkspacePath))
            row.Children.Add(JumpSessionButton(session));
        return row;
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

    private Button JumpSessionButton(AgentSession session)
    {
        string host = BrimDeck.Protocol.ProcessAncestry.DisplayName(session.HostApp);
        string label = host.Length > 0 ? Loc.T($"切回 {host}", $"Focus {host}") : Loc.T("切回原窗口", "Focus window");
        var button = PillButton(label, label, () =>
        {
            var res = BrimDeck.Native.AgentWindowActivator.TryJump(session);
            _jumpFeedback = res.Activated ? null : (session.Key, res.FailureReason ?? Loc.T("无法定位目标窗口。", "Could not focus target window."));
            RenderNotices();
        }, primary: session.HandedBack || session.IsReadOnly);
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
            var item = DotWords(words, 11, 16, color, on ? Look.Primary : Look.Secondary, 4);
            var face = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(4, 1, 4, 1), Background = on ? UI.Brush(Look.FillSelected) : Brushes.Transparent, Child = item };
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
        // The hairline on its left can be dragged (NoticeListDivider).
        var border = new Border { Padding = new Thickness(ListLead, 0, 0, 0), Child = new Grid { Children = { column, NoticeListDivider() } } };
        var turns = TurnsOf(session);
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
        var first = turns.Count > 0 && turns[^1].StartedAt < session.StartedAt ? turns[^1].StartedAt : session.StartedAt;
        head.Children.Add(UI.Fixed(Loc.T(" · 距第一轮开始 ", " · started ") + Minutes(now - first) + Loc.T("", " ago"), 11.5, 20, UI.Tertiary));

        var list = new StackPanel { Margin = new Thickness(0, 0, 0, FadeHeight) };
        for (int i = 0; i < turns.Count; i++) list.Children.Add(TurnRow(turns[i], session, i, now));
        if (turns.Count == 0)
        {
            var none = UI.Fixed(Loc.T("还没有记录到完整的一轮", "No turn recorded yet"), 12, 18, UI.Tertiary);
            none.Margin = new Thickness(8, 6, 0, 0); list.Children.Add(none);
        }
        var scroll = new ScrollViewer { Content = list, Margin = new Thickness(-8, NoticeListGap, 0, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, PanningMode = PanningMode.VerticalOnly };
        _pageScroll = PassWheel(scroll);
        NoticeFade.Rows(scroll, list, FadeHeight);
        column.Children.Add(scroll);
        return border;
    }

    private FrameworkElement TurnRow(AgentTurn turn, AgentSession session, int index, DateTimeOffset now)
    {
        bool selected = index == _turnShown;
        var row = new Border { CornerRadius = new CornerRadius(Look.Corner(10)), Padding = new Thickness(8, 7, 8, 7), Cursor = Cursors.Hand };
        var texts = new NoticeRowTexts();
        row.Child = texts;
        string displayPrompt = turn.Prompt.Length > 0
            ? AgentPrivacy.MaskIfPrivate(turn.Prompt, Settings.AgentPrivacyMode, Loc.T("（已开启隐私脱敏）", "(Redacted by privacy mode)"))
            : Loc.T("（没有收到指令）", "(no prompt received)");
        var prompt = UI.Fixed(displayPrompt, 12.5, NoticeLines.RowTitleLine, Look.Primary, FontWeights.SemiBold);
        prompt.TextTrimming = TextTrimming.CharacterEllipsis;
        texts.Children.Add(prompt);
        var when = UI.Fixed(Clock(turn.StartedAt, now), 11, NoticeLines.RowTitleLine, Look.Tertiary);
        texts.Children.Add(when);
        var (word, color) = TurnWord(turn, session);
        var second = new BrowserLabel { FontFamily = UI.PanelFont, FontSize = 12, LineHeight = NoticeLines.RowPreviewLine, Foreground = UI.Brush(Look.Secondary), TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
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
        AutomationProperties.SetName(row, displayPrompt + ", " + word + ", " + TurnTime(turn, now) + (turn.Speed is { } said ? ", " + said.Text : ""));
        return row;
    }
}
