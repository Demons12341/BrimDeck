# Agents

With hooks installed in the agents (AI coding tools) on this PC, BrimDeck can:

- Show each session's state on the collapsed notch or capsule: working, waiting for approval, waiting for an answer, done.
- Send a notice when a turn finishes, and a notice that stays on the island when a tool needs approval or asks a question.
- Let you allow or deny an action, or answer the tool's question (pick options, or type your own answer), right on the island or the notices page.

Everything stays on this PC: the hooks hand the session state to BrimDeck over a local named pipe, never over the network. The hooks of Claude Code, CodeAgent and Qoder name the file the session is recorded in; BrimDeck reads only what is added to it, on this PC, to learn that you refused an action or stopped the turn in the tool.

## Turning tools on

1. Open Settings › Notices › Agents.
2. Choose "Find installed tools". BrimDeck looks for each tool's settings folder and program and lists the supported tools it finds in the "Tools on this PC" table.
3. Turn on the switch at the right of a tool's row, or use "Turn all on" and "Turn all off" for every tool found. For most tools, turning one on adds BrimDeck's hooks to the tool's settings file, and turning it off removes them. Doubao, and Dola, Grok Bot and Xiaomi MiMo desktop, work differently; see below.
4. Some tools need a step or two done in the tool afterwards: the status then says "One more step", and a click on it shows the steps. Once the tool's first session arrives, the status says "Connected".

The table's "Approvals" and "Questions" columns say what the island can do: "On the island" means that both the island and the tool can answer, and the first answer counts; "Notice only" means that the island only tells you and you answer in the tool; "No notice" means that the tool does not report it. An item with an arrow can be changed to "Island only"; see "Approvals and questions" below.

### Cline, Roo Code, Kilo Code and Continue

Use “Find installed tools” and turn on the extensions you want individually. All four are off by default. BrimDeck reads each enabled extension's local records every 15 seconds and stops when you turn it off.

Answer questions and review requests from Cline, Roo Code and Kilo Code in the editor. Continue shows recent sessions only.

### Checking usage and returning to a window

Open a session on the notices page: the line over its title names the model and its reasoning effort, and the turn's figures stand under the title. While the session waits for an approval or an answer, the figures stand under the command or the question.

Set them under "Session figures", at the end of Settings › Notices › Agents:

- **Layout**: "Cells" puts each name over its number; "Table" puts the name at the left and the number at the right.
- **Items shown**: choose from the items below. Sessions show them in the same order. With none chosen, no figures are shown.

| Kind | Item | Meaning |
| --- | --- | --- |
| Cost | Turn cost | The cost the tool recorded when there is one, otherwise estimated from model prices |
| | Session cost | The cost the tool reported when there is one, otherwise the turns BrimDeck recorded added together; "—" when a turn's cost cannot be worked out |
| Tokens | Input, Cache write, Cache read, Output | Totals of the turn's responses; output includes thinking |
| | Cache hits | Cache read ÷ (input + cache write + cache read) |
| | Total thinking, Avg. thinking | The turn's thinking tokens, and the average for each time it thought; responses without thinking are not in the average |
| Response | Speed, Responses, Generating | Each model response counts as one; the speed is the output over the generation time |
| | First token time | The average time from sending a request to its first token |
| | Avg. think time | The average time spent each time it thought |

A chosen item the tool does not record shows "—": Codex records no thinking time, for example, and Grok Build no thinking tokens. For a tool that reports only the session's totals, the places of the cost, input and output show the whole session's numbers. A session with no usage data shows no figures.

When every response of the turn has complete timing, the generation time counts only the time spent writing; otherwise it starts when the request is sent. The first token time covers only responses that recorded it.

Choose the Open button at the bottom right of the session details (for example, “Open Codex”) to return to the original application window. When space is limited, the button shows only the Open icon. If the window contains several conversations or terminal tabs, select the tab in the app.

### Doubao and Doubao Work

Doubao keeps its plugins in your Doubao account and syncs them to Doubao and Doubao Work signed in to that account, so the table has one Doubao row.

- **Turning it on**: if the account has no plugin yet, BrimDeck asks first. Once you confirm, BrimDeck opens Doubao, goes to “插件 · 技能 › 添加 › 上传插件” (Plugins & skills › Add › Upload plugin) and chooses the plugin file. This takes about 10 seconds; leave the Doubao window alone meanwhile, and sign in to Doubao first. Then send a message in Work mode, and the status says "Connected".
- **If the automatic install does not finish** (Doubao is not signed in, or its window differs from what BrimDeck knows), the status says "Upload needed"; click it for the steps: in Doubao, press Ctrl+Shift+S to open “插件 · 技能”, select “添加 › 上传插件 › 选择文件” and choose `brimdeck-status.zip`. "Show plugin file" finds the file in File Explorer.
- To **update the plugin**, select “Needs update” in the Doubao row and choose “Update plugin”, or select “Update all”. After you confirm the account, BrimDeck uploads the new plugin in Doubao. The update syncs to other devices on that account.
- The plugin runs in **Work mode** only. It sends each turn’s prompt and last reply to BrimDeck on this PC through `brim.exe`. Your notice history settings control retention. The installer adds BrimDeck’s folder to PATH so Doubao can find `brim.exe`. If you see “brim not found”, select it to add the folder. Restart Doubao after installation to load the new PATH. Approvals and questions stay in Doubao.
- **Turning it off**: BrimDeck stops showing Doubao's sessions. The plugin stays in the account, so turning Doubao on again needs no new install. To uninstall it, in Doubao's “插件 · 技能 › 管理” (Plugins & skills › Manage) select “BrimDeck 会话状态” (BrimDeck session status), then “…” at the lower right, and choose “卸载” (Uninstall); "Open plugin manager" opens the manager. The plugin syncs with the account: once uninstalled, BrimDeck on your other PCs stops receiving Doubao sessions too.

### Dola, Grok Bot and Xiaomi MiMo desktop

These three have no settings that could hold hooks, so BrimDeck only reads the records they write on this PC. Nothing of theirs is changed, and turning them on asks nothing. BrimDeck reads only what is added after they are turned on, and keeps no conversation text. A client update, or a client that writes no record, may leave gaps.

- Dola Work reports starts, ends and pending questions through its local task events. A question alert may remain until the task ends.
- Grok Bot covers user requests handled by the local agent on this PC. Cloud tasks are not covered.
- Xiaomi MiMo uses a read-only query to track desktop sessions with membership and custom models, including Zhipu Coding Plan. The island shows activity, pending questions, completion and errors. When MiMo records a pending permission request, the island also shows an approval alert. Answer questions and review approvals in MiMo. Each check reads only the few new or unfinished records, by their number, so it does not slow down as the history grows. The MiMo Code CLI uses its own plugin.

## Tools connected with hooks

Apps that share one settings file count as one tool. For example, the Claude Code CLI, the Claude desktop app and the IDE extensions all read `%USERPROFILE%\.claude\settings.json`, so installing once covers them all.

Installing changes the tool's user settings file:

- Only BrimDeck's own entries are added; their command is `brim.exe hook ...` in BrimDeck's folder. The file's other settings and hooks stay as they are.
- Before the first change, a copy is kept beside the file as `<file name>.brimdeck-backup`.
- Removing deletes only the entries BrimDeck added.
- A file that is not valid JSON is left as it is, and the settings page says so.
- A change to BrimDeck’s location, hooks or plugin files can trigger “Needs update”. Select that status and choose “Update the hooks” or “Update plugin”, or select “Update all” above the list. BrimDeck checks both the DeepSeek Harness plugin and its registration. Restart the tool or start a new session if prompted.

## Supported tools

The table lists default locations. For TRAE and Grok Build, `--user-data-dir` changes the editor profile. Global hooks remain in the user’s home directory. BrimDeck checks running editor profiles for discovery and uses the tool’s global configuration for hook installation, status checks and removal.

- OpenCode uses `OPENCODE_CONFIG_DIR\plugins` first, then `XDG_CONFIG_HOME\opencode\plugins`.
- MiMo Code uses `MIMOCODE_HOME\config\plugins` first, then `XDG_CONFIG_HOME\mimocode\plugins`.
- WorkBuddy and WorkBuddy AI support `WORKBUDDY_CONFIG_DIR`, followed by `CODEBUDDY_CONFIG_DIR`. BrimDeck identifies the edition from the app’s product snapshots in that directory. When the edition is unclear, each uses its own default directory. The same rules apply to session statistics and hooks.
- One switch covers all three CodeBuddy clients. `CODEBUDDY_CONFIG_DIR` overrides the profile unless product snapshots identify it as WorkBuddy or WorkBuddy AI. In that case CodeBuddy uses its default folder.

| Tool | Settings file | What the island can do |
|---|---|---|
| Claude Code (CLI, desktop app, IDE extensions) | `%USERPROFILE%\.claude\settings.json` (or `CLAUDE_CONFIG_DIR`) | State, finished notices, approvals (allow, deny, and what Claude Code offers beyond, such as always allow), answering questions |
| Codex (CLI, desktop app) | `%USERPROFILE%\.codex\hooks.json` (or `CODEX_HOME`) | State, finished notices, approvals (allow, deny; needs its switch); a reminder for a plan-mode question |
| Antigravity (desktop app, IDE, CLI) | `%USERPROFILE%\.gemini\config\hooks.json` | State, finished notices; a reminder for a question |
| Grok Build (desktop) | `%USERPROFILE%\.cursor\hooks.json` | State, subagent activity, finished notices, approvals (allow or deny with the switch on) |
| Grok Build (CLI 2.x) | `%USERPROFILE%\.grok\hooks\brimdeck.json` | State, subagent activity, completion and failure notices. Approvals stay in the terminal. |
| GitHub Copilot (desktop app, CLI, VS Code) | `%USERPROFILE%\.copilot\hooks\brimdeck.json` (or `COPILOT_HOME`) | State, subagent activity, finished/error notices, approvals (allow, deny; needs its switch) |
| Windsurf (Cascade) | `%USERPROFILE%\.codeium\windsurf\hooks.json` | State, finished notices, approvals (allow, deny via exit code 2; needs its switch) |
| Gemini CLI | `%USERPROFILE%\.gemini\settings.json` (or `%GEMINI_CLI_HOME%\.gemini\settings.json`) | State, finished notices, approvals (allow, deny; needs its switch) |
| Augment Code (IDE extensions, CLI) | `%USERPROFILE%\.augment\settings.json` | State, finished notices, approvals (allow, deny via exit code 2; needs its switch) |
| Kiro (editor, CLI) | Standalone hook file `%USERPROFILE%\.kiro\hooks\brimdeck.json` | State, finished notices, approvals (allow, deny via exit code 2; needs its switch) |
| CodeAgent CLI | `%USERPROFILE%\.cac\settings.json` (or `CODEAGENT3_CONFIG_DIR`) | State, finished notices, approvals, answering questions (needs its switch) |
| Qoder (CLI, desktop app, IDE) | `%USERPROFILE%\.qoder\settings.json` | State, finished notices, approvals (the IDE needs its switch), answering questions (the desktop app needs its switch; a reminder in the IDE) |
| Qoder CN (CLI, desktop app, IDE) | `%USERPROFILE%\.qoder-cn\settings.json` | State, finished notices, approvals (the IDE needs its switch), answering questions (the desktop app needs its switch; a reminder in the IDE) |
| QwenWork CN (OpenCode engine) | `%USERPROFILE%\.qwenworkcn\settings.json` | State, completion and question notices. Answer in the app. |
| WorkBuddy | `%USERPROFILE%\.workbuddy\settings.json` | State, finished notices, approvals (allow, deny; needs its switch) |
| WorkBuddy AI | `%USERPROFILE%\.workbuddy-ai\settings.json` | State, finished notices, approvals (allow, deny; needs its switch); a reminder for a question |
| CodeBuddy CLI | `%USERPROFILE%\.codebuddy\settings.json` | State and completion. Optional approvals on the island. Questions are notices only |
| CodeBuddy IDE (Craft) | Same file | State and completion. Question notices only. Handle approvals in the IDE |
| CodeBuddy CN IDE | Same file | State and completion. Handle approvals and questions in the IDE |
| ZCode (its own agent) | `%USERPROFILE%\.zcode\cli\config.json` | State, finished notices, approvals, answering questions (needs its switch) |
| OpenCode (CLI, desktop app) | Plugin `%USERPROFILE%\.config\opencode\plugins\brimdeck.js` | State, finished notices, approvals (once, always, reject); answering questions in 1.x, a reminder for a question in 2.x |
| MiMo Code (CLI) | Plugin `%USERPROFILE%\.config\mimocode\plugins\brimdeck.js` | State, finished notices, approvals, answering questions |
| Command Code (CLI, desktop app) | Mod `%USERPROFILE%\.commandcode\mods\brimdeck.ts` | State, finished notices, approvals (allow, deny), answering questions (both need their switch) |
| DeepSeek Harness (desktop app, web, headless) | Plugin `%USERPROFILE%\.dsh\brimdeck.mjs` (or `DSH_HOME`), plus a row in `cordis.patch.yml` beside it | State, finished notices, approvals (allow, deny), answering questions (both need their switch) |
| Kimi Code (desktop app, CLI) | `%USERPROFILE%\.kimi-code\config.toml` (or `KIMI_CODE_HOME`) | State, finished notices; a reminder when it waits for approval or an answer |
| TRAE (with TRAE SOLO) | `%USERPROFILE%\.trae\hooks.json` | State, finished notices; a reminder when it waits for approval or an answer |
| TRAE CN (with TRAE SOLO CN) | `%USERPROFILE%\.trae-cn\hooks.json` | State, finished notices; a reminder when it waits for approval or an answer |

"Needs its switch" is explained under "Approvals and questions" below.

Notes:

- **Claude Code** asks a question through its approval hook, as it asks for an approval: Claude Code's own prompt shows as usual, the island can answer too, and the first answer counts.
- **Codex** runs only hooks you have reviewed. After installing, enter `/hooks` in Codex (in the desktop app, Settings › Hooks) and trust BrimDeck's hooks before they run. Changed hooks (after "Update", for example) need another review. "Allow similar commands" in Codex's prompt cannot be chosen by a hook; with "approve on the island" switched on, choose "Handle in Codex" on the island and pick it in Codex. With "Approve for me" (auto review) selected in Codex, its automatic reviewer decides each approval, and none is shown on the island. The requests the Codex desktop app sends by itself after a turn do not show as sessions.
- **Antigravity**'s desktop app, IDE and CLI read one hooks file, so they count as one tool. Its hooks have no approval event, so approvals stay in Antigravity; for a question the island shows a reminder, which closes once you answered in Antigravity.
- **Grok Build desktop** supports shell allow/deny approvals via `beforeShellExecution` (switchable to "Island only"; handback/timeout returns `{"permission":"ask"}`) and reports `postToolUse`, `afterFileEdit`, `afterShellExecution`, `afterMCPExecution`, `subagentStart`, and `subagentStop`.
- **GitHub Copilot** uses `~/.copilot/hooks/brimdeck.json`. Start a new session after enabling hooks. The desktop app, Copilot CLI and VS Code Copilot sessions load user hooks automatically. For VS Code Local sessions, add `~/.copilot/hooks` to `chat.hookFilesLocations`.
- **Windsurf, Augment Code, and Kiro** block denied pre-tool hooks with exit code `2` (fail-closed exit code `2` on dismiss/timeout so unapproved actions are never silently allowed, with no "Handle in tool" hand-back button); **Gemini CLI** emits strict JSON `{"decision":"allow|deny"}` on stdout (denying blocks immediately, while passing the hook does not override Gemini CLI's own `ASK_USER` terminal confirmation policy). All four default to "Notice only" until switched to "Island only".
- **ACP** requires an editor or plugin to copy both directions of one connection to the same `brim hook acp` process. Write one UTF-8 JSON-RPC message per line to standard input in the original order. BrimDeck matches session creation and turn completion replies by request ID. The island shows permission requests for you to answer in the original tool. For status updates alone, you can also use `brim agent report` below.
- **Grok Build** uses one switch for desktop and CLI. If you install the CLI after turning on desktop hooks, choose “Update the hooks” on this row. In an interactive CLI session, hooks run once you trust the project folder. When you set `GROK_HOME`, the CLI hooks live in `hooks\brimdeck.json` under that folder. BrimDeck ignores duplicate reports from Claude Code hooks that Grok Build also runs.
- **CodeAgent, Qoder and Qoder CN** use Claude Code's hook format; BrimDeck installs and answers in that format. When the Qoder and Qoder CN CLIs ask a question, their own prompt and the island both work; the desktop apps and CodeAgent show no question of their own while the island waits. Turning on Qoder or Qoder CN also sets the user environment variable `QODER_EXPOSE_TOKEN_USAGE=1` (Qoder CN: `QODERCN_EXPOSE_TOKEN_USAGE=1`), the "CLI and desktop tokens" switch in Settings › Quotas and usage, so that the CLI and the desktop app record token counts for the output speed of sessions and the token statistics; turning it off leaves the switch alone. A Qoder CLI or desktop app already running then records them only once opened again, the CLI from a newly opened terminal.
- **The Qoder IDE and Qoder CN IDE** read the desktop app's settings file, but their hooks behave differently: the IDE waits for the hook to return before it shows its own approval card or question. Its approvals are therefore only a reminder by default, answered on the island once "approve on the island (Qoder IDE)" is switched on; its questions are a reminder only and are answered in the IDE. The IDE ends its session after every turn, and the island keeps the session as idle.
- **WorkBuddy and WorkBuddy AI**'s hooks cannot add an "always allow" rule or answer a question (the question's hook runs only after you answered), so the island offers Allow and Deny, and questions stay in the app. By default both run commands without asking for approval, and then no approval shows on the island; a confirmation their sandbox rules ask for (such as a file write that matches an ask rule) does not reach the hooks either and shows only in the app. When WorkBuddy AI asks a question, the island shows a reminder, which closes once you answered in WorkBuddy AI.
- **OpenCode** has no command hooks. BrimDeck writes the plugin `brimdeck.js` into its plugin folder, which OpenCode loads when it starts; removing deletes the file. Restart OpenCode after installing. OpenCode's own prompt and the island's buttons work at the same time and the first answer counts; answered in OpenCode first, the notice on the island closes. The same file serves OpenCode 2.x and 1.x from 1.18.29. Whether the OpenCode desktop app loads this plugin is not verified yet. A plugin of OpenCode 2.x cannot answer a question: the island shows a reminder for one, which closes once you answered in OpenCode.
- **MiMo Code** is built on OpenCode 1.x and is connected with the same plugin. The Xiaomi MiMo desktop app empties its own plugin folder at each start and loads no user plugins; the desktop app has its own row, Xiaomi MiMo, connected through its local records.
- **Command Code**'s command hooks have no approval event, so BrimDeck writes a mod, `brimdeck.ts`, which the CLI and the desktop app load in new sessions; removing deletes the file. Command Code waits for the mod before it shows its own prompt, so by default the island only tells of its approvals and questions; with the switches on they wait on the island first, and handed back, Command Code asks as it always does. A prompt Command Code forces for safety takes no "allow" from a mod and is always confirmed in Command Code.
- **DeepSeek Harness** has no command hooks. BrimDeck writes a plugin, `brimdeck.mjs`, and adds a row that loads it at the end of `cordis.patch.yml` beside it (DeepSeek Harness's personal startup configuration, read by its desktop app, web and headless runs); removing takes out the row and deletes the plugin. Restart DeepSeek Harness after installing. DeepSeek Harness waits for the plugin before it shows its own approval and question cards, so by default the island only tells of its approvals and questions; with the switches on they wait on the island first, and handed back, DeepSeek Harness asks as it always does. A question that presents a plan for review or asks for a permission does not come to the island and is answered in DeepSeek Harness. Subagents do not show on their own; their work counts toward the session that started them. DeepSeek Harness lets no subagent ask for approval or ask a question: such a request is refused at once and shows neither on the island nor in DeepSeek Harness.
- **Kimi Code**'s hooks are `[[hooks]]` tables at the end of `config.toml`; restart Kimi Code after installing. Its hooks decide nothing: when it needs approval or asks a question, the island shows a reminder that stays, and closes it once you answered in Kimi Code.
- **TRAE and TRAE CN** each have a `hooks.json` of their own and are installed separately. After installing, turn on the configured global hooks in TRAE's Settings › Hooks, and change how hook commands run from the default, the sandbox, to running locally: in the sandbox the hooks do not run, and nothing says so. A hook cannot answer TRAE's own prompt: while TRAE waits for approval or an answer, the island shows a reminder that stays, and closes it once you answered in TRAE. When you stop a turn in TRAE, no hook runs: the session keeps showing as working, and is dropped after 30 minutes without a message.
- **ZCode**'s settings-file hooks are off by default. Installing turns on `enabled` in that file's `hooks`; removing takes it out again only when no other hooks are left there. Installing covers ZCode's own agent; the built-in agents you can pick in ZCode, such as Claude Code and Codex, use settings of their own and are not affected.
- Codex, Antigravity, Grok Build, GitHub Copilot, Windsurf, Gemini CLI, Augment Code, and Kiro have no questions a hook can answer; their questions are answered in the tool.
- Antigravity and Kimi Code run a hook as a command line. Where BrimDeck's folder has a space in its path, its short path is written (`C:\PROGRA~1\BrimDeck\brim.exe`, for example), which these tools run correctly. Codex runs a hook through PowerShell; a path with a space is written as `& 'C:\Program Files\BrimDeck\brim.exe' hook codex`.

These tools are not supported yet, and looking for tools does not list them:

| Tool | Why |
|---|---|
| QwenWork (international) | User hooks run only with some of its engines, and a hook cannot answer an approval |

## Approvals and questions

When a tool asks for approval or asks a question, a notice that stays appears on the island, and the session shows as "Approval" or "Question" on the collapsed row. Where you answer depends on whether the tool shows its own prompt while its hook waits.

### The tool and the island both answer

This covers the approvals of Claude Code, CodeAgent, the Qoder and Qoder CN desktop apps and CLIs, ZCode, OpenCode and MiMo Code, and the questions of Claude Code, the Qoder and Qoder CN CLIs and MiMo Code. The tool's own prompt shows as usual, the island can answer too, and the first answer counts:

1. The notice on the island carries buttons: an approval shows "Allow" and "Deny"; a question that is the only one, takes one choice and has 3 options or fewer shows a button for each option, which submits it as the answer. Any other question (several questions, several picks, more options, or labels that do not fit) shows "Answer", which opens the notices page. The island shows these buttons however the panel is set to open; when it opens on hover, resting on the notice opens it only after at least 0.5 seconds, so that the buttons can be reached.
2. For the other choices, hover over or click the island to open the notices page. An approval shows the command to run or the file to change, with "Allow" and "Deny". Where the tool offers other ways to allow, the island shows a button for each, with its scope, such as "Always allow echo OK * (this project)" or "Allow access to D:\Projects (this session)", and applies only the one you choose. Claude Code, CodeAgent, the Qoder and Qoder CN desktop apps and CLIs, OpenCode and MiMo Code offer them; while Claude Code is in default or accept-edits mode, you can also choose "Allow and switch to auto mode (this session)", and ZCode offers "Always allow <command> (this project)". ZCode's "Allow and switch to" cannot be chosen by a hook, so pick it in ZCode's own prompt. A question shows each question with its options, and a box below for your own answer.
3. Once you answer on the island, the tool goes on at once.
4. Answered in the tool first, the notice on the island closes by itself. For most tools that is when the action has run, you send a new prompt or the turn ends; when you refuse or stop in Claude Code, CodeAgent or Qoder, BrimDeck learns it from the session's record and closes the notice within seconds.

### The tool shows no prompt while the island waits

This covers the approvals of Codex, Grok Build, GitHub Copilot, Windsurf, Gemini CLI, Augment Code, Kiro, WorkBuddy, WorkBuddy AI and the Qoder and Qoder CN IDEs, the approvals and questions of Command Code and DeepSeek Harness, and the questions of CodeAgent, the Qoder and Qoder CN desktop apps and ZCode. These tools wait for the hook to return before showing their own prompt (or deciding allow/deny from the hook reply).

- By default the island only tells, without buttons or options; the tool shows its own prompt as usual, and the reminder closes once you answered there.
- With the tool's "Approvals" or "Questions" item changed from "Notice only" to "Island only" in the table of Settings › Notices › Agents, you answer on the island instead, and the tool shows no prompt of its own meanwhile. The tool asks as it always does when:
  - It is not answered within 30 minutes. The notice leaving the island (a flash that ended, or a staying notice that reached its longest stay) does not hand it back: the tool keeps waiting, the collapsed bar shows the session waiting, and you answer it on the notices page of the open panel.
  - The moment is set to "None" in the notice styles. The tool then shows its own prompt at once.
  - You close the notice, or choose "Handle in <tool>" or "Answer in <tool>", such as "Handle in Codex". Codex's "Allow similar commands" and Command Code's "Allow in this session / project" cannot be chosen by a hook; use this button to pick them in the tool.
  - BrimDeck is not running. The hook then ends at once, and the tool does not wait.
  - Exception for **Windsurf, Augment Code, and Kiro** (exit-code-2 fail-closed hooks): dismissing the notice or timing out returns exit code `2` and blocks the action rather than handing back to a native prompt, and no "Handle in <tool>" button is shown.
  - Note for **Gemini CLI**: clicking "Pass hook" returns `{"decision":"allow"}` to the hook; if Gemini CLI's own policy requires user confirmation (`ASK_USER`), its terminal will still prompt. Clicking "Deny" blocks immediately.

For WorkBuddy and WorkBuddy AI this comes from reading their code; it has not been checked in a real session yet.

### Reminders only

The approvals and questions of Kimi Code, TRAE and TRAE CN, and the questions of Antigravity, OpenCode 2.x, Codex (plan mode), the Qoder and Qoder CN IDEs and WorkBuddy AI, cannot be decided by a hook, or the answer's format is not confirmed yet: the island shows a reminder that stays, and closes it once you answered in the tool.

## Notice styles

"Notice styles" in Settings › Notices › Agents decides how each moment shows on the island. A style holds four moments: a new prompt, a turn is finished, a tool needs approval, a tool asks a question. "New prompt" shows each time the tool gets a new prompt, with the prompt; a session's first prompt is titled "Session started". For each you choose:

- None: nothing shows on the island. The notice still goes to the notices page.
- Text only: the island shows the icon and the words for a few seconds, without a flash or a sound; its motion and display time are those of Subtle on the notices' General page.
- General · Flash or General · Stay: as "Flash" or "Stay" is set in Settings › Notices › General.
- Its own · Flash or Its own · Stay: its own time, effect, glow color and sound.

In the "Default" style a new prompt shows as text only, and a finished turn, an approval and a question flash for 3 seconds with settings of their own and the motion "Liquid" with Glow on, so that they are told apart from apps' notices: a finished turn with a green glow and the sound "Finished", an approval with an amber glow and "Request", a question with a blue glow and "Query". Each tool uses one style, and a tool that was just turned on uses "Default". To make one tool differ from the others, choose "New style", then "Add a tool" beside "Tools using this style"; to put it back on "Default", choose × after its name. A tool turned off or removed is not listed, and uses its style again once it is turned on. When a style is deleted, the tools that used it use "Default" again. While "Default" is the only style, the styles' tabs and the list of tools do not show.

The play button at the right of each moment (Send an example) sends the island an example notice of that moment, to see how it looks.

"Restore defaults" at the top right of the page puts the "Default" style back as described above, deletes the styles you made so that every tool uses "Default", and puts every "Island only" item back to "Notice only". Tools that are on stay on.

## Collapsed row

The notch and the capsule's "Notices" part shows the agents' sessions too by default: a round icon for each active session, the tool's own program icon (its first letter when its desktop app is not installed); a tool with several sessions shows its icon once for each, at most 5 icons in all, the session that most needs you at the right. Each icon's ring shows its own session's state: turning blue while it works; yellow, with a small shake and a "!" or "?", while it waits for an approval or an answer; green with a tick once done. The words after them say what the sessions are doing: how long the only working session has run, or how many work or wait. Nothing shows without an active session. Clicking it opens the notices page.

You can switch "Notices" off, or drag it to another place, in Settings › Collapsed view › Shown content; under Settings › Notices › How notices show › Notices you can switch off "Show agents", or switch on "Stack as one group" to stack the sessions' icons with the unread notices' app icons in one group. A finished session shows for 10 minutes; a working session that sends nothing for 30 minutes counts as ended.

## Connecting other tools

Tools that are not listed can be connected too. In the "Other tools" section of the settings page, choose "How to connect" and pick one of the two ways below: once you have entered the tool's name, the window gives the settings or commands ready to copy, and says "connected" when the tool's first session arrives.

### Tools whose hooks work like Claude Code's

If the tool's hooks receive JSON on standard input with `hook_event_name` and `session_id`, and use Claude Code's event names (`SessionStart`, `UserPromptSubmit`, `PostToolUse`, `Stop`, `PermissionRequest`, `PreToolUse` and so on), use this as its hook command:

```
"C:\Program Files\BrimDeck\brim.exe" hook claude --name "Tool name"
```

- `--name` is the name BrimDeck shows; `--id` sets an id of its own, made from the name when not given.
- `--icon` sets the icon the sessions show, as `--icon` of `brim agent report` below does.
- Approvals (`PermissionRequest`) and questions (`AskUserQuestion` in `PreToolUse`) wait for an answer, so give those hooks a timeout of 30 minutes or more; the other events can run in the background.
- Whether the tool accepts the approval and the answers the hook returns depends on the tool.
- Output speed: BrimDeck does not read the session records of such a tool (it does not know where they are or how they are written). When the tool's event input has `turn_speed`, the speed shows; without it, none does:

  ```json
  "turn_speed": { "output_tokens": 1840, "gen_ms": 19200, "responses": 3, "input_tokens": 12, "cache_write": 0, "cache_read": 88000 }
  ```

  Each field means what the option of the same name in [Reporting the output speed](#reporting-the-output-speed) does: `output_tokens` and `gen_ms` are needed, the turn's whole count so far. The speed goes with that event's report to the session's last turn; a speed in an event BrimDeck does not handle is not used, so put it in `PostToolUse` and `Stop`.

### Any other tool: report the state from a script

From the tool's hooks, plugins or your own scripts, run:

```
brim agent report --tool "Tool name" --session SESSION_ID --state working --project PROJECT
```

`--state` takes:

| Value | Meaning |
|---|---|
| `started` | The session started |
| `working` | Working |
| `approval` | Waiting for approval |
| `question` | Waiting for an answer |
| `paused` | Paused |
| `done` | The turn finished |
| `failed` | Turn failed |
| `interrupted` | Turn interrupted |
| `idle` | Idle, waiting for the next prompt |
| `disconnected` | Session or bridge disconnected |
| `ended` | The session ended; it leaves the collapsed row |

Optional: `--title` for the current task, `--message` for the last reply, `--icon` for the session's icon, plus extended metadata flags (`--workspace`, `--host-app`, `--env`, `--remote-host`, `--tool-name`, `--parent-session`, `--model`, `--read-only`; see `brim --help`).

`--icon` takes the path of a picture file on a local drive: PNG, ICO, JPEG or BMP, at most 2 MB and 1024 pixels a side. Web addresses and files on network shares are not taken. BrimDeck scales the picture down to at most 128 pixels a side, keeps a copy, and uses only the copy from then on: moving or deleting the file does not change the session's icon. Later reports of the session without `--icon` keep its icon; after the picture at the same path changes, the next report with `--icon` updates it; `none` takes the session's icon away. A session without an icon shows the tool's first letter.

When the file is missing or of another kind, the command says why, and the state is still reported.

#### Reporting the output speed

The output speed (tok/s) on the notices page can be reported from a script too:

```
brim agent report --tool "Tool name" --session SESSION_ID --turn TURN_ID --output-tokens 1840 --gen-ms 19200
```

- `--output-tokens` is the turn's output tokens so far, `--gen-ms` the milliseconds the model spent writing them (from sending each request to the end of its response; time spent running tools or waiting for the user is not counted). Both are needed.
- Each report gives the turn's whole count so far, not what was added; a report sent twice or lost counts nothing wrong.
- Optional: `--responses` for the number of responses, `--input-tokens`, `--cache-write` and `--cache-read` for the input, cache write and cache read tokens. The figures given are shown in the session's figures; those not given show "—".
- `--turn` names the turn: a report that starts a turn (`--state working` with `--title`) and gives `--turn` names that turn so; a speed reported without `--turn` goes to the session's last turn.
- A report of the speed alone may leave out `--state`, and the session's state stays as it was; the speed may also go with a state, such as `--state done` with the turn's final speed.
- When the session or the turn is not known, the command ends with exit code 2 and says why.
- A speed BrimDeck reads from a session's records itself does not replace one a script or a hook reported.

To approve on the island, send a notice with buttons that waits for the result, and go on by the key it prints:

```
brim notify send "Wants to run a command" -b "npm test" -s "Tool name" --action allow=Allow --action deny=Deny --timeout 5m
```

With exit code 0, standard output holds the key of the chosen button; with 4 (closed) or 5 (timed out), go back to the tool's own flow. See `brim --help` for every option.
