using System.Text.Json;
using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

// Hooks and read-only desktop integrations share icons, notices and the style picker.
public interface IAgentTool
{
    string Id { get; }
    string Name { get; }
}

public sealed record DesktopAgentLog(string Id, string Name, string DirectoryPath, string Pattern) : IAgentTool
{
    public static bool Known(string id) => DesktopAgents.ReadsRecords(id);

    // Where the records are now: a client started again from a shortcut with another data folder writes them there.
    public Func<string>? Locate { get; init; }

    public static IReadOnlyList<DesktopAgentLog> Sources(AgentPaths paths)
    {
        var sources = new List<DesktopAgentLog>
        {
            new("dola", "Dola", DesktopAgents.DolaLogs(paths), "saman_frontend_*.log") { Locate = () => DesktopAgents.DolaLogs(paths) },
            new("grokbot", "Grok Bot", DesktopAgents.GrokDaemon(paths), "daemon.log") { Locate = () => DesktopAgents.GrokDaemon(paths) }
        };
        var db = MiMoUsage.DatabasePath(MiMoUsage.DataFolder(paths.Home, paths.Variable("XDG_DATA_HOME"),
            paths.Variable("MIMOCODE_HOME")), paths.Variable("MIMOCODE_DB"));
        if (Path.GetDirectoryName(db) is { Length: > 0 } folder && !folder.StartsWith(@"\\", StringComparison.Ordinal))
            sources.Add(new("mimo-desktop", "Xiaomi MiMo", folder, Path.GetFileName(db)) { Locate = () => DesktopAgents.MiMoFolder(paths) });
        return sources;
    }
}

// One reader per enabled application. The desktop clients log one event per line. Only use IDs and
// lifecycle flags, never a prompt, response, file path or action supplied by a log.
internal sealed class DesktopAgentTurns(DesktopAgentLog tool)
{
    private readonly Dictionary<string, (string Session, DateTimeOffset At)> _running = new(StringComparer.Ordinal);
    internal bool Busy => _running.Count > 0;

    internal AgentHookPlan? Read(ReadOnlyMemory<byte> line, DateTimeOffset now)
    {
        try
        {
            return tool.Id == "grokbot" ? Grok(line, now) : Dola(line, now);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return null; }
    }

    // Dola Work does not write Doubao's logifier events. Its desktop runtime delivers the
    // start/end pair for the main agent and interaction.ask for that same agent_id.
    // A task that hands work to sub-agents goes on after its main agent ends: an organizer of the same task_id starts while the
    // main agent runs, starts the sub-agents and ends last, followed by Dola's "Work completed" (log of 2026-12-15). So the turn
    // ends when every agent of its task has. Stopping a turn delivers break_stream_msg_notify (cmdType 50100) for the
    // conversation just before its main agent ends; it shows nowhere else in the log.
    private readonly Dictionary<string, HashSet<string>> _agents = [];
    private readonly HashSet<string> _stopped = [];

    private AgentHookPlan? Dola(ReadOnlyMemory<byte> line, DateTimeOffset now)
    {
        if (SamanCommand.Parse(line) is not { } e) return null;
        if (e.Command == 50100)
        {
            foreach (var pair in _running) if (pair.Value.Session == e.Stopped) _stopped.Add(pair.Key);
            return null;
        }
        if (e.Command == 10028 && e.Ask == "interaction.ask") return Question(e.Task.Length > 0 ? e.Task : e.Agent, e.Session);
        if (e.Task.Length == 0 || e.Type is not ("main_agent" or "organizer" or "sub_agent")) return null;
        bool ours = _running.TryGetValue(e.Task, out var active) && active.Session == e.Session;
        switch (e.Command)
        {
            case 10029 when e.Main:
                var plan = Start(e.Task, e.Session, now);
                if (plan is not null) _agents[e.Task] = [e.Agent];
                return plan;
            case 10029 when ours:
                _agents.GetValueOrDefault(e.Task)?.Add(e.Agent);
                return null;
            case 10030 when ours:
                if (_agents.GetValueOrDefault(e.Task) is { } left) { left.Remove(e.Agent); if (left.Count > 0) return null; }
                return Finish(e.Task, _stopped.Contains(e.Task), false);
            default:
                return null;
        }
    }

    private readonly Dictionary<string, string> _asking = [];

    internal AgentHookPlan? Question(string turn, string session) => Wait(turn, session, AgentSessionStates.Question);

    internal AgentHookPlan? Wait(string turn, string session, string state)
    {
        if (!_running.TryGetValue(turn, out var active) || active.Session != session || _asking.GetValueOrDefault(turn) == state) return null;
        _asking[turn] = state;
        bool approval = state == AgentSessionStates.Approval;
        return new()
        {
            Report = Report(session, state),
            Notice = new NoticeMessage
            {
                AppName = tool.Name, Context = Label(session), ReplaceId = AgentKeysWire.For(tool.Id, session),
                Category = approval ? "warning" : "info", Level = "persistent",
                Title = approval ? Loc.T("等待审批", "Waiting for approval") : Loc.T("需要你选择", "Needs your choice"),
                Body = approval ? Loc.T($"请在 {tool.Name} 中审批", $"Review in {tool.Name}") : Loc.T($"请在 {tool.Name} 中回答", $"Answer in {tool.Name}")
            }
        };
    }

    internal AgentHookPlan? Resume(string turn)
        => _asking.Remove(turn) && _running.TryGetValue(turn, out var active)
            ? new() { Report = Report(active.Session, AgentSessionStates.Working) } : null;

    private AgentHookPlan? Grok(ReadOnlyMemory<byte> line, DateTimeOffset now)
    {
        var bytes = line.Span.TrimEnd((byte)'\r');
        bool start = bytes.StartsWith("@anysphere/agent-host:turn-routing: Selected Agent Host turn runtime {"u8);
        bool error = bytes.StartsWith("warn @anysphere/agent-client:turn-runner: [managed_local_agent_retries] Error not retryable {"u8);
        if (!start && !error && !bytes.StartsWith("@anysphere/agent-client:turn-runner: [managed_local_agent_retries] Request successful {"u8)) return null;
        using var doc = JsonDocument.Parse(line[bytes.IndexOf((byte)'{')..]);
        var root = doc.RootElement;
        if (root.Get("actionCase").Text() != "userMessageAction") return null;
        if (!start) return Finish(root.Get("originalRequestId").Text(), root.Get("errorName").Text() == "CancelledError", error);
        var turn = root.Get("generationUUID").Text();
        var session = root.Get("conversationId").Text();
        return root.Get("runtime").Text() == "managed-local" && Guid.TryParseExact(turn, "D", out _) && Guid.TryParseExact(session, "D", out _)
            ? Start(turn, session, now) : null;
    }

    internal AgentHookPlan? Start(string turn, string session, DateTimeOffset now)
    {
        if (_running.ContainsKey(turn)) return null;
        // A late completion of a superseded turn must not end its successor.
        foreach (var pair in _running.ToArray())
            if (pair.Value.Session == session || now - pair.Value.At > AgentSessions.RecordAfter)
            { _running.Remove(pair.Key); _asking.Remove(pair.Key); _agents.Remove(pair.Key); _stopped.Remove(pair.Key); }
        _running.Add(turn, (session, now));
        return new() { Report = Report(session, AgentSessionStates.Working) };
    }

    internal AgentHookPlan? Finish(string turn, bool stopped, bool failed)
    {
        if (!_running.Remove(turn, out var active)) return null;
        _asking.Remove(turn);
        _agents.Remove(turn);
        _stopped.Remove(turn);
        if (stopped) return new() { Report = Report(active.Session, AgentSessionStates.Idle) };
        return new()
        {
            Report = Report(active.Session, failed ? AgentSessionStates.Failed : AgentSessionStates.Done),
            Notice = new NoticeMessage
            {
                AppName = tool.Name, Context = Label(active.Session), ReplaceId = AgentKeysWire.Done(tool.Id, active.Session),
                Category = failed ? "error" : "success",
                Title = failed ? Loc.T("出错停止", "Stopped with an error") : Loc.T("已完成", "Done")
            }
        };
    }

    // No prompt or conversation title is needed to tell two simultaneous sessions apart.
    private static string Label(string session) => Loc.T("会话 ", "Session ") + session[Math.Max(0, session.Length - 6)..];

    private NoticeMessage Report(string session, string state) => new()
    {
        Type = NoticeTypes.Agent, AppId = tool.Id, AppName = tool.Name, Session = session, Context = Label(session), State = state
    };
}

// One command of the agent runtime that Doubao, Doubao Work and Dola share, as their frontend log writes it (saman_frontend_*.log):
// only the ids and lifecycle fields, never a prompt or a reply. Session: the conversation (the plugin's session_id in Doubao);
// Task: the task_id when it is a GUID; Stopped: the conversation a stop (cmdType 50100) names.
internal readonly record struct SamanCommand(long Command, string Session, string Agent, string Task, string Type, string Ask, string Stopped)
{
    // The main agent of its task (agent_id = task_id); the organizer and the sub-agents share its task_id.
    public bool Main => Type == "main_agent" && Agent == Task;

    public static SamanCommand? Parse(ReadOnlyMemory<byte> line)
    {
        ReadOnlySpan<byte> marker = "Event: agent_runtime_chat_cmd_delivery "u8;
        var bytes = line.Span;
        int start = bytes.IndexOf(marker), end = bytes.LastIndexOf((byte)'}');
        if (start < 0 || end < start + marker.Length || bytes[..start].IndexOf("INFO:FRONTEND("u8) < 0) return null;
        try
        {
            using var doc = JsonDocument.Parse(line[(start + marker.Length)..(end + 1)]);
            var root = doc.RootElement;
            if (root.Get("phase").Text() != "payload_extracted" || root.Get("channel").Text() != "chat_long_link") return null;
            static bool Conversation(string id) => id.Length is > 0 and <= 64 && id.All(char.IsAsciiDigit);
            long command = (long)(root.Get("cmdType").Number() ?? 0);
            if (command == 50100)
                return root.Get("break_stream_msg_notify").Get("conversation_id").Text() is var stopped && Conversation(stopped)
                    ? new(command, "", "", "", "", "", stopped) : null;
            var session = root.Get("conversation_id").Text();
            var agent = root.Get("agent_id").Text();
            var task = root.Get("task_id").Text();
            if (!Conversation(session) || agent.Length is 0 or > 64 || !agent.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) return null;
            return new(command, session, agent, Guid.TryParseExact(task, "D", out _) ? task : "", root.Get("agent_type").Text(),
                root.Get("ask_human_type").Text(), "");
        }
        catch (JsonException) { return null; }
    }
}

// What Doubao's log tells of a turn that its plugin does not (DoubaoLogTurns): Started, a task's main agent began; Helping, an
// organizer or sub-agent of it began, so the task goes on after its main agent; Ended, every agent of the task ended.
public enum DoubaoLogKind { Started, Helping, Ended }

public sealed record DoubaoLogEvent(string Harness, string Session, string Task, DoubaoLogKind Kind);

// Doubao's plugin hears only a prompt (UserPromptSubmit) and its main agent's end (Stop): sub-agents it started in the background
// still run then, and a turn the user stops ends with no event at all (2026-12-15). Its frontend log tells both, as Dola's does:
// the organizer and the sub-agents of a task end after its main agent, and every task's agents end, stopped or not. The log has
// no stop mark in Doubao (an ended task looks the same either way); the plugin's Stop tells a finished turn (AgentCenter).
public sealed class DoubaoLogTurns(string harness)
{
    private readonly Dictionary<string, (string Session, HashSet<string> Agents, DateTimeOffset At)> _tasks = new(StringComparer.Ordinal);
    internal bool Busy => _tasks.Count > 0;

    public DoubaoLogEvent? Read(ReadOnlyMemory<byte> line, DateTimeOffset now)
    {
        if (SamanCommand.Parse(line) is not { Command: 10029 or 10030, Task.Length: > 0, Type: "main_agent" or "organizer" or "sub_agent" } e) return null;
        if (e.Command == 10029 && e.Main)
        {
            // A task not ended within a day (its end not in the log) is let go.
            foreach (var pair in _tasks.ToArray())
                if (now - pair.Value.At > AgentSessions.RecordAfter) _tasks.Remove(pair.Key);
            if (_tasks.ContainsKey(e.Task)) return null;
            _tasks[e.Task] = (e.Session, new(StringComparer.Ordinal) { e.Agent }, now);
            return new(harness, e.Session, e.Task, DoubaoLogKind.Started);
        }
        if (!_tasks.TryGetValue(e.Task, out var task) || task.Session != e.Session) return null;
        if (e.Command == 10029) return task.Agents.Add(e.Agent) ? new(harness, e.Session, e.Task, DoubaoLogKind.Helping) : null;
        if (!task.Agents.Remove(e.Agent) || task.Agents.Count > 0) return null;
        _tasks.Remove(e.Task);
        return new(harness, e.Session, e.Task, DoubaoLogKind.Ended);
    }
}
