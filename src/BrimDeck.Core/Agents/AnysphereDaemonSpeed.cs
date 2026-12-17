using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

// Model output speed from Anysphere's shared agent-host-daemon log (<GROK_HOME or ~/.grok>\agent-host-daemon\daemon.log,
// DesktopAgents.GrokDaemon). Used by Cursor (managed-local turns with shared_daemon ON) and Grok Bot's local daemon log source
// (DesktopAgentLogs). The log format is the tool's own and promised by nobody; verified on Cursor 3.32.25 and 3.34.8 (2026-12-16):
//   - "Selected Agent Host turn runtime" maps generationUUID to conversationId (the session id reported by Cursor hooks and
//     DesktopAgentTurns). Each subagent runs under its own conversationId and generationUUID.
//   - "INFO  Running step" (UTC ISO-8601 timestamp) is followed by "RunInference invocation=<generationUUID>-<step>-<tag>".
//   - "DEBUG Setting token details for client token ring" (UTC ISO-8601 timestamp) logs per-response usage:
//     inputTokens (includes cacheReadTokens and cacheWriteTokens; inputTokens + outputTokens == usedTokens),
//     outputTokens (includes reasoning), cacheReadTokens and cacheWriteTokens.
//   - Because the token ring line carries no conversationId or invocation id, any overlapping in-flight inferences (such as
//     parallel background subagents or concurrent sessions) are marked ambiguous and skipped until no inference is in flight.
public static class AnysphereDaemonSpeed
{
    public static ISpeedFeed? Open(SpeedTarget target, SpeedPlaces places, DateTimeOffset now)
    {
        if (!Guid.TryParseExact(target.Session, "D", out _)) return null;
        string file = Path.Combine(DesktopAgents.GrokDaemon(places.Paths), "daemon.log");
        return TranscriptFeed.Open(file, new AnysphereDaemonLineSpeed(target.Session));
    }
}

public sealed partial class AnysphereDaemonLineSpeed(string session) : ILineSpeed
{
    private const int MaxGenerations = 2000;

    [GeneratedRegex(@"RunInference invocation=([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})-", RegexOptions.CultureInvariant)]
    private static partial Regex InvocationRegex();
    [GeneratedRegex(@"conversationId:\s*""([0-9a-fA-F-]{36})""", RegexOptions.CultureInvariant)]
    private static partial Regex MetaConvRegex();
    [GeneratedRegex(@"generationUUID:\s*""([0-9a-fA-F-]{36})""", RegexOptions.CultureInvariant)]
    private static partial Regex MetaGenRegex();
    [GeneratedRegex(@"ctx=agent_host\.([0-9a-fA-F-]{36})\.([0-9a-fA-F-]{36})/", RegexOptions.CultureInvariant)]
    private static partial Regex CtxIdsRegex();
    [GeneratedRegex(@"(?:turnId|originalRequestId)[""\s:]+([0-9a-fA-F-]{36})", RegexOptions.CultureInvariant)]
    private static partial Regex TurnIdRegex();

    private readonly string _session = session;
    private readonly Dictionary<string, string> _genToConv = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _genOrder = new();
    private readonly List<DateTimeOffset> _pendingSteps = [];
    private readonly List<(DateTimeOffset? Start, string Gen, string? Conv)> _inFlight = [];
    private readonly List<TimedResponse> _responses = [];
    private bool _ambiguous;

    public void Add(string line)
    {
        if (line.Length < 16) return;

        if (line.Contains("agent-host-daemon: process title", StringComparison.Ordinal))
        {
            _pendingSteps.Clear();
            _inFlight.Clear();
            _ambiguous = false;
            return;
        }

        if (line.Contains("Selected Agent Host turn runtime", StringComparison.Ordinal))
        {
            ParseTurnRouting(line);
            return;
        }

        if (line.Contains("INFO  Running step meta=", StringComparison.Ordinal))
        {
            if (LeadingTime(line) is { } time)
            {
                PruneStale(time);
                _pendingSteps.Add(time);
            }
            return;
        }

        if (line.Contains("RunInference invocation=", StringComparison.Ordinal))
        {
            var match = InvocationRegex().Match(line);
            if (!match.Success) return;
            string gen = match.Groups[1].Value;
            DateTimeOffset? start = null;
            if (_pendingSteps.Count == 1) start = _pendingSteps[0];
            else if (_pendingSteps.Count > 1) _ambiguous = true;
            _pendingSteps.Clear();

            _genToConv.TryGetValue(gen, out string? conv);
            _inFlight.Add((start, gen, conv));
            if (_inFlight.Count > 1) _ambiguous = true;
            return;
        }

        if (line.Contains("Setting token details for client token ring meta=", StringComparison.Ordinal))
        {
            if (LeadingTime(line) is not { } end) return;
            if (_inFlight.Count == 1 && !_ambiguous)
            {
                var (start, _, conv) = _inFlight[0];
                _inFlight.Clear();
                if (conv is not null && string.Equals(conv, _session, StringComparison.OrdinalIgnoreCase)
                    && start is { } s && end >= s && end - s <= TranscriptSpeed.Longest
                    && TryParseTokens(line, out long input, out long cw, out long cr, out long output))
                {
                    _responses.Add(new TimedResponse(s, end, input, cw, cr, output));
                    if (_responses.Count > TranscriptSpeed.Kept)
                        _responses.RemoveRange(0, _responses.Count - TranscriptSpeed.Kept);
                }
            }
            else
            {
                if (_inFlight.Count > 0) _inFlight.RemoveAt(0);
                if (_inFlight.Count == 0) _ambiguous = false;
            }
            return;
        }

        if (line.Contains("Agent host turn failed", StringComparison.Ordinal)
            || line.Contains("Error not retryable", StringComparison.Ordinal))
        {
            var match = TurnIdRegex().Match(line);
            if (match.Success)
            {
                string id = match.Groups[1].Value;
                _inFlight.RemoveAll(item => string.Equals(item.Gen, id, StringComparison.OrdinalIgnoreCase));
                if (_inFlight.Count == 0) { _ambiguous = false; _pendingSteps.Clear(); }
            }
        }
    }

    public IEnumerable<TimedResponse> Timed() => _responses;

    private void ParseTurnRouting(string line)
    {
        if (line.StartsWith("@anysphere/agent-host:turn-routing: Selected Agent Host turn runtime {", StringComparison.Ordinal))
        {
            int brace = line.IndexOf('{');
            if (brace < 0) return;
            try
            {
                using var doc = JsonDocument.Parse(line[brace..]);
                var root = doc.RootElement;
                string gen = root.Get("generationUUID").Text();
                string conv = root.Get("conversationId").Text();
                if (gen.Length == 36 && conv.Length == 36) RememberGen(gen, conv);
            }
            catch (JsonException) { }
            return;
        }

        var ctx = CtxIdsRegex().Match(line);
        if (ctx.Success)
        {
            RememberGen(ctx.Groups[2].Value, ctx.Groups[1].Value);
            return;
        }
        var mc = MetaConvRegex().Match(line);
        var mg = MetaGenRegex().Match(line);
        if (mc.Success && mg.Success) RememberGen(mg.Groups[1].Value, mc.Groups[1].Value);
    }

    private void RememberGen(string gen, string conv)
    {
        if (!_genToConv.ContainsKey(gen)) _genOrder.Enqueue(gen);
        _genToConv[gen] = conv;
        while (_genOrder.Count > MaxGenerations)
            _genToConv.Remove(_genOrder.Dequeue());
    }

    private void PruneStale(DateTimeOffset now)
    {
        _pendingSteps.RemoveAll(t => now - t > TimeSpan.FromSeconds(30) || t > now + TimeSpan.FromMinutes(1));
        int before = _inFlight.Count;
        _inFlight.RemoveAll(item => item.Start is { } s && (now - s > TranscriptSpeed.Longest || s > now + TimeSpan.FromMinutes(1)));
        if (before > 0 && _inFlight.Count == 0) _ambiguous = false;
    }

    private static DateTimeOffset? LeadingTime(string line)
    {
        int space = line.IndexOf(' ');
        if (space is < 20 or > 40) return null;
        return DateTimeOffset.TryParse(line.AsSpan(0, space), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dt) ? dt : null;
    }

    private static bool TryParseTokens(string line, out long inputNet, out long cw, out long cr, out long output)
    {
        inputNet = cw = cr = output = 0;
        int meta = line.IndexOf("meta={", StringComparison.Ordinal);
        if (meta < 0) return false;
        var span = line.AsSpan(meta);
        if (!TryField(span, "inputTokens:", out long input) || !TryField(span, "outputTokens:", out output) || output <= 0)
            return false;
        TryField(span, "cacheReadTokens:", out cr);
        TryField(span, "cacheWriteTokens:", out cw);
        // inputTokens includes cached reads (and cache writes when present).
        inputNet = Math.Max(0, input - cr - cw);
        return true;
    }

    private static bool TryField(ReadOnlySpan<char> span, ReadOnlySpan<char> key, out long value)
    {
        value = 0;
        int at = span.IndexOf(key, StringComparison.Ordinal);
        if (at < 0) return false;
        var rest = span[(at + key.Length)..].TrimStart();
        int len = 0;
        while (len < rest.Length && char.IsAsciiDigit(rest[len])) len++;
        if (len == 0 || !long.TryParse(rest[..len], NumberStyles.Integer, CultureInfo.InvariantCulture, out long n)) return false;
        value = Math.Clamp(n, 0, 1_000_000_000_000);
        return true;
    }
}
