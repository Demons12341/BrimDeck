using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using BrimDeck.Core;

internal static class LocalLyricFilesTests
{
    public static void Run(string root, Action<string, bool> check)
    {
        string dir = Path.Combine(root, "local-lyrics-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            CandidateChecks(check);
            LrcAndEncodingChecks(dir, check);
            KrcChecks(dir, check);
            QrcChecks(dir, check);
            TtmlChecks(dir, check);
            NameFallbackAndSiblingChecks(dir, check);
            Mp3Checks(dir, check);
            FlacChecks(dir, check);
            M4aChecks(dir, check);
            DamagedOversizedAndIoChecks(dir, check);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    private static void CandidateChecks(Action<string, bool> check)
    {
        check("IsCandidate accepts supported lyric and music extensions and rejects _qmts/_qmroma QRC and unrelated files",
            LocalLyricFiles.IsCandidate(@"C:\music\song.lrc")
            && LocalLyricFiles.IsCandidate(@"C:\music\song.LRC")
            && LocalLyricFiles.IsCandidate(@"C:\music\song.krc")
            && LocalLyricFiles.IsCandidate(@"C:\music\song.qrc")
            && LocalLyricFiles.IsCandidate(@"C:\music\song_qm.qrc")
            && LocalLyricFiles.IsCandidate(@"C:\music\song.ttml")
            && LocalLyricFiles.IsCandidate(@"C:\music\song.mp3")
            && LocalLyricFiles.IsCandidate(@"C:\music\song.flac")
            && LocalLyricFiles.IsCandidate(@"C:\music\song.M4A")
            && !LocalLyricFiles.IsCandidate(@"C:\music\song_qmts.qrc")
            && !LocalLyricFiles.IsCandidate(@"C:\music\SONG_QMTS.QRC")
            && !LocalLyricFiles.IsCandidate(@"C:\music\song_qmroma.qrc")
            && !LocalLyricFiles.IsCandidate(@"C:\music\song_QMROMA.qrc")
            && !LocalLyricFiles.IsCandidate(@"C:\music\notes.txt")
            && !LocalLyricFiles.IsCandidate(@"C:\music\song.wav")
            && !LocalLyricFiles.IsCandidate(""));

        check("IsMusicFile recognizes .mp3, .flac, and .m4a only",
            LocalLyricFiles.IsMusicFile("a.mp3")
            && LocalLyricFiles.IsMusicFile("a.FLAC")
            && LocalLyricFiles.IsMusicFile("a.m4a")
            && !LocalLyricFiles.IsMusicFile("a.lrc")
            && !LocalLyricFiles.IsMusicFile("a.qrc")
            && !LocalLyricFiles.IsMusicFile("a.ogg")
            && !LocalLyricFiles.IsMusicFile(""));
    }

    private static void LrcAndEncodingChecks(string dir, Action<string, bool> check)
    {
        const string sampleLrc = "[ti:晴天模拟]\n[ar:测试歌手]\n[al:测试专辑]\n[length: 03:45.50]\n[00:01.00]第一句测试\n[00:05.25]第二句测试\n";

        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var variants = new (string Name, byte[] Bytes)[]
        {
            ("utf8.lrc", new UTF8Encoding(false).GetBytes(sampleLrc)),
            ("utf8bom.lrc", [0xEF, 0xBB, 0xBF, .. new UTF8Encoding(false).GetBytes(sampleLrc)]),
            ("utf16le.lrc", [0xFF, 0xFE, .. Encoding.Unicode.GetBytes(sampleLrc)]),
            ("utf16be.lrc", [0xFE, 0xFF, .. Encoding.BigEndianUnicode.GetBytes(sampleLrc)]),
            ("gb18030.lrc", Encoding.GetEncoding(54936).GetBytes(sampleLrc)),
        };

        bool allEncodingsOk = true;
        foreach (var (name, bytes) in variants)
        {
            string p = Path.Combine(dir, name);
            File.WriteAllBytes(p, bytes);
            var info = LocalLyricFiles.Describe(p);
            var loaded = LocalLyricFiles.Load(p, 225.5, "local-lrc");
            allEncodingsOk &= info is { Title: "晴天模拟", Artist: "测试歌手", Album: "测试专辑", Kind: LocalLyricKind.Line }
                && Math.Abs(info.Seconds - 225.5) < 0.01
                && loaded is { Synced: true, Source: "local-lrc", Lines.Count: 2 }
                && loaded.Lines[0].Text == "第一句测试"
                && loaded.Lines[1].Text == "第二句测试";
        }
        check("LRC detects UTF-8, UTF-8 BOM, UTF-16 LE/BE BOM, and GB18030 encodings with tags and length", allEncodingsOk);

        string enhancedPath = Path.Combine(dir, "enhanced.lrc");
        File.WriteAllText(enhancedPath, "[ti:Word Song]\n[ar:Word Artist]\n[00:01.00]<00:01.00>Hel<00:01.40>lo <00:01.80>world\n", new UTF8Encoding(false));
        var enhancedInfo = LocalLyricFiles.Describe(enhancedPath);
        var enhancedLoaded = LocalLyricFiles.Load(enhancedPath, 60, "local-a2");
        check("Enhanced LRC with <mm:ss.xx> tags reports Kind.Word and parses per-word timings",
            enhancedInfo is { Title: "Word Song", Artist: "Word Artist", Kind: LocalLyricKind.Word }
            && enhancedLoaded is { Synced: true, Source: "local-a2", Lines: [{ Text: "Hello world", Words.Count: 3 }] });

        string plainPath = Path.Combine(dir, "Plain Artist - Plain Title.lrc");
        File.WriteAllText(plainPath, "[al:Plain Album]\nLine one without stamp\nLine two without stamp\n", new UTF8Encoding(false));
        var plainInfo = LocalLyricFiles.Describe(plainPath);
        var plainLoaded = LocalLyricFiles.Load(plainPath, 0, "local-plain");
        check("Plain LRC without timestamps reports Kind.Plain, strips metadata lines, and loads unsynced lines",
            plainInfo is { Title: "Plain Title", Artist: "Plain Artist", Album: "Plain Album", Kind: LocalLyricKind.Plain }
            && plainLoaded is { Synced: false, Source: "local-plain", Lines.Count: 2 }
            && plainLoaded.Lines[0].Text == "Line one without stamp");

        string headerOnlyPath = Path.Combine(dir, "header-only.lrc");
        File.WriteAllText(headerOnlyPath, "[ti:Empty]\n[ar:Nobody]\n[al:None]\n", new UTF8Encoding(false));
        check("Metadata-only LRC with no lyric lines returns null from Describe and Load",
            LocalLyricFiles.Describe(headerOnlyPath) is null
            && LocalLyricFiles.Load(headerOnlyPath, 0, "src") is null);
    }

    private static void KrcChecks(string dir, Action<string, bool> check)
    {
        const string hash = "0123456789abcdef0123456789abcdef";
        string taggedKrc = "[ti:酷狗歌]\n[ar:酷狗歌手]\n[al:酷狗专辑]\n[total:185000]\n[1000,2000]<0,500,0>第<500,500,0>一<1000,1000,0>句\n[4000,1500]<0,1500,0>第二句\n";
        string taggedPath = Path.Combine(dir, $"FallbackA - FallbackT-{hash}-12345-00000000.krc");
        File.WriteAllBytes(taggedPath, EncodeKrc(taggedKrc));
        var taggedInfo = LocalLyricFiles.Describe(taggedPath);
        var taggedLoaded = LocalLyricFiles.Load(taggedPath, 185, "krc-src");
        check("KRC reads header tags, total ms duration, Kind.Word, and parses lyrics with caller source",
            taggedInfo is { Title: "酷狗歌", Artist: "酷狗歌手", Album: "酷狗专辑", Seconds: 185, Kind: LocalLyricKind.Word }
            && taggedLoaded is { Synced: true, Source: "krc-src" }
            && taggedLoaded.At(1.5).Current == "第一句"
            && taggedLoaded.At(4.5).Current == "第二句");

        string untaggedKrc = "[ti:]\n[ar:]\n[total:0]\n[1000,2000]<0,2000,0>无头信息歌词\n";
        string untaggedPath = Path.Combine(dir, $"周某 - 某首歌 -dj版-{hash}-999-0000000A.krc");
        File.WriteAllBytes(untaggedPath, EncodeKrc(untaggedKrc));
        var untaggedInfo = LocalLyricFiles.Describe(untaggedPath);
        check("KRC without [ti]/[ar] falls back to KuGou filename pattern and keeps Unknown Seconds as 0",
            untaggedInfo is { Title: "某首歌 -dj版", Artist: "周某", Seconds: 0, Kind: LocalLyricKind.Word });
    }

    private static void QrcChecks(string dir, Action<string, bool> check)
    {
        string xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <QrcInfos>
            <QrcHeadInfo SaveTime="1400000000" Version="100"/>
            <LyricInfo LyricCount="1">
            <Lyric_1 LyricType="1" LyricContent="[ti:秘境]
            [ar:测试者]
            [al:测试集]
            [offset:500]
            [0,2000]秘(0,500)境(500,500) (1000,200)((1200,200)Live(1400,400))(1800,200)
            [3000,1500]下(3000,500)一(3500,500)句(4000,500)"/>
            </LyricInfo>
            </QrcInfos>
            """;
        string qrcPath = Path.Combine(dir, "测试者 - 秘境 - 215 - 测试集_qm.qrc");
        File.WriteAllBytes(qrcPath, LocalLyricFiles.EncryptQrc(xml));
        var info = LocalLyricFiles.Describe(qrcPath);
        var loaded = LocalLyricFiles.Load(qrcPath, 215, "qq-local");
        check("QRC round-trips encrypt/decrypt, reads tags + filename seconds, handles literal '(' words and [offset:]",
            info is { Title: "秘境", Artist: "测试者", Album: "测试集", Seconds: 215, Kind: LocalLyricKind.Word }
            && loaded is { Synced: true, Source: "qq-local", Lines.Count: 2 }
            && loaded.Lines[0].Text == "秘境 (Live)"
            && Math.Abs(loaded.Lines[0].Seconds - 0.5) < 0.001
            && loaded.Lines[0].Words is { Count: 6 } w0 && w0.Sum(w => w.Count) == loaded.Lines[0].Text.Length
            && Math.Abs(w0[3].Time - 1.7) < 0.001 && Math.Abs(w0[3].Duration - 0.2) < 0.001
            && loaded.Lines[1].Text == "下一句" && Math.Abs(loaded.Lines[1].Seconds - 3.5) < 0.001);

        // Plain LRC instrumental inside local QRC (matches real QQ Music instrumental cache files).
        string instPath = Path.Combine(dir, "演奏家 - 间奏曲 - 99 - 原声带_qm.qrc");
        File.WriteAllBytes(instPath, LocalLyricFiles.EncryptQrc("[00:00:00]此歌曲为没有填词的纯音乐，请您欣赏"));
        var instInfo = LocalLyricFiles.Describe(instPath);
        var instLoaded = LocalLyricFiles.Load(instPath, 99, "qq-local");
        check("QRC containing plain LRC instrumental notice falls back to QQ filename metadata and marks Instrumental",
            instInfo is { Title: "间奏曲", Artist: "演奏家", Album: "原声带", Seconds: 99 }
            && instLoaded is { Instrumental: true, Source: "qq-local" });

        // Excluded QRC suffixes return null even if valid encrypted files exist on disk.
        string tsPath = Path.Combine(dir, "测试者 - 秘境 - 215 - 测试集_qmts.qrc");
        File.WriteAllBytes(tsPath, LocalLyricFiles.EncryptQrc(xml));
        check("Excluded _qmts.qrc returns null from Describe and Load",
            LocalLyricFiles.Describe(tsPath) is null && LocalLyricFiles.Load(tsPath, 215, "qq-local") is null);
    }

    private static void TtmlChecks(string dir, Action<string, bool> check)
    {
        string wordTtml = """
            <tt xmlns="http://www.w3.org/ns/ttml" xmlns:ttm="http://www.w3.org/ns/ttml#metadata" xmlns:amll="http://www.example.com/ns/amll">
              <head>
                <metadata>
                  <ttm:title>Fallback Title</ttm:title>
                  <amll:meta key="artists" value="Singer A"/>
                  <amll:meta key="artists" value="Singer B"/>
                  <amll:meta key="album" value="AMLL Album"/>
                </metadata>
              </head>
              <body dur="01:02:03.456">
                <div>
                  <p begin="1.500" end="4.000">
                    <span begin="1.500" end="2.200">Hello</span> <span begin="2.300" end="3.500">world</span>
                    <span ttm:role="x-bg"><span begin="3.500" end="4.000">(ooh)</span></span>
                    <span ttm:role="x-translation">你好世界</span>
                    <span ttm:role="x-roman">ni hao</span>
                  </p>
                  <p begin="1:02.3" end="1:05.0"><span begin="1:02.3" end="1:03.0">第</span><span begin="1:03.0" end="1:04.5">二句</span></p>
                </div>
              </body>
            </tt>
            """;
        string wordPath = Path.Combine(dir, "amll.ttml");
        File.WriteAllText(wordPath, wordTtml, new UTF8Encoding(false));
        var wordInfo = LocalLyricFiles.Describe(wordPath);
        var wordLoaded = LocalLyricFiles.Load(wordPath, 0, "ttml-src");
        check("TTML parses metadata, clock formats, word spans, and skips x-bg/x-translation/x-roman",
            wordInfo is { Title: "Fallback Title", Artist: "Singer A / Singer B", Album: "AMLL Album", Kind: LocalLyricKind.Word }
            && Math.Abs(wordInfo.Seconds - 3723.456) < 0.001
            && wordLoaded is { Synced: true, Source: "ttml-src", Lines.Count: 2 }
            && wordLoaded.Lines[0].Text == "Hello world"
            && wordLoaded.Lines[0].Words is { Count: 2 } tw0 && tw0.Sum(w => w.Count) == "Hello world".Length
            && Math.Abs(tw0[0].Time - 1.5) < 0.001 && Math.Abs(tw0[0].Duration - 0.7) < 0.001
            && wordLoaded.Lines[1].Text == "第二句" && Math.Abs(wordLoaded.Lines[1].Seconds - 62.3) < 0.001);

        string lineTtml = "<tt xmlns='http://www.w3.org/ns/ttml' xmlns:amll='http://www.example.com/ns/amll'><head><metadata><amll:meta key='musicName' value='Line Song'/></metadata></head><body><div><p begin='12.345s'>Line one</p><p begin='20.5'>Line two</p></div></body></tt>";
        string linePath = Path.Combine(dir, "Artist Only - Ignored.ttml");
        File.WriteAllText(linePath, lineTtml, new UTF8Encoding(false));
        var lineInfo = LocalLyricFiles.Describe(linePath);
        var lineLoaded = LocalLyricFiles.Load(linePath, 0, "ttml-line");
        check("Line-timed TTML reports Kind.Line, reads amll:meta musicName, and fills missing artist from filename",
            lineInfo is { Title: "Line Song", Artist: "Artist Only", Kind: LocalLyricKind.Line }
            && lineLoaded is { Synced: true, Lines.Count: 2 } && Math.Abs(lineLoaded.Lines[0].Seconds - 12.345) < 0.001);

        string dtdPath = Path.Combine(dir, "dtd.ttml");
        File.WriteAllText(dtdPath, "<!DOCTYPE tt [<!ENTITY x SYSTEM 'file:///missing'>]><tt xmlns='http://www.w3.org/ns/ttml'><body><p>&x;</p></body></tt>");
        check("TTML prohibits DTD processing and returns null",
            LocalLyricFiles.Describe(dtdPath) is null && LocalLyricFiles.Load(dtdPath, 0, "src") is null);
    }

    private static void NameFallbackAndSiblingChecks(string dir, Action<string, bool> check)
    {
        string genericPath = Path.Combine(dir, "Generic Artist - Generic Title.lrc");
        File.WriteAllText(genericPath, "[00:01.00]Line\n");
        var genericInfo = LocalLyricFiles.Describe(genericPath);

        string kuwoPath = Path.Combine(dir, "酷我歌手-酷我歌名 (吉他版).lrc");
        File.WriteAllText(kuwoPath, "[00:01.00]Line\n");
        var kuwoInfo = LocalLyricFiles.Describe(kuwoPath);

        string barePath = Path.Combine(dir, "StandaloneTitle.lrc");
        File.WriteAllText(barePath, "[00:01.00]Line\n");
        var bareInfo = LocalLyricFiles.Describe(barePath);

        // Sibling music file supplies title/artist/album/duration for untagged .lrc and .ttml.
        string siblingLrc = Path.Combine(dir, "track01.lrc");
        string siblingFlac = Path.Combine(dir, "track01.flac");
        File.WriteAllText(siblingLrc, "[00:02.00]Sibling line\n");
        File.WriteAllBytes(siblingFlac, BuildFlac(44100, 44100L * 200, 0, ("TITLE", "Sibling Song"), ("ARTIST", "Sibling Artist"), ("ALBUM", "Sibling Album")));
        var siblingLrcInfo = LocalLyricFiles.Describe(siblingLrc);

        string siblingTtml = Path.Combine(dir, "track02.ttml");
        string siblingM4a = Path.Combine(dir, "track02.m4a");
        File.WriteAllText(siblingTtml, "<tt xmlns='http://www.w3.org/ns/ttml'><body><div><p begin='1s'>Hi</p></div></body></tt>");
        File.WriteAllBytes(siblingM4a, BuildM4a(1000, 150000, 0, title: "M4A Song", artist: "M4A Artist", album: "M4A Album", lyrics: null));
        var siblingTtmlInfo = LocalLyricFiles.Describe(siblingTtml);

        check("Filename fallbacks (generic, Kuwo hyphen, bare) and sibling music tag inheritance work for .lrc/.ttml",
            genericInfo is { Title: "Generic Title", Artist: "Generic Artist" }
            && kuwoInfo is { Title: "酷我歌名 (吉他版)", Artist: "酷我歌手" }
            && bareInfo is { Title: "StandaloneTitle", Artist: "" }
            && siblingLrcInfo is { Title: "Sibling Song", Artist: "Sibling Artist", Album: "Sibling Album", Seconds: 200, Kind: LocalLyricKind.Line }
            && siblingTtmlInfo is { Title: "M4A Song", Artist: "M4A Artist", Album: "M4A Album", Seconds: 150, Kind: LocalLyricKind.Line });
    }

    private static void Mp3Checks(string dir, Action<string, bool> check)
    {
        // Large APIC frame (> MaxBytes, 3 MB) placed BEFORE USLT: must be skipped by seeking, never rejected.
        byte[] largeApic = new byte[3 * 1024 * 1024];
        byte[] mp3WithApic = BuildId3(3, 0,
            Frame3("TIT2", Utf16Frame("大封面歌曲")),
            Frame3("TPE1", Utf16Frame("封面歌手")),
            Frame3("TALB", Utf16Frame("封面专辑")),
            Frame3("TLEN", [0, .. Encoding.Latin1.GetBytes("240000")]),
            Frame3("APIC", largeApic),
            Frame3("USLT", [1, (byte)'c', (byte)'h', (byte)'i', 0xFF, 0xFE, 0, 0, .. Encoding.Unicode.GetBytes("[00:01.00]跳过封面读到的歌词\n[00:04.00]第二句")]));
        string apicPath = Path.Combine(dir, "big-apic.mp3");
        File.WriteAllBytes(apicPath, mp3WithApic);
        var apicInfo = LocalLyricFiles.Describe(apicPath);
        var apicLoaded = LocalLyricFiles.Load(apicPath, 240, "mp3-src");
        check("MP3 skips a 3 MB APIC frame before USLT and reads tags, duration, and LRC lyrics",
            apicInfo is { Title: "大封面歌曲", Artist: "封面歌手", Album: "封面专辑", Seconds: 240, Kind: LocalLyricKind.Line }
            && apicLoaded is { Synced: true, Source: "mp3-src", Lines.Count: 2 }
            && apicLoaded.Lines[0].Text == "跳过封面读到的歌词");

        // ID3v2.4 SYLT frame (UTF-8, millisecond timestamps).
        byte[] syltPayload =
        [
            3, (byte)'e', (byte)'n', (byte)'g', 2, 1, 0,
            .. Encoding.UTF8.GetBytes("Synced line one"), 0, 0x00, 0x00, 0x05, 0xDC, // 1500 ms
            .. Encoding.UTF8.GetBytes("Synced line two"), 0, 0x00, 0x00, 0x13, 0x88, // 5000 ms
        ];
        string syltPath = Path.Combine(dir, "sylt.mp3");
        File.WriteAllBytes(syltPath, BuildId3(4, 0,
            Frame4("TIT2", [3, .. Encoding.UTF8.GetBytes("SYLT Song")]),
            Frame4("TPE1", [3, .. Encoding.UTF8.GetBytes("SYLT Artist")]),
            Frame4("SYLT", syltPayload)));
        var syltInfo = LocalLyricFiles.Describe(syltPath);
        var syltLoaded = LocalLyricFiles.Load(syltPath, 0, "sylt-src");
        check("MP3 ID3v2.4 SYLT parses synced millisecond lines",
            syltInfo is { Title: "SYLT Song", Artist: "SYLT Artist", Kind: LocalLyricKind.Line }
            && syltLoaded is { Synced: true, Source: "sylt-src", Lines.Count: 2 }
            && Math.Abs(syltLoaded.Lines[0].Seconds - 1.5) < 0.001 && syltLoaded.Lines[0].Text == "Synced line one"
            && Math.Abs(syltLoaded.Lines[1].Seconds - 5.0) < 0.001 && syltLoaded.Lines[1].Text == "Synced line two");

        // ID3v2.3 tag-level unsynchronisation flag (0x80): 0xFF 0x00 sequences inside UTF-16 BOM must be resynced.
        byte[] rawFrames =
        [
            .. Frame3("TIT2", Utf16Frame("Unsync Title")),
            .. Frame3("USLT", [1, (byte)'e', (byte)'n', (byte)'g', 0xFF, 0xFE, 0, 0, .. Encoding.Unicode.GetBytes("Plain unsync lyric")]),
        ];
        byte[] unsyncFrames = Unsync(rawFrames);
        string unsyncPath = Path.Combine(dir, "Unsync Artist - Ignored.mp3");
        File.WriteAllBytes(unsyncPath, [.. "ID3"u8, 3, 0, 0x80, .. Syncsafe(unsyncFrames.Length), .. unsyncFrames]);
        var unsyncInfo = LocalLyricFiles.Describe(unsyncPath);
        var unsyncLoaded = LocalLyricFiles.Load(unsyncPath, 0, "unsync-src");
        check("MP3 ID3v2.3 tag-level unsynchronisation is decoded cleanly",
            unsyncInfo is { Title: "Unsync Title", Artist: "Unsync Artist", Kind: LocalLyricKind.Plain }
            && unsyncLoaded is { Synced: false, Lines: [{ Text: "Plain unsync lyric" }] });

        // MP3 without lyrics returns null from Describe and Load.
        string noLyricsPath = Path.Combine(dir, "nolyrics.mp3");
        File.WriteAllBytes(noLyricsPath, BuildId3(3, 0, Frame3("TIT2", Utf16Frame("No Lyrics"))));
        check("MP3 without embedded lyrics returns null from Describe and Load",
            LocalLyricFiles.Describe(noLyricsPath) is null && LocalLyricFiles.Load(noLyricsPath, 0, "src") is null);
    }

    private static void FlacChecks(string dir, Action<string, bool> check)
    {
        // Include a 2.5 MB PICTURE block before VORBIS_COMMENT to verify picture skipping + STREAMINFO duration.
        string flacPath = Path.Combine(dir, "sample.flac");
        File.WriteAllBytes(flacPath, BuildFlac(48000, 48000L * 195, pictureBytes: 2_500_000,
            ("TITLE", "FLAC Song"),
            ("ARTIST", "Artist 1"),
            ("ARTIST", "Artist 2"),
            ("ALBUM", "FLAC Album"),
            ("UNSYNCEDLYRICS", "[00:02.00]<00:02.00>Word <00:02.50>timed")));
        var info = LocalLyricFiles.Describe(flacPath);
        var loaded = LocalLyricFiles.Load(flacPath, 195, "flac-src");
        check("FLAC reads STREAMINFO duration, skips large PICTURE block, and parses Vorbis lyrics",
            info is { Title: "FLAC Song", Artist: "Artist 1 / Artist 2", Album: "FLAC Album", Seconds: 195, Kind: LocalLyricKind.Word }
            && loaded is { Synced: true, Source: "flac-src", Lines: [{ Text: "Word timed", Words.Count: 2 }] });

        string noLyricsFlac = Path.Combine(dir, "nolyrics.flac");
        File.WriteAllBytes(noLyricsFlac, BuildFlac(44100, 44100L * 100, 0, ("TITLE", "Only Tags")));
        check("FLAC without embedded lyrics returns null from Describe and Load",
            LocalLyricFiles.Describe(noLyricsFlac) is null && LocalLyricFiles.Load(noLyricsFlac, 0, "src") is null);
    }

    private static void M4aChecks(string dir, Action<string, bool> check)
    {
        // Include a 2.5 MB covr atom before ©lyr to verify skipping.
        string m4aPath = Path.Combine(dir, "sample.m4a");
        File.WriteAllBytes(m4aPath, BuildM4a(44100, 44100u * 210, coverBytes: 2_500_000,
            title: "M4A Title", artist: "M4A Artist", album: "M4A Album",
            lyrics: "[00:03.00]M4A 歌词第一行\n[00:06.50]M4A 歌词第二行"));
        var info = LocalLyricFiles.Describe(m4aPath);
        var loaded = LocalLyricFiles.Load(m4aPath, 210, "m4a-src");
        check("M4A reads mvhd duration, skips large covr atom, and parses ©nam/©ART/©alb/©lyr",
            info is { Title: "M4A Title", Artist: "M4A Artist", Album: "M4A Album", Seconds: 210, Kind: LocalLyricKind.Line }
            && loaded is { Synced: true, Source: "m4a-src", Lines.Count: 2 }
            && loaded.Lines[0].Text == "M4A 歌词第一行");

        string noLyricsM4a = Path.Combine(dir, "nolyrics.m4a");
        File.WriteAllBytes(noLyricsM4a, BuildM4a(1000, 120000, 0, title: "Only Meta", artist: "Artist", album: "Album", lyrics: null));
        check("M4A without ©lyr returns null from Describe and Load",
            LocalLyricFiles.Describe(noLyricsM4a) is null && LocalLyricFiles.Load(noLyricsM4a, 0, "src") is null);
    }

    private static void DamagedOversizedAndIoChecks(string dir, Action<string, bool> check)
    {
        string badKrc = Path.Combine(dir, "bad.krc");
        File.WriteAllBytes(badKrc, "krc1notvalidzlib"u8.ToArray());
        string badQrc = Path.Combine(dir, "bad_qm.qrc");
        File.WriteAllBytes(badQrc, [0x98, 0x25, 0xB0, 0xAC, 0xE3, 0x02, 0x83, 0x68, 0xE8, 0xFC, 0x6C, 1, 2, 3, 4, 5, 6, 7, 8]);
        string badTtml = Path.Combine(dir, "bad.ttml");
        File.WriteAllText(badTtml, "<tt><unclosed");
        string badMp3 = Path.Combine(dir, "bad.mp3");
        File.WriteAllBytes(badMp3, "NOTID3DATA"u8.ToArray());
        string badFlac = Path.Combine(dir, "bad.flac");
        File.WriteAllBytes(badFlac, "NOTFLAC"u8.ToArray());
        string badM4a = Path.Combine(dir, "bad.m4a");
        File.WriteAllBytes(badM4a, "NOTMP4DATA"u8.ToArray());

        string bigLrc = Path.Combine(dir, "oversized.lrc");
        using (var fs = File.Create(bigLrc)) fs.SetLength(LocalLyricFiles.MaxBytes + 1);

        bool allNull = true;
        foreach (string p in new[] { badKrc, badQrc, badTtml, badMp3, badFlac, badM4a, bigLrc })
            allNull &= LocalLyricFiles.Describe(p) is null && LocalLyricFiles.Load(p, 0, "src") is null;

        bool missingThrowsIo = false;
        try { LocalLyricFiles.Describe(Path.Combine(dir, "does-not-exist.lrc")); }
        catch (IOException) { missingThrowsIo = true; }

        bool missingLoadThrowsIo = false;
        try { LocalLyricFiles.Load(Path.Combine(dir, "does-not-exist.mp3"), 0, "src"); }
        catch (IOException) { missingLoadThrowsIo = true; }

        check("Damaged and oversized lyric files return null while missing files propagate IOException",
            allNull && missingThrowsIo && missingLoadThrowsIo);
    }

    // --- Synthetic container builders ---

    private static byte[] EncodeKrc(string text)
    {
        byte[] key = [0x40, 0x47, 0x61, 0x77, 0x5E, 0x32, 0x74, 0x47, 0x51, 0x36, 0x31, 0x2D, 0xCE, 0xD2, 0x6E, 0x69];
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true))
        {
            byte[] utf8 = Encoding.UTF8.GetBytes(text);
            z.Write(utf8, 0, utf8.Length);
        }
        byte[] compressed = ms.ToArray();
        byte[] output = new byte[4 + compressed.Length];
        "krc1"u8.CopyTo(output);
        for (int i = 0; i < compressed.Length; i++) output[4 + i] = (byte)(compressed[i] ^ key[i % key.Length]);
        return output;
    }

    private static byte[] Utf16Frame(string text) => [1, 0xFF, 0xFE, .. Encoding.Unicode.GetBytes(text)];
    private static byte[] Syncsafe(int n) => [(byte)((n >> 21) & 0x7F), (byte)((n >> 14) & 0x7F), (byte)((n >> 7) & 0x7F), (byte)(n & 0x7F)];
    private static byte[] Frame3(string id, byte[] data)
    {
        var size = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(size, data.Length);
        return [.. Encoding.ASCII.GetBytes(id), .. size, 0, 0, .. data];
    }
    private static byte[] Frame4(string id, byte[] data) => [.. Encoding.ASCII.GetBytes(id), .. Syncsafe(data.Length), 0, 0, .. data];
    private static byte[] BuildId3(byte version, byte flags, params byte[][] frames)
    {
        int total = frames.Sum(f => f.Length);
        byte[] result = new byte[10 + total];
        "ID3"u8.CopyTo(result);
        result[3] = version;
        result[5] = flags;
        Syncsafe(total).CopyTo(result, 6);
        int pos = 10;
        foreach (var f in frames) { f.CopyTo(result, pos); pos += f.Length; }
        return result;
    }
    private static byte[] Unsync(byte[] data)
    {
        var list = new List<byte>(data.Length + 32);
        for (int i = 0; i < data.Length; i++)
        {
            list.Add(data[i]);
            if (data[i] == 0xFF && (i + 1 == data.Length || data[i + 1] == 0x00 || (data[i + 1] & 0xE0) == 0xE0))
                list.Add(0x00);
        }
        return [.. list];
    }

    private static byte[] BuildFlac(int sampleRate, long totalSamples, int pictureBytes, params (string Key, string Value)[] comments)
    {
        byte[] streamInfo = new byte[34];
        streamInfo[10] = (byte)(sampleRate >> 12);
        streamInfo[11] = (byte)((sampleRate >> 4) & 0xFF);
        streamInfo[12] = (byte)((sampleRate & 0x0F) << 4);
        streamInfo[13] = (byte)((totalSamples >> 32) & 0x0F);
        streamInfo[14] = (byte)((totalSamples >> 24) & 0xFF);
        streamInfo[15] = (byte)((totalSamples >> 16) & 0xFF);
        streamInfo[16] = (byte)((totalSamples >> 8) & 0xFF);
        streamInfo[17] = (byte)(totalSamples & 0xFF);

        var vorbis = new List<byte>();
        void Int(int v) { var b = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(b, v); vorbis.AddRange(b); }
        byte[] vendor = Encoding.UTF8.GetBytes("test");
        Int(vendor.Length); vorbis.AddRange(vendor); Int(comments.Length);
        foreach (var (k, v) in comments) { byte[] c = Encoding.UTF8.GetBytes(k + "=" + v); Int(c.Length); vorbis.AddRange(c); }

        static byte[] BlockHdr(int type, bool last, int len) =>
            [(byte)(type | (last ? 0x80 : 0)), (byte)(len >> 16), (byte)(len >> 8), (byte)len];

        using var ms = new MemoryStream();
        ms.Write("fLaC"u8);
        ms.Write(BlockHdr(0, false, 34));
        ms.Write(streamInfo);
        if (pictureBytes > 0)
        {
            ms.Write(BlockHdr(6, false, pictureBytes));
            ms.Write(new byte[pictureBytes]);
        }
        ms.Write(BlockHdr(4, true, vorbis.Count));
        ms.Write(vorbis.ToArray());
        return ms.ToArray();
    }

    private static byte[] BuildM4a(uint timescale, uint duration, int coverBytes, string? title, string? artist, string? album, string? lyrics)
    {
        static byte[] Box(byte[] type, byte[] payload)
        {
            byte[] res = new byte[8 + payload.Length];
            BinaryPrimitives.WriteInt32BigEndian(res, res.Length);
            type.CopyTo(res, 4);
            payload.CopyTo(res, 8);
            return res;
        }
        static byte[] TextAtom(byte[] type, string value)
        {
            byte[] utf8 = Encoding.UTF8.GetBytes(value);
            byte[] dataPayload = new byte[8 + utf8.Length];
            dataPayload[3] = 1; // UTF-8
            utf8.CopyTo(dataPayload, 8);
            return Box(type, Box("data"u8.ToArray(), dataPayload));
        }

        byte[] ftyp = Box("ftyp"u8.ToArray(), "M4A \0\0\0\0M4A "u8.ToArray());

        byte[] mvhdPayload = new byte[100];
        BinaryPrimitives.WriteUInt32BigEndian(mvhdPayload.AsSpan(12, 4), timescale);
        BinaryPrimitives.WriteUInt32BigEndian(mvhdPayload.AsSpan(16, 4), duration);
        byte[] mvhd = Box("mvhd"u8.ToArray(), mvhdPayload);

        using var ilstBody = new MemoryStream();
        if (coverBytes > 0)
        {
            byte[] covrData = new byte[8 + coverBytes];
            covrData[3] = 13; // JPEG
            ilstBody.Write(Box("covr"u8.ToArray(), Box("data"u8.ToArray(), covrData)));
        }
        if (title is not null) ilstBody.Write(TextAtom([0xA9, (byte)'n', (byte)'a', (byte)'m'], title));
        if (artist is not null) ilstBody.Write(TextAtom([0xA9, (byte)'A', (byte)'R', (byte)'T'], artist));
        if (album is not null) ilstBody.Write(TextAtom([0xA9, (byte)'a', (byte)'l', (byte)'b'], album));
        if (lyrics is not null) ilstBody.Write(TextAtom([0xA9, (byte)'l', (byte)'y', (byte)'r'], lyrics));

        byte[] ilst = Box("ilst"u8.ToArray(), ilstBody.ToArray());
        byte[] hdlr = Box("hdlr"u8.ToArray(), new byte[25]);
        byte[] meta = Box("meta"u8.ToArray(), [0, 0, 0, 0, .. hdlr, .. ilst]);
        byte[] udta = Box("udta"u8.ToArray(), meta);
        byte[] moov = Box("moov"u8.ToArray(), [.. mvhd, .. udta]);
        byte[] mdat = Box("mdat"u8.ToArray(), new byte[64]);
        return [.. ftyp, .. mdat, .. moov];
    }
}
