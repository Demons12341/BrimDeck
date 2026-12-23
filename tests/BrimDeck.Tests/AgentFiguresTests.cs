using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Protocol;

// The figures of a turn in a session's focus on the notices page, and the settings that choose them (AgentFigures).
internal static class AgentFiguresTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);

    private static AgentTurn Turn(AgentSpeed? speed, AgentTurnEnd end = AgentTurnEnd.Done) => new("p", At, end == AgentTurnEnd.Running ? null : At.AddMinutes(1), end, "") { Speed = speed };

    private static AgentSession Session(params AgentTurn[] turns)
    {
        var sessions = new AgentSessions();
        sessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "s", State = "working", Title = "p" }, At);
        return sessions.All[0] with { Turns = turns };
    }

    public static void Run(Action<string, bool> check)
    {
        string language = Loc.Language;
        try
        {
            Loc.Use(Loc.Chinese);
            var full = new AgentSpeed(302, 359331, 44434763, 143739, 1385078, 145) { CostUsd = 14.6376m, Timing = new(300_000, null, 145), Thinking = new(54000, 103, 612743) };
            static string Shown(IEnumerable<AgentFigure> figures, AgentSpeed? speed, AgentSession session, bool past = false)
                => string.Join("|", AgentFigures.Of(figures, speed, session, past).Select(value => value.Name + "=" + value.Text));

            check("AgentFigures: every figure is in one kind once, and they show in that order however they were ticked",
                AgentFigures.Order.Count == Enum.GetValues<AgentFigure>().Length && AgentFigures.Order.Distinct().Count() == AgentFigures.Order.Count
                && AgentFigures.Of(AgentFigures.Order.Reverse(), full, Session(Turn(full))).Select(value => value.Figure).SequenceEqual(AgentFigures.Order)
                && Shown(AgentFigures.Order, full, Session(Turn(full))) == "本轮预计费用=$14.64|会话累计费用=$14.64|输入=302|缓存写入=359,331|缓存读取=44,434,763|缓存命中率=99.1%|输出=143,739|总思考长度=54,000|平均思考长度=524|"
                    + "速度=104 tok/s|回应次数=145|生成用时=1,385 秒|首 Token 时间=2.1 秒|平均思考时间=5.9 秒");

            // What the records do not hold is a dash in its place; a counted zero is a zero.
            var bare = new AgentSpeed(null, null, null, 10, 1000, null);
            check("AgentFigures: a figure not recorded is a dash in its place, a zero stays a zero",
                Shown(AgentFigures.Order, bare, Session(Turn(bare))) == "本轮预计费用=—|会话累计费用=—|输入=—|缓存写入=—|缓存读取=—|缓存命中率=—|输出=10|总思考长度=—|平均思考长度=—|速度=10 tok/s|回应次数=—|生成用时=1.0 秒|首 Token 时间=—|平均思考时间=—"
                && Shown([AgentFigure.CacheWrite, AgentFigure.CacheRead, AgentFigure.CacheHits, AgentFigure.Thinking, AgentFigure.AverageThinking, AgentFigure.TurnCost],
                    new(10, 0, 0, 10, 1000, 1) { Thinking = new(0, 0), CostUsd = 0 }, Session()) == "本轮预计费用=$0.00|缓存写入=0|缓存读取=0|缓存命中率=0.0%|总思考长度=0|平均思考长度=—"
                && Shown([AgentFigure.CacheHits], new(0, 0, 0, 10, 1000, 1), Session()) == "缓存命中率=—"
                && Shown([AgentFigure.CacheHits], new(1, 0, 999_999, 10, 1000, 1), Session()) == "缓存命中率=99.9%"
                && Shown([AgentFigure.CacheHits], new(1, null, 3, 10, 1000, 1), Session()) == "缓存命中率=75.0%"
                && Shown([AgentFigure.CacheHits], new(null, null, 500, 10, 1000, 1), Session()) == "缓存命中率=—");

            // A tool that reports only the session's totals; nothing known, or nothing ticked, shows nothing.
            var totals = Session(Turn(null)) with { TokenInput = 14924, TokenOutput = 2851, CostUsd = .0412 };
            check("AgentFigures: a session's totals stand in the turn's places under their own names, never for an earlier turn",
                Shown(AgentFigures.Default, null, totals) == "会话累计费用=$0.04|会话输入=14,924|缓存写入=—|缓存读取=—|缓存命中率=—|会话输出=2,851|速度=—|回应次数=—"
                && Shown([AgentFigure.TurnCost, AgentFigure.SessionCost], null, totals) == "本轮预计费用=—|会话累计费用=$0.04"
                && Shown(AgentFigures.Default, null, totals, past: true) == "" && Shown(AgentFigures.Default, null, Session(Turn(null))) == ""
                && Shown([], full, Session(Turn(full))) == "");

            // A new turn has no response yet: the places stay, with what the session has cost so far.
            var next = Session(Turn(full), Turn(null, AgentTurnEnd.Running)) with { TokenInput = 5 };
            check("AgentFigures: a turn without a finished response keeps the places while another turn has figures",
                Shown([AgentFigure.TurnCost, AgentFigure.SessionCost, AgentFigure.Input], null, next) == "本轮预计费用=—|会话累计费用=$14.64|输入=—"
                && Shown([AgentFigure.Input], null, next, past: true) == "输入=—" && Shown([], null, next) == "");

            // A tool's own records give the whole session each time: more tokens without a price leave the old price behind.
            var local = new AgentSessions();
            AgentSession Local(long input, double? cost, string source = AgentSourceKinds.LocalState)
            {
                local.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "cline", AppName = "Cline", Session = "c", State = "working", Title = "p", SourceKind = source, TokenInput = input, CostUsd = cost }, At);
                return local.All[0];
            }
            check("AgentSessions: a session's cost goes once its records count more without a price",
                Local(10, .5).CostUsd == .5 && Local(10, null).CostUsd == .5 && Local(50, null) is { CostUsd: null, TokenInput: 50 });

            AgentSpeed Costs(decimal? cost) => full with { CostUsd = cost };
            check("AgentFigures: the session's cost is the reported one, else all its turns' together, never a part of them",
                AgentFigures.SessionCost(Session(Turn(Costs(1m)), Turn(Costs(.5m)))) == 1.5m
                && AgentFigures.SessionCost(Session(Turn(Costs(1m)), Turn(null, AgentTurnEnd.Stopped), Turn(null, AgentTurnEnd.Running))) == 1m
                && AgentFigures.SessionCost(Session(Turn(null)) with { CostUsd = 2 }) == 2m
                && AgentFigures.SessionCost(Session(Turn(null), Turn(Costs(1m)))) is null && AgentFigures.SessionCost(Session(Turn(Costs(null)), Turn(Costs(1m)))) is null
                && AgentFigures.SessionCost(Session(Turn(null, AgentTurnEnd.Running))) is null);

            string Cost(decimal cost) => Shown([AgentFigure.TurnCost], Costs(cost), Session())[7..];
            string First(double ms) => Shown([AgentFigure.FirstToken], full with { Timing = new(ms, null, 1) }, Session())[11..];
            check("AgentFigures: small costs keep their digits, times under a second are in milliseconds",
                Cost(.00005m) == "<$0.0001" && Cost(.0042m) == "$0.0042" && Cost(.01m) == "$0.01" && Cost(1234.5m) == "$1,234.50"
                && First(999.4) == "999 毫秒" && First(999.5) == "1.0 秒" && First(9078) == "9.1 秒");

            // The settings: eight figures as cells by default; none ticked is kept; unknown and repeated ones are dropped.
            var defaults = new DeckSettings();
            var none = SettingsMigrations.Read("""{"AgentFiguresShown":[],"AgentFiguresTable":true}""");
            none.Normalize();
            var odd = new DeckSettings { AgentFiguresShown = [AgentFigure.Speed, (AgentFigure)99, AgentFigure.TurnCost, AgentFigure.Speed] };
            odd.Normalize();
            var copy = odd.Copy();
            copy.AgentFiguresShown.Clear();
            check("Settings: the session figures' default, none at all, their one order, and a copy of its own",
                defaults.AgentFiguresShown.SequenceEqual(AgentFigures.Default) && AgentFigures.Normalize(AgentFigures.Default).SequenceEqual(AgentFigures.Default) && !defaults.AgentFiguresTable
                && none.AgentFiguresShown.Count == 0 && none.AgentFiguresTable
                && odd.AgentFiguresShown.SequenceEqual([AgentFigure.TurnCost, AgentFigure.Speed])
                && !Profiles.IsProfileKey(nameof(DeckSettings.AgentFiguresShown)) && !Profiles.IsProfileKey(nameof(DeckSettings.AgentFiguresTable)));
        }
        finally { Loc.Use(language); }
    }
}
