using System.Globalization;
using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

// The figures of a turn that a session's focus on the notices page can show, each ticked in the settings
// (DeckSettings.AgentFiguresShown).
public enum AgentFigure
{
    TurnCost, SessionCost,
    Input, CacheWrite, CacheRead, CacheHits, Output, Thinking, AverageThinking,
    Speed, Responses, Generating, FirstToken, ThinkingTime
}

public enum AgentFigureKind { Cost, Tokens, Response }

// One figure as shown: its number, null when the tool's records do not hold it, and the unit after it. OfSession: it counts the
// whole session, not the turn.
public readonly record struct AgentFigureValue(AgentFigure Figure, string? Number, string Unit = "", bool OfSession = false)
{
    public string Text => Number is null ? AgentFigures.Missing : Number + Unit;
    public string Name => AgentFigures.Name(Figure, OfSession);
}

public static class AgentFigures
{
    public const string Missing = "—";

    // The one order of the figures, by kind: the settings page lists them so and the notices page shows the ticked ones so.
    public static IReadOnlyList<(AgentFigureKind Kind, IReadOnlyList<AgentFigure> Figures)> Kinds { get; } =
    [
        (AgentFigureKind.Cost, [AgentFigure.TurnCost, AgentFigure.SessionCost]),
        (AgentFigureKind.Tokens, [AgentFigure.Input, AgentFigure.CacheWrite, AgentFigure.CacheRead, AgentFigure.CacheHits, AgentFigure.Output, AgentFigure.Thinking, AgentFigure.AverageThinking]),
        (AgentFigureKind.Response, [AgentFigure.Speed, AgentFigure.Responses, AgentFigure.Generating, AgentFigure.FirstToken, AgentFigure.ThinkingTime])
    ];

    public static IReadOnlyList<AgentFigure> Order { get; } = [.. Kinds.SelectMany(kind => kind.Figures)];

    public static IReadOnlyList<AgentFigure> Default { get; } =
        [AgentFigure.TurnCost, AgentFigure.Input, AgentFigure.CacheWrite, AgentFigure.CacheRead, AgentFigure.CacheHits, AgentFigure.Output, AgentFigure.Speed, AgentFigure.Responses];

    // The known ones, each once, in the order above. None at all is a choice too: nothing is shown then.
    public static List<AgentFigure> Normalize(IEnumerable<AgentFigure>? shown)
    {
        var chosen = (shown ?? Default).ToHashSet();
        return [.. Order.Where(chosen.Contains)];
    }

    public static string KindName(AgentFigureKind kind) => kind switch
    {
        AgentFigureKind.Cost => Loc.T("费用", "Cost"),
        AgentFigureKind.Tokens => Loc.T("Token", "Tokens"),
        _ => Loc.T("响应", "Response")
    };

    public static string Name(AgentFigure figure, bool ofSession = false) => figure switch
    {
        AgentFigure.TurnCost => ofSession ? Name(AgentFigure.SessionCost) : Loc.T("本轮预计费用", "Turn cost"),
        AgentFigure.SessionCost => Loc.T("会话累计费用", "Session cost"),
        AgentFigure.Input => ofSession ? Loc.T("会话输入", "Session input") : Loc.T("输入", "Input"),
        AgentFigure.CacheWrite => Loc.T("缓存写入", "Cache write"),
        AgentFigure.CacheRead => Loc.T("缓存读取", "Cache read"),
        AgentFigure.CacheHits => Loc.T("缓存命中率", "Cache hits"),
        AgentFigure.Output => ofSession ? Loc.T("会话输出", "Session output") : Loc.T("输出", "Output"),
        AgentFigure.Thinking => Loc.T("总思考长度", "Total thinking"),
        AgentFigure.AverageThinking => Loc.T("平均思考长度", "Avg. thinking"),
        AgentFigure.Speed => Loc.T("速度", "Speed"),
        AgentFigure.Responses => Loc.T("回应次数", "Responses"),
        AgentFigure.Generating => Loc.T("生成用时", "Generating"),
        AgentFigure.FirstToken => Loc.T("首 Token 时间", "First token time"),
        _ => Loc.T("平均思考时间", "Avg. think time")
    };

    // What the session has cost: as its tool reported it, else its turns' costs together. Null when a turn has no price: a part
    // is never given as the whole. A turn that ended or still runs without one finished response has none to count.
    public static decimal? SessionCost(AgentSession session)
    {
        if (session.CostUsd is >= 0 and < 1e20 and { } reported) return (decimal)reported;
        decimal sum = 0;
        bool any = false;
        foreach (var turn in session.Turns)
        {
            if (turn.Speed is null && turn.End is AgentTurnEnd.Running or AgentTurnEnd.Stopped or AgentTurnEnd.Failed) continue;
            if (turn.Speed?.CostUsd is not { } cost) return null;
            try { sum += cost; } catch (OverflowException) { return null; }
            any = true;
        }
        return any ? sum : null;
    }

    // The ticked figures of a turn, in the order above; a figure the tool's records do not hold keeps its place without a number.
    // past: an earlier turn of the session, whose totals say nothing about it. A tool that reports only the whole session's totals
    // has them in the turn's places. A turn without a finished response keeps the places while the session's others have figures,
    // so that they do not go and come back with each prompt. Empty when nothing is ticked, or nothing at all is known.
    public static IReadOnlyList<AgentFigureValue> Of(IEnumerable<AgentFigure> shown, AgentSpeed? speed, AgentSession session, bool past = false)
    {
        bool byTurn = speed is not null || session.Turns.Any(turn => turn.Speed is not null);
        if (!byTurn && (past || session is { TokenInput: null, TokenOutput: null, CostUsd: null })) return [];
        var ticked = Normalize(shown);
        var values = new List<AgentFigureValue>(ticked.Count);
        foreach (var figure in ticked)
            values.Add(byTurn ? OfTurn(figure, speed, session)
                : figure switch
                {
                    AgentFigure.TurnCost when !ticked.Contains(AgentFigure.SessionCost) => new(figure, Money(SessionCost(session)), OfSession: true),
                    AgentFigure.SessionCost => new(figure, Money(SessionCost(session))),
                    AgentFigure.Input => new(figure, Count(session.TokenInput), OfSession: true),
                    AgentFigure.Output => new(figure, Count(session.TokenOutput), OfSession: true),
                    _ => new(figure, null)
                });
        return values;
    }

    private static AgentFigureValue OfTurn(AgentFigure figure, AgentSpeed? speed, AgentSession session)
    {
        if (figure == AgentFigure.SessionCost) return new(figure, Money(SessionCost(session)));
        if (speed is null) return new(figure, null);
        switch (figure)
        {
            case AgentFigure.TurnCost: return new(figure, Money(speed.CostUsd));
            case AgentFigure.Input: return new(figure, Count(speed.Input));
            case AgentFigure.CacheWrite: return new(figure, Count(speed.CacheWrite));
            case AgentFigure.CacheRead: return new(figure, Count(speed.CacheRead));
            case AgentFigure.CacheHits: return new(figure, Hits(speed), "%");
            case AgentFigure.Output: return new(figure, Count(speed.Output));
            case AgentFigure.Thinking: return new(figure, Count(speed.Thinking?.Tokens));
            case AgentFigure.AverageThinking: return new(figure, Count(speed.Thinking?.AverageTokens is { } average ? (long)Math.Round(average) : null));
            case AgentFigure.Speed:
                string rate = speed.Text;
                int space = rate.IndexOf(' ');
                return new(figure, rate[..space], rate[space..]);
            case AgentFigure.Responses: return new(figure, Count(speed.Responses));
            case AgentFigure.Generating: return Time(figure, speed.GenerationMs);
            case AgentFigure.FirstToken: return Time(figure, speed.AverageFirstTokenMs);
            default: return Time(figure, speed.Thinking?.AverageMs);
        }
    }

    private static string? Count(long? n) => n?.ToString("#,0", CultureInfo.InvariantCulture);

    private static string? Money(decimal? amount) => amount is not { } usd ? null
        : usd is > 0 and < .0001m ? "<$0.0001" : "$" + usd.ToString(usd >= .01m || usd == 0 ? "#,0.00" : "0.00##", CultureInfo.InvariantCulture);

    // The part of everything the model read that came from the cache, rounded down: 100% only when all of it did. Not known without
    // the new input; a tool that counts no cache writes has them in it.
    private static string? Hits(AgentSpeed speed)
    {
        if (speed is not { CacheRead: { } read, Input: { } input }) return null;
        long all = input + (speed.CacheWrite ?? 0) + read;
        return all > 0 ? (Math.Floor(read * 1000.0 / all) / 10).ToString("0.0", CultureInfo.InvariantCulture) : null;
    }

    // "820 ms", "1.8 s", "1,385 s".
    private static AgentFigureValue Time(AgentFigure figure, double? ms) => ms switch
    {
        null => new(figure, null),
        < 999.5 => new(figure, Math.Round(ms.Value).ToString("0", CultureInfo.InvariantCulture), Loc.T(" 毫秒", " ms")),
        _ => new(figure, (ms.Value / 1000).ToString(ms < 999_950 ? "0.0" : "#,0", CultureInfo.InvariantCulture), Loc.T(" 秒", " s"))
    };
}
