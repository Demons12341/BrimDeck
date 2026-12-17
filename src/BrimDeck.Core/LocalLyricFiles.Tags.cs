using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace BrimDeck.Core;

public static partial class LocalLyricFiles
{
    // Cap whole-tag read used only when ID3v2.3 tag-level unsynchronisation prevents seeking by frame sizes.
    private const int MaxUnsyncTagBytes = 4 * 1024 * 1024;

    private sealed record AudioMeta(
        string Title,
        string Artist,
        string Album,
        double Seconds,
        IReadOnlyList<string> UnsyncedLyrics,
        IReadOnlyList<LyricLine>? SyncedLines);

    private static LocalLyricInfo? DescribeMusic(string path, string ext)
    {
        if (ReadAudioMeta(path, ext, needLyrics: true) is not { } meta) return null;
        if (PickMusicLyrics(meta) is not { } picked) return null;
        return FinalizeInfo(path, ext, meta.Title, meta.Artist, meta.Album, meta.Seconds, picked.Kind, checkSiblingAudio: false);
    }

    private static Lyrics? LoadMusic(string path, string ext, double duration, string source)
    {
        if (ReadAudioMeta(path, ext, needLyrics: true) is not { } meta) return null;
        if (PickMusicLyrics(meta) is not { } picked) return null;
        if (picked.SyncedLines is { } synced)
        {
            return Lyrics.InstrumentalNotice(synced.Select(l => l.Text))
                ? new Lyrics([], true, source, Instrumental: true)
                : new Lyrics(Lyrics.WithoutShortGaps([.. synced.OrderBy(l => l.Seconds)]), true, source);
        }
        return picked.Text is { } text ? ParseLrcOrPlain(text, duration, source) : null;
    }

    // Chooses the richest embedded lyrics: word-timed > synced (SYLT or timed LRC) > plain text.
    private static (LocalLyricKind Kind, string? Text, IReadOnlyList<LyricLine>? SyncedLines)? PickMusicLyrics(AudioMeta meta)
    {
        LocalLyricKind? bestKind = null;
        string? bestText = null;
        foreach (string text in meta.UnsyncedLyrics)
        {
            if (ClassifyLrcText(text) is not { } kind) continue;
            if (bestKind is null || kind > bestKind.Value)
            {
                bestKind = kind;
                bestText = text;
                if (kind == LocalLyricKind.Word) break;
            }
        }

        if (bestKind == LocalLyricKind.Word)
            return (LocalLyricKind.Word, bestText, null);
        if (meta.SyncedLines is { Count: > 0 } sylt && bestKind != LocalLyricKind.Line)
            return (LocalLyricKind.Line, null, sylt);
        if (bestKind is { } chosen && bestText is not null)
            return (chosen, bestText, null);
        return null;
    }

    // Opens the audio file with ReadWrite|Delete sharing so playing files can still be scanned; IO errors propagate.
    private static AudioMeta? ReadAudioMeta(string path, string ext, bool needLyrics)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (!stream.CanSeek || stream.Length == 0) return null;
        return ext switch
        {
            ".mp3" => ReadMp3Stream(stream, needLyrics),
            ".flac" => ReadFlacStream(stream, needLyrics),
            ".m4a" => ReadMp4Stream(stream, needLyrics),
            _ => null,
        };
    }

    private static AudioMeta? ReadMp3Stream(Stream stream, bool needLyrics)
    {
        Span<byte> header = stackalloc byte[10];
        if (!ReadExact(stream, header) || header[0] != 'I' || header[1] != 'D' || header[2] != '3')
            return null;
        return ReadId3Tag(stream, header, needLyrics, out _);
    }

    // Walks ID3v2 frames by header and seeks past pictures (APIC) and other non-lyric frames without reading their bytes.
    // Only ID3v2.3/2.2 tags with tag-level unsynchronisation (0x80) are read whole, capped at MaxUnsyncTagBytes.
    private static AudioMeta? ReadId3Tag(Stream stream, ReadOnlySpan<byte> header, bool needLyrics, out long afterTag)
    {
        byte version = header[3], flags = header[5];
        int tagSize = Syncsafe(header.Slice(6, 4));
        long tagEnd = Math.Min(stream.Length, stream.Position + tagSize);
        afterTag = Math.Min(stream.Length, tagEnd + (version == 4 && (flags & 0x10) != 0 ? 10 : 0));
        if (version is < 2 or > 4 || tagSize <= 0) return null;

        if (version < 4 && (flags & 0x80) != 0)
        {
            if (tagSize > MaxUnsyncTagBytes) return null;
            byte[] raw = new byte[tagSize];
            if (!ReadExact(stream, raw)) return null;
            byte[] resynced = Resync(raw);
            using var mem = new MemoryStream(resynced, writable: false);
            return WalkId3Frames(mem, mem.Length, version, flags, tagUnsyncV24: false, needLyrics);
        }

        return WalkId3Frames(stream, tagEnd, version, flags, tagUnsyncV24: version == 4 && (flags & 0x80) != 0, needLyrics);
    }

    private static AudioMeta WalkId3Frames(Stream stream, long tagEnd, byte version, byte flags, bool tagUnsyncV24, bool needLyrics)
    {
        string title = "", artist = "", album = "";
        double seconds = 0;
        var unsynced = new List<string>();
        List<LyricLine>? synced = null;

        if (version >= 3 && (flags & 0x40) != 0 && stream.Position + 4 <= tagEnd)
        {
            Span<byte> extSizeBuf = stackalloc byte[4];
            if (!ReadExact(stream, extSizeBuf)) return new(title, artist, album, seconds, unsynced, synced);
            long skip = version == 4 ? Math.Max(0, Syncsafe(extSizeBuf) - 4) : BinaryPrimitives.ReadInt32BigEndian(extSizeBuf);
            if (skip < 0 || stream.Position + skip > tagEnd) return new(title, artist, album, seconds, unsynced, synced);
            stream.Seek(skip, SeekOrigin.Current);
        }

        int headerLen = version == 2 ? 6 : 10;
        Span<byte> hdr = stackalloc byte[10];
        while (stream.Position + headerLen <= tagEnd)
        {
            var frameHdr = hdr[..headerLen];
            if (!ReadExact(stream, frameHdr) || frameHdr[0] == 0) break;

            int idLen = version == 2 ? 3 : 4;
            if (!IsValidFrameId(frameHdr[..idLen])) break;

            int frameSize = version switch
            {
                2 => (frameHdr[3] << 16) | (frameHdr[4] << 8) | frameHdr[5],
                3 => BinaryPrimitives.ReadInt32BigEndian(frameHdr.Slice(4, 4)),
                _ => Syncsafe(frameHdr.Slice(4, 4)),
            };
            if (frameSize <= 0 || stream.Position + frameSize > tagEnd) break;

            byte frameFlags = version == 2 ? (byte)0 : frameHdr[9];
            bool compressedOrEncrypted = (version == 3 && (frameFlags & 0xC0) != 0)
                || (version == 4 && (frameFlags & 0x0C) != 0);

            string id = Encoding.ASCII.GetString(frameHdr[..idLen]);
            bool wanted = id switch
            {
                "TIT2" or "TT2" => title.Length == 0,
                "TPE1" or "TP1" => artist.Length == 0,
                "TALB" or "TAL" => album.Length == 0,
                "TLEN" or "TLE" => seconds <= 0,
                "USLT" or "ULT" or "SYLT" or "SLT" or "TXXX" or "TXX" => needLyrics,
                _ => false,
            };

            if (!wanted || compressedOrEncrypted || frameSize > MaxBytes)
            {
                stream.Seek(frameSize, SeekOrigin.Current);
                continue;
            }

            byte[] frame = new byte[frameSize];
            if (!ReadExact(stream, frame)) break;

            int start = 0;
            if (version == 3 && (frameFlags & 0x20) != 0) start += 1; // grouping identity
            if (version == 4)
            {
                if ((frameFlags & 0x40) != 0) start += 1; // grouping identity
                if ((frameFlags & 0x02) != 0 || tagUnsyncV24)
                {
                    frame = start < frame.Length ? Resync(frame[start..]) : [];
                    start = 0;
                }
                if ((frameFlags & 0x01) != 0) start += 4; // data length indicator
            }
            if (start >= frame.Length) continue;
            var payload = frame.AsSpan(start);

            switch (id)
            {
                case "TIT2" or "TT2":
                    title = JoinId3Values(DecodeId3Text(payload[0], payload[1..]));
                    break;
                case "TPE1" or "TP1":
                    artist = JoinId3Values(DecodeId3Text(payload[0], payload[1..]));
                    break;
                case "TALB" or "TAL":
                    album = JoinId3Values(DecodeId3Text(payload[0], payload[1..]));
                    break;
                case "TLEN" or "TLE":
                    string rawLen = DecodeId3Text(payload[0], payload[1..]).Trim('\0', ' ', '\t');
                    if (long.TryParse(rawLen, NumberStyles.None, CultureInfo.InvariantCulture, out long lenMs) && lenMs > 0)
                        seconds = lenMs / 1000.0;
                    break;
                case "USLT" or "ULT" when payload.Length > 4:
                    {
                        byte enc = payload[0];
                        var rest = payload[4..]; // encoding + 3-letter language
                        int end = FindId3Terminator(enc, rest);
                        if (end >= 0)
                        {
                            string lyric = DecodeId3Text(enc, rest[(end + Id3CharWidth(enc))..]).TrimEnd('\0');
                            if (!string.IsNullOrWhiteSpace(lyric)) unsynced.Add(lyric);
                        }
                        break;
                    }
                case "TXXX" or "TXX" when payload.Length > 1:
                    {
                        byte enc = payload[0];
                        var rest = payload[1..];
                        int end = FindId3Terminator(enc, rest);
                        if (end >= 0)
                        {
                            string desc = DecodeId3Text(enc, rest[..end]).Trim();
                            if (desc.StartsWith("LYRICS", StringComparison.OrdinalIgnoreCase)
                                || desc.Equals("UNSYNCEDLYRICS", StringComparison.OrdinalIgnoreCase))
                            {
                                string lyric = DecodeId3Text(enc, rest[(end + Id3CharWidth(enc))..]).TrimEnd('\0');
                                if (!string.IsNullOrWhiteSpace(lyric)) unsynced.Add(lyric);
                            }
                        }
                        break;
                    }
                case "SYLT" or "SLT" when payload.Length > 6:
                    {
                        var lines = ParseSyltFrame(payload);
                        if (lines is { Count: > 0 } && (synced is null || lines.Count > synced.Count))
                            synced = lines;
                        break;
                    }
            }
        }

        return new AudioMeta(title, artist, album, seconds, unsynced, synced);
    }

    // Parses an ID3v2 SYLT frame using millisecond timestamps (format 2) into timed LyricLine rows.
    private static List<LyricLine>? ParseSyltFrame(ReadOnlySpan<byte> payload)
    {
        byte enc = payload[0];
        byte timeFormat = payload[4]; // 1 = MPEG frames, 2 = milliseconds
        byte contentType = payload[5]; // 0 = other, 1 = lyrics, 2 = text transcription
        if (timeFormat != 2 || contentType > 2) return null;

        int width = Id3CharWidth(enc);
        var rest = payload[6..];
        int descEnd = FindId3Terminator(enc, rest);
        if (descEnd < 0) return null;
        rest = rest[(descEnd + width)..];

        var lines = new List<LyricLine>();
        while (rest.Length >= width + 4)
        {
            int end = FindId3Terminator(enc, rest);
            if (end < 0 || end + width + 4 > rest.Length) break;
            string text = DecodeId3Text(enc, rest[..end]).Trim('\0', '\r', '\n', ' ', '\t');
            uint ms = BinaryPrimitives.ReadUInt32BigEndian(rest.Slice(end + width, 4));
            rest = rest[(end + width + 4)..];
            if (text.Length > 0)
                lines.Add(new LyricLine(ms / 1000.0, text));
        }
        return lines.Count > 0 ? lines : null;
    }

    private static bool IsValidFrameId(ReadOnlySpan<byte> id)
    {
        for (int i = 0; i < id.Length; i++)
        {
            byte b = id[i];
            if (!((b is >= (byte)'A' and <= (byte)'Z') || (b is >= (byte)'0' and <= (byte)'9')))
                return false;
        }
        return true;
    }

    private static string JoinId3Values(string text) =>
        string.Join(" / ", text.Split('\0').Select(v => v.Trim()).Where(v => v.Length > 0));

    private static int Id3CharWidth(byte encoding) => encoding is 1 or 2 ? 2 : 1;

    private static int FindId3Terminator(byte encoding, ReadOnlySpan<byte> data)
    {
        if (Id3CharWidth(encoding) == 1) return data.IndexOf((byte)0);
        for (int i = 0; i + 1 < data.Length; i += 2)
            if (data[i] == 0 && data[i + 1] == 0) return i;
        return -1;
    }

    private static string DecodeId3Text(byte encoding, ReadOnlySpan<byte> data) => encoding switch
    {
        0 => Encoding.Latin1.GetString(data),
        1 => data.Length >= 2 && data[0] == 0xFE && data[1] == 0xFF ? Encoding.BigEndianUnicode.GetString(data[2..])
            : data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE ? Encoding.Unicode.GetString(data[2..])
            : Encoding.Unicode.GetString(data),
        2 => Encoding.BigEndianUnicode.GetString(data),
        _ => Encoding.UTF8.GetString(data),
    };

    private static byte[] Resync(ReadOnlySpan<byte> data)
    {
        var result = new List<byte>(data.Length);
        for (int i = 0; i < data.Length; i++)
        {
            result.Add(data[i]);
            if (data[i] == 0xFF && i + 1 < data.Length && data[i + 1] == 0) i++;
        }
        return [.. result];
    }

    private static int Syncsafe(ReadOnlySpan<byte> bytes) =>
        ((bytes[0] & 0x7F) << 21) | ((bytes[1] & 0x7F) << 14) | ((bytes[2] & 0x7F) << 7) | (bytes[3] & 0x7F);

    // Walks FLAC metadata blocks by their 4-byte headers: reads STREAMINFO (type 0) for length and VORBIS_COMMENT
    // (type 4) for tags/lyrics, and seeks past PICTURE (type 6) and all other blocks.
    private static AudioMeta? ReadFlacStream(Stream stream, bool needLyrics)
    {
        AudioMeta? id3 = null;
        Span<byte> magic = stackalloc byte[4];
        if (!ReadExact(stream, magic)) return null;

        if (magic[0] == 'I' && magic[1] == 'D' && magic[2] == '3')
        {
            Span<byte> id3Header = stackalloc byte[10];
            magic.CopyTo(id3Header);
            if (!ReadExact(stream, id3Header[4..])) return null;
            id3 = ReadId3Tag(stream, id3Header, needLyrics, out long afterTag);
            stream.Seek(afterTag, SeekOrigin.Begin);
            if (!ReadExact(stream, magic)) return id3;
        }

        if (magic[0] != 'f' || magic[1] != 'L' || magic[2] != 'a' || magic[3] != 'C')
            return id3;

        double seconds = 0;
        string title = "", artist = "", album = "";
        var lyrics = new List<string>();
        bool hasStreamInfo = false, hasVorbis = false;

        Span<byte> head = stackalloc byte[4];
        Span<byte> streamInfoBuf = stackalloc byte[34];
        while (ReadExact(stream, head))
        {
            bool last = (head[0] & 0x80) != 0;
            int type = head[0] & 0x7F;
            int length = (head[1] << 16) | (head[2] << 8) | head[3];
            if (stream.Position + length > stream.Length) break;

            if (type == 0 && length == 34 && !hasStreamInfo)
            {
                if (!ReadExact(stream, streamInfoBuf)) break;
                int sampleRate = (streamInfoBuf[10] << 12) | (streamInfoBuf[11] << 4) | (streamInfoBuf[12] >> 4);
                long totalSamples = ((long)(streamInfoBuf[13] & 0x0F) << 32)
                    | ((long)streamInfoBuf[14] << 24)
                    | ((long)streamInfoBuf[15] << 16)
                    | ((long)streamInfoBuf[16] << 8)
                    | streamInfoBuf[17];
                if (sampleRate > 0 && totalSamples > 0)
                    seconds = (double)totalSamples / sampleRate;
                hasStreamInfo = true;
            }
            else if (type == 4 && length <= MaxBytes && !hasVorbis)
            {
                byte[] block = new byte[length];
                if (!ReadExact(stream, block)) break;
                ParseVorbisComments(block, needLyrics, out title, out artist, out album, lyrics);
                hasVorbis = true;
            }
            else
            {
                stream.Seek(length, SeekOrigin.Current);
            }

            if (last || (hasStreamInfo && hasVorbis)) break;
        }

        if (id3 is not null)
        {
            if (title.Length == 0) title = id3.Title;
            if (artist.Length == 0) artist = id3.Artist;
            if (album.Length == 0) album = id3.Album;
            if (seconds <= 0) seconds = id3.Seconds;
            if (id3.UnsyncedLyrics.Count > 0) lyrics.AddRange(id3.UnsyncedLyrics);
        }

        return new AudioMeta(title, artist, album, seconds, lyrics, id3?.SyncedLines);
    }

    private static void ParseVorbisComments(byte[] block, bool needLyrics, out string title, out string artist, out string album, List<string> lyrics)
    {
        title = ""; artist = ""; album = "";
        var span = block.AsSpan();
        if (span.Length < 8) return;
        int vendorLen = BinaryPrimitives.ReadInt32LittleEndian(span);
        if (vendorLen < 0 || vendorLen > span.Length - 8) return;
        span = span[(4 + vendorLen)..];
        int count = BinaryPrimitives.ReadInt32LittleEndian(span);
        span = span[4..];

        var titles = new List<string>();
        var artists = new List<string>();
        var albums = new List<string>();
        for (int i = 0; i < count && span.Length >= 4; i++)
        {
            int len = BinaryPrimitives.ReadInt32LittleEndian(span);
            if (len < 0 || len > span.Length - 4) break;
            string comment = Encoding.UTF8.GetString(span.Slice(4, len));
            span = span[(4 + len)..];
            int eq = comment.IndexOf('=');
            if (eq <= 0) continue;
            string key = comment[..eq].ToUpperInvariant();
            string value = comment[(eq + 1)..];
            if (key == "TITLE") titles.Add(value);
            else if (key == "ARTIST") artists.Add(value);
            else if (key == "ALBUM") albums.Add(value);
            else if (needLyrics && (key.StartsWith("LYRICS", StringComparison.Ordinal) || key == "UNSYNCEDLYRICS") && !string.IsNullOrWhiteSpace(value))
                lyrics.Add(value);
        }

        title = string.Join(" / ", titles.Select(t => t.Trim()).Where(t => t.Length > 0));
        artist = string.Join(" / ", artists.Select(a => a.Trim()).Where(a => a.Length > 0));
        album = string.Join(" / ", albums.Select(a => a.Trim()).Where(a => a.Length > 0));
    }

    // Walks MP4/M4A boxes by header: enters only moov -> (mvhd, udta -> meta -> ilst), reads only ©nam/©ART/©alb/©lyr,
    // and seeks past mdat, trak, covr, and every other atom without reading their payloads.
    private static AudioMeta? ReadMp4Stream(Stream stream, bool needLyrics)
    {
        long fileLength = stream.Length;
        bool sawMp4Box = false;
        double seconds = 0;
        string title = "", artist = "", album = "";
        var lyrics = new List<string>();

        while (TryReadBoxHeader(stream, fileLength, out uint type, out long payloadStart, out long boxEnd))
        {
            if (!sawMp4Box)
            {
                if (type is not (BoxFtyp or BoxMoov or BoxMdat or BoxFree or BoxWide or BoxSkip))
                    return null;
                sawMp4Box = true;
            }
            if (type == BoxMoov)
            {
                ReadMp4Moov(stream, payloadStart, boxEnd, needLyrics, ref seconds, ref title, ref artist, ref album, lyrics);
                break;
            }
            stream.Seek(boxEnd, SeekOrigin.Begin);
        }

        return sawMp4Box ? new AudioMeta(title, artist, album, seconds, lyrics, null) : null;
    }

    private static void ReadMp4Moov(Stream stream, long start, long end, bool needLyrics,
        ref double seconds, ref string title, ref string artist, ref string album, List<string> lyrics)
    {
        stream.Seek(start, SeekOrigin.Begin);
        Span<byte> mvhdBuf = stackalloc byte[32];
        while (TryReadBoxHeader(stream, end, out uint type, out long payloadStart, out long boxEnd))
        {
            if (type == BoxMvhd && seconds <= 0)
            {
                int toRead = (int)Math.Min(32, boxEnd - payloadStart);
                if (toRead >= 20)
                {
                    if (ReadExact(stream, mvhdBuf[..toRead]))
                    {
                        byte ver = mvhdBuf[0];
                        if (ver == 0)
                        {
                            uint timescale = BinaryPrimitives.ReadUInt32BigEndian(mvhdBuf.Slice(12, 4));
                            uint dur = BinaryPrimitives.ReadUInt32BigEndian(mvhdBuf.Slice(16, 4));
                            if (timescale > 0 && dur > 0) seconds = (double)dur / timescale;
                        }
                        else if (ver == 1 && toRead >= 32)
                        {
                            uint timescale = BinaryPrimitives.ReadUInt32BigEndian(mvhdBuf.Slice(20, 4));
                            ulong dur = BinaryPrimitives.ReadUInt64BigEndian(mvhdBuf.Slice(24, 8));
                            if (timescale > 0 && dur > 0) seconds = (double)dur / timescale;
                        }
                    }
                }
            }
            else if (type == BoxUdta)
            {
                ReadMp4Udta(stream, payloadStart, boxEnd, needLyrics, ref title, ref artist, ref album, lyrics);
            }
            stream.Seek(boxEnd, SeekOrigin.Begin);
        }
    }

    private static void ReadMp4Udta(Stream stream, long start, long end, bool needLyrics,
        ref string title, ref string artist, ref string album, List<string> lyrics)
    {
        stream.Seek(start, SeekOrigin.Begin);
        Span<byte> peek = stackalloc byte[8];
        while (TryReadBoxHeader(stream, end, out uint type, out long payloadStart, out long boxEnd))
        {
            if (type == BoxMeta && boxEnd - payloadStart >= 8)
            {
                // ISO BMFF defines meta as a FullBox (4-byte version+flags before children); detect headerless variants too.
                if (ReadExact(stream, peek))
                {
                    uint maybeType = BinaryPrimitives.ReadUInt32BigEndian(peek.Slice(4, 4));
                    long childrenStart = maybeType is BoxHdlr or BoxIlst or BoxFree ? payloadStart : payloadStart + 4;
                    ReadMp4Meta(stream, childrenStart, boxEnd, needLyrics, ref title, ref artist, ref album, lyrics);
                }
            }
            stream.Seek(boxEnd, SeekOrigin.Begin);
        }
    }

    private static void ReadMp4Meta(Stream stream, long start, long end, bool needLyrics,
        ref string title, ref string artist, ref string album, List<string> lyrics)
    {
        stream.Seek(start, SeekOrigin.Begin);
        while (TryReadBoxHeader(stream, end, out uint type, out long payloadStart, out long boxEnd))
        {
            if (type == BoxIlst)
            {
                ReadMp4Ilst(stream, payloadStart, boxEnd, needLyrics, ref title, ref artist, ref album, lyrics);
                break;
            }
            stream.Seek(boxEnd, SeekOrigin.Begin);
        }
    }

    private static void ReadMp4Ilst(Stream stream, long start, long end, bool needLyrics,
        ref string title, ref string artist, ref string album, List<string> lyrics)
    {
        stream.Seek(start, SeekOrigin.Begin);
        while (TryReadBoxHeader(stream, end, out uint type, out long payloadStart, out long boxEnd))
        {
            bool wanted = type switch
            {
                BoxNam => title.Length == 0,
                BoxArt => artist.Length == 0,
                BoxAlb => album.Length == 0,
                BoxLyr => needLyrics,
                _ => false,
            };

            if (wanted && boxEnd - payloadStart <= MaxBytes)
            {
                var values = ReadMp4DataValues(stream, payloadStart, boxEnd);
                if (values.Count > 0)
                {
                    switch (type)
                    {
                        case BoxNam: title = string.Join(" / ", values.Select(v => v.Trim()).Where(v => v.Length > 0)); break;
                        case BoxArt: artist = string.Join(" / ", values.Select(v => v.Trim()).Where(v => v.Length > 0)); break;
                        case BoxAlb: album = string.Join(" / ", values.Select(v => v.Trim()).Where(v => v.Length > 0)); break;
                        case BoxLyr:
                            foreach (string v in values)
                                if (!string.IsNullOrWhiteSpace(v)) lyrics.Add(v);
                            break;
                    }
                }
            }
            stream.Seek(boxEnd, SeekOrigin.Begin);
        }
    }

    private static List<string> ReadMp4DataValues(Stream stream, long start, long end)
    {
        var values = new List<string>();
        stream.Seek(start, SeekOrigin.Begin);
        Span<byte> meta = stackalloc byte[8];
        while (TryReadBoxHeader(stream, end, out uint type, out long payloadStart, out long boxEnd))
        {
            long payloadLen = boxEnd - payloadStart;
            if (type == BoxData && payloadLen > 8 && payloadLen <= MaxBytes)
            {
                if (ReadExact(stream, meta))
                {
                    uint dataType = BinaryPrimitives.ReadUInt32BigEndian(meta[..4]) & 0x00FF_FFFF;
                    int textLen = (int)(payloadLen - 8);
                    byte[] raw = new byte[textLen];
                    if (ReadExact(stream, raw))
                    {
                        string text = dataType == 2
                            ? Encoding.BigEndianUnicode.GetString(raw)
                            : Encoding.UTF8.GetString(raw);
                        values.Add(text.TrimEnd('\0'));
                    }
                }
            }
            stream.Seek(boxEnd, SeekOrigin.Begin);
        }
        return values;
    }

    private static bool TryReadBoxHeader(Stream stream, long limit, out uint type, out long payloadStart, out long boxEnd)
    {
        type = 0; payloadStart = 0; boxEnd = 0;
        long boxStart = stream.Position;
        if (boxStart + 8 > limit) return false;
        Span<byte> hdr = stackalloc byte[8];
        if (!ReadExact(stream, hdr)) return false;

        uint size32 = BinaryPrimitives.ReadUInt32BigEndian(hdr[..4]);
        type = BinaryPrimitives.ReadUInt32BigEndian(hdr.Slice(4, 4));
        if (size32 == 1)
        {
            if (boxStart + 16 > limit) return false;
            Span<byte> ext = stackalloc byte[8];
            if (!ReadExact(stream, ext)) return false;
            ulong size64 = BinaryPrimitives.ReadUInt64BigEndian(ext);
            if (size64 < 16 || size64 > (ulong)(limit - boxStart)) return false;
            payloadStart = boxStart + 16;
            boxEnd = boxStart + (long)size64;
            return true;
        }
        if (size32 == 0)
        {
            payloadStart = boxStart + 8;
            boxEnd = limit;
            return true;
        }
        if (size32 < 8 || boxStart + size32 > limit) return false;
        payloadStart = boxStart + 8;
        boxEnd = boxStart + size32;
        return true;
    }

    private static bool ReadExact(Stream stream, Span<byte> buffer)
    {
        try { stream.ReadExactly(buffer); return true; }
        catch (EndOfStreamException) { return false; }
    }

    private const uint BoxFtyp = 0x66747970; // ftyp
    private const uint BoxMoov = 0x6D6F6F76; // moov
    private const uint BoxMdat = 0x6D646174; // mdat
    private const uint BoxFree = 0x66726565; // free
    private const uint BoxWide = 0x77696465; // wide
    private const uint BoxSkip = 0x736B6970; // skip
    private const uint BoxMvhd = 0x6D766864; // mvhd
    private const uint BoxUdta = 0x75647461; // udta
    private const uint BoxMeta = 0x6D657461; // meta
    private const uint BoxHdlr = 0x68646C72; // hdlr
    private const uint BoxIlst = 0x696C7374; // ilst
    private const uint BoxData = 0x64617461; // data
    private const uint BoxNam  = 0xA96E616D; // ©nam
    private const uint BoxArt  = 0xA9415254; // ©ART
    private const uint BoxAlb  = 0xA9616C62; // ©alb
    private const uint BoxLyr  = 0xA96C7972; // ©lyr
}
