using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using BrimDeck;
using BrimDeck.Core;

internal static class ThemeInteractionChecks
{
    public static int Editor()
    {
        var data = Directory.CreateTempSubdirectory("BrimDeck-InteractionEditor");
        var app = new App();
        app.InitializeComponent();
        var settings = new DeckSettings { Language = Loc.English, Animations = false };
        settings.Normalize();
        SetApp(nameof(App.Settings), settings);
        SetApp(nameof(App.Store), new SettingsStore(data.FullName));
        SetApp(nameof(App.Prices), new Pricing(data.FullName));
        SetApp(nameof(App.Exiting), true); // Closing this isolated window skips normal shutdown writes.
        app.Updates = new AppUpdates(new NoUpdates(), data.FullName);
        var theme = PanelTheme.ShownTheme;
        var original = PanelTheme.Current.Motion;
        var window = new SettingsWindow(app);
        try
        {
            var makeRow = typeof(SettingsWindow).GetMethod("MotionStyleRow", BindingFlags.NonPublic | BindingFlags.Instance)!;
            foreach (var (key, style) in new[] { ("hover", "lift"), ("press", "jelly"), ("focus", "caret") })
            {
                var row = (FrameworkElement)makeRow.Invoke(window, [theme, null, key, key, "none"])!;
                var choice = LogicalTreeHelper.GetChildren(row).OfType<ComboBox>().Single();
                choice.SelectedIndex = Array.IndexOf(MotionStyles.Names(key)!, style);
            }
            bool drafted = PanelTheme.DraftOf(theme.Id) is { Count: 3 } && Matches(PanelTheme.PaletteOf(theme).Motion)
                && PanelTheme.Current.Motion == original;
            if (!drafted) { Console.Error.WriteLine("FAIL: the selectors must edit only the draft"); return 1; }
            Console.WriteLine("PASS: the three real settings selectors edit only the draft");
            string themes = Path.Combine(data.FullName, "themes");
            PanelThemes.SaveDraftAsNew(themes, theme, PanelTheme.DraftOf(theme.Id)!);
            var saved = PanelThemes.LoadFolder(themes).Single(entry => entry.Usable);
            bool persisted = Matches(PanelThemes.Resolve(saved).Motion);
            Console.WriteLine($"{(persisted ? "PASS" : "FAIL")}: all three styles survive saving and reloading an isolated theme");
            return persisted ? 0 : 1;
        }
        finally
        {
            PanelTheme.Discard(theme.Id);
            window.Close();
            data.Delete(true);
        }

        void SetApp(string name, object value) => typeof(App).GetProperty(name)!.SetValue(app, value);
        static bool Matches(ThemeMotion motion) => motion is { Hover: HoverFx.Lift, Press: PressFx.Jelly, Focus: FocusFx.Caret };
    }

    private sealed class NoUpdates : IAppUpdateBackend
    {
        public string CurrentVersion => "1.4.0";
        public bool CanInstall => false;
        public AppRelease? PendingRelease => null;
        public Task<AppRelease?> CheckAsync(CancellationToken cancellation) => Task.FromResult<AppRelease?>(null);
        public Task DownloadAsync(AppRelease release, Action<int> progress, CancellationToken cancellation) => Task.CompletedTask;
        public void PrepareRestart() { }
    }

    public static int Run()
    {
        const int Width = 200, Height = 120;
        var layout = new Grid { Width = Width, Height = Height };
        var face = new FrameworkElementFactory(typeof(Border));
        face.SetValue(Border.BackgroundProperty, Brushes.Gray);
        face.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
        var target = new Button { Width = 84, Height = 30, Template = new ControlTemplate(typeof(Button)) { VisualTree = face } };
        layout.Children.Add(target);
        var look = new PanelLook(null);
        bool animations = true, highContrast = false, expanded = true;
        var surface = new FxSurface(layout, layout, () => expanded,
            () => MotionConditions.Allowed(animations, highContrast), () => look);
        layout.Children.Add(surface);
        using var source = new HwndSource(new HwndSourceParameters("Theme interaction check")
            { Width = Width, Height = Height, WindowStyle = unchecked((int)0x80000000) })
            { RootVisual = layout, SizeToContent = SizeToContent.Manual };
        layout.Measure(new Size(Width, Height));
        layout.Arrange(new Rect(0, 0, Width, Height));
        layout.UpdateLayout();

        bool all = true;
        double now = Eased.Now;
        try
        {
            foreach (string style in MotionStyles.Names("press")!.Skip(1))
            {
                Style($"{{ \"motion\": {{ \"press\": \"{style}\" }} }}");
                surface.BeginPress(target, false, now);
                surface.Frame(now + .10);
                Check($"press {style} draws and fades on release", Paints());
                surface.EndPress(now + .12);
                surface.Frame(now + .14);
                Check($"press {style} keeps a transitional frame after release", Paints());
                surface.Frame(now + .5);
                Check($"press {style} clears after its release", !Paints());
                now++;
            }
            foreach (string style in MotionStyles.Names("focus")!.Skip(1))
            {
                Style($"{{ \"motion\": {{ \"focus\": \"{style}\" }} }}");
                surface.FocusOn(target, now);
                surface.Frame(now + .05);
                Check($"focus {style} paints an accent", Paints());
                surface.Frame(now + .6);
                Check($"focus {style} clears when its accent settles", !Paints());
                now++;
            }
            Style("""{ "motion": { "press": "shade", "focus": "ring" } }""");
            // A window handler (e.g. MenuDismissal) consumed this click before it reached the island.
            target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                { RoutedEvent = Mouse.PreviewMouseDownEvent, Handled = true });
            surface.Frame(Eased.Now + .15);
            Check("a click consumed by a menu never starts press feedback", !Paints());
            surface.Reset();
            target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                { RoutedEvent = Mouse.PreviewMouseDownEvent });
            surface.Frame(Eased.Now + .15);
            Check("the routed left button event paints and enables island clipping", Paints() && surface.HasActiveMarks);
            target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                { RoutedEvent = Mouse.PreviewMouseUpEvent, Handled = true });
            surface.Frame(Eased.Now + .01);
            Check("a consumed release does not flash", !Paints());
            surface.Frame(Eased.Now + .5);
            Check("a consumed release cancels the active press", !Paints() && !surface.HasActiveMarks);

            // Drive the shared clock so this covers removal and re-registration of the surface callback.
            var tick = typeof(Motion).GetMethod("Tick", BindingFlags.Static | BindingFlags.NonPublic)!;
            void Render() => tick.Invoke(null, [null, EventArgs.Empty]);
            surface.FocusOn(target, Eased.Now);
            Render();
            Check("a focus mark alone enables island clipping", Paints() && surface.HasActiveMarks);
            layout.Visibility = Visibility.Hidden;
            Render();
            Check("hiding clears the drawing and releases clipping", !Paints() && !surface.HasActiveMarks);
            layout.Visibility = Visibility.Visible;
            layout.UpdateLayout();
            surface.BeginPress(target, false, Eased.Now - .12);
            Render();
            Check("press feedback resumes on the shared clock after showing the panel", Paints());
            surface.Reset();
            Feedback.SetOwnHover(target, true);
            target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                { RoutedEvent = Mouse.PreviewMouseDownEvent });
            surface.Frame(Eased.Now + .15);
            Check("a control with its own hover still receives theme press feedback", Paints());
            Feedback.SetOwnHover(target, false);
            surface.ClearActionMarks();
            surface.Frame(Eased.Now + .15);
            Check("window deactivation clears both action marks", !Paints());

            surface.BeginPress(target, true, now);
            surface.Frame(now + .12);
            Check("a keyboard press can be cancelled without a second pulse", Paints());
            surface.EndPress(now + .13, released: false);
            surface.Frame(now + .14);
            Check("cancelling the press clears its drawing", !Paints());

            Check("Space release matches both Key.Space and Alt-modified Key.System+Space",
                FxSurface.IsSpaceRelease(Key.Space, Key.None)
                && FxSurface.IsSpaceRelease(Key.System, Key.Space)
                && !FxSurface.IsSpaceRelease(Key.System, Key.A));
            surface.BeginPress(target, true, now);
            target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Space)
                { RoutedEvent = Keyboard.PreviewKeyUpEvent });
            surface.Frame(Eased.Now + .5);
            Check("routed Space key-up releases keyboard press state", !Paints());

            surface.FocusOn(target, now);
            animations = false;
            surface.Frame(now + .05);
            Check("disabling animations clears active marks", !Paints());
            animations = true;
            surface.BeginPress(target, false, now);
            highContrast = true;
            surface.Frame(now + .10);
            Check("high contrast clears active marks", !Paints());
            highContrast = false;
            surface.FocusOn(target, now);
            expanded = false;
            surface.Frame(now + .05);
            Check("collapsing the panel clears the action marks", !Paints());
            expanded = true;
            surface.FocusOn(target, now);
            Style("""{ "motion": { "press": "shade" } }""");
            surface.Frame(now + .05);
            Check("switching to a press-only theme drops the previous focus mark", !Paints());
            return all ? 0 : 1;
        }
        finally { surface.Detach(); }

        void Style(string json)
        {
            // Give the real drawing layer an in-memory look without reading or editing the user's theme directory.
            typeof(PanelLook).GetProperty(nameof(PanelLook.Current), BindingFlags.Public | BindingFlags.Instance)!
                .SetValue(look, PanelThemes.Build("actions-test", PanelThemes.Parse(json)));
            look.Outdate();
            surface.Check();
        }

        bool Paints() => !VisualTreeHelper.GetContentBounds((Visual)VisualTreeHelper.GetChild(surface, 0)).IsEmpty;

        void Check(string description, bool passed)
        {
            Console.WriteLine($"{(passed ? "PASS" : "FAIL")}: {description}");
            all &= passed;
        }
    }
}
