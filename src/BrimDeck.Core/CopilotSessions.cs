using System.Text.Json;

namespace BrimDeck.Core;

// The Copilot app, CLI and VS Code's Copilot runtime all write session-state/<id>/events.jsonl.
// session.usage_record is per request. The checkpoint, shutdown and assistant message repeat parts of it.
internal sealed class CopilotSessions
{
    private sealed class Log
    {
        public long Offset, Length;
        public DateTime Modified;
        public readonly List<TokenEntry> Entries = [];
        public int Errors;
    }

    private readonly Dictionary<string, Log> _logs = new(StringComparer.OrdinalIgnoreCase);
    private static readonly byte[][] Keys = ["\"session.usage_record\""u8.ToArray()];

    public void Read(ProviderSnapshot snapshot, string home, DateTimeOffset start, DateTimeOffset now)
    {
        var root = Path.Combine(home, "session-state");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var scratch = new AppendedLines.Scratch();
        int errors = 0;
        try
        {
            var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            if (home.Length > 0 && Directory.Exists(root))
            {
                snapshot.UsageAvailable = true;
                foreach (var dir in Directory.EnumerateDirectories(root, "*", options))
                {
                    try
                    {
                        var file = new FileInfo(Path.Combine(dir, "events.jsonl"));
                        if (!file.Exists || file.LastWriteTimeUtc < start.UtcDateTime || file.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                        seen.Add(file.FullName);
                        if (!_logs.TryGetValue(file.FullName, out var log) || file.Length < log.Length ||
                            file.Length == log.Length && file.LastWriteTimeUtc != log.Modified)
                            _logs[file.FullName] = log = new Log();
                        if (file.Length != log.Length || file.LastWriteTimeUtc != log.Modified)
                        {
                            using var stream = SharedFile.Open(file.FullName);
                            AppendedLines.Read(stream, ref log.Offset, 65536, 1 << 20, Keys, line =>
                            {
                                if (line.Span.IndexOf(Keys[0]) < 0) return;
                                try
                                {
                                    using var doc = JsonDocument.Parse(line);
                                    if (Entry(doc.RootElement) is { } row) log.Entries.Add(row);
                                }
                                catch (JsonException) { log.Errors++; }
                            }, () => log.Errors++, scratch);
                            log.Length = file.Length;
                            log.Modified = file.LastWriteTimeUtc;
                        }
                        errors += log.Errors;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { errors++; }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { errors++; }
        foreach (var path in _logs.Keys.Where(p => !seen.Contains(p)).ToArray()) _logs.Remove(path);
        snapshot.Entries = _logs.Values.SelectMany(log => log.Entries).Where(e => e.Time >= start && e.Time <= now)
            .DistinctBy(e => e.Key).OrderBy(e => e.Time).ToList();
        snapshot.UsageComplete = errors == 0;
        snapshot.UsageNote = !snapshot.UsageAvailable
            ? Loc.T("未找到本机 Copilot 会话记录。", "No local Copilot sessions found.")
            : Loc.T($"本机 Copilot · {snapshot.Entries.Count} 次模型请求 · 仅统计含用量记录的请求，包含自定义模型",
                $"Local Copilot · {Loc.Count(snapshot.Entries.Count, "model request", "model requests")} · Only requests with usage records, including custom models");
        if (errors > 0) snapshot.UsageNote += Loc.T(" · 部分记录无法读取", " · Some records could not be read");
    }

    internal static TokenEntry? Entry(JsonElement e)
    {
        if (e.Get("type").Text() != "session.usage_record" || e.Get("timestamp").Date() is not { } time) return null;
        var u = e.Get("data").Get("usage");
        var accounting = u.Get("accounting");
        var key = u.Get("serviceRequestId").Text();
        if (key.Length == 0)
            key = accounting.Get("sourceSessionId").Text() is { Length: > 0 } source && accounting.Get("sequence").Number() is { } sequence
                ? $"{source}:{sequence}" : e.Get("id").Text();
        if (key.Length is 0 or > 256) return null;
        // Input includes cached tokens and output includes reasoning. Never add reasoning a second time.
        long input = u.Get("inputTokens").Count(), output = u.Get("outputTokens").Count();
        long read = u.Get("cacheReadTokens").Count(), write = u.Get("cacheWriteTokens").Count();
        if (input + output + read + write == 0) return null;
        string model = u.Get("model").Text();
        return new("copilot:" + key, time.ToLocalTime(), model.Length is > 0 and <= 128 ? model : "unknown",
            Math.Max(0, input - read - write), read, write, 0, output);
    }
}
