using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace BrimDeck.Core;

public static partial class LocalLyricFiles
{
    // Local QQ Music .qrc cache files start with "[offset:0]\n" XORed with the first 11 bytes of the QMC1 static mask.
    private static readonly byte[] QrcMagic = [0x98, 0x25, 0xB0, 0xAC, 0xE3, 0x02, 0x83, 0x68, 0xE8, 0xFC, 0x6C];
    private static readonly byte[] QrcPlainHeader = "[offset:0]\n"u8.ToArray();

    // 128-byte QMC1 static XOR table used by QQ Music's local lyric cache.
    private static readonly byte[] Qmc1Mask =
    [
        0xC3, 0x4A, 0xD6, 0xCA, 0x90, 0x67, 0xF7, 0x52, 0xD8, 0xA1, 0x66, 0x62, 0x9F, 0x5B, 0x09, 0x00,
        0xC3, 0x5E, 0x95, 0x23, 0x9F, 0x13, 0x11, 0x7E, 0xD8, 0x92, 0x3F, 0xBC, 0x90, 0xBB, 0x74, 0x0E,
        0xC3, 0x47, 0x74, 0x3D, 0x90, 0xAA, 0x3F, 0x51, 0xD8, 0xF4, 0x11, 0x84, 0x9F, 0xDE, 0x95, 0x1D,
        0xC3, 0xC6, 0x09, 0xD5, 0x9F, 0xFA, 0x66, 0xF9, 0xD8, 0xF0, 0xF7, 0xA0, 0x90, 0xA1, 0xD6, 0xF3,
        0xC3, 0xF3, 0xD6, 0xA1, 0x90, 0xA0, 0xF7, 0xF0, 0xD8, 0xF9, 0x66, 0xFA, 0x9F, 0xD5, 0x09, 0xC6,
        0xC3, 0x1D, 0x95, 0xDE, 0x9F, 0x84, 0x11, 0xF4, 0xD8, 0x51, 0x3F, 0xAA, 0x90, 0x3D, 0x74, 0x47,
        0xC3, 0x0E, 0x74, 0xBB, 0x90, 0xBC, 0x3F, 0x92, 0xD8, 0x7E, 0x11, 0x13, 0x9F, 0x23, 0x95, 0x5E,
        0xC3, 0x00, 0x09, 0x5B, 0x9F, 0x62, 0x66, 0xA1, 0xD8, 0x52, 0xF7, 0x67, 0x90, 0xCA, 0xD6, 0x4A,
    ];

    // Triple-DES key "!@#)(*$%123ZXC!@!@#)(NHL" split into three 8-byte keys (K0, K1, K2).
    // Decryption runs D(K2) -> E(K1) -> D(K0); encryption runs E(K0) -> D(K1) -> E(K2).
    private static readonly ulong[] QrcDecK2 = QqDes.Schedule("!@#)(NHL"u8, decrypt: true);
    private static readonly ulong[] QrcDecK1 = QqDes.Schedule("123ZXC!@"u8, decrypt: false);
    private static readonly ulong[] QrcDecK0 = QqDes.Schedule("!@#)(*$%"u8, decrypt: true);
    private static readonly ulong[] QrcEncK0 = QqDes.Schedule("!@#)(*$%"u8, decrypt: false);
    private static readonly ulong[] QrcEncK1 = QqDes.Schedule("123ZXC!@"u8, decrypt: true);
    private static readonly ulong[] QrcEncK2 = QqDes.Schedule("!@#)(NHL"u8, decrypt: false);

    private static LocalLyricInfo? DescribeQrc(string path)
    {
        if (ReadBoundedBytes(path) is not { } bytes) return null;
        if (DecodeQrc(bytes) is not { } decoded) return null;
        if (ExtractQrcContent(decoded) is not { } content) return null;
        var (lyrics, kind) = ParseQrcContent(content, 0, "");
        if (lyrics is null) return null;
        var (title, artist, album, seconds) = ParseLrcHeader(content);
        return FinalizeInfo(path, ".qrc", title, artist, album, seconds, kind, checkSiblingAudio: false);
    }

    private static Lyrics? LoadQrc(string path, double duration, string source)
    {
        if (ReadBoundedBytes(path) is not { } bytes) return null;
        if (DecodeQrc(bytes) is not { } decoded) return null;
        if (ExtractQrcContent(decoded) is not { } content) return null;
        return ParseQrcContent(content, duration, source).Lyrics;
    }

    // Decrypts a local cached (.qrc with QMC1 wrapper) or raw 3DES-encrypted QRC payload to UTF-8 text.
    internal static string? DecodeQrc(ReadOnlySpan<byte> data)
    {
        if (data.Length == 0 || data.Length > MaxBytes) return null;
        byte[] work = data.ToArray();
        int offset = 0;
        if (work.Length >= QrcMagic.Length && work.AsSpan(0, QrcMagic.Length).SequenceEqual(QrcMagic))
        {
            ApplyQmc1Mask(work);
            offset = QrcMagic.Length;
        }
        int length = work.Length - offset;
        if (length < 8 || (length & 7) != 0) return null;
        var payload = work.AsSpan(offset, length);
        for (int i = 0; i < length; i += 8)
        {
            var block = payload.Slice(i, 8);
            QqDes.Transform(block, QrcDecK2);
            QqDes.Transform(block, QrcDecK1);
            QqDes.Transform(block, QrcDecK0);
        }
        try
        {
            using var zlib = new ZLibStream(new MemoryStream(work, offset, length, writable: false), CompressionMode.Decompress);
            using var text = new MemoryStream();
            var chunk = new byte[16384];
            for (int read; (read = zlib.Read(chunk)) > 0;)
            {
                if (text.Length + read > MaxBytes) return null;
                text.Write(chunk, 0, read);
            }
            if (text.Length == 0) return null;
            return Encoding.UTF8.GetString(text.GetBuffer(), 0, (int)text.Length).TrimStart('\uFEFF');
        }
        catch (InvalidDataException) { return null; }
    }

    // Encrypts UTF-8 QRC XML/text into QQ Music's local cached .qrc format (used by round-trip unit tests).
    internal static byte[] EncryptQrc(string content)
    {
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            byte[] utf8 = Encoding.UTF8.GetBytes(content);
            zlib.Write(utf8, 0, utf8.Length);
        }
        int rawLength = (int)compressed.Length;
        int paddedLength = (rawLength + 7) & ~7;
        byte[] result = new byte[QrcPlainHeader.Length + paddedLength];
        QrcPlainHeader.CopyTo(result, 0);
        compressed.GetBuffer().AsSpan(0, rawLength).CopyTo(result.AsSpan(QrcPlainHeader.Length));
        var payload = result.AsSpan(QrcPlainHeader.Length, paddedLength);
        for (int i = 0; i < paddedLength; i += 8)
        {
            var block = payload.Slice(i, 8);
            QqDes.Transform(block, QrcEncK0);
            QqDes.Transform(block, QrcEncK1);
            QqDes.Transform(block, QrcEncK2);
        }
        ApplyQmc1Mask(result);
        return result;
    }

    private static void ApplyQmc1Mask(Span<byte> data)
    {
        for (int i = 0; i < data.Length; i++)
        {
            int index = i > 0x7FFF ? (i % 0x7FFF) & 0x7F : i & 0x7F;
            data[i] ^= Qmc1Mask[index];
        }
    }

    // Most local .qrc files decompress to <QrcInfos><LyricInfo><Lyric_1 LyricContent="..."/></LyricInfo></QrcInfos>;
    // instrumental or line-only files decompress directly to LRC text.
    // QQ writes literal newlines inside the LyricContent attribute, which XML 1.0 attribute normalization would turn
    // into spaces; preserving them as &#10; before XmlReader keeps every line intact while retaining entity decoding
    // and DTD prohibition.
    private static string? ExtractQrcContent(string decoded)
    {
        string trimmed = decoded.TrimStart();
        if (trimmed.Length == 0) return null;
        if (trimmed[0] != '<') return decoded;
        string normalized = PreserveAttributeNewlines(decoded, "LyricContent");
        try
        {
            using var reader = XmlReader.Create(new StringReader(normalized), new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaxBytes * 2,
            });
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element && reader.GetAttribute("LyricContent") is { Length: > 0 } content)
                    return content;
            }
            return null;
        }
        catch (XmlException) { return null; }
    }

    private static string PreserveAttributeNewlines(string xml, string attributeName)
    {
        string needle = attributeName + "=";
        int idx = xml.IndexOf(needle, StringComparison.Ordinal);
        if (idx < 0) return xml;
        int quotePos = idx + needle.Length;
        while (quotePos < xml.Length && char.IsWhiteSpace(xml[quotePos])) quotePos++;
        if (quotePos >= xml.Length || (xml[quotePos] != '"' && xml[quotePos] != '\'')) return xml;
        char quote = xml[quotePos];
        int end = xml.IndexOf(quote, quotePos + 1);
        if (end < 0) return xml;
        var value = xml.AsSpan(quotePos + 1, end - quotePos - 1);
        if (value.IndexOfAny('\r', '\n') < 0) return xml;
        var sb = new StringBuilder(xml.Length + 256);
        sb.Append(xml, 0, quotePos + 1);
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c == '\r')
            {
                if (i + 1 < value.Length && value[i + 1] == '\n') i++;
                sb.Append("&#10;");
            }
            else if (c == '\n') sb.Append("&#10;");
            else sb.Append(c);
        }
        sb.Append(xml, end, xml.Length - end);
        return sb.ToString();
    }

    // Parses QRC word rows ("[start,dur]word(wStart,wDur)...") directly into LyricLine/LyricWord rather than rewriting
    // into YRC syntax, because real QRC words can contain literal '(' characters (such as "(Jay Chou)").
    private static (Lyrics? Lyrics, LocalLyricKind Kind) ParseQrcContent(string content, double duration, string source)
    {
        double offset = 0;
        var offsetMatch = QrcOffsetRegex().Match(content);
        if (offsetMatch.Success && double.TryParse(offsetMatch.Groups[1].Value, CultureInfo.InvariantCulture, out double ms))
            offset = ms / 1000.0;

        var lines = new List<LyricLine>();
        bool hasWords = false;
        foreach (string raw in content.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0) continue;
            var qrcRow = QrcLineRegex().Match(line);
            if (qrcRow.Success)
            {
                long startMs = long.Parse(qrcRow.Groups[1].Value, CultureInfo.InvariantCulture);
                string tail = qrcRow.Groups[3].Value;
                var matches = QrcWordRegex().Matches(tail);
                if (matches.Count > 0)
                {
                    var words = new List<LyricWord>(matches.Count);
                    var builder = new StringBuilder(tail.Length);
                    int cursor = 0;
                    foreach (Match m in matches)
                    {
                        string fragment = tail[cursor..m.Index];
                        cursor = m.Index + m.Length;
                        if (fragment.Length == 0) continue;
                        double wordStart = Math.Max(0, long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) / 1000.0 + offset);
                        double wordDuration = long.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) / 1000.0;
                        words.Add(new LyricWord(wordStart, fragment.Length, wordDuration));
                        builder.Append(fragment);
                    }
                    if (cursor < tail.Length)
                    {
                        string trailingText = tail[cursor..];
                        builder.Append(trailingText);
                        if (words.Count > 0)
                            words[^1] = words[^1] with { Count = words[^1].Count + trailingText.Length };
                    }
                    string text = builder.ToString();
                    int trailingSpaces = text.Length - text.TrimEnd(' ', '\t').Length;
                    if (trailingSpaces > 0)
                    {
                        text = text[..^trailingSpaces];
                        int drop = trailingSpaces;
                        while (drop > 0 && words.Count > 0)
                        {
                            if (words[^1].Count <= drop) { drop -= words[^1].Count; words.RemoveAt(words.Count - 1); }
                            else { words[^1] = words[^1] with { Count = words[^1].Count - drop }; drop = 0; }
                        }
                    }
                    if (text.Length > 0)
                    {
                        lines.Add(new LyricLine(Math.Max(0, startMs / 1000.0 + offset), text, words.Count > 0 ? words : null));
                        if (words.Count > 0) hasWords = true;
                    }
                }
                else
                {
                    string text = tail.Trim();
                    if (text.Length > 0)
                        lines.Add(new LyricLine(Math.Max(0, startMs / 1000.0 + offset), text));
                }
                continue;
            }

            // Fallback for ordinary LRC rows inside a QRC file (such as instrumental notices).
            var stamps = LrcStampRegex().Matches(line);
            if (stamps.Count > 0)
            {
                string body = line[(stamps[^1].Index + stamps[^1].Length)..].Trim();
                foreach (Match stamp in stamps)
                {
                    double stampTime = int.Parse(stamp.Groups[1].Value, CultureInfo.InvariantCulture) * 60
                        + int.Parse(stamp.Groups[2].Value, CultureInfo.InvariantCulture);
                    if (stamp.Groups[3].Success)
                        stampTime += double.Parse("0." + stamp.Groups[3].Value, CultureInfo.InvariantCulture);
                    lines.Add(new LyricLine(Math.Max(0, stampTime + offset), body));
                }
            }
        }

        if (lines.Count == 0) return (null, LocalLyricKind.Word);
        var kind = hasWords ? LocalLyricKind.Word : LocalLyricKind.Line;
        if (Lyrics.InstrumentalNotice(lines.Select(l => l.Text)))
            return (new Lyrics([], true, source, Instrumental: true), kind);
        return (new Lyrics(Lyrics.WithoutShortGaps([.. lines.OrderBy(l => l.Seconds).Distinct()]), true, source), kind);
    }

    [GeneratedRegex(@"\[offset:([+-]?\d+)\]", RegexOptions.IgnoreCase)] private static partial Regex QrcOffsetRegex();
    [GeneratedRegex(@"\A\[(\d{1,9}),(\d{1,9})\](.*)\z")] private static partial Regex QrcLineRegex();
    [GeneratedRegex(@"\((\d{1,9}),(\d{1,9})\)")] private static partial Regex QrcWordRegex();

    // Clean-room implementation of QQ Music's non-standard DES variant.
    // Differs from FIPS 46-3 in three ways:
    //   1. Each 32-bit half of a 64-bit block or key is read/written in little-endian byte order.
    //   2. Two S-box entries differ from FIPS 46-3: S2[23] is 15 (standard 14), S4[53] is 10 (standard 1).
    //   3. PC-2 indexes the 28-bit D half at (pc2[j] - 27) instead of (pc2[j] - 28), reading a zero bit at 55.
    private static class QqDes
    {
        private static readonly byte[] Ip =
        [
            57, 49, 41, 33, 25, 17,  9,  1, 59, 51, 43, 35, 27, 19, 11,  3,
            61, 53, 45, 37, 29, 21, 13,  5, 63, 55, 47, 39, 31, 23, 15,  7,
            56, 48, 40, 32, 24, 16,  8,  0, 58, 50, 42, 34, 26, 18, 10,  2,
            60, 52, 44, 36, 28, 20, 12,  4, 62, 54, 46, 38, 30, 22, 14,  6,
        ];

        private static readonly byte[] Fp =
        [
            39,  7, 47, 15, 55, 23, 63, 31, 38,  6, 46, 14, 54, 22, 62, 30,
            37,  5, 45, 13, 53, 21, 61, 29, 36,  4, 44, 12, 52, 20, 60, 28,
            35,  3, 43, 11, 51, 19, 59, 27, 34,  2, 42, 10, 50, 18, 58, 26,
            33,  1, 41,  9, 49, 17, 57, 25, 32,  0, 40,  8, 48, 16, 56, 24,
        ];

        private static readonly byte[] Expansion =
        [
            31,  0,  1,  2,  3,  4,  3,  4,  5,  6,  7,  8,
             7,  8,  9, 10, 11, 12, 11, 12, 13, 14, 15, 16,
            15, 16, 17, 18, 19, 20, 19, 20, 21, 22, 23, 24,
            23, 24, 25, 26, 27, 28, 27, 28, 29, 30, 31,  0,
        ];

        private static readonly byte[] PBox =
        [
            15,  6, 19, 20, 28, 11, 27, 16,  0, 14, 22, 25,  4, 17, 30,  9,
             1,  7, 23, 13, 31, 26,  2,  8, 18, 12, 29,  5, 21, 10,  3, 24,
        ];

        private static readonly byte[] Pc1C =
        [
            56, 48, 40, 32, 24, 16,  8,  0, 57, 49, 41, 33, 25, 17,
             9,  1, 58, 50, 42, 34, 26, 18, 10,  2, 59, 51, 43, 35,
        ];

        private static readonly byte[] Pc1D =
        [
            62, 54, 46, 38, 30, 22, 14,  6, 61, 53, 45, 37, 29, 21,
            13,  5, 60, 52, 44, 36, 28, 20, 12,  4, 27, 19, 11,  3,
        ];

        private static readonly byte[] Pc2 =
        [
            13, 16, 10, 23,  0,  4,  2, 27, 14,  5, 20,  9,
            22, 18, 11,  3, 25,  7, 15,  6, 26, 19, 12,  1,
            40, 51, 30, 36, 46, 54, 29, 39, 50, 44, 32, 47,
            43, 48, 38, 55, 33, 52, 45, 41, 49, 35, 28, 31,
        ];

        private static readonly byte[] RoundShifts = [1, 1, 2, 2, 2, 2, 2, 2, 1, 2, 2, 2, 2, 2, 2, 1];

        private static readonly byte[][] SBoxes =
        [
            [14, 4, 13, 1, 2, 15, 11, 8, 3, 10, 6, 12, 5, 9, 0, 7, 0, 15, 7, 4, 14, 2, 13, 1, 10, 6, 12, 11, 9, 5, 3, 8, 4, 1, 14, 8, 13, 6, 2, 11, 15, 12, 9, 7, 3, 10, 5, 0, 15, 12, 8, 2, 4, 9, 1, 7, 5, 11, 3, 14, 10, 0, 6, 13],
            [15, 1, 8, 14, 6, 11, 3, 4, 9, 7, 2, 13, 12, 0, 5, 10, 3, 13, 4, 7, 15, 2, 8, 15, 12, 0, 1, 10, 6, 9, 11, 5, 0, 14, 7, 11, 10, 4, 13, 1, 5, 8, 12, 6, 9, 3, 2, 15, 13, 8, 10, 1, 3, 15, 4, 2, 11, 6, 7, 12, 0, 5, 14, 9],
            [10, 0, 9, 14, 6, 3, 15, 5, 1, 13, 12, 7, 11, 4, 2, 8, 13, 7, 0, 9, 3, 4, 6, 10, 2, 8, 5, 14, 12, 11, 15, 1, 13, 6, 4, 9, 8, 15, 3, 0, 11, 1, 2, 12, 5, 10, 14, 7, 1, 10, 13, 0, 6, 9, 8, 7, 4, 15, 14, 3, 11, 5, 2, 12],
            [7, 13, 14, 3, 0, 6, 9, 10, 1, 2, 8, 5, 11, 12, 4, 15, 13, 8, 11, 5, 6, 15, 0, 3, 4, 7, 2, 12, 1, 10, 14, 9, 10, 6, 9, 0, 12, 11, 7, 13, 15, 1, 3, 14, 5, 2, 8, 4, 3, 15, 0, 6, 10, 10, 13, 8, 9, 4, 5, 11, 12, 7, 2, 14],
            [2, 12, 4, 1, 7, 10, 11, 6, 8, 5, 3, 15, 13, 0, 14, 9, 14, 11, 2, 12, 4, 7, 13, 1, 5, 0, 15, 10, 3, 9, 8, 6, 4, 2, 1, 11, 10, 13, 7, 8, 15, 9, 12, 5, 6, 3, 0, 14, 11, 8, 12, 7, 1, 14, 2, 13, 6, 15, 0, 9, 10, 4, 5, 3],
            [12, 1, 10, 15, 9, 2, 6, 8, 0, 13, 3, 4, 14, 7, 5, 11, 10, 15, 4, 2, 7, 12, 9, 5, 6, 1, 13, 14, 0, 11, 3, 8, 9, 14, 15, 5, 2, 8, 12, 3, 7, 0, 4, 10, 1, 13, 11, 6, 4, 3, 2, 12, 9, 5, 15, 10, 11, 14, 1, 7, 6, 0, 8, 13],
            [4, 11, 2, 14, 15, 0, 8, 13, 3, 12, 9, 7, 5, 10, 6, 1, 13, 0, 11, 7, 4, 9, 1, 10, 14, 3, 5, 12, 2, 15, 8, 6, 1, 4, 11, 13, 12, 3, 7, 14, 10, 15, 6, 8, 0, 5, 9, 2, 6, 11, 13, 8, 1, 4, 10, 7, 9, 5, 0, 15, 14, 2, 3, 12],
            [13, 2, 8, 4, 6, 15, 11, 1, 10, 9, 3, 14, 5, 0, 12, 7, 1, 15, 13, 8, 10, 3, 7, 4, 12, 5, 6, 11, 0, 14, 9, 2, 7, 11, 4, 1, 9, 12, 14, 2, 0, 6, 10, 13, 15, 3, 5, 8, 2, 1, 14, 7, 4, 10, 8, 13, 15, 12, 9, 0, 3, 5, 6, 11],
        ];

        private static ulong ReadBlock(ReadOnlySpan<byte> bytes) =>
            ((ulong)BinaryPrimitives.ReadUInt32LittleEndian(bytes) << 32) | BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]);

        private static void WriteBlock(Span<byte> bytes, ulong value)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, (uint)(value >> 32));
            BinaryPrimitives.WriteUInt32LittleEndian(bytes[4..], (uint)value);
        }

        public static ulong[] Schedule(ReadOnlySpan<byte> key, bool decrypt)
        {
            ulong raw = ReadBlock(key);
            uint c = 0, d = 0;
            for (int i = 0; i < 28; i++)
            {
                c |= (uint)(((raw >> (63 - Pc1C[i])) & 1) << (31 - i));
                d |= (uint)(((raw >> (63 - Pc1D[i])) & 1) << (31 - i));
            }
            var subkeys = new ulong[16];
            for (int round = 0; round < 16; round++)
            {
                int shift = RoundShifts[round];
                c = ((c << shift) | (c >> (28 - shift))) & 0xFFFF_FFF0u;
                d = ((d << shift) | (d >> (28 - shift))) & 0xFFFF_FFF0u;
                ulong subkey = 0;
                for (int j = 0; j < 24; j++)
                    subkey |= (ulong)((c >> (31 - Pc2[j])) & 1) << (47 - j);
                for (int j = 24; j < 48; j++)
                    subkey |= (ulong)((d >> (31 - (Pc2[j] - 27))) & 1) << (47 - j);
                subkeys[decrypt ? 15 - round : round] = subkey;
            }
            return subkeys;
        }

        public static void Transform(Span<byte> block, ulong[] subkeys)
        {
            ulong value = ReadBlock(block);
            ulong permuted = 0;
            for (int i = 0; i < 64; i++)
                permuted |= ((value >> (63 - Ip[i])) & 1) << (63 - i);
            uint left = (uint)(permuted >> 32), right = (uint)permuted;
            for (int round = 0; round < 16; round++)
            {
                uint next = left ^ Feistel(right, subkeys[round]);
                left = right;
                right = next;
            }
            ulong preoutput = ((ulong)right << 32) | left;
            ulong output = 0;
            for (int i = 0; i < 64; i++)
                output |= ((preoutput >> (63 - Fp[i])) & 1) << (63 - i);
            WriteBlock(block, output);
        }

        private static uint Feistel(uint right, ulong subkey)
        {
            ulong expanded = 0;
            for (int i = 0; i < 48; i++)
                expanded |= (ulong)((right >> (31 - Expansion[i])) & 1) << (47 - i);
            expanded ^= subkey;
            uint substituted = 0;
            for (int i = 0; i < 8; i++)
            {
                int six = (int)((expanded >> (42 - i * 6)) & 0x3F);
                int index = (six & 0x20) | ((six & 1) << 4) | ((six >> 1) & 0x0F);
                substituted = (substituted << 4) | SBoxes[i][index];
            }
            uint permuted = 0;
            for (int i = 0; i < 32; i++)
                permuted |= ((substituted >> (31 - PBox[i])) & 1) << (31 - i);
            return permuted;
        }
    }
}
