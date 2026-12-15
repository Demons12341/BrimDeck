using System.IO;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace ReadmeMedia;

// What switching to each page of the open panel costs, in ms: the switch itself (SelectPage, with the picture of the page left
// behind as the real switch takes it), the layout and the first picture after it, and what the page queues behind its first frame.
// Each page is switched to from the usage page, repeatedly; the clipboard page also once its rows are out of date (a copy made, or
// the minute moved on, while another page showed), and the notices page once a notice arrived meanwhile. The notices are a
// day's worth (60 today, 200 earlier, one chat of 32 messages in front) and the clipboard holds 300 entries. The window is never
// shown and nothing is moved on the screen. For checking, not for the README.
internal sealed partial class Renderer
{
    private async Task PageSwitchPerfScene()
    {
        _settings.Animations = true;
        _settings.UsagePage = _settings.MusicPage = _settings.MonitorPage = _settings.ClipboardPage = _settings.DevicesPage = _settings.NoticesPage = _settings.AgendaPage = true;
        var center = Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!;
        Program.SetProperty(app, "Notices", center);
        var hub = (NoticeHub)center.GetType().GetProperty("Hub", Program.Any)!.GetValue(center)!;
        int serial = 0;
        void Add(string app, string title, string body, double minutesAgo)
            => hub.Receive(new NoticeInput
            {
                Origin = NoticeOrigin.Windows, AppKey = "windows:" + app, AppName = app, AppId = app, InstanceKey = "windows:" + app + ":" + ++serial, Title = title, Body = body,
                Category = NoticeCategory.Message, Capabilities = NoticeCapabilities.OpenApp, CreatedAt = _now.AddMinutes(-minutesAgo)
            }, _now.AddMinutes(-minutesAgo).ToUniversalTime());
        double minutesToday = Math.Max(60, (_now - _now.Date).TotalMinutes - 5);
        for (int i = 0; i < 200; i++)
            Add(i % 4 == 0 ? "Outlook" : i % 4 == 1 ? "WeChat" : i % 4 == 2 ? "钉钉" : "Teams", "更早的通知 " + i, "第 " + i + " 条：昨天的会议纪要已发到邮箱，请查收并补充遗漏的事项。", minutesToday + 60 + i * 13);
        for (int i = 0; i < 60; i++)
            Add(i % 3 == 0 ? "Outlook" : i % 3 == 1 ? "WeChat" : "钉钉", (i % 2 == 0 ? "产品群：版本发布与更新说明的讨论 " : "The weekly meeting moves to Thursday ") + i,
                i % 2 == 0 ? "第 " + i + " 条：今天下午的版本什么时候发？更新说明我来写，写完发群里大家看一下有没有遗漏的地方。" : "ok " + i, Math.Min(minutesToday, 50 + i * 3));
        for (int i = 0; i < 32; i++)
            Add("QQ", "claude交流1群", (i % 3) switch { 0 => "[@全体成员] 你值得拥有：五个免费的team速度太慢了啊 " + i, 1 => "otaku：10块 " + i, _ => "INF稳：今天下午的版本什么时候发？更新说明我来写，写完发群里大家看一下有没有遗漏的地方，顺便把截图也换一下 " + i }, 40 - i);

        var data = (ShelfData)_shelf.GetType().GetProperty("Data", Program.Any)!.GetValue(_shelf)!;
        for (int i = 0; i < 300; i++)
            data.Clips.Add(new ClipEntry
            {
                Kind = i % 7 == 3 ? ClipKind.Link : i % 5 == 1 ? ClipKind.Code : ClipKind.Text, Copied = _now.AddMinutes(-60 - i * 7), Source = i % 2 == 0 ? "notepad" : "chrome",
                Text = i % 7 == 3 ? "https://example.com/articles/" + i : i % 5 == 1 ? "var total = entries.Sum(entry => entry.Tokens) + " + i + ";\nreturn total;" : "复制的第 " + i + " 段文字：周三上午十点评审更新说明，会议室 3，带上打印好的排期表。"
            });

        SelectPage(DeckPage.Usage);
        Refresh();
        await Settle();
        _deck.SetExpanded(true, true);
        await Settle(); await Task.Delay(600); await Settle();

        var clock = new Stopwatch();
        static string Stats(List<double> values)
        {
            var sorted = values.Skip(values.Count > 4 ? 2 : 0).OrderBy(v => v).ToList();
            return $"mean {sorted.Average(),6:0.0} p50 {sorted[sorted.Count / 2],6:0.0} max {sorted[^1],6:0.0}";
        }
        // No pointer is over the panel: the timers that close it once the pointer is away are stopped.
        void Hold() { foreach (var timer in new[] { "_pageSwitchHold", "_leave" }) Program.Call(Program.Field(_deck, timer)!, "Stop", []); }
        // PAGE_SWITCH_ONLY: the measurements to take, by name (for a profile of one of them).
        var only = Environment.GetEnvironmentVariable("PAGE_SWITCH_ONLY")?.Split(',');
        async Task Measure(string name, DeckPage page, Action? before = null, int runs = 12)
        {
            if (only is not null && !only.Contains(name)) return;
            var switching = new List<double>(); var layout = new List<double>(); var render = new List<double>(); var queued = new List<double>(); var total = new List<double>();
            for (int run = 0; run < runs; run++)
            {
                SelectPage(DeckPage.Usage);
                Hold();
                await Settle(); await Task.Delay(450); await Settle();
                // No pointer is over the panel: the switch's hold ends with the panel closing. It is opened again on the usage page.
                if (!(bool)Program.Field(_deck, "_expanded")!) { _deck.SetExpanded(true, true); await Settle(); await Task.Delay(450); await Settle(); }
                before?.Invoke();
                Hold();
                await Settle();
                if (!(bool)Program.Field(_deck, "_expanded")!) throw new InvalidOperationException("The panel closed before the switch.");
                clock.Restart();
                Program.Call(_deck, "SelectPage", [typeof(DeckPage), typeof(bool)], page, true);
                // The hold that would close the panel a second after the switch.
                Program.Call(Program.Field(_deck, "_pageSwitchHold")!, "Stop", []);
                switching.Add(clock.Elapsed.TotalMilliseconds);
                clock.Restart();
                _stage.UpdateLayout();
                layout.Add(clock.Elapsed.TotalMilliseconds);
                clock.Restart();
                var picture = new RenderTargetBitmap((int)Math.Ceiling(_stage.ActualWidth), (int)Math.Ceiling(_stage.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                picture.Render(_stage);
                render.Add(clock.Elapsed.TotalMilliseconds);
                clock.Restart();
                for (int i = 0; i < 40; i++) { await Dispatcher.Yield(DispatcherPriority.Background); _stage.UpdateLayout(); }
                queued.Add(clock.Elapsed.TotalMilliseconds);
                total.Add(switching[^1] + layout[^1] + render[^1]);
            }
            Console.WriteLine($"{name,-22} switch {Stats(switching)} | layout {Stats(layout)} | render {Stats(render)} | first frame {Stats(total)} | queued {Stats(queued)}");
        }

        // The weather page in each memory mode, on a cached snapshot of a saved city, with nothing fetched: kept from before (warm),
        // and built again because it was let go (cold), as the saver mode does soon after the panel collapses. Let go as the app does
        // it (MainWindow.ReleaseWeatherTick): the view, then the snapshots held in memory (App.WeatherReleased), so that the cold
        // switch reads the snapshot from the disk again; "view only" lets go of the view and keeps the snapshots.
        var weatherFolder = Path.Combine(Path.GetTempPath(), "BrimDeck.PageSwitchWeather." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(weatherFolder);
        WeatherFiles.UseRoot(weatherFolder);
        Type.GetType("BrimDeck.WeatherData, BrimDeck")!.GetProperty("Offline", Program.Any)!.SetValue(null, true);
        _settings.WeatherPage = true;
        var weatherCity = new City(Loc.T("五常街道 · 余杭区 · 杭州市 · 浙江省 · 中国", "Wuchang · Yuhang · Hangzhou · Zhejiang · China"), 30.29, 120.0);
        _settings.WeatherCities = [weatherCity]; _settings.WeatherSelected = 0; _settings.Weather.UseLocation = false; _settings.Weather.LocationChosen = true;
        var weatherData = Type.GetType("BrimDeck.WeatherData, BrimDeck")!;
        var cached = SampleWeather(); cached.FetchedAt = DateTimeOffset.Now;
        string weatherKey = (string)weatherData.GetMethod("CacheKey", Program.Any)!.Invoke(null, [weatherCity, _settings.Weather.SourceFor(weatherCity)])!;
        weatherData.GetMethod("SaveSnapshot", Program.Any)!.Invoke(null, [weatherKey, cached, null]);
        foreach (var mode in new[] { MemoryMode.Smooth, MemoryMode.Balanced, MemoryMode.Saver })
        {
            _settings.MemoryMode = mode;
            await Measure($"usage->weather {mode}", DeckPage.Weather);
            await Measure($"usage->weather {mode} cold", DeckPage.Weather, () => { Program.Call(_deck, "ReleaseWeatherView", []); Program.Call(app, "WeatherReleased", []); });
            await Measure($"usage->weather {mode} view only", DeckPage.Weather, () => Program.Call(_deck, "ReleaseWeatherView", []));
        }
        _settings.MemoryMode = MemoryMode.Balanced;

        await Measure("usage->monitor", DeckPage.Monitor);
        await Measure("usage->music", DeckPage.Music);
        await Measure("usage->devices", DeckPage.Devices);
        await Measure("usage->agenda", DeckPage.Agenda);
        await Measure("usage->clipboard", DeckPage.Clipboard);
        // A copy made while another page showed (ShelfChanged), which the minute moving on does in the same way.
        await Measure("usage->clipboard stale", DeckPage.Clipboard, () => Program.SetField(_deck, "_shelfStale", true));
        await Measure("usage->notices", DeckPage.Notices);
        int arrived = 0;
        await Measure("usage->notices new", DeckPage.Notices, () => Add("WeChat", "新消息 " + ++arrived, "刚到的一条消息 " + arrived, 0));
        // The page shown again by the switch, and the same page built whole, once their motion has ended: the two must match.
        await Measure("usage->notices", DeckPage.Notices, runs: 1);
        Hold();
        await Task.Delay(900);
        await Save("page-switch-perf-notices", 1);
        Program.SetField(_deck, "_pageKey", "");
        Program.Call(_deck, "RenderNotices", [typeof(bool)], true);
        Hold();
        await Task.Delay(900);
        await Save("page-switch-perf-notices-built", 1);
        await Measure("usage->clipboard", DeckPage.Clipboard, runs: 1);
        Hold();
        await Task.Delay(900);
        await Save("page-switch-perf-clipboard", 1);
        Program.Call(_deck, "RenderShelf", [typeof(bool)], false);
        Hold();
        await Task.Delay(900);
        await Save("page-switch-perf-clipboard-built", 1);
        _deck.SetExpanded(false, true);
        await Settle();
        SelectPage(DeckPage.Usage);
    }
}
