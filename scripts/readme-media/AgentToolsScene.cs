using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Agents;

namespace ReadmeMedia;

// The top of the "AI coding tools" settings page, its tools' table, in each of its states: all sixteen tools found and off; some
// turned on, connected or with steps left; two tools only; the card of two steps and of one; the cards of an update, a settings
// file that cannot be read and a failed install; nothing looked for; nothing found; brim.exe missing. Whether each tool's hooks
// are in place and whether brim.exe is there are made up here, so no file is read or written. Each state in the light and the
// dark theme. For checking, not for the README.
internal sealed partial class Renderer
{
    private async Task AgentToolsScene()
    {
        _settings.Animations = false; _settings.NoticesPage = true;
        var center = Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!;
        Program.SetProperty(app, "Notices", center);
        string[] all = [.. AgentHarnesses.All.Select(h => h.Id)];

        // states: each tool's hooks (missing where not named); seen: connected; flyout: the card open; problem: a failed install.
        async Task Shot(string name, string[] found, Dictionary<string, HookState> states, string[] seen, double height,
            bool brim = true, bool looked = false, string? flyout = null, (string Id, string Reason)? problem = null, string[]? approvals = null, string[]? questions = null, bool tips = false, double width = 960,
            string[]? desktopOn = null, bool plugin = false, bool findable = true, string install = "None")
        {
            _settings.AgentDesktopOn = [.. desktopOn ?? []];
            var installs = typeof(SettingsWindow).GetNestedType("DoubaoInstall", Program.Any)!;
            typeof(SettingsWindow).GetField("s_doubaoInstall", Program.Any)!.SetValue(null, Enum.Parse(installs, install));
            _settings.AgentHarnessesFound = [.. found];
            _settings.AgentHarnessesSeen = [.. seen];
            _settings.AgentApprovalsHeld = [.. approvals ?? []];
            _settings.AgentQuestionsHeld = [.. questions ?? []];
            foreach (var theme in new[] { SettingsTheme.Light, SettingsTheme.Dark })
                await SettingsPage($"{name}-{(theme == SettingsTheme.Light ? "light" : "dark")}", 21, height: height, tips: tips && theme == SettingsTheme.Light, theme: theme, width: width, prepare: window =>
                {
                    Program.SetField(window, "AgentHookState", (Func<AgentHarness, HookState>)(h => states.GetValueOrDefault(h.Id, HookState.Missing)));
                    Program.SetField(window, "AgentBrimPresent", (Func<bool>)(() => brim));
                    Program.SetField(window, "AgentHookChange", (Func<AgentHarness, bool, string?>)((_, _) => null));
                    Program.SetField(window, "_agentsLooked", looked);
                    Program.SetField(window, "_agentFlyout", flyout);
                    Program.SetField(window, "DoubaoPluginState", (Func<HookState>)(() => plugin ? HookState.Installed : HookState.Missing));
                    Program.SetField(window, "BrimFindable", (Func<bool>)(() => findable));
                    if (problem is { } p) ((Dictionary<string, (bool, string)>)Program.Field(window, "_agentProblems")!)[p.Id] = (true, p.Reason);
                });
        }
        var none = new Dictionary<string, HookState>();
        Dictionary<string, HookState> On(params string[] ids) => ids.ToDictionary(id => id, _ => HookState.Installed);

        await Shot("agent-tools-off", all, none, [], 1500, tips: true);
        var mixed = On("claude", "codex", "antigravity", "qoder", "opencode", "commandcode", "trae", "zcode");
        await Shot("agent-tools-mixed", all, mixed, ["claude", "antigravity", "qoder", "commandcode", "zcode"], 1500, approvals: ["qoder", "commandcode"], questions: ["commandcode"]);
        // Every tool on, as on a computer with all of them: "Connected", "No session yet" and the steps left side by side, the words of each status ending at the same place.
        await Shot("agent-tools-on", all, On(all), ["claude", "antigravity", "codeagent", "workbuddy"], 1500);
        await Shot("agent-tools-two", ["claude", "cursor"], On("claude", "cursor"), ["claude", "cursor"], 560);
        await Shot("agent-tools-steps-two", ["claude", "trae"], On("claude", "trae"), ["claude"], 640, flyout: "trae");
        await Shot("agent-tools-steps-one", ["claude", "codex"], On("claude", "codex"), ["claude"], 640, flyout: "codex");
        await Shot("agent-tools-outdated", ["claude", "cursor"], new() { ["claude"] = HookState.Outdated }, [], 600, flyout: "claude");
        await Shot("agent-tools-unreadable", ["codex", "cursor"], new() { ["codex"] = HookState.Unreadable }, [], 600, flyout: "codex");
        await Shot("agent-tools-failed", ["kimi", "cursor"], none, [], 600, flyout: "kimi",
            problem: ("kimi", Loc.T("文件正由另一进程使用，无法写入。请关闭占用它的程序后重新开启。", "The file is in use by another process. Close the program that holds it, then install again.")));
        await Shot("agent-tools-unlooked", [], none, [], 600);
        await Shot("agent-tools-none", [], none, [], 600, looked: true);
        await Shot("agent-tools-nobrim", ["claude", "codex"], none, [], 600, brim: false);
        await Shot("agent-tools-narrow-mixed", all, mixed, ["claude", "antigravity"], 1500, approvals: ["qoder"], width: 840);
        // The desktop clients after the tools with hooks: off; on in each state; Doubao's cards (one step left, the upload by hand,
        // brim not found, turned off with its plugin still in the account) and while it installs.
        string[] desktop = ["claude", "codex", "doubao", "dola", "grokbot", "mimo-desktop"];
        await Shot("agent-desktop-off", desktop, On("claude"), ["claude"], 760);
        await Shot("agent-desktop-on", desktop, On("claude"), ["claude", "dola"], 760, desktopOn: ["doubao", "dola", "grokbot", "mimo-desktop"], plugin: true, flyout: "doubao");
        await Shot("agent-desktop-installing", desktop, On("claude"), ["claude"], 760, desktopOn: ["doubao"], install: "Installing");
        await Shot("agent-desktop-manual", desktop, On("claude"), ["claude"], 900, desktopOn: ["doubao"], install: "Failed", flyout: "doubao");
        await Shot("agent-desktop-new", desktop, On("claude"), ["claude"], 900, desktopOn: ["doubao"], flyout: "doubao");
        await Shot("agent-desktop-nobrim", desktop, On("claude"), ["claude"], 760, desktopOn: ["doubao"], findable: false, flyout: "doubao");
        await Shot("agent-desktop-off-plugin", desktop, On("claude"), ["claude"], 900, plugin: true, flyout: "doubao");
        await Shot("agent-desktop-connected", desktop, On("claude"), ["claude", "doubao", "dola", "mimo-desktop"], 760, desktopOn: ["doubao", "dola", "grokbot", "mimo-desktop"], plugin: true);
        _settings.AgentDesktopOn = [];
        _settings.AgentApprovalsHeld = ["qoder", "commandcode"]; _settings.AgentQuestionsHeld = ["commandcode"];
        foreach (double width in new[] { 960.0, 840 }) Centers(all.ToDictionary(id => id, id => mixed.GetValueOrDefault(id, HookState.Missing)), width);
        // Cells and statuses laid out and drawn at each display scale, to measure where the dots and arrows stand against the
        // words' ink (the pictures above are laid out at 100 % and drawn larger).
        foreach (double scale in new[] { 1.0, 1.25, 1.5, 2.0 }) await InkCells(scale);
    }

    // Each kind of cell and status, made afresh (an element that has been in a window keeps that window's scale) and drawn alone
    // at the scale it is laid out for: agent-tools-ink-<scale>-<n>.png, measured by the ink of the dot, the words and the arrow.
    private async Task InkCells(double scale)
    {
        _settings.Theme = SettingsTheme.Light;
        _settings.AgentApprovalsHeld = ["commandcode"];
        _settings.AgentHarnessesSeen = ["claude"];
        var window = new SettingsWindow(app);
        var codex = AgentHarnesses.Find("codex")!; var command = AgentHarnesses.Find("commandcode")!; var claude = AgentHarnesses.Find("claude")!;
        Type[] cell = [typeof(string), typeof(AgentAnswer), typeof(bool), typeof(bool), typeof(string), typeof(Func<string>)];
        System.Windows.FrameworkElement Cell(AgentHarness h, AgentAnswer answer, bool question)
            => (System.Windows.FrameworkElement)Program.Call(window, "AnswerCell", cell, h.Id, answer, question, true, h.Name, null)!;
        System.Windows.FrameworkElement Status(AgentHarness h, HookState state)
            => (System.Windows.FrameworkElement)((System.Runtime.CompilerServices.ITuple)Program.Call(window, "AgentStatus", [typeof(AgentHarness), typeof(HookState)], h, state)!)[0]!;
        var parts = new System.Windows.FrameworkElement[]
        {
            Cell(codex, AgentAnswer.Choice, false), Cell(command, AgentAnswer.Choice, false), Cell(claude, AgentAnswer.Both, true), Cell(codex, AgentAnswer.Notice, true),
            Status(codex, HookState.Installed), Status(claude, HookState.Outdated), Status(claude, HookState.Installed), Status(codex, HookState.Unreadable),
            // A choice of a tool that is off: no button.
            (System.Windows.FrameworkElement)Program.Call(window, "AnswerCell", cell, codex, AgentAnswer.Choice, false, false, codex.Name, null)!
        };
        for (int i = 0; i < parts.Length; i++)
        {
            var host = new System.Windows.Controls.Border { Child = parts[i], Padding = new System.Windows.Thickness(12, 8, 30, 8),
                Background = (System.Windows.Media.Brush)window.Resources["SettingsSurface"], Resources = window.Resources,
                UseLayoutRounding = true, SnapsToDevicePixels = true }; // as the settings window lays out
            System.Windows.Media.TextOptions.SetTextFormattingMode(host, System.Windows.Media.TextFormattingMode.Ideal);
            System.Windows.Media.VisualTreeHelper.SetRootDpi(host, new System.Windows.DpiScale(scale, scale));
            host.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity)); host.Arrange(new System.Windows.Rect(host.DesiredSize));
            await Settle(); host.UpdateLayout();
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(host.ActualWidth * scale), (int)Math.Ceiling(host.ActualHeight * scale),
                96 * scale, 96 * scale, System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render(host); bitmap.Freeze();
            Write(bitmap, System.IO.Path.Combine(output, $"agent-tools-ink-{scale * 100:0}-{i + 1}.png"));
            // A choice again with the fill it shows under the pointer, to measure the fill against the words' letters.
            if (parts[i] is System.Windows.Controls.Panel { Tag: System.Windows.Controls.Button button }
                && button.Template.FindName("Chrome", button) is System.Windows.Controls.Border chrome)
            {
                chrome.Background = (System.Windows.Media.Brush)window.Resources["SettingsFillHover"];
                host.UpdateLayout();
                var hovered = new System.Windows.Media.Imaging.RenderTargetBitmap(bitmap.PixelWidth, bitmap.PixelHeight, 96 * scale, 96 * scale, System.Windows.Media.PixelFormats.Pbgra32);
                hovered.Render(host); hovered.Freeze();
                Write(hovered, System.IO.Path.Combine(output, $"agent-tools-hover-{scale * 100:0}-{i + 1}.png"));
                chrome.ClearValue(System.Windows.Controls.Border.BackgroundProperty);
            }
        }
        Console.WriteLine($"agent-tools-ink-{scale * 100:0}");
        try { window.Close(); } catch (ArgumentOutOfRangeException) { }
    }

    // Checks the columns' alignment by measuring: the middle of each column title and of each cell's dot and words (a choice's
    // arrow left out), across the window, printed as the largest distance from the title's middle in each column.
    private void Centers(Dictionary<string, HookState> states, double width)
    {
        var window = new SettingsWindow(app);
        Program.SetField(window, "AgentHookState", (Func<AgentHarness, HookState>)(h => states[h.Id]));
        Program.SetField(window, "AgentBrimPresent", (Func<bool>)(() => true));
        window.ShowPage(21);
        var root = window.RootVisual;
        root.Resources = window.Resources; window.Content = null;
        root.Measure(new System.Windows.Size(width, 1500)); root.Arrange(new System.Windows.Rect(0, 0, width, 1500)); for (int i = 0; i < 3; i++) root.UpdateLayout();
        var heads = new Dictionary<int, double>();
        var cells = new Dictionary<int, List<double>>();
        void Walk(System.Windows.DependencyObject parent)
        {
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
                if (child is System.Windows.FrameworkElement element && System.Windows.Media.VisualTreeHelper.GetParent(element) is System.Windows.Controls.Grid grid
                    && grid.ColumnDefinitions.Count == 5 && System.Windows.Controls.Grid.GetColumn(element) is 2 or 3 && element.ActualWidth > 0)
                {
                    int column = System.Windows.Controls.Grid.GetColumn(element);
                    // A choice: the dot and the words over its button are what is centered.
                    var measured = element is System.Windows.Controls.Panel { Tag: System.Windows.Controls.Button } holder ? (System.Windows.FrameworkElement)holder.Children[1] : element;
                    double middle = measured.TranslatePoint(new System.Windows.Point(measured.ActualWidth / 2, 0), root).X;
                    if (grid.MinHeight == 34) heads[column] = middle; else (cells.TryGetValue(column, out var list) ? list : cells[column] = []).Add(middle);
                }
                Walk(child);
            }
        }
        Walk(root);
        foreach (var (column, list) in cells)
            Console.WriteLine($"agent-tools centers at {width}: column {column} title {heads[column]:0.00}, {list.Count} cells, furthest {list.Max(x => Math.Abs(x - heads[column])):0.00} DIP away");
        try { window.Close(); } catch (ArgumentOutOfRangeException) { }
    }
}
