using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;
using BrimDeck.Protocol;

namespace ReadmeMedia;

// No HWND, clipboard access, live notifications or screenshots. Time the row work in isolation.
// Run with <output folder> zh-CN compact-perf.
internal sealed partial class Renderer
{
    private async Task CompactPerf()
    {
        Program.SetProperty(app, "Exiting", true);
        _settings.Animations = false;
        _settings.NotchMonitor = _settings.NotchDevices = _settings.NotchTransfer = true;
        _settings.NotchNotices = _settings.NoticeStripAgents = _settings.NoticeStripIcons = true;
        _settings.NoticeAgentsMerged = false;
        _settings.MusicText = CompactMusicText.Lyrics;
        _settings.NotchWidth = 1220;
        _settings.NotchAutoWidth = false;
        var center = Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!;
        Program.SetProperty(app, "Notices", center);
        var agents = Activator.CreateInstance(Type.GetType("BrimDeck.AgentCenter, BrimDeck")!, Program.Any, null, [center], null)!;
        Program.SetProperty(app, "Agents", agents);
        var sessions = (AgentSessions)Program.Field(agents, "_sessions")!;
        var hub = (NoticeHub)Program.GetProperty(center, "Hub")!;
        var now = DateTimeOffset.UtcNow;
        int serial = 0;
        void Add(int i)
        {
            string name = "App" + i;
            hub.Receive(new NoticeInput { Origin = NoticeOrigin.Windows, AppKey = "windows:" + name, AppName = name,
                InstanceKey = "windows:" + ++serial, Title = "消息", Body = "内容", CreatedAt = now }, now);
        }
        void Report(int i, string state) => sessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent,
            AppId = "codex", AppName = "Codex", Context = "demo", Session = "s" + i, State = state }, now.AddMilliseconds(++serial));
        for (int i = 0; i < 5; i++) { Add(i); Report(i, "working"); }

        _stage = (FrameworkElement)_deck.Content;
        _deck.Width = Math.Max(2000, ((DipRect)Program.GetProperty(_deck, "MonitorBoundsDip")!).Width);
        _deck.Height = 900;
        Program.SetProperty(_deck, "Snapshots", Snapshots());
        Program.SetField(_deck, "_mediaTrack", Tracks().Item1);
        Program.SetField(_deck, "_mediaCover", Cover());
        Program.Call(_deck, "UpdateCollapsedGeometry", []);
        Program.Call(_deck, "RenderCompact", []);
        _deck.SetExpanded(false, true);
        void Layout()
        {
            var size = new Size(_deck.Width, _deck.Height);
            _stage.Measure(size);
            _stage.Arrange(new Rect(size));
            _stage.UpdateLayout();
        }
        Layout();
        await Settle();
        Layout();
        var rings = (Panel)Program.Field(_deck, "CompactRings")!;
        Console.WriteLine($"row {rings.ActualWidth} x {rings.ActualHeight}, groups {((Panel)rings.Children[0]).Children.Count}");
        if (Program.Field(_deck, "_compactAgents") is null || Program.Field(_deck, "_compactNotices") is null)
            throw new InvalidOperationException("Missing stacks");
        var samples = new Dictionary<string, List<double>>();
        void Record(string label, double elapsed)
        {
            if (!samples.TryGetValue(label, out var times)) samples.Add(label, times = []);
            times.Add(elapsed);
        }
        void Time(string label, Action action)
        {
            long start = Stopwatch.GetTimestamp();
            action();
            Record(label, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        // Count the longest dispatcher operation before idle too. Work moved to a later dispatch
        // still occupies the UI thread and must not be left out of the results.
        async Task Drain(string label)
        {
            var hooks = _deck.Dispatcher.Hooks;
            var starts = new Dictionary<DispatcherOperation, long>();
            double longest = 0;
            void Start(object? sender, DispatcherHookEventArgs args) => starts[args.Operation] = Stopwatch.GetTimestamp();
            void End(object? sender, DispatcherHookEventArgs args)
            {
                if (starts.Remove(args.Operation, out var start))
                    longest = Math.Max(longest, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }
            hooks.OperationStarted += Start;
            hooks.OperationCompleted += End;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            hooks.OperationStarted -= Start;
            hooks.OperationCompleted -= End;
            Record(label + ".queued", longest);
        }
        void Picture()
        {
            if (Program.Call(_deck, "CaptureCompactSnapshot", [typeof(double)], 1.5) is not ImageSource)
                throw new InvalidOperationException("Missing row");
        }
        // Compare the detached visuals in memory. No desktop pixels are read.
        void Compare()
        {
            var island = (FrameworkElement)Program.Field(_deck, "Island")!;
            var content = (FrameworkElement)Program.Field(_deck, "IslandContent")!;
            var source = (ImageSource)Program.Call(_deck, "CaptureCompactSnapshot", [typeof(double)], 1d)!;
            int w = (int)Math.Ceiling(island.ActualWidth), h = (int)Math.Ceiling(island.ActualHeight);
            byte[] Pixels(Visual visual)
            {
                var target = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                target.Render(visual);
                byte[] data = new byte[4 * w * h];
                target.CopyPixels(data, 4 * w, 0);
                return data;
            }
            var expected = Pixels(content);
            var copy = new DrawingVisual();
            using (var dc = copy.RenderOpen()) dc.DrawImage(source, new Rect(0, 0, w, h));
            var actual = Pixels(copy);
            var diff = actual.Zip(expected, (a, b) => Math.Abs(a - b)).ToArray();
            Console.WriteLine($"row image {w} x {h}, differing bytes {diff.Count(d => d > 0)}, max difference {diff.Max()}");
            if (expected.All(v => v == 0) || diff.Count(d => d > 2) > 50) throw new InvalidOperationException("Row picture differs");
        }
        Compare();
        var compact = (FrameworkElement)Program.Field(_deck, "Compact")!;
        var hover = (FrameworkElement)Program.Field(_deck, "HoverZone")!;
        // Make sure the sources still draw behind the covering window, with the live row faded out.
        var covered = (ImageSource)Program.Call(_deck, "CaptureCompactSnapshot", [typeof(double)], 1d)!;
        hover.Visibility = Visibility.Hidden;
        compact.Opacity = 0;
        var preview = new DrawingVisual();
        using (var dc = preview.RenderOpen()) dc.DrawImage(covered, new Rect(0, 0, covered.Width, covered.Height));
        var target = new RenderTargetBitmap((int)covered.Width, (int)covered.Height, 96, 96, PixelFormats.Pbgra32);
        target.Render(preview);
        var pixels = new byte[target.PixelWidth * target.PixelHeight * 4];
        target.CopyPixels(pixels, target.PixelWidth * 4, 0);
        if (pixels.Count(v => v > 0) < 1000) throw new InvalidOperationException("Hidden row is blank");
        hover.Visibility = Visibility.Visible;
        compact.Opacity = 1;
        _settings.NotchEdge = ScreenEdge.Bottom;
        Program.Call(_deck, "UpdateCollapsedGeometry", []);
        Program.Call(_deck, "ApplyFrame", []);
        _deck.SetExpanded(false, true);
        Layout();
        Compare();
        _settings.NotchEdge = ScreenEdge.Top;
        Program.Call(_deck, "UpdateCollapsedGeometry", []);
        Program.Call(_deck, "ApplyFrame", []);
        _deck.SetExpanded(false, true);
        Layout();
        var window = (Window)Activator.CreateInstance(Type.GetType("BrimDeck.IslandNotice, BrimDeck")!, Program.Any, null, [_deck, app], null)!;
        var detached = (FrameworkElement)window.Content;
        if (window.GetType().GetMethod("PrepareLine", Program.Any) is { } prepare)
        {
            var start = Stopwatch.GetTimestamp();
            prepare.Invoke(window, null);
            Console.WriteLine($"notice text idle warmup {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F3} ms");
        }
        int kept = 0;
        for (int i = 0; i < 31; i++)
        {
            var clock = Program.Field(_deck, "_compactClock");
            Report(0, i % 2 == 0 ? "approval" : "working");
            Time("agent", () => Program.Call(_deck, "AgentStripChanged", []));
            await Drain("agent");
            Time("agent.layout", Layout);
            Add(1);
            Time("count", () => Program.Call(_deck, "NoticeStripChanged", [typeof(int?)], (object?)null));
            await Drain("count");
            Time("count.layout", Layout);
            if (clock is not null && ReferenceEquals(clock, Program.Field(_deck, "_compactClock"))) kept++;
            Time("notice.in", Picture);
            var message = new Notice { AppKey = "windows:App1", AppName = "App1", Title = "消息", Body = "测试通知 " + i, ReceivedAt = now, CreatedAt = now };
            Program.SetField(window, "_item", new AttentionItem { Lane = "main", Kind = AttentionKind.Notice, Key = message.Id,
                Payload = message, Level = NoticeLevel.Glow, Duration = TimeSpan.FromSeconds(6), Style = _settings.NoticeStyles.For(NoticeLevel.Glow) });
            Time("notice.layout", () =>
            {
                Time("notice.place", () => Program.Call(window, "Layout", [typeof(bool)], false));
                Time("notice.dress", () => Program.Call(window, "Dress", []));
                Time("notice.content", () => Program.Call(window, "BuildContent", []));
                Time("notice.arrange", () =>
                {
                    var size = new Size(window.Width, window.Height);
                    detached.Measure(size);
                    detached.Arrange(new Rect(size));
                    detached.UpdateLayout();
                });
            });
            Program.Call(_deck, "SetIslandCovered", [typeof(bool), typeof(bool), typeof(bool)], true, false, false);
            Add(2);
            Program.Call(_deck, "NoticeStripChanged", [typeof(int?)], (object?)null);
            await Drain("covered");
            Time("notice.back", Picture);
            Time("notice.finish", () => Program.Call(_deck, "SetIslandCovered", [typeof(bool), typeof(bool), typeof(bool)], false, true, true));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Layout();
            Program.SetField(_deck, "_expanded", true);
            Add(3);
            Time("close", () => _deck.SetExpanded(false, true));
            await Drain("close");
            Time("close.layout", Layout);
            Time("fit", () => Program.Call(_deck, "FitCompactToContent", []));
            Time("rebuild", () => Program.Call(_deck, "RenderCompact", []));
            Layout();
        }
        Console.WriteLine($"clock retained through agent and count updates {kept}/31");
        if (_deck.GetType().GetMethod("AttentionLeast", Program.Any) is { } minimum)
        {
            if (kept != 31) throw new InvalidOperationException("Unrelated clock was rebuilt");
            // The old minimum was produced by actually building level 3. Compare it for a waiting
            // session (ring first) and a working session (plain application first when merged).
            foreach (bool merged in new[] { false, true })
            foreach (string state in new[] { "working", "approval" })
            foreach (double scale in new[] { .75, 1, 1.25, 1.5 })
            {
                _settings.NoticeAgentsMerged = merged;
                Report(0, state);
                var old = (FrameworkElement)Program.Call(_deck, "CompactAttention", [typeof(double), typeof(int)], scale, 3)!;
                double measured = (double)minimum.Invoke(_deck, [scale, VisualTreeHelper.GetDpi(_deck).DpiScaleX])!;
                if (measured != old.Width) throw new InvalidOperationException($"Minimum {measured} != {old.Width}");
            }
            _settings.NoticeAgentsMerged = false;
            Program.Call(_deck, "RenderCompact", []);
            var shown = Program.Field(_deck, "_noticeStripShown");
            Program.SetField(_deck, "_collapseEnds", Environment.TickCount64 + 500);
            for (int i = 0; i < 4; i++)
            {
                Add(i);
                Program.Call(_deck, "NoticeStripChanged", [typeof(int?)], (object?)null);
            }
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            if (!Equals(shown, Program.Field(_deck, "_noticeStripShown"))) throw new InvalidOperationException("Built during close");
            Program.SetField(_deck, "_collapseEnds", 0L);
            Program.Call(_deck, "FlushCompact", []);
            if (Equals(shown, Program.Field(_deck, "_noticeStripShown"))) throw new InvalidOperationException("Missed deferred count");
            Console.WriteLine("PASS: badge minima and deferred count burst");
        }
        if (window.IsVisible || _deck.IsVisible) throw new InvalidOperationException("Window unexpectedly shown");
        _settings.NotchAutoWidth = true;
        for (int i = 0; i < 31; i++)
        {
            Program.SetField(_deck, "_compactWanted", i % 2 == 0 ? 1080d : 1150d);
            Time("fit.width", () => Program.Call(_deck, "FitCompactToContent", []));
            Layout();
        }
        await Drain("fit");
        var bitmap = BitmapSource.Create(2560, 1600, 96, 96, PixelFormats.Bgra32, null, new byte[2560 * 1600 * 4], 2560 * 4);
        bitmap.Freeze();
        var picture = Type.GetType("BrimDeck.Native.ClipboardWatch, BrimDeck")!.GetMethod("Picture", Program.Any)!;
        var sta = Type.GetType("BrimDeck.Native.ShellAppIcon, BrimDeck")!.GetMethod("RunOnStaAsync", Program.Any)!.MakeGenericMethod(typeof(object));
        object Encode() => picture.Invoke(null, [new DataObject(DataFormats.Bitmap, bitmap)]) ?? throw new InvalidOperationException("Missing PNG");
        for (int i = 0; i < 6; i++)
        {
            Time("copy.picture", () => Encode());
            Task work = null!;
            long start = Stopwatch.GetTimestamp();
            Time("copy.submit", () => work = (Task)sta.Invoke(null, [(Func<object>)Encode])!);
            await work;
            Record("copy.total", Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        foreach (var (label, values) in samples)
        {
            if (values.Count < 2) continue;
            var warm = values.Skip(1).Order().ToArray();
            Console.WriteLine($"{label,-18} first {values[0],8:F3} median {warm[warm.Length / 2],8:F3} max {warm[^1],8:F3} ms");
        }
        await CheckRowHandoff();
    }

    private async Task CheckRowHandoff()
    {
        // Exercise the bookkeeping without a native surface. Simulate two overlapping returns:
        // the second rectangle is still owned by the layer when the first can be erased.
        var type = Type.GetType("BrimDeck.RowLayer, BrimDeck")!;
        if (type.GetNestedType("Batches", Program.Any) is not { } batches) return;
        var batch = (System.Reflection.EventInfo?)batches.GetField("Batch", Program.Any)?.GetValue(null);
        if (batch?.EventHandlerType != typeof(EventHandler) || batches.GetField("Enabled", Program.Any)?.GetValue(null) is null)
            throw new InvalidOperationException("WPF commit notification unavailable");
        var layer = Program.Call(_deck, "RowLayerFor", [])!;
        var pending = (List<(Int32Rect Rect, int Frames)>)Program.Field(layer, "_leaving")!;
        void Advance() => Program.Call(layer, "AdvanceLeaving", []);
        var first = new Int32Rect(0, 0, 10, 10);
        var second = new Int32Rect(10, 0, 10, 10);
        Program.SetField(layer, "_context", new object());
        pending.Add((first, 2));
        Advance();
        pending.Add((second, 3));
        Advance();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        if (pending.Count != 1 || pending[0] != (second, 3)) throw new InvalidOperationException("Premature handoff");
        Program.SetField(layer, "_context", null);
        Advance();
        Advance();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        if (pending.Count != 1) throw new InvalidOperationException("Early fallback");
        Advance();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        if (pending.Count != 0) throw new InvalidOperationException("Stale native pixels");
        Console.WriteLine("PASS: WPF commit hook present, simulated overlapping returns and three-frame fallback");
    }
}
