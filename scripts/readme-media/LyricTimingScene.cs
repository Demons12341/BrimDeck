using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

// Settings › Players with the lyrics timing open in its states, what typing and the steppers make of it, and how late a line
// without word times comes in the collapsed row. For checking, not for the README.
internal sealed partial class Renderer
{
    private async Task LyricTimingScene()
    {
        _settings.Animations = false;
        // Lyrics that come with the song, so that no lookup replaces them; four seconds a line, each character timed.
        static string Stamp(double at) => TimeSpan.FromSeconds(at).ToString(@"mm\:ss\.ff");
        static string Timed(double at, string text) => $"[{Stamp(at)}]" + string.Concat(text.Select((c, i) => $"<{Stamp(at + i * 4.0 / text.Length)}>{c}")) + "\n";
        var kindType = Type.GetType("BrimDeck.MusicPlayerKind, BrimDeck")!;
        var apply = (MediaTrack track, string lyrics) =>
        {
            track = track with { EmbeddedLyrics = lyrics };
            Program.Call(_deck, "ApplyMediaUpdate", [typeof(MediaTrack), typeof(IReadOnlyList<MediaTrack>), typeof(BitmapSource), typeof(bool)], track, new List<MediaTrack> { track }, null!, false);
            Program.SetField(_deck, "_songChangedAt", DateTimeOffset.UtcNow.AddMinutes(-1));
        };
        MediaTrack Song(string source, string appId, string title, string artist, double at, bool timed = true) => new()
        {
            Id = "lyric-timing", Source = source, AppId = appId, Title = title, Artist = artist, State = BrimDeck.Core.MediaState.Paused, PositionKnown = timed,
            End = TimeSpan.FromSeconds(timed ? 200 : 0), ReportedPosition = TimeSpan.FromSeconds(at)
        };
        void Read(DependencyObject root)
        {
            foreach (var live in Descendants(root).Where(part => part.GetType().Name == "LyricLive").ToList()) Program.Call(live, "Follow", []);
        }
        Action<SettingsWindow> Open(string[] kinds, params string[] players) => window =>
        {
            var open = Program.Field(window, "_playerOpen")!;
            foreach (string kind in kinds) open.GetType().GetMethod("Add")!.Invoke(open, [Enum.Parse(kindType, kind)]);
            foreach (string player in players) ((HashSet<string>)Program.Field(window, "_lyricPlayerOpen")!).Add(player);
        };
        string lyrics = Timed(10, _english ? "Down by the old mill stream" : "长亭外 古道边") + Timed(16, "芳草碧连天");
        _settings.PlayerLyricLeads = new() { ["Kugou"] = -.3, ["QqMusic"] = 3 };
        apply(Song("网易云音乐", "cloudmusic.exe", _english ? "Old Mill" : "送别", _english ? "Choir" : "李叔同", 11.5), lyrics);
        await SettingsPage("lyric-timing-main", 6, height: 1000, prepare: Open(["Netease"]), shown: Read, setDpi: true, tips: true);
        await SettingsPage("lyric-timing-open", 6, height: 1500, prepare: Open(["Netease", "Kugou", "AppleMusic", "QqMusic"]), shown: Read, setDpi: true, theme: SettingsTheme.Light);
        await SettingsPage("lyric-timing-narrow", 6, height: 1500, width: 840, prepare: Open(["Netease", "Kugou", "AppleMusic", "QqMusic"]), shown: Read, setDpi: true);
        // Two players at once: the panel shows NetEase's song, and Chrome and Soda Music play theirs behind it, each with its own line.
        string soda = Timed(10, "晚风拂柳笛声残"), web = "[00:10.00]Second player's line\n[00:30.00]Next";
        _settings.LyricPlayers = [new("Chrome", "Google Chrome", "", .5)];
        var behind = new List<MediaTrack> { Song("汽水音乐", "汽水音乐", "送别二", "歌手", 11.5) with { Id = "soda", EmbeddedLyrics = soda }, Song("Google Chrome", "chrome.exe", "Web song", "Site", 9.6) with { Id = "web", EmbeddedLyrics = web } };
        var both = Open(["Netease", "SodaMusic"], "Chrome");
        await SettingsPage("lyric-timing-behind", 6, height: 1250, prepare: window => { both(window); Program.SetField(window, "PlayingTracks", (Func<IReadOnlyList<MediaTrack>>)(() => behind)); }, shown: root =>
        {
            Read(root); Read(root);
            var lines = Descendants(root).Where(part => part.GetType().Name == "LyricLive" && ((UIElement)part).Visibility == Visibility.Visible)
                .Select(live => (string)Program.GetProperty(Program.Field(live, "_line")!, "Text")!).ToList();
            Say("each playing player shows its own line, also behind the panel's: " + string.Join(" | ", lines), lines.Count == 3 && lines[1] == "晚风拂柳笛声残" && lines[2] == "Second player's line");
        }, setDpi: true);
        // The restoring arrow beside its title at the display scales in use.
        foreach (double scale in new[] { 1, 1.25, 1.5, 1.75, 2, 2.25, 2.5, 3 })
            await SettingsPage($"lyric-timing-scale-{scale * 100:0}", 6, height: 1000, prepare: Open(["QqMusic"]), shown: root => { Read(root); AsWindow((FrameworkElement)root, scale); Headings(root); }, setDpi: true, scale: scale, theme: SettingsTheme.Light);
        _settings.LyricPlayers = [new("Chrome", "Google Chrome", @"C:\Windows\explorer.exe", .37), new("foobar2000.exe", "foobar2000", "", -1.25), new("x.exe", "一个名称特别特别长的本地音乐播放器桌面客户端专业版", "", .1)];
        apply(Song("Google Chrome", "chrome.exe", "送别（童声合唱版，管弦乐队伴奏，现场录音）", "城市少年儿童广播合唱团", 12),
            Timed(10, "长亭外 古道边 芳草碧连天 晚风拂柳笛声残 夕阳山外山 天之涯 地之角 知交半零落"));
        await SettingsPage("lyric-timing-added", 6, height: 1150, prepare: Open([], "Chrome"), shown: Read, setDpi: true);
        apply(Song("汽水音乐", "汽水音乐", "送别", "李叔同", 0, timed: false), lyrics);
        await SettingsPage("lyric-timing-untimed", 6, height: 1000, prepare: Open(["SodaMusic"]), shown: Read, setDpi: true, theme: SettingsTheme.Light);
        _settings.LyricPlayers = []; _settings.PlayerLyricLeads = [];
        await LyricTimingControl();
        await LyricTurns(apply, Song("网易云音乐", "cloudmusic.exe", "送别", "李叔同", 0));
        Environment.ExitCode = _lyricTimingFailed ? 1 : 0;
    }

    // The programs on this PC, each way between its file and the id its media session would report: the Start menu's entries with
    // a program of their own, then the programs that run without such an entry. Only reads.
    private static async Task MediaApps()
    {
        var find = Type.GetType("BrimDeck.Native.AppIdentity, BrimDeck")!.GetMethod("FindImage", Program.Any, [typeof(string), typeof(string)])!;
        var choose = Type.GetType("BrimDeck.Native.MediaSessions, BrimDeck")!.GetMethod("ForExecutableAsync", Program.Any)!;
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        var entries = new List<(string Id, string Path)>();
        foreach (dynamic item in shell.NameSpace("shell:AppsFolder").Items())
            if (item.ExtendedProperty("System.Link.TargetParsingPath") is string target && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(target))
                entries.Add((item.Path, target));
        var own = entries.Where(entry => !entry.Id.Contains('\\') && !entry.Id.StartsWith("Microsoft.AutoGenerated")).ToList();
        int found = 0;
        var clock = Stopwatch.StartNew();
        foreach (var (id, path) in own)
        {
            string image = (string)find.Invoke(null, [id, ""])!;
            if (string.Equals(image, path, StringComparison.OrdinalIgnoreCase)) found++; else Console.WriteLine($"  id {id}: '{image}', entry '{path}'");
        }
        Console.WriteLine($"{found} of {own.Count} ids of their own lead to their program, {clock.ElapsedMilliseconds} ms");
        clock.Restart(); find.Invoke(null, ["no.such.app", ""]); Console.WriteLine($"an unknown id kept in the settings: {clock.ElapsedMilliseconds} ms");
        var live = Type.GetType("BrimDeck.Native.AppIdentity, BrimDeck")!.GetMethod("FindImage", Program.Any, [typeof(MediaAppOwner), typeof(bool)])!;
        for (int i = 0; i < 2; i++) { clock.Restart(); live.Invoke(null, [new MediaAppOwner(null, "", "no.such.app"), true]); Console.WriteLine($"an unknown id that plays: {clock.ElapsedMilliseconds} ms"); }
        foreach (var (id, path) in own.Take(12).Concat(entries.Except(own).Take(4)))
        {
            var app = await (Task<IgnoredMediaApp>)choose.Invoke(null, [Array.Empty<IgnoredMediaApp>(), path, "name"])!;
            Console.WriteLine($"  {System.IO.Path.GetFileName(path)} -> {app.AppId} (entry {id})");
        }
    }
    // The page as the window lays it out at a display scale: rounded to device pixels, which a page taken out of its window no
    // longer is, and with the scale told to every part, which SetRootDpi does only for the parts there are (UseScale).
    private static void AsWindow(FrameworkElement root, double scale)
    {
        root.UseLayoutRounding = true;
        VisualTreeHelper.SetRootDpi(root, new DpiScale(scale + .01, scale + .01)); VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
        foreach (var part in Descendants(root).OfType<UIElement>().ToList()) { part.InvalidateMeasure(); part.InvalidateArrange(); part.InvalidateVisual(); }
        root.UpdateLayout();
    }
    // Where each title's letters and the mark beside it have their middles, by the layout.
    private static void Headings(DependencyObject root)
    {
        var middle = Type.GetType("BrimDeck.StepLine, BrimDeck")!.GetMethod("Weight", Program.Any)!;
        foreach (var heading in Descendants(root).OfType<Panel>().Where(panel => panel.GetType().Name == "HelpHeading"))
        {
            var label = (TextBlock)heading.Children[0]; var icon = (FrameworkElement)heading.Children[1];
            double scale = VisualTreeHelper.GetDpi(heading).PixelsPerDip;
            var mark = (icon as Decorator)?.Child as FrameworkElement ?? (icon as ContentControl)?.Content as FrameworkElement ?? icon;
            var bounds = mark is System.Windows.Shapes.Path path ? path.Data.Bounds : default;
            double glyph = VisualTreeHelper.GetOffset(label).Y + (double)middle.Invoke(null, [label, scale])!;
            Console.WriteLine($"{label.Text} {scale}: label top {VisualTreeHelper.GetOffset(label).Y:0.00} middle {glyph:0.00}, box {mark.RenderSize.Height:0.00}, drawing middle {mark.TranslatePoint(new Point(0, bounds.Y + bounds.Height / 2), heading).Y:0.00}, at {string.Join(",", new[] { heading.TranslatePoint(new Point(), (UIElement)root) }.Select(at => $"{at.X:0.0} {at.Y:0.0} {heading.ActualWidth:0.0} {heading.ActualHeight:0.0}"))}");
        }
    }
    private bool _lyricTimingFailed;
    private void Say(string name, bool passed) { _lyricTimingFailed |= !passed; Console.WriteLine((passed ? "PASS " : "FAIL ") + name); }

    // The row itself, with what it saves kept here: nothing of the settings is written.
    private async Task LyricTimingControl()
    {
        var window = new SettingsWindow(app);
        double saved = double.NaN; int saves = 0;
        var panel = (FrameworkElement)Program.Call(window, "LyricTiming", [typeof(string), typeof(double), typeof(double), typeof(Action<double>), typeof(Func<MediaTrack, bool>), typeof(Action)],
            "Player", .2, .2, (Action<double>)(value => { saved = value; saves++; }), (Func<MediaTrack, bool>)(_ => false), (Action)(() => { }))!;
        panel.Resources = window.Resources;
        panel.Measure(new Size(700, 200)); panel.Arrange(new Rect(0, 0, 700, 200)); await Settle();
        var parts = Descendants(panel).ToList();
        var input = parts.OfType<TextBox>().Single(); var slider = parts.OfType<Slider>().Single();
        var steppers = parts.OfType<RepeatButton>().Where(button => button.Content is string).ToArray();
        var reset = parts.OfType<Button>().Single(button => button.ToolTip is string);
        void Type(string text) { input.Text = text; input.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, input, null) { RoutedEvent = Keyboard.LostKeyboardFocusEvent }); }
        void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        bool At(double value, string text) => Math.Abs(slider.Value - value) < 1e-9 && input.Text == text && (value == .2 ? reset.Visibility == Visibility.Collapsed : saved == value && reset.Visibility == Visibility.Visible);
        Say("shows the default without a reset", At(.2, "0.20") && saves == 0);
        Type("0.37"); Say("takes a typed number to the hundredth", At(.37, "0.37"));
        Type("abc"); Say("keeps the value for text that is no number", At(.37, "0.37") && saves == 1);
        Click(steppers[1]); Say("+ moves by 0.05", At(.42, "0.42"));
        Click(steppers[0]); Click(steppers[0]); Say("− moves by 0.05", At(.32, "0.32"));
        Type("－1。25"); Say("takes full-width characters", At(-1.25, "-1.25"));
        Type("9"); Say("stops at the limit, with nothing left to add", At(3, "3.00") && !steppers[1].IsEnabled && steppers[0].IsEnabled);
        slider.Value = -.05; Say("the slider saves what it is moved to", At(-.05, "-0.05") && steppers[1].IsEnabled);
        Click(reset); Say("the arrow restores the default", At(.2, "0.20") && saved == .2);
        try { window.Close(); } catch (ArgumentOutOfRangeException) { }
    }

    // Lines without word times in the collapsed row: when each comes against when it is due.
    private async Task LyricTurns(Action<MediaTrack, string> apply, MediaTrack song)
    {
        _settings.Style = CompactStyle.Notch; _settings.MusicText = CompactMusicText.Lyrics; _settings.MusicPage = true;
        _deck.SetExpanded(false, false); Refresh(); await Settle();
        double[] due = [1.13, 2.41, 3.78, 5.02, 6.37, 7.59, 8.94, 10.21];
        string lines = string.Concat(due.Select((at, i) => $"[00:{at:00.00}]第{i + 1}句\n"));
        foreach (double lead in new[] { 0, .37 })
        {
            _settings.PlayerLyricLeads = lead == 0 ? [] : new() { ["Netease"] = lead };
            var start = DateTimeOffset.UtcNow;
            apply(song with { Id = "turn" + lead, State = BrimDeck.Core.MediaState.Playing, PositionAt = start }, lines);
            Program.Call(_deck, "RefreshLyricLead", []); Program.Call(_deck, "UpdateMusicPosition", []);
            var late = new List<double>(); var held = new List<double>(); string shown = ""; double before = 0;
            while ((DateTimeOffset.UtcNow - start).TotalSeconds < 10.6)
            {
                await Task.Delay(1);
                // How long this thread was busy with other work since the last look: a line cannot come while it is.
                double at = (DateTimeOffset.UtcNow - start).TotalSeconds, gap = at - before; before = at;
                string now = (string)Program.Field(_deck, "_compactLyric")!;
                if (now == shown) continue;
                shown = now;
                int index = Enumerable.Range(0, due.Length).FirstOrDefault(i => now == $"第{i + 1}句", -1);
                if (index >= 0) { late.Add(at + lead - due[index]); held.Add(gap); }
            }
            Console.WriteLine($"lead {lead}: {late.Count} lines, late by ms: " + string.Join(" ", late.Select((value, i) => $"{value * 1000:0} ({held[i] * 1000:0} held)")));
            Say($"every line comes within 45 ms of its time, or of this thread being free, with a lead of {lead}", late.Count == due.Length && late.Select((value, i) => value >= 0 && value - held[i] < .045).All(ok => ok));
        }
    }
}
