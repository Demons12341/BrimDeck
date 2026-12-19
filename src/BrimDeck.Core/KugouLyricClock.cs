using System.Globalization;
using System.Text;

namespace BrimDeck.Core;

// KuGou's system media session may supply playback state without position. The lyrics and read-only
// progress bar share this clock. Seeking and track identity stay on the real player timeline.
public sealed class KugouLyricClock
{
    public readonly record struct Sample(DateTimeOffset Written, string Caption, int Milliseconds);
    private DateTimeOffset _at, _acceptFrom;
    private double _seconds, _rate;
    private Sample? _last;
    private MediaTrack? _lastTimeline;
    public bool Active { get; private set; }
    public DateTimeOffset LastRead { get; private set; }
    public double Position(DateTimeOffset now) => _seconds + Math.Max(0, (now - _at).TotalSeconds) * _rate;

    // A lyric's end is an estimate only. An outro can run beyond it, so never cap the clock itself.
    public static (double Seconds, bool Estimated) Duration(MediaTrack track, Lyrics lyrics)
    {
        if (track.Duration > TimeSpan.Zero) return (track.Duration.TotalSeconds, false);
        if (lyrics.RecordingSeconds > 0) return (lyrics.RecordingSeconds, false);
        if (!lyrics.Synced || lyrics.Lines.Count == 0) return default;
        var last = lyrics.Lines[^1];
        double end = last.Words is { Count: > 0 } words ? Math.Max(last.Seconds, words[^1].Time + words[^1].Duration) : last.Seconds;
        return end >= 10 && double.IsFinite(end) ? (end, true) : default;
    }

    public void Observe(MediaTrack? track, bool changedSong, DateTimeOffset now)
    {
        if (track is not { IsKugou: true, State: MediaState.Playing or MediaState.Paused } || track.HasTimeline)
        {
            _lastTimeline = track is { IsKugou: true, HasTimeline: true, State: MediaState.Playing or MediaState.Paused } ? track : null;
            _at = now;
            Active = false;
            return;
        }
        if (!Active || changedSong)
        {
            // A gap in the same song continues from the player. An older INI entry must not undo a seek.
            var previous = changedSong ? null : _lastTimeline;
            _acceptFrom = previous is not null ? _at : now.AddSeconds(Active || _lastTimeline is not null ? -2 : -60);
            _seconds = previous?.Position(now).TotalSeconds ?? 0;
            _lastTimeline = null;
            _last = null;
            LastRead = default;
        }
        else
        {
            _seconds = Position(now);
            if ((_rate > 0) != (track.State == MediaState.Playing)) _acceptFrom = now.AddSeconds(-1);
        }
        Active = true;
        _at = now;
        _rate = track.State != MediaState.Playing ? 0 : double.IsFinite(track.Rate) && track.Rate > 0 ? track.Rate : 1;
    }

    public bool Correct(MediaTrack track, Sample sample, DateTimeOffset now)
    {
        if (!Active || !track.IsKugou || track.HasTimeline || sample.Written <= LastRead || sample.Written > now) return false;
        if (sample.Written < _acceptFrom || now - sample.Written > TimeSpan.FromMinutes(1) || sample.Milliseconds < 0) return false;
        // Artist metadata can arrive after the first read. Retry the same version until it matches.
        if (!Matches(track, sample.Caption)) return false;
        LastRead = sample.Written;
        // Unrelated INI writes can leave the same checkpoint in place.
        if (_last?.Milliseconds == sample.Milliseconds) return false;
        _last = sample;
        double seconds = sample.Milliseconds / 1000d + (now - sample.Written).TotalSeconds * _rate;
        if (Math.Abs(seconds - Position(now)) < .15) return false;
        _at = now;
        _seconds = seconds;
        return true;
    }

    // Windows sometimes lists only the lead artist, while KuGou saves every performer in the caption.
    private static bool Matches(MediaTrack track, string caption)
    {
        string title = track.Title.Trim(), artist = track.Artist.Trim();
        if (title.Length == 0) return false;
        if (artist.Length == 0) return caption.Equals(title, StringComparison.OrdinalIgnoreCase);
        string suffix = " - " + title;
        if (!caption.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return false;
        string performers = caption[..^suffix.Length];
        return performers.Equals(artist, StringComparison.OrdinalIgnoreCase) ||
            performers.Split(['、', ',', '，', ';', '；'], StringSplitOptions.TrimEntries).Contains(artist, StringComparer.OrdinalIgnoreCase);
    }

    // KuGou rewrites the INI periodically. An incomplete write is retried on the next tick.
    public static Sample? Read(DateTimeOffset since)
    {
        try
        {
            var file = new FileInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KuGou8", "KuGou.ini"));
            if (!file.Exists || file.Length > 1024 * 1024 || file.LastWriteTimeUtc <= since) return null;
            var written = file.LastWriteTimeUtc;
            using var input = file.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(input, Encoding.Unicode, detectEncodingFromByteOrderMarks: true);
            var sample = Parse(reader, written);
            file.Refresh();
            return file.Exists && file.LastWriteTimeUtc == written ? sample : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    internal static Sample? Parse(TextReader reader, DateTimeOffset written)
    {
        bool playback = false;
        string title = "";
        int position = -1;
        while (reader.ReadLine() is { } raw)
        {
            string line = raw.Trim();
            if (line.StartsWith('['))
            {
                if (playback) break;
                playback = line.Equals("[PlaybackState]", StringComparison.OrdinalIgnoreCase);
            }
            if (!playback || line.IndexOf('=') is not (> 0 and var split)) continue;
            string key = line[..split].Trim(), value = line[(split + 1)..].Trim();
            if (key.Equals("LastPlayingTitleName", StringComparison.OrdinalIgnoreCase)) title = value;
            if (key.Equals("LastPlayingSongPos", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int ms)) position = ms;
        }
        return title.Length > 0 && position >= 0 ? new(written, title, position) : null;
    }
}
