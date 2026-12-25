using System.Diagnostics;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Native;

// A real settings window with in-memory tools. A slow or failed write must leave the
// original switch, the other tools and the current page in place.
internal static class SettingsSwitchChecks
{
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
    private static void Set(object owner, string key, object value) =>
        owner.GetType().GetField($"<{key}>k__BackingField", Fields)!.SetValue(owner, value);

    public static int Run()
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var app = (App)RuntimeHelpers.GetUninitializedObject(typeof(App));
        var settings = new DeckSettings { AgentHarnessesFound = [.. AgentHarnesses.All.Select(h => h.Id)] };
        Set(app, "Settings", settings);
        Set(app, "Exiting", true);
        using var prices = new Pricing(System.IO.Path.Combine(AppContext.BaseDirectory, "empty-settings"));
        Set(app, "Prices", prices);
        Set(app, "Updates", RuntimeHelpers.GetUninitializedObject(typeof(AppUpdates)));
        var notices = (NoticeCenter)RuntimeHelpers.GetUninitializedObject(typeof(NoticeCenter));
        Set(app, "Store", new SettingsStore(System.IO.Path.Combine(AppContext.BaseDirectory, "empty-settings")));
        typeof(NoticeCenter).GetField("_app", Fields)!.SetValue(notices, app);
        Set(notices, "Icons", new NoticeIcons(Dispatcher.CurrentDispatcher, _ => Task.FromResult<byte[]?>(null), _ => false));
        Set(app, "Notices", notices);
        var window = new SettingsWindow(app)
        {
            ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -16000, Top = -16000, AgentBrimPresent = () => true, AgentWslDistros = () => [],
            SwitchOnQoderTokens = _ => { }
        };
        var states = new Dictionary<string, HookState>();
        int reads = 0, writes = 0;
        bool fail = false, onUiThread = false;
        using var release = new ManualResetEventSlim();
        window.AgentHookState = h => { Interlocked.Increment(ref reads); return states.GetValueOrDefault(h.Id); };
        window.AgentHookChange = (h, on) =>
        {
            Interlocked.Increment(ref writes);
            onUiThread |= window.Dispatcher.CheckAccess();
            if (!onUiThread && !release.Wait(TimeSpan.FromSeconds(5))) return "timeout";
            if (fail) return "test failure";
            states[h.Id] = on ? HookState.Installed : HookState.Missing;
            return null;
        };
        try
        {
            window.ShowPage(SettingsWindow.AgentsSettingsPage);
            window.Show();
            Pump(250);
            var original = Tree(window).OfType<CheckBox>().ToArray();
            var toggle = original.Single(b => AutomationProperties.GetName(b).EndsWith(AgentHarnesses.Find("claude")!.Name, StringComparison.Ordinal));
            var shift = (TranslateTransform)toggle.Template.FindName("KnobShift", toggle);
            var samples = new HashSet<double>();
            shift.Changed += (_, _) => samples.Add(shift.X);
            int before = reads;
            var watch = Stopwatch.StartNew();
            toggle.IsChecked = true;
            watch.Stop();
            bool fast = FramePump.Every(1000d / 165) == 1;
            Pump(270);
            Console.WriteLine($"Tools {settings.AgentHarnessesFound.Count}, handler {watch.Elapsed.TotalMilliseconds:F2} ms, positions {samples.Count}, other reads {reads - before}");
            Check(!onUiThread && writes == 1 && reads == before, "The write blocked input or reread the tools.");
            Check(shift.X == 16 && (!Soft.Enabled || fast && samples.Count > 3), "The switch did not slide while the write was pending.");
            Check(FramePump.Every(1000d / 165) == 2, "The faster cadence did not end.");
            release.Set();
            Until(() => toggle.IsHitTestVisible);
            Check(reads == before + 1 && toggle.IsChecked == true, "Only the changed tool should be checked again.");
            Check(original.SequenceEqual(Tree(window).OfType<CheckBox>()), "The page replaced its switches.");
            fail = true;
            toggle.IsChecked = false;
            Until(() => toggle.IsHitTestVisible);
            Check(toggle.IsChecked == true && writes == 2, "Failure must restore the switch without a second write.");
            fail = false;
            toggle.IsChecked = false;
            Until(() => toggle.IsHitTestVisible);
            Check(toggle.IsChecked == false && writes == 3 && toggle.IsLoaded, "Turn off did not keep the switch.");

            Button Action(string name) => Tree(window).OfType<Button>().Single(b => b.Content as string == name);
            void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            string updateAll = Loc.T("全部更新", "Update all");
            states["dsh"] = HookState.Outdated;
            window.ShowPage(SettingsWindow.AgentsSettingsPage);
            Pump(100);
            Click(Tree(window).OfType<Button>().Single(b => AutomationProperties.GetName(b) ==
                "DeepSeek Harness " + Loc.T("需要更新", "Needs update")));
            Pump(50);
            Click(Action(Loc.T("更新插件", "Update plugin")));
            Until(() => states["dsh"] == HookState.Installed && Tree(window).OfType<CheckBox>().All(b => b.IsHitTestVisible));
            Check(writes == 4, "The DeepSeek Harness update must only update its plugin.");
            states["opencode"] = states["commandcode"] = states["mimo"] = states["dsh"] = HookState.Outdated;
            settings.AgentHarnessesFound.Add(DesktopAgents.Doubao);
            window.DoubaoPluginState = () => HookState.Outdated;
            window.BrimFindable = () => true;
            window.ShowPage(SettingsWindow.AgentsSettingsPage);
            Pump(100);
            Click(Action(updateAll));
            Until(() => Tree(window).OfType<CheckBox>().All(b => b.IsHitTestVisible));
            Check(writes == 8 && Action(updateAll).Visibility == Visibility.Collapsed, $"Update all left {writes} writes, {Action(updateAll).Visibility}, {string.Join(", ",states.Where(s=>s.Value == HookState.Outdated).Select(s=>s.Key))}");
            Check(states.Values.All(s => s != HookState.Outdated) && !settings.AgentDesktopOn.Contains(DesktopAgents.Doubao),
                "Update all must refresh each outdated plugin once and leave disabled Doubao alone.");
            settings.AgentDesktopOn.Add(DesktopAgents.Doubao);
            settings.AgentHarnessesSeen.Add(DesktopAgents.Doubao);
            window.ShowPage(SettingsWindow.AgentsSettingsPage);
            Pump(100);
            Check(Action(updateAll).Visibility == Visibility.Visible && Tree(window).OfType<Button>().Any(b =>
                AutomationProperties.GetName(b) == DesktopAgents.Find(DesktopAgents.Doubao)!.Name + " " + Loc.T("需要更新", "Needs update")),
                "A previously connected but outdated Doubao plugin must offer both update actions.");
            window.DoubaoPluginState = () => HookState.Installed;
            window.ShowPage(SettingsWindow.AgentsSettingsPage);
            Pump(100);
            Check(Action(updateAll).Visibility == Visibility.Collapsed, "An up-to-date plugin still asks for an update.");

            settings.AgentWslFound = [new WslAgentEntry("claude", "TestDistro", "/home/test")];
            settings.NoticeWslDistros = ["TestDistro"];
            bool installed = false;
            window.AgentWslRunningDistros = () => Task.FromResult(new HashSet<string>());
            window.AgentWslBrimPresent = _ => true;
            window.AgentWslHookState = (_, _) => installed ? HookState.Installed : HookState.Missing;
            window.AgentWslHookChange = (_, _, on) => { installed = on; return null; };
            window.ShowPage(SettingsWindow.AgentsSettingsPage);
            Pump(100);
            var wsl = Tree(window).OfType<CheckBox>().Single(b => AutomationProperties.GetName(b).Contains("TestDistro"));
            int afterOpen = reads;
            wsl.IsChecked = true;
            Until(() => wsl.IsHitTestVisible);
            Check(wsl.IsLoaded && wsl.IsChecked == true && installed && reads == afterOpen, "WSL rebuilt the table or reread Windows tools.");
            wsl.IsChecked = false;
            Until(() => wsl.IsHitTestVisible);
            Check(wsl.IsLoaded && wsl.IsChecked == false && !installed, "WSL turn off did not keep the switch.");

            // Completion must not navigate back after the user has left the page.
            var pending = Tree(window).OfType<CheckBox>().First(b => AutomationProperties.GetName(b).EndsWith(AgentHarnesses.Find("claude")!.Name, StringComparison.Ordinal));
            release.Reset();
            pending.IsChecked = true;
            window.ShowPage(0);
            release.Set();
            Until(() => reads > afterOpen);
            Pump(100);
            Check(!pending.IsLoaded && (int)typeof(SettingsWindow).GetField("_page", Fields)!.GetValue(window)! == 0, "A late result reopened Agent settings.");

            var rows = new StackPanel();
            var fill = typeof(SettingsWindow).GetMethod("FillDeviceRows", Fields)!;
            settings.DeviceChoices = [new DeviceChoice { Key = "test", Name = "Test" }];
            fill.Invoke(window, [rows]);
            var switches = Tree(rows).OfType<CheckBox>().ToArray();
            settings.DeviceChoices[0].Collapsed = false;
            fill.Invoke(window, [rows]);
            Check(switches.Length >= 2 && switches[0].IsChecked == false && switches.SequenceEqual(Tree(rows).OfType<CheckBox>()),
                "Updating a device switch replaced its row or missed the new value.");
            CheckNavigation(window);
            CheckPriceSearch(window, prices);
            CheckCloudyError(app, window);
            Console.WriteLine("PASS settings switches");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { release.Set(); window.Close(); }
    }

    // A Cloudy whose protocol BrimDeck does not know: its row tells why, and the music page, which shows MediaSessions.Error in
    // the lyrics' place, is told nothing. The socket stands in a folder of its own, away from a Cloudy that runs here.
    private static void CheckCloudyError(App app, SettingsWindow window)
    {
        var folder = System.IO.Directory.CreateTempSubdirectory("brim-cloudy-").FullName;
        var temp = Environment.GetEnvironmentVariable("TMP");
        MediaSessions media;
        Environment.SetEnvironmentVariable("TMP", folder);
        try { media = new MediaSessions(Dispatcher.CurrentDispatcher); }
        finally { Environment.SetEnvironmentVariable("TMP", temp); }
        using var server = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        server.Bind(new UnixDomainSocketEndPoint(System.IO.Path.Combine(folder, "cloudy-automation.sock")));
        server.Listen();
        _ = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    using var client = await server.AcceptAsync();
                    using var reader = new System.IO.StreamReader(new NetworkStream(client));
                    if (await reader.ReadLineAsync() is not null)
                        await client.SendAsync(Encoding.UTF8.GetBytes("{\"protocol\":5,\"app\":{\"pid\":1}}\n"));
                }
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { }
        });
        var raise = typeof(App).GetMethod("RaiseMediaChanged", Fields)!.CreateDelegate<Action>(app);
        media.Changed += raise;
        Set(app, "Media", media);
        try
        {
            // The row alone: the other players' rows need the application itself and read their installed files.
            var row = (FrameworkElement)typeof(SettingsWindow).GetMethod("PlayerRow", Fields)!.Invoke(window, [MusicPlayerKind.Cloudy])!;
            ((Panel)typeof(SettingsWindow).GetField("_content", Fields)!.GetValue(window)!).Children.Add(row);
            Pump(50);
            TextBlock[] Notes() => [.. Tree(window).OfType<TextBlock>().Where(t => t.IsVisible && t.Text.Length > 0 && t.Text == media.CloudyError)];
            Check(media.CloudyError is null, "Cloudy reported an error with full control off.");
            media.CloudyFullControl = true;
            Until(() => Notes().Length == 1);
            Check(media.CloudyError!.Contains("BrimDeck") && media.Error is null, "Cloudy's error must be told in the settings alone.");
            var shown = Notes()[0];
            media.CloudyFullControl = false;
            Until(() => !shown.IsVisible);
        }
        finally
        {
            media.Changed -= raise;
            typeof(App).GetField("<Media>k__BackingField", Fields)!.SetValue(app, null);
            media.Dispose(); server.Dispose();
            System.IO.Directory.Delete(folder, true);
        }
    }

    private static void CheckPriceSearch(SettingsWindow window, Pricing prices)
    {
        window.ShowPage(4);
        window.UpdateLayout();
        var table = Tree(window).OfType<DataGrid>().Single();
        var search = Tree(window).OfType<TextBox>().Single(b => AutomationProperties.GetName(b) == Loc.T("搜索模型", "Search models"));
        var first = table.ItemContainerGenerator.ContainerFromIndex(0);
        var model = prices.Models[^1].Model;
        void Flush() => window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

        search.Text = "no match";
        search.Text = $"  {model.ToUpperInvariant()}  ";
        Check(table.Items.Count == prices.ModelCount, "Typing synchronously changed the price table.");
        Flush();
        Check(table.Items.Count == 1 && first is DataGridRow row && row == table.ItemContainerGenerator.ContainerFromIndex(0)
            && table.Columns[0].GetCellContent(row) is TextBlock name && name.Text == model,
            "Price search rebuilt the row or did not show the last query.");
        search.Text = "no match";
        Flush();
        Check(table.Items.Count == 0, "A search without matches kept stale prices.");
        search.Clear();
        Flush();
        Check(table.Items.Count == prices.ModelCount, "Clearing the search did not restore all prices.");
    }

    private static void CheckNavigation(SettingsWindow window)
    {
        var nav = (Panel)typeof(SettingsWindow).GetField("_navigation", Fields)!.GetValue(window)!;
        var content = (Panel)typeof(SettingsWindow).GetField("_content", Fields)!.GetValue(window)!;
        var page = typeof(SettingsWindow).GetField("_page", Fields)!;
        int Current() => (int)page.GetValue(window)!;
        var buttons = nav.Children.OfType<Button>().ToArray();
        var agents = buttons.Single(b => AutomationProperties.GetName(b) == Loc.T("Agent", "Agents"));
        void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var initial = content.Children[0];
        int reads = 0;
        bool blocked = false;
        using var release = new ManualResetEventSlim();
        window.AgentHookState = _ =>
        {
            if (window.Dispatcher.CheckAccess()) blocked = true;
            Interlocked.Increment(ref reads);
            if (!blocked) release.Wait(TimeSpan.FromSeconds(5));
            return HookState.Missing;
        };
        try
        {
            Click(agents);
            Click(buttons[2]);
            Until(() => Current() == 2);
            Check(reads == 0, "A superseded click built the Agent page.");
            var rows = (List<(Border Row, StackPanel Sizes, Button Arrow)>)typeof(SettingsWindow)
                .GetField("_pageRows", Fields)!.GetValue(window)!;
            Check(rows.Count > 0 && rows.All(r => r.Sizes.Children.Count == 0), "Closed rows built size editors.");
            foreach (var row in rows)
            {
                Click(row.Arrow);
                Check(row.Sizes.Children.Count > 0 && row.Sizes.IsVisible, "Opening a row did not create its sizes.");
                Click(row.Arrow);
            }
            Click(buttons[0]);
            Until(() => Current() == 0);
            Check(content.Children[0] == initial, "An unchanged General page was rebuilt.");
            Click(agents);
            Until(() => Volatile.Read(ref reads) > 0);
            Click(buttons[2]);
            Until(() => Current() == 2);
            release.Set();
            Pump(150);
            Check(!blocked && Current() == 2 && buttons.Single(b => b.Tag is "Selected") == buttons[2],
                "Agent reads blocked navigation or selected a page after leaving.");
            window.DiscardPages();
            Click(buttons[0]);
            Until(() => Current() == 0);
            Check(content.Children[0] != initial, "The old page survived settings invalidation.");
        }
        finally { release.Set(); }
    }

    private static IEnumerable<DependencyObject> Tree(DependencyObject root)
    {
        yield return root;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var item in Tree(VisualTreeHelper.GetChild(root, i))) yield return item;
    }

    private static void Check(bool ok, string error) { if (!ok) throw new InvalidOperationException(error); }
    private static void Until(Func<bool> done)
    {
        var watch = Stopwatch.StartNew();
        while (!done() && watch.ElapsedMilliseconds < 3000) Pump(10);
        Check(done(), "Timed out waiting for the switch.");
    }

    private static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
}
