using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Channels;
using BrimDeck.Core;

namespace BrimDeck.Native;

// Bodian Music (bodian_pc.exe), which reports no system media session: what it plays is read from its log (BodianLog), and it is
// controlled through its own system hotkeys. With its "media keys" setting on (the default), it registers the play/pause, stop,
// next and previous keys as system hotkeys through the hotkey_manager plugin, which numbers them 1, 2, 3 and 4 in that order and
// acts on a WM_HOTKEY sent to its main window by that number alone, whether or not Windows let it register the key (measured
// 2026-12-17 on version 1.1.7: with the media keys held by another program, 1 toggled play, 2 stopped, 3 went to the next song, 4
// to the previous one, 5 to 8 did nothing). A number the plugin no longer holds does nothing, so turning the setting off and on in
// the player, which registers the keys again under the next four numbers, is followed by trying the next four (Command).
// An instance started with administrator rights (as by its installer) refuses the message (ERROR_ACCESS_DENIED); it is still read.
// The log is opened for each poll only, so the player can always replace it. The file followed is the one the player writes to,
// the highest numbered (BodianLog.LogFiles); when it goes on to the next, the rest of the one followed and the new one are read. A seek is not logged: with full control on
// (FullControl, the setting BodianFullControl), the player's progress bar (BodianProgress) puts the position right and takes the
// seeks of the panel; without it a seek in the player is not followed and the panel cannot seek.
internal sealed class BodianConnection : IMediaPlayerConnection
{
    private const string Executable = "bodian_pc.exe";
    private const string WindowClass = "BODIAN_FLUTTER_WIN32_WINDOW";
    // While a song plays a change reaches the panel within this time; otherwise within the longer one.
    private const int ActivePoll = 250, IdlePoll = 750, AbsentPoll = 3000;
    private const long TailBytes = 2 * 1024 * 1024, MaxReplayBytes = 32 * 1024 * 1024;
    // How long the player takes to write that it acted on a key: within 300 ms (measured); a number that gets no line by then is
    // not one it holds.
    private static readonly TimeSpan Reaction = TimeSpan.FromMilliseconds(1200);
    // How many groups of four numbers a key is tried in before it is given up on.
    private const int Groups = 4;
    private const int WmHotkey = 0x0312;

    private readonly string _folder;
    private readonly CancellationTokenSource _stop = new();
    private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    private readonly SemaphoreSlim _command = new(1, 1);
    private Task? _worker;
    private int? _pid;
    private long _offset = -1;
    // The log file followed, and its identity: _offset is a place in it.
    private string? _current;
    private (uint Volume, uint High, uint Low)? _file;
    private BodianLogState _state = new();
    private DesktopMediaSnapshot? _snapshot;
    // The number of the first of the four keys in the player that runs now.
    private int _first = 1;
    private BodianProgress? _progress;
    private volatile bool _fullControl;
    // Values of the progress bar, and the panel's seeks, not yet applied, in the order they came.
    private readonly ConcurrentQueue<(int Percent, TimeSpan? Seek, DateTimeOffset At)> _bar = new();

    public BodianConnection(string? folder = null) => _folder = folder ?? BodianLog.DefaultFolder();

    public event Action? Changed;
    public DesktopMediaSnapshot? Snapshot => Volatile.Read(ref _snapshot);
    public int? ProcessId => _pid;
    internal string Identity => $"bodian:{_pid}";
    public string? Error { get; private set; }
    public bool FullControl
    {
        get => _fullControl;
        set { if (_fullControl == value) return; _fullControl = value; _wake.Writer.TryWrite(true); }
    }

    public Task StartAsync() { _worker ??= Task.Run(RunAsync); return Task.CompletedTask; }

    private async Task RunAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            int delay = AbsentPoll;
            try
            {
                if (Find() is { } pid)
                {
                    if (pid != _pid) { _pid = pid; _first = 1; Error = null; _offset = -1; Follow(pid); }
                    else if ((_progress is null) == _fullControl) { Follow(pid); Apply(Volatile.Read(ref _state) with { Slider = null }); }
                    await ReadAsync(_stop.Token).ConfigureAwait(false);
                    if (!_bar.IsEmpty) Apply(Volatile.Read(ref _state));
                    delay = Volatile.Read(ref _state).Track?.Playing == true ? ActivePoll : IdlePoll;
                }
                else if (_pid is not null) { _pid = null; _offset = -1; _state = new(); Error = null; Follow(null); Publish(null); }
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { break; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _offset = -1; }
            catch { }
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            wait.CancelAfter(delay);
            try { await _wake.Reader.ReadAsync(wait.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!_stop.IsCancellationRequested) { }
            catch (OperationCanceledException) { break; }
        }
    }

    private void Follow(int? pid)
    {
        _progress?.Dispose(); _progress = null;
        _bar.Clear();
        if (pid is { } id && _fullControl && !_stop.IsCancellationRequested)
            _progress = new(id, (percent, at) => { _bar.Enqueue((percent, null, at)); _wake.Writer.TryWrite(true); });
    }

    // The player's process in this session; the cheap shared snapshot says first whether one runs at all.
    private int? Find()
    {
        if (!ProcessSnapshot.AnyRecent(Executable)) return null;
        var ids = ProcessSnapshot.Ids(Executable);
        // The one already followed, while it runs: asked four times a second, and a process's session is costly to ask for.
        if (_pid is { } followed && ids.Contains(followed)) return followed;
        foreach (int id in ids.Order())
        {
            try
            {
                using var process = Process.GetProcessById(id);
                if (!process.HasExited && process.SessionId == OwnSession) return id;
            }
            catch { }
        }
        return null;
    }
    private static readonly int OwnSession = Process.GetCurrentProcess().SessionId;

    private async Task ReadAsync(CancellationToken token)
    {
        IReadOnlyList<string> files;
        try { files = BodianLog.LogFiles(Directory.EnumerateFiles(_folder, "log_*.log")); }
        catch (DirectoryNotFoundException) { files = []; }
        if (files.Count == 0 || Open(files[^1]) is not { } stream) { _offset = -1; _current = null; Apply(new()); return; }
        await using var held = stream;
        string newest = files[^1];
        var identity = FileIdentity(stream);
        long length = stream.Length;
        if (newest == _current && identity == _file && _offset >= 0 && length >= _offset)
        {
            if (length == _offset) return;
            var (read, _, after) = await BodianLog.ReadLinesAsync(stream, _offset, length, false, _state, token).ConfigureAwait(false);
            _offset = after; Apply(read); return;
        }
        (BodianLogState State, long Next)? found = null;
        // The player went on to a new file: the rest of the one followed, then each file after it from its start.
        if (_current is { } current && _offset >= 0 && BodianLog.Number(newest) > BodianLog.Number(current) && Open(current) is { } left)
        {
            await using (left)
            {
                if (FileIdentity(left) == _file && left.Length >= _offset)
                {
                    var (state, _, next) = await BodianLog.ReadLinesAsync(left, _offset, left.Length, false, _state, token).ConfigureAwait(false);
                    foreach (var path in files.Where(path => BodianLog.Number(path) > BodianLog.Number(current) && path != newest))
                        if (Open(path) is { } between)
                            await using (between) (state, _, _) = await BodianLog.ReadLinesAsync(between, 0, between.Length, false, state, token).ConfigureAwait(false);
                    (state, _, next) = await BodianLog.ReadLinesAsync(stream, 0, length, false, state, token).ConfigureAwait(false);
                    found = (state, next);
                }
            }
        }
        if (found is null)
        {
            // The song the player is on may have been loaded long ago, before the file it writes to now was started.
            var streams = new List<Stream>();
            try
            {
                foreach (var path in files.Take(files.Count - 1)) if (Open(path) is { } older) streams.Add(older);
                streams.Add(stream);
                var (state, next) = await BodianLog.ReplayAsync(streams, new() { Toggles = _state.Toggles, Songs = _state.Songs }, TailBytes, MaxReplayBytes, token).ConfigureAwait(false);
                // The bar's last value puts the position read again from the log right, as it did before.
                if (_state.Slider is { } bar) state = state.ApplySlider(bar.Percent, bar.At);
                found = (state, next);
            }
            finally { foreach (var older in streams.Take(streams.Count - 1)) await older.DisposeAsync().ConfigureAwait(false); }
        }
        _current = newest; _file = identity; _offset = found.Value.Next; Apply(found.Value.State);
    }

    // A log file opened for reading, which the player can still write, rename or delete; null when it is gone.
    private static FileStream? Open(string path)
    {
        try { return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 16384, FileOptions.Asynchronous); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    private static (uint Volume, uint High, uint Low)? FileIdentity(FileStream stream) =>
        GetFileInformationByHandle(stream.SafeFileHandle, out var info) ? (info.VolumeSerialNumber, info.FileIndexHigh, info.FileIndexLow) : null;

    private void Apply(BodianLogState state)
    {
        while (_bar.TryDequeue(out var bar)) state = bar.Seek is { } seek ? state.Seek(seek, bar.At) : state.ApplySlider(bar.Percent, bar.At);
        Volatile.Write(ref _state, state);
        if (_pid is null || state.Track is not { } track) { Publish(null); return; }
        bool control = Error is null;
        Publish(new(track.Title, track.Artist, track.Album, track.Played, track.Duration > TimeSpan.Zero ? track.Duration : null,
            track.Playing ? MediaState.Playing : MediaState.Paused, control, control, control, control && _progress is not null && track.Duration > TimeSpan.Zero,
            SongId: track.SongId, CoverUrl: track.CoverUrl.Length > 0 ? BodianLog.JpegCover(track.CoverUrl) : null, PositionAt: track.At));
    }

    private void Publish(DesktopMediaSnapshot? snapshot)
    {
        if (Interlocked.Exchange(ref _snapshot, snapshot) != snapshot) Changed?.Invoke();
    }

    public async Task<DesktopCommandResult> CommandAsync(MediaCommand command, MediaState state)
    {
        int key = command switch { MediaCommand.PlayPause => 0, MediaCommand.Next => 2, MediaCommand.Previous => 3, _ => -1 };
        if (key < 0 || _pid is not { } pid || MainWindow(pid) is not { } window) return DesktopCommandResult.Unavailable;
        await _command.WaitAsync(_stop.Token).ConfigureAwait(false);
        try
        {
            for (int group = 0; group < Groups; group++)
            {
                int first = _first + 4 * group;
                var before = Volatile.Read(ref _state);
                if (!PostMessage(window, WmHotkey, first + key, 0))
                {
                    if (Marshal.GetLastWin32Error() == 5)
                    {
                        Error = Loc.T("波点音乐以管理员身份运行，BrimDeck 无法控制它。以普通方式重新打开波点音乐即可。",
                            "Bodian Music runs as administrator, so BrimDeck cannot control it. Open Bodian Music again the normal way.");
                        Apply(Volatile.Read(ref _state));
                    }
                    return group == 0 ? DesktopCommandResult.Unavailable : DesktopCommandResult.Uncertain;
                }
                if (await ReactedAsync(before, key == 0).ConfigureAwait(false)) { _first = first; return DesktopCommandResult.Sent; }
            }
            return DesktopCommandResult.Uncertain;
        }
        finally { _command.Release(); }
    }

    // Whether the player wrote that it acted on the key within Reaction: a play or pause line, or a song loaded.
    private async Task<bool> ReactedAsync(BodianLogState before, bool toggle)
    {
        var deadline = Environment.TickCount64 + (long)Reaction.TotalMilliseconds;
        while (Environment.TickCount64 < deadline)
        {
            await Task.Delay(100, _stop.Token).ConfigureAwait(false);
            _wake.Writer.TryWrite(true);
            var now = Volatile.Read(ref _state);
            if (toggle ? now.Toggles > before.Toggles : now.Songs > before.Songs) return true;
        }
        return false;
    }

    // The player's main window: its top-level window of the player's class with no owner (the desktop lyric is another window).
    private static nint? MainWindow(int pid)
    {
        nint found = 0;
        var name = new StringBuilder(64);
        EnumWindows((window, _) =>
        {
            if (GetWindowThreadProcessId(window, out int owner) == 0 || owner != pid || GetWindow(window, 4) != 0) return true;
            name.Clear();
            if (GetClassName(window, name, name.Capacity) > 0 && name.ToString() == WindowClass) { found = window; return false; }
            return true;
        }, 0);
        return found != 0 ? found : null;
    }

    // Bodian has no key for a position: with full control its progress bar is clicked where the position is (BodianProgress).
    public async Task<DesktopCommandResult> SeekAsync(TimeSpan position)
    {
        if (_progress is not { } progress || Volatile.Read(ref _state).Track is not { Duration.Ticks: > 0 } track) return DesktopCommandResult.Unavailable;
        if (!await progress.SeekAsync(position / track.Duration).ConfigureAwait(false)) return DesktopCommandResult.Unavailable;
        _bar.Enqueue((0, position, DateTimeOffset.UtcNow));
        _wake.Writer.TryWrite(true);
        return DesktopCommandResult.Sent;
    }

    public void Dispose() { _stop.Cancel(); _progress?.Dispose(); }

    private delegate bool EnumWindowsProc(nint window, nint parameter);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, nint parameter);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int processId);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder name, int capacity);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool PostMessage(nint window, int message, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime, LastAccessTime, LastWriteTime;
        public uint VolumeSerialNumber, SizeHigh, SizeLow, Links, FileIndexHigh, FileIndexLow;
    }
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle handle, out FileInformation information);
}
