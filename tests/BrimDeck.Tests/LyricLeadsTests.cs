using BrimDeck.Core;

// How far each player's lyrics are moved (LyricLeads): which player a song belongs to, what is kept, what may be typed, and that
// every lookup by track moves by the same amount.
static class LyricLeadsTests
{
    public static void Run(Action<string, bool> check)
    {
        var settings = new DeckSettings
        {
            PlayerLyricLeads = new() { ["Netease"] = .374, ["AppleMusic"] = .2, ["Kugou"] = -9, ["Cloudy"] = 0, ["QqMusic"] = double.NaN, ["Unknown"] = 1 },
            LyricPlayers = [new(" Chrome ", "Google Chrome", "", .5), new("chrome", "Again", "", 1), new("QQMusic.exe", "QQ"), new(""), null!,
                new("BroNekoX.QueMusic", "QueMusic", "", 7), new("foobar2000.exe", "foobar2000", "", -.05)]
        };
        settings.Normalize();
        check("Lyric leads keep listed players off their default, in hundredths within the limit",
            settings.PlayerLyricLeads.Count == 2 && settings.PlayerLyricLeads["Netease"] == .37 && settings.PlayerLyricLeads["Kugou"] == -3);
        check("Added players are unique, within the limit and never a listed player",
            settings.LyricPlayers.Select(player => (player.AppId, player.Lead)).SequenceEqual([("Chrome", .5), ("BroNekoX.QueMusic", 3), ("foobar2000.exe", -.05)]));
        var copy = settings.Copy(); copy.PlayerLyricLeads.Clear(); copy.LyricPlayers.Clear();
        check("Copied settings have lyric leads of their own", settings.PlayerLyricLeads.Count == 2 && settings.LyricPlayers.Count == 3);

        double For(string source, string appId) => LyricLeads.For(settings, new MediaTrack { Source = source, AppId = appId });
        check("A song takes its player's lead: a listed one's or its default, an added one's by id or executable, else none",
            For("网易云音乐", "cloudmusic.exe") == .37 && For("Apple Music", "AppleInc.AppleMusicWin_nzyj5cx40ttqa!App") == .2 && For("QQ 音乐", "QQMusic.exe") == 0
            && For("Google Chrome", "chrome.exe") == .5 && For("QueMusic", "BroNekoX.QueMusic") == 3 && For("foobar2000", "foobar2000") == -.05
            && For("Microsoft Edge", "MSEdge") == 0 && For("Other", "") == 0 && LyricLeads.For(settings, null) == 0);
        LyricPlayer[] byId = [new("top.izuna.foliamajor", "Folia", @"D:\Program Files\Folia\Folia.exe", .1)];
        check("A player added under an id of its own is also known by its executable",
            LyricLeads.Added(byId, "top.izuna.foliamajor") is not null && LyricLeads.Added(byId, "Folia.exe") is not null && LyricLeads.Added(byId, "Other.exe") is null);
        check("An application's id names its listed player",
            LyricLeads.AdaptedApp("kugou.exe") == "Kugou" && LyricLeads.AdaptedApp("cloudmusic.exe") == "Netease" && LyricLeads.AdaptedApp("bodian_pc.exe") == "Bodian"
            && LyricLeads.AdaptedApp("汽水音乐") == "SodaMusic" && LyricLeads.AdaptedApp("Cloudy.exe") == "Cloudy" && LyricLeads.AdaptedApp("Chrome") is null && LyricLeads.AdaptedApp("") is null);

        check("Typed seconds are read with full-width characters and a unit, rounded and limited; anything else is refused",
            LyricLeads.Parse("0.37") == .37 && LyricLeads.Parse("－1。25") == -1.25 && LyricLeads.Parse(" +.5 秒") == .5 && LyricLeads.Parse("0.335") == .34
            && LyricLeads.Parse("9") == 3 && LyricLeads.Parse("-9") == -3 && LyricLeads.Parse("１．５") == 1.5
            && new[] { null, "", "-", "abc", "1,5", "1e1", "NaN" }.All(typed => LyricLeads.Parse(typed) is null));

        var lyrics = Lyrics.Parse("[00:10.00]一二\n[00:20.00]三四", null, 60, "test");
        var track = new MediaTrack { Source = "网易云音乐", State = MediaState.Paused, End = TimeSpan.FromSeconds(60) };
        var now = DateTimeOffset.UtcNow;
        // Every lookup by track at one position and lead, as the line's index they answer with.
        bool Shows(Lyrics from, MediaTrack song, double position, double lead, int index)
        {
            var at = song with { ReportedPosition = TimeSpan.FromSeconds(position) };
            string text = index < 0 ? "♪" : from.Lines[index].Text;
            var following = from.Following(at, now, null, lead);
            return from.At(at, now, null, lead).Current == text && from.Around(at, now, 1, 1, null, lead).Current == text
                && from.IndexAt(at, position, lead) == index && from.Karaoke(at, now, null, true, lead).Words?[0].Time == (index < 0 ? null : from.Lines[index].Seconds)
                && (index + 1 < from.Lines.Count ? following is { } next && next.Text == from.Lines[index + 1].Text : following is null);
        }
        check("Every lookup moves by the lead: earlier, later, and to the hundredth at a line's start",
            Shows(lyrics, track, 9.7, 0, -1) && Shows(lyrics, track, 9.7, .3, 0) && Shows(lyrics, track, 9.68, .3, -1)
            && Shows(lyrics, track, 20.5, -.51, 0) && Shows(lyrics, track, 20.5, -.5, 1) && Shows(lyrics, track, .5, -3, -1));
        var clip = track with { Source = "QQ 音乐" };
        check("A QQ preview moves by the lead on the song's own time, and without its start has no next line to wait for",
            Shows(lyrics with { QqPreview = true, QqPreviewStart = 15 }, clip, 4.7, .3, 1) && Shows(lyrics with { QqPreview = true, QqPreviewStart = 15 }, clip, 4.7, 0, 0)
            && (lyrics with { QqPreview = true }).Following(clip, now, null, .3) is null);
    }
}
