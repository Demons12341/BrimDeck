using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Native;

namespace BrimDeck;

// "Agent" (AgentsSettingsPage): finds the coding agents installed on this PC and turns each on or off, which adds BrimDeck's
// hooks to its settings or takes them out again. The tools' table says where each tool's approvals and questions are answered,
// and what is still to do once one is on (SettingsAgents.Tools.cs); the styles of the tools' notices and the way to connect a
// tool that is not listed follow (AgentStylesSection, OtherToolsSection), and last what a session shows of its usage (AgentFiguresSection).
public sealed partial class SettingsWindow
{
    internal const int AgentsSettingsPage = 21;
    // Why the last turning on (On) or off of a tool failed, by the tool's id, until the tool is turned on or off again or the tools
    // are looked for again.
    private readonly Dictionary<string, (bool On, string Reason)> _agentProblems = new(StringComparer.Ordinal);
    // Set once the user looked for the tools while this window is open: the page then says what was found.
    private bool _agentsLooked;
    // Set while a background lookup runs (so WSL distros never block the UI thread); the one distribution looked in alone, if so.
    private bool _agentsLooking;
    private string? _agentsLookingDistro;
    // Process-level cache of last-known WSL hook states and brim-runtime presence (keyed by WslAgentEntry.Key),
    // so reopening Settings shows the last result without waking stopped WSL distributions.
    private static readonly Dictionary<string, HookState> s_agentWslStates = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, bool> s_agentWslHasBrim = new(StringComparer.Ordinal);
    // Per-window keys already probed (or confirmed stopped) so rebuilding the page never loops on stopped distros.
    private readonly HashSet<string> _agentWslChecked = new(StringComparer.Ordinal);
    private readonly HashSet<string> _agentWslStopped = new(StringComparer.Ordinal);
    // Per-target mutation versions and in-flight keys so stale background reads never overwrite user toggles and WSL I/O stays off the UI thread.
    private readonly Dictionary<string, int> _agentWslVersions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _agentBusy = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HookState> _agentStates = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Action> _agentRows = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Action> _agentPlaces = new(StringComparer.OrdinalIgnoreCase);
    private Action? _refreshAgentHead, _refreshAgentStyles, _refreshStyleUsers;
    private readonly HashSet<string> _agentSeenRows = new(StringComparer.Ordinal);
    private int _agentOperation;

    private void ClearAgentRows()
    {
        _agentOperation++;
        _agentRows.Clear();
        _agentPlaces.Clear();
        _agentSeenRows.Clear();
        _agentStates.Clear();
        _agentGrids.Clear();
        _agentFlyoutCard = _agentFlyoutAnchor = null;
        _refreshAgentHead = _refreshAgentStyles = _refreshStyleUsers = null;
    }

    private void RefreshAgentRows(IEnumerable<string> keys)
    {
        if (_page != AgentsSettingsPage) return;
        using (OwnFonts())
        {
            foreach (string key in keys)
                if (_agentRows.TryGetValue(key, out var refresh)) refresh();
            foreach (var place in _agentPlaces.Values) place();
            _refreshAgentHead?.Invoke();
            _refreshAgentStyles?.Invoke();
        }
    }
    private bool _agentWslStatesLoading;

    // A Windows or WSL tool row in the "Agent" table.
    private sealed record AgentTarget(AgentHarness Harness, WslAgentEntry? Wsl)
    {
        public string Key => Wsl is null ? Harness.Id : Wsl.Key;
        public string SeenKey => Wsl is null ? Harness.Id : WslAgentHarnesses.SeenKey(Wsl.Distro, Harness.Id);
        public bool IsWsl => Wsl is not null;
        // Qoder's step is for the token switch, a Windows user variable that Qoder in WSL never sees (SwitchOnQoderTokens).
        public IReadOnlyList<Func<string>> Steps => Wsl is not null && Harness.Id is "qoder" or "qoder-cn" ? [] : Harness.Steps;
        public bool NeedsWslNotices(DeckSettings settings)
            => Wsl is not null && !settings.NoticeWslDistros.Contains(Wsl.Distro, StringComparer.OrdinalIgnoreCase);
    }

    // brim.exe beside BrimDeck (or the development router BRIMDECK_HOOK_BRIM names), as the hooks run it; the hooks need it, so
    // without it nothing can be turned on.
    private static string BrimFile => BrimCommand.HookFile;

    // Whether each tool's hooks are in place, whether brim.exe is there, and the change of a tool's hooks (on: install; null when
    // done, else why not). The rendering of this page for checking puts its own in their place, so that no file is read or written.
    internal Func<AgentHarness, HookState> AgentHookState = harness => AgentHookFiles.State(harness, AgentPaths.Current(), BrimFile);
    internal Func<bool> AgentBrimPresent = () => File.Exists(BrimFile);
    internal Func<AgentHarness, bool, string?> AgentHookChange = (harness, on)
        => on ? AgentHookFiles.Install(harness, AgentPaths.Current(), BrimFile) : AgentHookFiles.Uninstall(harness, AgentPaths.Current());
    internal Func<IReadOnlyList<string>> AgentWslDistros = WslLocations.Distributions;
    internal Func<Task<HashSet<string>>> AgentWslRunningDistros = () => WslNoticeBridge.RunningDistributionsAsync(CancellationToken.None, anyWsl1: true);
    internal Func<IReadOnlyList<string>, List<WslAgentEntry>> AgentWslDiscover = distros => WslAgentHarnesses.Discover(distros);
    internal Func<WslAgentEntry, AgentHarness, HookState> AgentWslHookState = (entry, harness) => WslAgentHarnesses.State(entry, harness);
    internal Func<WslAgentEntry, bool> AgentWslBrimPresent = entry => entry.HasBrimRuntime();
    internal Func<WslAgentEntry, AgentHarness, bool, string?> AgentWslHookChange = (entry, harness, on)
        => on ? WslAgentHarnesses.Install(entry, harness) : WslAgentHarnesses.Uninstall(entry, harness);

    // Read the local files before building the page, without blocking another navigation click.
    // Tools undergoing a write are read when the page is built so a completion cannot be lost.
    private sealed record AgentRead(Dictionary<string, HookState> Hooks, HookState? Doubao);
    private Task<AgentRead> ReadAgentsAsync()
    {
        var tools = S.AgentHarnessesFound.Select(AgentHarnesses.Find).OfType<AgentHarness>()
            .Where(tool => !_agentBusy.ContainsKey(tool.Id)).ToArray();
        bool doubao = S.AgentHarnessesFound.Contains(DesktopAgents.Doubao)
            && s_doubaoInstall is not (DoubaoInstall.Installing or DoubaoInstall.Updating);
        return Task.Run(() =>
        {
            var states = new Dictionary<string, HookState>(StringComparer.Ordinal);
            foreach (var tool in tools) states[tool.Id] = AgentHookState(tool);
            return new AgentRead(states, doubao ? DoubaoPluginState() : null);
        });
    }

    private void AgentsSettings(AgentRead? read)
    {
        var intro = TextLine(Loc.T("开启后，岛上显示工具的会话状态，并在每轮对话完成时发出通知。审批与提问能否在岛上处理，见下表。",
            "Once a tool is turned on, the island shows its sessions’ state and tells you when a turn finishes. The table shows whether each tool’s approvals and questions can be answered on the island."), 12.5, TextSecondary);
        intro.TextWrapping = TextWrapping.Wrap; intro.Margin = new Thickness(0, 0, 0, 24);
        intro.Inlines.Add(new Run(" "));
        intro.Inlines.Add(InlineLink(Loc.T("使用说明 ↗", "How it works ↗"), Updates.GitHubUpdates.RepositoryUrl + Loc.T("/blob/main/docs/zh-CN/agents.md", "/blob/main/docs/en-US/agents.md")));
        _content.Children.Add(intro);

        bool brim = AgentBrimPresent();
        var winTargets = S.AgentHarnessesFound.Select(AgentHarnesses.Find).OfType<AgentHarness>().Select(h => new AgentTarget(h, null)).ToList();
        var wslTargets = S.AgentWslFound
            .Select(e => (Entry: e, Harness: AgentHarnesses.Find(e.HarnessId)))
            .Where(x => x.Harness is not null)
            .Select(x => new AgentTarget(x.Harness!, x.Entry))
            .ToList();
        List<AgentTarget> targets = [.. winTargets, .. wslTargets];

        var states = _agentStates;
        foreach (var t in winTargets)
            states[t.Key] = read is not null && read.Hooks.TryGetValue(t.Key, out var state) ? state : AgentHookState(t.Harness);
        var toProbe = new List<AgentTarget>();
        foreach (var t in wslTargets)
        {
            states[t.Key] = s_agentWslStates.TryGetValue(t.Key, out var cached) ? cached : HookState.Missing;
            if (!_agentWslChecked.Contains(t.Key) && !_agentBusy.ContainsKey(t.Key)) toProbe.Add(t);
        }
        if (toProbe.Count > 0 && !_agentWslStatesLoading) LoadWslAgentStates(toProbe);

        // "重新查找" once there is a list to look again for; until then the empty table holds the button that looks.
        Button? again = null;
        if (targets.Count > 0 || _agentsLooked)
        {
            again = ActionButton(_agentsLooking ? Loc.T("正在查找…", "Looking…") : Loc.T("重新查找", "Look again"), () => FindAgents());
            again.Style = (Style)FindResource("SettingsOutlineButton");
            again.IsEnabled = !_agentsLooking;
        }
        var desktop = S.AgentHarnessesFound.Select(DesktopAgents.Find).OfType<DesktopAgent>().ToList();
        _doubaoState = desktop.Any(t => t.Id == DesktopAgents.Doubao) ? read?.Doubao ?? DoubaoPluginState() : HookState.Missing;
        SectionTitle(Loc.T("本机的工具", "Tools on this PC"), again, () => Loc.T(
            $"支持：{SupportedAgents()}。\n不支持：{UnsupportedAgents()}。\n开启时，多数工具在设置文件中加入 Hooks，关闭时删除；豆包在你的账号中安装插件；Dola、Grok Bot、小米 MiMo 桌面版只读取本机记录，不修改工具。",
            $"Supported: {SupportedAgents()}.\nNot supported: {UnsupportedAgents()}.\nMost tools get hooks in their settings file when turned on, removed when turned off. Doubao gets a plugin in your account. Dola, Grok Bot and Xiaomi MiMo desktop are only read from their local records; nothing of theirs is changed."));
        WatchAgents(targets, [.. desktop.Select(tool => tool.Id)]);
        AgentToolsGroup(targets, states, brim, desktop);

        var active = new List<IAgentTool>();
        _refreshAgentStyles = () =>
        {
            var next = targets.Where(t => IsOn(states[t.Key])).Select(t => (IAgentTool)t.Harness).DistinctBy(h => h.Id)
                .Concat(desktop.Where(tool => S.AgentDesktopOn.Contains(tool.Id))).ToList();
            if (active.SequenceEqual(next)) return;
            active.Clear();
            active.AddRange(next);
            _refreshStyleUsers?.Invoke();
        };
        _refreshAgentStyles();
        AgentStylesSection(active);
        OtherToolsSection();
        AgentFiguresSection();
    }

    // Probes only currently running WSL distributions on page open so stopped distributions are never woken by
    // \\wsl.localhost access; stopped distributions keep their last cached state until the user clicks Look again or toggles them.
    private void LoadWslAgentStates(List<AgentTarget> targets)
    {
        _agentWslStatesLoading = true;
        var getRunning = AgentWslRunningDistros;
        var checkState = AgentWslHookState;
        var checkBrim = AgentWslBrimPresent;
        var versions = targets.ToDictionary(t => t.Key, t => _agentWslVersions.GetValueOrDefault(t.Key), StringComparer.Ordinal);
        Task.Run(async () =>
        {
            var running = await getRunning();
            var runningKeys = WslAgentHarnesses.RunningEntries(targets.Select(t => t.Wsl!), running)
                .Select(e => e.Key).ToHashSet(StringComparer.Ordinal);
            var results = new List<(string Key, bool Running, HookState State, bool HasBrim)>(targets.Count);
            foreach (var t in targets)
            {
                if (!runningKeys.Contains(t.Key))
                {
                    results.Add((t.Key, false, default, default));
                    continue;
                }
                results.Add((t.Key, true, checkState(t.Wsl!, t.Harness), checkBrim(t.Wsl!)));
            }
            return results;
        })
            .ContinueWith(task => Dispatcher.BeginInvoke(() =>
            {
                _agentWslStatesLoading = false;
                if (!task.IsCompletedSuccessfully) return;
                var changed = new List<string>();
                foreach (var (key, isRunning, state, hasBrim) in task.Result)
                {
                    _agentWslChecked.Add(key);
                    if (_agentBusy.ContainsKey(key) || _agentWslVersions.GetValueOrDefault(key) != versions[key]) continue;
                    if (!isRunning)
                    {
                        if (_agentWslStopped.Add(key)) changed.Add(key);
                        continue;
                    }
                    if (_agentWslStopped.Remove(key) || !s_agentWslStates.TryGetValue(key, out var prev) || prev != state ||
                        !s_agentWslHasBrim.TryGetValue(key, out var prevBrim) || prevBrim != hasBrim) changed.Add(key);
                    s_agentWslStates[key] = state;
                    s_agentWslHasBrim[key] = hasBrim;
                    if (_agentStates.ContainsKey(key)) _agentStates[key] = state;
                }
                if (changed.Count > 0) RefreshAgentRows(changed);
            }), TaskScheduler.Default);
    }

    // Each name kept on one line where the list wraps ("TRAE CN" broke after "TRAE").
    private static string SupportedAgents() => AgentNames(AgentHarnesses.All.Select(h => h.Name).Concat(DesktopAgents.All.Select(tool => tool.Name)));

    // The tools found but not supported: they are not listed, and are named here. Why each is not is in docs/agents.md.
    private static string UnsupportedAgents() => Loc.T("QwenWork 国际版", "QwenWork (international)");

    private static string AgentNames(IEnumerable<string> names) => string.Join(Loc.T("、", ", "), names.Select(name => name.Replace(' ', ' ')));

    // Looks for the tools by their settings folders and program locations, and lists those found: in Windows and in each WSL
    // distribution whose notices are on (reading one starts it, and only those can pass a session on), or in the one distribution
    // only, whose list alone is then replaced.
    private void FindAgents(string? only = null)
    {
        if (_agentsLooking) return;
        _agentsLooking = true;
        _agentsLookingDistro = only;
        IReadOnlyList<string> enabledDistros = only is null ? [.. S.NoticeWslDistros] : [only];
        var listDistros = AgentWslDistros;
        var discoverWsl = AgentWslDiscover;
        var checkWslState = AgentWslHookState;
        var checkWslBrim = AgentWslBrimPresent;
        var startVersions = new Dictionary<string, int>(_agentWslVersions, StringComparer.Ordinal);
        if (_page == AgentsSettingsPage && _shownPopups.Count == 0) ShowPage(AgentsSettingsPage);

        Task.Run(() =>
        {
            var running = new DesktopDataDirectories();
            var paths = AgentPaths.Current() with { AppData = running.Find };
            var winFound = only is not null ? null
                : AgentHarnesses.All.Where(h => AgentHarnesses.Detected(h, paths, p => File.Exists(p) || Directory.Exists(p), running.Find)).Select(h => h.Id)
                    .Concat(DesktopAgents.All.Where(tool => DesktopAgents.Detected(tool, paths)).Select(tool => tool.Id)).ToList();
            var targetDistros = WslAgentHarnesses.TargetDistributions(listDistros(), enabledDistros);
            var wslFound = targetDistros.Count > 0 ? discoverWsl(targetDistros) : [];
            var wslStates = new Dictionary<string, HookState>(StringComparer.Ordinal);
            var wslBrims = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (var entry in wslFound)
                if (AgentHarnesses.Find(entry.HarnessId) is { } h)
                {
                    wslStates[entry.Key] = checkWslState(entry, h);
                    wslBrims[entry.Key] = checkWslBrim(entry);
                }
            return (winFound, wslFound, wslStates, wslBrims);
        }).ContinueWith(task => Dispatcher.BeginInvoke(() =>
        {
            _agentsLooking = false;
            _agentsLookingDistro = null;
            if (!task.IsCompletedSuccessfully)
            {
                if (_page == AgentsSettingsPage && _shownPopups.Count == 0) ShowPage(AgentsSettingsPage);
                return;
            }
            var (winFound, wslFound, wslStates, wslBrims) = task.Result;
            _agentsLooked = true;
            // Looking in one distribution keeps what the others had.
            bool Kept(string distro) => only is not null && !string.Equals(distro, only, StringComparison.OrdinalIgnoreCase);
            wslFound = [.. S.AgentWslFound.Where(e => Kept(e.Distro)), .. wslFound];
            var keptKeys = wslFound.Select(e => e.Key).ToHashSet(StringComparer.Ordinal);
            foreach (var oldKey in s_agentWslStates.Keys.Where(k => !keptKeys.Contains(k)).ToList())
            { s_agentWslStates.Remove(oldKey); s_agentWslHasBrim.Remove(oldKey); }
            bool Redone(string key) => S.AgentWslFound.FirstOrDefault(e => e.Key == key) is not { } entry || !Kept(entry.Distro);
            _agentWslChecked.RemoveWhere(Redone);
            _agentWslStopped.RemoveWhere(Redone);
            foreach (var (key, state) in wslStates)
            {
                _agentWslChecked.Add(key);
                if (_agentBusy.ContainsKey(key) || _agentWslVersions.GetValueOrDefault(key) != startVersions.GetValueOrDefault(key)) continue;
                s_agentWslStates[key] = state;
                s_agentWslHasBrim[key] = wslBrims.GetValueOrDefault(key);
                _agentProblems.Remove(key);
            }
            winFound ??= [.. S.AgentHarnessesFound];
            foreach (var winId in winFound) _agentProblems.Remove(winId);
            _agentFlyout = null;
            Change(s => { s.AgentHarnessesFound = winFound; s.AgentWslFound = wslFound; });
            if (_page == AgentsSettingsPage && _shownPopups.Count == 0) ShowPage(AgentsSettingsPage);
        }), TaskScheduler.Default);
    }

    // Separate Windows and WSL work so a sleeping distribution cannot delay a local tool.
    // Only the affected tools are read back. The switch stays in its row while the file is written.
    private void TurnAgents(IEnumerable<AgentTarget> targets, bool on, bool one = false)
    {
        var list = targets.Where(t => _agentBusy.TryAdd(t.Key, on)).ToList();
        if (list.Count == 0) return;
        CloseAgentFlyout(false);
        int operation = ++_agentOperation;
        foreach (var target in list)
        {
            _agentProblems.Remove(target.Key);
            if (target.IsWsl) _agentWslVersions[target.Key] = _agentWslVersions.GetValueOrDefault(target.Key) + 1;
        }
        RefreshAgentRows(list.Select(t => t.Key));
        foreach (var batch in list.GroupBy(t => t.IsWsl)) ChangeHooks([.. batch], on, one, operation);
    }

    private sealed record HookResult(AgentTarget Target, HookState State, bool HasBrim, bool StartTokens, string? Error);

    private HookResult ChangeHook(AgentTarget target, bool on)
    {
        var harness = target.Harness;
        try
        {
            if (target.Wsl is { } entry)
            {
                var error = AgentWslHookChange(entry, harness, on);
                return error is null
                    ? new(target, AgentWslHookState(entry, harness), AgentWslBrimPresent(entry), false, null)
                    : new(target, default, false, false, error);
            }
            bool tokens = on && (harness.Id is "qoder" or "qoder-cn") && !IsOn(AgentHookState(harness));
            var failed = AgentHookChange(harness, on);
            return new(target, AgentHookState(harness), false, tokens, failed);
        }
        catch (Exception ex)
        {
            return new(target, default, false, false, ex.Message);
        }
    }

    private async void ChangeHooks(List<AgentTarget> batch, bool on, bool one, int operation)
    {
        var results = await Task.Run(() => batch.Select(t => ChangeHook(t, on)).ToList());
        var tokens = new List<string>();
        foreach (var result in results)
        {
            var target = result.Target;
            string key = target.Key;
            _agentBusy.Remove(key);
            if (target.IsWsl) _agentWslVersions[key]++;
            if (result.Error is { } reason)
            {
                _agentProblems[key] = (on, reason);
                continue;
            }
            if (target.IsWsl)
            {
                s_agentWslStates[key] = result.State;
                s_agentWslHasBrim[key] = result.HasBrim;
                _agentWslChecked.Add(key);
                _agentWslStopped.Remove(key);
            }
            if (_agentStates.ContainsKey(key)) _agentStates[key] = result.State;
            if (result.StartTokens) tokens.Add(target.Harness.Id);
            if (S.AgentHarnessesSeen.Contains(target.SeenKey)) _app.ForgetAgentReport(target.SeenKey);
            if (one && on && operation == _agentOperation && _agentFlyout is null &&
                (target.Steps.Count > 0 || target.IsWsl && !result.HasBrim && !target.NeedsWslNotices(S)))
                _agentFlyout = key;
        }
        if (tokens.Count > 0) SwitchOnQoderTokens(tokens);
        RefreshAgentRows(batch.Select(t => t.Key));
    }

    private void EnableWslDistro(string distro)
    {
        _agentFlyout = null;
        foreach (var entry in S.AgentWslFound.Where(e => string.Equals(e.Distro, distro, StringComparison.OrdinalIgnoreCase)))
        {
            s_agentWslHasBrim.Remove(entry.Key);
            _agentWslChecked.Remove(entry.Key);
        }
        Change(s =>
        {
            if (!s.NoticeWslDistros.Contains(distro, StringComparer.OrdinalIgnoreCase))
                s.NoticeWslDistros.Add(distro);
        });
        ShowPage(AgentsSettingsPage);
    }

    // The first report from a listed tool changes its status to "Connected". A list the user is choosing from
    // keeps its place until it closes, then the page can show the new status.
    private void WatchAgents(IReadOnlyList<AgentTarget> targets, IReadOnlyList<string> desktop)
    {
        if (targets.Count == 0 && desktop.Count == 0) return;
        HashSet<string> Seen() => targets.Where(t => S.AgentHarnessesSeen.Contains(t.SeenKey)).Select(t => t.Key)
            .Concat(desktop.Where(S.AgentHarnessesSeen.Contains)).ToHashSet(StringComparer.Ordinal);
        var watcher = new Border();
        var retry = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        void Check()
        {
            retry.Stop();
            if (!watcher.IsLoaded || _page != AgentsSettingsPage) return;
            if (_shownPopups.Count > 0) { retry.Start(); return; }
            var seen = Seen();
            seen.SymmetricExceptWith(_agentSeenRows);
            if (seen.Count > 0) RefreshAgentRows(seen);
        }
        void Reported() => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, Check);
        retry.Tick += (_, _) => Check();
        watcher.Loaded += (_, _) => { _app.AgentSeen += Reported; Check(); };
        watcher.Unloaded += (_, _) => { _app.AgentSeen -= Reported; retry.Stop(); };
        Target.Children.Add(watcher);
    }
}
