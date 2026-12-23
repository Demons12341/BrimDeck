using System.Collections;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

// The software update on the About page and in the update window, with the download route and the speed, in each state, and the
// list of the routes. Nothing is downloaded: the backend reports invented transfers. For checking, not for the README.
internal sealed partial class Renderer
{
    private sealed class RouteBackend(string notes, UpdateTransfer? transfer, bool fails) : IAppUpdateBackend
    {
        public string CurrentVersion => "1.4.2";
        public bool CanInstall => true;
        public AppRelease? PendingRelease => null;
        public DownloadRoutes? Routes { get; } = new(new HttpClient(new Offline()), GitHubMirrors.Routes);
        public Task<AppRelease?> CheckAsync(CancellationToken cancellation) => Task.FromResult<AppRelease?>(new("1.4.3", notes, 132341703));
        public Task DownloadAsync(AppRelease release, Action<int> progress, CancellationToken cancellation) => throw new NotSupportedException();
        public async Task DownloadAsync(AppRelease release, UpdateDownload run, CancellationToken cancellation)
        {
            if (fails) throw new HttpRequestException();
            if (transfer is not null) { run.Progress((int)(transfer.Received * 100 / transfer.Size)); run.Report?.Invoke(transfer); }
            await Task.Delay(-1, cancellation);
        }
        public void PrepareRestart() { }
    }

    private async Task UpdateRouteScene()
    {
        const double MB = 1048576;
        var zh = !_english;
        var notes = zh ? "新功能\n\n- 通知页的 Agent 会话和各轮记录显示模型输出速度（tok/s）。鼠标悬停可查看本轮 Token 用量、平均首 Token 耗时、使用的模型和预计费用。\n- 支持波点音乐。\n- 新增本地歌词（设置 > 音乐 > 本地歌词）。\n- 音乐页新增歌词翻译开关（仅部分歌曲支持）。\n- 配额进度条新增匀速进度线。\n- 剪贴板的表情和符号可以收藏。\n- 部分真无线耳机分别显示左耳、右耳与充电盒的电量。"
            : "New\n\n- Agent sessions on the notices page show the model's output speed (tok/s).\n- Local lyrics (Settings > Music > Local lyrics).";
        const string axisnow = "axisnow.gh-proxy.org", v6 = "v6.gh-proxy.org";
        UpdateTransfer Moving(double got, double? speed, string route, bool testing = false, bool retrying = false) => new((long)(got * MB), 132341703, speed * MB, route, testing, retrying);
        var states = new (string Name, string Route, bool Download, UpdateTransfer? Transfer, bool Fails)[]
        {
            ("available", "", false, null, false), ("connecting", "", true, null, false), ("downloading", "", true, Moving(47.6, 2.4, "github"), false),
            ("testing", "", true, Moving(2.1, .41, "github", testing: true), false), ("moved", "", true, Moving(9.8, 2.6, axisnow), false),
            ("retrying", v6, true, Moving(47.6, 0, v6, retrying: true), false), ("failed", v6, true, null, true),
        };
        foreach (var theme in new[] { SettingsTheme.Dark, SettingsTheme.Light })
            foreach (var (name, route, download, transfer, fails) in states)
            {
                if (theme == SettingsTheme.Light && name != "downloading") continue;
                _settings.Theme = theme;
                var updates = new AppUpdates(new RouteBackend(notes, transfer, fails), Directory.CreateTempSubdirectory("BrimDeck.ReadmeMedia.").FullName);
                Program.SetProperty(app, "Updates", updates);
                await updates.CheckAsync(true);
                updates.Route = updates.Routes!.Find(route);
                var speeds = (IDictionary)Program.Field(updates.Routes, "_speeds")!;
                if (download) { _ = updates.DownloadAsync(); await Settle(); }
                foreach (var (id, speed) in new (string, double?)[] { ("github", 2.4), ("v4.gh-proxy.org", 2.4), ("cdn.gh-proxy.org", 1.5), (v6, null), (axisnow, 2.6) })
                    if (name != "testing" || id is "github" or "v4.gh-proxy.org") speeds[id] = new RouteSpeed(speed * MB, DateTimeOffset.UtcNow);
                if (name == "testing") Program.SetField(updates.Routes, "_testing", "cdn.gh-proxy.org");
                var tag = $"update-{name}-{(theme == SettingsTheme.Dark ? "dark" : "light")}";
                await SettingsPage(tag, 7, 600, theme: theme, tips: name == "downloading" && theme == SettingsTheme.Dark);
                RoutePieces(tag, updates);
                updates.CancelDownload();
                await Settle();
            }
    }

    // The update window's card and the list of the routes, beside each other.
    private void RoutePieces(string name, AppUpdates updates)
    {
        const double scale = 1.5;
        var window = new SettingsWindow(app);
        var card = (FrameworkElement)Program.GetProperty(typeof(SettingsWindow).GetMethod("CreateUpdateView", Program.Any)!.Invoke(window, [false])!, "Root")!;
        var list = (FrameworkElement)Program.GetProperty(typeof(SettingsWindow).GetMethod("RouteMenu", Program.Any)!.Invoke(window, [updates, updates.Routes, () => { }])!, "Root")!;
        card.Width = 456; list.VerticalAlignment = VerticalAlignment.Top; list.Margin = new Thickness(24, 0, 0, 0);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(24) };
        row.Children.Add(card); row.Children.Add(list);
        var root = new Border { Child = row, Background = (Brush)window.Resources["SettingsSurface"], Resources = window.Resources };
        System.Windows.Documents.TextElement.SetFontFamily(root, window.FontFamily);
        TextOptions.SetTextFormattingMode(root, TextFormattingMode.Ideal);
        root.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); root.Arrange(new Rect(root.DesiredSize)); root.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)(root.ActualWidth * scale), (int)(root.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(root); bitmap.Freeze();
        Write(bitmap, Path.Combine(output, name + "-window.png"));
        try { window.Close(); } catch (ArgumentOutOfRangeException) { }
    }
}
