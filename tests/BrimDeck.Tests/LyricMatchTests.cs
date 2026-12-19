using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using BrimDeck.Core;

// Which provider song a track takes (LyricsService.FitOf), and the lyrics KuGou keeps (KugouLocalLyrics).
internal static class LyricMatchTests
{
    public static async Task Run(Action<string, bool> check)
    {
        await Matching(check);
        await KugouLocal(check);
    }

    private static object Row(string title, string artist, double duration, string lyric) => new { trackName = title, artistName = artist, duration, syncedLyrics = lyric };

    private static async Task<(Lyrics Lyrics, List<Uri> Requested)> Searched(MediaTrack track, params object[] rows)
    {
        using var handler = new Handler(uri => uri.Host == "lrclib.net" && uri.AbsolutePath == "/api/search"
            ? new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(rows)) }
            : uri.Host == "lrclib.net" ? new(HttpStatusCode.NotFound) : new(HttpStatusCode.OK) { Content = new StringContent("{}") });
        using var http = new HttpClient(handler); using var service = new LyricsService(http);
        return (await service.FindAsync(track, true, default), handler.Requested);
    }

    private static async Task Matching(Action<string, bool> check)
    {
        var track = new MediaTrack { Source = "Spotify", Title = "Song", Artist = "Artist", End = TimeSpan.FromSeconds(200) };
        string Current(Lyrics lyrics) => lyrics.At(1.5).Current;

        var original = await Searched(track, Row("Song (Live)", "Artist", 200, "[00:01]live"), Row("Song", "Artist", 201, "[00:01]original"));
        var version = await Searched(track with { Title = "Song - Remastered 2011 (feat. Guest)" }, Row("Song (Live)", "Artist", 200, "[00:01]live"));
        check("Title matching prefers exact title, allows trailing version notes, and rejects distinct titles or name dashes",
            Current(original.Lyrics) == "original" && Current(version.Lyrics) == "live"
            && (await Searched(track, Row("Song Two", "Artist", 200, "[00:01]x"))).Lyrics.Lines.Count == 0
            && (await Searched(track with { Title = "Back - Home" }, Row("Back", "Artist", 200, "[00:01]x"))).Lyrics.Lines.Count == 0);

        check("Accompaniment tracks match only when requested, and >2s duration differences are rejected",
            (await Searched(track, Row("Song (伴奏)", "Artist", 200, "[00:01]x"), Row("Song (Instrumental)", "Artist", 200, "[00:01]x"))).Lyrics.Lines.Count == 0
            && Current((await Searched(track with { Title = "Song (伴奏)" }, Row("Song (伴奏)", "Artist", 200, "[00:01]accompaniment"))).Lyrics) == "accompaniment"
            && (await Searched(track, Row("Song", "Artist", 203, "[00:01]x"))).Lyrics.Lines.Count == 0);

        var chinese = new MediaTrack { Source = "Spotify", Title = "晴天", Artist = "周杰伦", End = TimeSpan.FromSeconds(269) };
        var duet = track with { Artist = "Artist / Guest" };
        var shared = await Searched(duet, Row("Song", "Artist", 200, "[00:01]lead"), Row("Song", "Guest & Artist", 200, "[00:01]both"));
        check("Artist matching handles Traditional/Simplified, duet overlap preference, and short/long artist forms",
            Current((await Searched(chinese, Row("晴天", "周杰倫", 270, "[00:01]故事的小黄花"))).Lyrics) == "故事的小黄花"
            && Current(shared.Lyrics) == "both"
            && Current((await Searched(duet, Row("Song", "Artist", 200, "[00:01]lead"))).Lyrics) == "lead"
            && (await Searched(duet, Row("Song", "Someone", 200, "[00:01]x"))).Lyrics.Lines.Count == 0
            && Current((await Searched(track with { Artist = "G.E.M. 邓紫棋" }, Row("Song", "邓紫棋", 200, "[00:01]gem"))).Lyrics) == "gem");

        var anonymous = track with { Artist = "" };
        var found = await Searched(anonymous, Row("Song", "Whoever", 200, "[00:01]anonymous"));
        var unknown = await Searched(anonymous with { End = TimeSpan.Zero }, Row("Song", "Whoever", 200, "[00:01]x"));
        check("Artistless tracks search by title and duration only, and skip lookup when both artist and duration are missing",
            Current(found.Lyrics) == "anonymous" && found.Requested.All(uri => uri.AbsolutePath != "/api/get")
            && found.Requested.Any(uri => uri.AbsolutePath == "/api/search")
            && unknown.Lyrics.Lines.Count == 0 && unknown.Requested.Count == 0);
    }

    private const string Hash = "0123456789abcdef0123456789abcdef";
    private const string Krc = "[ti:测试歌]\n[ar:歌手]\n[total:0]\n[offset:0]\n[1000,2000]<0,1000,0>第一<1000,1000,0>句\n[3500,1500]<0,1500,0>第二句\n[12000,1000]<0,1000,0>第三句";

    internal static byte[] KrcFile(string text)
    {
        byte[] key = [0x40, 0x47, 0x61, 0x77, 0x5E, 0x32, 0x74, 0x47, 0x51, 0x36, 0x31, 0x2D, 0xCE, 0xD2, 0x6E, 0x69];
        using var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(Encoding.UTF8.GetBytes("﻿" + text));
        return [.. "krc1"u8, .. packed.ToArray().Select((b, i) => (byte)(b ^ key[i % key.Length]))];
    }

    private static void CheckKugouClock(Action<string, bool> check)
    {
        var now = DateTimeOffset.UtcNow;
        var song = new MediaTrack { Source = "酷狗音乐", Artist = "歌手", Title = "测试歌", State = MediaState.Playing, PositionKnown = false };
        var clock = new KugouLyricClock();
        clock.Observe(song, true, now);
        using var reader = new StringReader("[PlaybackState]\nLastPlayingSongPos=10000\nLastPlayingTitleName=歌手 - 测试歌\n[Other]\nLastPlayingSongPos=1");
        var sample = KugouLyricClock.Parse(reader, now.AddSeconds(-5));
        check("KuGou lyric clock attaches mid-song without adding a seekable timeline",
            sample is { } point && clock.Correct(song, point, now) && clock.Position(now.AddSeconds(1)) == 16 && !song.HasTimeline);
        clock.Observe(song with { State = MediaState.Paused }, false, now.AddSeconds(2));
        check("KuGou pauses the lyric clock", clock.Position(now.AddSeconds(8)) == 17);
        clock.Observe(song, false, now.AddSeconds(8));
        check("KuGou resumes, ignores other tracks, and corrects on the next saved position",
            clock.Position(now.AddSeconds(10)) == 19 && !clock.Correct(song, new(now.AddSeconds(9), "其他歌", 99999), now.AddSeconds(10))
            && clock.Correct(song, new(now.AddSeconds(10), "歌手 - 测试歌", 3000), now.AddSeconds(11)) && clock.Position(now.AddSeconds(11)) == 4);
        check("KuGou matches a lead artist in a duet while requiring the exact version",
            clock.Correct(song, new(now.AddSeconds(11), "歌手、嘉宾 - 测试歌", 6000), now.AddSeconds(11))
            && !clock.Correct(song, new(now.AddSeconds(12), "歌手、嘉宾 - 测试歌 (Live)", 9000), now.AddSeconds(12)));
        clock.Observe(song with { Title = "新歌" }, true, now.AddSeconds(12));
        check("KuGou starts a new clock on skip and rejects an old checkpoint",
            !clock.Correct(song with { Title = "新歌" }, new(now, "歌手 - 新歌", 55000), now.AddSeconds(13)) && clock.Position(now.AddSeconds(13)) == 1);
        clock.Observe(song with { PositionKnown = true, End = TimeSpan.FromSeconds(120) }, false, now.AddSeconds(14));
        check("A real player timeline takes priority over the KuGou lyric clock", !clock.Active);
        var real = song with { PositionKnown = true, End = TimeSpan.FromSeconds(200), ReportedPosition = TimeSpan.FromSeconds(90), PositionAt = now };
        clock.Observe(real, false, now);
        clock.Observe(song, false, now.AddSeconds(1));
        check("A brief loss of the real timeline continues from the last position and rejects older samples",
            clock.Active && clock.Position(now.AddSeconds(2)) == 92 &&
            !clock.Correct(song, new(now.AddSeconds(-1), "歌手 - 测试歌", 2000), now.AddSeconds(2)));
        clock.Observe(real, false, now);
        clock.Observe(song with { Title = "新歌" }, true, now.AddSeconds(1));
        check("A different song never inherits the player's old position", clock.Position(now.AddSeconds(2)) == 1);
        var incomplete = song with { Artist = "" };
        clock = new();
        clock.Observe(incomplete, true, now);
        var saved = new KugouLyricClock.Sample(now.AddSeconds(-1), "歌手 - 测试歌", 50000);
        bool skipped = !clock.Correct(incomplete, saved, now) && clock.LastRead < saved.Written;
        clock.Observe(song, false, now.AddSeconds(1));
        check("Late artist metadata allows the same checkpoint once",
            skipped && clock.Correct(song, saved, now.AddSeconds(1)) && clock.Position(now.AddSeconds(1)) == 52
            && !clock.Correct(song, saved, now.AddSeconds(2)));
    }

    private static async Task KugouLocal(Action<string, bool> check)
    {
        string folder = Path.Combine(Path.GetTempPath(), "BrimDeck.Tests.Kugou." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string online = Convert.ToBase64String(Encoding.UTF8.GetBytes("[00:01.00]在线歌词"));
            using var handler = new Handler(uri => new(HttpStatusCode.OK)
            {
                Content = new StringContent(uri.Host switch
                {
                    "mobiles.kugou.com" => "{\"data\":{\"info\":[{\"hash\":\"" + Hash.ToUpperInvariant() + "\",\"songname\":\"测试歌\",\"singername\":\"歌手\",\"duration\":200}]}}",
                    "krcs.kugou.com" => "{\"candidates\":[{\"id\":\"1\",\"accesskey\":\"0123456789ABCDEF\",\"song\":\"测试歌\",\"singer\":\"歌手\",\"duration\":200000}]}",
                    "lyrics.kugou.com" => "{\"content\":\"" + online + "\"}",
                    _ => "{}"
                })
            });
            using var http = new HttpClient(handler);
            var hashed = new MediaTrack { Source = "酷狗音乐", Title = "名字写法不同", Artist = "别名", End = TimeSpan.FromSeconds(200), SongId = "kugou:" + Hash };
            var named = new MediaTrack { Source = "酷狗音乐", Title = "测试歌", Artist = "歌手", End = TimeSpan.FromSeconds(200) };

            var parsed = LyricsService.ParseKrc(Krc, 200);
            var firstWords = parsed.Lines.First(line => line.Text == "第一句").Words;
            check("KRC keeps each word's time on the song's clock, so the line lights up word by word",
                firstWords is { Count: 2 } && firstWords[0].Time == 1 && firstWords[0].Count == 2 && firstWords[1].Time == 2 && firstWords[1].Count == 1
                && parsed.Lines.First(line => line.Text == "第二句").Words is { Count: 1 } second && second[0].Time == 3.5);
            const string json = """{"content":[{"type":0,"lyricContent":[["reading"]]},{"type":1,"lyricContent":[["译","一"],[""],["译三"]]}]}""";
            string language = "[language:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(json)) + "]\n";
            var bilingual = LyricsService.ParseKrc(language + Krc.Replace("[offset:0]", "[offset:250]"), 200);
            check("KRC keeps word offsets and translations aligned across pauses and empty translations",
                bilingual.Around(1.75, 1, 1) is { Current: "第一句", Translation: "译一" }
                && bilingual.Karaoke(1.75).Words is [{ Time: 1.25, Count: 2, Duration: 1 }, { Time: 2.25, Count: 1 }]
                && bilingual.Karaoke(1.75).Sweep.Sung == 1 && bilingual.Around(4, 1, 1).Translation == ""
                && bilingual.Around(6, 1, 1) is { Current: "♪", Translation: "" } && bilingual.Around(12.5, 1, 1).Translation == "译三");
            var repeated = LyricsService.ParseKrc(language + "[4000,500]A\n[2000,500]B\n[1000,500]A", 0);
            check("KRC pairs translations by original file order even with repeated lyrics and unsorted times",
                repeated.Around(1, 0, 0).Translation == "译三" && repeated.Around(4, 0, 0).Translation == "译一");
            check("Damaged or misaligned KRC metadata leaves the original lyrics usable",
                !LyricsService.ParseKrc(language + "[0,1000]A", 0).HasTranslations
                && LyricsService.ParseKrc("[language:bad]\n[0,1000]<9999999999999999999999,1,0>A", 0).At(.5).Current == "A");
            var translations = Lyrics.WithTranslations(Lyrics.Parse("[00:01]A\n[00:01.4]B\n[00:03]C", null, 0, "test"),
                "[00:01.39]译二\n[00:03]C");
            check("A single translation cannot bleed into a neighboring lyric or duplicate the original",
                translations.Lines.Select(line => line.Translation).SequenceEqual(["", "译二", ""]));
            CheckKugouClock(check);
            var noTimeline = named with { End = TimeSpan.Zero, PositionKnown = false };
            var withTotal = LyricsService.ParseKrc(Krc.Replace("[total:0]", "[total:210500]"), 0);
            check("KuGou bar uses reported time, then KRC total, then the estimated end of the last sung word",
                KugouLyricClock.Duration(named, withTotal) == (200, false)
                && KugouLyricClock.Duration(noTimeline, withTotal) == (210.5, false)
                && KugouLyricClock.Duration(noTimeline, parsed) == (13, true)
                && KugouLyricClock.Duration(noTimeline, Lyrics.Empty) == default
                && KugouLyricClock.Duration(noTimeline, Lyrics.Parse(null, "plain", 0, "test")) == default);
            var shifted = LyricsService.ParseKrc("[offset:-1000]\n[0,4000]<0,2000,0>AB<2000,2000,0>CD", 4);
            check("A word already under way at zero keeps the part sung before playback",
                shifted.Lines[0].Seconds == 0 && shifted.Karaoke(.5).Sweep.Sung == 1.5);
            check("KRC decodes valid files, rejects invalid bytes, and parses lines with long-pause gaps",
                LyricsService.DecodeKrc(KrcFile(Krc)) == Krc && LyricsService.DecodeKrc("krc1broken"u8.ToArray()) is null && LyricsService.DecodeKrc([]) is null
                && parsed.At(1.5).Current == "第一句" && parsed.At(3.2).Current == "第一句" && parsed.At(4).Current == "第二句"
                && parsed.At(6).Current == "♪" && parsed.At(12.5).Current == "第三句");

            using (var service = new LyricsService(http, kugouLyricFolder: () => folder))
            {
                var first = await service.FindAsync(hashed, true, default);
                var written = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                service.KugouLyricsWritten += () => written.TrySetResult();
                await File.WriteAllBytesAsync(Path.Combine(folder, $"歌手 - 测试歌-{Hash}-1-0000000A.krc"), KrcFile(Krc));
                bool raised = await Task.WhenAny(written.Task, Task.Delay(5000)) == written.Task;
                int requests = handler.Requested.Count;
                var local = await service.FindAsync(hashed, true, default);
                check("KuGou falls back online until local KRC is written, then notifies and serves locally without network",
                    first.Source == "酷狗音乐" && raised && local.Source == LyricsService.KugouLocalSource
                    && local.At(1.5).Current == "第一句" && handler.Requested.Count == requests);
            }
            using (var service = new LyricsService(http, kugouLyricFolder: () => folder))
            {
                handler.Requested.Clear();
                check("Local KRC matches by title/artist offline and rejects mismatched hash or title variants",
                    (await service.FindAsync(named, true, default)).Source == LyricsService.KugouLocalSource && handler.Requested.Count == 0
                    && (await service.FindAsync(hashed with { SongId = "kugou:" + new string('f', 32) }, true, default)).Source == "酷狗音乐"
                    && (await service.FindAsync(named with { Title = "测试歌 (Live)" }, true, default)).Source != LyricsService.KugouLocalSource);
            }
            await File.WriteAllBytesAsync(Path.Combine(folder, $"歌手 - 测试歌-{Hash}-1-0000000A.krc"), KrcFile(Krc.Replace("[total:0]", "[total:150000]")));
            bool mismatchByName, matchByHash, noFolder;
            using (var service = new LyricsService(http, kugouLyricFolder: () => folder))
            {
                mismatchByName = (await service.FindAsync(named, true, default)).Source == "酷狗音乐";
                matchByHash = (await service.FindAsync(hashed, true, default)).Source == LyricsService.KugouLocalSource;
            }
            using (var service = new LyricsService(http))
                noFolder = (await service.FindAsync(hashed, true, default)).Source == "酷狗音乐";
            check("Mismatched KRC duration rejects name match while accepting hash match, and missing folder falls back online",
                mismatchByName && matchByHash && noFolder);
        }
        finally { Directory.Delete(folder, true); }
    }

    private sealed class Handler(Func<Uri, HttpResponseMessage> reply) : HttpMessageHandler
    {
        public readonly List<Uri> Requested = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Requested) Requested.Add(request.RequestUri!);
            return Task.FromResult(reply(request.RequestUri!));
        }
    }
}
