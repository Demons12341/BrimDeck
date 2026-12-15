using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Agents;

namespace ReadmeMedia;

// The "Agent" settings page, its tools by where they are: nothing looked for yet; looked for, with nothing found and distributions
// whose notices are off; no WSL; tools found in Windows and in some distributions while one is left out and one is stopped; one
// distribution being looked in; tools found earlier in a distribution whose notices are now off; a root user and two users; a long
// name; and the English words. The distributions, their tools and the hooks' states are made up here, so no WSL file is read and
// wsl.exe is not run. For checking, not for the README.
internal sealed partial class Renderer
{
    private async Task AgentWslScene()
    {
        _settings.Animations = false; _settings.NoticesPage = true;
        var center = Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!;
        Program.SetProperty(app, "Notices", center);

        // distros: installed; enabled: notices on; found: WSL tools listed; installed: their hooks in place; stopped: not read yet.
        async Task Shot(string name, string[] distros, string[] enabled, WslAgentEntry[] found, string[] installed, string[] stopped,
            string[]? windows = null, double height = 760, SettingsTheme theme = SettingsTheme.Light, bool? looked = null, string? lookingIn = null)
        {
            _settings.AgentHarnessesFound = [.. windows ?? []];
            _settings.AgentHarnessesSeen = [];
            _settings.NoticeWslDistros = [.. enabled];
            _settings.AgentWslFound = [.. found];
            await SettingsPage(name, 21, height: height, theme: theme, prepare: window =>
            {
                Program.SetField(window, "AgentHookState", (Func<AgentHarness, HookState>)(_ => HookState.Installed));
                Program.SetField(window, "AgentBrimPresent", (Func<bool>)(() => true));
                Program.SetField(window, "AgentWslDistros", (Func<IReadOnlyList<string>>)(() => distros));
                Program.SetField(window, "_agentsLooked", looked ?? (found.Length > 0 || windows is { Length: > 0 }));
                Program.SetField(window, "_agentsLooking", lookingIn is not null);
                Program.SetField(window, "_agentsLookingDistro", lookingIn);
                var states = (Dictionary<string, HookState>)typeof(SettingsWindow).GetField("s_agentWslStates", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
                var brims = (Dictionary<string, bool>)typeof(SettingsWindow).GetField("s_agentWslHasBrim", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
                states.Clear(); brims.Clear();
                var checkedKeys = (HashSet<string>)Program.Field(window, "_agentWslChecked")!;
                var stoppedKeys = (HashSet<string>)Program.Field(window, "_agentWslStopped")!;
                foreach (var entry in found)
                {
                    checkedKeys.Add(entry.Key);
                    if (stopped.Contains(entry.Distro)) { stoppedKeys.Add(entry.Key); continue; }
                    states[entry.Key] = installed.Contains(entry.Key) ? HookState.Installed : HookState.Missing;
                    brims[entry.Key] = true;
                }
            });
        }

        WslAgentEntry claude = new("claude", "Ubuntu", "/home/alice"), codex = new("codex", "Ubuntu", "/home/alice"), arch = new("claude", "Arch", "/home/alice");
        WslAgentEntry debian = new("claude", "Debian", "/home/bob"), root = new("claude", "Ubuntu", "/root"), carol = new("claude", "Ubuntu", "/home/carol");
        foreach (var theme in new[] { SettingsTheme.Light, SettingsTheme.Dark })
        {
            string tail = theme == SettingsTheme.Light ? "light" : "dark";
            await Shot("agent-wsl-unlooked-" + tail, ["Ubuntu", "Debian"], [], [], [], [], theme: theme);
            await Shot("agent-wsl-looked-none-" + tail, ["Ubuntu", "Debian"], [], [], [], [], theme: theme, looked: true);
            await Shot("agent-wsl-nowsl-looked-" + tail, [], [], [], [], [], windows: ["claude"], theme: theme);
            await Shot("agent-wsl-found-" + tail, ["Ubuntu", "Debian", "Arch"], ["Ubuntu", "Arch"], [claude, codex, arch], [claude.Key], ["Arch"], windows: ["claude"], theme: theme, height: 900);
        }
        await Shot("agent-wsl-nothing", [], [], [], [], [], looked: true);
        await Shot("agent-wsl-looking-debian", ["Ubuntu", "Debian"], ["Ubuntu", "Debian"], [claude], [claude.Key], [], windows: ["claude"], lookingIn: "Debian");
        await Shot("agent-wsl-off-with-tools", ["Ubuntu", "Debian"], ["Ubuntu"], [claude, debian], [claude.Key, debian.Key], [], windows: ["claude"]);
        await Shot("agent-wsl-users", ["Ubuntu"], ["Ubuntu"], [claude, carol, root], [claude.Key], [], windows: ["claude"]);
        await Shot("agent-wsl-long", ["Ubuntu-24.04-Development-Workstation-With-A-Very-Long-Name-For-Testing-Its-Width", "Debian"], [], [], [], [], looked: true);
        string language = Loc.Language;
        Loc.Use(Loc.English);
        await Shot("agent-wsl-found-en", ["Ubuntu", "Debian", "Arch"], ["Ubuntu", "Arch"], [claude, codex, arch], [claude.Key], ["Arch"], windows: ["claude"], height: 900);
        await Shot("agent-wsl-unlooked-en", ["Ubuntu", "Debian"], [], [], [], []);
        await Shot("agent-wsl-nothing-en", [], [], [], [], [], looked: true);
        Loc.Use(language);
        _settings.NoticeWslDistros = []; _settings.AgentWslFound = []; _settings.AgentHarnessesFound = [];
    }
}
