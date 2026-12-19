using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

public static class AgentTurnUsage
{
    // A new prompt may arrive between the final response and the next poll. The previous
    // turn has its own id, so late records can still be applied to it. Cap the window at
    // its end: the normal settling allowance would also pick up the next turn's responses.
    public static AgentSpeed? CatchUp(IEnumerable<TimedResponse> timed, AgentTurn previous, DateTimeOffset? before,
        DateTimeOffset now, Pricing prices, string harness)
    {
        if (previous.EndedAt is not { } end || now - end >= TranscriptSpeed.TurnSettle
            || previous.SpeedSource is not (null or AgentSourceKinds.Transcript)) return null;
        var old = previous.Speed;
        var updated = Measure(timed.Where(r => r.End <= end), previous, before, now, prices, harness);
        if (updated is null || old is null) return updated;
        // A restarted reader may see only the tail of a long transcript.
        if (updated.Output < old.Output || updated.Responses < old.Responses) return null;
        return updated.Responses > old.Responses || updated.Output > old.Output
            || (updated.Timing?.Samples ?? 0) > (old.Timing?.Samples ?? 0)
            || old.Timing?.StreamMs is null && updated.Timing?.StreamMs is not null ? updated : null;
    }

    // Price the same requests as the speed counter, separately for tiers, model changes and off-peak prices.
    // Never present a partial sum as the price of the whole turn.
    public static AgentSpeed? Measure(IEnumerable<TimedResponse> timed, AgentTurn turn, DateTimeOffset? before,
        DateTimeOffset now, Pricing prices, string harness)
    {
        var rows = TranscriptSpeed.InTurn(timed, turn.StartedAt, turn.EndedAt, before, now).ToList();
        if (TranscriptSpeed.Of(rows) is not { } speed) return null;
        var models = new List<string>();
        decimal? total = 0;
        foreach (var r in rows)
        {
            string model = r.Model?.Trim() ?? "";
            if (model.Length is > 0 and <= 128 && !model.Any(char.IsControl) && !models.Contains(model)) models.Add(model);
            if (total is null) continue;
            try
            {
                // Codex includes cache writes in input. The existing speed counter reports them separately as well.
                long input = harness == "codex" ? Math.Max(0, r.Input - r.CacheWrite) : r.Input;
                var entry = new TokenEntry("", r.End, model, input, r.CacheRead, r.CacheWrite - r.CacheWriteHour,
                    r.CacheWriteHour, r.Output, r.ReportedCostUsd) { Fast = r.Fast };
                total += r.ReportedCostUsd is >= 0 ? r.ReportedCostUsd : model.Length == 0 ? null : prices.Estimate(entry);
            }
            catch (OverflowException) { total = null; }
        }
        string names = string.Join(" / ", models);
        return speed with { Model = names.Length is > 0 and <= 256 ? names : null, CostUsd = total };
    }
}
