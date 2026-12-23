using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using BrimDeck.Core;

namespace BrimDeck;

public sealed partial class SettingsWindow
{
    private Border? _updateBadge;
    private UpdateView? _aboutUpdateView;
    private Window? _updateDialog;
    private int _updateOpenGeneration;

    internal async Task CheckUpdatesOnOpenAsync()
    {
        int generation = ++_updateOpenGeneration;
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        if (!IsLoaded || !IsVisible) return;
        await _app.Updates.CheckAsync(false, _app.Lifetime.Token);
        if (generation != _updateOpenGeneration || _app.Exiting || _updateDialog is not null) return;
        if (_app.Updates.ShouldPrompt(IsLoaded && IsVisible && WindowState != WindowState.Minimized, IsActive)) ShowUpdateDialog();
    }

    // The panel's update dot opens the About page and shows the update dialog, fetching the release details first if needed.
    internal async Task ShowUpdateNoticeAsync()
    {
        const int aboutPage = 7;
        int generation = ++_updateOpenGeneration;
        ShowPage(aboutPage);
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        if (!IsLoaded || !IsVisible) return;
        if (!_app.Updates.HasUpdate) await _app.Updates.CheckAsync(true, _app.Lifetime.Token);
        if (generation != _updateOpenGeneration || _app.Exiting || _updateDialog is not null) return;
        ShowUpdateDialog();
    }

    private void UpdatesChanged()
    {
        if (Dispatcher.HasShutdownStarted) return;
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(UpdatesChanged); return; }
        if (_updateBadge is not null) _updateBadge.Visibility = _app.Updates.HasUpdate ? Visibility.Visible : Visibility.Collapsed;
        _aboutUpdateView?.Refresh();
    }

    private Border UpdateBadge()
    {
        var badge = new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 2, 5, 2), Margin = new Thickness(9, 0, 0, 0),
            Background = UI.Brush(Inset), VerticalAlignment = VerticalAlignment.Center, Visibility = _app.Updates.HasUpdate ? Visibility.Visible : Visibility.Collapsed,
            Child = TextLine(Loc.T("新版本", "New"), 9, _palette.Accent, FontWeights.Medium) };
        AutomationProperties.SetName(badge, Loc.T("有新版本可用", "A new version is available")); return badge;
    }

    internal void ShowUpdateDialog()
    {
        if (_updateDialog is not null || !_app.Updates.HasUpdate || !IsVisible) return;
        var dialog = new Window { Title = Loc.T("BrimDeck 更新", "BrimDeck Update"), Owner = this, Width = 510, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, FontFamily = SettingsFont(UiFontRole.Panel),
            Background = UI.Brush(Surface), Foreground = UI.Brush(TextPrimary) };
        dialog.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/BrimDeck;component/SettingsResources.xaml", UriKind.Relative) });
        _palette.Apply(dialog.Resources); Native.SettingsChrome.Apply(dialog); dialog.ResizeMode = ResizeMode.NoResize;
        dialog.SourceInitialized += (_, _) => Native.SettingsChrome.SetTheme(dialog, _palette.Dark);
        var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 24) };
        var title = TextLine(Loc.T("软件更新", "Software update"), 21, TextPrimary, FontWeights.SemiBold); title.Margin = new Thickness(0, 0, 0, 22); panel.Children.Add(title);
        var view = CreateUpdateView(false); panel.Children.Add(view.Root);
        var close = ActionButton(Loc.T("稍后", "Later"), dialog.Close); close.HorizontalAlignment = HorizontalAlignment.Right;
        close.Margin = new Thickness(0, 18, 0, 0); close.IsCancel = true; panel.Children.Add(close);
        void Refresh() { if (!dialog.Dispatcher.HasShutdownStarted) dialog.Dispatcher.InvokeAsync(view.Refresh); }
        void Theme()
        {
            _palette.Apply(dialog.Resources); dialog.Background = UI.Brush(Surface); dialog.Foreground = UI.Brush(TextPrimary);
            Native.SettingsChrome.SetTheme(dialog, _palette.Dark);
        }
        _app.Updates.Changed += Refresh; PaletteChanged += Theme;
        dialog.Closed += (_, _) => { _app.Updates.Changed -= Refresh; PaletteChanged -= Theme; _updateDialog = null; };
        var frame = new Border { BorderThickness = new Thickness(1), Child = panel };
        frame.SetResourceReference(Border.BorderBrushProperty, "SettingsBorder");
        frame.SetResourceReference(Border.BackgroundProperty, "SettingsSurface"); dialog.Content = frame;
        _updateDialog = dialog; _app.Updates.MarkPromptShown(); dialog.ShowModal();
    }

    private sealed record UpdateView(FrameworkElement Root, Action Refresh);
    // inline: the About page shows the status and its actions on one settings row, with progress, errors and
    // release notes across the full width below it. The update dialog keeps a card with the actions at the bottom.
    private UpdateView CreateUpdateView(bool inline)
    {
        var updates = _app.Updates;
        var title = TextLine("", inline ? 13 : 15, TextPrimary, FontWeights.SemiBold);
        AutomationProperties.SetLiveSetting(title, AutomationLiveSetting.Polite);
        var detail = TextLine("", 12, TextSecondary); detail.TextWrapping = TextWrapping.Wrap; detail.Margin = new Thickness(0, inline ? 3 : 7, 0, 0);
        var notes = new StackPanel { Margin = new Thickness(0, 0, 10, 0) }; string? notesText = null;
        var noteScroll = new ScrollViewer { Content = notes, MaxHeight = 170, Margin = inline ? new Thickness(0, 2, 0, 16) : new Thickness(0, 16, 0, 0), Style = (Style)FindResource("SettingsScrollViewer") };
        var progress = new ProgressBar { Minimum = 0, Maximum = 100, Height = 5, Margin = inline ? new Thickness(0, 2, 0, 16) : new Thickness(0, 18, 0, 0), Style = (Style)FindResource("SettingsUpdateProgress") };
        AutomationProperties.SetName(progress, Loc.T("更新下载进度", "Update download progress"));
        var error = TextLine("", 12, _palette.Dark ? "#F0A6AA" : "#B12E3A"); error.Margin = inline ? new Thickness(0, 0, 0, 14) : new Thickness(0, 12, 0, 0); error.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetLiveSetting(error, AutomationLiveSetting.Assertive);
        // The route sits by the progress it changes: above the notes on the About page, above the buttons in the dialog.
        var route = updates.CanInstall && updates.Routes is { } routes ? RouteRow(updates, routes) : null;
        if (route is not null)
        {
            if (inline) { progress.Margin = new Thickness(0, 2, 0, 4); error.Margin = new Thickness(0); }
            else route.Root.Margin = new Thickness(0, 10, 0, 0);
        }
        var primary = ActionButton(Loc.T("下载更新", "Download update"), () =>
        {
            if (updates.Stage == AppUpdateStage.Ready) _app.InstallUpdate();
            else if (updates.CanInstall) _ = updates.DownloadAsync(_app.Lifetime.Token);
            else UI.OpenUrl(Updates.GitHubUpdates.RepositoryUrl + "/releases/latest");
        }, true);
        var check = ActionButton(Loc.T("检查更新", "Check for updates"), () => { _ = updates.CheckAsync(true, _app.Lifetime.Token); });
        var skip = ActionButton(Loc.T("跳过此版本", "Skip this version"), updates.SkipVersion);
        var cancel = ActionButton(Loc.T("取消下载", "Cancel download"), updates.CancelDownload);
        check.Style = cancel.Style = skip.Style = (Style)FindResource("SettingsOutlineButton");
        foreach (var button in new[] { primary, check, cancel, skip }) { button.Padding = new Thickness(14, 6, 14, 6); button.MinWidth = 96; }
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        FrameworkElement root;
        if (inline)
        {
            var header = new Grid { MinHeight = 44 };
            header.ColumnDefinitions.Add(new ColumnDefinition()); header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 10, 16, 10) };
            labels.Children.Add(title); labels.Children.Add(detail); header.Children.Add(labels);
            // The primary action keeps the right edge; its gap is collapsed together with it.
            primary.Margin = new Thickness(8, 0, 0, 0); skip.Margin = new Thickness(0, 0, 8, 0); actions.Children.Add(skip); actions.Children.Add(check); actions.Children.Add(cancel); actions.Children.Add(primary);
            actions.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(actions, 1); header.Children.Add(actions);
            var panel = new StackPanel(); panel.Children.Add(header); panel.Children.Add(progress); panel.Children.Add(error);
            if (route is not null) panel.Children.Add(route.Root);
            panel.Children.Add(noteScroll);
            panel.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
            panel.Children.Add(Toggle(Loc.T("自动检查更新", "Check for updates automatically"), updates.AutoCheck, value => updates.AutoCheck = value));
            panel.Children.Add(Toggle(Loc.T("接收测试版更新", "Receive beta updates"), updates.Beta, value =>
            {
                updates.Beta = value;
                if (value) _ = updates.CheckAsync(true, _app.Lifetime.Token);
            }, help: Loc.T("接收正式版更新的同时，也接收测试版更新。测试版可能不够稳定。",
                "Receives beta updates as well as releases. Betas may be less stable.")));
            root = panel;
        }
        else
        {
            var content = new StackPanel { Margin = new Thickness(20, 18, 20, 18) };
            content.Children.Add(title); content.Children.Add(detail); content.Children.Add(noteScroll); content.Children.Add(progress); content.Children.Add(error);
            if (route is not null) content.Children.Add(route.Root);
            actions.Margin = new Thickness(0, route is null ? 18 : 12, 0, 0); content.Children.Add(actions);
            primary.MinWidth = 112; primary.Margin = new Thickness(0, 0, 8, 0); actions.Children.Add(primary); actions.Children.Add(check); actions.Children.Add(cancel);
            skip.Margin = new Thickness(8, 0, 0, 0); actions.Children.Add(skip);
            var card = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Child = content };
            card.SetResourceReference(Border.BackgroundProperty, "SettingsInput"); card.SetResourceReference(Border.BorderBrushProperty, "SettingsBorder");
            root = card;
        }
        void Refresh()
        {
            var stage = updates.Stage; var release = updates.Release;
            title.Text = stage switch
            {
                AppUpdateStage.Checking => Loc.T("正在检查更新…", "Checking for updates…"), AppUpdateStage.Downloading => Loc.T($"正在下载 {release?.Version}", $"Downloading {release?.Version}"),
                AppUpdateStage.Ready => Loc.T("更新已准备就绪", "The update is ready"), AppUpdateStage.Installing => Loc.T("正在安装更新…", "Installing the update…"),
                _ when release is not null => Loc.T($"发现新版本 {release.Version}", $"Version {release.Version} is available"),
                _ when updates.LastChecked is not null && updates.Error is null && updates.NoticeVersion is null => Loc.T("已是最新版本", "BrimDeck is up to date"), _ => Loc.T("保持 BrimDeck 为最新版本", "Keep BrimDeck up to date")
            };
            var transfer = stage == AppUpdateStage.Downloading ? updates.Transfer : null;
            detail.Text = stage switch
            {
                AppUpdateStage.Downloading => transfer is null ? Loc.T("正在连接…", "Connecting…") : TransferText.Rest(transfer),
                AppUpdateStage.Ready => Loc.T($"{updates.CurrentVersion} → {release?.Version} · 重启后生效，现有设置将保留。", $"{updates.CurrentVersion} → {release?.Version} · Takes effect after a restart. Your settings are kept."),
                AppUpdateStage.Installing => Loc.T("正在退出 BrimDeck，完成后将重新打开。", "BrimDeck is closing and will open again when the update is done."),
                _ when release is not null && updates.IsSkipped(release.Version) => Loc.T("已跳过此版本，不再提示；仍可手动下载。", "This version is skipped and will not be announced again. You can still download it."),
                _ when release is not null && !updates.CanInstall => Loc.T("当前程序不是通过安装包或免安装压缩包获得的，无法在应用内更新。请前往下载页面下载新版本。",
                    "This copy did not come from the installer or the portable package and cannot update itself. Download the new version from the download page."),
                _ when release is not null => Loc.T($"{updates.CurrentVersion} → {release.Version} · 约 {release.Size / 1048576d:0.#} MB", $"{updates.CurrentVersion} → {release.Version} · About {release.Size / 1048576d:0.#} MB"),
                _ when updates.LastChecked is { } time => Loc.T("上次检查 ", "Last checked ") + time.ToLocalTime().ToString("MM-dd HH:mm"),
                _ => updates.AutoCheck ? Loc.T("BrimDeck 会在启动后和每 6 小时于后台检查一次新版本，打开设置时也会检查；也可以随时手动检查。", "BrimDeck checks for a new version in the background after startup and every 6 hours, and when settings open. You can also check at any time.")
                    : Loc.T("自动检查更新已关闭，可以随时手动检查。", "Automatic update checks are off. You can check at any time.")
            };
            // The speed stands out before the rest of the line.
            if (transfer?.Speed is { } speed)
            {
                var words = new Run(TransferText.Speed(speed)); words.SetResourceReference(TextElement.ForegroundProperty, "SettingsTextPrimary");
                var rest = detail.Text; detail.Text = ""; detail.Inlines.Add(words); detail.Inlines.Add(new Run(" · " + rest));
            }
            if (route is not null)
            {
                route.Root.Visibility = RouteShown(updates) ? Visibility.Visible : Visibility.Collapsed;
                route.Refresh();
            }
            // Release notes laid out as in the What's new window (FillNotes), only as text: remote release content cannot run
            // HTML or scripts. Rebuilt only when the notes change, not on every download progress report.
            var text = release?.Notes.For(Loc.Language) ?? "";
            if (text != notesText) { notesText = text; FillNotes(notes, text); }
            noteScroll.Visibility = text.Length > 0 && stage is not AppUpdateStage.Checking ? Visibility.Visible : Visibility.Collapsed;
            progress.Value = updates.Progress; progress.Visibility = stage == AppUpdateStage.Downloading ? Visibility.Visible : Visibility.Collapsed;
            error.Text = updates.Error ?? ""; error.Visibility = updates.Error is null ? Visibility.Collapsed : Visibility.Visible;
            primary.Content = stage == AppUpdateStage.Ready ? Loc.T("安装并重启", "Install and restart") : updates.CanInstall ? Loc.T("下载更新", "Download update") : Loc.T("前往下载页面", "Open download page");
            primary.Visibility = release is not null && stage != AppUpdateStage.Downloading ? Visibility.Visible : Visibility.Collapsed; primary.IsEnabled = !updates.IsBusy;
            check.IsEnabled = !updates.IsBusy; check.Visibility = stage is AppUpdateStage.Downloading or AppUpdateStage.Ready or AppUpdateStage.Installing ? Visibility.Collapsed : Visibility.Visible;
            // On the About page checking is the main action until a found release hands that role to the download button.
            check.Style = (Style)FindResource(inline && release is null ? "SettingsPrimaryButton" : "SettingsOutlineButton");
            cancel.Visibility = stage == AppUpdateStage.Downloading ? Visibility.Visible : Visibility.Collapsed;
            skip.Visibility = release is not null && stage == AppUpdateStage.Available && !updates.IsSkipped(release.Version) ? Visibility.Visible : Visibility.Collapsed;
            skip.IsEnabled = !updates.IsBusy;
            AutomationProperties.SetName(primary, primary.Content.ToString());
        }
        Refresh(); return new UpdateView(root, Refresh);
    }

    // The download route: chosen automatically, GitHub or one of its mirrors. The list tests how fast each route is while it is
    // open; choosing one moves a running download there.
    private UpdateView RouteRow(AppUpdates updates, DownloadRoutes routes)
    {
        string title = Loc.T("下载线路", "Download route"), automatic = Loc.T("自动选择", "Automatic"), shown = "";
        var words = TextLine("", 12, TextPrimary); words.VerticalAlignment = VerticalAlignment.Center;
        var arrow = new Path { Data = Geometry.Parse("M0.5,0.5 L4.5,4.5 L8.5,0.5"), Width = 9, Height = 5, StrokeThickness = 1.25, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 1, 0, 0) };
        arrow.SetResourceReference(Shape.StrokeProperty, "SettingsTextSecondary");
        var content = new DockPanel(); DockPanel.SetDock(arrow, Dock.Right); content.Children.Add(arrow); content.Children.Add(words);
        // Drawn as the settings' other boxes are (SettingsCombo).
        var select = new DropDownButton { Style = (Style)FindResource("SettingsButton"), Value = () => shown, Width = RouteBoxWidth, Height = 31, Padding = new Thickness(9, 0, 10, 0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = content };
        select.SetResourceReference(Control.BackgroundProperty, "SettingsInput"); select.SetResourceReference(Control.BorderBrushProperty, "SettingsInputBorder");
        AutomationProperties.SetName(select, title); AutomationProperties.SetAutomationId(select, "download-route");

        var menu = new Popup { PlacementTarget = select, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4 };
        RouteList? list = null;
        // Built each time it opens, so that the choice made last is the one marked.
        select.Click += (_, _) => { if (!menu.IsOpen) using (OwnFonts()) { list = RouteMenu(updates, routes, () => menu.IsOpen = false); menu.Child = list.Root; } };
        TogglePopup(select, menu);
        menu.Opened += (_, _) =>
        {
            select.CloseMenu = () => menu.IsOpen = false;
            _ = updates.MeasureRoutesAsync(false);
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { if (menu.IsOpen) list?.Current.Focus(); });
        };
        // Closed with the keyboard, the box has the focus again.
        menu.Closed += (_, _) => { if (list?.Root.IsKeyboardFocusWithin == true) select.Focus(); select.CloseMenu = null; updates.StopMeasuring(); };
        void Shut() => menu.IsOpen = false;
        select.Unloaded += (_, _) => Shut();
        // The list keeps the colors it was built with.
        menu.Opened += (_, _) => PaletteChanged += Shut;
        menu.Closed += (_, _) => PaletteChanged -= Shut;

        void Refresh()
        {
            var transfer = updates.Transfer;
            shown = updates.Route is { } chosen ? chosen.Name
                : transfer is null ? automatic
                : transfer.Testing ? Loc.T("自动选择（正在测速…）", "Automatic (testing speeds…)")
                : routes.Find(transfer.Route) is { } used ? Loc.T($"自动选择（{used.Name}）", $"Automatic ({used.Name})") : automatic;
            words.Text = shown;
            // The download ended with the list open: the row is gone, and the tests with it.
            if (!RouteShown(updates)) Shut();
            if (menu.IsOpen) list?.Refresh();
        }
        var row = Row(title, select, help: () => Loc.T("自动选择：先从 GitHub 下载，较慢时改用更快的线路。\n下载过程中可以更换线路，已下载的部分会保留。",
            "Automatic: downloads from GitHub first, and uses a faster route when GitHub is slow.\nYou can change the route during the download; what has been downloaded is kept."));
        return new UpdateView(row, Refresh);
    }
    private const double RouteBoxWidth = 220;
    private static bool RouteShown(AppUpdates updates) => updates.HasUpdate && updates.Stage is AppUpdateStage.Available or AppUpdateStage.Downloading;

    private sealed record RouteList(Border Root, Button Current, Action Refresh);
    private RouteList RouteMenu(AppUpdates updates, DownloadRoutes routes, Action close)
    {
        var speeds = new List<(DownloadRoute Route, TextBlock Text)>();
        var items = new StackPanel { Width = RouteBoxWidth - 12 };
        Button Add(DownloadRoute? route)
        {
            var name = route?.Name ?? Loc.T("自动选择", "Automatic");
            var item = MenuEntry(name, route is null ? "" : " ", true, updates.Route == route);
            if (route is not null) speeds.Add((route, (TextBlock)((DockPanel)item.Content).Children[0]));
            AutomationProperties.SetName(item, name);
            item.Click += (_, _) => { close(); updates.Route = route; };
            items.Children.Add(item);
            return item;
        }
        var current = Add(null);
        foreach (var route in routes.All)
            if (Add(route) is var item && updates.Route == route) current = item;
        items.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.Divider), Margin = new Thickness(9, 4, 9, 4) });
        var again = MenuEntry(Loc.T("重新测速", "Test speeds again"), "", true, false);
        AutomationProperties.SetName(again, Loc.T("重新测速", "Test speeds again"));
        again.Click += (_, _) => { _ = updates.MeasureRoutesAsync(true); };
        items.Children.Add(again);
        items.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { close(); e.Handled = true; return; }
            if (e.Key is not (Key.Down or Key.Up)) return;
            var buttons = items.Children.OfType<Button>().ToList();
            int at = buttons.FindIndex(button => button.IsKeyboardFocused);
            buttons[at < 0 ? 0 : (at + (e.Key == Key.Down ? 1 : buttons.Count - 1)) % buttons.Count].Focus();
            e.Handled = true;
        };
        void Refresh()
        {
            foreach (var (route, text) in speeds)
            {
                // The route in use shows the speed of the download itself.
                var measured = routes.SpeedOf(route.Id);
                bool testing = routes.Testing == route.Id;
                double? speed = updates.Transfer is { } transfer && transfer.Route == route.Id ? transfer.Speed : measured?.BytesPerSecond;
                bool unreachable = !testing && speed is null && measured is { BytesPerSecond: null };
                text.Text = testing ? Loc.T("正在测速…", "Testing…") : unreachable ? Loc.T("无法连接", "Can’t connect") : speed is { } known ? TransferText.Speed(known) : "";
                text.Foreground = UI.Brush(unreachable ? _palette.Negative : TextTertiary);
            }
        }
        Refresh();
        return new RouteList(new Border { Child = items, Background = UI.Brush(_palette.Popup), BorderBrush = UI.Brush(_palette.Border), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(5) }, current, Refresh);
    }
}
