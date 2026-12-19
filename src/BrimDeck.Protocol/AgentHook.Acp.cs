using System.Text;
using System.Text.Json;

namespace BrimDeck.Protocol;

public static partial class AgentHook
{
    private static string AcpPrompt(JsonElement payload)
    {
        if (!payload.TryGetProperty("prompt", out var prompt) || prompt.ValueKind != JsonValueKind.Array)
            return OneLine(Text(payload, "prompt") ?? Text(payload, "text") ?? "", 200);

        var title = new StringBuilder();
        foreach (var block in prompt.EnumerateArray())
        {
            if (Text(block, "type") != "text" || Text(block, "text") is not { } part) continue;
            if (title.Length > 0) title.Append(' ');
            title.Append(Cut(part, 200));
            if (title.Length >= 200) break;
        }
        return OneLine(title.ToString(), 200);
    }

    // One copy of both directions of an ACP connection. Responses have neither a method nor, for
    // session/prompt, a session id. Only keep the fields needed until the matching response arrives.
    internal sealed class AcpStream(AgentHookCommand hook, bool chinese)
    {
        private sealed record Request(string? Session, string? Workspace);
        private readonly Dictionary<string, Request> _pending = new(StringComparer.Ordinal);
        private string T(string zh, string en) => chinese ? zh : en;

        public async IAsyncEnumerable<AgentHookPlan> ReadAsync(Stream stream, int limit)
        {
            // Apply the input limit per line. Discard an oversized line through its newline.
            using var line = new MemoryStream();
            var bytes = new byte[16384];
            bool skip = false;
            int count;
            while ((count = await stream.ReadAsync(bytes)) > 0)
            {
                int start = 0;
                while (start < count)
                {
                    int end = Array.IndexOf(bytes, (byte)'\n', start, count - start);
                    int length = (end < 0 ? count : end) - start;
                    if (line.Length + length > limit) skip = true;
                    if (!skip) line.Write(bytes, start, length);
                    if (end < 0) break;
                    if (!skip && Parse(line) is { } plan) yield return plan;
                    line.SetLength(0);
                    skip = false;
                    start = end + 1;
                }
            }
            if (!skip && Parse(line) is { } last) yield return last;
        }

        private AgentHookPlan? Parse(MemoryStream line)
        {
            if (line.Length == 0) return null;
            var json = line.GetBuffer().AsMemory(0, (int)line.Length);
            if (json.Span.StartsWith("\uFEFF"u8)) json = json[3..];
            try
            {
                using var doc = JsonDocument.Parse(json);
                var input = doc.RootElement;
                if (input.ValueKind != JsonValueKind.Object) return null;
                // Numeric and string ids belong to distinct requests.
                string? key = input.TryGetProperty("id", out var id) ? id.ValueKind switch
                {
                    JsonValueKind.String => "s:" + id.GetString(),
                    JsonValueKind.Number => "n:" + id.GetRawText(),
                    _ => null
                } : null;
                if (key is { Length: > 512 }) return null;
                if (key is not null && !input.TryGetProperty("method", out _)
                    && (input.TryGetProperty("result", out _) || input.TryGetProperty("error", out _)))
                    return Response(key, input);

                if (input.TryGetProperty("params", out var args) && args.ValueKind == JsonValueKind.Object)
                {
                    string? session = Text(args, "sessionId");
                    string? method = Text(input, "method");
                    if (session is not null && method is "session/cancel" or "session/close")
                    {
                        foreach (var old in _pending.Where(p => p.Value.Session == session).Select(p => p.Key).ToArray())
                            _pending.Remove(old);
                    }
                    if (key is not null && (method == "session/new" || method == "session/prompt" && session is { Length: <= NoticeProtocol.MaxField }))
                    {
                        if (_pending.Count >= 256) _pending.Remove(_pending.Keys.First());
                        string? workspace = WorkspaceRoot(args);
                        _pending[key] = new(method == "session/new" ? null : session, workspace is { Length: <= 4096 } ? workspace : null);
                    }
                }
                return Plan(hook.Format, hook.Id, hook.Name, input, chinese);
            }
            catch (JsonException) { return null; }
        }

        private AgentHookPlan? Response(string key, JsonElement input)
        {
            if (!_pending.TryGetValue(key, out var request)) return null;
            input.TryGetProperty("result", out var result);
            bool failed = input.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object;
            string? session = request.Session ?? Text(result, "sessionId");
            string? reason = Text(result, "stopReason");
            // A response in the other direction (e.g. a permission decision) may have the same id.
            if (!failed && (request.Session is null ? session is null : reason is null)) return null;
            _pending.Remove(key);
            if (session is null) return null;
            var scope = new Scope(hook.Format, hook.Id, hook.Name, session, ProjectFromWorkspace(request.Workspace), request.Workspace, null, T);
            if (failed) return scope.Finished(true, Text(error, "message") ?? T("ACP 会话错误", "ACP session error"));
            if (request.Session is null) return new() { Report = scope.State(AgentSessionStates.Started) };
            return reason switch
            {
                "end_turn" => scope.Finished(false, null),
                "cancelled" or "canceled" => new() { Report = scope.State(AgentSessionStates.Interrupted) },
                "refusal" => scope.Finished(true, T("助手拒绝继续执行。", "The agent refused to continue.")),
                "max_tokens" or "max_turn_requests" => new() { Report = scope.State(AgentSessionStates.Interrupted, body: reason) },
                _ => null
            };
        }
    }
}
