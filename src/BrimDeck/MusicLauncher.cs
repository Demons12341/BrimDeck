using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

internal enum MusicPlayerKind { Netease, QqMusic, Kugou, SodaMusic, AppleMusic, Cloudy, Bodian }

// A player the empty music page can open: a program file, or an application's entry id (Apple Music), which is used where both
// are there. Kind is null for a player added in the settings, which brings its own name and icon; the others' names are taken
// from the current language when the page is built, so a language change reaches the tiles too.
internal sealed record MusicPlayerTarget(MusicPlayerKind? Kind, string? Executable, string? AppUserModelId, string Added = "", ImageSource? Icon = null)
{
    public string Name => Kind is { } kind ? MusicLauncher.FullName(kind) : Added;
    public ImageSource? Art => Kind is { } kind ? MusicLauncher.Art(kind) : Icon;
}

internal readonly record struct MusicLaunchResult(bool Ok, string? Error);

// Finds the players installed on this PC once, and opens one when its tile is clicked. Opening is all it does: no playback
// command, no key press and no player state is touched, so the player decides whether it resumes what it played before.
internal static class MusicLauncher
{
    private static readonly int PlayerCount = Enum.GetValues<MusicPlayerKind>().Length;
    private static readonly object Gate = new();
    private static IReadOnlyList<MusicPlayerTarget>? _players;
    private static long _playersAt = long.MinValue / 2;
    private static Task<IReadOnlyList<MusicPlayerTarget>>? _loading;
    private const long CacheFor = 300_000;

    // The installed players this application knows, then the ones added in the settings that are still on this PC.
    public static async Task<IReadOnlyList<MusicPlayerTarget>> DetectAsync(IReadOnlyList<LyricPlayer> added)
    {
        var players = await DetectAsync().ConfigureAwait(false);
        var found = await Task.WhenAll(added.Select(FindAddedAsync)).ConfigureAwait(false);
        lock (Gate)
            foreach (var key in AddedPlayers.Keys.Except(added.Select(player => (player.AppId, player.Path))).ToList()) AddedPlayers.Remove(key);
        return [.. players, .. found.OfType<MusicPlayerTarget>().Where(player => player.Executable is null
            || !players.Any(known => string.Equals(known.Executable, player.Executable, StringComparison.OrdinalIgnoreCase)))];
    }

    // What an added player is opened by, looked up again once CacheFor has passed; its icon is read again only when that changed,
    // so the page is not rebuilt for a new copy of the same picture.
    private static readonly Dictionary<(string AppId, string Path), (long At, MusicPlayerTarget? Player)> AddedPlayers = [];
    private static async Task<MusicPlayerTarget?> FindAddedAsync(LyricPlayer player)
    {
        var key = (player.AppId, player.Path);
        MusicPlayerTarget? before;
        lock (Gate)
        {
            bool known = AddedPlayers.TryGetValue(key, out var kept);
            if (known && Environment.TickCount64 - kept.At < CacheFor) return Named(kept.Player);
            before = kept.Player;
        }
        MusicPlayerTarget? found = null;
        try
        {
            var (path, entry) = await ShellAppIcon.RunOnStaAsync(() => Locate(player)).ConfigureAwait(false);
            if (before is not null && before.Executable == path && before.AppUserModelId == entry) found = before;
            else if (path is not null || entry is not null)
            {
                byte[]? png = entry is null ? null : await ShellAppIcon.PngAsync(entry).ConfigureAwait(false);
                if (png is null && path is not null) png = await ShellAppIcon.FilePngAsync(path).ConfigureAwait(false);
                // A packaged application Windows has no icon of is no longer installed.
                if (png is not null || path is not null) found = new(null, path, entry, Icon: Decode(png));
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException or System.Runtime.InteropServices.COMException) { }
        lock (Gate) AddedPlayers[key] = (Environment.TickCount64, found);
        return Named(found);
        MusicPlayerTarget? Named(MusicPlayerTarget? target) => target is null ? null : target with { Added = player.Name.Length > 0 ? player.Name : player.AppId };
    }

    // An application with an entry in the Start menu is opened by the entry, which knows the arguments its program needs (an
    // updater's "--processStart"); any other by its program file. Neither when it is no longer there.
    private static (string? Path, string? Entry) Locate(LyricPlayer player)
    {
        if (player.AppId.Contains('!')) return (null, player.AppId);
        string path = AppIdentity.FindImage(player.AppId, player.Path);
        if (!File.Exists(path)) return (null, null);
        return (path, ShellAppIcon.Target(@"shell:AppsFolder\" + player.AppId) is { } target && File.Exists(target) ? player.AppId : null);
    }

    private static BitmapSource? Decode(byte[]? png)
    {
        if (png is not { Length: > 24 }) return null;
        try
        {
            using var stream = new MemoryStream(png);
            return Decode(stream, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)));
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or InvalidOperationException or ArgumentException) { return null; }
    }
    // Kept decoded at the most pixels it is drawn with: the empty page's 34 DIP up to 260% scaling. A 128-pixel picture decoded
    // whole holds 64 KB for each player, this 30 KB.
    private static BitmapImage Decode(Stream stream, int width)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        if (width > ArtPixels) image.DecodePixelWidth = ArtPixels;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private static Task<IReadOnlyList<MusicPlayerTarget>> DetectAsync()
    {
        lock (Gate)
        {
            if (_players is not null && Environment.TickCount64 - _playersAt < CacheFor) return Task.FromResult(_players);
            if (_loading is not null) return _loading;
            var done = new TaskCompletionSource<IReadOnlyList<MusicPlayerTarget>>(TaskCreationOptions.RunContinuationsAsynchronously);
            _loading = done.Task;
            _ = LoadAsync(done);
            return done.Task;
        }
    }

    private static async Task LoadAsync(TaskCompletionSource<IReadOnlyList<MusicPlayerTarget>> done)
    {
        try
        {
            var players = await Task.Run(DetectAsyncCore).ConfigureAwait(false);
            lock (Gate) { _players = players; _playersAt = Environment.TickCount64; _loading = null; }
            done.TrySetResult(players);
        }
        catch (Exception ex)
        {
            lock (Gate) _loading = null;
            done.TrySetException(ex);
        }
    }

    private static async Task<IReadOnlyList<MusicPlayerTarget>> DetectAsyncCore()
    {
        var players = new List<MusicPlayerTarget>(PlayerCount);
        if (TryFind(NeteaseProcess.FindInstalled) is { } netease)
            players.Add(new(MusicPlayerKind.Netease, netease, null));
        if (TryFind(QqMusicInstall.FindExecutable) is { } qq)
            players.Add(new(MusicPlayerKind.QqMusic, qq, null));
        if (TryFind(() => KugouInstall.Find()?.Launcher) is { } kugou)
            players.Add(new(MusicPlayerKind.Kugou, kugou, null));
        if (TryFind(SodaMusicInstall.FindExecutable) is { } soda)
            players.Add(new(MusicPlayerKind.SodaMusic, soda, null));
        if (TryFind(BodianInstall.FindExecutable) is { } bodian)
            players.Add(new(MusicPlayerKind.Bodian, bodian, null));
        string? apple = null;
        try { apple = await AppleMusicInstall.FindAppUserModelIdAsync().ConfigureAwait(false); } catch { }
        if (apple is not null)
            players.Add(new(MusicPlayerKind.AppleMusic, null, apple));
        if (TryFind(CloudyInstall.FindExecutable) is { } cloudy)
            players.Add(new(MusicPlayerKind.Cloudy, cloudy, null));
        return players;
    }

    // The full name the tooltip and screen reader use, in the current language.
    public static string FullName(MusicPlayerKind kind) => kind switch
    {
        MusicPlayerKind.Netease => Loc.T("网易云音乐", "NetEase Cloud Music"),
        MusicPlayerKind.QqMusic => Loc.T("QQ 音乐", "QQ Music"),
        MusicPlayerKind.Kugou => Loc.T("酷狗音乐", "KuGou Music"),
        MusicPlayerKind.SodaMusic => Loc.T("汽水音乐", "Soda Music"),
        MusicPlayerKind.Bodian => Loc.T("波点音乐", "Bodian Music"),
        MusicPlayerKind.AppleMusic => "Apple Music",
        MusicPlayerKind.Cloudy => "Cloudy",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    // One player's installation being unreadable must not hide the others.
    private static string? TryFind(Func<string?> find)
    {
        try { return find(); }
        catch { return null; }
    }

    // The player's own icon, built into the application. Read once and kept frozen, so the page can hand it to every rebuild.
    public static ImageSource? Art(MusicPlayerKind kind)
    {
        int index = (int)kind;
        lock (ArtGate)
        {
            if (ArtLoaded[index]) return ArtCache[index];
            ArtLoaded[index] = true;
            string name = kind.ToString().ToLowerInvariant();
            try
            {
                using var stream = typeof(MusicLauncher).Assembly.GetManifestResourceStream("BrimDeck.MusicPlayers." + name + ".png");
                if (stream is null) return null;
                return ArtCache[index] = Decode(stream, 128);
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or InvalidOperationException or ArgumentException)
            {
                return null;
            }
        }
    }

    private static readonly object ArtGate = new();
    private static readonly ImageSource?[] ArtCache = new ImageSource?[PlayerCount];
    private const int ArtPixels = 88;
    private static readonly bool[] ArtLoaded = new bool[PlayerCount];

    public static Task<MusicLaunchResult> LaunchAsync(MusicPlayerTarget player) => Task.Run(() =>
    {
        try
        {
            if (player.AppUserModelId is { Length: > 0 } aumid)
            {
                // An application with an entry id starts through the shell's Apps folder; a packaged one can only start there.
                var shell = new ProcessStartInfo(@"shell:AppsFolder\" + aumid) { UseShellExecute = true };
                using var started = Process.Start(shell);
                return new(true, null);
            }
            if (player.Executable is not { Length: > 0 } path || !File.Exists(path))
                return new(false, Loc.T("找不到播放器程序。", "The player's program could not be found."));
            var info = new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path) };
            using var process = Process.Start(info);
            return process is null ? new MusicLaunchResult(false, Loc.T("系统没有启动该程序。", "Windows did not start the program.")) : new(true, null);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException or IOException
            or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new MusicLaunchResult(false, ex.Message);
        }
    });
}
