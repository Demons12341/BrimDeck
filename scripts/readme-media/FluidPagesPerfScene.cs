using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.Core.Agents;
using BrimDeck.Protocol;
using System.Windows.Controls;

namespace ReadmeMedia;

// Offscreen UI-thread timing for all five fluid-pages areas in Smooth mode (BrowserLabel.KeepDrawingsWhenHidden = true):
// 1. Sequential page switches across all 8 pages (including 2 collapsed secondary decks in App.Decks for PageChosen).
// 2. Expanding each page from collapsed (with active karaoke lyrics so UpdateMusicPosition runs).
// 3. Clipboard page in FileView.Grid with 60 files and 200 clips (warm and stale, exercising FileTile.Lay).
// 4. Weather page warm and cold (view released / snapshot released).
// 5. BrowserLabel layout-settled refresh cost across heavy pages.
// Records UI-thread time per operation, UpdateLayout, and longest single background/idle frame slice.
internal sealed partial class Renderer
{
    private async Task FluidPagesPerfScene()
    {
        if (_deck.Left >= -10000) throw new InvalidOperationException("Expected an off-screen panel.");
        _deck.Opacity = 1;
        _settings.ExpandedSurfaceTransparency = 0;
        _settings.Animations = true;
        _settings.MemoryMode = MemoryMode.Smooth;
        _settings.UsagePage = _settings.MusicPage = _settings.MonitorPage = _settings.ClipboardPage = _settings.WeatherPage = _settings.DevicesPage = _settings.NoticesPage = _settings.AgendaPage = true;
        _settings.ShelfFileView = FileView.Grid;
        _settings.ShelfClipView = ClipView.Single;
        _settings.MusicText = CompactMusicText.Lyrics;
        _settings.MusicLyricAutoWidth = true;
        _settings.LyricsEnabled = true;
        typeof(BrowserLabel).GetProperty("KeepDrawingsWhenHidden", Program.Any)!.SetValue(null, true);

        var agendaRoot = Directory.CreateTempSubdirectory("FluidAgenda").FullName;
        var agenda = (IDisposable)Activator.CreateInstance(Type.GetType("BrimDeck.AgendaCenter, BrimDeck")!,
            Program.Any, null, [agendaRoot, Dispatcher.CurrentDispatcher], null)!;
        Program.SetProperty(app, "Agenda", agenda);
        // Notices data (60 today + 200 earlier + 32 chat)
        var center = Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!;
        Program.SetProperty(app, "Notices", center);
        var hub = (NoticeHub)center.GetType().GetProperty("Hub", Program.Any)!.GetValue(center)!;
        hub.Retention = TimeSpan.FromDays(7);
        var agents = Activator.CreateInstance(Type.GetType("BrimDeck.AgentCenter, BrimDeck")!, Program.Any, null, [center], null)!;
        Program.SetProperty(app, "Agents", agents);
        var sessions = (AgentSessions)Program.Field(agents, "_sessions")!;
        for (int i = 0; i < 24; i++)
            sessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "codex", AppName = "Codex",
                Context = "demo", Session = "session-" + i, State = "working" }, _now.AddMinutes(-20 - i));
        int serial = 0;
        void AddNotice(string appName, string title, string body, double minutesAgo)
            => hub.Receive(new NoticeInput
            {
                Origin = NoticeOrigin.Windows, AppKey = "windows:" + appName, AppName = appName, AppId = appName,
                InstanceKey = "windows:" + appName + ":" + ++serial, Title = title, Body = body,
                Category = NoticeCategory.Message, Capabilities = NoticeCapabilities.OpenApp, CreatedAt = _now.AddMinutes(-minutesAgo)
            }, _now.AddMinutes(-minutesAgo).ToUniversalTime());
        double minutesToday = Math.Max(60, (_now - _now.Date).TotalMinutes - 5);
        for (int i = 0; i < 200; i++)
            AddNotice(i % 4 == 0 ? "Outlook" : i % 4 == 1 ? "WeChat" : i % 4 == 2 ? "钉钉" : "Teams", "更早的通知 " + i, "第 " + i + " 条：昨天的会议纪要已发到邮箱，请查收并补充遗漏的事项。", minutesToday + 60 + i * 13);
        for (int i = 0; i < 60; i++)
            AddNotice(i % 3 == 0 ? "Outlook" : i % 3 == 1 ? "WeChat" : "钉钉", "产品群：版本发布与更新说明的讨论 " + i, "第 " + i + " 条：今天下午的版本什么时候发？更新说明我来写。", Math.Min(minutesToday, 50 + i * 3));
        for (int i = 0; i < 32; i++)
            AddNotice("QQ", "claude交流1群", "消息 " + i + "：今天下午的版本什么时候发？顺便把截图也换一下。", 40 - i);

        // Clipboard + FileView.Grid data (200 clips + 60 files)
        var shelfFolder = Path.Combine(Path.GetTempPath(), "BrimDeck.FluidShelf." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(shelfFolder);
        var data = (ShelfData)_shelf.GetType().GetProperty("Data", Program.Any)!.GetValue(_shelf)!;
        data.Clips.Clear(); data.Files.Clear();
        string[] exts = [".txt", ".png", ".log", ".zip", ".json", ".md", ".mp4", ".cs", ".docx"];
        for (int i = 0; i < 60; i++)
        {
            var path = Path.Combine(shelfFolder, $"项目设计文档与性能分析报告_第{i:00}版{exts[i % exts.Length]}");
            File.WriteAllBytes(path, new byte[(i % 13 + 1) * 64]);
            data.Files.Add(new TransferFile { Path = path, Added = _now.AddMinutes(-i) });
        }
        for (int i = 0; i < 200; i++)
        {
            data.Clips.Add(new ClipEntry
            {
                Kind = i % 7 == 3 ? ClipKind.Link : i % 5 == 1 ? ClipKind.Code : ClipKind.Text,
                Copied = _now.AddMinutes(-5 - i * 3), Source = i % 2 == 0 ? "notepad" : "chrome",
                Text = i % 7 == 3 ? "https://example.com/articles/" + i : i % 5 == 1 ? "var total = entries.Sum(e => e.Tokens) + " + i + ";" : "复制的第 " + i + " 段文字：周三上午十点评审更新说明，会议室 3。"
            });
        }

        // Weather cached snapshot (offline)
        var weatherFolder = Path.Combine(Path.GetTempPath(), "BrimDeck.FluidWeather." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(weatherFolder);
        WeatherFiles.UseRoot(weatherFolder);
        var weatherData = Type.GetType("BrimDeck.WeatherData, BrimDeck")!;
        weatherData.GetProperty("Offline", Program.Any)!.SetValue(null, true);
        var weatherCity = new City("五常街道 · 余杭区 · 杭州市 · 浙江省 · 中国", 30.29, 120.0);
        _settings.WeatherCities = [weatherCity]; _settings.WeatherSelected = 0; _settings.Weather.UseLocation = false; _settings.Weather.LocationChosen = true;
        var cachedWeather = SampleWeather(); cachedWeather.FetchedAt = DateTimeOffset.Now;
        string weatherKey = (string)weatherData.GetMethod("CacheKey", Program.Any)!.Invoke(null, [weatherCity, _settings.Weather.SourceFor(weatherCity)])!;
        weatherData.GetMethod("SaveSnapshot", Program.Any)!.Invoke(null, [weatherKey, cachedWeather, null]);

        // Two collapsed secondary decks simulating a 3-monitor setup (for App.PageChosen)
        var otherDecks = (Dictionary<string, MainWindow>)Program.Field(app, "_otherDecks")!;
        var createdExtras = new List<MainWindow>();
        for (int m = 1; m <= 2; m++)
        {
            var extra = new MainWindow(app) { Opacity = 0, IsHitTestVisible = false };
            extra.LocationChanged += (_, _) => { if (extra.Left > -10000) extra.Left = -20000; };
            var store = typeof(UIElement).GetProperty("EventHandlersStore", Program.Any)!.GetValue(extra);
            var loaded = (RoutedEventHandlerInfo[]?)store?.GetType().GetMethod("GetRoutedEventHandlers", Program.Any)!.Invoke(store, [FrameworkElement.LoadedEvent]);
            foreach (var h in loaded ?? []) extra.RemoveHandler(FrameworkElement.LoadedEvent, h.Handler);
            Program.SetField(Program.Field(extra, "_host")!, "ContextChanged", null);
            Program.SetField(Program.Field(extra, "_refresh")!, "Tick", null);
            extra.ApplySettings();
            extra.Left = -20000; extra.Top = -20000;
            extra.Show();
            otherDecks["perf-display-" + m] = extra;
            createdExtras.Add(extra);
        }

        // Active playing track + timed lyrics for UpdateMusicPosition
        static LyricLine Timed(double at, string text) => new(at, text,
            Enumerable.Range(0, text.Length).Select(i => new LyricWord(at + i * 5.0 / text.Length, 1, 5.0 / text.Length)).ToArray());
        var timedLyrics = new Lyrics(
            [
                Timed(10, "第一句很短的歌词"),
                Timed(15, "第二句特别特别长用来触发收起栏自动宽度变化与重建的长歌词内容测试"),
                Timed(20, "第三句短词"),
                Timed(25, "第四句又是一句很长很长的歌词内容用来验证展开期间不会重建收起栏"),
            ],
            Synced: true, Source: "test");
        Program.SetField(_deck, "_lyrics", timedLyrics);
        Program.SetField(_deck, "_lyricsTrack", _track);

        void Hold() { foreach (var timer in new[] { "_pageSwitchHold", "_leave" }) Program.Call(Program.Field(_deck, timer)!, "Stop", []); }
        void AdvanceLyric(int step)
        {
            var t = _track with { ReportedPosition = TimeSpan.FromSeconds(11 + (step % 4) * 5), PositionAt = DateTimeOffset.UtcNow };
            Program.SetField(_deck, "_mediaTrack", t);
            Program.SetField(_deck, "_lyricsTrack", t);
        }

        // Warm up all pages once
        SelectPage(DeckPage.Usage);
        Refresh();
        await Settle();
        _deck.SetExpanded(true, true);
        await Settle();
        DeckPage[] allPages = [DeckPage.Usage, DeckPage.Music, DeckPage.Monitor, DeckPage.Clipboard, DeckPage.Weather, DeckPage.Devices, DeckPage.Notices, DeckPage.Agenda];
        foreach (var p in allPages)
        {
            Program.Call(_deck, "SelectPage", [typeof(DeckPage), typeof(bool)], p, true);
            Hold();
            _stage.UpdateLayout();
            await Settle();
            await Task.Delay(260);
            await Settle();
        }
        Program.Call(_deck, "SelectPage", [typeof(DeckPage), typeof(bool)], DeckPage.Usage, true);
        Hold();
        await Settle(); await Task.Delay(260); await Settle();

        var clock = new Stopwatch();
        // Measures longest single UI-thread stall over a short window while animations/background tasks run.
        async Task<double> MeasureLongestUiSlice(int durationMs = 280)
        {
            // Yielding continuously at Render priority starves the very Background work we want to time.
            var hooks = _deck.Dispatcher.Hooks;
            var started = new Dictionary<DispatcherOperation, long>();
            double worst = 0;
            void Start(object? sender, DispatcherHookEventArgs e) => started[e.Operation] = Stopwatch.GetTimestamp();
            void End(object? sender, DispatcherHookEventArgs e)
            {
                if (started.Remove(e.Operation, out long at)) worst = Math.Max(worst, Stopwatch.GetElapsedTime(at).TotalMilliseconds);
            }
            hooks.OperationStarted += Start;
            hooks.OperationCompleted += End;
            try { await Task.Delay(durationMs); }
            finally { hooks.OperationStarted -= Start; hooks.OperationCompleted -= End; }
            return worst;
        }
        static string Fmt(List<double> xs)
        {
            var s = xs.OrderBy(v => v).ToList();
            return $"p50 {s[s.Count / 2],5:0.0} max {s[^1],5:0.0}";
        }

        Console.WriteLine("=== FLUID-PAGES OFFSCREEN BENCH (Smooth, KeepDrawingsWhenHidden=true, 3 decks) ===");

        // 1. Sequential page switches across all 8 pages (5 rounds)
        Console.WriteLine("-- 1. Sequential Page Switches (all 8 pages, 5 rounds) --");
        var switchOps = new Dictionary<DeckPage, List<double>>();
        var switchLayouts = new Dictionary<DeckPage, List<double>>();
        var switchSlices = new Dictionary<DeckPage, List<double>>();
        foreach (var p in allPages) { switchOps[p] = []; switchLayouts[p] = []; switchSlices[p] = []; }
        for (int round = 0; round < 5; round++)
        {
            foreach (var p in allPages)
            {
                if (!(bool)Program.Field(_deck, "_expanded")!) { _deck.SetExpanded(true, true); await Settle(); }
                AdvanceLyric(round * 8 + (int)p);
                clock.Restart();
                Program.Call(_deck, "SelectPage", [typeof(DeckPage), typeof(bool)], p, true);
                Hold();
                double op = clock.Elapsed.TotalMilliseconds;
                clock.Restart();
                _stage.UpdateLayout();
                double lay = clock.Elapsed.TotalMilliseconds;
                double slice = await MeasureLongestUiSlice(240);
                Hold();
                await Settle();
                switchOps[p].Add(op); switchLayouts[p].Add(lay); switchSlices[p].Add(slice);
            }
        }
        foreach (var p in allPages)
            Console.WriteLine($"  switch->{p,-10} op {Fmt(switchOps[p])} | layout {Fmt(switchLayouts[p])} | op+lay p50 {switchOps[p].Zip(switchLayouts[p], (a, b) => a + b).OrderBy(x => x).ElementAt(2),5:0.0} | post-frame max {Fmt(switchSlices[p])}");

        // 2. Expanding each page from collapsed (with lyric line changing -> UpdateMusicPosition)
        Console.WriteLine("-- 2. Expand Each Page (animated, lyric changed before expand, 4 rounds) --");
        foreach (var p in allPages)
        {
            var ops = new List<double>(); var lays = new List<double>(); var slices = new List<double>();
            for (int r = 0; r < 4; r++)
            {
                _deck.SetExpanded(true, true); Hold(); await Settle();
                Program.Call(_deck, "SelectPage", [typeof(DeckPage), typeof(bool)], p, true); Hold(); await Settle();
                _deck.SetExpanded(false, true); Hold(); await Settle(); await Task.Delay(120); await Settle();
                AdvanceLyric(r + (int)p);
                clock.Restart();
                _deck.SetExpanded(true, instant: false);
                Hold();
                double op = clock.Elapsed.TotalMilliseconds;
                clock.Restart();
                _stage.UpdateLayout();
                double lay = clock.Elapsed.TotalMilliseconds;
                double slice = await MeasureLongestUiSlice(240);
                Hold();
                await Settle();
                ops.Add(op); lays.Add(lay); slices.Add(slice);
            }
            Console.WriteLine($"  expand {p,-10} op {Fmt(ops)} | layout {Fmt(lays)} | post-frame max {Fmt(slices)}");
        }

        // 3. Clipboard page FileView.Grid stale rebuild (FileTile.Lay)
        Console.WriteLine("-- 3. Clipboard Page (FileView.Grid, 60 files / 200 clips, stale rebuild, 5 rounds) --");
        {
            var ops = new List<double>(); var lays = new List<double>(); var slices = new List<double>();
            for (int r = 0; r < 5; r++)
            {
                _deck.SetExpanded(true, true); Hold();
                Program.Call(_deck, "SelectPage", [typeof(DeckPage), typeof(bool)], DeckPage.Usage, true); Hold(); await Settle(); await Task.Delay(240); await Settle();
                Program.SetField(_deck, "_shelfStale", true);
                clock.Restart();
                Program.Call(_deck, "SelectPage", [typeof(DeckPage), typeof(bool)], DeckPage.Clipboard, true);
                Hold();
                double op = clock.Elapsed.TotalMilliseconds;
                clock.Restart();
                _stage.UpdateLayout();
                double lay = clock.Elapsed.TotalMilliseconds;
                double slice = await MeasureLongestUiSlice(240);
                Hold(); await Settle();
                ops.Add(op); lays.Add(lay); slices.Add(slice);
            }
            Console.WriteLine($"  clipboard stale   op {Fmt(ops)} | layout {Fmt(lays)} | post-frame max {Fmt(slices)}");
        }

        // 4. Weather page cold (view released + snapshot released) and warm
        Console.WriteLine("-- 4. Weather Page (warm vs cold view+snapshot, 5 rounds) --");
        foreach (bool cold in new[] { false, true })
        {
            var ops = new List<double>(); var lays = new List<double>(); var slices = new List<double>();
            for (int r = 0; r < 5; r++)
            {
                _deck.SetExpanded(true, true); Hold();
                Program.Call(_deck, "SelectPage", [typeof(DeckPage), typeof(bool)], DeckPage.Usage, true); Hold(); await Settle(); await Task.Delay(240); await Settle();
                if (cold) { Program.Call(_deck, "ReleaseWeatherView", []); Program.Call(app, "WeatherReleased", []); }
                clock.Restart();
                Program.Call(_deck, "SelectPage", [typeof(DeckPage), typeof(bool)], DeckPage.Weather, true);
                Hold();
                double op = clock.Elapsed.TotalMilliseconds;
                clock.Restart();
                _stage.UpdateLayout();
                double lay = clock.Elapsed.TotalMilliseconds;
                double slice = await MeasureLongestUiSlice(260);
                Hold(); await Settle();
                ops.Add(op); lays.Add(lay); slices.Add(slice);
            }
            Console.WriteLine($"  weather {(cold ? "cold" : "warm"),-9} op {Fmt(ops)} | layout {Fmt(lays)} | post-frame max {Fmt(slices)}");
        }

        // 5. BrowserLabel SettledLayout / LayoutUpdated batch refresh on heavy pages
        Console.WriteLine("-- 5. BrowserLabel LayoutUpdated Refresh (dirty all visible labels + UpdateLayout, 4 rounds) --");
        var watchArrange = typeof(BrowserLabel).GetMethod("WatchArrange", Program.Any)!;
        foreach (var p in new[] { DeckPage.Weather, DeckPage.Clipboard, DeckPage.Notices, DeckPage.Usage })
        {
            _deck.SetExpanded(true, true); Hold();
            Program.Call(_deck, "SelectPage", [typeof(DeckPage), typeof(bool)], p, true); Hold(); await Settle(); await Task.Delay(250); await Settle();
            var labels = Descendants<BrowserLabel>(_stage).Where(l => l.IsVisible).ToList();
            var ops = new List<double>(); var slices = new List<double>();
            for (int r = 0; r < 4; r++)
            {
                foreach (var l in labels) watchArrange.Invoke(l, null);
                _stage.InvalidateArrange();
                clock.Restart();
                _stage.UpdateLayout();
                double lay = clock.Elapsed.TotalMilliseconds;
                double slice = await MeasureLongestUiSlice(180);
                await Settle();
                ops.Add(lay); slices.Add(slice);
            }
            Console.WriteLine($"  labels {p,-10} ({labels.Count,3} vis) layout+refresh {Fmt(ops)} | post-frame max {Fmt(slices)}");
        }

        Program.Call(_deck, "SelectPage", [typeof(DeckPage), typeof(bool)], DeckPage.Notices, true);
        Hold(); await Task.Delay(300); await Settle();
        var arrivals = new List<double>();
        var updates = new List<double>();
        Console.WriteLine($"-- Notices: {hub.Notices.Count} stored, 12 arrivals --");
        for (int i = 0; i < 12; i++)
        {
            clock.Restart();
            AddNotice(i % 2 == 0 ? "QQ" : "Teams", i % 2 == 0 ? "claude交流1群" : $"Meeting {i}", $"Message {i}", -i);
            arrivals.Add(clock.Elapsed.TotalMilliseconds);
            updates.Add(await MeasureLongestUiSlice(250));
            Hold();
        }
        Console.WriteLine($"  arrival op {Fmt(arrivals)} | dispatcher max {Fmt(updates)}");
        foreach (var page in new[] { DeckPage.Usage, DeckPage.Monitor })
        {
            var ops = new List<double>();
            var slices = new List<double>();
            for (int r = 0; r < 5; r++)
            {
                Program.Call(_deck, "SelectPage", [typeof(DeckPage), typeof(bool)], DeckPage.Devices, true);
                Hold(); await Task.Delay(260); await Settle();
                if (page == DeckPage.Usage) Program.SetField(_deck, "_usageBuilt", null);
                else Program.SetField(_deck, "_monitorKey", "");
                clock.Restart();
                Program.Call(_deck, "SelectPage", [typeof(DeckPage), typeof(bool)], page, true);
                ops.Add(clock.Elapsed.TotalMilliseconds);
                Hold();
                slices.Add(await MeasureLongestUiSlice());
            }
            Console.WriteLine($"  rebuild {page} op {Fmt(ops)} | dispatcher max {Fmt(slices)}");
        }
        // Interrupt all three incremental paths, then ensure the latest request actually filled its slots.
        foreach (var p in new[] { DeckPage.Usage, DeckPage.Clipboard, DeckPage.Weather, DeckPage.Notices })
        {
            if (p == DeckPage.Usage) Program.SetField(_deck, "_usageBuilt", null);
            if (p == DeckPage.Clipboard) Program.SetField(_deck, "_shelfStale", true);
            if (p == DeckPage.Weather) Program.Call(_deck, "ReleaseWeatherView", []);
            SelectPage(p); Hold(); _stage.UpdateLayout();
        }
        foreach (var p in allPages)
        {
            SelectPage(p); Hold(); await Task.Delay(450); await Settle();
            string name = p == DeckPage.Clipboard ? "Shelf" : p.ToString();
            var host = (Panel)Program.Field(_deck, name + "Content")!;
            if (!host.IsVisible || host.Children.Count == 0) throw new InvalidOperationException($"Missing {p}");
            var labels = Descendants<BrowserLabel>(host).Count(l => l.IsVisible);
            Console.WriteLine($"  settled {p} children {host.Children.Count} labels {labels}");
        }
        // Cleanup
        _deck.Opacity = 0;
        foreach (var extra in createdExtras) { otherDecks.Remove(otherDecks.First(kv => kv.Value == extra).Key); extra.Close(); }
        _deck.SetExpanded(false, true);
        await Settle();
        SelectPage(DeckPage.Usage);
        try { Directory.Delete(shelfFolder, true); } catch { }
        try { Directory.Delete(weatherFolder, true); } catch { }
        agenda.Dispose();
        try { Directory.Delete(agendaRoot, true); } catch { }
    }
}
