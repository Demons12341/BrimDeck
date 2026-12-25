using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

// Settings › Players: how far each player's lyrics are moved (LyricLeads), and the players added by hand for it.
public sealed partial class SettingsWindow
{
    // The added players whose rows are open, by id, kept while the page is rebuilt.
    private readonly HashSet<string> _lyricPlayerOpen = new(StringComparer.OrdinalIgnoreCase);
    private Border? _lyricPlayersHost;

    private static string LeadText(double seconds)
    {
        string amount = Math.Abs(seconds).ToString("0.##", CultureInfo.InvariantCulture);
        return seconds > 0 ? Loc.T($"提前 {amount} 秒", $"{amount} s earlier") : seconds < 0 ? Loc.T($"延后 {amount} 秒", $"{amount} s later") : Loc.T("0 秒", "0 s");
    }

    // A listed player's timing.
    private FrameworkElement PlayerLyricTiming(MusicPlayerKind kind, Action changed)
    {
        string player = kind.ToString();
        return LyricTiming(MusicLauncher.FullName(kind), LyricLeads.Of(S, player), LyricLeads.Default(player),
            seconds => Change(s => s.PlayerLyricLeads[player] = seconds, DeckRefresh.LyricLead),
            track => LyricLeads.Adapted(track.Source) == player, changed);
    }

    // One player's timing: later — slider — earlier, and the seconds as a number that can be typed. Under it the line the panel
    // shows now while this player's song plays, so a change is seen at once, or why nothing can be moved for a player that
    // reports no progress. name: the player's, for screen readers.
    private FrameworkElement LyricTiming(string name, double value, double standard, Action<double> save, Func<MediaTrack, bool> plays, Action changed)
    {
        string title = Loc.T("歌词时间", "Lyrics timing");
        bool wanted = S.MusicPage || S.ShowsMusic(S.Style) && S.MusicText == CompactMusicText.Lyrics;
        var slider = new Slider
        {
            Style = (Style)FindResource("SettingsCenteredSlider"), Minimum = -LyricLeads.Limit, Maximum = LyricLeads.Limit, Value = value,
            SmallChange = LyricLeads.Step, LargeChange = LyricLeads.Step * 10, TickFrequency = LyricLeads.Step, IsSnapToTickEnabled = true,
            IsMoveToPointEnabled = true, VerticalAlignment = VerticalAlignment.Center
        };
        var input = new TextBox { Style = (Style)FindResource("SettingsNumber"), Width = 38, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(slider, name + " · " + title);
        AutomationProperties.SetName(input, name + " · " + title + Loc.T("（秒）", " (seconds)"));
        var unit = TextLine(Loc.T("秒", "s"), 10, TextTertiary); unit.Margin = new Thickness(4, 0, 6, 0); unit.VerticalAlignment = VerticalAlignment.Center;
        var minus = new RepeatButton { Style = (Style)FindResource("SettingsStepper"), Content = "−" };
        var plus = new RepeatButton { Style = (Style)FindResource("SettingsStepper"), Content = "+" };
        AutomationProperties.SetName(minus, name + " · " + Loc.T("延后", "Later")); AutomationProperties.SetName(plus, name + " · " + Loc.T("提前", "Earlier"));
        var box = NumberBox.Create(input, unit, minus, plus, UI.Brush(Divider), UI.Brush(_palette.Input), UI.Brush(_palette.InputBorder));
        box.Margin = new Thickness(10, 0, 0, 0); box.VerticalAlignment = VerticalAlignment.Center;
        FieldFocus(box, input, () => UI.Brush(_palette.InputBorder));

        var live = new LyricLive(this, plays);
        bool updating = false;
        // The arrow back to the default, only while the value is another one. Lucide's
        // rotate-ccw: a full circle about the box's middle, as tall as the title's letters. A smaller one with its weight in the
        // arrowhead looked too high beside them, though its middle was on theirs.
        Button reset = null!;
        string back = Loc.T("恢复默认：", "Restore default: ") + LeadText(standard);
        reset = GlyphButton("M 1.6,7 A 5.4,5.4 0 1 0 7,1.6 A 5.85,5.85 0 0 0 2.956,3.244 L 1.6,4.6 M 1.6,1.6 V 4.6 H 4.6", 14, 14, back, () => Use(standard));
        reset.Width = 24; reset.Height = 24;
        AutomationProperties.SetName(reset, name + " · " + back);

        void Show()
        {
            updating = true; slider.Value = value; updating = false;
            input.Text = value.ToString("0.00", CultureInfo.InvariantCulture);
            reset.Visibility = value == standard ? Visibility.Collapsed : Visibility.Visible;
            bool atEnd = value >= LyricLeads.Limit, atStart = value <= -LyricLeads.Limit;
            // A stepper with nowhere left to go hands the keyboard to the other one before it is turned off.
            if (atEnd && plus.IsKeyboardFocused) minus.Focus(); else if (atStart && minus.IsKeyboardFocused) plus.Focus();
            plus.IsEnabled = !atEnd; minus.IsEnabled = !atStart;
            Fill();
        }
        void Use(double seconds)
        {
            seconds = LyricLeads.Clamp(seconds);
            bool moved = seconds != value;
            value = seconds; Show();
            if (!moved) return;
            save(value); changed(); live.Update();
        }
        // The tick at the middle is 0 for every player, and the fill runs from it to the thumb: a default other than 0 looks as
        // the same number set by hand.
        void Fill()
        {
            if (slider.Template?.FindName("CenterFill", slider) is not FrameworkElement fill) return;
            // Taller than the thumb, which would cover it at a few tenths of a second: 0.2 s then looked like the middle.
            if (slider.Template.FindName("CenterTick", slider) is FrameworkElement tick) tick.Height = 18;
            double track = slider.ActualWidth - 16;
            if (track <= 0) return;
            double X(double seconds) => 8 + track * (seconds + LyricLeads.Limit) / (2 * LyricLeads.Limit);
            double from = X(0), to = X(value);
            fill.Margin = new Thickness(Math.Min(from, to), 0, 0, 0); fill.Width = Math.Abs(to - from);
        }
        slider.ValueChanged += (_, _) => { if (!updating) Use(slider.Value); };
        slider.Loaded += (_, _) => Fill(); slider.SizeChanged += (_, _) => Fill();
        minus.Click += (_, _) => Use(value - LyricLeads.Step); plus.Click += (_, _) => Use(value + LyricLeads.Step);
        void Commit() => Use(LyricLeads.Parse(input.Text) ?? value);
        input.LostKeyboardFocus += (_, _) => Commit();
        input.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Commit(); input.SelectAll(); e.Handled = true; }
            if (e.Key == Key.Escape) { Show(); input.SelectAll(); e.Handled = true; }
        };

        TextBlock End(string text, Thickness margin)
        {
            var end = TextLine(text, 12, TextSecondary); end.VerticalAlignment = VerticalAlignment.Center; end.Margin = margin;
            return end;
        }
        // At the right, with the slider up to 200 wide: it gives way first in a narrow window.
        var controls = new Grid();
        controls.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 12 }); controls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1000, GridUnitType.Star), MaxWidth = 200 });
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); controls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        foreach (var part in new FrameworkElement[] { End(Loc.T("延后", "Later"), new Thickness(0, 0, 8, 0)), slider, End(Loc.T("提前", "Earlier"), new Thickness(8, 0, 8, 0)), box })
        { controls.Children.Add(part); Grid.SetColumn(part, controls.Children.Count); }
        // The arrow stands on the middle of the title's glyphs, as an info icon does.
        var heading = new HelpHeading(TextLine(title, 13, TextPrimary, FontWeights.SemiBold), reset) { InkCentred = true };
        var row = new Grid { MinHeight = 44, Margin = new Thickness(0, 0, 20, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); row.ColumnDefinitions.Add(new ColumnDefinition());
        row.Children.Add(heading); Grid.SetColumn(controls, 1); row.Children.Add(controls);

        var note = TextLine(Loc.T("这个播放器没有提供播放进度，歌词不能随歌曲滚动，调整后不会生效。",
            "This player does not report its progress, so its lyrics cannot follow the song and this setting has no effect."), 11, TextTertiary);
        note.TextWrapping = TextWrapping.Wrap; note.Margin = new Thickness(0, -4, 20, 2);
        void Untimed(bool untimed)
        {
            note.Visibility = untimed ? Visibility.Visible : Visibility.Collapsed;
            controls.IsEnabled = wanted && !untimed; controls.Opacity = controls.IsEnabled ? 1 : .4;
        }
        Untimed(false); live.UntimedChanged = Untimed;
        var panel = new StackPanel(); panel.Children.Add(row); panel.Children.Add(note); panel.Children.Add(live);
        // A row closed and opened again goes on with the line.
        panel.IsVisibleChanged += (_, _) => live.Update();
        Show();
        return panel;
    }

    // The players' songs as they are now. The rendering of this page for checking puts its own in their place.
    internal Func<IReadOnlyList<MediaTrack>>? PlayingTracks;
    // Whether lyrics show anywhere: on the music page or in the collapsed row.
    private bool LyricsShown => S.MusicPage && S.LyricsEnabled || S.ShowsMusic(S.Style) && S.MusicText == CompactMusicText.Lyrics;

    // The line of this player's song as it is now, with its sweep, and the song, while its lyrics follow it. While the panel shows
    // this player it is the panel's own line (MainWindow.CurrentLyricNow), so it is what the setting changes. Several players may
    // play at once and the panel shows one of them; the others' lyrics are looked up here, so that each row goes on showing its own.
    private sealed class LyricLive : Border
    {
        private readonly SettingsWindow _window;
        private readonly Func<MediaTrack, bool> _plays;
        private readonly MusicMarquee _line;
        private readonly TextBlock _song;
        private bool _untimed;
        // The lyrics looked up here: for which song, since when it is known, and when to look again (none yet: the player may
        // still write its own, or the PC is offline).
        private Lyrics _lyrics = Lyrics.Empty;
        private LyricHold _hold = new();
        private string _key = "";
        private MediaTrack? _track;
        private double _lead;
        private DateTimeOffset _since, _again = DateTimeOffset.MaxValue;
        private CancellationTokenSource? _request;
        public Action<bool>? UntimedChanged;

        public LyricLive(SettingsWindow window, Func<MediaTrack, bool> plays)
        {
            _window = window; _plays = plays;
            Height = 34; CornerRadius = new CornerRadius(8); Padding = new Thickness(12, 0, 12, 0); Margin = new Thickness(0, 2, 20, 2);
            Background = UI.Brush(window._palette.Inset); Visibility = Visibility.Collapsed;
            var title = window.TextLine(Loc.T("当前歌词", "Now"), 11, window.TextTertiary); title.VerticalAlignment = VerticalAlignment.Center; title.Margin = new Thickness(0, 0, 12, 0);
            _line = new MusicMarquee { FontSize = 13, Height = 22, CenterWhenFits = false, ScrollAllowed = false, Backdrop = (Color)ColorConverter.ConvertFromString(window._palette.Inset), VerticalAlignment = VerticalAlignment.Center, Foreground = UI.Brush(window.TextPrimary) };
            _song = window.TextLine("", 11, window.TextTertiary); _song.VerticalAlignment = VerticalAlignment.Center; _song.MaxWidth = 240;
            _song.TextTrimming = TextTrimming.CharacterEllipsis; _song.Margin = new Thickness(24, 0, 0, 0);
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); grid.ColumnDefinitions.Add(new ColumnDefinition()); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(title); Grid.SetColumn(_line, 1); grid.Children.Add(_line); Grid.SetColumn(_song, 2); grid.Children.Add(_song);
            Child = grid;
            Loaded += (_, _) => { window._app.MediaChanged -= Changed; window._app.MediaChanged += Changed; Update(); };
            Unloaded += (_, _) => { window._app.MediaChanged -= Changed; RowFrames.Stop(this); Forget(); };
        }
        // The panel takes a change of the media first: its handler may run after this one.
        private void Changed() => Dispatcher.BeginInvoke(Update);
        // Whether the row this line belongs to is open: the line itself is hidden while there is nothing to show in it.
        private bool Open => IsLoaded && Parent is FrameworkElement { IsVisible: true };
        public void Update()
        {
            if (Open && Follow()) RowFrames.Start(this, _ => Open && Follow(), static _ => 30);
            else RowFrames.Stop(this);
        }
        // Takes the line as it is now; true while the song plays, when it goes on changing.
        private bool Follow()
        {
            var now = _window._app.Deck?.CurrentLyricNow();
            if (now is { } shownNow && _plays(shownNow.Track)) Forget(); else now = Own();
            bool mine = now is not null;
            bool untimed = mine && now!.Value.Untimed;
            if (untimed != _untimed) { _untimed = untimed; UntimedChanged?.Invoke(untimed); }
            bool shown = mine && now!.Value.Line.Length > 0;
            if (shown != (Visibility == Visibility.Visible)) Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
            if (shown)
            {
                var lyric = now!.Value;
                _line.Text = lyric.Line; _line.Karaoke(lyric.Words, lyric.Sweep);
                string song = lyric.Track.Caption;
                if (_song.Text != song) _song.Text = song;
            }
            return mine && now!.Value.Track.State == Core.MediaState.Playing;
        }
        private void Forget()
        {
            _request?.Cancel(); _request?.Dispose(); _request = null;
            _lyrics = Lyrics.Empty; _key = ""; _again = DateTimeOffset.MaxValue;
        }
        // The song this player plays while the panel shows another player's, by the position the player reports.
        private MainWindow.LyricNow? Own()
        {
            var tracks = _window.PlayingTracks?.Invoke() ?? _window._app.Media?.Tracks ?? [];
            var track = tracks.Where(song => song.State != Core.MediaState.Stopped && _plays(song)).OrderByDescending(song => song.State == Core.MediaState.Playing).FirstOrDefault();
            if (track is null || !_window.LyricsShown) { Forget(); return null; }
            var now = DateTimeOffset.UtcNow;
            string key = string.Join("\n", track.Id, track.SongKey, track.SongId, track.EmbeddedLyrics);
            // An artist or album that comes later leaves the song's lyrics as they are.
            if (key != _key && _lyrics.Lines.Count > 0 && _track is { } known && MediaRouting.OnlyDetailsFilled(known, track)) _key = key;
            if (key != _key) { Forget(); _key = key; _since = now; LookUp(track); }
            else if (now >= _again) LookUp(track);
            _track = track;
            double lead = LyricLeads.For(_window.S, track);
            // As in the panel, a new lead starts a new hold (MainWindow.RefreshLyricLead).
            if (lead != _lead) { _lead = lead; _hold = new(); }
            // KuGou's estimated position is kept for the panel's song alone (KugouLyricClock), so without full control its line waits
            // until the panel shows it.
            bool untimed = !track.HasTimeline && !track.IsKugou && now - _since >= MusicTimelineHold.PendingHold;
            if (!_lyrics.CanSynchronize(track) || _lyrics.Lines.Count == 0 || _lyrics.QqPreview && track.IsQqMusic && _lyrics.QqPreviewStart is null)
                return new(track, untimed, "", null, default);
            var (words, sweep) = _lyrics.Karaoke(track, now, _hold, _window.S.MusicSimulatedKaraoke, lead);
            return new(track, false, _lyrics.At(track, now, _hold, lead).Current, words, sweep);
        }
        private async void LookUp(MediaTrack track)
        {
            _again = DateTimeOffset.MaxValue;
            _request?.Cancel(); _request?.Dispose();
            var request = _request = CancellationTokenSource.CreateLinkedTokenSource(_window._app.Lifetime.Token);
            Lyrics found;
            try { found = await _window._app.Lyrics.FindAsync(track, true, request.Token); }
            catch (OperationCanceledException) { return; }
            // Asked again as for a PC that is offline: the row is no place to tell a failed lookup.
            catch (Exception) { found = Lyrics.Empty with { Offline = true }; }
            if (!ReferenceEquals(request, _request)) return;
            _lyrics = found; _hold = new();
            if (found.Lines.Count == 0 && !found.Instrumental && (found.Offline || track.IsAppleMusic || track.IsKugou)) _again = DateTimeOffset.UtcNow.AddSeconds(10);
            Update();
        }
    }

    // The players added by hand, each a row like the listed players', with the cross that takes it off the list.
    private void LyricPlayersSection()
    {
        var add = AddAppButton(Loc.T("添加播放器", "Add player"), LyricPlayerMenu, Loc.T("添加播放器", "Add player"));
        SectionTitle(Loc.T("其他播放器", "Other players"), add, () => Loc.T("添加上方没有列出的播放器后，可以调整它的歌词时间。\n没有媒体播放时，点击音乐页上的图标可以打开它。\n浏览器中所有网页的播放使用同一项设置。",
            "Add a player that is not listed above to adjust its lyrics timing.\nWhile nothing plays, its icon on the music page opens it.\nA browser uses one setting for all its pages."));
        Group(_lyricPlayersHost = new Border { Child = LyricPlayerRows() });
    }
    // Only this list is built again after a change: the listed players' switches may have a restart or a restore under way.
    private void RefreshLyricPlayers()
    {
        if (_lyricPlayersHost is null) return;
        using (OwnFonts()) _lyricPlayersHost.Child = LyricPlayerRows();
    }
    private FrameworkElement LyricPlayerRows()
    {
        if (S.LyricPlayers.Count == 0)
        {
            var none = TextLine(Loc.T("添加没有列出的播放器后，可以调整它的歌词时间，并在没有媒体播放时从音乐页打开它。",
                "Add a player that is not listed to adjust its lyrics timing and to open it from the music page while nothing plays."), 12, TextSecondary);
            none.TextWrapping = TextWrapping.Wrap; none.Margin = new Thickness(0, 13, 0, 13);
            return none;
        }
        var rows = new StackPanel();
        foreach (var player in S.LyricPlayers)
        {
            if (rows.Children.Count > 0) rows.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
            rows.Children.Add(LyricPlayerRow(player));
        }
        return rows;
    }
    private FrameworkElement LyricPlayerRow(LyricPlayer player)
    {
        string id = player.AppId, name = player.Name.Length > 0 ? player.Name : id;
        bool Is(LyricPlayer other) => string.Equals(other.AppId, id, StringComparison.OrdinalIgnoreCase);
        string path = AppIdentity.FindImage(id, player.Path);
        ProcessIcons.Prepare(path);
        var cross = RemoveButton(name, () =>
        {
            Change(s => s.LyricPlayers.RemoveAll(Is), DeckRefresh.LyricLead);
            _lyricPlayerOpen.Remove(id); RefreshLyricPlayers();
        });
        // Centered under the full control switches, which are 38 wide.
        cross.HorizontalAlignment = HorizontalAlignment.Right; cross.Margin = new Thickness(0, 0, 27, 0);
        return PlayerShell(PlayerIcon(ProcessIcons.For(path)), name, _lyricPlayerOpen.Contains(id),
            open => { if (open) _lyricPlayerOpen.Add(id); else _lyricPlayerOpen.Remove(id); }, null, cross,
            () => S.LyricPlayers.Find(Is)?.Lead ?? 0, 0,
            changed => new Border
            {
                Margin = new Thickness(32, 0, 0, 8),
                Child = LyricTiming(name, S.LyricPlayers.Find(Is)?.Lead ?? 0, 0,
                    seconds => Change(s =>
                    {
                        int at = s.LyricPlayers.FindIndex(Is);
                        if (at >= 0) s.LyricPlayers[at] = s.LyricPlayers[at] with { Lead = seconds };
                    }, DeckRefresh.LyricLead),
                    track => LyricLeads.Adapted(track.Source) is null && LyricLeads.Added(S.LyricPlayers, track.AppId) is { } its && Is(its), changed)
            });
    }

    // The applications that play now, other than the listed players and the ones added, and any executable.
    private void LyricPlayerMenu(Button anchor)
    {
        var menu = AppMenu(anchor);
        var playing = _app.Media?.DetectedApps() ?? [];
        var listed = (_app.Media?.Tracks ?? []).Where(track => LyricLeads.Adapted(track.Source) is not null).Select(track => track.AppId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var apps = playing.Where(app => !listed.Contains(app.AppId) && LyricLeads.AdaptedApp(app.AppId) is null && LyricLeads.Added(S.LyricPlayers, app.AppId) is null)
            .OrderBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        foreach (var app in apps)
            menu.Items.Add(AppMenuItem(app.Name, IgnoredAppDetail(app), app.Path, () => AddLyricPlayer(app.AppId, app.Name, app.Path)));
        if (apps.Count == 0) menu.Items.Add(new MenuItem { Header = Loc.T("没有正在播放的其他应用", "No other app is playing"), IsEnabled = false });
        AddBrowseItem(menu, Loc.T("选择播放器", "Choose a player"), async path =>
        {
            var app = await MediaSessions.ForExecutableAsync(playing, path, AppName(System.IO.Path.GetFileNameWithoutExtension(path), path));
            if (IsLoaded && _page == 6) AddLyricPlayer(app.AppId, app.Name, path);
        });
        menu.IsOpen = true;
    }
    // Adds a player and opens its row; one that already has a row is not added again, its row opens.
    private void AddLyricPlayer(string appId, string name, string path)
    {
        if (LyricLeads.AdaptedApp(appId) is { } listed && Enum.TryParse(listed, out MusicPlayerKind kind))
        {
            if (_playerRows.TryGetValue(kind, out var show)) show();
            return;
        }
        if (LyricLeads.Added(S.LyricPlayers, appId) is { } added) appId = added.AppId;
        else
        {
            if (S.LyricPlayers.Count >= AppPresets.MaximumLyricPlayers) return;
            Change(s => s.LyricPlayers.Add(new(appId, name, path)), DeckRefresh.LyricLead);
        }
        _lyricPlayerOpen.Add(appId); RefreshLyricPlayers();
        _lyricPlayersHost?.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => _lyricPlayersHost.BringIntoView());
    }
}
