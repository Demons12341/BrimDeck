using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace BrimDeck.Core;

// Bodian Music (波点音乐, Kuwo's Flutter player, bodian_pc.exe) reports no system media session, but it writes what it plays to
// its own log (%LOCALAPPDATA%\cn.wenyu.bodian\bodian_pc\bdlog\log_0.log, appended to at every start), each line opening with
// its local time to the millisecond. Measured on version 1.1.7 (2026-12-17):
//   "[I] initLogger init finish"                 the first line of every start of the player
//   "[I] 歌曲的完整参数信息:{id: 51387397, name: 偏爱, albumId: 55897, album: …, albumPic: https://…webp, albumPic120: …,
//    artist: 张芸京, artistId: 5219, …, duration: 212, …}"   a song is loaded, from its start; also when the same song is
//                                                 played again after a stop
//   "[I] mpv playing event=true" / "=false"      it plays, or stops playing (pause, stop, end, loading)
//   "[I] home/exit [_HomePageState.appDestroy:223] start exit"   the player quits
// A seek leaves no line at all (measured: a song dragged 46 seconds ahead logged nothing until the next song), so the position
// is the time the song has played since it was loaded. The fields read are kept; the rest of the line is not.
public enum BodianLogKind { Start, Song, Playing, Stopped, Toggle, Exit }

public sealed record BodianLogEvent(BodianLogKind Kind, DateTimeOffset At)
{
    public string SongId { get; init; } = "";
    public string Title { get; init; } = "";
    public string Artist { get; init; } = "";
    public string Album { get; init; } = "";
    public string CoverUrl { get; init; } = "";
    public double DurationSeconds { get; init; }
}

// Played: how far into the song it was at At, the time it has played since it was loaded; while it plays it runs on from there.
public sealed record BodianLogTrack(string SongId, string Title, string Artist, string Album, string CoverUrl, TimeSpan Duration,
    bool Playing, TimeSpan Played, DateTimeOffset At);

public sealed record BodianLogState
{
    public BodianLogTrack? Track { get; init; }
    // Lines of the player's handling of a play or pause key, and songs loaded: a command sent to it waits for one of them.
    public long Toggles { get; init; }
    public long Songs { get; init; }

    public BodianLogState Apply(BodianLogEvent e)
    {
        switch (e.Kind)
        {
            case BodianLogKind.Start:
            case BodianLogKind.Exit:
                return this with { Track = null };
            case BodianLogKind.Song:
                return this with
                {
                    Songs = Songs + 1,
                    Track = new(e.SongId, e.Title, e.Artist, e.Album, e.CoverUrl, TimeSpan.FromSeconds(e.DurationSeconds), false, TimeSpan.Zero, e.At)
                };
            case BodianLogKind.Toggle:
                return this with { Toggles = Toggles + 1 };
            case BodianLogKind.Playing when Track is { Playing: false } paused:
                return this with { Track = paused with { Playing = true, At = e.At } };
            case BodianLogKind.Stopped when Track is { Playing: true } playing:
                var played = playing.Played + (e.At > playing.At ? e.At - playing.At : TimeSpan.Zero);
                if (playing.Duration > TimeSpan.Zero && played > playing.Duration) played = playing.Duration;
                return this with { Track = playing with { Playing = false, Played = played, At = e.At } };
            default:
                return this;
        }
    }
}

public static partial class BodianLog
{
    public const string SongIdPrefix = "bodian:";

    // The log's path for the current Windows user.
    public static string DefaultPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "cn.wenyu.bodian", "bodian_pc", "bdlog", "log_0.log");

    // The song's Kuwo ID from the SongId this source gives it, or "" for another player's song.
    public static string KuwoId(string songId) =>
        songId.StartsWith(SongIdPrefix, StringComparison.Ordinal) && songId.Length > SongIdPrefix.Length && songId.AsSpan(SongIdPrefix.Length).IndexOfAnyExceptInRange('0', '9') < 0
            ? songId[SongIdPrefix.Length..] : "";

    // The address of the album picture as JPEG: the log gives a WebP, which Windows decodes only with an extension that may be
    // missing; Kuwo's image server gives the same picture as JPEG under the same path ending in .jpg (measured).
    public static string JpegCover(string url) =>
        url.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) && url.StartsWith("https://img", StringComparison.OrdinalIgnoreCase)
            ? url[..^5] + ".jpg" : url;

    public static BodianLogEvent? Parse(string line)
    {
        // Lines with a whole reply (lyrics, lists) run to thousands of characters and say nothing read here; the song line is
        // about 3000.
        if (line.Length < 30 || line.Length > 65_536 || !DateTime.TryParseExact(line.AsSpan(0, 23), "yyyy-MM-dd HH:mm:ss.fff",
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var local)) return null;
        var at = new DateTimeOffset(local);
        var body = line.AsSpan(23);
        if (body.StartsWith(" [I] mpv playing event=true", StringComparison.Ordinal)) return new(BodianLogKind.Playing, at);
        if (body.StartsWith(" [I] mpv playing event=false", StringComparison.Ordinal)) return new(BodianLogKind.Stopped, at);
        if (body.StartsWith(" [I] togglePlay current playing=", StringComparison.Ordinal)) return new(BodianLogKind.Toggle, at);
        if (body.StartsWith(" [I] home/exit ", StringComparison.Ordinal) && body.EndsWith("start exit", StringComparison.Ordinal)) return new(BodianLogKind.Exit, at);
        if (body.EndsWith("initLogger init finish", StringComparison.Ordinal) && body.StartsWith(" [I] ", StringComparison.Ordinal)) return new(BodianLogKind.Start, at);
        if (!body.StartsWith(" [I] 歌曲的完整参数信息:{id: ", StringComparison.Ordinal)) return null;
        var song = SongRegex().Match(line, 23);
        if (!song.Success) return null;
        string title = song.Groups["name"].Value.Trim();
        if (title.Length == 0) return null;
        return new(BodianLogKind.Song, at)
        {
            SongId = SongIdPrefix + song.Groups["id"].Value,
            Title = title,
            Album = song.Groups["album"].Value.Trim(),
            CoverUrl = song.Groups["pic"].Value,
            Artist = song.Groups["artist"].Value.Trim(),
            DurationSeconds = double.Parse(song.Groups["duration"].Value, CultureInfo.InvariantCulture)
        };
    }

    // The whole lines from start up to length. A window read from inside the file (partial) skips its first line, which it may
    // have entered halfway; a poll goes on from the end of the last whole line read. A last line not yet ended is left for the
    // next poll, which reads it again from its start (Next). Started: a start of the player was among them.
    public static async Task<(BodianLogState State, bool Started, long Next)> ReadLinesAsync(Stream stream, long start, long length, bool partial, BodianLogState state, CancellationToken token)
    {
        stream.Position = start;
        var bytes = new byte[65536];
        var line = new MemoryStream();
        bool skip = partial && start > 0, started = false;
        long next = start;
        for (long offset = start; offset < length;)
        {
            int count = await stream.ReadAsync(bytes.AsMemory(0, (int)Math.Min(bytes.Length, length - offset)), token).ConfigureAwait(false);
            if (count == 0) break;
            // A newline is one byte in UTF-8 and never part of another character, so lines are cut before decoding.
            for (int from = 0; from < count;)
            {
                int end = Array.IndexOf(bytes, (byte)'\n', from, count - from);
                int stop = end < 0 ? count : end;
                if (!skip && line.Length < 65_536) line.Write(bytes, from, Math.Min(stop - from, 65_536 - (int)line.Length));
                if (end < 0) break;
                if (!skip && Parse(Encoding.UTF8.GetString(line.GetBuffer(), 0, (int)line.Length).TrimEnd('\r')) is { } e)
                {
                    if (e.Kind == BodianLogKind.Start) started = true;
                    state = state.Apply(e);
                }
                line.SetLength(0); skip = false;
                from = end + 1;
                next = offset + from;
            }
            offset += count;
        }
        return (state, started, next);
    }

    // Dart's printing of the song's map: "key: value" pairs joined by ", ", in a fixed order. A title with ", albumId: " in it
    // would be cut there; none has been seen.
    [GeneratedRegex(@"\{id: (?<id>\d{1,12}), name: (?<name>.*?), albumId: \d*, album: (?<album>.*?), albumPic: (?<pic>\S*), albumPic120: .*?, artist: (?<artist>.*?), artistId: .*?, duration: (?<duration>\d{1,6}),")]
    private static partial Regex SongRegex();
}
