using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace BrimDeck.Core;

// Bodian Music (波点音乐, Kuwo's Flutter player, bodian_pc.exe) reports no system media session, but it writes what it plays to
// its own log (in %LOCALAPPDATA%\cn.wenyu.bodian\bodian_pc\bdlog, LogFiles), each line opening with its local time to the
// millisecond. Measured on version 1.1.7 (2026-12-17):
//   "[I] initLogger init finish"                 the first line of every start of the player
//   "[I] 歌曲的完整参数信息:{id: 51387397, name: 偏爱, albumId: 55897, album: …, albumPic: https://…webp, albumPic120: …,
//    artist: 张芸京, artistId: 5219, …, duration: 212, …}"   a song is loaded, from its start; also when the same song is
//                                                 played again after a stop
//   "[I] mpv playing event=true" / "=false"      it plays, or stops playing (pause, stop, end, loading)
//   "[I] home/exit [_HomePageState.appDestroy:223] start exit"   the player quits
// A seek leaves no line at all (measured: a song dragged 46 seconds ahead logged nothing until the next song), so the log alone
// gives the time the song has played since it was loaded; the player's progress bar corrects it (ApplySlider). The fields read
// are kept; the rest of the line is not.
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

// Played: how far into the song it was at At; while it plays it runs on from there. Loaded: when the song was loaded.
public sealed record BodianLogTrack(string SongId, string Title, string Artist, string Album, string CoverUrl, TimeSpan Duration,
    bool Playing, TimeSpan Played, DateTimeOffset At, DateTimeOffset Loaded)
{
    public TimeSpan PositionAt(DateTimeOffset at)
    {
        var position = Played + (Playing && at > At ? at - At : TimeSpan.Zero);
        return Duration > TimeSpan.Zero && position > Duration ? Duration : position;
    }
}

// The player's progress bar as its accessibility tree gives it: the share of the song played in whole percent, rounded (measured
// 2026-12-17: from a song's start the bar showed 1%, 2% and 3% at 1.34, 3.60 and 5.80 seconds into a 224-second song, the rounded
// times 1.12, 3.36 and 5.60 plus the 0.2 seconds the player takes to start sounding), and when it last changed.
public sealed record BodianSlider(int Percent, DateTimeOffset At);

public sealed record BodianLogState
{
    public BodianLogTrack? Track { get; init; }
    // Lines of the player's handling of a play or pause key, and songs loaded: a command sent to it waits for one of them.
    public long Toggles { get; init; }
    public long Songs { get; init; }
    public BodianSlider? Slider { get; init; }

    // How long after the song reaches a value the bar's change reaches BrimDeck while it plays: a step came 0.2 seconds after the
    // rounded time counted from the play line (measured on three steps, BodianSlider), and lyrics set by the step without it were
    // heard a little ahead of the words shown (the user's report, 2026-12-17).
    internal static readonly TimeSpan SliderDelay = TimeSpan.FromSeconds(0.2);
    // When BrimDeck itself last moved the bar (Seek), and how long after that the bar's report of the move only confirms it.
    public DateTimeOffset? Sought { get; init; }
    internal static readonly TimeSpan SeekSettle = TimeSpan.FromSeconds(2);

    // BrimDeck moved the bar to position at the time at: the position is known exactly, and the bar's next value only rounds it.
    public BodianLogState Seek(TimeSpan position, DateTimeOffset at) => Track is not { } track ? this : this with
    {
        Track = track with { Played = position < TimeSpan.Zero ? TimeSpan.Zero : track.Duration > TimeSpan.Zero && position > track.Duration ? track.Duration : position, At = at },
        Sought = at
    };

    // The progress bar moved to percent at the time at. A step of one while the song plays happens the moment the song reaches the
    // middle between the two percents, which puts the position there exactly (SliderDelay ago); any other change (a seek, the first
    // value read) only says the position is within half a percent of it, so a position already within that keeps running, and one
    // outside it moves to the percent itself until the next step puts it exactly.
    public BodianLogState ApplySlider(int percent, DateTimeOffset at)
    {
        var previous = Slider;
        var next = this with { Slider = new(percent, at) };
        if (Track is not { } track || track.Duration <= TimeSpan.Zero || at < track.Loaded || percent is < 0 or > 100) return next;
        double length = track.Duration.TotalSeconds, step = length / 100;
        // The bar's first value after BrimDeck's own seek reports it, though it may look like a step from the value before.
        if (Sought is { } sought && !(previous?.At >= sought) && at >= sought && at - sought < SeekSettle && Math.Abs(track.PositionAt(at).TotalSeconds - percent * step) <= step) return next;
        bool stepped = previous is { } before && before.At >= track.Loaded && percent == before.Percent + 1
            && (track.Playing || (at - before.At).TotalSeconds is var gap && gap > step / 2 && gap < step * 1.5);
        // A paused song stays where the bar says; a playing one has moved on since.
        double late = stepped || track.Playing ? SliderDelay.TotalSeconds : 0, position;
        if (stepped) position = (percent - 0.5) * step + late;
        else
        {
            double predicted = track.PositionAt(at).TotalSeconds;
            if (predicted >= (percent - 0.5) * step + late && predicted <= (percent + 0.5) * step + late) return next;
            position = percent * step + late;
        }
        return next with { Track = track with { Played = TimeSpan.FromSeconds(Math.Clamp(position, 0, length)), At = at } };
    }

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
                    Track = new(e.SongId, e.Title, e.Artist, e.Album, e.CoverUrl, TimeSpan.FromSeconds(e.DurationSeconds), false, TimeSpan.Zero, e.At, e.At)
                };
            case BodianLogKind.Toggle:
                return this with { Toggles = Toggles + 1 };
            // A position the progress bar set after this line was written (the log is read a moment late) stands.
            case BodianLogKind.Playing when Track is { Playing: false } paused:
                return this with { Track = paused with { Playing = true, At = e.At > paused.At ? e.At : paused.At } };
            case BodianLogKind.Stopped when Track is { Playing: true } playing:
                return this with { Track = playing with { Playing = false, Played = playing.PositionAt(e.At), At = e.At > playing.At ? e.At : playing.At } };
            default:
                return this;
        }
    }
}

public static partial class BodianLog
{
    public const string SongIdPrefix = "bodian:";

    // The log's folder for the current Windows user. The player's logger (mixin_logger.dll) writes log_<n>.log, always to the one
    // with the highest number: a file that reaches the size limit is followed by the next number, and once the files reach the
    // count limit the lowest is deleted (read from mixin_logger's source, whose file name pattern its DLL in 1.1.7 holds; its
    // defaults are 10 MB and 10 files, the player's own limits were not read). A player used for long writes to log_1.log or
    // later, while log_0.log stops changing or is gone (#625).
    public static string DefaultFolder() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "cn.wenyu.bodian", "bodian_pc", "bdlog");

    // The number n of a file named log_<n>.log, or -1 for any other file.
    public static int Number(string path)
    {
        var name = Path.GetFileName(path.AsSpan());
        if (!name.StartsWith("log_", StringComparison.OrdinalIgnoreCase) || !name.EndsWith(".log", StringComparison.OrdinalIgnoreCase)) return -1;
        var digits = name[4..^4];
        return digits.Length is > 0 and <= 9 && digits.IndexOfAnyExceptInRange('0', '9') < 0 ? int.Parse(digits, CultureInfo.InvariantCulture) : -1;
    }

    // The log files among paths, oldest first: the last is the one the player writes to.
    public static IReadOnlyList<string> LogFiles(IEnumerable<string> paths) =>
        paths.Select(path => (Path: path, Number: Number(path))).Where(file => file.Number >= 0).OrderBy(file => file.Number).Select(file => file.Path).ToList();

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

    // What the player is on, from the log files (oldest first, the last one written to): from the newest backwards, a window read
    // from a file's end doubles from tail until it holds a song or a start of the player, or reaches the file's start, and the
    // file before it is looked in next, until budget bytes have been covered; the lines from there to the end of the newest are
    // applied in order. Next: where the newest file's whole lines end. Without a song or a start in reach, the newest file's
    // lines alone are applied.
    public static async Task<(BodianLogState State, long Next)> ReplayAsync(IReadOnlyList<Stream> files, BodianLogState seed, long tail, long budget, CancellationToken token)
    {
        if (files.Count == 0) return (seed, 0);
        (BodianLogState State, long Next)? newest = null;
        for (int i = files.Count - 1; i >= 0 && budget > 0; i--)
        {
            long length = files[i].Length;
            for (long window = Math.Min(tail, budget); ; window = Math.Min(window * 2, budget))
            {
                long start = Math.Max(0, length - window);
                var (state, started, next) = await ReadLinesAsync(files[i], start, length, true, seed, token).ConfigureAwait(false);
                if (i == files.Count - 1) newest = (state, next);
                if (state.Track is not null || started)
                {
                    for (int later = i + 1; later < files.Count; later++)
                        (state, _, next) = await ReadLinesAsync(files[later], 0, files[later].Length, false, state, token).ConfigureAwait(false);
                    return (state, next);
                }
                if (start == 0 || window >= budget) { budget -= length - start; break; }
            }
        }
        return newest ?? (seed, 0);
    }

    // Dart's printing of the song's map: "key: value" pairs joined by ", ", in a fixed order. A title with ", albumId: " in it
    // would be cut there; none has been seen.
    [GeneratedRegex(@"\{id: (?<id>\d{1,12}), name: (?<name>.*?), albumId: \d*, album: (?<album>.*?), albumPic: (?<pic>\S*), albumPic120: .*?, artist: (?<artist>.*?), artistId: .*?, duration: (?<duration>\d{1,6}),")]
    private static partial Regex SongRegex();
}
