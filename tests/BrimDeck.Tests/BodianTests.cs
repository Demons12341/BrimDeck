using BrimDeck.Core;

internal static class BodianTests
{
    // Lines as Bodian Music 1.1.7 writes them (the song line cut after the fields that are read, as the regex stops there).
    private const string SongLine = "2026-12-17 20:43:23.065 [I] 歌曲的完整参数信息:{id: 51387397, name: 偏爱, albumId: 55897, album: 爱情部落格 情歌精选辑, "
        + "albumPic: https://img4.kuwo.cn/star/albumcover/800/71/59/2245397031.webp, albumPic120: https://img4.kuwo.cn/star/albumcover/240/71/59/2245397031.webp, "
        + "artist: 张芸京, artistId: 5219, artistPic: https://img3.kuwo.cn/star/starheads/800/s4s86/0/535818933.webp, "
        + "artists: [{id: 5219, name: 张芸京, pic: https://img4.kuwo.cn/star/starheads/120/s4s86/0/535818933.jpg}], duration: 212, releaseDate: 2008-01-01, mvduration: 0, psrc: 推荐, lsrc: }";

    public static async Task Run(Action<string, bool> check)
    {
        var song = BodianLog.Parse(SongLine);
        check("Bodian's song line gives the song's Kuwo ID, title, artist, album, cover and length",
            song is { Kind: BodianLogKind.Song, SongId: "bodian:51387397", Title: "偏爱", Artist: "张芸京", Album: "爱情部落格 情歌精选辑", DurationSeconds: 212 }
            && song.CoverUrl == "https://img4.kuwo.cn/star/albumcover/800/71/59/2245397031.webp"
            && song.At == new DateTimeOffset(new DateTime(2026, 12, 17, 20, 43, 23, 65, DateTimeKind.Local)));
        check("Bodian's play, stop, toggle, start and exit lines are read; others are not",
            BodianLog.Parse("2026-12-17 20:43:23.338 [I] mpv playing event=true")?.Kind == BodianLogKind.Playing
            && BodianLog.Parse("2026-12-17 20:43:23.339 [I] mpv playing event=false")?.Kind == BodianLogKind.Stopped
            && BodianLog.Parse("2026-12-17 20:50:29.183 [I] togglePlay current playing=true")?.Kind == BodianLogKind.Toggle
            && BodianLog.Parse("2026-12-17 20:56:41.700 [I] debugPrint/ [main.<fn>.<fn>:94] initLogger init finish")?.Kind == BodianLogKind.Start
            && BodianLog.Parse("2026-12-17 20:56:27.091 [I] home/exit [_HomePageState.appDestroy:223] start exit")?.Kind == BodianLogKind.Exit
            && BodianLog.Parse("2026-12-17 20:56:27.108 [I] home/exit [_HomePageState.appDestroy:233] end") is null
            && BodianLog.Parse("2026-12-17 20:43:23.339 [I] debugPrint/ [main.<fn>.<fn>:94] _audioPlayerListener===false=") is null
            && BodianLog.Parse("mpv playing event=true") is null);

        var t0 = song!.At;
        BodianLogEvent At(BodianLogKind kind, double seconds) => new(kind, t0.AddSeconds(seconds));
        var state = new BodianLogState().Apply(song).Apply(At(BodianLogKind.Stopped, 0)).Apply(At(BodianLogKind.Playing, 3))
            .Apply(At(BodianLogKind.Stopped, 13)).Apply(At(BodianLogKind.Playing, 20));
        check("Bodian's position is the time played since the song loaded, running on from the last play",
            state.Track is { Playing: true, Played.TotalSeconds: 10, SongId: "bodian:51387397" } && state.Track.At == t0.AddSeconds(20) && state.Songs == 1);
        var next = state.Apply(song with { At = t0.AddSeconds(30), SongId = "bodian:1" });
        check("A new song line starts the position again, paused until a play line",
            next.Track is { Playing: false, Played.TotalSeconds: 0, SongId: "bodian:1" } && next.Songs == 2);
        check("Bodian quitting or starting again leaves no song",
            state.Apply(At(BodianLogKind.Exit, 40)).Track is null && state.Apply(At(BodianLogKind.Start, 40)).Track is null);
        check("Bodian's play time never runs past the song's length",
            new BodianLogState().Apply(song).Apply(At(BodianLogKind.Playing, 0)).Apply(At(BodianLogKind.Stopped, 500)).Track?.Played.TotalSeconds == 212);

        // The progress bar, on a 100-second song: a percent is a second, and the bar shows the rounded share.
        var hundred = song with { DurationSeconds = 100 };
        var playing = new BodianLogState().Apply(hundred).Apply(At(BodianLogKind.Playing, 0)).ApplySlider(0, t0);
        var stepped = playing.ApplySlider(1, t0.AddSeconds(0.7));
        check("A step of the bar while playing puts the position at the middle between the two percents, 0.2 seconds on",
            playing.Track is { Played.TotalSeconds: 0 } && playing.Track.At == t0
            && stepped.Track is { Playing: true, Played.TotalSeconds: .7 } && stepped.Track.At == t0.AddSeconds(0.7));
        var sought = stepped.ApplySlider(60, t0.AddSeconds(10));
        check("A jump of the bar (a seek) moves the position to the percent, and the next step puts it exactly",
            sought.Track is { Played.TotalSeconds: 60.2 } && sought.Track.At == t0.AddSeconds(10)
            && sought.ApplySlider(61, t0.AddSeconds(10.8)).Track is { Played.TotalSeconds: 60.7 });
        check("A value within half a percent of the running position leaves it running",
            stepped.ApplySlider(5, t0.AddSeconds(5.2)).Track is { Played.TotalSeconds: .7 } kept && kept.At == t0.AddSeconds(0.7));
        var paused = stepped.Apply(At(BodianLogKind.Stopped, 2)).ApplySlider(30, t0.AddSeconds(4));
        check("A seek while paused moves the position and leaves the song paused",
            paused.Track is { Playing: false, Played.TotalSeconds: 30 });
        var late = paused.Apply(At(BodianLogKind.Playing, 3.5));
        check("A play line read after the bar moved keeps the bar's position and time",
            late.Track is { Playing: true, Played.TotalSeconds: 30 } && late.Track.At == t0.AddSeconds(4)
            && late.Apply(At(BodianLogKind.Stopped, 6)).Track is { Playing: false, Played.TotalSeconds: 32 });
        var own = stepped.Seek(TimeSpan.FromSeconds(1.6), t0.AddSeconds(1));
        check("BrimDeck's own seek sets the position exactly, and the bar's report of it, a step in look, keeps it",
            own.Track is { Played.TotalSeconds: 1.6 } && own.Track.At == t0.AddSeconds(1)
            && own.ApplySlider(2, t0.AddSeconds(1.05)).Track is { Played.TotalSeconds: 1.6 } confirmed && confirmed.At == t0.AddSeconds(1));
        var far = stepped.Seek(TimeSpan.FromSeconds(60.3), t0.AddSeconds(10)).ApplySlider(60, t0.AddSeconds(10.1));
        check("After BrimDeck's own seek the bar's next step puts the position exactly again",
            far.Track is { Played.TotalSeconds: 60.3 } && far.ApplySlider(61, t0.AddSeconds(10.9)).Track is { Played.TotalSeconds: 60.7 });
        check("A seek past the song's end stops at its length",
            stepped.Seek(TimeSpan.FromSeconds(500), t0.AddSeconds(2)).Track is { Played.TotalSeconds: 100 });
        check("A bar value from before the song loaded is not the song's",
            new BodianLogState().ApplySlider(40, t0.AddSeconds(-1)).Apply(hundred).ApplySlider(40, t0.AddSeconds(-1)).Track is { Played.TotalSeconds: 0 });

        check("Bodian's song IDs give the Kuwo ID; other players' do not",
            BodianLog.KuwoId("bodian:51387397") == "51387397" && BodianLog.KuwoId("netease:51387397") == "" && BodianLog.KuwoId("bodian:") == "" && BodianLog.KuwoId("bodian:1a") == "");
        check("Kuwo's WebP album picture is asked for as JPEG",
            BodianLog.JpegCover("https://img4.kuwo.cn/star/albumcover/800/71/59/2245397031.webp") == "https://img4.kuwo.cn/star/albumcover/800/71/59/2245397031.jpg"
            && BodianLog.JpegCover("https://example.com/a.png") == "https://example.com/a.png");

        // Key 031 (octal) is 25: a word <a,b> starts (a + b) / 4 ms after its line and lasts (a − b) / 10 ms. The <0,0> row at the
        // second line's time is the first line's translation; the one at 0 has no sung line beside it and stays as text.
        const string Lrc = "[ti:测试]\n[kuwo:031]\n[00:00.000]<0,0>仅<0,0>文字\n[00:01.000]<2500,-2500>你<2500,-500>(好)\n[00:03.500]<0,0>译<0,0>文\n[00:03.500]<5000,-5000>啊\n";
        var lyrics = LyricsService.ParseKuwo(Lrc, 60);
        check("Kuwo's word-timed lyric is decoded with its key, a word may hold a bracket, and translations are left out",
            lyrics.Source == LyricsService.BodianSource && lyrics.Synced && lyrics.Lines.Count == 3
            && lyrics.Lines[0] is { Seconds: 0, Text: "仅文字", Words: null }
            && lyrics.Lines[1] is { Seconds: 1, Text: "你(好)" } && lyrics.Lines[1].Words is [{ Time: 1, Count: 1, Duration: .5 }, { Time: 1.5, Count: 3, Duration: .3 }]
            && lyrics.Lines[2] is { Seconds: 3.5, Text: "啊" } && lyrics.Lines[2].Words is [{ Time: 3.5, Duration: 1 }]);
        check("Kuwo's lyric without a key is plain LRC",
            LyricsService.ParseKuwo("[00:01.00]第一句\n[00:02.50]第二句", 60).Lines is [{ Seconds: 1, Text: "第一句" }, { Seconds: 2.5, Text: "第二句" }]);

        // The log as the player writes it: a poll goes on from the end of the last whole line, so the first line after it is read
        // (a play key's line came first and was lost once), and a line still being written waits for the next poll.
        string toggle = "2026-12-17 21:18:50.763 [I] togglePlay current playing=true\n", stop = "2026-12-17 21:18:50.764 [I] mpv playing event=false\n";
        var text = System.Text.Encoding.UTF8.GetBytes("junk from an earlier line\n" + SongLine + "\n" + "2026-12-17 20:43:24.000 [I] mpv playing event=true\n");
        var more = System.Text.Encoding.UTF8.GetBytes(toggle + stop[..20]);
        using var log = new MemoryStream();
        log.Write(text); log.Write(more);
        var (first, started, resume) = await BodianLog.ReadLinesAsync(log, 5, text.Length, true, new(), CancellationToken.None);
        var (second, _, after) = await BodianLog.ReadLinesAsync(log, resume, log.Length, false, first, CancellationToken.None);
        check("Bodian's log is read from a window's first whole line, a poll reads the line right after the last one, and a line being written waits",
            !started && first.Track is { Playing: true } && resume == text.Length && second.Toggles == 1 && second.Track is { Playing: true }
            && after == text.Length + System.Text.Encoding.UTF8.GetByteCount(toggle));

        // The logger writes to the highest numbered log_<n>.log and goes on to the next when one is full (#625).
        check("Bodian's log files are the log_<n>.log ones, by number, the last the one written to",
            BodianLog.LogFiles([@"C:\l\log_10.log", @"C:\l\log_2.log", @"C:\l\log_.log", @"C:\l\log_a.log", @"C:\l\old.log", @"C:\l\log_0.log"])
                is [@"C:\l\log_0.log", @"C:\l\log_2.log", @"C:\l\log_10.log"]
            && BodianLog.Number("log_7.log") == 7 && BodianLog.Number("log_7.log.bak") == -1);
        static MemoryStream Lines(string text) => new(System.Text.Encoding.UTF8.GetBytes(text));
        string play = "2026-12-17 20:43:24.000 [I] mpv playing event=true\n", pause = "2026-12-17 20:43:30.000 [I] mpv playing event=false\n";
        string filler = string.Concat(Enumerable.Repeat("2026-12-17 20:43:25.000 [I] debugPrint/ something else\n", 40));
        using (MemoryStream older = Lines(SongLine + "\n" + play), newer = Lines(filler + pause))
        {
            var (replayed, end) = await BodianLog.ReplayAsync([older, newer], new(), 256, 1 << 20, CancellationToken.None);
            check("A song loaded before the player went on to its newest log file is found in the file before, and the newest's lines follow",
                replayed.Track is { SongId: "bodian:51387397", Playing: false, Played.TotalSeconds: 6 } && end == newer.Length && replayed.Songs == 1);
        }
        using (MemoryStream older = Lines(SongLine + "\n" + play), newer = Lines("2026-12-17 20:56:41.700 [I] debugPrint/ [main.<fn>.<fn>:94] initLogger init finish\n" + filler))
        {
            var (restarted, _) = await BodianLog.ReplayAsync([older, newer], new(), 256, 1 << 20, CancellationToken.None);
            check("A start of the player in the newest log file ends the song of the file before", restarted.Track is null);
        }
        using (MemoryStream older = Lines(SongLine + "\n" + play), newer = Lines(filler))
        {
            var (cut, end) = await BodianLog.ReplayAsync([older, newer], new(), 256, newer.Length, CancellationToken.None);
            check("The files before the newest are looked in only within the budget", cut.Track is null && end == newer.Length);
        }

        check("Bodian's process is shown as 波点音乐",
            MediaAppTarget.DisplayName("bodian_pc", _ => null) == "波点音乐" && MediaAppTarget.DisplayName("bodian_pc.exe", _ => null) == "波点音乐"
            && MediaAppTarget.ProcessName("bodian_pc.exe") == "bodian_pc");
    }
}
