using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;
using BrimDeck.Protocol;

// Session state, resolved approvals, persisted turns and the collapsed session list.
internal static partial class AgentHookTests
{
    private static readonly TimeSpan Keep = TimeSpan.FromHours(24);

    // Every tool's session keeps the project it started in while the agent changes folders.
    private static void SessionProject(Action<string, bool> check)
    {
        static NoticeMessage Hook(string format, string evt, string cwd, string more = "", string? launch = null)
            => AgentHook.Plan(format, format, format, Input($$"""{"hook_event_name":"{{evt}}","session_id":"s","cwd":"{{cwd}}"{{more}}}"""), false, launch: launch).Report!;
        const string Prompt = ",\"prompt\":\"p\"";

        // The tool gives cwd alone; the session starts in a git worktree, whose own folder is the project's name.
        var plain = new AgentSessions();
        plain.Apply(Hook("codex", "UserPromptSubmit", "D:/w/app/wt", Prompt), T0);
        plain.Apply(Hook("codex", "PostToolUse", "D:/w/app/wt/src"), T0.AddSeconds(1));
        plain.Apply(Hook("codex", "SessionStart", "D:/w/app/wt/src", ",\"source\":\"compact\""), T0.AddSeconds(2));
        plain.Apply(Hook("codex", "Stop", "D:/w"), T0.AddSeconds(3));
        check("Session project: the first folder reported stays, whichever folder the agent changes to",
            plain.All is [{ Project: "wt", WorkspacePath: "D:/w/app/wt", State: AgentState.Done }]);
        plain.Apply(Hook("codex", "SessionStart", "D:/w/other", ",\"source\":\"resume\""), T0.AddSeconds(4));
        check("Session project: a session resumed in another folder takes that folder", plain.All is [{ Project: "other", WorkspacePath: "D:/w/other" }]);

        // The kept sessions are read after the first reports of a new run came in.
        AgentSession Kept(string id) => new(id, id, "s", AgentState.Idle, "app", "", "", T0, T0) { WorkspacePath = "D:/w/app", Title = "t" };
        var early = new AgentSessions();
        early.Apply(Hook("codex", "UserPromptSubmit", "D:/w/app/src", Prompt), T0.AddSeconds(1));
        early.Apply(Hook("claude", "UserPromptSubmit", "D:/w/new/src", Prompt, "D:/w/new"), T0.AddSeconds(1));
        early.Restore([Kept("codex"), Kept("claude")], T0.AddSeconds(2), Keep);
        early.Apply(Hook("codex", "PostToolUse", "D:/w/app/src"), T0.AddSeconds(3));
        check("Session project: a kept session's folder goes before one taken from cwd, not before a start folder the tool names",
            early.Find("codex", "s") is { Project: "app", WorkspacePath: "D:/w/app" } && early.Find("claude", "s") is { Project: "new", WorkspacePath: "D:/w/new" });

        // A session first seen, or kept by an earlier version, under the folder the agent was in.
        var named = new AgentSessions();
        named.Restore([new AgentSession("claude", "Claude Code", "s", AgentState.Idle, "src", "", "", T0, T0) { WorkspacePath = "D:/w/app/src" }], T0, Keep);
        named.Apply(Hook("claude", "UserPromptSubmit", "D:/w/app/src", Prompt, "D:/w/app"), T0.AddSeconds(1));
        check("Session project: the start folder the tool names corrects one taken from cwd",
            named.All is [{ Project: "app", WorkspacePath: "D:/w/app" }]);

        static string? Only(string id, string variable) => AgentHook.LaunchFolder(id, name => name == variable ? " D:/w/app " : null);
        check("Session project: a tool's own variable names its start folder, never another tool's",
            Only("claude", "CLAUDE_PROJECT_DIR") == "D:/w/app" && Only("qoder", "QODER_PROJECT_DIR") == "D:/w/app"
            && Only("qoder", "CLAUDE_PROJECT_DIR") is null && Only("codex", "CLAUDE_PROJECT_DIR") is null && AgentHook.LaunchFolder("claude", _ => "") is null);

        check("Session project: the folder open in the tool goes before cwd; an empty list leaves cwd",
            Hook("cursor", "stop", "D:/w/site/src", ",\"workspace_roots\":[\"/d:/w/site\"]") is { Context: "site", Workspace: "d:/w/site", AtLaunch: true }
            && Hook("cursor", "stop", "D:/w/site/src", ",\"workspace_roots\":[]") is { Context: "src", AtLaunch: null });

        var label = new AgentSessions();
        label.Apply(Report("working", title: "p"), T0);
        var renamed = Report("working"); renamed.Context = "other";
        label.Apply(renamed, T0.AddSeconds(1));
        check("Session project: a name that came without a folder can still change", label.All is [{ Project: "other" }]);
    }

    private static void Sessions(Action<string, bool> check)
    {
        var folder = Path.Combine(Path.GetTempPath(), "BrimDeck-AgentSeen-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SettingsStore(folder);
            var current = store.Load();
            var profile = Profiles.Duplicate(current, current.CurrentProfile, "Other display");
            current.Profiles.Add(profile);
            var cached = Profiles.For(current, profile.Id);
            bool first = AgentHarnesses.MarkSeen("claude", current, [cached]);
            bool repeated = AgentHarnesses.MarkSeen("claude", current, [cached]);
            bool unknown = AgentHarnesses.MarkSeen("custom-agent", current, [cached]);
            store.Save(Profiles.Store(current, profile.Id, cached));
            check("Sessions: MarkSeen persists catalog tools once across profiles and reloads",
                first && !repeated && !unknown && current.AgentHarnessesSeen.SequenceEqual(["claude"])
                && cached.AgentHarnessesSeen.SequenceEqual(["claude"]) && store.Load().AgentHarnessesSeen.SequenceEqual(["claude"]));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }

        var sessions = new AgentSessions();
        bool added = sessions.Apply(Report("working", title: "fix"), T0) && !sessions.Apply(Report("working"), T0.AddSeconds(5));
        sessions.Apply(Report("done", body: "Fixed."), T0.AddMinutes(1));
        sessions.Apply(Report("approval", session: "s2"), T0.AddMinutes(1));
        sessions.Apply(Report("idle", session: "s3"), T0.AddMinutes(1));
        bool ordered = sessions.Active(T0.AddMinutes(2)).Select(s => s.Id).SequenceEqual(["s2", "s1"]) && sessions.All.Count == 3;
        bool answered = sessions.Answered("claude", "s2", T0.AddMinutes(2)) && sessions.All[0] is { Id: "s2", State: AgentState.Working } && !sessions.Answered("claude", "s1", T0.AddMinutes(2));
        bool prompted = sessions.Apply(Report("working", title: "next"), T0.AddMinutes(3)) && sessions.All.First(s => s.Id == "s1") is { Prompt: "next", Message: "" };
        check("Sessions: applies, deduplicates, prioritizes waiting sessions, handles Answered and resets message on new prompt",
            added && ordered && answered && prompted);

        sessions.Apply(Report("done", body: "Ok."), T0.AddMinutes(4));
        bool aged = sessions.Age(T0.AddMinutes(4) + AgentSessions.DoneFor, Keep) && sessions.All.First(s => s.Id == "s1").State == AgentState.Idle
            && sessions.Age(T0.AddMinutes(3) + AgentSessions.WorkingSilence, Keep) && sessions.All.First(s => s.Id == "s2") is { State: AgentState.Idle } quiet && quiet.Turns[^1].End == AgentTurnEnd.Unknown
            && sessions.Age(T0.AddMinutes(3) + Keep + TimeSpan.FromMinutes(2), Keep) && sessions.All.Count == 0 && sessions.TakeDropped().Count == 3;
        // An ended session stays as idle, its open turn stopped; one not known is not added. Idle for a day it is history (listed
        // last), and it leaves, reported as dropped, only once the notices are no longer kept.
        sessions.Apply(Report("working", title: "go"), T0);
        var week = TimeSpan.FromDays(7);
        bool ended = sessions.Apply(Report("ended"), T0.AddSeconds(1)) && sessions.Find("claude", "s1") is { State: AgentState.Idle, Turns: [.., { End: AgentTurnEnd.Stopped }] }
            && !sessions.Apply(Report("ended", session: "nobody"), T0.AddSeconds(1)) && sessions.All.Count == 1
            && !sessions.Age(T0.AddHours(23), week) && sessions.Age(T0.AddHours(25), week) && sessions.Find("claude", "s1")?.State == AgentState.Ended
            && sessions.Active(T0.AddHours(25)).Count == 0 && sessions.TakeDropped().Count == 0
            && sessions.Age(T0 + week + TimeSpan.FromHours(1), week) && sessions.All.Count == 0 && sessions.TakeDropped() is [{ Id: "s1" }];
        var reviving = new AgentSessions();
        reviving.Apply(Report("idle"), T0);
        reviving.Age(T0.AddHours(25), week);
        bool revived = reviving.Apply(Report("started"), T0.AddHours(26)) && reviving.Find("claude", "s1")?.State == AgentState.Started;
        var clearing = new AgentSessions();
        clearing.Apply(Report("working", session: "w"), T0); clearing.Apply(Report("approval", session: "a"), T0); clearing.Apply(Report("done", session: "d"), T0); clearing.Apply(Report("idle", session: "i"), T0);
        bool clearedRecords = clearing.ClearRecords() && clearing.All.Select(s => s.Id).Order().SequenceEqual(["a", "w"]) && !clearing.ClearRecords();
        // There is no limit on how many sessions are listed; one the page deleted leaves no notices to take along (AgentCenter).
        for (int i = 0; i < 100; i++) sessions.Apply(Report("working", session: "x" + i), T0.AddSeconds(i));
        bool unlimited = sessions.All.Count == 100 && sessions.TakeDropped().Count == 0 && sessions.Forget("claude", "x10") && sessions.TakeDropped().Count == 0;
        var icons = new AgentSessions();
        icons.Apply(Report("working", harness: "dsh"), T0);
        bool given = icons.Iconed("dsh", "s1", "agent-icon:AAA") && !icons.Iconed("dsh", "s1", "agent-icon:AAA") && !icons.Iconed("dsh", "nobody", "agent-icon:AAA");
        icons.Apply(Report("done", harness: "dsh"), T0.AddMinutes(1));
        bool kept = icons.Find("dsh", "s1")?.Icon == "agent-icon:AAA";
        icons.Apply(Report("working", session: "s2", harness: "dsh"), T0.AddMinutes(2));
        bool last = icons.LastIcon("dsh") == "agent-icon:AAA" && icons.LastIcon("claude") is null && icons.Find("dsh", "s2")?.Icon is null;
        var none = Report("working", harness: "dsh"); none.HideIcon = true;
        bool cleared = icons.Apply(none, T0.AddMinutes(3)) && icons.Find("dsh", "s1")?.Icon is null;
        icons.Iconed("dsh", "s1", "agent-icon:BBB");
        var started = Report("started", harness: "dsh"); started.HideIcon = true;
        bool startCleared = icons.Apply(started, T0.AddMinutes(4)) && icons.Find("dsh", "s1")?.Icon is null;
        var carried = new AgentSessions();
        var withIcon = Report("working", harness: "dsh"); withIcon.Icon = "agent-icon:EEE";
        bool firstReport = carried.Apply(withIcon, T0) && carried.Find("dsh", "s1")?.Icon == "agent-icon:EEE";
        bool stays = !carried.Apply(Report("working", harness: "dsh"), T0.AddSeconds(1)) && carried.Find("dsh", "s1")?.Icon == "agent-icon:EEE";
        var again = Report("started", harness: "dsh"); again.Icon = "agent-icon:FFF";
        bool onStart = carried.Apply(again, T0.AddSeconds(2)) && carried.Find("dsh", "s1")?.Icon == "agent-icon:FFF";
        check("Sessions: a report's icon is the session's from its first report on, also from a report that only says it started",
            firstReport && stays && onStart);
        var restored = new AgentSessions();
        restored.Apply(Report("working", harness: "dsh"), T0.AddMinutes(5));
        restored.Restore([new AgentSession("dsh", "DSH", "s1", AgentState.Done, "app", "", "", T0, T0) { Icon = "agent-icon:CCC", Title = "t" }], T0.AddMinutes(5), Keep);
        var back = new AgentSessions();
        back.Restore([new AgentSession("dsh", "DSH", "s9", AgentState.Done, "app", "", "", T0, T0) { Icon = "agent-icon:DDD" }], T0.AddMinutes(5), Keep);
        check("Sessions: an icon stays with its session across reports, none takes it away, and a restart brings it back",
            given && kept && last && cleared && startCleared && restored.Find("dsh", "s1")?.Icon == "agent-icon:CCC" && back.Find("dsh", "s9")?.Icon == "agent-icon:DDD");

        check("Sessions: ages done/silent sessions to idle, idle for a day to history, evicts past the notices' keep, keeps ended as idle, clears records with the history, and keeps any number",
            aged && ended && revived && clearedRecords && unlimited && sessions.All.Count == 99);

        var waits = new AgentSessions();
        waits.Apply(Report("working", title: "go"), T0);
        waits.Apply(Marked(Report("approval"), "aaaa"), T0.AddSeconds(1));
        bool mismatchKept = !waits.Apply(Marked(Report("working"), "bbbb"), T0.AddSeconds(2)) && waits.All.Single() is { State: AgentState.Approval, Call: "aaaa" };
        bool matchCleared = waits.Apply(Marked(Report("working"), "aaaa"), T0.AddSeconds(3)) && waits.All.Single() is { State: AgentState.Working, Call: null };
        waits.Apply(Marked(Report("approval"), "aaaa"), T0.AddSeconds(4));
        bool unmarkedCleared = waits.Apply(Report("working"), T0.AddSeconds(5)) && waits.All.Single().State == AgentState.Working;
        waits.Apply(Marked(Report("question"), "aaaa"), T0.AddSeconds(6));
        bool promptCleared = waits.Apply(Marked(Report("working", title: "next"), "bbbb"), T0.AddSeconds(7)) && waits.All.Single() is { State: AgentState.Working, Prompt: "next" };
        waits.Apply(Report("approval"), T0.AddSeconds(8));
        bool anyClearsUnmarked = waits.Apply(Marked(Report("working"), "cccc"), T0.AddSeconds(9)) && waits.All.Single().State == AgentState.Working;
        check("Sessions: call-stamped waits clear only on matching stamp, unmarked report, or new prompt",
            mismatchKept && matchCleared && unmarkedCleared && promptCleared && anyClearsUnmarked);

        var rests = new AgentSessions();
        rests.Apply(Report("working", title: "go"), T0);
        bool ignoreStart = !rests.Apply(Report("started"), T0.AddSeconds(1)) && rests.All.Single().State == AgentState.Working;
        rests.Apply(Report("done", body: "Ok."), T0.AddMinutes(1));
        bool keepDoneOnIdle = !rests.Apply(Report("idle"), T0.AddMinutes(1).AddSeconds(1)) && rests.All.Single().State == AgentState.Done && rests.Active(T0.AddMinutes(5)).Count == 1;
        var named = Report("working", title: "again"); named.Transcript = @"C:\t\s.jsonl";
        rests.Apply(named, T0.AddMinutes(2));
        check("Sessions: ignores redundant started/idle after done, retains transcript, and handles Interrupted",
            ignoreStart && keepDoneOnIdle && rests.Find("claude", "s1")?.Transcript == @"C:\t\s.jsonl"
            && rests.Interrupted("claude", "s1", T0.AddMinutes(3)) && rests.All.Single().State == AgentState.Idle
            && !rests.Interrupted("claude", "s1", T0.AddMinutes(3)));

        Turns(check);
        Stacks(check);
    }

    // A Codex session whose prompt no hook told: read from its rollout, the first for the session's name and the last for its turn.
    private static void CodexPrompts(Action<string, bool> check)
    {
        static string User(string content) => "{\"type\":\"event_msg\",\"payload\":{\"type\":\"item_completed\",\"item\":{\"type\":\"UserMessage\",\"content\":[" + content + "]}}}";
        static string Text(string words) => "{\"type\":\"text\",\"text\":\"" + words + "\"}";
        const string context = "{\"type\":\"response_item\",\"payload\":{\"type\":\"message\",\"role\":\"user\",\"content\":[{\"type\":\"input_text\",\"text\":\"<environment_context>\"}]}}";
        const string picture = "{\"type\":\"image\"}";
        // The id's time is 2026-12-25 13:00 UTC.
        const string id = "01a2ad4a-3241-71d3-b33c-cbb7191a0304";
        var began = DateTimeOffset.FromUnixTimeMilliseconds(0x01a2ad4a3241).LocalDateTime;
        var home = Path.Combine(Path.GetTempPath(), "BrimDeck-CodexPrompts-" + Guid.NewGuid().ToString("N"));
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(home, "sessions", began.ToString("yyyy"), began.ToString("MM"), began.ToString("dd"))).FullName;
            var file = Path.Combine(folder, "rollout-x-" + id + ".jsonl");
            (string?, string?) Read(int days, params string[] lines)
            {
                File.WriteAllText(file, string.Concat(lines.Select(line => line + "\n")));
                return AgentTitles.CodexPromptsOf(id, began.AddDays(days), home);
            }
            check("Codex prompts: first and last from the rollout, without added context, past records longer than a chunk and after weeks",
                Read(0, context, User(Text("One")), "not json", new string('x', TranscriptTail.Chunk * 2), User(picture + "," + Text("Two"))) == ("One", "Two")
                && Read(30, context, User(Text("One"))) == ("One", "One"));
            check("Codex prompts: a picture alone is no name; none without prompts or rollout",
                Read(0, User(picture), User(Text("One")), User(picture)) == ("One", "") && Read(0, context) == (null, null)
                && AgentTitles.CodexPromptsOf("01a2ad4a-0000-71d3-b33c-cbb7191a0304", began, home) == (null, null));
            const string started = "{\"type\":\"event_msg\",\"payload\":{\"type\":\"task_started\"}}";
            check("Codex prompts: a turn whose prompt is in a record too long does not get the turn's before",
                Read(0, started, User(Text("One")), started, User(Text(new string('x', TranscriptTail.Chunk)))) == ("One", null));
            // A sparse middle: longer than what is read of a rollout.
            using (var stream = new FileStream(file, FileMode.Create))
            {
                stream.Write(System.Text.Encoding.UTF8.GetBytes(User(Text("One")) + "\n"));
                stream.Seek(20L << 20, SeekOrigin.Begin);
                stream.Write(System.Text.Encoding.UTF8.GetBytes("\n" + User(Text("Two")) + "\n"));
            }
            check("Codex prompts: the middle of a long rollout is passed over", AgentTitles.CodexPromptsOf(id, began, home) == ("One", "Two"));
        }
        finally { if (Directory.Exists(home)) Directory.Delete(home, true); }

        var cleared = new AgentSessions();
        var hook = Report("working"); hook.Context = "src";
        cleared.Apply(hook, T0);
        string key = cleared.All.Single().Key, turn = cleared.All.Single().Turns[^1].Id!;
        bool folderFirst = cleared.All.Single().Shown == "src" && !cleared.PromptedByKey(key, null, null, turn) && cleared.All.Single().Shown == "src";
        bool filled = cleared.PromptedByKey(key, "Two", "One", turn) && cleared.All.Single() is { Shown: "One", Prompt: "Two", Turns: [{ Prompt: "Two" }] };
        var asked = new AgentSessions();
        asked.Apply(Report("question", title: "Which one?"), T0);
        bool question = asked.All.Single().Turns[^1].Prompt.Length == 0
            || asked.PromptedByKey(key, "Two", "One", null) && asked.All.Single() is { Shown: "One", Turns: [{ Prompt: "Which one?" }] };
        var next = new AgentSessions();
        next.Apply(hook, T0);
        bool late = next.PromptedByKey(key, "Two", "One", "another turn") && next.All.Single() is { Shown: "One", Turns: [{ Prompt: "" }] };
        check("Codex prompts: name the session by the first and its turn by the last; the folder's name without them; none for a turn begun meanwhile",
            folderFirst && filled && question && late);
    }

    private static void Turns(Action<string, bool> check)
    {
        var sessions = new AgentSessions();
        sessions.Apply(Report("working", title: "first"), T0);
        sessions.Apply(Report("approval"), T0.AddMinutes(1));
        sessions.Answered("claude", "s1", T0.AddMinutes(2));
        sessions.Apply(Report("done", body: "Did it."), T0.AddMinutes(5));
        bool doneTurn = sessions.All.Single() is { Turns: [{ Prompt: "first", End: AgentTurnEnd.Done, Reply: "Did it." }], FirstPrompt: "first", Shown: "first" };
        bool pageDone = sessions.Age(T0.AddMinutes(5) + AgentSessions.DoneFor, Keep) && sessions.All.Single() is { State: AgentState.Idle, Turns: [{ End: AgentTurnEnd.Done }] };
        sessions.Apply(Report("working", title: "second"), T0.AddMinutes(20));
        sessions.Interrupted("claude", "s1", T0.AddMinutes(22));
        bool stoppedTurn = sessions.All.Single() is { Turns: [_, { Prompt: "second", End: AgentTurnEnd.Stopped }], State: AgentState.Idle, Shown: "first" };
        sessions.Apply(Report("working", title: "third"), T0.AddMinutes(30));
        sessions.Apply(Report("working", title: "fourth"), T0.AddMinutes(31));
        bool overlapped = sessions.All.Single().Turns is { Count: 4 } four && four[2].End == AgentTurnEnd.Done && four[3].End == AgentTurnEnd.Running;
        bool titled = sessions.Titled("claude", "s1", " Fix the layout ") && sessions.All.Single().Shown == "Fix the layout" && !sessions.Titled("claude", "s1", " ");
        for (int i = 0; i < 496; i++) sessions.Apply(Report("working", title: "p" + i), T0.AddHours(1).AddMinutes(i));
        var late = new AgentSessions();
        late.Apply(Report("done", body: "Ok."), T0);
        check("Turns: records lifecycle, idle after DoneFor, Interrupted, Titled, long history, late-seen turn, and Forget",
            doneTurn && pageDone && stoppedTurn && overlapped && titled
            && sessions.All.Single().Turns is { Count: 500 } all && all[0].Prompt == "first" && all[^1].Prompt == "p495"
            && late.All.Single().Turns is [{ End: AgentTurnEnd.Done, Reply: "Ok." }] && late.Forget("claude", "s1") && late.All.Count == 0);
        sessions.Apply(Report("done"), T0.AddHours(10));
        var afterRestart = new AgentSessions();
        afterRestart.Apply(Report("working", title: "live"), T0.AddHours(11));
        afterRestart.Restore(sessions.All, T0.AddHours(11), Keep);
        check("Turns: startup merges all 500 completed turns with a new live turn",
            afterRestart.All.Single().Turns is { Count: 501 } historyTurns && historyTurns[0].Prompt == "first" && historyTurns[^1].Prompt == "live");

        var unseen = new AgentSessions();
        unseen.Apply(Report("working"), T0);
        check("Turns: fills unseen prompt from transcript once and parses Claude/Codex titles",
            unseen.Prompted("claude", "s1", " Fix it ") && unseen.All.Single() is { Prompt: "Fix it", FirstPrompt: "Fix it", Turns: [{ Prompt: "Fix it" }] }
            && !unseen.Prompted("claude", "s1", "Other")
            && AgentTitles.LastPrompt(["{\"type\":\"last-prompt\",\"lastPrompt\":\"A\"}", "{\"type\":\"last-prompt\",\"lastPrompt\":\"B\"}"]) == "B"
            && AgentTitles.ClaudeTitle(["{\"type\":\"custom-title\",\"customTitle\":\"A\",\"sessionId\":\"s\"}", "not json", "{\"type\":\"custom-title\",\"customTitle\":\"B\",\"sessionId\":\"s\"}"]) == "B"
            && AgentTitles.CodexTitle(["{\"id\":\"a1\",\"thread_name\":\"Old\"}", "{\"id\":\"a1\",\"thread_name\":\"New\"}"], "a1") == "New"
            && AgentTitles.CodexTitle(["{\"id\":\"a1x\",\"thread_name\":\"Near\"}"], "a1") is null);
        CodexPrompts(check);

        var keptSessions = new AgentSessions();
        keptSessions.Apply(Report("working", title: "first"), T0);
        keptSessions.Apply(Report("done", body: "Did it."), T0.AddMinutes(5));
        keptSessions.Titled("claude", "s1", "Named");
        keptSessions.Apply(Report("working", title: "second", session: "s2"), T0.AddMinutes(6));
        keptSessions.Apply(Report("approval", session: "s2"), T0.AddMinutes(7));
        string folder = Path.Combine(Path.GetTempPath(), "brimdeck-agents-" + Guid.NewGuid().ToString("N"));
        try
        {
            var history = new NoticeHistory(folder, new NoticeHistory.PlainProtector());
            bool written = history.Save([], [], agents: keptSessions.All);
            bool read = history.Load(out _, out _, out var agents) == NoticeHistoryState.Loaded;
            var back = new AgentSessions();
            bool restored = back.Restore(agents, T0.AddMinutes(10), Keep);
            var live = new AgentSessions();
            live.Apply(Report("working", title: "third"), T0.AddMinutes(20));
            live.Restore(agents, T0.AddMinutes(21), Keep);
            check("Kept sessions: persist via NoticeHistory, drop expired on restore, and merge ahead of live turns",
                written && read && restored && back.All.Count == 2
                && back.Find("claude", "s1") is { Title: "Named", State: AgentState.Done, FirstPrompt: "first", Turns: [{ Reply: "Did it." }] }
                && back.Find("claude", "s2") is { State: AgentState.Working, Call: null }
                && !new AgentSessions().Restore(agents, T0.AddMinutes(10) + Keep + TimeSpan.FromHours(1), Keep)
                && live.Find("claude", "s1") is { Title: "Named" } merged && merged.Turns.Select(t => t.Prompt).SequenceEqual(["first", "third"]));

            // Regression 7bbedc0b: restoring a session with null FirstPrompt must not throw and must preserve live FirstPrompt.
            var unprompted = new AgentSessions();
            unprompted.Apply(Report("working", title: "third"), T0.AddMinutes(20));
            unprompted.Restore([.. agents.Select(s => s with { FirstPrompt = null! })], T0.AddMinutes(21), Keep);
            check("Kept sessions: restoring a session with null FirstPrompt does not throw and keeps live prompt (7bbedc0b)",
                unprompted.Find("claude", "s1") is { FirstPrompt: "third" });
        }
        finally { try { Directory.Delete(folder, true); } catch (IOException) { } }
    }

    private static AgentSession Session(string harness, string id, AgentState state, int minute)
        => new(harness, harness, id, state, "app", "", "", T0, T0.AddMinutes(minute)) { Since = T0.AddMinutes(minute) };

    private static void Stacks(Action<string, bool> check)
    {
        var waiting = AgentStacks.Of([Session("claude", "a", AgentState.Approval, 5), Session("claude", "b", AgentState.Question, 2), Session("codex", "c", AgentState.Working, 1)])!;
        var many = AgentStacks.Of([.. Enumerable.Range(0, 7).Select(i => Session("claude", "s" + i, AgentState.Working, i))])!;
        check("Stack: empty is null, waiting puts oldest-waiting in front, and icons cap at MaxShown (5)",
            AgentStacks.Of([]) is null && waiting is { Label: AgentLabel.Waiting, Count: 2 } && waiting.Front.Id == "b"
            && many is { Label: AgentLabel.Working, Count: 7, Shown.Count: AgentStacks.MaxShown });
    }
}
