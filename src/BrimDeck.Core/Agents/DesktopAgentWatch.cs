using System.Buffers;
using System.Threading.Channels;
using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

// File notifications can be coalesced or delayed while the writer keeps a handle open.
// Follow the byte offsets, with an occasional metadata check even when no notification arrived.
public static class DesktopAgentWatch
{
    public static Task RunAsync(DesktopAgentLog tool, Action<AgentHookPlan> post, CancellationToken stop)
        => RunAsync(tool, folder => new DesktopAgentReader(folder), post, stop);

    // Doubao's or Doubao Work's frontend log (DoubaoLogTurns), what it tells going to post.
    public static Task RunDoubaoAsync(DesktopAgentLog tool, Action<DoubaoLogEvent> post, CancellationToken stop)
    {
        var turns = new DoubaoLogTurns(tool.Id);
        return RunAsync(tool, folder => new DesktopAgentReader(folder, (line, now) => { if (turns.Read(line, now) is { } e) post(e); }, () => turns.Busy),
            _ => { }, stop);
    }

    private static async Task RunAsync(DesktopAgentLog tool, Func<DesktopAgentLog, DesktopAgentReader> make, Action<AgentHookPlan> post, CancellationToken stop)
    {
        var reader = make(tool);
        var changes = Channel.CreateBounded<bool>(1);
        // A writer may already be opening the file as the watcher starts.
        changes.Writer.TryWrite(true);
        void Changed(object? sender, FileSystemEventArgs e) => changes.Writer.TryWrite(true);
        // Every 2 seconds while a turn runs (its end must not wait), every 15 while none does: the client may be closed for days.
        TimeSpan Every() => reader.Busy ? TimeSpan.FromSeconds(2) : TimeSpan.FromSeconds(15);
        var every = Every();
        using var fallback = new Timer(_ => changes.Writer.TryWrite(true), null, every, every);
        // The client may start again from a shortcut with another data folder: looked up every 15 seconds, and followed from there.
        long located = Environment.TickCount64;
        bool Moved()
        {
            if (tool.Locate is null || Environment.TickCount64 - located < 15000) return false;
            located = Environment.TickCount64;
            string now = tool.Locate();
            if (string.Equals(now, tool.DirectoryPath, StringComparison.OrdinalIgnoreCase)) return false;
            tool = tool with { DirectoryPath = now };
            reader = make(tool);
            return true;
        }
        while (!stop.IsCancellationRequested)
        {
            try
            {
                Moved();
                using var watcher = new FileSystemWatcher(tool.DirectoryPath, tool.Pattern)
                {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
                };
                watcher.Created += Changed;
                watcher.Changed += Changed;
                watcher.Renamed += Changed;
                watcher.Deleted += Changed;
                watcher.Error += (_, _) => changes.Writer.TryWrite(true);
                watcher.EnableRaisingEvents = true;
                while (!stop.IsCancellationRequested && !Moved())
                {
                    reader.Scan(post, stop);
                    if (Every() != every) { every = Every(); fallback.Change(every, every); }
                    await changes.Reader.ReadAsync(stop).ConfigureAwait(false);
                    await Task.Delay(150, stop).ConfigureAwait(false);
                    changes.Reader.TryRead(out _);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // The application may have removed its log directory during an update.
                await Task.Delay(TimeSpan.FromSeconds(15), stop).ConfigureAwait(false);
            }
        }
    }
}

internal sealed class DesktopAgentReader
{
    private readonly DesktopAgentLog tool;
    private readonly Func<ReadOnlyMemory<byte>, DateTimeOffset, AgentHookPlan?> _read;
    private readonly Func<bool> _busy;
    internal bool Busy => _busy();

    internal DesktopAgentReader(DesktopAgentLog tool)
    {
        var turns = new DesktopAgentTurns(tool);
        (this.tool, _read, _busy) = (tool, turns.Read, () => turns.Busy);
    }

    // A reader whose lines go to read, which gives no plans (Doubao's log, DoubaoLogTurns); busy: a turn is running.
    internal DesktopAgentReader(DesktopAgentLog tool, Action<ReadOnlyMemory<byte>, DateTimeOffset> read, Func<bool> busy)
        => (this.tool, _read, _busy) = (tool, (line, now) => { read(line, now); return null; }, busy);
    private Dictionary<string, Cursor> _files = new(StringComparer.OrdinalIgnoreCase);
    private bool _initialized;
    private sealed class Cursor(long created, long position)
    {
        public readonly long Created = created;
        public long Position = position;
        public bool Skip;
    }

    internal void Scan(Action<AgentHookPlan> post, CancellationToken stop)
    {
        var files = new Dictionary<string, Cursor>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in new DirectoryInfo(tool.DirectoryPath).EnumerateFiles(tool.Pattern).OrderBy(f => f.LastWriteTimeUtc))
        {
            stop.ThrowIfCancellationRequested();
            // On Windows the directory entry can retain the old length until the writer closes
            // the handle. Query the file itself, including when establishing the initial offset.
            file.Refresh();
            if (!file.Exists || (file.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            long created = file.CreationTimeUtc.Ticks;
            // Start at EOF on the first scan. A log created after that is read from the beginning.
            if (!_files.TryGetValue(file.Name, out var cursor) || cursor.Created != created)
            {
                // A rotated log can keep a matching name. Carry its offset across the rename.
                cursor = _files.FirstOrDefault(pair => pair.Value.Created == created && !File.Exists(Path.Combine(tool.DirectoryPath, pair.Key))).Value
                    ?? new Cursor(created, _initialized ? 0 : file.Length);
            }
            if (file.Length < cursor.Position) cursor = new Cursor(created, 0);
            files[file.Name] = cursor;
            if (file.Length == cursor.Position) continue;
            try { Read(file, cursor, post, stop); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        _files = files;
        _initialized = true;
    }

    // Consume complete UTF-8 lines only. A split line stays on disk for the next scan, and a line
    // larger than the buffer is skipped up to its newline without allocating for its contents.
    private void Read(FileInfo file, Cursor cursor, Action<AgentHookPlan> post, CancellationToken stop)
    {
        using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        stream.Position = cursor.Position;
        const int limit = 64 * 1024;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(limit);
        try
        {
            int held = 0;
            while (stream.Position < file.Length)
            {
                stop.ThrowIfCancellationRequested();
                int read = stream.Read(buffer, held, (int)Math.Min(limit - held, file.Length - stream.Position));
                if (read == 0) break;
                int size = held + read, start = 0;
                int end;
                while ((end = Array.IndexOf(buffer, (byte)'\n', start, size - start)) >= 0)
                {
                    if (!cursor.Skip && _read(buffer.AsMemory(start, end - start), DateTimeOffset.UtcNow) is { } plan) post(plan);
                    cursor.Skip = false;
                    start = end + 1;
                }
                held = size - start;
                if (held == limit) { cursor.Skip = true; held = 0; }
                else if (held > 0) Buffer.BlockCopy(buffer, start, buffer, 0, held);
                cursor.Position = stream.Position - held;
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buffer, clearArray: true); }
    }
}
