using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.Native;

namespace ReadmeMedia;

// Renders the README images with BrimDeck's own panel code and invented data. Nothing is read from this computer:
// every snapshot, song and cover below is made up, the usage service points at an empty folder, the network is
// replaced by a handler that always fails, and media detection is never started. The panel window stays transparent
// and off screen; each image is taken from its visual tree with RenderTargetBitmap.
//
// The clipboard is never watched (ShelfService.Apply is not called) and no device is asked for its battery (the devices' sources
// are never made): both pages draw the invented entries below.
//
// Usage: ReadmeMedia <output folder> [zh-CN|en-US] [stills,themes,monitor,devices,shelf,hero,settings]  (settings only when named)
internal static class Program
{
    internal const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    [STAThread]
    private static int Main(string[] args)
    {
        var output = Path.GetFullPath(args.Length > 0 ? args[0] : "readme-media");
        var language = args.Length > 1 ? args[1] : Loc.Chinese;
        Directory.CreateDirectory(output);
        int exit = 0;
        // Pictures taken of the visual tree hold nothing the row's layer draws: only its own check turns the layer on.
        if (Environment.GetEnvironmentVariable("BRIMDECK_ROW_LAYER") is null && !(args.Length > 2 && args[2].Split(',').Contains("row-layer-check")))
            Environment.SetEnvironmentVariable("BRIMDECK_ROW_LAYER", "0");
        var app = new App();
        app.InitializeComponent();
        // App raises Startup as soon as the dispatcher runs, even without Application.Run. BrimDeck's OnStartup would
        // start a real instance with real data, or ask the running one to open its settings. OnStartup calls the base
        // method first, so an exception from the Startup event ends it before anything else happens.
        app.Startup += (_, _) => throw new StartupSkipped();
        Dispatcher.CurrentDispatcher.UnhandledException += (_, e) => { if (e.Exception is StartupSkipped) e.Handled = true; };
        // The one setting OnStartup applies before anything else: the narrow scroll bars of the panel and settings.
        app.Resources[SystemParameters.VerticalScrollBarWidthKey] = 7.0;
        Dispatcher.CurrentDispatcher.BeginInvoke(async () =>
        {
            try { await new Renderer(app, output, language, args.Length > 2 ? args[2].Split(',') : []).RunAsync(); }
            catch (Exception ex) { Console.Error.WriteLine(ex); exit = 1; }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        Dispatcher.Run();
        return exit;
    }

    internal static object? Field(object target, string name) => target.GetType().GetField(name, Any)!.GetValue(target);
    internal static void SetField(object target, string name, object? value) => target.GetType().GetField(name, Any)!.SetValue(target, value);
    internal static object? Call(object target, string name, Type[] types, params object?[] args)
        => (target.GetType().GetMethod(name, Any, types) ?? throw new MissingMethodException(target.GetType().Name, name)).Invoke(target, args);
    internal static object? GetProperty(object target, string name) => target.GetType().GetProperty(name, Any)!.GetValue(target);
    internal static void SetProperty(object target, string name, object? value) => target.GetType().GetProperty(name, Any)!.SetValue(target, value);
}

internal sealed class StartupSkipped : Exception;

internal sealed class Offline : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => throw new HttpRequestException("The README renderer works offline.");
}

internal sealed class NoDesktop : IDesktopSources
{
    public string? ReadCursorToken(string database) => null;
    public Task<IReadOnlyList<LocalEndpoint>> FindAntigravityAsync(CancellationToken cancellation) => Task.FromResult<IReadOnlyList<LocalEndpoint>>([]);
}

internal sealed record Frame(BitmapSource Image, double Time);

internal sealed partial class Renderer(App app, string output, string language, string[] scenes)
{
    private bool Wants(string scene) => scenes.Length == 0 || scenes.Contains(scene);
    private MainWindow _deck = null!;
    private object _shelf = null!;
    private FrameworkElement _stage = null!;
    private DeckSettings _settings = null!;
    private readonly DateTimeOffset _now = DateTimeOffset.Now;
    private BitmapSource _cover = null!;
    private MediaTrack _track = null!, _other = null!;
    private readonly List<Frame> _frames = [];
    // Called with the clip's time before each frame of a recording is taken.
    private Action<double>? _onFrame;
    private readonly Dictionary<string, object> _marks = [];
    private double _clock;
    // The scale of the README's pictures: twice the panel's size, more pixels than the README shows them at even on a 200 % screen.
    // At four times the size (1.4.0) the README downloaded about four times as much for no sharper picture. compose.py's SCALE is the same.
    private const double ReadmeScale = 2;
    // The music page's width in the README: wide enough for the eight page buttons at their full width left of the clock
    // (MainWindow.FitPageSwitch); at the default 440 they narrowed or went into the more button.
    private const double MusicReadmeWidth = 640, MusicReadmeHeight = 325;
    private AnimationTime? _time;
    private bool _english;

    public async Task RunAsync()
    {
        Loc.Use(language); _english = Loc.IsEnglish;
        var folder = Path.Combine(Path.GetTempPath(), "BrimDeck.ReadmeMedia." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var offline = new HttpClient(new Offline());
        _settings = BuildSettings();
        Program.SetProperty(app, "Settings", _settings);
        Program.SetProperty(app, "Store", new SettingsStore(folder));
        Program.SetProperty(app, "Prices", new Pricing(folder, offline));
        Program.SetProperty(app, "Secrets", new ProviderSecrets(folder));
        Program.SetProperty(app, "Usage", new UsageService(new NoDesktop(), DataLocations.Resolve(folder, folder, folder, folder, folder, folder), offline));
        // The panel subscribes to the lyrics as it is made; this one finds none offline and reads no Apple Music cache.
        Program.SetProperty(app, "Lyrics", new LyricsService(offline, () => [], Path.Combine(folder, "apple-music-lyrics.json")));
        // The toolbar reads the update notice on every render.
        var backend = Type.GetType("BrimDeck.Updates.GitHubUpdates, BrimDeck")!.GetMethod("Create", [typeof(string)])!.Invoke(null, [folder]);
        Program.SetProperty(app, "Updates", new AppUpdates((IAppUpdateBackend)backend!, folder));
        // The clipboard and file transfer: the service is made on an empty folder of this run and never told to record.
        _shelf = Activator.CreateInstance(Type.GetType("BrimDeck.ShelfService, BrimDeck")!, Program.Any, null, [folder, Dispatcher.CurrentDispatcher], null)!;
        Program.SetProperty(app, "Shelf", _shelf);
        FillShelf(folder);
        // The clipboard page's toolbar asks the clipboard sync whether it is connected on every render. Made on the empty folder of
        // this run and never applied, it connects to nothing and says it is not connected; ClipboardSyncScene sets up its own.
        Program.SetProperty(app, "ClipboardSync", Activator.CreateInstance(Type.GetType("BrimDeck.ClipboardSyncService, BrimDeck")!, Program.Any, null, [app, folder], null)!);
        // The devices: the object the panels read, made without its constructor, so none of its sources exists. Disposed, it
        // ignores every demand; its roster holds the invented readings.
        var devices = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(Type.GetType("BrimDeck.Native.DeviceBatteries, BrimDeck")!);
        var roster = new DeviceRoster();
        foreach (var group in InventedDevices().GroupBy(device => device.Source)) roster.Set(group.Key, [.. group]);
        Program.SetField(devices, "_roster", roster);
        Program.SetField(devices, "_disposed", true);
        Program.SetProperty(devices, "Settled", true);
        Program.SetProperty(devices, "Showing", roster.All);
        _devices = devices; _roster = roster;
        Program.SetProperty(app, "Devices", devices);

        _deck = new MainWindow(app) { Opacity = 0, IsHitTestVisible = false };
        Program.SetProperty(app, "Deck", _deck);
        // The window's own Loaded handler starts media detection, pointer tracking and the first read of real data;
        // none of that may run here. Loaded may also never come while the displays are off, so nothing waits for it.
        var store = typeof(UIElement).GetProperty("EventHandlersStore", Program.Any)!.GetValue(_deck);
        var handlers = (RoutedEventHandlerInfo[]?)store?.GetType().GetMethod("GetRoutedEventHandlers", Program.Any)!.Invoke(store, [FrameworkElement.LoadedEvent]);
        foreach (var handler in handlers ?? []) _deck.RemoveHandler(FrameworkElement.LoadedEvent, handler.Handler);
        // The window's change of scale builds the panel again (MainWindow's DpiChanged handler), which dropped the invented
        // readings of the collapsed row; here the scale changes only for the pictures (UseScale).
        var scaled = (RoutedEventHandlerInfo[]?)store?.GetType().GetMethod("GetRoutedEventHandlers", Program.Any)!.Invoke(store, [Window.DpiChangedEvent]);
        foreach (var handler in scaled ?? []) _deck.RemoveHandler(Window.DpiChangedEvent, handler.Handler);
        // The music page's columns as a user drags them wider than the default (.36): the lyrics start further right.
        Program.SetField(_deck, "_musicInfoShare", .37);
        // Foreground-window changes would re-apply the settings in the middle of a capture.
        Program.SetField(Program.Field(_deck, "_host")!, "ContextChanged", null);
        // Keep the transparent window off screen; ApplySettings centres it on the primary screen each time.
        _deck.LocationChanged += (_, _) => { if (_deck.Left > -10000) _deck.Left = -20000; };
        // The one-minute read would overwrite the invented state. The timer itself still runs for the countdown ring.
        Program.SetField(Program.Field(_deck, "_refresh")!, "Tick", null);
        if (scenes.Contains("compact-perf"))
        {
            // Before ApplySettings, which shows the window. This scene only arranges the detached stage.
            try { await CompactPerf(); }
            finally { Directory.Delete(folder, true); }
            return;
        }
        _deck.ApplySettings();
        await Settle();
        _stage = (FrameworkElement)_deck.Content;

        _cover = Cover();
        (_track, _other) = Tracks();
        _deck.SetSnapshots(Snapshots());
        Program.Call(_deck, "ApplyMediaUpdate", [typeof(MediaTrack), typeof(IReadOnlyList<MediaTrack>), typeof(BitmapSource), typeof(bool)], _track, new List<MediaTrack> { _track, _other }, _cover, false);
        _deck.ApplySettings();
        await Settle();

        // The folder of this run goes whether or not a scene fails: it holds the invented files of the file transfer.
        try
        {
            if (scenes.Contains("text-checks")) { await TextPages(folder, check: true); return; }
            if (scenes.Contains("notice-open-check")) { await CheckNoticeOpening(); return; }
            if (scenes.Contains("track-notice-check")) { await CheckTrackNotice(); return; }
            if (scenes.Contains("row-layer-check")) { await CheckRowLayer(); return; }
            if (scenes.Contains("pixel-shift-check")) { await CheckPixelShift(); return; }
            if (scenes.Contains("shelf-update-check")) { await CheckShelfUpdate(folder); return; }
            if (scenes.Contains("text-pages")) await TextPages(folder);
            if (scenes.Contains("text-frames") || scenes.Contains("text-settings-frames") || scenes.Contains("text-grid-frames") || scenes.Contains("text-calendar")) await TextFrames(folder);
            if (scenes.Contains("text-perf")) await TextPerf();
            if (Wants("stills")) await Stills();
            if (Wants("themes")) await Themes();
            if (Wants("monitor")) await Monitor();
            if (scenes.Contains("process-gpu")) await ProcessGpuScene();
            if (Wants("devices")) await DevicesScene();
            if (Wants("shelf")) await ShelfScene();
            if (Wants("taskbar")) await TaskbarCapsule();
            // The weather, notices and planner pages, the collapsed row with their parts and the quota notice; the hero shows the same data.
            if (Wants("pages")) await ReadmePages();
            if (Wants("hero")) await Hero();
            // The "配额与统计" page: one row per application with its sources, name and colours.
            // Not used by the README at present; rendered only when asked for by name.
            if (scenes.Contains("settings")) await SettingsPage("settings", 3);
            if (scenes.Contains("agenda-settings")) { await SettingsPage("agenda-settings", 23, height: 1500); await SettingsPage("agenda-settings-narrow", 23, height: 1500, width: 840); }
            // The music page at its presets and at the ends of its size range; for checking layout changes, not for the README.
            if (scenes.Contains("music-sizes")) await MusicSizes();
            // The stacked layout centred without the cover: a title that fits and one that does not, beside few and many bars.
            if (scenes.Contains("music-centred")) await MusicCentred();
            // The clipboard page side by side and stacked, at three sizes, and the stacked cards trading places; for checking, not for the README.
            if (scenes.Contains("shelf-settings-stacked")) { _settings.ShelfArrangement = ShelfArrangement.Stacked; await SettingsPage("shelf-layout-settings-stacked", 17); }
            if (scenes.Contains("shelf-layout")) { await ShelfLayouts(); await SettingsPage("shelf-layout-settings", 17); }
            // Every way the two columns show their entries, with their states; for checking, not for the README.
            if (scenes.Contains("shelf-views")) await ShelfViews();
            if (scenes.Contains("shelf-names")) { await ShelfViews(names: true); await SettingsPage("shelf-names-settings", 14); }
            // What the pictures do not show, measured: see ShelfMeasures.
            if (scenes.Contains("shelf-measures")) await ShelfMeasures();
            // The clipboard sync page and its connecting windows in each state; for checking, not for the README.
            if (scenes.Contains("clipboard-sync")) await ClipboardSyncScene(folder);
            // The windows that send and receive files with WeType in each state; for checking, not for the README.
            if (scenes.Contains("wetype-files")) await WeTypeFileScene(app, output, folder);
            // The line at the foot of the clipboard page that says why a click only copied, at the smallest panel and a usual one.
            if (scenes.Contains("shelf-notice")) await ShelfNotice();
            if (scenes.Contains("shelf-trouble")) await ShelfTroubleScene();
            // The file transfer's settings, and the word beside the pointer while files are dragged out; for checking.
            if (scenes.Contains("transfer-settings")) { await DragHints(); await SettingsPage("transfer-settings", 14, tips: true); }
            // The open panel's clock giving way to the memory release's mark (MemoryMarkScene); for checking.
            if (scenes.Contains("memory-mark")) await MemoryMarkScene();
            // A notice on the island at each level and alignment, in each collapsed form; for checking, not for the README.
            if (scenes.Contains("notice-levels")) await NoticeLevelsScene();
            // A quota notice (QuotaNotices) over the whole island and in the quota rings' place, with the island under it; for checking.
            if (scenes.Contains("quota-notice")) await QuotaNoticeScene();
            // A notice's buttons on the island, by how the panel opens and by what the notice offers; for checking.
            if (scenes.Contains("notice-buttons")) await NoticeButtonsScene();
            // A notice on the island on every edge and wherever the capsule is, with where its window lies; for checking.
            if (scenes.Contains("notice-edges")) await NoticeEdgesScene();
            // The music backdrop behind the collapsed notch and the open Music page on every edge; for checking.
            if (scenes.Contains("music-wash-edges")) await MusicWashEdgesScene();
            // The empty music page's player tiles and the players' settings; for checking, not for the README.
            if (scenes.Contains("music-launchers")) await MusicLaunchersScene();
            // The music page's rounded parts in each of its layouts; for checking.
            if (scenes.Contains("music-corners")) await MusicCornersScene();
            if (scenes.Contains("lyric-timing")) await LyricTimingScene();
            if (scenes.Contains("media-apps")) await MediaApps();
            // The row of the notices' "Apps" settings that says brim is not on PATH, in each of its states; for checking.
            if (scenes.Contains("brim-path")) await BrimPathScene();
            // The AI coding tools' settings page with its switches for answering on the island; for checking.
            if (scenes.Contains("agent-asks")) await AgentAsksScene();
            if (scenes.Contains("agent-icons")) await AgentIconsScene();
            // The agents' settings page in each state: the tools' table, the notice styles, and the dialog for other tools; for checking.
            if (scenes.Contains("agent-tools")) await AgentToolsScene();
            // The off-peak week of an expanded application row in each of its states; for checking.
            if (scenes.Contains("offpeak")) await OffPeakScene();
            // The app update with its download route and speed, in each of its states; for checking.
            if (scenes.Contains("update-route")) await UpdateRouteScene();
            // The local lyrics page (音乐 › 本地歌词) in each of its states; for checking.
            if (scenes.Contains("local-lyrics")) await LocalLyricsScene();
            if (scenes.Contains("agent-styles")) await AgentStylesScene();
            if (scenes.Contains("agent-connect")) await AgentConnectScene();
            // The same page with WSL distributions: those left out of the search, tools found in them, a stopped one; for checking.
            if (scenes.Contains("agent-wsl")) await AgentWslScene();
            // The mailboxes' settings page in each state and the window that adds a mailbox; for checking.
            if (scenes.Contains("mail")) await MailScene();
            if (scenes.Contains("mail-rich")) await MailRichScene();
            // The island's light when a notice arrives, in every theme on a light and a dark desktop, and a long island's motion; for checking.
            if (scenes.Contains("notice-glow")) await NoticeGlowScene();
            // The notices page with conversations of several messages, and the notices settings page; for checking.
            if (scenes.Contains("notices-page")) await NoticesPageScene();
            // The rain alert as a listed notice: rain, snow and sleet in the focus, a long place, the narrowest page; for checking.
            if (scenes.Contains("rain-notice")) await RainNoticeScene();
            // The notices page's source filter and search at each width and in each state; for checking.
            if (scenes.Contains("notices-filter")) await NoticeFilterScene();
            // The clipboard page's search box beside the button that receives files, and its moves; for checking.
            if (scenes.Contains("header-search")) await HeaderSearchScene();
            // The tools of the notices list's head (unread, all read, the more button's menu) in each state, and "未读" measured at each
            // display scale; for checking.
            if (scenes.Contains("notice-head")) await NoticeHeadScene();
            // The empty notices page at each height, state and language, and its parts while the height is dragged; for checking.
            if (scenes.Contains("notice-empty")) await NoticeEmptyScene();
            if (scenes.Contains("notice-sessions")) await NoticeSessionsScene();
            // The notices page's two columns: the focus's head, the list's share and its line, and the wheel; for checking.
            if (scenes.Contains("notice-columns")) await NoticeColumnsScene();
            // The notices list unfolded and folded into its strip, with the focus's glow; for checking.
            if (scenes.Contains("notice-fold")) await NoticeFoldScene();
            // The menu of a row of the notices list for each kind of source and state, and a conversation marked unread; for checking.
            if (scenes.Contains("notice-row-menu")) await NoticeRowMenuScene();
            // The notices page with a ringing call and its buttons that answer and decline it; for checking.
            if (scenes.Contains("notice-call")) await NoticeCallScene();
            // The notices' "Apps" settings page in each state, and the menu that adds an app from the notice history; for checking.
            if (scenes.Contains("notice-apps")) await NoticeAppsScene();
            // The notices' "通用" page and the group titles' spacing on several pages; for checking.
            if (scenes.Contains("notice-general-check")) await NoticeGeneralCheckScene();
            // The general page's "时区" with its list, and the planner through a change of time zone; for checking.
            if (scenes.Contains("time-zone")) await TimeZoneScene();
            // About › 数据存储 with the data moved, parts kept apart (one unreachable) and files left behind, and the windows of a
            // move: its progress and the question at start when the data folder cannot be reached; for checking.
            if (scenes.Contains("data-storage")) await DataStorageScene();
            // The checks of a new data place: each tick's and cross's ink against its first line's letters; for checking.
            if (scenes.Contains("data-checks")) await DataChecksScene();
            // The apps page with applications' "提示样式" open at three widths; for checking.
            if (scenes.Contains("notice-own-looks")) await NoticeOwnLooksScene();
            // The windows that ask before DingTalk's and WeChat's messages are read, beside NetEase's full control; for checking.
            if (scenes.Contains("chat-read")) await ChatReadScene();
            // What one frame of dragging the panel's edges costs on the notices page, beside the system monitor; for checking.
            if (scenes.Contains("notice-resize")) await NoticeResizeScene();
            if (scenes.Contains("resize-check")) await CheckPageResize();
            if (scenes.Contains("notice-perf")) await NoticePerfScene();
            // What switching to each page of the open panel costs; for checking.
            if (scenes.Contains("page-switch-perf")) await PageSwitchPerfScene();
            if (scenes.Contains("fluid-pages-perf")) await FluidPagesPerfScene();
            // The clipboard and file transfer page built with few and with many entries, in each way of showing them; for checking.
            if (scenes.Contains("shelf-many-perf")) await ShelfManyPerfScene();
            // The clipboard page's "表情" and "符号" in their sizes and states; for checking.
            if (scenes.Contains("picker")) await PickerScene();
            if (scenes.Contains("page-toolbar")) await PageToolbarScene();
            if (scenes.Contains("notice-row-motion")) await NoticeRowMotionScene();
            // The notices page refreshed while its list is at the top: the scroll bar keeps its length; for checking.
            if (scenes.Contains("notice-refresh")) await NoticeRefreshScene();
            // The collapsed count of unread notices on each form, and where it is set; for checking.
            if (scenes.Contains("notice-strip")) await NoticeStripScene();
            // The collapsed notices and coding agents: stacked icons, the agents' states, merged, a short capsule; for checking.
            if (scenes.Contains("attention-strip")) await AttentionStripScene();
            if (scenes.Contains("notice-agenda")) await NoticeAgendaScene();
            // Every clock style with the date in each place and format, alone on the notch and beside the rings, and the clock's
            // settings with the date on; for checking.
            if (scenes.Contains("clock-dates")) await ClockDatesScene();
            if (scenes.Contains("clock-settings")) await ClockSettingsScene();
            if (scenes.Contains("agenda")) await AgendaScene();
            if (scenes.Contains("agenda-pictures")) await AgendaPicturesScene();
            if (scenes.Contains("agenda-calendar")) await AgendaCalendarScene();
            // Repeating by another calendar: the choices, the editor's field and the day picker in each calendar; for checking.
            if (scenes.Contains("agenda-repeat")) await AgendaRepeatScene();
            // The month turned by the wheel and the arrows, frame by frame; for checking.
            if (scenes.Contains("agenda-month")) await AgendaMonthTurnScene();
            // The weather page in each of its states, sizes and themes, the collapsed part, the alerts and the settings; for checking.
            if (scenes.Contains("weather")) await WeatherScene();
            // The window that adds a city with real search results, nothing found and the search unavailable; for checking.
            if (scenes.Contains("add-city")) await AddCityScenes();
            // The collapsed row with the planner part in each of its states; for checking.
            if (scenes.Contains("agenda-strip")) await AgendaStripScene();
            // Memory and the drives showing what is in use and what is free, expanded and collapsed, and the option; for checking.
            // The expanded monitor's grid editor on its settings page, the saved grid and the readings waiting above it; for checking.
            if (scenes.Contains("monitor-grid"))
            {
                _settings.ExpandedCustomCards = true;
                _settings.ExpandedGridTiles = [new(ExpandedItem.Cpu, null, 0, 0, 3, 2), new(ExpandedItem.Gpu, null, 3, 0, 1, 2), new(ExpandedItem.Memory, null, 0, 2, 1, 1),
                    new(ExpandedItem.Download, null, 1, 2, 2, 1), new(ExpandedItem.Upload, null, 0, 3, 2, 2), new(ExpandedItem.Power, null, 0, 5, 4, 1), new(ExpandedItem.Processes, null, 2, 3, 2, 2)];
                await SettingsPage("monitor-grid-settings", 9, 2600, tips: true);
                await MonitorGrid();
            }
            if (scenes.Contains("monitor-free")) { await MonitorFree(); await SettingsPage("monitor-free-settings", 9, 1100, tips: true); }
            // The drives' boxes in the collapsed row and their lines on the expanded page, in each choice and at extremes; for checking.
            if (scenes.Contains("drives")) await DrivesScene();
            // The even-pace line on each quota bar and its hover tooltip; for checking.
            if (scenes.Contains("pace")) await PaceScene();
            // The backup section of the displays and profiles page, and the export and import windows in each state; for checking.
            if (scenes.Contains("config-backup")) { await ConfigBackupScene(); await SettingsPage("backup-settings", 16, 1500); }
            // The indicator that opens into the capsule or the notch on each edge: the line, that style in its place, the panel opened from it, and
            // the line after the panel closes; its option on the collapsed view page. For checking, not for the README.
            // The last time's readings, faded, while the devices are read again: the page as tiles, as one device and as a list,
            // and the collapsed row. For checking, not for the README.
            if (scenes.Contains("devices-earlier")) await DevicesEarlier();
            // Battery time estimates on the detail line (time left, time to full, in days, still collecting) on the page as tiles and at
            // two smaller sizes, and the switch with Clear readings on the settings page. For checking, not for the README.
            if (scenes.Contains("devices-estimates")) await DevicesEstimates();
            // The frame around the part under the pointer, on each form and edge; for checking.
            if (scenes.Contains("hover-frame")) await HoverFrames();
            // The model details' usage trend chart and its button; for checking.
            if (scenes.Contains("usage-trend")) await UsageTrendScene();
            // The model details' table at each of its width tiers, with one row, many rows, extremes and no records; for checking.
            if (scenes.Contains("usage-table")) await UsageTableScene();
            if (scenes.Contains("line-capsule")) { await LineCapsule(); _settings.Style = CompactStyle.Line; await SettingsPage("line-capsule-settings", 1, 1300, tips: true); }
        }
        finally
        {
            Directory.Delete(folder, true);
            if (_readmeFolder is not null && Directory.Exists(_readmeFolder)) try { Directory.Delete(_readmeFolder, true); } catch (IOException) { }
        }
    }

    // The notices page at its default and its narrowest size, with invented notices: a chat with several messages (one row in the
    // list, the others under the newest in the focus), a long title, a notice without a title, an application without an icon.
    // No notice source is started: the notice center is only made, and the notices go straight to its list.
    private async Task NoticesPageScene()
    {
        _settings.Animations = false; _settings.NoticesPage = true;
        foreach (var listed in DeckSettings.DefaultNoticeApps()) if (_settings.NoticeRule(listed.Key) is null) _settings.NoticeApps.Add(listed);
        _settings.NoticeAppsListed = true;
        foreach (var listed in new[] { "Outlook", "Claude", "Backup Tool" })
            if (_settings.NoticeRule("windows:" + listed) is null) _settings.NoticeApps.Add(new NoticeAppRule { Key = "windows:" + listed, Name = listed });
        _settings.NoticeRule("windows:Backup Tool")!.Enabled = false;
        _settings.NoticeRule("windows:Outlook")!.Level = NoticeLevel.Silent;
        // DingTalk and Feishu, listed by default, have sent nothing yet: their rows say what to turn on.
        _settings.NoticeApps.Add(new NoticeAppRule { Key = "windows:Claude Desktop With A Very Long Application Name (User Setup)", Name = "Claude Desktop With A Very Long Application Name (User Setup)", Level = NoticeLevel.Persistent, Styles = new() });
        var center = Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!;
        Program.SetProperty(app, "Notices", center);
        var hub = (NoticeHub)center.GetType().GetProperty("Hub", Program.Any)!.GetValue(center)!;
        int serial = 0;
        void Add(string app, string title, string body, int minutesAgo, NoticeCategory category = NoticeCategory.Message)
            => hub.Receive(new NoticeInput
            {
                Origin = NoticeOrigin.Windows, AppKey = "windows:" + app, AppName = app, AppId = app, InstanceKey = "windows:" + app + ":" + ++serial, Title = title, Body = body,
                Category = category, Capabilities = NoticeCapabilities.OpenApp, CreatedAt = _now.AddMinutes(-minutesAgo)
            }, _now.AddMinutes(-minutesAgo).ToUniversalTime());
        Add("Outlook", Loc.T("周会改到周四下午三点，请确认是否可以参加并回复", "The weekly meeting moves to Thursday at three; please confirm whether you can attend"), Loc.T("王敏：会议室改到 5 楼", "Wang: the room is now on the 5th floor"), 50);
        Add("QQ", Loc.T("设计评审群", "Design review"), Loc.T("小林：稿子我放到共享盘了", "Lin: the draft is on the shared drive"), 31);
        Add("QQ", Loc.T("产品群", "Product team"), Loc.T("小周：今天的版本什么时候发？", "Zhou: when does today's build go out?"), 12);
        Add("Claude", Loc.T("系统配置导出功能", "Settings export"), Loc.T("BrimDeck 配置导出方案已出，分两阶段，密钥可选加密", "The export plan is ready: two stages, keys optionally encrypted"), 9, NoticeCategory.Task);
        Add("QQ", Loc.T("产品群", "Product team"), Loc.T("阿杰：下午四点，测试刚过", "Jie: at four, the tests just passed"), 6);
        Add("Backup Tool", "", Loc.T("备份已完成，共 1,284 个文件", "Backup finished: 1,284 files"), 4, NoticeCategory.Info);
        Add("QQ", Loc.T("产品群", "Product team"), Loc.T("小周：好的，更新说明我来写，写完发群里大家看一下有没有遗漏的地方", "Zhou: fine, I will write the release notes and post them here so everyone can check whether anything is missing"), 1);
        SelectPage(DeckPage.Notices);
        foreach (var (width, height) in new (double, double)[] { (760, 330), (460, 280), (440, 140) })
        {
            _settings.NoticesWidth = width; _settings.NoticesHeight = height; Refresh();
            _deck.SetExpanded(true, true);
            await Settle();
            await Save($"notices-page-{width}x{height}", 2);
        }
        // The glow behind the focus column on the light surfaces, where it is held by NoticeGlow.LightDifference and LightBlue.
        var look = Type.GetType("BrimDeck.PanelTheme, BrimDeck")!.GetMethod("Use", [typeof(DeckSettings), typeof(bool), typeof(bool)])!;
        string wasTheme = _settings.PanelTheme;
        _settings.NoticesWidth = 760; _settings.NoticesHeight = 330;
        foreach (string theme in new[] { PanelThemes.Light, "github-light", PanelThemes.IslandHoliday })
        {
            _settings.PanelTheme = theme; look.Invoke(null, [_settings, false, false]); Refresh();
            _deck.SetExpanded(true, true);
            await Settle();
            await Save($"notices-page-760x330-{theme}", 2);
        }
        _settings.PanelTheme = wasTheme; look.Invoke(null, [_settings, false, false]); Refresh();
        SelectPage(DeckPage.Usage);
        _deck.SetExpanded(false, true);
        _settings.Animations = true;
        hub.Receive(new NoticeInput { Origin = NoticeOrigin.Cli, AppKey = "cli:Claude Code", AppName = "Claude Code", InstanceKey = "cli::cc:1", Title = Loc.T("等待批准", "Waiting for approval") }, _now.ToUniversalTime());
        hub.Receive(new NoticeInput { Origin = NoticeOrigin.Cli, AppKey = "cli:Ubuntu:nightly-build", AppName = "nightly-build", Distro = "Ubuntu", InstanceKey = "cli:Ubuntu:nb:1", Title = Loc.T("构建完成", "Build finished") }, _now.ToUniversalTime());
        // The page switch's bell with the dot for the two notices not seen yet.
        _deck.SetExpanded(true, true);
        await Settle();
        await Save("notices-badge", 3);
        _deck.SetExpanded(false, true);
        await SettingsPage("notices-settings", 19, height: 2000, tips: true);
        await SettingsPage("notice-apps-settings", 20, height: 1100, tips: true);
        // Applications' own looks open under their rows: a level-3 application, a chat at level 2 with its glow color and its
        // calls' look, and the Clock, whose alarms stay whatever its level.
        _settings.NoticeRule("windows:QQ")!.Styles = new() { Flash = new() { Color = "#6E9CF0", Seconds = 8 }, Call = new() { Color = "#5DC98C", Liquid = true } };
        string clock = NoticeKeys.Windows("Microsoft.WindowsAlarms_8wekyb3d8bbwe!App");
        if (_settings.NoticeRule(clock) is null) _settings.NoticeApps.Add(new NoticeAppRule { Key = clock, Name = Loc.T("时钟", "Clock") });
        _settings.NoticeRule(clock)!.Styles = new() { Stay = new() { Color = NoticeStyle.AppColor } };
        await SettingsPage("notice-apps-own", 20, height: 2600, prepare: window =>
        {
            ((HashSet<string>)Program.Field(window, "_noticeAppsOpen")!).Add("windows:Claude Desktop With A Very Long Application Name (User Setup)");
            ((HashSet<string>)Program.Field(window, "_noticeAppsOpen")!).Add("windows:QQ");
            ((HashSet<string>)Program.Field(window, "_noticeAppsOpen")!).Add(clock);
            ((HashSet<string>)Program.Field(window, "_noticeAppsOpen")!).Add("windows:Outlook");
        });
    }

    // The island with a notice on it (IslandNotice). Its window is never shown: it is laid out as it lays itself out, its motion
    // is stepped to a chosen moment, and the picture is taken from its visual tree. One sheet per collapsed form, on a backdrop
    // against which both the island and its backlight show. No notice source is started: the notice center is only made.
    private async Task NoticeLevelsScene()
    {
        const double scale = 3, pad = 14, labelHeight = 18;
        Program.SetProperty(app, "Notices", Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!);
        var type = Type.GetType("BrimDeck.IslandNotice, BrimDeck")!;
        string title = Loc.T("产品群", "Product team"), reply = Loc.T("收到", "Got it");
        string longer = Loc.T("小林：下午三点在三楼会议室开评审会，请带上上周的测试报告和改动清单", "Lin: the review is at three in the room on the third floor; bring last week's test report and the list of changes");
        foreach (var style in new[] { CompactStyle.Notch, CompactStyle.Capsule, CompactStyle.Line })
        {
            _settings.Style = style; Refresh();
            await Settle();
            var window = (Window)Activator.CreateInstance(type, Program.Any, null, [_deck, app], null)!;
            var shots = new List<(string Label, BitmapSource Picture, Size Size)>();
            void Shot(string label, NoticeLevel level, double time, string body, NoticeAlign? asked = null, bool subdued = false, int count = 1, AttentionItem? given = null, NoticeStyle? look = null, NoticeSlot? slot = null, Action<Notice>? setup = null)
            {
                var notice = new Notice { AppKey = "windows:Chat", AppName = "QQ", Title = title, Body = body, Align = asked, Slot = slot, ReceivedAt = _now, CreatedAt = _now };
                setup?.Invoke(notice);
                var item = given ?? new AttentionItem { Lane = "main", Kind = AttentionKind.Notice, Key = notice.Id, Payload = notice, Level = level, Count = count, Duration = TimeSpan.FromSeconds(6),
                    Style = look ?? _settings.NoticeStyles.For(level) };
                if (subdued) typeof(AttentionItem).GetProperty(nameof(AttentionItem.Subdued))!.SetValue(item, true);
                Program.SetField(window, "_item", item);
                Program.Call(window, "Layout", []); Program.Call(window, "Dress", []); Program.Call(window, "BuildContent", []); Program.Call(window, "KeepAt", [typeof(double)], scale);
                Program.Call(window, "StartMotion", []);
                bool moving = Program.Field(window, "_liquid") is not null;
                if (moving) Program.Call(window, "Step", [typeof(double)], (double)Program.Field(window, "_start")! + time);
                var stage = (FrameworkElement)window.Content;
                var size = new Size(window.Width, window.Height);
                stage.Measure(size); stage.Arrange(new Rect(size)); stage.UpdateLayout();
                var picture = new RenderTargetBitmap((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                picture.Render(stage); picture.Freeze();
                Program.Call(window, "StopMotion", []);
                shots.Add((label + (moving ? string.Create(CultureInfo.InvariantCulture, $"  (t = {time:0.##} s)") : "  (still)"), picture, size));
            }
            // The moments: the backlight's first and second flash; the indicator's breath at its brightest.
            bool line = style == CompactStyle.Line;
            double first = line ? IslandLiquid.Breath / 2 : .12, second = line ? IslandLiquid.Breath / 2 : .42;
            Shot("Level 1 (text)", NoticeLevel.Plain, first, reply);
            Shot("Level 2, glow", NoticeLevel.Glow, first, reply);
            Shot("Level 2, lively", NoticeLevel.Glow, second, reply, look: new NoticeStyle { Liquid = true });
            Shot("Level 3, lively, white", NoticeLevel.Persistent, second, reply);
            Shot("Level 3, glow, amber", NoticeLevel.Persistent, first, reply, look: new NoticeStyle { Color = "#F0A35E" });
            Shot("Level 3, lively, red", NoticeLevel.Persistent, second, reply, look: new NoticeStyle { Liquid = true, Color = "#EF6A6A" });
            Shot("Level 2 beyond the rate limit: shown as level 1", NoticeLevel.Glow, second, reply, subdued: true, look: new NoticeStyle { Liquid = true });
            if (!line)
            {
                // The scene's island shows the quota rings and the equalizer: a sender may ask for the rings' place (--slot); a part the
                // island does not show (the clock) leaves the notice the whole island.
                Shot("Level 1 in the quota rings' place (--slot usage)", NoticeLevel.Plain, first, reply, slot: NoticeSlot.Usage);
                Shot("Level 1 in the rings' place, a long line scrolls there", NoticeLevel.Plain, first, longer, slot: NoticeSlot.Usage);
                Shot("Level 1 in the clock's place, not shown: the whole island", NoticeLevel.Plain, first, reply, slot: NoticeSlot.Clock);
                // A quota that rose to its critical level (QuotaNotices): its ring in place of an icon, across the whole island.
                void Quota(Notice n)
                {
                    n.Origin = NoticeOrigin.Internal; n.AppKey = NoticeKeys.Internal("usage"); n.AppName = Loc.T("AI 用量", "AI usage");
                    n.IconRef = "quota:" + _settings.Apps[0].InstanceId.ToString("N") + ":91"; n.Title = _settings.Apps[0].Name;
                }
                string quota = Loc.T("5 小时 已用 91% · 16:43 重置", "5-hour 91% used · resets 16:43");
                Shot("Quota alert", NoticeLevel.Plain, first, quota, setup: Quota);
                Shot("Align left asked by the sender", NoticeLevel.Plain, first, reply, asked: NoticeAlign.Left);
                Shot("Align right asked by the sender", NoticeLevel.Plain, first, reply, asked: NoticeAlign.Right);
                Shot("Merged, count 3, center", NoticeLevel.Plain, first, reply, count: 3);
                // The marks of their own (IslandNotice.Marks.cs): the application's real icon round, a call, a coding agent waiting.
                Shot("The application's icon, round", NoticeLevel.Plain, first, reply, setup: n => n.IconRef = "aumid:QQ");
                Shot("A call ringing for 8 s", NoticeLevel.Persistent, first, Loc.T("QQ 语音通话", "QQ voice call"), asked: NoticeAlign.Left, setup: n => { n.Title = Loc.T("张三", "Zhang San"); n.Call = true; n.CreatedAt = DateTimeOffset.UtcNow.AddSeconds(-8); });
                Shot("A call that stopped", NoticeLevel.Plain, first, Loc.T("未接来电", "Missed call"), asked: NoticeAlign.Left, setup: n => { n.Title = Loc.T("张三", "Zhang San"); n.Call = true; n.SourcePresent = false; });
                Shot("Claude Code waiting for an approval", NoticeLevel.Persistent, first, "npm test", asked: NoticeAlign.Left,
                    setup: n => { n.AppName = "Claude Code"; n.Title = Loc.T("运行命令", "Run a command"); n.Awaited = true; n.ReplaceKey = "agent:claude:s1"; });
                Shot("Codex asking a question", NoticeLevel.Persistent, first, Loc.T("数据库用 SQLite 还是 PostgreSQL？", "SQLite or PostgreSQL?"), asked: NoticeAlign.Left,
                    setup: n => { n.AppName = "Codex"; n.Title = Loc.T("提问", "Question"); n.Awaited = true; n.ReplaceKey = "agent:codex:s2"; n.Questions = [new BrimDeck.Protocol.NoticeQuestion { Question = "?" }]; });
                Shot("Longer than the island: starts at the left and scrolls", NoticeLevel.Plain, first, longer, asked: NoticeAlign.Right);
                // A track change on the whole island (MusicTrackNotice): the title and the artist, no cover in this picture.
                AttentionItem Song() => new()
                {
                    Lane = "main", Kind = AttentionKind.Track, Key = "track", Level = NoticeLevel.Plain, Duration = TimeSpan.FromSeconds(4),
                    Payload = Activator.CreateInstance(Type.GetType("BrimDeck.TrackNoticeContent, BrimDeck")!, Program.Any, null, [Loc.T("海边的午后", "Afternoon by the Sea"), Loc.T("林夏", "Lin Xia"), null], null)
                };
                Shot("Track change", NoticeLevel.Plain, first, "", given: Song());
            }
            Program.SetField(window, "_item", null);
            window.Close();
            double width = Math.Max(360, shots.Max(shot => shot.Size.Width)) + 2 * pad, height = shots.Sum(shot => shot.Size.Height + labelHeight + pad) + pad;
            var sheet = new DrawingVisual();
            using (var context = sheet.RenderOpen())
            {
                context.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x4A, 0x55, 0x66)), null, new Rect(0, 0, width, height));
                double y = pad;
                foreach (var (label, picture, size) in shots)
                {
                    context.DrawText(new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, Brushes.White, 1), new Point(pad, y));
                    y += labelHeight;
                    context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), 1) { DashStyle = DashStyles.Dash }, new Rect(pad, y, size.Width, size.Height));
                    context.DrawImage(picture, new Rect(pad, y, size.Width, size.Height));
                    y += size.Height + pad;
                }
            }
            var bitmap = new RenderTargetBitmap((int)(width * scale), (int)(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(sheet); bitmap.Freeze();
            Write(bitmap, Path.Combine(output, $"notice-levels-{style.ToString().ToLowerInvariant()}.png"));
            Console.WriteLine($"notice-levels-{style.ToString().ToLowerInvariant()}");
        }
        _settings.Style = CompactStyle.Notch; Refresh();
    }

    // A quota's notice on the island as it shows, next to the island without it: the island is drawn under the notice window, lined
    // up by the island's box in each, as the screen shows them together. Words longer than their room scroll; their start, middle
    // and end are shown. The ring's middle, its box's and the island's are written out, to check that the ring is centred.
    private async Task QuotaNoticeScene()
    {
        const double scale = 3, pad = 14, labelHeight = 22;
        Program.SetProperty(app, "Notices", Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!);
        var type = Type.GetType("BrimDeck.IslandNotice, BrimDeck")!;
        var claude = _settings.Apps[0];
        string body = Loc.T("5 小时 已用 91% · 16:43 重置", "5-hour 91% used · resets 16:43");
        var island = (FrameworkElement)_deck.FindName("Island")!;
        var shots = new List<(string Label, BitmapSource Picture, Size Size)>();
        BitmapSource Compose(BitmapSource under, Rect box, Rect at, Size size, BitmapSource? over)
        {
            var both = new DrawingVisual();
            using (var context = both.RenderOpen())
            {
                context.PushClip(new RectangleGeometry(new Rect(size)));
                context.DrawImage(under, new Rect(at.X - box.X, at.Y - box.Y, under.PixelWidth / scale, under.PixelHeight / scale));
                if (over is not null) context.DrawImage(over, new Rect(size));
                context.Pop();
            }
            var composed = new RenderTargetBitmap((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            composed.Render(both); composed.Freeze();
            return composed;
        }
        async Task Shot(string form, CompactStyle style, double? width)
        {
            _settings.Style = style;
            if (style == CompactStyle.Notch) { _settings.NotchAutoWidth = width is null; if (width is { } w) _settings.NotchWidth = w; }
            else { _settings.CapsuleAutoWidth = width is null; if (width is { } w) _settings.CapsuleWidth = w; }
            Refresh();
            await Settle();
            Equalizer(1.3);
            var under = Capture(scale);
            _stage.UpdateLayout();
            var box = island.TransformToAncestor(_stage).TransformBounds(new Rect(0, 0, island.ActualWidth, island.ActualHeight));
            var window = (Window)Activator.CreateInstance(type, Program.Any, null, [_deck, app], null)!;
            var notice = new Notice
            {
                Origin = NoticeOrigin.Internal, AppKey = NoticeKeys.Internal("usage"), AppName = Loc.T("AI 用量", "AI usage"), Category = NoticeCategory.Warning,
                IconRef = "quota:" + claude.InstanceId.ToString("N") + ":91", Title = claude.Name, Body = body, ReceivedAt = _now, CreatedAt = _now
            };
            var item = new AttentionItem { Lane = "main", Kind = AttentionKind.Notice, Key = notice.Id, Payload = notice, Level = NoticeLevel.Plain, Duration = TimeSpan.FromSeconds(6),
                Style = _settings.NoticeStyles.For(NoticeLevel.Plain) };
            Program.SetField(window, "_item", item);
            Program.Call(window, "Layout", []); Program.Call(window, "Dress", []); Program.Call(window, "BuildContent", []); Program.Call(window, "KeepAt", [typeof(double)], scale);
            (Program.Field(window, "_scrollStop") as Action)?.Invoke();
            var stage = (FrameworkElement)window.Content;
            var size = new Size(window.Width, window.Height);
            var at = (Rect)Program.Field(window, "_island")!;
            shots.Add((form + " · 平时（没有提醒）", Compose(under, box, at, size, null), size));
            var content = (System.Windows.Controls.Canvas)Program.Field(window, "_content")!;
            var line = content.Children.OfType<System.Windows.Controls.Canvas>().SelectMany(view => view.Children.OfType<System.Windows.Controls.TextBlock>()).FirstOrDefault();
            double room = line?.Parent is System.Windows.Controls.Canvas holder ? holder.Width : 0;
            double travel = line is null ? 0 : Math.Max(0, line.DesiredSize.Width - room);
            var frames = travel > 0 ? new[] { (0d, "开头"), (.5, "滚动中"), (1d, "结尾") } : new[] { (0d, "") };
            foreach (var (share, moment) in frames)
            {
                if (line is not null && travel > 0) line.RenderTransform = new TranslateTransform(-travel * share, 0);
                stage.Measure(size); stage.Arrange(new Rect(size)); stage.UpdateLayout();
                var picture = new RenderTargetBitmap((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                picture.Render(stage); picture.Freeze();
                shots.Add((form + " · 配额提醒" + (moment.Length > 0 ? "（" + moment + "）" : ""), Compose(under, box, at, size, picture), size));
            }
            // Whether the ring is centred: its middle against its box's and against the island's, in DIPs.
            if (content.Children.Count > 0 && content.Children[0] is System.Windows.Controls.Grid { Children.Count: > 0 } mark && mark.Children[0] is FrameworkElement ring)
            {
                Rect Bounds(FrameworkElement element) => element.TransformToAncestor(stage).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
                Rect outer = Bounds(mark), inner = Bounds(ring);
                double islandMiddle = at.Y + at.Height / 2;
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"{form}: box {outer.Width:0.##} at ({outer.X + outer.Width / 2:0.##}, {outer.Y + outer.Height / 2:0.##}); ring {inner.Width:0.##} at ({inner.X + inner.Width / 2:0.##}, {inner.Y + inner.Height / 2:0.##}); island middle y {islandMiddle:0.##}"));
            }
            Program.SetField(window, "_item", null);
            window.Close();
        }
        await Shot("刘海", CompactStyle.Notch, null);
        await Shot("胶囊", CompactStyle.Capsule, null);
        await Shot("胶囊加宽到 520", CompactStyle.Capsule, 520);
        double width = shots.Max(shot => shot.Size.Width) + 2 * pad, height = shots.Sum(shot => shot.Size.Height + labelHeight + pad) + pad;
        var sheet = new DrawingVisual();
        using (var context = sheet.RenderOpen())
        {
            context.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x4A, 0x55, 0x66)), null, new Rect(0, 0, width, height));
            double y = pad;
            foreach (var (label, picture, size) in shots)
            {
                context.DrawText(new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Microsoft YaHei UI"), 12, Brushes.White, 1), new Point(pad, y));
                y += labelHeight;
                context.DrawImage(picture, new Rect(pad, y, size.Width, size.Height));
                y += size.Height + pad;
            }
        }
        var bitmap = new RenderTargetBitmap((int)(width * scale), (int)(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(sheet); bitmap.Freeze();
        Write(bitmap, Path.Combine(output, "quota-notice.png"));
        Console.WriteLine("quota-notice");
        _settings.Style = CompactStyle.Notch; _settings.NotchAutoWidth = true; _settings.CapsuleAutoWidth = true; Refresh();
    }

    private DeckSettings BuildSettings()
    {
        var settings = new DeckSettings
        {
            Language = language, Style = CompactStyle.Notch, UsagePage = true, MusicPage = true, Width = 760, Height = 240,
            MusicWidth = MusicReadmeWidth, MusicHeight = MusicReadmeHeight, OpenDelay = 0, CloseDelay = 3_600_000, AnimationDuration = 360, Animations = true,
            // Nor does a window that lies where the island is on this computer turn it into the line.
            Maximized = WindowBehavior.Normal, Borderless = WindowBehavior.Normal, Exclusive = WindowBehavior.Normal, Occupied = WindowBehavior.Normal,
            MusicTrackNotice = false, QuotaAlerts = true, UsageAutoSync = true, MusicText = CompactMusicText.None,
            // The file transfer's count joins the collapsed row only in the image that is about it (DevicesScene).
            NotchTransfer = false, CapsuleTransfer = false,
            // The weather is never fetched here: neither the collapsed part nor the alerts read it in the background.
            NotchWeather = false, CapsuleWeather = false, Weather = new() { Warnings = false, RainAlerts = false },
            // Off by default; the monitor page's image shows them.
            MonitorTemperatures = true,
            Apps =
            [
                new AppEntry { QuotaSource = ProviderId.Claude, UsageSource = ProviderId.Claude },
                new AppEntry { QuotaSource = ProviderId.Codex, UsageSource = ProviderId.Codex },
                new AppEntry { QuotaSource = ProviderId.Cursor, UsageSource = ProviderId.Cursor },
                new AppEntry { QuotaSource = ProviderId.Antigravity, UsageSource = ProviderId.Antigravity },
            ]
        };
        return settings;
    }

    // ---------- Invented data ----------

    // Five models in all, so the model details list fits the panel without a scroll bar.
    private List<ProviderSnapshot> Snapshots()
    {
        DateTimeOffset In(double days, double hours, double minutes) => _now.AddDays(days).AddHours(hours).AddMinutes(minutes).AddSeconds(30);
        ProviderSnapshot Snapshot(ProviderId id, string plan, params Quota[] quotas) => new(id)
        {
            Plan = plan, Quotas = quotas.ToList(), LiveQuota = true, QuotaTime = _now, UsageAvailable = true,
            StatusLabel = Loc.T("已连接", "Connected"), Status = Loc.T("已连接", "Connected")
        };
        var claude = Snapshot(ProviderId.Claude, "max",
            new Quota("5 小时额度", 34, In(0, 2, 13), 300), new Quota("每周额度", 58, In(3, 5, 0), 10080));
        claude.Entries = Entries(1, ["claude-opus-5-5", "claude-sonnet-5"], [.65, .35], 26_400_000, 17.84m);
        var codex = Snapshot(ProviderId.Codex, "plus",
            new Quota("5 小时额度", 22, In(0, 3, 41), 300), new Quota("每周额度", 41, In(4, 2, 0), 10080));
        codex.Entries = Entries(2, ["gpt-5.5-codex"], [1], 11_200_000, 6.37m);
        var cursor = Snapshot(ProviderId.Cursor, "pro",
            new Quota("Cursor 模型", 76, In(12, 6, 0)), new Quota("其他模型", 18, In(12, 6, 0)));
        cursor.Entries = Entries(3, ["auto"], [1], 3_900_000, 2.41m);
        var antigravity = Snapshot(ProviderId.Antigravity, "Google AI Pro",
            new Quota("Gemini · 5 小时", 12, In(0, 4, 5), 300), new Quota("Gemini · 每周", 29, In(5, 1, 0), 10080),
            new Quota("Claude · 5 小时", 47, In(0, 1, 26), 300), new Quota("Claude · 每周", 63, In(5, 1, 0), 10080));
        antigravity.Entries = Entries(4, ["gemini-3-pro"], [1], 5_600_000, 3.12m);
        return [claude, codex, cursor, antigravity];
    }

    // Today's records add up to the given totals; the six days before hold between 3.5 and 6.5 times as much in all.
    private List<TokenEntry> Entries(int seed, string[] models, double[] shares, long todayTokens, decimal todayCost)
    {
        var random = new Random(seed);
        var result = new List<TokenEntry>();
        var today = DateTime.Today;
        double todayHours = Math.Max(.5, (DateTime.Now - today).TotalHours - .1);
        for (int day = 0; day < 7; day++)
        {
            double factor = day == 0 ? 1 : .6 + random.NextDouble() * .5;
            long dayTokens = (long)(todayTokens * factor);
            decimal dayCost = Math.Round(todayCost * (decimal)factor, 2);
            for (int m = 0; m < models.Length; m++)
            {
                const int pieces = 6;
                for (int i = 0; i < pieces; i++)
                {
                    long total = (long)(dayTokens * shares[m] / pieces);
                    long output = total / 40, input = total / 12, cacheWrite = total / 20, cacheRead = total - output - input - cacheWrite;
                    var time = day == 0 ? today.AddHours(todayHours * (i + .5) / pieces) : today.AddDays(-day).AddHours(9 + i * 2 + random.NextDouble());
                    result.Add(new TokenEntry($"{seed}:{day}:{m}:{i}", new DateTimeOffset(time), models[m], input, cacheRead, cacheWrite, 0, output,
                        Math.Round(dayCost * (decimal)shares[m] / pieces, 4)));
                }
            }
        }
        return result;
    }

    private (MediaTrack Playing, MediaTrack Paused) Tracks()
    {
        var utc = DateTimeOffset.UtcNow;
        string lyrics = _english ? EnglishLyrics : ChineseLyrics;
        var playing = new MediaTrack
        {
            Id = "demo:netease", Source = "网易云音乐", Title = Loc.T("晚风邮局", "Evening Post"), Artist = Loc.T("纸灯乐队", "Paper Lanterns"),
            Album = Loc.T("海边来信", "Letters from the Shore"), EmbeddedLyrics = lyrics, State = MediaState.Playing,
            CanToggle = true, CanPrevious = true, CanNext = true, CanSeek = true, CanShuffle = true, CanRepeat = true, Repeat = MediaRepeat.List, CanLike = true, Liked = true,
            Start = TimeSpan.Zero, End = TimeSpan.FromSeconds(232), MaxSeek = TimeSpan.FromSeconds(232),
            ReportedPosition = TimeSpan.FromSeconds(83), PositionAt = utc, Rate = 1
        };
        var paused = new MediaTrack
        {
            Id = "demo:qq", Source = "QQ 音乐", Title = Loc.T("慢车", "Slow Train"), Artist = Loc.T("白日梦", "Daydreamers"),
            State = MediaState.Paused, CanToggle = true, CanPrevious = true, CanNext = true, CanSeek = true,
            Start = TimeSpan.Zero, End = TimeSpan.FromSeconds(201), ReportedPosition = TimeSpan.FromSeconds(40), PositionAt = utc
        };
        return (playing, paused);
    }

    private const string ChineseLyrics = """
        [00:00.00]晚风邮局 - 纸灯乐队
        [00:18.00]黄昏把整条街道慢慢折进口袋
        [00:26.00]路灯一盏一盏亮起，替我数着时间
        [00:34.00]信封里装着整个夏天的海风
        [00:42.00]还有那句一直没说完的话
        [00:52.00]把今天的晚风装进信封寄给你
        [01:00.00]寄到你窗前那棵安静的梧桐树
        [01:08.00]如果它在夜里轻轻敲你的窗
        [01:16.00]那是我隔着很远在说晚安
        [01:24.00]海浪替我盖上蓝色的邮戳
        [01:32.00]星星在信纸上安静地排成一行
        [01:40.00]不必急着拆开，也不必急着回信
        [01:48.00]等潮水退了，再慢慢地读
        [01:58.00]把今天的晚风装进信封寄给你
        [02:06.00]寄到很远很远、地图之外的地方
        [02:14.00]如果你刚好也在想念这片海
        [02:22.00]就把窗边的那盏灯留给我
        """;

    private const string EnglishLyrics = """
        [00:00.00]Evening Post - Paper Lanterns
        [00:18.00]Dusk folds the whole street up slowly
        [00:26.00]The lamps come on and count the hours for me
        [00:34.00]A whole summer of sea air in one envelope
        [00:42.00]And the words I never got to say
        [00:52.00]I'm mailing you tonight's breeze in a letter
        [01:00.00]To the quiet tree outside your window
        [01:08.00]If it taps upon the glass at night
        [01:16.00]That's me saying goodnight from far away
        [01:24.00]Waves stamp a blue postmark
        [01:32.00]Stars line up quietly across the page
        [01:40.00]No need to open it or write back yet
        [01:48.00]Read it slowly when the tide goes out
        [01:58.00]I'm mailing you tonight's breeze in a letter
        [02:06.00]To somewhere far beyond the map
        [02:14.00]If you're missing this sea as well
        [02:22.00]Leave the window light on for me
        """;

    // Wireless devices that do not exist: a mouse, a keyboard getting low, earbuds with their case, a controller charging and a headset.
    private static List<DeviceBattery> InventedDevices() =>
    [
        new("demo:mouse", "MX Master 3S", DeviceKind.Mouse, DeviceSource.Logitech, 82),
        new("demo:keyboard", "ATK Z87 Pro", DeviceKind.Keyboard, DeviceSource.Hid, 23),
        new("bt:A1B2C3D4E5F6", "AirPods Pro", DeviceKind.Earbuds, DeviceSource.Apple, 71)
        {
            Parts = [new PartBattery(BatteryPart.Left, 74, false), new PartBattery(BatteryPart.Right, 71, false), new PartBattery(BatteryPart.Case, 55, false)]
        },
        new("demo:controller", Loc.T("Xbox 无线控制器", "Xbox Wireless Controller"), DeviceKind.Controller, DeviceSource.Gaming, 64) { Charging = true },
        new("demo:headset", "Arctis Nova 7", DeviceKind.Headphones, DeviceSource.SteelSeries, 9)
    ];

    // The clipboard's entries and the file transfer's files. The files are empty files of this run, made with the sizes shown;
    // their icons are the ones this computer shows for their types, as the monitor page's process icons are.
    private void FillShelf(string folder)
    {
        var data = (ShelfData)_shelf.GetType().GetProperty("Data", Program.Any)!.GetValue(_shelf)!;
        string[] colors = ["#9CB9FF", "#98DBB0", "#E5A385", "#B9A8FF"];
        var work = Shelf.AddCategory(data, ShelfSide.Clipboard, Loc.T("工作", "Work"), colors);
        var code = Shelf.AddCategory(data, ShelfSide.Clipboard, Loc.T("代码", "Code"), colors);
        work.Color = colors[1]; code.Color = colors[3];
        ClipEntry Clip(ClipKind kind, string text, double minutes, string source, params Guid[] categories) => new()
        {
            Kind = kind, Text = text, Copied = _now.AddMinutes(-minutes), Source = source, Categories = [.. categories]
        };
        var picture = Clip(ClipKind.Image, "", 9, "mspaint");
        picture.PixelWidth = 1280; picture.PixelHeight = 720;
        Program.Call(_shelf, "WritePicture", [typeof(Guid), typeof(byte[])], picture.Id, Png(Cover(1280, 720)));
        var phrase = Clip(ClipKind.Text, Loc.T("您好，邮件已收到，我会在今天内回复。", "Thanks, I have your message and will reply today."), 2880, "");
        phrase.Manual = true; phrase.Categories.Add(ShelfData.Favorites);
        data.Clips.AddRange(
        [
            Clip(ClipKind.Text, Loc.T("周三上午十点评审 1.4.0 的更新说明", "Review the 1.4.0 release notes on Wednesday at 10"), 1, "notepad", work.Id),
            Clip(ClipKind.Link, "https://github.com/MoFeng2223/BrimDeck/releases", 4, "chrome"),
            Clip(ClipKind.Code, "var total = entries.Sum(entry => entry.Tokens);\nvar average = total / 7;\nreturn average;", 6, "Code", code.Id),
            picture,
            Clip(ClipKind.Color, "#9CB9FF", 15, "Code"),
            Clip(ClipKind.Text, Loc.T("会议室 3，带上打印好的排期表\n需要投影仪", "Room 3, bring the printed schedule\nA projector is needed"), 32, "notepad", work.Id),
            Clip(ClipKind.Code, "git fetch origin && git rebase origin/dev", 47, "WindowsTerminal", code.Id),
            phrase
        ]);

        var send = Shelf.AddCategory(data, ShelfSide.Files, Loc.T("待发送", "To send"), colors);
        var setup = Shelf.AddCategory(data, ShelfSide.Files, Loc.T("安装包", "Installers"), colors);
        send.Color = colors[2]; setup.Color = colors[0];
        var files = Path.Combine(folder, "files");
        Directory.CreateDirectory(files);
        const long KB = 1024, MB = 1024 * 1024;
        (string Name, long Size, Guid? Category)[] invented =
        [
            (Loc.T("发布说明 1.4.0.docx", "Release notes 1.4.0.docx"), 86 * KB, send.Id),
            (Loc.T("界面截图.png", "Screenshot.png"), (long)(1.4 * MB), send.Id),
            ("BrimDeck-1.4.0-Portable-x64.zip", 58 * MB, setup.Id),
            (Loc.T("季度数据.xlsx", "Quarterly figures.xlsx"), 312 * KB, null),
            (Loc.T("演示录屏.mp4", "Demo recording.mp4"), 24 * MB, null),
            (Loc.T("会议纪要.txt", "Meeting notes.txt"), 4 * KB, null)
        ];
        for (int i = 0; i < invented.Length; i++)
        {
            var (name, size, category) = invented[i];
            var path = Path.Combine(files, name);
            using (var stream = File.Create(path)) stream.SetLength(size);
            data.Files.Add(new TransferFile { Path = path, Added = _now.AddMinutes(-3 - i * 11), Categories = category is { } id ? [id] : [] });
        }
    }

    private static byte[] Png(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    // A made-up album cover: an evening sky over the sea.
    private static BitmapSource Cover() => Cover(512, 512);

    // The same drawing at another size, for the picture in the clipboard.
    private static BitmapSource Cover(int width, int height)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(width / 512.0, height / 512.0));
            dc.DrawImage(Square(), new Rect(0, 0, 512, 512));
            dc.Pop();
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual); bitmap.Freeze();
        return bitmap;
    }

    private static BitmapSource Square()
    {
        const int size = 512;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var sky = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromRgb(0x2A, 0x2D, 0x52), 0), new(Color.FromRgb(0x7C, 0x4E, 0x78), .45), new(Color.FromRgb(0xE8, 0x8F, 0x6E), .72), new(Color.FromRgb(0xF4, 0xC0, 0x8A), .78)
            }, new Point(0, 0), new Point(0, 1));
            dc.DrawRectangle(sky, null, new Rect(0, 0, size, size));
            var glow = new RadialGradientBrush(Color.FromArgb(0x90, 0xFF, 0xD9, 0xA8), Color.FromArgb(0, 0xFF, 0xD9, 0xA8)) { RadiusX = .5, RadiusY = .5 };
            dc.DrawEllipse(glow, null, new Point(size * .5, size * .66), 190, 150);
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xFF, 0xE2, 0xB6)), null, new Point(size * .5, size * .66), 70, 70);
            var sea = new LinearGradientBrush(Color.FromRgb(0x3A, 0x3F, 0x6E), Color.FromRgb(0x18, 0x1B, 0x33), 90);
            dc.DrawRectangle(sea, null, new Rect(0, size * .7, size, size * .3));
            var shine = new SolidColorBrush(Color.FromArgb(0xB0, 0xFF, 0xD2, 0xA0));
            double[] widths = [110, 84, 60, 40, 26, 14];
            for (int i = 0; i < widths.Length; i++)
            {
                double y = size * .72 + i * 14;
                dc.DrawRoundedRectangle(shine, null, new Rect(size * .5 - widths[i] / 2, y, widths[i], 4), 2, 2);
            }
            var hill = new StreamGeometry();
            using (var g = hill.Open())
            {
                g.BeginFigure(new Point(0, size * .7), true, true);
                g.BezierTo(new Point(size * .08, size * .6), new Point(size * .2, size * .58), new Point(size * .3, size * .7), true, true);
            }
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(0x24, 0x22, 0x40)), null, hill);
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual); bitmap.Freeze();
        return bitmap;
    }

    // ---------- Scenes ----------

    private async Task Stills()
    {
        const double scale = ReadmeScale;
        _deck.SetExpanded(true, true);
        await Settle(); SetSyncRing(.4);
        await Save("usage", scale);

        // Opening the details and each app added to them dissolve the page into its new content (MainWindow.RenderUsage); without
        // animations it is drawn at once, rather than captured half faded in.
        _settings.Animations = false;
        Program.Call(_deck, "OpenModelDetails", [typeof(ProviderId), typeof(int)], ProviderId.Claude, 7);
        foreach (var id in new[] { ProviderId.Codex, ProviderId.Cursor, ProviderId.Antigravity })
            Program.Call(_deck, "ToggleModelApp", [typeof(ProviderId)], id);
        await Settle();
        await Save("details", scale);
        Program.Call(_deck, "ShowModelDetails", [typeof(bool)], false);
        await Settle();
        _settings.Animations = true;

        SelectPage(DeckPage.Music);
        await Settle();
        await Save("music", scale, 1.3);
        SelectPage(DeckPage.Usage);

        _deck.SetExpanded(false, true);
        await Settle();
        await Save("compact-notch", scale, .7);

        _settings.MusicText = CompactMusicText.Lyrics; Refresh();
        await Settle();
        await Save("compact-notch-lyrics", scale, .9);
        _settings.MusicText = CompactMusicText.None;

        _settings.Style = CompactStyle.Capsule; Refresh();
        await Settle();
        await Save("compact-capsule", scale, 1.1);

        _settings.Style = CompactStyle.Line; Refresh();
        await Settle();
        await Save("compact-line", scale);

        _settings.Style = CompactStyle.Notch; Refresh();
        await ClockStyles();
    }

    // Compact → usage page → music page → system monitor page → clipboard and file transfer → devices → weather → notices → planner →
    // compact, with the configured
    // animations, which run on the clip's own time (AnimationTime) while the frames are captured.
    private async Task Hero()
    {
        // At 1.5 times the panel's size (1500 × 510 pixels), as before 1.4.0: as sharp as larger frames at the README's width. At four
        // times the size the frames took about ten times as long to decode and the animation stuttered on slower computers.
        const double scale = 1.5;
        _frames.Clear(); _clock = 0;
        // App.Exiting from the start: the open panel then ignores presses on this computer's screen (MainWindow.OutsidePress.cs),
        // which closed it in the middle of the recording whenever someone clicked elsewhere; it also keeps the real samplers off.
        Program.SetProperty(app, "Exiting", true);
        // The collapsed row shows the weather (an invented reading; nothing is fetched).
        await ReadmeData();
        bool weather = _settings.NotchWeather;
        _settings.NotchWeather = true;
        // The page sizes of the clip. The music, weather, notices and planner are lower than their pictures, nearer the
        // other pages, so the panel changes its height less from page to page; each still shows its content whole. The sizes the
        // other scenes left are put back afterwards.
        var s = _settings;
        double[] sizes = [s.Width, s.Height, s.MusicWidth, s.MusicHeight, s.MonitorWidth, s.MonitorHeight, s.ClipboardWidth, s.ClipboardHeight,
            s.DevicesWidth, s.DevicesHeight, s.WeatherWidth, s.WeatherHeight, s.NoticesWidth, s.NoticesHeight, s.AgendaWidth, s.AgendaHeight];
        (s.Width, s.Height) = (760, 240);
        (s.MusicWidth, s.MusicHeight) = (640, 280);
        (s.MonitorWidth, s.MonitorHeight) = MonitorSizes.Default;
        (s.ClipboardWidth, s.ClipboardHeight) = ShelfSizes.Default;
        (s.DevicesWidth, s.DevicesHeight) = (760, 240);
        (s.WeatherWidth, s.WeatherHeight) = (760, 280);
        (s.NoticesWidth, s.NoticesHeight) = (760, 300);
        (s.AgendaWidth, s.AgendaHeight) = (760, 280);
        Program.SetProperty(_deck, "ReadingShown", ReadmeReading());
        _deck.SetExpanded(false, true);
        // The weather part joins the row with its own motion; the recording starts once it has settled.
        Refresh(); await Settle(); await Task.Delay(1500); await Settle(); SetSyncRing(.3);
        _time = new AnimationTime(Dispatcher.CurrentDispatcher);

        await Record(1.2, scale);
        _marks["expand"] = _clock;
        _deck.SetExpanded(true);
        await Record(.5, scale);
        await Record(1.6, scale, fps: 4);

        _marks["musicButton"] = Point(_deck.FindName("MusicPageButton"));
        _marks["switch"] = _clock;
        SelectPage(DeckPage.Music);
        await Record(.5, scale);
        _marks["musicPanel"] = Bounds();
        await Record(1.6, scale);

        // As in Monitor(): App.Exiting (set above) keeps the real sampler from starting. The page gets the invented reading as soon
        // as it is built and draws it without easing, as a page that opens on the latest reading does.
        _marks["monitorButton"] = Point(_deck.FindName("MonitorPageButton"));
        _marks["monitorSwitch"] = _clock;
        SelectPage(DeckPage.Monitor);
        Program.Call(Program.Field(_deck, "_monitorView")!, "Update", [typeof(MonitorSnapshot), typeof(bool)], MonitorSample(), false);
        // A new reading every second of the clip, handed over as the sampler would, so the page eases to it and the list reorders.
        double opened = _clock; int fed = 0;
        _onFrame = time =>
        {
            int tick = (int)Math.Floor(time - opened);
            if (tick > fed) { fed = tick; Program.Call(_deck, "MonitorUpdated", [typeof(MonitorSnapshot)], MonitorSample(tick)); }
        };
        await Record(.5, scale);
        _marks["monitorPanel"] = Bounds();
        await Record(1.8, scale);
        _onFrame = null;

        // The clipboard and file transfer, then the devices, where each device has its ring; in the page switch's order.
        _marks["shelfButton"] = Point(_deck.FindName("ShelfPageButton"));
        _marks["shelfSwitch"] = _clock;
        SelectPage(DeckPage.Clipboard);
        await Record(.5, scale);
        _marks["shelfPanel"] = Bounds();
        await Record(1.6, scale, fps: 4);

        _marks["devicesButton"] = Point(_deck.FindName("DevicesPageButton"));
        _marks["devicesSwitch"] = _clock;
        SelectPage(DeckPage.Devices);
        await Record(.5, scale);
        _marks["devicesPanel"] = Bounds();
        await Record(1.6, scale, fps: 4);

        // The weather, the notices with a mail in front, and the planner, with the data of the README's pages (ReadmeData).
        foreach (var (page, name, button) in new[] { (DeckPage.Weather, "weather", "WeatherPageButton"), (DeckPage.Notices, "notices", "NoticesPageButton"), (DeckPage.Agenda, "agenda", "AgendaPageButton") })
        {
            _marks[name + "Button"] = Point(_deck.FindName(button));
            _marks[name + "Switch"] = _clock;
            SelectPage(page);
            if (page == DeckPage.Weather) PresentWeather();
            if (page == DeckPage.Notices) FocusNewest();
            await Record(.5, scale);
            _marks[name + "Panel"] = Bounds();
            await Record(1.6, scale, fps: 4);
            if (page == DeckPage.Agenda && Environment.GetEnvironmentVariable("HERO_DEBUG") == "1") await Save("dbg-hold", scale);
        }

        _marks["collapse"] = _clock;
        _deck.SetExpanded(false);
        await Record(.6, scale);
        await Record(1.0, scale);
        _marks["end"] = _clock;
        _time.Dispose(); _time = null;
        (s.Width, s.Height, s.MusicWidth, s.MusicHeight, s.MonitorWidth, s.MonitorHeight, s.ClipboardWidth, s.ClipboardHeight) =
            (sizes[0], sizes[1], sizes[2], sizes[3], sizes[4], sizes[5], sizes[6], sizes[7]);
        (s.DevicesWidth, s.DevicesHeight, s.WeatherWidth, s.WeatherHeight, s.NoticesWidth, s.NoticesHeight, s.AgendaWidth, s.AgendaHeight) =
            (sizes[8], sizes[9], sizes[10], sizes[11], sizes[12], sizes[13], sizes[14], sizes[15]);
        SelectPage(DeckPage.Usage);
        Program.SetProperty(app, "Exiting", false);
        _settings.NotchWeather = weather;
        Program.SetProperty(_deck, "ReadingShown", null);

        var folder = Path.Combine(output, "hero");
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        Directory.CreateDirectory(folder);
        var list = new List<object>();
        for (int i = 0; i < _frames.Count; i++)
        {
            var name = $"{i:0000}.png";
            Write(_frames[i].Image, Path.Combine(folder, name));
            list.Add(new { file = name, time = Math.Round(_frames[i].Time, 4) });
        }
        _marks["scale"] = scale;
        _marks["stage"] = new { width = _stage.ActualWidth, height = _stage.ActualHeight };
        _marks["usagePanel"] = new { width = _settings.Width, height = _settings.Height };
        File.WriteAllText(Path.Combine(folder, "frames.json"), JsonSerializer.Serialize(new { frames = list, marks = _marks }, new JsonSerializerOptions { WriteIndented = true }));
    }

    // Collapsed notches showing the clock at a fixed invented date and time (2026-09-27 15:25): three styles in different
    // preset colors beside the quota rings, and one shown alone, centred. compose.py arranges them in a labelled grid as
    // compact-clock.png.
    private async Task ClockStyles()
    {
        const double scale = ReadmeScale;
        var face = Type.GetType("BrimDeck.ClockFace, BrimDeck")!;
        var time = new DateTime(2026, 9, 27, 15, 25, 0);
        (ClockStyle Style, ClockColor Color, bool Alone)[] samples =
        [
            (ClockStyle.Minimal, ClockColor.White, false), (ClockStyle.Segment, ClockColor.Lime, false),
            (ClockStyle.Serif, ClockColor.Amber, false), (ClockStyle.Neon, ClockColor.Pink, true)
        ];
        _deck.SetExpanded(false, true);
        _settings.Style = CompactStyle.Notch; _settings.NotchClock = true; _settings.NotchMusic = false;
        var list = new List<object>();
        for (int i = 0; i < samples.Length; i++)
        {
            var (style, color, alone) = samples[i];
            // Alone means no quota rings and no music, so the clock is centred.
            _settings.ClockStyle = style; _settings.ClockColor = color; _settings.NotchSummary = !alone; Refresh();
            await Settle();
            if (Program.Field(_deck, "_compactClock") is { } clock) Program.SetProperty(clock, "Time", time);
            await Settle();
            var name = $"clock-{i}";
            Write(Capture(scale), Path.Combine(output, name + ".png"));
            string title = alone ? Loc.T("单独显示", "Shown alone") : (string)face.GetMethod("Title")!.Invoke(null, [style])!;
            list.Add(new { file = name + ".png", style = style.ToString(), alone, title });
        }
        File.WriteAllText(Path.Combine(output, "clocks.json"), JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("compact-clock");
        _settings.NotchClock = false; _settings.NotchMusic = true; _settings.NotchSummary = true;
        _settings.ClockStyle = default; _settings.ClockColor = ClockColor.White; Refresh();
        await Settle();
    }

    // The clock's options on the collapsed page with the date on, in both settings themes: the date's choices and the style cards
    // that show it.
    private async Task ClockSettingsScene()
    {
        _settings.ClockSeconds = true; _settings.ClockDate = true; _settings.ClockColor = ClockColor.White; _settings.Clock24Hour = true; _settings.NotchClock = true;
        foreach (var (position, weekday) in new[] { (ClockDatePosition.Below, ClockWeekday.After), (ClockDatePosition.Right, ClockWeekday.Hidden), (ClockDatePosition.Above, ClockWeekday.Before) })
        {
            _settings.ClockDatePosition = position; _settings.ClockWeekday = weekday;
            foreach (var format in new[] { ClockDateFormat.MonthDaySlash, ClockDateFormat.YearWords })
            {
                _settings.ClockDateFormat = format;
                foreach (var theme in new[] { SettingsTheme.Light, SettingsTheme.Dark })
                    await SettingsPage($"clock-settings-{position}-{format}-{theme}".ToLowerInvariant(), 1, 2400, prepare: window => ((HashSet<CompactPart>)Program.Field(window, "_openParts")!).Add(CompactPart.Clock), theme: theme);
            }
        }
        _settings.ClockDate = false; _settings.NotchClock = false; _settings.ClockSeconds = false; _settings.ClockStyle = default;
    }

    // The collapsed clock at 2026-11-22 14:32:08 (a Sunday) with the date: every style in each place, the formats and weekday
    // places in three styles, the 12-hour clock, a gradient and a larger collapsed row. Each is drawn on its own on the notch's
    // black, at 3× (clock-date-<case>.png) and at the size it has on a 150 % screen (clock-date-<case>-real.png); clock-dates.json
    // lists the cases. The clock's settings with the date on follow.
    private async Task ClockDatesScene()
    {
        var time = new DateTime(2026, 11, 22, 14, 32, 8);
        var faceType = Type.GetType("BrimDeck.ClockFace, BrimDeck")!;
        var dateType = Type.GetType("BrimDeck.ClockDate, BrimDeck")!;
        var list = new List<object>();
        _settings.ClockSeconds = true; _settings.ClockDate = true; _settings.ClockColor = ClockColor.White; _settings.Clock24Hour = true;
        void Render(FrameworkElement element, double scale, string path)
        {
            element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); element.Arrange(new Rect(element.DesiredSize)); element.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth * scale), (int)Math.Ceiling(element.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(element); bitmap.Freeze();
            Write(bitmap, path);
        }
        async Task Shot(string name, double rowScale = 1)
        {
            object? date = _settings.ClockDate ? Activator.CreateInstance(dateType, _settings.ClockDatePosition, _settings.ClockDateFormat, _settings.ClockWeekday) : null;
            var colors = (Color[])faceType.GetMethod("Palette")!.Invoke(null, [_settings, null, null])!;
            var face = (FrameworkElement)Activator.CreateInstance(faceType, BindingFlags.Instance | BindingFlags.Public, null,
                [_settings.ClockStyle, _settings.Clock24Hour, _settings.ClockSeconds, colors, time, rowScale, null, date], null)!;
            var card = new System.Windows.Controls.Border { Background = Brushes.Black, CornerRadius = new CornerRadius(8 * rowScale), Padding = new Thickness(12 * rowScale, 5 * rowScale, 12 * rowScale, 5 * rowScale), Child = face };
            await Settle();
            Render(card, 3, Path.Combine(output, $"clock-date-{name}.png"));
            Render(card, 1.5, Path.Combine(output, $"clock-date-{name}-real.png"));
            list.Add(new { name, style = _settings.ClockStyle.ToString(), position = _settings.ClockDatePosition.ToString(), format = _settings.ClockDateFormat.ToString(),
                weekday = _settings.ClockWeekday.ToString(), h24 = _settings.Clock24Hour, date = _settings.ClockDate });
        }
        foreach (var style in Enum.GetValues<ClockStyle>())
        {
            _settings.ClockStyle = style;
            _settings.ClockDate = false; await Shot($"{style}-off".ToLowerInvariant()); _settings.ClockDate = true;
            foreach (var position in Enum.GetValues<ClockDatePosition>())
            {
                _settings.ClockDatePosition = position;
                await Shot($"{style}-{position}".ToLowerInvariant());
            }
        }
        foreach (var style in new[] { ClockStyle.Minimal, ClockStyle.Pixel, ClockStyle.Serif })
            foreach (var format in Enum.GetValues<ClockDateFormat>())
                foreach (var position in new[] { ClockDatePosition.Right, ClockDatePosition.Below })
                {
                    _settings.ClockStyle = style; _settings.ClockDateFormat = format; _settings.ClockDatePosition = position;
                    _settings.ClockWeekday = format == ClockDateFormat.YearWords ? ClockWeekday.Before : format == ClockDateFormat.YearDash ? ClockWeekday.Hidden : ClockWeekday.After;
                    await Shot($"format-{style}-{format}-{position}".ToLowerInvariant());
                }
        _settings.ClockDateFormat = ClockDateFormat.MonthDaySlash; _settings.ClockWeekday = ClockWeekday.After;
        _settings.Clock24Hour = false; _settings.ClockSeconds = false;
        foreach (var style in new[] { ClockStyle.Minimal, ClockStyle.Neon, ClockStyle.Segment, ClockStyle.Digits })
            foreach (var position in new[] { ClockDatePosition.Left, ClockDatePosition.Above })
            {
                _settings.ClockStyle = style; _settings.ClockDatePosition = position;
                await Shot($"h12-{style}-{position}".ToLowerInvariant());
            }
        _settings.Clock24Hour = true; _settings.ClockSeconds = true; _settings.ClockColor = ClockColor.Gradient;
        foreach (var style in new[] { ClockStyle.Dots, ClockStyle.Pixel, ClockStyle.Segment, ClockStyle.Rounded })
        {
            _settings.ClockStyle = style; _settings.ClockDatePosition = ClockDatePosition.Right;
            await Shot($"gradient-{style}".ToLowerInvariant());
        }
        _settings.ClockColor = ClockColor.White;
        foreach (var style in new[] { ClockStyle.Minimal, ClockStyle.Pixel, ClockStyle.Dots })
            foreach (var position in new[] { ClockDatePosition.Right, ClockDatePosition.Below })
            {
                _settings.ClockStyle = style; _settings.ClockDatePosition = position;
                await Shot($"large-{style}-{position}".ToLowerInvariant(), 1.5);
            }
        File.WriteAllText(Path.Combine(output, "clock-dates.json"), JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("clock-dates");
        _settings.ClockStyle = ClockStyle.Minimal; _settings.ClockDatePosition = ClockDatePosition.Below; _settings.NotchClock = true;
        await SettingsPage("clock-date-settings", 1, 2400, prepare: window => ((HashSet<CompactPart>)Program.Field(window, "_openParts")!).Add(CompactPart.Clock));
        _settings.ClockDate = false; _settings.NotchClock = false; _settings.ClockSeconds = false; _settings.ClockStyle = default;
    }

    // The usage page in built-in panel themes that look clearly different, and in an invented custom theme. compose.py
    // arranges them in a labelled grid as themes.png. The theme folder is never read: PanelTheme is marked as loaded and its
    // custom themes are the one below, written to a folder of this run.
    private const string CustomTheme = """
        {
          "id": "warm-paper",
          "name": "暖纸",
          "nameEn": "Warm paper",
          "base": "light",
          "colors": { "surface": "#F3EBDC", "accent": "#B4532A", "clock": "#8A4B2A" }
        }
        """;

    private async Task Themes()
    {
        const double scale = ReadmeScale;
        var folder = Path.Combine(Path.GetTempPath(), "BrimDeck.ReadmeThemes." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "warm-paper.json"), CustomTheme);
        string[] ids = [PanelThemes.Dark, PanelThemes.Light, PanelThemes.IslandHoliday2, PanelThemes.PixelBlocks, PanelThemes.Demo, "warm-paper"];
        // 海岛假日 2 has a day and a night look by the local time; the image shows the day one whenever it is made: the day is
        // set to begin an hour before now and to last twelve hours.
        var dawn = TimeSpan.FromHours((DateTime.Now.Hour + 23) % 24);
        _settings.ThemeDaylight = PanelThemes.FormatDaylight(dawn, TimeSpan.FromHours((dawn.Hours + 12) % 24));
        var theme = Type.GetType("BrimDeck.PanelTheme, BrimDeck")!;
        theme.GetProperty("Loaded", Program.Any)!.SetValue(null, true);
        theme.GetProperty("UserThemes", Program.Any)!.SetValue(null, PanelThemes.LoadFolder(folder));
        var use = theme.GetMethod("Use", Program.Any)!;
        _settings.Width = 620; _settings.Height = 200;
        // A change of theme dissolves from the old look into the new one (MainWindow.ThemeFade); without animations it is drawn at once.
        _settings.Animations = false;
        SelectPage(DeckPage.Usage);
        _deck.SetExpanded(true, true);
        var list = new List<object>();
        for (int i = 0; i < ids.Length; i++)
        {
            _settings.PanelTheme = ids[i];
            use.Invoke(null, [_settings, false, false]); Refresh();
            await Settle(); SetSyncRing(.4);
            var name = $"theme-{i}";
            await Save(name, scale);
            string title = PanelThemes.BuiltIn(ids[i])?.DisplayName ?? Loc.T("自定义主题示例：暖纸", "Custom theme example: Warm paper");
            list.Add(new { file = name + ".png", title });
        }
        File.WriteAllText(Path.Combine(output, "themes.json"), JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true }));
        Directory.Delete(folder, true);
        _settings.PanelTheme = PanelThemes.Dark; _settings.ThemeDaylight = "";
        use.Invoke(null, [_settings, false, false]);
        _settings.Width = 760; _settings.Height = 240; _settings.Animations = true;
        _deck.SetExpanded(false, true); Refresh();
        await Settle();
    }

    // The system monitor page and the readings in the notch, from one invented reading. App.Exiting keeps PresentMonitor from
    // starting the real sampler; the reading is handed to the panel as the sampler would.
    private async Task Monitor()
    {
        const double scale = ReadmeScale;
        Program.SetProperty(app, "Exiting", true);
        // The page eases new readings in; without animations the first reading is drawn as it is.
        _settings.Animations = false;
        var snapshot = MonitorSample();
        void Feed() => Program.Call(_deck, "MonitorUpdated", [typeof(MonitorSnapshot)], snapshot);

        // The usage page's size, so the two images show at the same scale in the README.
        _settings.MonitorWidth = 760; _settings.MonitorHeight = 240;
        SelectPage(DeckPage.Monitor);
        _deck.SetExpanded(true, true);
        await Settle(); Feed();
        await Save("monitor", scale);
        SelectPage(DeckPage.Usage);

        _settings.NotchMonitor = true; _settings.NotchMusic = false;
        _deck.SetExpanded(false, true); Refresh();
        await Settle(); Feed();
        await Save("compact-monitor", scale);
        // For checking: the temperatures with their unit ("62°C"), the CPU's below its share, the GPU's beside it; the drive's box and
        // its share beside them.
        var readings = _settings.CompactReadings;
        _settings.CompactReadings = [new CompactReading { Item = CompactMonitorItems.Cpu, Figures = [CompactFigures.Usage, CompactFigures.Temperature] },
            new CompactReading { Item = CompactMonitorItems.Gpu, Figures = [CompactFigures.Usage, CompactFigures.Temperature], FiguresInLine = true },
            new CompactReading { Item = CompactMonitorItems.Storage, Figures = [CompactFigures.Usage] }];
        Refresh(); await Settle(); Feed(); await Settle(); await Task.Delay(400); Feed(); await Settle();
        await Save("compact-monitor-heat", scale);
        _settings.CompactReadings = readings;
        _settings.NotchMonitor = false; _settings.NotchMusic = true; Refresh();
        Program.SetProperty(app, "Exiting", false);
        _settings.Animations = true;
        await Settle();
    }

    // For checking the process list's GPU (only when asked for, "process-gpu"): rows sorted by GPU, detailed and compact, on a
    // wide and a narrow page; the CPU sort, which has no GPU column; the figures before they are read ("—"); a machine that cannot
    // read them (two pills, the GPU sort shown as CPU); an app's card with the GPU, before it is read, and without it.
    private async Task ProcessGpuScene()
    {
        const double scale = 1.5;
        Program.SetProperty(app, "Exiting", true);
        _settings.Animations = false;
        var sample = MonitorSample();
        var plain = sample.Processes.OrDefault!;
        // By pid, as MonitorSample names the apps: Chrome, the desktop window manager, Cursor, Code, Edge, NetEase, Explorer, PowerShell.
        var gpu = new Dictionary<int, double> { [6388] = 23.4, [1876] = 12, [9012] = 8.1, [4120] = 4.6, [2210] = 1.2, [5320] = 0.8, [7740] = 0.3, [3304] = 0 };
        ProcessSample With(ProcessSample entry, bool read) => entry with
        {
            GpuPercent = read ? gpu.GetValueOrDefault(entry.Pid) : null,
            Members = [.. entry.Members.Select((member, i) => member with { GpuPercent = read ? Math.Round(gpu.GetValueOrDefault(entry.Pid) / (i + 1.6), 1) : null })]
        };
        ProcessList Of(bool read, bool readable) => new(
            [.. plain.Top.Select(entry => With(entry, read))], [.. plain.ByMemory.Select(entry => With(entry, read))],
            [.. plain.Top.Select(entry => With(entry, read)).OrderByDescending(entry => entry.GpuPercent ?? 0).ThenByDescending(entry => entry.CpuPercent)]) { GpuReadable = readable };
        var monitorKey = _deck.GetType().GetField("_monitorKey", Program.Any)!;
        async Task Shot(string name, ProcessSort sort, ProcessList list, double width, double height, bool card = false)
        {
            _settings.MonitorSort = sort;
            _settings.MonitorWidth = width; _settings.MonitorHeight = height;
            // Built again for each picture, so the sort and the rows are the page's own from the start.
            monitorKey.SetValue(_deck, "");
            SelectPage(DeckPage.Usage); SelectPage(DeckPage.Monitor);
            _deck.SetExpanded(true, true);
            var snapshot = sample with { Processes = list };
            await Settle(); Program.Call(_deck, "MonitorUpdated", [typeof(MonitorSnapshot)], snapshot); await Settle();
            if (card)
            {
                var page = Program.Field(_deck, "_monitorView")!;
                var first = list.Ranked(list.Shown(sort))[0];
                Program.Call(page, "Open", [typeof(ProcessSample), typeof(Rect)], first, new Rect(0, 40, 300, 24));
                await Settle();
            }
            await Save("process-gpu-" + name, scale);
        }
        // The side list from its narrowest (a page of 520 gives it 220) to wide: every column where the name keeps room, else the
        // sorted figure alone.
        foreach (double width in new[] { 520.0, 560, 600, 640, 760 })
            await Shot($"gpu-{width:0}", ProcessSort.Gpu, Of(true, true), width, 260);
        await Shot("cpu-760", ProcessSort.Cpu, Of(true, true), 760, 260);
        await Shot("cpu-520", ProcessSort.Cpu, Of(true, true), 520, 260);
        await Shot("waiting", ProcessSort.Gpu, Of(false, true), 760, 260);
        await Shot("unreadable", ProcessSort.Gpu, Of(false, false), 760, 260);
        await Shot("card", ProcessSort.Gpu, Of(true, true), 760, 300, card: true);
        await Shot("card-waiting", ProcessSort.Cpu, Of(false, true), 760, 300, card: true);
        await Shot("card-unreadable", ProcessSort.Cpu, Of(false, false), 760, 300, card: true);
        _settings.MonitorSort = ProcessSort.Cpu;
        SelectPage(DeckPage.Usage);
        Program.SetProperty(app, "Exiting", false);
        _settings.Animations = true;
        await Settle();
    }

    // The expanded page as a grid of four columns: CPU and memory half a row each, a GPU a whole row, an upload two rows high, two drives a quarter each;
    // at 820 and at 480 the arrangement is the same, the tiles scaled with the page.
    private async Task MonitorGrid()
    {
        const double scale = 1.5;
        Program.SetProperty(app, "Exiting", true);
        _settings.Animations = false;
        var snapshot = MonitorSample();
        // With the day's traffic, which the README's sample leaves out: a network tile shows it where its width has room after the curve.
        snapshot = snapshot with { Network = snapshot.Network.OrDefault! with { DownTotalBytes = 14.0e9, UpTotalBytes = 4.54e9 } };
        void Feed() => Program.Call(_deck, "MonitorUpdated", [typeof(MonitorSnapshot)], snapshot);
        _settings.ExpandedGridTiles = [new(ExpandedItem.Cpu, null, 0, 0, 2, 1), new(ExpandedItem.Power, null, 2, 0, 2, 1), new(ExpandedItem.Gpu, null, 0, 1, 4, 1),
            new(ExpandedItem.Upload, null, 0, 2, 2, 1), new(ExpandedItem.Download, null, 2, 2, 2, 1), new(ExpandedItem.Memory, null, 0, 3, 2, 2), new(ExpandedItem.Storage, "C:", 2, 3, 1, 1), new(ExpandedItem.Storage, "D:", 3, 3, 1, 1)];
        foreach (var (width, height) in new[] { (820.0, 330.0), (480.0, 200.0) })
        {
            _settings.MonitorWidth = width; _settings.MonitorHeight = height;
            SelectPage(DeckPage.Usage); SelectPage(DeckPage.Monitor);
            _deck.SetExpanded(true, true);
            await Settle(); Feed(); await Settle(); Feed();
            await Save($"monitor-grid-{width:0}", scale);
        }
        // The default grid (never edited) at the usual size and at the smallest.
        _settings.ExpandedGridTiles = null;
        foreach (var (width, height) in new[] { (620.0, 220.0), (440.0, 140.0) })
        {
            _settings.MonitorWidth = width; _settings.MonitorHeight = height;
            SelectPage(DeckPage.Usage); SelectPage(DeckPage.Monitor);
            _deck.SetExpanded(true, true);
            await Settle(); Feed(); await Settle(); Feed();
            await Save($"monitor-grid-default-{width:0}", scale);
        }
        // The default grid with the GPU chosen as the large gauge: the CPU one column wide and two rows high shows its cores.
        _settings.MonitorMain = MonitorMain.Gpu;
        _settings.MonitorWidth = 760; _settings.MonitorHeight = 340;
        SelectPage(DeckPage.Usage); SelectPage(DeckPage.Monitor);
        _deck.SetExpanded(true, true);
        await Settle(); Feed(); await Settle(); Feed();
        await Save("monitor-grid-default-gpu-760", scale);
        _settings.MonitorMain = MonitorMain.Cpu;
        // Fixed rows: a CPU two rows high is twice a line of readings however tall the page, and the rows sit in its middle;
        // download and upload a quarter of the page wide keep their curves. The default grid at the spacious size likewise.
        _settings.ExpandedGridTiles = [new(ExpandedItem.Cpu, null, 0, 0, 2, 2), new(ExpandedItem.Gpu, null, 2, 0, 1, 1), new(ExpandedItem.Processes, null, 3, 0, 1, 4),
            new(ExpandedItem.Memory, null, 0, 2, 2, 1), new(ExpandedItem.Download, null, 2, 2, 1, 1), new(ExpandedItem.Upload, null, 0, 3, 1, 1),
            new(ExpandedItem.Storage, "C:", 1, 3, 1, 1), new(ExpandedItem.Storage, "D:", 2, 3, 1, 1), new(ExpandedItem.Frames, null, 0, 4, 4, 1), new(ExpandedItem.Power, null, 0, 5, 4, 1)];
        foreach (var (width, height) in new[] { (700.0, 380.0), (440.0, 300.0) })
        {
            _settings.MonitorWidth = width; _settings.MonitorHeight = height;
            SelectPage(DeckPage.Usage); SelectPage(DeckPage.Monitor);
            _deck.SetExpanded(true, true);
            await Settle(); Feed(); await Settle(); Feed();
            await Save($"monitor-grid-rows-{width:0}", scale);
        }
        _settings.ExpandedGridTiles = null;
        _settings.MonitorWidth = 860; _settings.MonitorHeight = 320;
        SelectPage(DeckPage.Usage); SelectPage(DeckPage.Monitor);
        _deck.SetExpanded(true, true);
        await Settle(); Feed(); await Settle(); Feed();
        await Save("monitor-grid-default-860", scale);
        SelectPage(DeckPage.Usage);
        Program.SetProperty(app, "Exiting", false);
        _settings.Animations = true;
        await Settle();
    }

    // As Monitor(), once with memory and the drives showing what is in use and once what is free: the page with room for the drives,
    // the page so low that memory and the network share a line, and the notch with every reading.
    private async Task MonitorFree()
    {
        const double scale = 1.5;
        Program.SetProperty(app, "Exiting", true);
        _settings.Animations = false;
        var snapshot = MonitorSample();
        void Feed() => Program.Call(_deck, "MonitorUpdated", [typeof(MonitorSnapshot)], snapshot);
        var readings = _settings.CompactReadings;
        _settings.CompactReadings = CompactMonitor.Readings(CompactMonitorMode.Custom, CompactMonitorItems.Memory | CompactMonitorItems.Storage);
        _settings.CompactReadings.Single(r => r.Item == CompactMonitorItems.Storage).Sources = ["C:", "D:"];
        foreach (bool free in new[] { false, true })
        {
            string name = free ? "free" : "used";
            _settings.MonitorShowFree = free;
            foreach (var (width, height) in new[] { (760.0, 330.0), (560.0, 170.0) })
            {
                _settings.MonitorWidth = width; _settings.MonitorHeight = height;
                SelectPage(DeckPage.Usage); SelectPage(DeckPage.Monitor);
                _deck.SetExpanded(true, true);
                await Settle(); Feed();
                await Save($"monitor-{name}-{height:0}", scale);
            }
            SelectPage(DeckPage.Usage);
            _settings.NotchMonitor = true; _settings.NotchMusic = false;
            _deck.SetExpanded(false, true); Refresh();
            // The drives join the row once their first figures have come (StripAdmission): fed, built again, fed.
            await Settle(); Feed(); Refresh();
            await Settle(); Feed();
            await Save($"compact-monitor-{name}", scale);
            _settings.NotchMonitor = false; _settings.NotchMusic = true; Refresh();
        }
        _settings.MonitorShowFree = false;
        _settings.CompactReadings = readings;
        Program.SetProperty(app, "Exiting", false);
        _settings.Animations = true;
        await Settle();
    }

    // The devices page, and the notch with the devices' rings and the file transfer's count. App.Exiting keeps the panel's demand
    // from reaching the devices object.
    private async Task DevicesScene()
    {
        const double scale = ReadmeScale;
        Program.SetProperty(app, "Exiting", true);
        // The page switch slides its highlight to the new page; without animations it is drawn there at once.
        _settings.Animations = false;
        // The usage page's size, so the images show at the same scale in the README.
        _settings.DevicesWidth = 760; _settings.DevicesHeight = 240;
        SelectPage(DeckPage.Devices);
        _deck.SetExpanded(true, true);
        await Settle();
        await Save("devices", scale);
        SelectPage(DeckPage.Usage);

        // The equalizer at the end of the row, after the file count and the devices.
        var order = _settings.NotchOrder;
        _settings.NotchOrder = [.. order.Where(part => part != CompactPart.Equalizer), CompactPart.Equalizer];
        _settings.NotchDevices = true; _settings.NotchTransfer = true; _settings.NotchMusic = false;
        _deck.SetExpanded(false, true); Refresh();
        await Settle();
        await Save("compact-devices", scale);
        _settings.NotchOrder = order;
        _settings.NotchDevices = false; _settings.NotchTransfer = false; _settings.NotchMusic = true; Refresh();
        Program.SetProperty(app, "Exiting", false);
        _settings.Animations = true;
        await Settle();
    }

    private object _devices = null!;
    private DeviceRoster _roster = null!;
    // What the panels show (DeviceBatteries.Showing), told to the open page and the collapsed row.
    private void ShowDevices(IReadOnlyList<DeviceBattery> showing)
    {
        Program.SetProperty(_devices, "Showing", showing);
        Program.Call(_deck, "DevicesChanged", []);
    }

    // The mouse and the controller read again, the others still the last time's; then one device alone and a list, all the last
    // time's; then the collapsed row with the earlier ones among the read.
    private async Task DevicesEarlier()
    {
        const double scale = 1.5;
        Program.SetProperty(app, "Exiting", true);
        _settings.Animations = false;
        var all = _roster.All;
        var some = DeviceRoster.WithEarlier([.. all.Where(device => device.Key is "demo:mouse" or "demo:controller")], all);
        _settings.DevicesWidth = 760; _settings.DevicesHeight = 240;
        SelectPage(DeckPage.Devices);
        _deck.SetExpanded(true, true);
        ShowDevices(some);
        await Settle();
        await Save("devices-earlier-tiles", scale);
        ShowDevices(DeviceRoster.WithEarlier([], [all[0]]));
        await Settle();
        await Save("devices-earlier-single", scale);
        foreach (var (width, height) in new[] { (440, 150), (380, 140) })
        {
            _settings.DevicesWidth = width; _settings.DevicesHeight = height;
            SelectPage(DeckPage.Usage); SelectPage(DeckPage.Devices);
            ShowDevices(some);
            await Settle();
            await Save($"devices-earlier-{width}x{height}", scale);
        }
        SelectPage(DeckPage.Usage);
        _deck.SetExpanded(false, true);
        // The collapsed row's devices drawn by themselves on the notch's black, with and without figures.
        foreach (bool figures in new[] { true, false })
        {
            _settings.DeviceFigures = figures;
            var devices = Program.Call(_deck, "CurrentStripDevices", [])!;
            var strip = (FrameworkElement)Activator.CreateInstance(Type.GetType("BrimDeck.DeviceStrip, BrimDeck")!, Program.Any, null, [devices, 1.0], null)!;
            strip.Width = (double)Program.GetProperty(strip, "PreferredWidth")!;
            var row = new System.Windows.Controls.Border { Background = Brushes.Black, Padding = new Thickness(14, 4, 14, 4), Child = strip };
            row.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            row.Arrange(new Rect(row.DesiredSize));
            var picture = new RenderTargetBitmap((int)Math.Ceiling(row.ActualWidth * 4), (int)Math.Ceiling(row.ActualHeight * 4), 96 * 4, 96 * 4, PixelFormats.Pbgra32);
            picture.Render(row);
            Write(picture, Path.Combine(output, $"compact-devices-earlier-{(figures ? "figures" : "rings")}.png"));
        }
        _settings.DeviceFigures = true;
        ShowDevices(all);
        Program.SetProperty(app, "Exiting", false);
        _settings.Animations = true;
        await Settle();
    }

    // Readings three hours ago and a minute ago for every device but the last, which is left with none and so shows that readings
    // are collected; the first loses only 1 % in that time, so its estimate runs to days.
    private async Task DevicesEstimates()
    {
        const double scale = 1.5;
        Program.SetProperty(app, "Exiting", true);
        _settings.Animations = false;
        _settings.DeviceBatteryEstimates = true;
        var pace = (DeviceBatteryPace)Program.GetProperty(app, "DevicePace")!;
        var all = _roster.All;
        var now = DateTimeOffset.UtcNow;
        var before = all.Take(all.Count - 1).Select((device, i) => device.Percent is not { } percent ? device
            : device with { Percent = device.Charging ? Math.Max(0, percent - 30) : Math.Min(100, percent + (i == 0 ? 1 : 10)) }).ToList();
        pace.Observe(before, now.AddHours(-3));
        pace.Observe(all, now.AddMinutes(-1));
        _settings.DevicesWidth = 760; _settings.DevicesHeight = 240;
        SelectPage(DeckPage.Devices);
        _deck.SetExpanded(true, true);
        ShowDevices(all);
        await Settle();
        await Save("devices-estimates-tiles", scale);
        foreach (var (width, height) in new[] { (440, 150), (380, 140) })
        {
            _settings.DevicesWidth = width; _settings.DevicesHeight = height;
            SelectPage(DeckPage.Usage); SelectPage(DeckPage.Devices);
            ShowDevices(all);
            await Settle();
            await Save($"devices-estimates-{width}x{height}", scale);
        }
        SelectPage(DeckPage.Usage);
        _deck.SetExpanded(false, true);
        await SettingsPage("devices-estimates-settings", 12, 1000, tips: true);
        pace.Clear();
        _settings.DeviceBatteryEstimates = false;
        Program.SetProperty(app, "Exiting", false);
        _settings.Animations = true;
        await Settle();
    }

    // The clipboard and file transfer page, at the usage page's size.
    private async Task ShelfScene()
    {
        const double scale = ReadmeScale;
        _settings.ClipboardWidth = 760; _settings.ClipboardHeight = 240;
        // As in DevicesScene: the page switch's highlight is drawn on the new page at once.
        _settings.Animations = false;
        SelectPage(DeckPage.Clipboard);
        _deck.SetExpanded(true, true);
        await Settle();
        await Save("clipboard", scale);
        SelectPage(DeckPage.Usage);
        _deck.SetExpanded(false, true);
        _settings.Animations = true;
        await Settle();
    }

    // A 14-core processor (6 performance cores with two threads each, 8 efficiency cores), 32 GB of memory and a graphics card,
    // read once a second: tick counts the seconds, and tick 0 is the reading of the still image. Every figure moves around its
    // value at tick 0 from one second to the next, and the minute of history is the same figures for the 59 seconds before, so
    // the lines scroll on as the readings come in.
    private static MonitorSnapshot MonitorSample(int tick = 0)
    {
        // A slow wander between -2 and 2 and a jump between -1 and 1 that changes every second; both are 0 at tick 0.
        static double Drift(double t, int k)
        {
            static double Wave(double t, int k) => Math.Sin(t * (.4 + k % 7 * .09) + k * 1.7) * .6 + Math.Sin(t * (1.1 + k % 5 * .13) + k * .9) * .4;
            return Wave(t, k) - Wave(0, k);
        }
        static double Jump(int t, int k) => t == 0 ? 0 : new Random(t * 7919 + k * 104729).NextDouble() * 2 - 1;
        double[] performance = [.62, .48, .71, .35, .54, .27, .44, .19, .58, .31, .23, .12];
        double[] efficiency = [.22, .09, .15, .31, .06, .12, .18, .04];
        int count = performance.Length + efficiency.Length;
        double Core(int i, int t) => Math.Clamp((i < performance.Length ? performance[i] : efficiency[i - performance.Length]) + .05 * Drift(t, i) + .1 * Jump(t, i) + .06 * Drift(t, 98) + .1 * Jump(t, 99), .02, 1);
        double Cpu(int t) => Enumerable.Range(0, count).Average(i => Core(i, t));
        double Gpu(int t) => Math.Clamp(.36 + .05 * Drift(t, 40) + .08 * Jump(t, 40), .02, 1);
        double Down(int t) => Math.Max(60_000, 3_400_000 * (1 + .2 * Drift(t, 50) + .35 * Jump(t, 50)));
        double Up(int t) => Math.Max(20_000, 420_000 * (1 + .2 * Drift(t, 51) + .35 * Jump(t, 51)));

        var cores = new List<CoreSample>();
        for (int i = 0; i < count; i++)
        {
            bool fast = i < performance.Length;
            double usage = Core(i, tick);
            cores.Add(new CoreSample(i, fast ? 0 : 1, fast ? CoreTier.Performance : CoreTier.Efficiency, fast ? i + 1 : i - performance.Length + 1, usage,
                fast ? 3600 + usage * 1700 : 2800 + usage * 1500, fast ? 5400 : 4200));
        }
        var cpu = new CpuSample(cores, 4300) { Temperature = Math.Round(62 + 1.5 * Drift(tick, 70)) };
        const ulong GB = 1UL << 30, MB = 1UL << 20;
        var memory = new MemorySample(32 * GB, (ulong)((18.4 + .1 * Jump(tick, 60)) * GB), (ulong)(24.6 * GB), (ulong)(37.8 * GB), (ulong)(8.9 * GB));
        var network = new NetworkSample(Down(tick), Up(tick));
        double gpuUsage = Gpu(tick);
        var gpu = new GpuSample(gpuUsage, (ulong)(5.2 * GB))
        {
            Name = "NVIDIA GeForce RTX 4070", DedicatedTotal = 12 * GB, SharedBytes = (ulong)(0.4 * GB), Temperature = Math.Round(57 + 1.5 * Drift(tick, 71)),
            Engines = [new("3D", gpuUsage), new("Copy", Math.Max(0, .07 + .04 * Jump(tick, 41))), new("VideoDecode", Math.Max(0, .21 + .08 * Jump(tick, 42))),
                new("VideoEncode", 0), new("Compute", Math.Max(0, .03 + .02 * Jump(tick, 43)))]
        };
        // The icons are the only thing taken from this computer: each app's icon is read from its executable where it is
        // installed, as BrimDeck does. An app that is not installed shows its initial instead.
        var prepare = Type.GetType("BrimDeck.ProcessIcons, BrimDeck")!.GetMethod("Prepare", Program.Any)!;
        // Each app's processor use over five seconds, repeated. The figures change every second, and once in the clip (at tick 2)
        // Chrome overtakes Visual Studio Code, so the list reorders once. Tick 0 is the still image.
        ProcessSample App(int pid, string name, string exe, double[] cpuPercents, double memoryMb, int members = 1, params string[] places)
        {
            var path = Installed(exe, places);
            if (path is not null) prepare.Invoke(null, [path]);
            double cpuPercent = cpuPercents[tick % cpuPercents.Length];
            return new(pid, name, cpuPercent, (ulong)(memoryMb * MB), name.ToLowerInvariant(), path) { Members = Folded(name, cpuPercent, memoryMb, members) };
        }
        IReadOnlyList<ProcessMember> Folded(string name, double cpuPercent, double memoryMb, int members) =>
            members > 1 ? [.. Enumerable.Range(0, members).Select(i => new ProcessMember(name, cpuPercent / members, (ulong)(memoryMb / members * MB)))] : [];
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows), system = Environment.SystemDirectory;
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        List<ProcessSample> apps =
        [
            App(4120, "Visual Studio Code", "Code.exe", [182, 170, 120, 115, 118], 1460, 9, Path.Combine(local, @"Programs\Microsoft VS Code\Code.exe")),
            App(6388, "Google Chrome", "chrome.exe", [126, 135, 168, 172, 165], 2380, 14),
            App(9012, "Cursor", "Cursor.exe", [74, 78, 80, 76, 79], 890, 6, Path.Combine(local, @"Programs\cursor\Cursor.exe")),
            App(1876, Loc.T("桌面窗口管理器", "Desktop Window Manager"), "dwm.exe", [41, 44, 39, 42, 40], 210, 1, Path.Combine(system, "dwm.exe")),
            App(7740, Loc.T("Windows 资源管理器", "Windows Explorer"), "explorer.exe", [18, 16, 19, 17, 18], 330, 1, Path.Combine(windows, "explorer.exe")),
            App(5320, Loc.T("网易云音乐", "NetEase Cloud Music"), "cloudmusic.exe", [12, 13, 12, 14, 13], 410, 4),
            App(3304, "Windows PowerShell", "powershell.exe", [9, 8, 9, 8, 9], 160, 2, Path.Combine(system, @"WindowsPowerShell\v1.0\powershell.exe")),
            App(2210, "Microsoft Edge", "msedge.exe", [6, 7, 6, 7, 6], 720, 5)
        ];
        var processes = new ProcessList(ProcessSample.Folded(apps, ProcessSort.Cpu), ProcessSample.Folded(apps, ProcessSort.Memory), ProcessSample.Folded(apps, ProcessSort.Gpu));
        double[] History(Func<int, double> reading) => [.. Enumerable.Range(tick - 59, 60).Select(reading)];
        // Two solid-state drives, the first split into two letters; a laptop on mains, charging; and the power the processor and
        // the graphics card report, which the page calls an estimate.
        StorageDrive Drive(int number, string model, double celsius, params (string Letter, string Label, double Total, double Free)[] volumes) =>
            new(number, model, [.. volumes.Select(volume => new StorageVolume(volume.Letter, volume.Label, (ulong)(volume.Total * GB), (ulong)(volume.Free * GB)))])
            { SolidState = true, Temperature = new DiskTemperature(model, celsius) };
        double CpuWatts(int t) => 18 + 42 * Cpu(t);
        double GpuWatts(int t) => 14 + 96 * Gpu(t);
        double Watts(int t) => CpuWatts(t) + GpuWatts(t);
        var power = History(Watts);
        return new MonitorSnapshot(DateTimeOffset.Now, count, cpu, memory, network, gpu, processes)
        {
            CpuHistory = History(Cpu), GpuHistory = History(Gpu), DownHistory = History(Down), UpHistory = History(Up),
            Storage =
            [
                Drive(0, "Samsung SSD 990 PRO 1TB", 41, ("C:", Loc.T("系统", "System"), 256, 88), ("D:", Loc.T("数据", "Data"), 675, 312)),
                Drive(1, "WD_BLACK SN850X 2TB", 37, ("E:", Loc.T("素材", "Media"), 1863, 1124))
            ],
            Power = new PowerSample(Watts(tick), PowerOrigin.Estimated, PowerSource.Components,
                [new PowerPart("cpu", "CPU", CpuWatts(tick), "RAPL"), new PowerPart("gpu", "NVIDIA GeForce RTX 4070", GpuWatts(tick), "nvidia-smi")]),
            PowerHistory = power, PowerSummary = new PowerSummary(power.Max(), power.Average(), power.Length, power.Length),
            Battery = new BatterySample(82, BatteryState.Charging, 1)
            {
                Watts = 46.5, HasRate = true, TimeToFull = TimeSpan.FromMinutes(38), RemainingWh = 61.5, FullWh = 75, DesignWh = 80, Health = 75.0 / 80,
                AcOnline = true, Mode = PowerMode.Balanced
            }
        };
    }

    // Where an executable is installed: the places given, then the App Paths that installers register.
    private static string? Installed(string exe, string[] places)
    {
        foreach (var place in places) if (File.Exists(place)) return place;
        foreach (var hive in new[] { Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.LocalMachine })
        {
            using var key = hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\" + exe);
            if (key?.GetValue(null) is string path && File.Exists(path.Trim('"'))) return path.Trim('"');
        }
        return null;
    }

    private async Task MusicSizes()
    {
        (double Width, double Height)[] sizes = [(440, 140), (440, 170), (440, 200), (520, 200), (540, 250), (600, 240), (760, 300), (900, 350), (1200, 400), (440, 400), (1200, 140)];
        SelectPage(DeckPage.Music);
        _deck.SetExpanded(true, true);
        foreach (var (width, height) in sizes)
        {
            _settings.MusicWidth = width; _settings.MusicHeight = height; Refresh();
            await Save($"music-{width}x{height}", 1.5);
        }
        // NetEase read from its log, with and without SMTC, and a song without lyrics or a timeline.
        var log = _track with { Id = "demo:log", IsNeteaseLog = true, CanShuffle = false, CanRepeat = false, CanSeek = false, CanLike = false, Liked = false };
        var variants = new (string Name, MediaTrack Track)[]
        {
            ("entry", log), ("hint", log with { CanToggle = false, CanPrevious = false, CanNext = false }),
            ("plain", _track with { Id = "demo:plain", EmbeddedLyrics = "", PositionKnown = false })
        };
        foreach (var (name, track) in variants)
        {
            Program.Call(_deck, "ApplyMediaUpdate", [typeof(MediaTrack), typeof(IReadOnlyList<MediaTrack>), typeof(BitmapSource), typeof(bool)], track, new List<MediaTrack> { track }, _cover, false);
            foreach (var (width, height) in new[] { (440d, 140d), (760d, 300d) })
            {
                _settings.MusicWidth = width; _settings.MusicHeight = height; Refresh();
                await Save($"music-{name}-{width}x{height}", 1.5);
            }
        }
        Program.Call(_deck, "ApplyMediaUpdate", [typeof(MediaTrack), typeof(IReadOnlyList<MediaTrack>), typeof(BitmapSource), typeof(bool)], _track, new List<MediaTrack> { _track, _other }, _cover, false);
        _settings.MusicWidth = MusicReadmeWidth; _settings.MusicHeight = MusicReadmeHeight; Refresh();
        SelectPage(DeckPage.Usage);
    }

    private async Task MusicCentred()
    {
        var update = new[] { typeof(MediaTrack), typeof(IReadOnlyList<MediaTrack>), typeof(BitmapSource), typeof(bool) };
        const string longTitle = "Lift Me Up (From Black Panther: Wakanda Forever - Music From and Inspired By) 一段很长的标题";
        void Play(string name, string title)
        {
            var track = _track with { Id = "demo:centred-" + name, Title = title };
            Program.Call(_deck, "ApplyMediaUpdate", update, track, new List<MediaTrack> { track }, _cover, false);
        }
        async Task Sizes(string name, params (double Width, double Height)[] sizes)
        {
            foreach (var (width, height) in sizes)
            {
                _settings.MusicWidth = width; _settings.MusicHeight = height; Refresh();
                await Save($"{name}-{width}x{height}", 1.5);
            }
        }
        // Each picture is of the page at rest, not part of the way into the one before.
        _settings.Animations = false;
        SelectPage(DeckPage.Music);
        _deck.SetExpanded(true, true);
        // Centred without the cover: the title keeps clear of the bars and as far from the left.
        _settings.MusicPageCover = false; _settings.MusicLyricsLayout = MusicLyricsLayout.Stacked; _settings.MusicLyricsAlign = MusicLyricsAlign.Center;
        foreach (var (name, title) in new[] { ("short", _track.Title), ("long", longTitle) })
        {
            Play(name, title);
            foreach (int bars in new[] { 3, 5, 20 })
            {
                _settings.MusicEqualizerBars = bars;
                await Sizes($"music-centred-{name}-{bars}bars", (440, 140), (440, 200), (760, 300), (1200, 400));
            }
        }
        // The same title as it scrolls: moved along by hand, with the fade at both ends.
        _settings.MusicEqualizerBars = 20; _settings.MusicWidth = 650; _settings.MusicHeight = 290; Refresh();
        await Settle(); Scrolled(); await Save("music-centred-long-20bars-scrolled-650x290", 1.5);
        _settings.MusicEqualizerBars = 5;
        // The lyrics switched off: the titles at the middle of the upper part, with the cover and without it.
        _settings.LyricsEnabled = false;
        foreach (var (name, title) in new[] { ("short", _track.Title), ("long", longTitle) })
        {
            Play(name, title);
            _settings.MusicPageCover = true; _settings.MusicLyricsAlign = MusicLyricsAlign.Left;
            await Sizes($"music-nolyrics-cover-{name}", (440, 140), (440, 200), (650, 290), (1200, 400));
            _settings.MusicPageCover = false;
            await Sizes($"music-nolyrics-left-{name}", (440, 140), (650, 290));
            _settings.MusicLyricsAlign = MusicLyricsAlign.Center;
            await Sizes($"music-nolyrics-centre-{name}", (440, 140), (650, 290));
            _settings.MusicLyricsLayout = MusicLyricsLayout.Columns; _settings.MusicPageCover = true;
            await Sizes($"music-nolyrics-columns-cover-{name}", (440, 200), (650, 290), (1200, 400));
            _settings.MusicLyricsLayout = MusicLyricsLayout.Stacked;
        }
        _settings.MusicLyricsLayout = MusicLyricsLayout.Columns; _settings.MusicPageCover = true; _settings.MusicWidth = 650; _settings.MusicHeight = 290; Refresh();
        await Settle(); Scrolled(); await Save("music-nolyrics-columns-cover-long-scrolled-650x290", 1.5);
        // The two layouts with the cover and the lyrics, for the cards' diagrams.
        _settings.LyricsEnabled = true; Play("short", _track.Title);
        await Sizes("music-columns-cover", (440, 200), (650, 290), (760, 300), (1200, 400));
        // The equalizer at the top right of the column layout, at its longest, and without the cover.
        _settings.MusicEqualizerBars = 20;
        await Sizes("music-columns-cover-20bars", (440, 140), (440, 200), (650, 290));
        _settings.MusicPageCover = false;
        await Sizes("music-columns-nocover-20bars", (440, 140), (440, 200), (650, 290));
        Play("long", longTitle); _settings.LyricsEnabled = false; _settings.MusicPageCover = true;
        await Sizes("music-nolyrics-columns-cover-long-20bars", (440, 140), (440, 200));
        _settings.MusicLyricsLayout = MusicLyricsLayout.Stacked;
        await Sizes("music-nolyrics-stacked-cover-long-20bars", (440, 140), (650, 290));
        _settings.LyricsEnabled = true; _settings.MusicEqualizerBars = 5; Play("short", _track.Title);
        _settings.MusicLyricsLayout = MusicLyricsLayout.Stacked;
        await Sizes("music-stacked-cover", (440, 200), (650, 290), (760, 300), (1200, 400));
        // The settings' "展开时" with each pair of the cover and the lyrics.
        foreach (var (cover, lyrics) in new[] { (true, true), (false, true), (true, false), (false, false) })
        {
            _settings.MusicPageCover = cover; _settings.LyricsEnabled = lyrics;
            await SettingsPage($"music-settings-cover{(cover ? 1 : 0)}-lyrics{(lyrics ? 1 : 0)}", 5, 1500);
        }
        Program.Call(_deck, "ApplyMediaUpdate", update, _track, new List<MediaTrack> { _track, _other }, _cover, false);
        _settings.MusicPageCover = true; _settings.LyricsEnabled = true; _settings.MusicLyricsAlign = MusicLyricsAlign.Left; _settings.MusicEqualizerBars = CompactMusicLayout.DefaultBars;
        _settings.Animations = true; _settings.MusicWidth = MusicReadmeWidth; _settings.MusicHeight = MusicReadmeHeight; Refresh();
        SelectPage(DeckPage.Usage);
    }

    // Puts the open page's title where it stands part of the way through its scroll: nothing animates in this window.
    private void Scrolled()
    {
        if (Program.Field(_deck, "_musicTitle") is not FrameworkElement title) return;
        double width = (double)Program.Field(title, "_fadeWidth")!;
        if (width <= 0) { Console.WriteLine("the title does not overhang"); return; }
        double edge = Math.Min(.5, (double)Program.GetProperty(title, "EdgeWidth")! / width);
        ((TranslateTransform)Program.Field(title, "_shift")!).X = -60; ((TranslateTransform)Program.Field(title, "_unshift")!).X = 60;
        foreach (var stop in new[] { "_left", "_tailLeft" }) ((GradientStop)Program.Field(title, stop)!).Offset = edge;
    }

    // The settings window is built without being shown: its content is taken out, laid out at the default size and
    // captured with the window's resources.
    private async Task ShelfNotice()
    {
        _settings.Animations = false;
        SelectPage(DeckPage.Clipboard);
        _deck.SetExpanded(true, true);
        var result = Type.GetType("BrimDeck.PasteResult, BrimDeck")!;
        foreach (var (width, height) in new (double, double)[] { (440, 140), (620, 220) })
        {
            _settings.ClipboardWidth = width; _settings.ClipboardHeight = height; Refresh();
            _settings.ShelfArrangement = ShelfArrangement.Split;
            Program.Call(_deck, "RenderShelf", [typeof(bool)], false);
            await Settle();
            var rows = (System.Collections.IDictionary)Program.Field(_deck, "_shelfRows")!;
            var first = rows.Keys.Cast<Guid>().First();
            foreach (string kind in new[] { "Elevated", "Copied" })
            {
                string word = (string)Program.Call(_deck, "PasteWord", [result], Enum.Parse(result, kind))!;
                Program.Call(_deck, "Flash", [typeof(Guid), typeof(string)], first, word);
                await Save($"shelf-notice-{kind.ToLowerInvariant()}-{width}x{height}", 2);
                if (Program.Field(_deck, "_shelfNotice") is UIElement notice) notice.Visibility = Visibility.Collapsed;
                Program.Call(_deck, "FlashEnded", [typeof(object), typeof(EventArgs)], null, EventArgs.Empty);
            }
        }
        SelectPage(DeckPage.Usage);
        _deck.SetExpanded(false, true);
    }

    private async Task ShelfLayouts()
    {
        const double scale = 1.5;
        void Build() => Program.Call(_deck, "RenderShelf", [typeof(bool)], false);
        void Front(ShelfSide side) => Program.SetField(_deck, "_shelfFront", side);
        _settings.Animations = false;
        SelectPage(DeckPage.Clipboard);
        _deck.SetExpanded(true, true);
        foreach (var (width, height) in new (double, double)[] { (440, 140), (620, 220), (860, 320) })
        {
            _settings.ClipboardWidth = width; _settings.ClipboardHeight = height; Refresh();
            _settings.ShelfArrangement = ShelfArrangement.Split; Build();
            await Save($"shelf-split-{width}x{height}", scale);
            _settings.ShelfArrangement = ShelfArrangement.Stacked;
            Front(ShelfSide.Clipboard); Build();
            await Save($"shelf-stacked-clips-{width}x{height}", scale);
            Front(ShelfSide.Files); Build();
            await Save($"shelf-stacked-files-{width}x{height}", scale);
        }
        // The cards trading places at the default size, taken at moments of the swap.
        _settings.ClipboardWidth = 620; _settings.ClipboardHeight = 220; Refresh();
        _settings.Animations = true;
        Front(ShelfSide.Clipboard); Build();
        await Settle();
        Program.Call(_deck, "BringForward", [typeof(ShelfSide)], ShelfSide.Files);
        var start = DateTime.UtcNow;
        foreach (int ms in new[] { 40, 90, 150, 230, 350, 600 })
        {
            var wait = start.AddMilliseconds(ms) - DateTime.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait);
            Write(Capture(scale), Path.Combine(output, $"shelf-swap-{ms}ms.png"));
            Console.WriteLine($"shelf-swap-{ms}ms");
        }
        _settings.ShelfArrangement = ShelfArrangement.Split;
        SelectPage(DeckPage.Usage);
        _deck.SetExpanded(false, true);
        await Settle();
    }

    // Every way the clipboard and the file transfer show their entries (ClipView, FileView), at three sizes; then, at the default
    // size, entries under the pointer, several chosen, a file that is gone, one column alone, the stacked cards, an empty category
    // and an empty page; and the settings' cards. For checking the layout, not for the README.
    private async Task ShelfViews(bool names = false)
    {
        const double scale = 1.5;
        var data = (ShelfData)_shelf.GetType().GetProperty("Data", Program.Any)!.GetValue(_shelf)!;
        var picked = (HashSet<Guid>)Program.Field(_deck, "_picked")!;
        void Build() => Program.Call(_deck, "RenderShelf", [typeof(bool)], false);
        void Tab(ShelfSide side, Guid? category) => Program.Call(_shelf, "ShowTab", [typeof(ShelfSide), typeof(Guid?)], side, category);
        // The pointer on an entry: the entry's own handler lights it and shows its buttons.
        async Task Hover(params Guid[] ids)
        {
            await Settle();
            var rows = (System.Collections.IDictionary)Program.Field(_deck, "_shelfRows")!;
            foreach (var id in ids)
                if (rows[id] is { } row && row.GetType().GetField("Item1")!.GetValue(row) is UIElement frame)
                    frame.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = System.Windows.Input.Mouse.MouseEnterEvent });
        }
        // More files than the README's: a real picture, a folder, a very long name, and a file that is gone.
        string folder = Path.GetDirectoryName(data.Files[0].Path)!;
        string picture = Path.Combine(folder, Loc.T("风景.png", "Landscape.png"));
        File.WriteAllBytes(picture, Png(Cover(640, 400)));
        string designs = Path.Combine(folder, Loc.T("设计稿", "Designs"));
        Directory.CreateDirectory(designs);
        string longName = Path.Combine(folder, Loc.T("2026 年第三季度华东区销售数据汇总（最终版）(2).xlsx", "Sales figures for the third quarter of 2026, eastern region (final) (2).xlsx"));
        File.WriteAllBytes(longName, new byte[2048]);
        string gone = Path.Combine(folder, Loc.T("已删除的文件.pdf", "Deleted file.pdf"));
        var added = new[] { picture, designs, longName, gone }.Select((path, i) => new TransferFile { Path = path, Added = _now.AddMinutes(-1 - i) }).ToList();
        data.Files.InsertRange(0, added);
        var clips = data.Clips; var files = data.Files;

        _settings.Animations = false; _settings.ShelfArrangement = ShelfArrangement.Split; _settings.ShelfShown = ShelfShown.Both;
        SelectPage(DeckPage.Clipboard);
        _deck.SetExpanded(true, true);
        async Task Shot(string name, double width, double height, ClipView clipView, FileView fileView, double share = 40, Func<Task>? then = null)
        {
            _settings.ClipboardWidth = width; _settings.ClipboardHeight = height;
            _settings.ShelfClipView = clipView; _settings.ShelfFileView = fileView; _settings.ShelfFileShare = share;
            Refresh(); Build();
            if (then is not null) await then();
            await Save(name, scale);
        }
        // The names without their extensions (ShelfFileExtensions), in every way of showing the files.
        if (names)
        {
            string version = Path.Combine(folder, "v1.2");
            Directory.CreateDirectory(version);
            data.Files.Insert(1, new TransferFile { Path = version, Added = _now });
            foreach (bool shown in new[] { true, false })
            {
                _settings.ShelfFileExtensions = shown;
                string tag = shown ? "on" : "off";
                foreach (var view in Enum.GetValues<FileView>()) await Shot($"names-{tag}-{view}", 620, 220, ClipView.Single, view, view == FileView.Column ? 20 : 40);
            }
            return;
        }
        foreach (var (width, height) in new (double, double)[] { (440, 140), (620, 220), (860, 320) })
        {
            string size = $"{width}x{height}";
            await Shot($"views-{size}-1-single-single", width, height, ClipView.Single, FileView.Single);
            await Shot($"views-{size}-2-three-two", width, height, ClipView.Three, FileView.Two);
            await Shot($"views-{size}-3-blocks-grid", width, height, ClipView.Blocks, FileView.Grid);
            await Shot($"views-{size}-4-single-row", width, height, ClipView.Single, FileView.Row);
            await Shot($"views-{size}-5-three-column", width, height, ClipView.Three, FileView.Column, 20);
        }
        // Under the pointer.
        await Shot("state-1-hover-single-single", 620, 220, ClipView.Single, FileView.Single, then: () => Hover(clips[0].Id, files[0].Id));
        await Shot("state-1-hover-single-single-narrow", 620, 220, ClipView.Single, FileView.Single, 20, () => Hover(clips[1].Id, files[2].Id));
        await Shot("state-1-hover-three-two", 620, 220, ClipView.Three, FileView.Two, then: () => Hover(clips[1].Id, files[1].Id));
        await Shot("state-1-hover-blocks-grid", 620, 220, ClipView.Blocks, FileView.Grid, then: () => Hover(clips[2].Id, files[1].Id));
        await Shot("state-1-hover-single-row", 620, 220, ClipView.Single, FileView.Row, then: () => Hover(files[2].Id));
        await Shot("state-1-hover-single-column", 620, 220, ClipView.Single, FileView.Column, 20, () => Hover(files[0].Id));
        await Shot("state-1-hover-blocks-grid-440", 440, 140, ClipView.Blocks, FileView.Grid, then: () => Hover(clips[0].Id, files[1].Id));
        // Several chosen: three files next to each other and one apart, then the same of the clipboard.
        picked.UnionWith([files[0].Id, files[1].Id, files[2].Id, files[4].Id]);
        await Shot("state-2-picked-files-single", 620, 220, ClipView.Single, FileView.Single);
        await Shot("state-2-picked-files-two", 620, 220, ClipView.Single, FileView.Two);
        await Shot("state-2-picked-files-grid", 620, 220, ClipView.Single, FileView.Grid);
        await Shot("state-2-picked-files-row", 620, 220, ClipView.Single, FileView.Row);
        await Shot("state-2-picked-files-column", 620, 220, ClipView.Single, FileView.Column, 20);
        picked.Clear(); picked.UnionWith([clips[0].Id, clips[1].Id, clips[2].Id, clips[4].Id]);
        await Shot("state-2-picked-clips-single", 620, 220, ClipView.Single, FileView.Single);
        await Shot("state-2-picked-clips-three", 620, 220, ClipView.Three, FileView.Single);
        await Shot("state-2-picked-clips-blocks", 620, 220, ClipView.Blocks, FileView.Single);
        picked.Clear();
        // The one column dragged to its narrowest: a strip, whose header keeps the name, one "⌄" for the filters, and "清除".
        await Shot("state-6-strip-440x140", 440, 140, ClipView.Single, FileView.Column, 8);
        await Shot("state-6-strip-620x220", 620, 220, ClipView.Three, FileView.Column, 8, () => Hover(files[0].Id));
        await Shot("state-6-strip-860x320", 860, 320, ClipView.Blocks, FileView.Column, 8);
        picked.UnionWith([files[0].Id, files[1].Id]);
        await Shot("state-6-strip-picked-620x220", 620, 220, ClipView.Single, FileView.Column, 8);
        picked.Clear();
        // One column alone.
        _settings.ShelfShown = ShelfShown.Files;
        await Shot("state-3-files-only-grid", 620, 220, ClipView.Single, FileView.Grid);
        await Shot("state-3-files-only-row", 620, 220, ClipView.Single, FileView.Row);
        await Shot("state-3-files-only-two", 620, 220, ClipView.Single, FileView.Two);
        await Shot("state-3-files-only-column", 620, 220, ClipView.Single, FileView.Column);
        _settings.ShelfShown = ShelfShown.Clipboard;
        await Shot("state-3-clips-only-blocks", 620, 220, ClipView.Blocks, FileView.Single);
        await Shot("state-3-clips-only-three", 620, 220, ClipView.Three, FileView.Single);
        _settings.ShelfShown = ShelfShown.Both;
        // Stacked.
        _settings.ShelfArrangement = ShelfArrangement.Stacked;
        Program.SetField(_deck, "_shelfFront", ShelfSide.Files);
        await Shot("state-4-stacked-files-grid", 620, 220, ClipView.Blocks, FileView.Grid);
        await Shot("state-4-stacked-files-row", 620, 220, ClipView.Blocks, FileView.Row);
        Program.SetField(_deck, "_shelfFront", ShelfSide.Clipboard);
        await Shot("state-4-stacked-clips-blocks", 620, 220, ClipView.Blocks, FileView.Grid);
        await Shot("state-4-stacked-clips-three", 620, 220, ClipView.Three, FileView.Grid);
        _settings.ShelfArrangement = ShelfArrangement.Split;
        // The same under other panel themes: 像素方块 (square corners, stronger lines), 海岛假日 by day and by night, 海岛假日 2
        // by day, and 浅色. An entry under the pointer in each column, several chosen, and the empty page.
        var theme = Type.GetType("BrimDeck.PanelTheme, BrimDeck")!;
        // Marked as read, so that no theme folder of this computer is.
        theme.GetProperty("Loaded", Program.Any)!.SetValue(null, true);
        var use = theme.GetMethod("Use", Program.Any)!;
        int hour = DateTime.Now.Hour;
        string day = PanelThemes.FormatDaylight(TimeSpan.FromHours((hour + 23) % 24), TimeSpan.FromHours((hour + 11) % 24));
        string night = PanelThemes.FormatDaylight(TimeSpan.FromHours((hour + 1) % 24), TimeSpan.FromHours((hour + 13) % 24));
        foreach (var (id, daylight, tag) in new[] { (PanelThemes.PixelBlocks, "", "pixel"), ("island-holiday", day, "islandday"), ("island-holiday", night, "islandnight"), (PanelThemes.IslandHoliday2, day, "island2"), (PanelThemes.Light, "", "light") })
        {
            _settings.PanelTheme = id; _settings.ThemeDaylight = daylight;
            use.Invoke(null, [_settings, false, false]); Refresh();
            await Shot($"theme-{tag}-1-three-two-hover", 620, 220, ClipView.Three, FileView.Two, then: () => Hover(clips[1].Id, files[1].Id));
            await Shot($"theme-{tag}-2-blocks-grid-hover", 620, 220, ClipView.Blocks, FileView.Grid, then: () => Hover(clips[2].Id, files[1].Id));
            picked.UnionWith([clips[0].Id, clips[1].Id, clips[4].Id]);
            await Shot($"theme-{tag}-3-picked-single-row", 620, 220, ClipView.Single, FileView.Row);
            picked.Clear(); picked.UnionWith([clips[0].Id, clips[1].Id, clips[3].Id]);
            await Shot($"theme-{tag}-4-picked-blocks-single", 620, 220, ClipView.Blocks, FileView.Single);
            picked.Clear(); picked.UnionWith([files[0].Id, files[1].Id, files[4].Id]);
            await Shot($"theme-{tag}-5-picked-three-grid", 620, 220, ClipView.Three, FileView.Grid);
            picked.Clear();
            var holdClips = clips.ToList(); var holdFiles = files.ToList();
            clips.Clear(); files.Clear();
            await Shot($"theme-{tag}-6-empty", 620, 220, ClipView.Single, FileView.Single);
            clips.AddRange(holdClips); files.AddRange(holdFiles);
        }
        _settings.PanelTheme = PanelThemes.Dark; _settings.ThemeDaylight = "";
        use.Invoke(null, [_settings, false, false]); Refresh();
        // A category with nothing in it, "常用" emptied, and then nothing at all.
        string[] colors = ["#E5A385", "#9CB9FF"];
        var noClips = Shelf.AddCategory(data, ShelfSide.Clipboard, Loc.T("新分类", "New"), colors);
        var noFiles = Shelf.AddCategory(data, ShelfSide.Files, Loc.T("新分类", "New"), colors);
        Tab(ShelfSide.Clipboard, noClips.Id); Tab(ShelfSide.Files, noFiles.Id);
        await Shot("state-5-empty-category-620x220", 620, 220, ClipView.Single, FileView.Single);
        await Shot("state-5-empty-category-440x140", 440, 140, ClipView.Blocks, FileView.Grid);
        Tab(ShelfSide.Clipboard, null); Tab(ShelfSide.Files, null);
        var keptClips = clips.ToList(); var keptFiles = files.ToList();
        clips.Clear(); files.Clear();
        await Shot("state-5-empty-440x140", 440, 140, ClipView.Single, FileView.Single);
        await Shot("state-5-empty-620x220", 620, 220, ClipView.Three, FileView.Row);
        await Shot("state-5-empty-860x320", 860, 320, ClipView.Blocks, FileView.Grid);
        Tab(ShelfSide.Clipboard, ShelfData.Favorites);
        await Shot("state-5-empty-favorites-620x220", 620, 220, ClipView.Single, FileView.Single);
        await Shot("state-5-empty-favorites-440x140", 440, 140, ClipView.Single, FileView.Single);
        Tab(ShelfSide.Clipboard, null);
        clips.AddRange(keptClips); files.AddRange(keptFiles);
        foreach (var file in added) files.Remove(file);
        Shelf.DeleteCategory(data, ShelfSide.Clipboard, noClips.Id); Shelf.DeleteCategory(data, ShelfSide.Files, noFiles.Id);
        // The settings' cards, with a choice made in each row.
        _settings.ShelfClipView = ClipView.Three; _settings.ShelfFileView = FileView.Grid; _settings.ShelfFileShare = 40;
        await SettingsPage("views-settings", 17, 1000);
        _settings.ShelfClipView = ClipView.Single; _settings.ShelfFileView = FileView.Two;
        SelectPage(DeckPage.Usage);
        _deck.SetExpanded(false, true);
    }

    // What a picture does not show, measured with many entries and written to measures.txt: that the pointer on a file of the one
    // row moves no other file, at the row's start, scrolled and at its end; and how long a list takes to lay out a frame of
    // scrolling, in every way of showing entries (the rows that come into view are built in that time).
    private async Task ShelfMeasures()
    {
        var report = new System.Text.StringBuilder();
        var data = (ShelfData)_shelf.GetType().GetProperty("Data", Program.Any)!.GetValue(_shelf)!;
        string folder = Path.GetDirectoryName(data.Files[0].Path)!;
        _settings.Animations = false;
        SelectPage(DeckPage.Clipboard);
        _deck.SetExpanded(true, true);
        var files = data.Files; var clips = data.Clips;
        var moreFiles = Enumerable.Range(1, 60).Select(i =>
        {
            string path = Path.Combine(folder, $"measure {i:00}.{(i % 3 == 0 ? "png" : i % 3 == 1 ? "txt" : "docx")}");
            File.WriteAllBytes(path, i % 3 == 0 ? Png(Cover(320, 200)) : new byte[512]);
            return new TransferFile { Path = path, Added = _now.AddMinutes(-30 - i) };
        }).ToList();
        var moreClips = Enumerable.Range(1, 200).Select(i => new ClipEntry
        {
            Kind = ClipKind.Text, Text = string.Join("\n", Enumerable.Range(0, 1 + i % 4).Select(line => $"measure {i} line {line} lorem ipsum dolor sit amet")), Copied = _now.AddMinutes(-60 - i), Source = "notepad"
        }).ToList();
        files.AddRange(moreFiles); clips.AddRange(moreClips);
        _settings.ShelfArrangement = ShelfArrangement.Split; _settings.ShelfShown = ShelfShown.Both;
        _settings.ClipboardWidth = 620; _settings.ClipboardHeight = 220; _settings.ShelfFileShare = 40;
        var rows = (System.Collections.IDictionary)Program.Field(_deck, "_shelfRows")!;
        List<System.Windows.Controls.ScrollViewer> Viewers()
        {
            var found = new List<System.Windows.Controls.ScrollViewer>();
            void Walk(DependencyObject at)
            {
                if (at is System.Windows.Controls.ScrollViewer { Tag: ShelfSide } viewer) found.Add(viewer);
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++) Walk(VisualTreeHelper.GetChild(at, i));
            }
            Walk(_deck);
            return found;
        }

        // The one row: where every file in view stands before and after the pointer comes onto one of them.
        _settings.ShelfClipView = ClipView.Single; _settings.ShelfFileView = FileView.Row;
        Refresh(); Program.Call(_deck, "RenderShelf", [typeof(bool)], false);
        await Settle();
        var across = Viewers().First(viewer => (ShelfSide)viewer.Tag == ShelfSide.Files);
        Dictionary<Guid, double> Places() => files.Where(file => rows.Contains(file.Id)).Select(file => (file.Id, Frame: rows[file.Id]!.GetType().GetField("Item1")!.GetValue(rows[file.Id]) as FrameworkElement))
            .Where(entry => entry.Frame is { IsVisible: true } frame && across.IsAncestorOf(frame))
            .ToDictionary(entry => entry.Id, entry => entry.Frame!.TranslatePoint(new Point(0, 0), across).X);
        foreach (double offset in new[] { 0d, 37, 300, 1500, 1e6 })
        {
            across.ScrollToHorizontalOffset(offset);
            await Settle();
            var before = Places(); double was = across.HorizontalOffset;
            var under = before.Where(place => place.Value > 20 && place.Value < across.ViewportWidth - 80).Select(place => place.Key).First();
            if (rows[under]!.GetType().GetField("Item1")!.GetValue(rows[under]) is UIElement onto)
                onto.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = System.Windows.Input.Mouse.MouseEnterEvent });
            await Settle();
            var after = Places();
            double moved = before.Keys.Where(after.ContainsKey).Max(id => Math.Abs(after[id] - before[id]));
            report.AppendLine($"row at {was:0.#}: the pointer on a file moves the others by {moved:0.##} DIP (offset then {across.HorizontalOffset:0.#}, extent {across.ExtentWidth:0.#})");
            if (rows[under]!.GetType().GetField("Item1")!.GetValue(rows[under]) is UIElement frame)
                frame.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = System.Windows.Input.Mouse.MouseLeaveEvent });
        }

        // The pointer on an entry changes that entry alone: the page is drawn before, with the pointer on each entry in view in
        // turn, and after it has left; what differs outside the entry, and what is left changed once it has gone, is reported.
        string[] names = ["微信.lnk", "网易云音乐.lnk", "Microsoft Edge.lnk", "BrimDeck-硬盘温度监控.zip", "Visual Studio Code.lnk", "QQ.lnk", "QQ音乐.lnk", "Google Chrome.lnk"];
        var named = names.Select((name, i) => { string path = Path.Combine(folder, name); File.WriteAllBytes(path, new byte[64]); return new TransferFile { Path = path, Added = _now.AddMinutes(-i) }; }).ToList();
        files.InsertRange(0, named);
        byte[] Pixels(out int width)
        {
            var image = Capture(1);
            width = image.PixelWidth;
            var bits = new byte[image.PixelWidth * image.PixelHeight * 4];
            image.CopyPixels(bits, image.PixelWidth * 4, 0);
            return bits;
        }
        // The pixels that differ, but for those inside `but`; and the box they lie in.
        static (int Count, Int32Rect Box) Differ(byte[] one, byte[] other, int width, Rect but)
        {
            int count = 0, left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
            for (int i = 0; i < one.Length; i += 4)
            {
                if (Math.Abs(one[i] - other[i]) <= 6 && Math.Abs(one[i + 1] - other[i + 1]) <= 6 && Math.Abs(one[i + 2] - other[i + 2]) <= 6) continue;
                int x = i / 4 % width, y = i / 4 / width;
                if (but.Contains(x + .5, y + .5)) continue;
                count++; left = Math.Min(left, x); top = Math.Min(top, y); right = Math.Max(right, x); bottom = Math.Max(bottom, y);
            }
            return (count, count == 0 ? default : new Int32Rect(left, top, right - left + 1, bottom - top + 1));
        }
        async Task Quick() { for (int i = 0; i < 3; i++) await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); }
        void Pointer(UIElement on, bool enters) => on.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0)
            { RoutedEvent = enters ? System.Windows.Input.Mouse.MouseEnterEvent : System.Windows.Input.Mouse.MouseLeaveEvent });
        foreach (var (width, height) in new (double, double)[] { (440, 140), (620, 220), (860, 320) })
            foreach (var (clipView, fileView) in new[] { (ClipView.Single, FileView.Single), (ClipView.Three, FileView.Two), (ClipView.Blocks, FileView.Grid), (ClipView.Single, FileView.Row), (ClipView.Three, FileView.Column) })
            {
                _settings.ClipboardWidth = width; _settings.ClipboardHeight = height; _settings.ShelfClipView = clipView; _settings.ShelfFileView = fileView;
                Refresh(); Program.Call(_deck, "RenderShelf", [typeof(bool)], false);
                await Settle();
                var rest = Pixels(out int stride);
                var stage = new Rect(0, 0, _stage.ActualWidth, _stage.ActualHeight);
                var shown = clips.Select(clip => (clip.Id, Side: "clipboard " + clipView, Name: clip.Text.Split('\n')[0])).Concat(files.Select(file => (file.Id, Side: "files " + fileView, file.Name)))
                    .Where(entry => rows.Contains(entry.Id)).Select(entry => (entry.Side, entry.Name, Frame: (FrameworkElement)rows[entry.Id]!.GetType().GetField("Item1")!.GetValue(rows[entry.Id])!))
                    .Where(entry => entry.Frame.IsVisible && _stage.IsAncestorOf(entry.Frame)).Select(entry => (entry.Side, entry.Name, entry.Frame, Box: entry.Frame.TransformToAncestor(_stage).TransformBounds(new Rect(entry.Frame.RenderSize))))
                    .Where(entry => stage.Contains(entry.Box)).ToList();
                int wrong = 0;
                foreach (var entry in shown)
                {
                    Pointer(entry.Frame, true);
                    await Quick();
                    var lit = Differ(rest, Pixels(out _), stride, Rect.Inflate(entry.Box, 1, 1));
                    if (lit.Count > 0 && wrong < 2) { Write(Capture(2), Path.Combine(output, $"wrong-{width}-{fileView}-{wrong}-lit.png")); Pointer(entry.Frame, false); await Quick(); Write(Capture(2), Path.Combine(output, $"wrong-{width}-{fileView}-{wrong}-rest.png")); }
                    Pointer(entry.Frame, false);
                    await Quick();
                    var left = Differ(rest, Pixels(out _), stride, Rect.Empty);
                    if (lit.Count == 0 && left.Count == 0) continue;
                    wrong++;
                    report.AppendLine($"{width}x{height} {entry.Side} \"{entry.Name}\" at {entry.Box.X:0},{entry.Box.Y:0} {entry.Box.Width:0}x{entry.Box.Height:0}: under the pointer {lit.Count} pixels differ outside it ({lit.Box}); after it left {left.Count} differ ({left.Box})");
                    if (left.Count > 0) rest = Pixels(out _);
                }
                report.AppendLine($"{width}x{height} {clipView} + {fileView}: {shown.Count} entries tried, {wrong} change something else");
            }
        foreach (var file in named) files.Remove(file);

        // A frame of scrolling: the list moved by 12 DIP and laid out, over its whole length or 150 frames.
        foreach (var (clipView, fileView) in new[] { (ClipView.Single, FileView.Single), (ClipView.Three, FileView.Two), (ClipView.Blocks, FileView.Grid), (ClipView.Single, FileView.Row), (ClipView.Three, FileView.Column) })
        {
            _settings.ShelfClipView = clipView; _settings.ShelfFileView = fileView;
            Refresh(); Program.Call(_deck, "RenderShelf", [typeof(bool)], false);
            await Settle();
            foreach (var viewer in Viewers())
            {
                var side = (ShelfSide)viewer.Tag; bool sideways = viewer.ScrollableWidth > 1;
                double room = sideways ? viewer.ScrollableWidth : viewer.ScrollableHeight;
                var times = new List<double>();
                var watch = new Stopwatch();
                for (double at = 12; at < room && times.Count < 150; at += 12)
                {
                    watch.Restart();
                    if (sideways) viewer.ScrollToHorizontalOffset(at); else viewer.ScrollToVerticalOffset(at);
                    viewer.UpdateLayout();
                    times.Add(watch.Elapsed.TotalMilliseconds);
                }
                if (times.Count == 0) { report.AppendLine($"{side} {(side == ShelfSide.Clipboard ? clipView : fileView)}: nothing to scroll"); continue; }
                times.Sort();
                report.AppendLine($"{side} {(side == ShelfSide.Clipboard ? clipView : fileView)}: {times.Count} frames, mean {times.Average():0.00} ms, median {times[times.Count / 2]:0.00} ms, worst {times[^1]:0.00} ms, over 8 ms {times.Count(time => time > 8)}");
            }
        }
        foreach (var file in moreFiles) files.Remove(file);
        foreach (var clip in moreClips) clips.Remove(clip);
        File.WriteAllText(Path.Combine(output, "measures.txt"), report.ToString());
        Console.Write(report);
        _settings.ShelfClipView = ClipView.Single; _settings.ShelfFileView = FileView.Two;
        SelectPage(DeckPage.Usage);
        _deck.SetExpanded(false, true);
    }

    // The sync page not connected and connected, then the content of each connecting window. Nothing is connected: the service
    // is made on this run's empty folder and never applied, and the names it would read from WeType are set here.
    private async Task ClipboardSyncScene(string folder)
    {
        var service = Activator.CreateInstance(Type.GetType("BrimDeck.ClipboardSyncService, BrimDeck")!, Program.Any, null, [app, folder], null)!;
        Program.SetProperty(app, "ClipboardSync", service);
        // A worker listed as running keeps the page from asking WeType for the names.
        var workers = (System.Collections.IDictionary)Program.Field(service, "_workers")!;
        workers[false] = new CancellationTokenSource();
        var accounts = Program.GetProperty(service, "Accounts")!;
        Program.SetProperty(accounts, "DeviceName", _english ? "BrimDeck STUDIO-PC" : "BrimDeck 书房电脑");
        // As SettingsPage, without closing the window: closing saves the settings, which this run has none to save.
        async Task Page(string name, double height)
        {
            const double scale = 1.5, width = 960;
            _settings.Theme = SettingsTheme.Dark;
            var page = new SettingsWindow(app);
            page.ShowPage(18);
            var root = page.RootVisual;
            var resources = page.Resources;
            page.Content = null;
            root.Resources = resources;
            TextOptions.SetTextFormattingMode(root, TextFormattingMode.Ideal);
            root.Measure(new Size(width, height)); root.Arrange(new Rect(0, 0, width, height));
            await Settle();
            root.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)(width * scale), (int)(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(root); bitmap.Freeze();
            Write(bitmap, Path.Combine(output, name + ".png"));
            Console.WriteLine(name);
        }
        await Page("sync-page-empty", 560);

        var statuses = (System.Collections.IDictionary)Program.Field(service, "_status")!;
        var levels = Type.GetType("BrimDeck.SyncLevel, BrimDeck")!;
        object Status(string text, string level) => Activator.CreateInstance(statuses.GetType().GetGenericArguments()[1], text, Enum.Parse(levels, level))!;
        Program.SetProperty(accounts, "Lan", new BrimDeck.Core.ClipboardSync.LanClipboardPeer("192.168.1.20", 50000, new byte[32], new byte[32], null) { DeviceName = "BrimDeck LAPTOP-7QK2M4" });
        var wetype = (BrimDeck.Core.ClipboardSync.WeTypeIdentity)Program.GetProperty(accounts, "WeType")!;
        wetype.Paired = true; wetype.DisplayName = _english ? "Study desktop" : "书房的台式机";
        wetype.PeerNames = ["iPhone 15 Pro", "DESKTOP-OFFICE-WORKSTATION-2026", _english ? "Living room tablet" : "客厅平板"];
        Program.SetProperty(accounts, "Doubao", new BrimDeck.Core.ClipboardSync.DoubaoIdentity { DeviceId = "1", Cookies = { ["sessionid"] = "x" } });
        Program.SetProperty(service, "DoubaoCapability", new BrimDeck.Core.ClipboardSync.DoubaoDeviceState(2, true));
        _settings.LanClipboardSync = _settings.WeTypeClipboardSync = _settings.DoubaoClipboardSync = true;
        Program.SetProperty(service, "LanStatus", _english ? "Connected" : "已连接");
        Program.SetProperty(service, "LanLevel", Enum.Parse(levels, "Active"));
        statuses[false] = Status(_english ? "Image received · 14:02:31" : "已接收图片 · 14:02:31", "Active");
        statuses[true] = Status(_english ? "Sync is turned off for this device" : "此设备的互传开关未开启", "Attention");
        await Page("sync-page-connected", 700);
        _settings.WeTypeClipboardSync = false;
        Program.SetProperty(service, "DoubaoCapability", new BrimDeck.Core.ClipboardSync.DoubaoDeviceState(1, true));
        statuses[true] = Status(_english ? "Connection lost. Retrying…" : "连接中断，正在重试…", "Attention");
        Program.SetProperty(service, "LanStatus", _english ? "Waiting for the other PC…" : "正在等待另一台电脑…");
        Program.SetProperty(service, "LanLevel", Enum.Parse(levels, "Idle"));
        await Page("sync-page-paused", 700);

        _settings.Theme = SettingsTheme.Dark;
        var window = new SettingsWindow(app);
        window.ShowPage(18);
        object View(string name) => Program.Call(window, name, [])!;
        T Part<T>(object view, string name) => (T)view.GetType().GetProperty(name)!.GetValue(view)!;
        void Say(object status, string text, bool error = false) => Program.Call(window, "SetSyncStatus", [typeof(System.Windows.Controls.TextBlock), typeof(string), typeof(bool)], status, text, error);
        void Code(object box, string text) => box.GetType().GetProperty("Text")!.SetValue(box, text);
        async Task Dialog(string name, string title, params FrameworkElement[] parts)
        {
            var body = new System.Windows.Controls.StackPanel();
            foreach (var part in parts) body.Children.Add(part);
            var frame = (FrameworkElement)Program.Call(window, "SyncDialogFrame", [typeof(string), typeof(System.Windows.Controls.StackPanel), typeof(Action), typeof(FrameworkElement)], title, body, (Action)(() => { }), null)!;
            const double scale = 1.5, width = 420;
            var host = new System.Windows.Controls.Border { Child = frame, Resources = window.Resources, Width = width };
            System.Windows.Documents.TextElement.SetFontFamily(host, window.FontFamily);
            TextOptions.SetTextFormattingMode(host, TextFormattingMode.Ideal);
            host.Measure(new Size(width, double.PositiveInfinity)); host.Arrange(new Rect(host.DesiredSize));
            await Settle();
            host.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)(width * scale), (int)Math.Ceiling(host.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(host); bitmap.Freeze();
            Write(bitmap, Path.Combine(output, name + ".png"));
            Console.WriteLine(name + " " + host.ActualHeight.ToString("0"));
            host.Child = null;
        }
        FrameworkElement Modes(bool second)
        {
            var modes = (FrameworkElement)Program.Call(window, "SyncModes", [typeof(string), typeof(string), typeof(Action<bool>)],
                _english ? "Enter a code" : "输入匹配码", _english ? "Show this device's code" : "显示本机匹配码", (Action<bool>)(_ => { }))!;
            if (second) foreach (var option in Descendants<System.Windows.Controls.RadioButton>(modes).Skip(1)) option.IsChecked = true;
            return modes;
        }
        FrameworkElement Footnote() => (FrameworkElement)Program.Call(window, "WeTypeFootnote", [])!;
        string wetypeTitle = _english ? "Link WeType" : "关联微信输入法";

        var enter = View("WeTypeEnterView");
        await Dialog("sync-wetype-enter", wetypeTitle, Modes(false), Part<FrameworkElement>(enter, "Root"), Footnote());
        enter = View("WeTypeEnterView");
        Code(Part<object>(enter, "Code"), "4071");
        Say(Part<object>(enter, "Status"), _english ? "The code is wrong or has expired." : "匹配码不正确或已过期。", true);
        await Dialog("sync-wetype-enter-error", wetypeTitle, Modes(false), Part<FrameworkElement>(enter, "Root"), Footnote());
        var show = View("WeTypeShowView");
        Code(Part<object>(show, "Code"), "407193");
        Say(Part<object>(show, "Status"), _english ? "Valid for 42 s" : "42 秒内有效");
        await Dialog("sync-wetype-show", wetypeTitle, Modes(true), Part<FrameworkElement>(show, "Root"), Footnote());
        show = View("WeTypeShowView");
        Code(Part<object>(show, "Code"), "407193");
        Say(Part<object>(show, "Status"), _english ? "“DESKTOP-OFFICE-WORKSTATION-2026” asks to link" : "“DESKTOP-OFFICE-WORKSTATION-2026”请求关联");
        var allow = Part<System.Windows.Controls.Button>(show, "Action"); allow.Content = _english ? "Allow" : "允许"; allow.Visibility = Visibility.Visible;
        await Dialog("sync-wetype-allow", wetypeTitle, Modes(true), Part<FrameworkElement>(show, "Root"), Footnote());

        object?[] login = [null, null];
        var doubao = (FrameworkElement)window.GetType().GetMethod("DoubaoLoginView", Program.Any)!.Invoke(window, login)!;
        Say(login[0]!, _english ? "Waiting for you to sign in…" : "正在等待登录…");
        await Dialog("sync-doubao-waiting", _english ? "Sign in to Doubao" : "登录豆包", doubao);
        doubao = (FrameworkElement)window.GetType().GetMethod("DoubaoLoginView", Program.Any)!.Invoke(window, login)!;
        Say(login[0]!, _english ? "The sign-in window was closed." : "登录窗口已关闭。", true);
        ((UIElement)login[1]!).Visibility = Visibility.Visible;
        await Dialog("sync-doubao-retry", _english ? "Sign in to Doubao" : "登录豆包", doubao);

        var advanced = Program.Call(window, "DoubaoAdvanced", [])!;
        var listed = Part<System.Windows.Controls.StackPanel>(advanced, "List"); listed.Visibility = Visibility.Visible;
        Program.Call(window, "ShowDoubaoDevices", [typeof(System.Windows.Controls.StackPanel), typeof(IReadOnlyList<BrimDeck.Core.ClipboardSync.DoubaoDevice>)], listed,
            (IReadOnlyList<BrimDeck.Core.ClipboardSync.DoubaoDevice>)[new("1", "DESKTOP-BFFEHMI", false), new("2", "BrimDeck DESKTOP-G72GT45-OFFICE-WORKSTATION-2026-LONG-NAME", false),
                new("3", "Oppo Find X9 Pro", false), new("4", "MacBook Air (15-inch, M5)", false)]);
        await Dialog("sync-doubao-advanced", _english ? "Doubao IME" : "豆包输入法", Part<FrameworkElement>(advanced, "Root"));

        string lanTitle = _english ? "Pair another PC" : "配对另一台电脑";
        var lan = View("LanPairView");
        Code(Part<object>(lan, "Own"), "582046");
        await Dialog("sync-lan", lanTitle, Part<FrameworkElement>(lan, "Root"));
        lan = View("LanPairView");
        Code(Part<object>(lan, "Own"), "582046"); Code(Part<object>(lan, "Entry"), "913");
        Say(Part<object>(lan, "Status"), _english ? "The other PC was not found. Make sure it has this window open and both PCs are on the same network."
            : "没有找到另一台电脑。确认它也打开了这个窗口，并且两台电脑在同一网络。", true);
        await Dialog("sync-lan-not-found", lanTitle, Part<FrameworkElement>(lan, "Root"));
        lan = View("LanPairView");
        Code(Part<object>(lan, "Entry"), "913377");
        var note = Part<System.Windows.Controls.TextBlock>(lan, "OwnNote"); note.Text = _english ? "This PC is not on a local network" : "本机没有连接到局域网"; note.Visibility = Visibility.Visible;
        Say(Part<object>(lan, "Status"), _english ? "Several PCs were found. Choose the one to pair:" : "找到多台电脑，选择要配对的一台：");
        var devices = Part<System.Windows.Controls.StackPanel>(lan, "Devices"); devices.Visibility = Visibility.Visible;
        foreach (string device in new[] { "BrimDeck LAPTOP-7QK2M4 · 192.168.1.20", "BrimDeck DESKTOP-OFFICE-WORKSTATION-2026 · 192.168.1.131" })
            devices.Children.Add(new System.Windows.Controls.Button { Content = device, Style = (Style)window.FindResource("SettingsOutlineButton"),
                HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) });
        await Dialog("sync-lan-choose", lanTitle, Part<FrameworkElement>(lan, "Root"));
    }

    // The export and import windows (SettingsBackup.cs), each state drawn from invented data: what the PC has to export, a file with
    // displays this PC lacks, files that cannot be imported, and what is left to do after an import.
    private async Task ConfigBackupScene()
    {
        _settings.Theme = SettingsTheme.Dark;
        var window = new SettingsWindow(app);
        T Part<T>(object view, string name) => (T)view.GetType().GetProperty(name)!.GetValue(view)!;
        object Call(string name, Type[] types, params object?[] args) => Program.Call(window, name, types, args)!;
        void Say(object status, string text, bool error = true) => window.GetType().GetMethod("SetBackupStatus", Program.Any)!.Invoke(null, [status, text]);
        string Short(string name) => (string)window.GetType().GetMethod("ShortName", Program.Any)!.Invoke(null, [name])!;
        async Task Dialog(string name, string title, FrameworkElement content, double width)
        {
            var body = new System.Windows.Controls.StackPanel();
            body.Children.Add(content);
            var frame = (FrameworkElement)Call("SyncDialogFrame", [typeof(string), typeof(System.Windows.Controls.StackPanel), typeof(Action), typeof(FrameworkElement)], title, body, (Action)(() => { }), null);
            const double scale = 1.5;
            var host = new System.Windows.Controls.Border { Child = frame, Resources = window.Resources, Width = width };
            System.Windows.Documents.TextElement.SetFontFamily(host, window.FontFamily);
            TextOptions.SetTextFormattingMode(host, TextFormattingMode.Ideal);
            host.Measure(new Size(width, double.PositiveInfinity)); host.Arrange(new Rect(host.DesiredSize));
            await Settle();
            host.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)(width * scale), (int)Math.Ceiling(host.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(host); bitmap.Freeze();
            Write(bitmap, Path.Combine(output, name + ".png"));
            Console.WriteLine(name + " " + host.ActualHeight.ToString("0"));
            host.Child = null;
        }
        string exportTitle = _english ? "Export settings" : "导出配置", importTitle = _english ? "Import settings" : "导入配置";

        object Export(int themes, int sounds, int prices, int keys, bool scripts) => Call("BackupExportView", [typeof(int), typeof(int), typeof(int), typeof(int), typeof(bool)], themes, sounds, prices, keys, scripts);
        await Dialog("backup-export", exportTitle, Part<FrameworkElement>(Export(3, 4, 5, 4, true), "Root"), 420);
        var keyed = Export(3, 4, 5, 4, true);
        Part<System.Windows.Controls.CheckBox>(keyed, "Keys").IsChecked = true;
        await Dialog("backup-export-keys", exportTitle, Part<FrameworkElement>(keyed, "Root"), 420);
        await Dialog("backup-export-settings-only", exportTitle, Part<FrameworkElement>(Export(0, 0, 0, 0, false), "Root"), 420);
        var failed = Export(0, 0, 1, 1, false);
        Say(Part<object>(failed, "Status"), _english ? "The file could not be written there. Try another folder." : "无法写入这个位置，请换一个文件夹再试。", true);
        await Dialog("backup-export-error", exportTitle, Part<FrameworkElement>(failed, "Root"), 420);
        var exported = (FrameworkElement)Call("BackupExportedView", [typeof(string), typeof(Action)],
            _english ? @"D:\Users\Study\Documents\BrimDeck backups\BrimDeck-settings-2026-11-17-with-keys.brimbackup" : @"D:\Users\书房\Documents\BrimDeck 备份\BrimDeck-配置-2026-11-17-含密钥.brimbackup", null);
        await Dialog("backup-exported", exportTitle, exported, 420);

        // A file from another PC: three profiles, two rules, seven sources; two of its three displays are not here.
        var imported = new DeckSettings();
        imported.Normalize();
        var main = imported.CurrentProfile;
        imported.Profiles.Add(Profiles.Duplicate(imported, main, _english ? "Work" : "工作"));
        imported.Profiles.Add(Profiles.Duplicate(imported, main, _english ? "Games" : "游戏"));
        imported.DisplayMonitors = [new(@"\\?\DISPLAY#DEL40B6#OLD-A", "DELL U2720Q"), new(@"\\?\DISPLAY#BOE0A1C#OLD-B", _english ? "Built-in display" : "内置显示器"),
            new(@"\\?\DISPLAY#SAM7179#OLD-C", "Samsung Odyssey OLED G9 G95SC 49-inch Super Ultra-Wide")];
        imported.Display = DisplayPlacement.Chosen;
        imported.ProfileRules = [new ProfileRule { Name = "Code" }, new ProfileRule { Name = "Photoshop" }];
        imported.Apps = [.. new[] { ProviderId.Claude, ProviderId.Codex, ProviderId.Cursor, ProviderId.DeepSeek, ProviderId.OpenRouter, ProviderId.Kimi, ProviderId.Custom }
            .Select(id => new AppEntry { QuotaSource = id })];
        var theme = System.Text.Encoding.UTF8.GetBytes("{}");
        var themes = new Dictionary<string, byte[]> { ["dusk.json"] = theme, ["sea.json"] = theme, ["night/theme.json"] = theme };
        var prices = Enumerable.Range(1, 5).Select(i => new ModelPrice($"acme/model-{i}", new TokenPrices(0, 0, null, null, null), [])).ToList();
        var keys = imported.Apps.Skip(3).Take(4).ToDictionary(a => a.InstanceId, _ => "sk");
        imported.MailAccounts = [new() { Provider = "qq", Address = "zhang.wei@qq.com" }, new() { Provider = "outlook", Address = "wei.zhang@outlook.com" },
            new() { Provider = "", Address = "hr-notice@research-institute.example.edu.cn", Host = "imap.example.edu.cn" }];
        var sounds = new Dictionary<string, byte[]> { ["flash/bell.mp3"] = [1], ["flash/ding.wav"] = [1], ["stay/alarm.wav"] = [1], ["stay/ring.mp3"] = [1] };
        var manifest = new BackupManifest { Version = "1.3.2", Exported = new DateTimeOffset(2026, 11, 17, 21, 30, 0, TimeSpan.FromHours(8)), Computer = "DESKTOP-STUDY-7QK2M4" };
        var full = new BackupPackage(manifest, imported, themes, prices, keys, null) { Sounds = sounds };
        var here = new List<BackupDisplay> { new(@"\\?\DISPLAY#DEL40B6#NEW-1", _english ? "DELL U2720Q (2560×1440) · primary" : "DELL U2720Q (2560×1440) · 主显示器"),
            new(@"\\?\DISPLAY#GSM5B09#NEW-2", "LG ULTRAFINE (2560×1440)"), new(@"\\?\DISPLAY#SAM0F9A#NEW-3", Short("Samsung Odyssey OLED G9 G95SC 49-inch") + " (5120×1440)") };
        var missing = ConfigBackup.DisplaysToMatch(imported, here.Select(d => d.Id));
        var guesses = ConfigBackup.GuessDisplays(missing, [new(@"\\?\DISPLAY#DEL40B6#NEW-1", "DELL U2720Q"), new(@"\\?\DISPLAY#GSM5B09#NEW-2", "LG ULTRAFINE")], []);
        string[] wechat = [_english ? "WeChat" : "微信"], both = [.. wechat, _english ? "DingTalk" : "钉钉"];
        object Import(string file, BackupPackage package, IReadOnlyList<BackupDisplay> lacking, IReadOnlyList<string?> starts, bool agents = false, IReadOnlyList<string>? reading = null) => Call("BackupImportView",
            [typeof(string), typeof(BackupPackage), typeof(IReadOnlyList<BackupDisplay>), typeof(IReadOnlyList<BackupDisplay>), typeof(IReadOnlyList<string?>), typeof(bool), typeof(IReadOnlyList<string>)],
            file, package, lacking, here, starts, agents, reading);
        string fileName = ConfigBackup.FileName(new DateTime(2026, 11, 17), true);
        await Dialog("backup-import-displays", importTitle, Part<FrameworkElement>(Import(fileName, full, missing, guesses, true, wechat), "Root"), 460);
        var one = new List<BackupDisplay> { missing[1] };
        await Dialog("backup-import-one-display", importTitle, Part<FrameworkElement>(Import(fileName, full with { Themes = new Dictionary<string, byte[]>(), Prices = [], Sounds = new Dictionary<string, byte[]>() }, one, [null], reading: both), "Root"), 460);
        var plain = new BackupPackage(manifest, imported, new Dictionary<string, byte[]>(), [], new Dictionary<Guid, string>(), null);
        await Dialog("backup-import-plain", importTitle, Part<FrameworkElement>(Import(ConfigBackup.FileName(new DateTime(2026, 11, 17), false), plain, [], [], true, both), "Root"), 460);
        await Dialog("backup-import-plain-agents", importTitle, Part<FrameworkElement>(Import(ConfigBackup.FileName(new DateTime(2026, 11, 17), false), plain, [], [], true), "Root"), 460);
        // The backup made before an import carries the mailboxes' codes.
        var before = full with { Manifest = new BackupManifest { Version = "1.3.2", Exported = manifest.Exported, Computer = "DESKTOP-STUDY-7QK2M4", BeforeImport = true },
            Keys = keys.Concat(imported.MailAccounts.Take(2).Select(m => KeyValuePair.Create(m.Id, "code"))).ToDictionary() };
        await Dialog("backup-import-before-import", importTitle, Part<FrameworkElement>(Import(ConfigBackup.BackupName(new DateTime(2026, 11, 17, 21, 30, 0)), before, [], []), "Root"), 460);
        var stuck = Import(fileName, plain, [], []);
        Say(Part<object>(stuck, "Status"), _english ? "The current settings could not be backed up in the data folder, so nothing was imported. Check the data folder's permissions."
            : "无法在数据文件夹中备份当前配置，没有导入。请检查数据文件夹的权限。", true);
        await Dialog("backup-import-error", importTitle, Part<FrameworkElement>(stuck, "Root"), 460);

        string Problem(Exception ex) => (string)window.GetType().GetMethod("BackupProblemText", Program.Any)!.Invoke(null, [ex])!;
        FrameworkElement ProblemView(string file, string message)
        {
            var view = Call("BackupProblemView", [typeof(string), typeof(string)], file, message);
            return (FrameworkElement)view.GetType().GetField("Item1")!.GetValue(view)!;
        }
        await Dialog("backup-problem-damaged", importTitle, ProblemView("notes.zip", Problem(new BackupException(BackupProblem.NotBackup, null))), 460);
        await Dialog("backup-problem-newer", importTitle, ProblemView(fileName, Problem(new BackupException(BackupProblem.Newer, "1.4.0"))), 460);
        await Dialog("backup-problem-unreadable", importTitle, ProblemView(fileName, Problem(new IOException())), 460);

        string backupPath = Path.Combine(@"C:\Users\me\AppData\Local\BrimDeck\backups", ConfigBackup.BackupName(new DateTime(2026, 11, 17, 21, 42, 5)));
        var notes = ConfigBackup.Notes(["Samsung Odyssey OLED G9 G95SC 49-inch Super Ultra-Wide"],
            ["Logitech G Pro X Superlight 2", "AirPods Pro", _english ? "Xbox Wireless Controller" : "Xbox 无线控制器"],
            ["WorkBuddy", _english ? "Xiaomi MiMo Desktop subscription" : "Xiaomi MiMo 桌面订阅"],
            ["DeepSeek", "OpenRouter", _english ? "Office gateway" : "公司网关"],
            ["zhang.wei.personal.mailbox@qq.com", "wei.zhang@outlook.com", "hr-notice@research-institute.example.edu.cn"],
            [_english ? "WeType" : "微信输入法", _english ? "Local network" : "局域网"],
            ["Claude Code", "Codex", "Cursor", "Gemini CLI", "Qoder", "WorkBuddy", "OpenCode"], both,
            [_english ? "Chime.mp3" : "清脆铃声.mp3", _english ? "Five minutes before the meeting (2).wav" : "会议开始前五分钟提醒 (2).wav"]);
        notes.Insert(0, ConfigBackup.ThemesNotWritten);
        Task Done(string name, IReadOnlyList<ImportNote> list) => Dialog(name, _english ? "Import complete" : "导入完成",
            (FrameworkElement)Call("BackupDoneView", [typeof(string), typeof(IReadOnlyList<ImportNote>), typeof(Action)], backupPath, list, null), 460);
        await Done("backup-done-notes", notes);
        await Done("backup-done-some", ConfigBackup.Notes([], [], [], ["DeepSeek"], [], [], [], [], []));
        await Done("backup-done-new", ConfigBackup.Notes([], [], [], [], ["zhang.wei@qq.com"], [], ["Claude Code", "Codex"], wechat, []));
        await Done("backup-done-clean", []);
        try { window.Close(); } catch (ArgumentOutOfRangeException) { }
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T match) yield return match;
            foreach (var deeper in Descendants<T>(child)) yield return deeper;
        }
    }

    private async Task SettingsPage(string name, int page, double height = 640, bool tips = false, Action<SettingsWindow>? prepare = null, double width = 960, SettingsTheme theme = SettingsTheme.Dark, double scale = 1.5, bool setDpi = false, Action<DependencyObject>? shown = null)
    {
        _settings.Theme = theme;
        var window = new SettingsWindow(app);
        prepare?.Invoke(window);
        window.ShowPage(page);
        var root = window.RootVisual;
        var resources = window.Resources;
        window.Content = null;
        root.Resources = resources;
        if (setDpi) VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
        TextOptions.SetTextFormattingMode(root, TextFormattingMode.Ideal);
        root.Measure(new Size(width, height)); root.Arrange(new Rect(0, 0, width, height));
        await Settle();
        if (shown is not null) { shown(root); root.UpdateLayout(); await Settle(); }
        root.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)(width * scale), (int)(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(root); bitmap.Freeze();
        Write(bitmap, Path.Combine(output, name + ".png"));
        Console.WriteLine(name);
        if (tips) HelpTips(root, name);
        // Closing saves the settings into the profile in use; the invented settings hold none, and nothing here is to be saved.
        try { window.Close(); } catch (ArgumentOutOfRangeException) { }
    }

    // The descriptions behind a page's info marks, each as its tooltip lays it out (the font, the width its text is given, the
    // line height), without opening one: where a line breaks shows only there. Outside the window a tooltip takes the panel's
    // colors, not the settings'; its layout is the same.
    private void HelpTips(DependencyObject root, string name)
    {
        const double scale = 3;
        var marks = new List<FrameworkElement>();
        void Walk(DependencyObject parent)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is FrameworkElement { ToolTip: System.Windows.Controls.ToolTip { Content: System.Windows.Controls.TextBlock } } mark) marks.Add(mark);
                Walk(child);
            }
        }
        Walk(root);
        for (int i = 0; i < marks.Count; i++)
        {
            var tip = (System.Windows.Controls.ToolTip)marks[i].ToolTip;
            tip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            tip.Arrange(new Rect(tip.DesiredSize)); tip.UpdateLayout();
            if (tip.ActualWidth < 1 || tip.ActualHeight < 1) continue;
            var picture = new RenderTargetBitmap((int)Math.Ceiling(tip.ActualWidth * scale), (int)Math.Ceiling(tip.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            picture.Render(tip); picture.Freeze();
            Write(picture, Path.Combine(output, $"{name}-tip-{i + 1}.png"));
        }
    }

    private object Point(object? element)
    {
        var target = (FrameworkElement)element!;
        var point = target.TranslatePoint(new Point(target.ActualWidth / 2, target.ActualHeight / 2), _stage);
        return new { x = point.X, y = point.Y };
    }

    private object Bounds()
    {
        var island = (FrameworkElement)_deck.FindName("Island")!;
        var point = island.TranslatePoint(new Point(0, 0), _stage);
        return new { x = point.X, y = point.Y, width = island.ActualWidth, height = island.ActualHeight };
    }

    // Captures the given length of the clip, one frame each 1/fps of it. While the hero records, the panel's animations run on
    // the clip's time (AnimationTime), so each frame shows the moment it stands for however long a frame takes to capture.
    private async Task Record(double seconds, double scale, double fps = 30)
    {
        double start = _clock;
        int count = (int)Math.Round(seconds * fps);
        for (int i = 0; i < count; i++)
        {
            double time = start + i / fps;
            await _time!.At(time);
            Equalizer(time);
            _onFrame?.Invoke(time);
            // The panel's labels draw their text again once their layout has rested a while (BrowserLabel's SettledLayout),
            // which the moving bars of each frame never let happen: those still to be drawn are drawn now, so no frame
            // holds a label's text drawn where it stood before.
            RefreshLabels.Invoke(null, [_stage, 0d]);
            _frames.Add(new Frame(Capture(scale), time));
        }
        _clock = start + seconds;
        await _time!.At(_clock);
    }

    // The frame around the part under the pointer (DefaultDeckPage.Hover, MainWindow.Hover.cs): for each part of the collapsed row,
    // found by walking along the surface as the pointer would, the frame the panel draws around it, on the notch at each edge and on
    // the capsule, in the dark and the light look. For checking, not for the README.
    private async Task HoverFrames()
    {
        const double scale = 3;
        Program.SetProperty(app, "Exiting", true);
        bool animations = _settings.Animations;
        _settings.Animations = false;
        var snapshot = MonitorSample();
        var use = Type.GetType("BrimDeck.PanelTheme, BrimDeck")!.GetMethod("Use", Program.Any)!;
        // A window beside the panel on this computer must not turn it into the line (DeckSettings.Occupied).
        var occupied = _settings.Occupied; _settings.Occupied = WindowBehavior.Normal;
        _settings.DefaultPage = DefaultDeckPage.Hover; _settings.MusicText = CompactMusicText.Title;
        _settings.NotchMonitor = true; _settings.CapsuleMonitor = true; _settings.NotchTransfer = true; _settings.CapsuleTransfer = true;
        _settings.NotchClock = true; _settings.CapsuleClock = true; _settings.NotchDevices = true;
        _settings.CompactReadings = CompactMonitor.Readings(CompactMonitorMode.Custom, CompactMonitorItems.Cpu | CompactMonitorItems.Memory);
        _deck.SetExpanded(false, true);
        foreach (var look in new[] { PanelThemes.Dark, PanelThemes.Light, PanelThemes.PixelBlocks, PanelThemes.IslandHoliday2, PanelThemes.Demo })
        foreach (var (style, edge) in new[] { (CompactStyle.Notch, ScreenEdge.Top), (CompactStyle.Capsule, ScreenEdge.Top), (CompactStyle.Notch, ScreenEdge.Left), (CompactStyle.Notch, ScreenEdge.Bottom), (CompactStyle.Notch, ScreenEdge.Right) })
        {
            if (look != PanelThemes.Dark && edge is ScreenEdge.Bottom or ScreenEdge.Right) continue;
            if (look != PanelThemes.Dark && look != PanelThemes.Light && edge == ScreenEdge.Left) continue;
            _settings.PanelTheme = look; use.Invoke(null, [_settings, false, false]);
            _settings.Style = style; _settings.NotchEdge = edge; Refresh();
            await Settle(); Program.Call(_deck, "MonitorUpdated", [typeof(MonitorSnapshot)], snapshot); await Settle();
            var surface = (Rect)Program.Call(_deck, "SurfaceOnStage", [])!;
            string name = $"hover-{look}-{style.ToString().ToLowerInvariant()}-{edge.ToString().ToLowerInvariant()}";
            Program.Call(_deck, "HideHoverFrame", []);
            await Save(name + "-0-none", scale);
            object? last = null; int shot = 0;
            for (double along = surface.Left - 10; along <= surface.Right + 10; along += 1)
            {
                var found = Program.Call(_deck, "HoverPartAt", [typeof(double)], along);
                if (found is null) continue;
                var elements = found.GetType().GetField("Item1")!.GetValue(found)!;
                var part = found.GetType().GetField("Item2")!.GetValue(found)!;
                if (Equals(part, last)) continue;
                last = part;
                Console.WriteLine($"{name}: from {along - surface.Left:0} DIP along, {part}");
                Program.Call(_deck, "HideHoverFrame", []);
                if (part.GetType().GetProperty("Page")!.GetValue(part) is null) continue;
                Program.Call(_deck, "ShowHoverFrame", [elements.GetType()], elements);
                await Save($"{name}-{++shot}", scale);
            }
            Program.Call(_deck, "HideHoverFrame", []);
        }
        _settings.PanelTheme = PanelThemes.Dark; use.Invoke(null, [_settings, false, false]);
        _settings.Style = CompactStyle.Notch; _settings.NotchEdge = ScreenEdge.Top; _settings.DefaultPage = DefaultDeckPage.Last;
        _settings.Occupied = occupied; _settings.Animations = animations; Refresh();
        Program.SetProperty(app, "Exiting", false);
        await Settle();
    }

    private void Refresh() { _deck.ApplySettings(); Program.Call(_deck, "RenderCompact", []); }

    // The places are written out too, in DIPs from the monitor's corner: the line's, and the capsule's on the screen.
    private async Task LineCapsule()
    {
        const double scale = 1;
        bool animations = _settings.Animations;
        var style = _settings.Style;
        _settings.Animations = false; _settings.Style = CompactStyle.Line;
        string Place()
        {
            var shape = (CollapsedShape)Program.GetProperty(_deck, "Collapsed")!;
            var frame = (EdgeFrame)Program.Field(_deck, "_frame")!;
            var r = frame.ToScreen(shape.Surface);
            return $"{shape.Style} on {frame.Edge}: {r.X:0.#},{r.Y:0.#} {r.Width:0.#}x{r.Height:0.#}";
        }
        foreach (var opens in new[] { IndicatorOpens.Capsule, IndicatorOpens.Notch })
        foreach (var edge in new[] { ScreenEdge.Top, ScreenEdge.Bottom, ScreenEdge.Left, ScreenEdge.Right })
        {
            _settings.LineOpens = opens;
            string name = $"line-{opens.ToString().ToLowerInvariant()}-{edge.ToString().ToLowerInvariant()}";
            _settings.LineEdge = edge; Refresh();
            await Settle(); await Settle();
            Console.WriteLine($"{opens} {edge} line: {Place()}");
            await Save(name + "-1-line", scale);
            // Without pointer tracking here, the line that turned back on the last edge would rest until the pointer left it.
            Program.Call(Program.Field(_deck, "_peek")!, "Reset", []);
            Program.Call(_deck, "BeginPeek", []);
            await Settle(); await Settle();
            Console.WriteLine($"{opens} {edge} capsule: {Place()}, active {Program.GetProperty(_deck, "IslandFromLine")}");
            await Save(name + "-2-capsule", scale);
            _deck.SetExpanded(true, true);
            await Settle(); await Settle();
            Console.WriteLine($"{opens} {edge} panel: {Place()}");
            await Save(name + "-3-panel", scale);
            _deck.SetExpanded(false, true);
            await Settle(); await Settle(); await Settle();
            Console.WriteLine($"{opens} {edge} closed: {Place()}, active {Program.GetProperty(_deck, "IslandFromLine")}");
            await Save(name + "-4-closed", scale);
        }
        _settings.LineEdge = ScreenEdge.Top; _settings.LineOpens = IndicatorOpens.Panel; _settings.Style = style; _settings.Animations = animations;
        Refresh(); await Settle();
    }
    private void SelectPage(DeckPage page) => Program.Call(_deck, "SelectPage", [typeof(DeckPage), typeof(bool)], page, false);

    private void SetSyncRing(double fraction)
    {
        // The window never loads here, so ApplySettings stops the timer; the ring is shown only while it runs.
        ((DispatcherTimer)Program.Field(_deck, "_refresh")!).Start();
        Program.SetField(_deck, "_syncCycleStart", DateTime.UtcNow.AddSeconds(-60 * fraction));
        Program.Call(_deck, "RenderSyncButton", []);
    }

    // Equalizer bars follow an invented signal that flows from left to right, 75 ms per bar, like the real ones.
    private void Equalizer(double time)
    {
        static double Signal(double t) => Math.Clamp(.52 + .22 * Math.Sin(t * 7.1) + .16 * Math.Sin(t * 12.7 + 1.3) + .12 * Math.Sin(t * 3.3 + .4)
            + .25 * Math.Pow(Math.Max(0, Math.Sin(t * Math.PI * 2 * 1.05)), 12), .08, 1);
        foreach (var name in new[] { "_musicEqualizer", "_compactEqualizer" })
        {
            if (Program.Field(_deck, name) is not { } equalizer) continue;
            var levels = (double[])Program.Field(equalizer, "_levels")!;
            for (int i = 0; i < levels.Length; i++) levels[i] = Signal(time - i * .075);
            Program.SetProperty(equalizer, "Playing", true);
            Program.Call(equalizer, "Redraw", [typeof(bool)], true);
        }
    }

    private BitmapSource Capture(double scale)
    {
        UseScale(scale);
        _stage.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(_stage.ActualWidth * scale), (int)Math.Ceiling(_stage.ActualHeight * scale),
            96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(_stage); bitmap.Freeze();
        return bitmap;
    }

    // The panel draws its text as pictures on the screen's pixels (BrowserLabel, CompactText). Captured at a larger scale than
    // the window's own, those pictures were enlarged, jagged and with ClearType's colored edges: the window is given the scale it
    // is captured at, so its text is drawn on the picture's pixels.
    private double _windowScale = 1;
    private void UseScale(double scale)
    {
        // VisualTreeHelper.SetRootDpi reaches only what the window holds when it is called: a part built after it (a page
        // built again, the devices page's drawing) keeps the screen's scale and draws its text for it, blurred when enlarged.
        // Each capture checks, and gives the scale again when any part lacks it; going by way of another scale makes WPF tell
        // every part, which a call with the scale it already has would not. The window's own DpiChanged handler, which would
        // build the panel again, is removed at the start (RunAsync).
        if (Math.Abs(scale - _windowScale) < .001 && Scaled(_stage, scale)) return;
        _windowScale = scale;
        VisualTreeHelper.SetRootDpi(_deck, new DpiScale(scale + .01, scale + .01));
        VisualTreeHelper.SetRootDpi(_deck, new DpiScale(scale, scale));
        // What draws itself for the scale it is drawn at (the monitor page's figures, MonitorDraw.PixelsPerDip) is drawn again:
        // most such parts have no OnDpiChanged, and kept the text they had laid out for the screen's scale.
        Redraw(_stage);
        _stage.UpdateLayout();
        RefreshLabels.Invoke(null, [_stage, 0d]);

        static bool Scaled(DependencyObject parent, double scale)
        {
            if (parent is Visual visual && Math.Abs(VisualTreeHelper.GetDpi(visual).DpiScaleX - scale) > .001) return false;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++) if (!Scaled(VisualTreeHelper.GetChild(parent, i), scale)) return false;
            return true;
        }
        static void Redraw(DependencyObject parent)
        {
            if (parent is UIElement element) element.InvalidateVisual();
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++) Redraw(VisualTreeHelper.GetChild(parent, i));
        }
    }

    // The equalizer is set just before the capture; the panel's own tick would otherwise bring the bars to rest.
    private async Task Save(string name, double scale, double equalizer = 1.3)
    {
        UseScale(scale);
        await Settle();
        Equalizer(equalizer);
        Write(Capture(scale), Path.Combine(output, name + ".png"));
        Console.WriteLine(name);
    }

    // The word that follows the pointer while files are dragged out (DragHint), each word it can say in the window itself. A
    // window comes out no smaller than Windows lets one be, which a picture of the frame alone does not show: the window is opened
    // fully transparent for the moment its layout takes, and the picture shows all of it, outlined, with the frame as it lies in it.
    // The sizes are written out as well.
    private async Task DragHints()
    {
        var look = Type.GetType("BrimDeck.PanelTheme, BrimDeck")!.GetProperty("Main", Program.Any)!.GetValue(null);
        var type = Type.GetType("BrimDeck.DragHint, BrimDeck")!;
        const double scale = 3, gap = 16;
        var shots = new List<(BitmapSource Picture, Size Window)>();
        foreach (var word in new[] { Loc.T("复制", "Copy"), Loc.T("移动", "Move"), Loc.T("链接", "Link") })
        {
            var window = (Window)Activator.CreateInstance(type, Program.Any, null, [look], null)!;
            window.Opacity = 0;
            type.GetMethod("Say", Program.Any)!.Invoke(window, [word]);
            await Settle();
            var frame = (FrameworkElement)window.Content;
            var picture = new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth * scale), (int)Math.Ceiling(window.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            picture.Render(frame); picture.Freeze();
            shots.Add((picture, new Size(window.ActualWidth, window.ActualHeight)));
            Console.WriteLine($"drag-hint {word}: window {window.ActualWidth:0.#} x {window.ActualHeight:0.#}, frame {frame.ActualWidth:0.#} x {frame.ActualHeight:0.#}");
            window.Close();
        }
        double width = shots.Sum(shot => shot.Window.Width + gap) + gap, height = shots.Max(shot => shot.Window.Height) + 2 * gap;
        var sheet = new DrawingVisual();
        using (var context = sheet.RenderOpen())
        {
            context.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x6A, 0x70, 0x7A)), null, new Rect(0, 0, width, height));
            double x = gap;
            foreach (var (picture, size) in shots)
            {
                var box = new Rect(x, gap, size.Width, size.Height);
                context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)), 1) { DashStyle = DashStyles.Dash }, box);
                context.DrawImage(picture, box);
                x += size.Width + gap;
            }
        }
        var bitmap = new RenderTargetBitmap((int)(width * scale), (int)(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(sheet); bitmap.Freeze();
        Write(bitmap, Path.Combine(output, "drag-hint.png"));
    }

    private static void Write(BitmapSource image, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0)));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    // Lets layout, bindings and the first render pass finish.
    private static async Task Settle()
    {
        for (int i = 0; i < 3; i++) await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        await Task.Delay(120);
        // The files' icons and the clipboard's thumbnails are read on other threads; the picture waits for them.
        for (int i = 0; i < 400 && (int)Pending.GetValue(null)! + (int)Reading.GetValue(null)! > 0; i++) await Task.Delay(15);
        for (int i = 0; i < 3; i++) await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }
    private static readonly MethodInfo RefreshLabels = Type.GetType("BrimDeck.BrowserLabel, BrimDeck")!.GetMethod("RefreshClipped", Program.Any)!;
    private static readonly PropertyInfo Pending = Type.GetType("BrimDeck.ShelfFiles, BrimDeck")!.GetProperty("Pending", Program.Any)!,
        Reading = Type.GetType("BrimDeck.ShelfService, BrimDeck")!.GetProperty("Reading", Program.Any)!;
}
