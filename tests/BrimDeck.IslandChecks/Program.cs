using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.Native;

// The notice window's warm-up on the real IslandNotice (IslandNotice.Prepare shows the window once, far off screen and transparent,
// a few seconds after the panel starts, before any island has been laid out). The App and the MainWindow are not started (their
// constructors read the user's settings, accounts and monitors); the window needs only the App's settings and notice icons and the
// MainWindow's default collapsed shape, so those are stood in for.
//   exit code 0: the warm-up neither throws nor leaves the window shown; 1: it does (the first failure is printed).
internal static class Checks
{
    [STAThread]
    private static int Main(string[] args)
    {
        PixelClip.Register();
        // "line [folder]": the collapsed row's midline and baseline, measured on its parts drawn offscreen (CompactLineChecks).
        // "--share k/n" takes every n-th combination of language, scale and size from the k-th on, so several processes can share
        // the work.
        if (args is ["line", .. var lineArgs])
        {
            int at = Array.IndexOf(lineArgs, "--share");
            var share = at >= 0 && at + 1 < lineArgs.Length && lineArgs[at + 1].Split('/') is [var index, var of] ? (int.Parse(index), int.Parse(of)) : (0, 1);
            return CompactLineChecks.Run(lineArgs.Where((_, i) => at < 0 || i != at && i != at + 1).FirstOrDefault(), share);
        }
        // "bolt [folder]": only the part of "line" that holds the pixel theme's power bolt off its figure.
        if (args is ["bolt", ..]) return CompactLineChecks.RunBolt(args.ElementAtOrDefault(1));
        if (args is ["toasts"]) { WindowsToastChecks.Run(); return 0; }
        if (args is ["clipboard"]) return ClipboardChecks.Run();
        if (args is ["picker"]) return PickerMarkChecks.Run();
        // "rings": the round marks' circles and faces at their middles (RoundMarkChecks).
        if (args is ["rings", ..]) return RoundMarkChecks.Run(args.Length > 1 ? args[1] : null);
        if (args is ["weather-preview", ..]) return WeatherPreviewChecks.Run(args.Length > 1 ? args[1] : null);
        if (args is ["theme-interaction"]) return ThemeInteractionChecks.Run();
        if (args is ["theme-interaction-editor"]) return ThemeInteractionChecks.Editor();
        // "placement": a DirectWrite text is drawn again when a parent moves it to a new device-pixel phase (TextPlacementChecks).
        if (args is ["placement"]) return TextPlacementChecks.Run();
        // "font-faces": text is drawn in the weight it is laid out in, also from a variable font (FontFaceChecks).
        if (args is ["font-faces"]) return FontFaceChecks.Run();
        if (args is ["monitor-grid", ..]) return MonitorGridChecks.Run(args.ElementAtOrDefault(1));
        // "clips": compare layout and pixel clips off screen, including scroll viewports.
        if (args is ["clips"]) return PixelClipChecks.Run();
        // "handover": frame-by-frame live page handover, staged BrowserLabel painting, glow continuity and compact shadow/clock checks.
        if (args is ["handover"]) return HandoverAndTextChecks.Run();
        // "outline": off-screen pixel comparison of IslandBorder with AlwaysOutlineClip = true vs false.
        if (args is ["outline"]) return IslandOutlineChecks.Run();
        if (args is ["settings-lines", ..]) return SettingsLineChecks.Run(args.Length > 1 ? args[1] : null);
        if (args is ["data-access"]) return DataFolderAccessChecks.Run();
        if (args is ["settings-switches"]) return SettingsSwitchChecks.Run();
        // "agent-icons": the copies of the icons coding agents' reports name (AgentIconChecks), and the time their rings are at (AgentTurnChecks).
        if (args is ["agent-icons"]) return Math.Max(AgentIconChecks.Run(), AgentTurnChecks.Run());
        if (args is ["music-launchers"]) return MusicLauncherChecks.Run();
        // "wheel": a list that glides with the wheel and follows a touchpad (WheelGlideChecks).
        if (args is ["wheel"]) return WheelGlideChecks.Run();
        try
        {
            CheckMoveContext();
            if (MainWindow.CompactHostWidth(1000, 1920, 1920, false, 0) != 1120 ||
                MainWindow.CompactHostWidth(1056, 1920, 1120, true, 0) != 1120 ||
                MainWindow.CompactHostWidth(1056.1, 1920, 1120, true, 0) != 1177 ||
                MainWindow.CompactHostWidth(920, 1920, 1120, true, 0) != 1120 ||
                MainWindow.CompactHostWidth(910, 1920, 1120, true, 0) != 1030 ||
                MainWindow.CompactHostWidth(1910, 1920, 1120, true, 0) != 1920 ||
                MainWindow.CompactHostWidth(900, 1920, 1120, true, 1) != 1920)
                return Fail("lyric changes should reuse the host without clipping the island or its shadow");
            var quotaApp = new AppEntry { QuotaSource = ProviderId.Codex };
            var metric = new UsageMetric(MetricKind.Percent, "week") { Percent = 20 };
            var prior = new ProviderSnapshot(ProviderId.Codex) { Metrics = [metric] };
            var fresh = new ProviderSnapshot(ProviderId.Codex) { Metrics = [metric with { }], UsageNote = "updated" };
            if (MainWindow.CompactQuotasChanged([quotaApp], [prior], [fresh]))
                return Fail("a usage-only refresh should keep the compact row");
            fresh.Metrics = [metric with { Percent = 25 }];
            if (!MainWindow.CompactQuotasChanged([quotaApp], [prior], [fresh]))
                return Fail("a changed quota should redraw the compact row");
            fresh.Metrics = [metric];
            prior.LastSeenAt = DateTimeOffset.UtcNow;
            if (!MainWindow.CompactQuotasChanged([quotaApp], [prior], [fresh]))
                return Fail("an identical fresh reading should replace a dimmed restored quota");
            var shift = new TranslateTransform { X = 4 };
            if (!MainWindow.AtAnimationTarget(shift, TranslateTransform.XProperty, 4d) || shift.HasAnimatedProperties)
                return Fail("a settled surface should need no animation clock");
            if (MainWindow.AtAnimationTarget(shift, TranslateTransform.XProperty, 12d))
                return Fail("a changed surface should animate");
            var delayed = new DoubleAnimation(4, 12, TimeSpan.FromSeconds(1)) { BeginTime = TimeSpan.FromSeconds(1) };
            shift.BeginAnimation(TranslateTransform.XProperty, delayed);
            if (!MainWindow.AtAnimationTarget(shift, TranslateTransform.XProperty, 4d) || shift.HasAnimatedProperties || shift.X != 4)
                return Fail("reversing before an animation starts should detach the old clock at the requested position");
            Console.WriteLine("PASS: settled, changed and reversing animation targets");

            var app = (App)RuntimeHelpers.GetUninitializedObject(typeof(App));
            Set(app, "Settings", new DeckSettings());
            var center = (NoticeCenter)RuntimeHelpers.GetUninitializedObject(typeof(NoticeCenter));
            Set(center, "Icons", new NoticeIcons(Dispatcher.CurrentDispatcher, _ => Task.FromResult<byte[]?>(null), _ => false));
            Set(app, "Notices", center);
            var deck = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
            const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(MainWindow).GetField("_app", instance)!.SetValue(deck, app);
            var window = new IslandNotice(deck, app);
            try { window.Prepare(); }
            catch (Exception ex) { return Fail($"warm-up threw {ex.GetType().Name}: {ex.Message}{Environment.NewLine}{ex.StackTrace}"); }
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, () => { });
            if (window.IsVisible) return Fail("warm-up left the notice window shown");
            if (window.Covering) return Fail("warm-up left the notice window covering the island");
            Console.WriteLine("PASS: the notice window warms up without throwing and ends hidden");
            // Present stores the item before the initial fade finishes. An icon or a replacement message
            // can arrive during that fade, while Begin has not yet supplied the island's shape.
            var pendingItem = typeof(IslandNotice).GetField("_item", instance)!;
            AttentionItem Pending(string title) => new()
            {
                Lane = "test", Kind = AttentionKind.Notice, Key = "pending",
                Payload = new Notice { Title = title, IconRef = "test-icon", Picture = "test-picture" }
            };
            pendingItem.SetValue(window, Pending("first"));
            var iconLoaded = typeof(IslandNotice).GetMethod("IconLoaded", instance)!;
            iconLoaded.Invoke(window, ["test-icon"]);
            iconLoaded.Invoke(window, ["test-picture"]);
            var updated = Pending("updated");
            window.Update(updated);
            if (!ReferenceEquals(window.Item, updated) || window.IsVisible) return Fail("an early update must wait for the first notice layout");
            pendingItem.SetValue(window, null);
            Console.WriteLine("PASS: icons, pictures and updates before the first notice layout");
            // Prepare skips effects until the first layout has supplied a shape.
            var monitor = new DipRect(0, 0, 1920, 1080);
            var shape = CollapsedGeometry.Resolve(app.Settings, CompactStyle.Capsule, monitor, monitor);
            typeof(IslandNotice).GetField("_shape", instance)!.SetValue(window, shape);
            var rest = new System.Windows.Rect(0, 0, shape.Surface.Width, shape.Surface.Height);
            typeof(IslandNotice).GetField("_island", instance)!.SetValue(window, rest);
            var scale = typeof(IslandNotice).GetField("_k", instance)!;
            scale.SetValue(window, 1d);
            window.Prepare();
            var lights = ((System.Windows.Controls.Panel)window.Content).Children.OfType<System.Windows.Controls.Canvas>()
                .SelectMany(layer => layer.Children.OfType<System.Windows.FrameworkElement>())
                .Where(layer => layer.Effect is System.Windows.Media.Effects.BlurEffect).ToArray();
            if (lights.Length != 5) return Fail("expected five notification light and shade effects");
            var effects = lights.Select(layer => layer.Effect).ToArray();
            window.Prepare();
            if (!lights.Select(layer => layer.Effect).SequenceEqual(effects))
                return Fail("preparing the same surface replaced its blur effects");
            scale.SetValue(window, (double)scale.GetValue(window)! + 1);
            window.Prepare();
            if (lights.Where((layer, i) => ReferenceEquals(layer.Effect, effects[i])).Any())
                return Fail("changing the notification design scale retained an old blur radius");
            Console.WriteLine("PASS: the notice window reuses its effects until the surface scale changes");
            // The spring steps the clip before the first nonzero opacity. The returning row must
            // already fit the moving edges on that frame and keep its natural width throughout.
            typeof(IslandNotice).GetField("_restIsland", instance)!.SetValue(window, rest);
            typeof(IslandNotice).GetField("_cx", instance)!.SetValue(window, rest.Width / 2);
            var picture = new System.Windows.Media.Imaging.RenderTargetBitmap((int)rest.Width, (int)rest.Height, 96, 96, PixelFormats.Pbgra32);
            typeof(IslandNotice).GetMethod("ShowIslandPicture", instance)!.Invoke(window, [picture]);
            var row = (System.Windows.Controls.Image)typeof(IslandNotice).GetField("_returnImage", instance)!.GetValue(window)!;
            row.Opacity = 0;
            var clip = typeof(IslandNotice).GetMethod("UpdateReboundClips", instance)!;
            clip.Invoke(window, [rest.Width / 2]);
            if (PixelClip.GetWindow(row) is not RectangleGeometry cut || cut.Rect.Width > rest.Width / 2 || cut.Rect.Width <= 0
                || Math.Abs(cut.Rect.Left + cut.Rect.Right - rest.Width) > .001 || row.Width != rest.Width)
                return Fail("the first visible return frame must clip the centred row without scaling it");
            row.Opacity = 1;
            clip.Invoke(window, [rest.Width]);
            if (PixelClip.GetWindow(row) is not null || row.Width != rest.Width) return Fail("the settled row must be fully visible");
            Console.WriteLine("PASS: the returning row keeps its width and is clipped from the first fade frame until it fits");
            CheckNoticeGap(window, deck, shape);
            NoticeRenderingChecks.CheckBackdrop(window, deck, shape);
            window.Close();
            CheckLyricResize();
            CheckMotionHandoff();
            WindowsToastChecks.Run();
            NoticeRenderingChecks.Run();
            CheckBinaryRows();
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static void CheckMoveContext()
    {
        bool moving = true;
        int reads = 0, orders = 0;
        // No real window belongs to monitor zero. After the move, the first poll must see the desktop.
        using var host = new WindowsHost(() => IntPtr.Zero, () => IntPtr.Zero, () => null,
            backgroundWindows: () => false, occupiedArea: () => { reads++; return null; })
        { HoldContext = () => moving };
        host.OrderChecked += () => orders++;
        foreach (var context in new[] { ScreenContext.Occupied, ScreenContext.Borderless })
        {
            Set(host, "Current", context);
            host.Poll();
            if (host.DetectNow() != context || reads != 0)
                throw new InvalidOperationException("a timer or dock change rechecked window rules during a move");
        }
        if (orders != 2) throw new InvalidOperationException("a move stopped the window order watch");
        moving = false;
        host.Poll();
        if (host.Current != ScreenContext.Desktop || reads != 1)
            throw new InvalidOperationException("the final position was not checked after a move");
        Console.WriteLine("PASS: moves hold overlap and full-screen rules until the final position");
    }

    private static void CheckBinaryRows()
    {
        // An empty SQLite file is enough for a read-only SELECT of literal values.
        var path = System.IO.Path.GetTempFileName();
        try
        {
            var desktop = new BrimDeck.Native.DesktopSources();
            var rows = new List<string>();
            bool read = desktop.ReadBlobs(path, "SELECT X'00FF01' UNION ALL SELECT X'' UNION ALL SELECT X'FE00'",
                bytes => rows.Add(Convert.ToHexString(bytes)));
            if (!read || !rows.SequenceEqual(["00FF01", "", "FE00"]) ||
                desktop.ReadBlobs(path, "SELECT missing FROM missing_table", _ => throw new InvalidOperationException()))
                throw new InvalidOperationException("Binary usage metadata did not survive the SQLite row boundary.");
            Console.WriteLine("PASS: SQLite delivers binary usage rows intact and reports failed reads");
        }
        finally { System.IO.File.Delete(path); }
    }

    private static void CheckNoticeGap(IslandNotice window, MainWindow deck, CollapsedShape shape)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        void SetField(string name, object value) => typeof(IslandNotice).GetField(name, flags)!.SetValue(window, value);
        var gap = typeof(IslandNotice).GetMethod("InHoverGap", flags)!;
        bool Inside(double x, double y) => (bool)gap.Invoke(window, [new System.Windows.Point(x, y)])!;
        void Place(double top)
        {
            var capsule = shape with { Surface = new DipRect(100, top, 400, 32) };
            Set(deck, "Collapsed", capsule);
            SetField("_shape", capsule);
            SetField("_stageRect", new System.Windows.Rect(80, 0, 440, 64));
            SetField("_restIsland", new System.Windows.Rect(20, top, 400, 32));
            SetField("_island", new System.Windows.Rect(20, top, 400, 32));
        }
        Place(5);
        if (!Inside(40, 0) || !Inside(220, 4) || Inside(220, 5) || Inside(220, -1))
            throw new InvalidOperationException("the notice should bridge exactly the capsule's gap");
        SetField("_reboundUsed", true);
        SetField("_cx", 220d);
        SetField("_drawnWidth", 120d);
        if (Inside(40, 0) || !Inside(160, 0) || !Inside(279, 4) || Inside(280, 0))
            throw new InvalidOperationException("the hover gap must follow the live rebound width");
        Place(CollapsedHover.BridgeMaxGap + 1);
        if (Inside(220, 4)) throw new InvalidOperationException("a lowered notice should leave the gap alone");
        Console.WriteLine("PASS: the notice bridges the capsule gap only across its current width");
    }

    private static void CheckLyricResize()
    {
        var duration = TimeSpan.FromMilliseconds(200);
        // At the display's pace (Balanced, Smooth) the parts are ordinary animations.
        var free = new TranslateTransform();
        new CompactResize(200, 0).Add(free, TranslateTransform.XProperty, new DoubleAnimation(40, 0, duration));
        if (!free.HasAnimatedProperties)
            throw new InvalidOperationException("a resize at the display's pace should run as a plain animation");
        free.BeginAnimation(TranslateTransform.XProperty, null);

        // On the row clock (Saver) the parts take their first step together, with the new line.
        var move = new CompactResize(200, 30);
        var shift = new TranslateTransform();
        var clip = new RectangleGeometry(new System.Windows.Rect(0, 0, 80, 20));
        var open = new RectAnimation(clip.Rect, new System.Windows.Rect(0, 0, 160, 20), duration);
        bool completed = false;
        DispatcherFrame? wait = null;
        // Hooked before the clock is made, as SlideCompactRow does.
        open.Completed += (_, _) => { completed = true; if (wait is not null) wait.Continue = false; };
        move.Add(shift, TranslateTransform.XProperty, new DoubleAnimation(40, 0, duration));
        move.Add(clip, RectangleGeometry.RectProperty, open);
        move.Start();
        if (shift.X is <= 0 or >= 40 || Math.Abs(clip.Rect.Width + 2 * shift.X - 160) > .001)
            throw new InvalidOperationException("the parts and lyric clip should take their first step together");

        // A new move replaces one target while the other finishes on the original clock, and the clip's Completed (which
        // takes the clip away, SlideCompactRow) still comes when the clock is sought to the end.
        shift.BeginAnimation(TranslateTransform.XProperty, null);
        shift.X = 17;
        wait = new DispatcherFrame { Continue = !completed };
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timeout.Tick += (_, _) => wait.Continue = false;
        timeout.Start();
        try { Dispatcher.PushFrame(wait); }
        finally { timeout.Stop(); }
        if (shift.X != 17 || clip.Rect.Width != 160 || !completed)
            throw new InvalidOperationException("a lyric resize on the row clock should settle, finish and leave a replaced target alone");
        Console.WriteLine("PASS: lyric resize follows the display, or on the row clock starts in sync, finishes and respects replacement");
    }

    private static void CheckMotionHandoff()
    {
        // Resizing any of the notice windows can raise Rendering in the middle of a step.
        var tick = typeof(Motion).GetMethod("Tick", BindingFlags.Static | BindingFlags.NonPublic)!;
        void Frame() => tick.Invoke(null, [null, EventArgs.Empty]);
        int outgoing = 0, incoming = 0;
        Motion.Start(new System.Windows.Controls.Border(), _ =>
        {
            if (++outgoing == 1)
            {
                Motion.Start(new System.Windows.Controls.Border(), _ => { incoming++; return false; });
                Frame();
            }
            return false;
        });
        Frame();
        if (outgoing != 1 || incoming != 0) throw new InvalidOperationException("nested rendering advanced a motion twice");
        Frame();
        if (incoming != 1) throw new InvalidOperationException("the new motion was lost on handoff");
        Console.WriteLine("PASS: a nested render cannot remove the next notice's motion");
    }

    private static void Set(object target, string property, object value)
    {
        for (var type = target.GetType(); type is not null; type = type.BaseType)
        {
            var field = type.GetField($"<{property}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
            if (field is not null) { field.SetValue(target, value); return; }
        }
        throw new InvalidOperationException("no backing field for " + property);
    }

    private static int Fail(string message) { Console.Error.WriteLine("FAIL: " + message); return 1; }
}
