using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

// Older versions closed and reopened a turn at the very same instant at every PreInvocation.
// Reconcile those boundaries against native user inputs without reading the text of any message.
public static class AntigravityHistory
{
    private const int OldTurnLimit = 20;

    private static bool Joined(AgentTurn left, AgentTurn right) =>
        left.End == AgentTurnEnd.Done && left.EndedAt == right.StartedAt && left.Reply == ""
        && left.SpeedSource is null or AgentSourceKinds.Transcript && right.SpeedSource is null or AgentSourceKinds.Transcript;

    public static void Repair(List<AgentSession> sessions, IReadOnlyList<string> folders, IDesktopSources desktop)
    {
        for (int i = 0; i < sessions.Count; i++)
        {
            var s = sessions[i];
            if (s.Harness != AgentHookFormats.Antigravity || !s.Identity.IsDefaultLocal || !string.IsNullOrEmpty(s.Distro)
                || s.Turns is not { Count: > 0 } turns
                || !(turns.Zip(turns.Skip(1), Joined).Any(joined => joined) || turns.Any(t => t.Speed is { Timing: null }))
                || AntigravitySpeed.Find(s.Id, folders) is not { } file) continue;
            // USER_INPUT (14) provides the boundaries, PLANNER_RESPONSE (15) the generation times.
            var rows = desktop.QueryDatabase(file, "SELECT idx, step_type, hex(metadata) FROM steps WHERE step_type IN (14,15) AND status = 3 ORDER BY idx DESC LIMIT 4000");
            if (rows is null) continue;
            var feed = new AntigravitySpeed(file, desktop);
            foreach (var row in rows.Reverse())
            {
                if (row.Length < 3 || !long.TryParse(row[0], out long idx) || row[2] is not { } hex) continue;
                feed.Add(idx, row[1], hex);
            }
            feed.ReadTimings();
            sessions[i] = Rebuild(s, feed);
        }
    }

    private static AgentSession Rebuild(AgentSession session, AntigravitySpeed feed)
    {
        var turns = session.Turns;
        var repaired = new List<AgentTurn>();
        for (int first = 0; first < turns.Count; first++)
        {
            var turn = turns[first];
            repaired.Add(turn);
            bool queued = first > 0 && Joined(turns[first - 1], turn);
            if (!queued && (first + 1 == turns.Count || !Joined(turn, turns[first + 1])))
            {
                // A restart can leave the whole turn's speed paired with the time of a later hook.
                // Only move a saved start when the matching native input accounts for that exact speed.
                if (turn.Speed is { } saved && turn.SpeedSource == AgentSourceKinds.Transcript
                    && feed.Measure(turn, first == 0 ? null : turns[first - 1]) is { } measured
                    && saved.Output == measured.Speed.Output && saved.Millis == measured.Speed.Millis && saved.Responses == measured.Speed.Responses)
                    repaired[^1] = turn with { StartedAt = measured.StartedAt, Speed = saved with { Timing = measured.Speed.Timing ?? saved.Timing } };
                continue;
            }
            int input = feed.InputAt(turn.StartedAt);
            if (input < 0 || first > 0 && feed.InputAt(turns[first - 1].StartedAt) == input) continue;
            int last = first;
            while (last + 1 < turns.Count && Joined(turns[last], turns[last + 1])
                && turn.Prompt is { Length: > 0 } && turn.Prompt == turns[last + 1].Prompt
                && feed.InputAt(turns[last + 1].StartedAt) == input) last++;
            var responses = feed.Responses(input).ToList();
            if (TranscriptSpeed.Of(responses) is not { } speed) continue;
            var start = feed.Started(input);
            var end = turns[last].EndedAt;
            // If a queued input arrived before its hook, end the previous turn at its own last response.
            if (last + 1 < turns.Count && Joined(turns[last], turns[last + 1])
                && feed.InputAt(turns[last + 1].StartedAt) > input && responses[^1].End < end)
                end = responses[^1].End;
            repaired[^1] = turns[last] with { StartedAt = start, EndedAt = end, Speed = speed, SpeedSource = AgentSourceKinds.Transcript };

            // The old cap may have evicted the whole first turn. Its prompt and session start
            // survive separately, but a last response alone cannot tell us the Stop reason.
            if (first == 0 && input == 1 && turns.Count >= OldTurnLimit && session.FirstPrompt is { Length: > 0 }
                && session.StartedAt >= feed.Started(0) && session.StartedAt - feed.Started(0) <= TranscriptSpeed.TurnLead)
            {
                var earlier = feed.Responses(0).ToList();
                if (TranscriptSpeed.Of(earlier) is { } prior)
                    repaired.Insert(0, new AgentTurn(session.FirstPrompt, feed.Started(0), earlier[^1].End, AgentTurnEnd.Unknown, "")
                        { Speed = prior, SpeedSource = AgentSourceKinds.Transcript });
            }
            first = last;
        }
        return session with { Turns = repaired, Since = repaired[^1].End == AgentTurnEnd.Running ? repaired[^1].StartedAt : session.Since };
    }
}
