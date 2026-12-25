using System.Windows;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace ReadmeMedia;

internal sealed partial class Renderer
{
    // A track change borrows room for its title without changing the saved middle text or covering the row.
    private async Task CheckTrackNotice()
    {
        _settings.Animations = false;
        _settings.MusicTrackNotice = _settings.MusicTrackNoticeInPart = true;
        _settings.MusicText = CompactMusicText.None;
        _settings.NotchClock = _settings.CapsuleClock = true;
        _settings.NotchWidth = _settings.CapsuleWidth = 620;
        double Width() => ((CollapsedShape)Program.GetProperty(_deck, "Collapsed")!).Surface.Width;
        object? Title() => Program.Field(_deck, "_compactMarquee");
        foreach (var (style, auto) in new[] { (CompactStyle.Notch, true), (CompactStyle.Capsule, false) })
        {
            _settings.Style = style;
            _settings.SetCompactAutoWidth(style, auto);
            _deck.ApplySettings();
            _deck.SetExpanded(false, true);
            await Settle();
            double before = Width();
            if (Title() is not null || !(bool)Program.GetProperty(_deck, "TrackInPartPossible")!)
                throw new InvalidOperationException($"{style}: expected a music area with no permanent title");
            var item = new AttentionItem { Lane = "main", Key = "track", Kind = AttentionKind.Track, Level = NoticeLevel.Plain };
            Program.Call(_deck, "AttentionStarted", [typeof(AttentionItem)], item);
            await Settle();
            if (Title() is not FrameworkElement { ActualWidth: > 0 } title || !title.IsVisible
                || !Equals(Program.GetProperty(title, "Text"), _track.CaptionFor(_settings.MusicCaptionOrder))
                || Program.Field(_deck, "_compactClock") is not FrameworkElement { IsVisible: true }
                || item.Payload is not null || (auto ? Width() <= before : Width() != before))
                throw new InvalidOperationException($"{style}: expected a temporary title beside the clock, width {before} -> {Width()}");
            Program.Call(_deck, "AttentionEnded", [typeof(AttentionItem)], item);
            await Settle();
            if (Title() is not null || Width() != before || _settings.MusicText != CompactMusicText.None)
                throw new InvalidOperationException($"{style}: the title or its space remained after the notice");
            Console.WriteLine($"PASS {style}: temporary track title, auto width={auto}");
        }
    }

    // Exercise hover and click on ordinary notifications and copy notices with the real panel off screen.
    private async Task CheckNoticeOpening()
    {
        var center = Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!;
        Program.SetProperty(app, "Notices", center);
        var hub = (NoticeHub)Program.GetProperty(center, "Hub")!;
        var ordinary = hub.Receive(new NoticeInput
        {
            Origin = NoticeOrigin.Windows, AppKey = "windows:Download", AppName = "Download",
            InstanceKey = "windows:Download:1", Title = "file.docx", Body = "195.89 MB / 4.00 GB"
        }, _now).Notice!;
        _settings.Animations = _settings.NoticeHoverStays = false;
        _settings.NotchNotices = _settings.CapsuleNotices = _settings.ClipboardPage = true;
        var copy = hub.Receive(ClipboardNotice.Input(new ClipEntry { Text = "sample" }, _now), _now).Notice!;
        _settings.DefaultPage = DefaultDeckPage.Music;
        foreach (var style in new[] { CompactStyle.Capsule, CompactStyle.Notch })
        foreach (var notice in new[] { ordinary, copy })
        foreach (bool page in new[] { false, true })
        foreach (bool click in new[] { false, true })
        // With the switch off, a notice opens the page the panel opens on otherwise; copy notices never open the notices page.
        foreach (bool opens in notice == ordinary ? new[] { true, false } : [true])
        {
            _settings.NoticeOpensPage = opens;
            _settings.Style = style;
            _settings.NoticesPage = page;
            _settings.ClickToExpand = click;
            _settings.OpenDelay = 200;
            // A second display can have the opposite settings from the current profile.
            if (style == CompactStyle.Notch)
            {
                var profile = new DeckProfile { Values = Profiles.Values(_settings) };
                _settings.Profiles.Add(profile);
                Program.SetProperty(_deck, "Profile", profile.Id);
                _settings.NoticesPage = !page;
                _settings.ClickToExpand = !click;
                _settings.OpenDelay = 0;
            }
            _deck.ApplySettings();
            await Settle();
            var window = (Window)Activator.CreateInstance(Type.GetType("BrimDeck.IslandNotice, BrimDeck")!, Program.Any, null, [_deck, app], null)!;
            Program.SetField(_deck, "_noticeWindow", window);
            Program.SetField(window, "_item", new AttentionItem { Lane = "main", Key = notice.Id, Kind = AttentionKind.Notice, Payload = notice, Level = notice.Level });
            Program.Call(window, "Layout", [typeof(bool)], false);
            // A hidden window cannot receive mouse input. Check the hover timer, then invoke its opening path directly.
            Program.Call(window, "RestHover", [typeof(bool)], true);
            var timer = Program.Field(window, "_hoverOpen")!;
            bool armed = (bool)Program.GetProperty(timer, "IsEnabled")!;
            Program.Call(timer, "Stop", []);
            string test = $"{style}, {notice.AppKey}, notices page={page}, click={click}, opens page={opens}";
            if (armed == click || armed && (TimeSpan)Program.GetProperty(timer, "Interval")! != TimeSpan.FromMilliseconds(200))
                throw new InvalidOperationException($"Wrong hover behavior: {test}");
            if (click) Program.Call(window, "Activate", [typeof(bool)], false);
            else Program.Call(window, "OpenPage", [typeof(bool), typeof(bool), typeof(bool)], false, false, false);
            var expected = notice == copy
                ? (click ? DeckPage.Clipboard : DeckPage.Music)
                : (page && opens ? DeckPage.Notices : DeckPage.Music);
            if (!_deck.IsExpanded || !expected.Equals(Program.GetProperty(_deck, "CurrentPage")) || Program.Field(window, "_item") is not null)
                throw new InvalidOperationException($"Notice did not hand over to {expected}: {test}");
            Console.WriteLine($"PASS {test} -> {expected}");
            Program.SetField(_deck, "_noticeWindow", null);
            window.Close();
            _deck.SetExpanded(false, true);
            await Settle();
        }

        // A rain alert with the weather page off opens the panel as any notice does, and is read only where the notice comes up.
        Program.SetProperty(_deck, "Profile", null);
        _settings.NoticesPage = true; _settings.WeatherPage = false; _settings.ClickToExpand = false;
        foreach (bool opens in new[] { false, true })
        {
            _settings.NoticeOpensPage = opens;
            _deck.ApplySettings();
            await Settle();
            var rain = hub.Receive(new NoticeInput
            {
                Origin = NoticeOrigin.Internal, AppKey = NoticeKeys.Internal("weather"), AppName = "Weather",
                InstanceKey = "weather:rain:" + opens, Title = "Rain in 25 min"
            }, _now).Notice!;
            Program.Call(_deck, "OpenWeatherRainPage", [typeof(bool), typeof(Notice), typeof(bool)], false, rain, true);
            var expected = opens ? DeckPage.Notices : DeckPage.Music;
            if (!_deck.IsExpanded || !expected.Equals(Program.GetProperty(_deck, "CurrentPage")) || rain.Viewed != opens)
                throw new InvalidOperationException($"Rain alert, opens page={opens}: page {Program.GetProperty(_deck, "CurrentPage")}, read {rain.Viewed}");
            Console.WriteLine($"PASS rain alert, weather page off, opens page={opens} -> {expected}, read={rain.Viewed}");
            _deck.SetExpanded(false, true);
            await Settle();
        }
    }
}
