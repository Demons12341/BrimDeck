using System.Collections.Concurrent;
using System.IO.Enumeration;
using System.Text;
using System.Text.Json;

namespace BrimDeck.Core;

// What a lyric folder is doing: Ready (read; its songs counted), Waiting (in line to be read again), Looking (listing its files),
// Reading (reading the lyric files that are new or changed), Missing (not there: a drive taken out; read again when it is
// back), Denied (cannot be listed).
public enum LocalFolderState { Ready, Waiting, Looking, Reading, Missing, Denied }

// A lyric folder as the settings page shows it. Looked: the files listed so far while Looking; Done and Total: the lyric files
// read so far while Reading. Watched: Windows tells of its changes (false: a location that does not, checked at start only).
public sealed record LocalLyricFolder(string Path, LocalFolderState State, int Songs, long Looked, int Done, int Total, bool Watched);

// A file the library read lyrics from. Size and Written (UTC ticks) tell whether it changed since; Seq orders the files by when
// they were found (or last changed), the newest highest.
public sealed record LocalLyricEntry(string Path, string Title, string Artist, string Album, double Seconds, LocalLyricKind Kind, long Size, long Written, long Seq)
{
    // The song the file is for: its title and artist as lyrics are matched (LyricsService.MatchText), so "周杰伦 / 晴天" and
    // "周杰倫 / 晴天 " are one song. Files of one song are offered as choices of the same row.
    public string Key { get; } = LocalLyricsLibrary.SongKey(Title, Artist);
    // The title without notes at its end ("(Live)"), which a track is first looked up by.
    internal string TitleKey { get; } = LyricsService.MatchText(LyricsService.BareTitle(Title));
}

// A song and its lyric files: the one used (the one chosen, or else the newest) and all of them, the newest first. Off: the
// song does not use local lyrics.
public sealed record LocalLyricSong(string Key, LocalLyricEntry Use, IReadOnlyList<LocalLyricEntry> Files, bool Chosen, bool Off);

// What adding a folder came to, when it was not simply added: Parent is the listed folder it is already in (or the same one),
// Merged the listed folders it holds, which it takes the place of.
public sealed record LocalFolderNote(string Folder, string Parent, IReadOnlyList<string> Merged);

// The lyric files in the folders the user added (Settings › Music › Local lyrics). The lyrics are not copied: the library keeps
// where each file is, the song it is for and when it changed, in one file in the data folder, and reads a file only when its
// song plays. Windows reports changes in the folders (FileSystemWatcher), and each start lists the folders again in the
// background, so files added or changed while BrimDeck was closed are taken too. All reading happens on one worker thread
// below normal priority.
public sealed class LocalLyricsLibrary : IDisposable
{
    public const string FileName = "local-lyrics.json";
    private const int Version = 1;
    // Changes Windows reports are taken together once the folder has been quiet this long, so a file written in parts or a
    // folder copied in is read once.
    private static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(700);
    // How often folders that are not there are looked for again (a drive plugged back in).
    private static readonly TimeSpan MissingCheck = TimeSpan.FromSeconds(30);
    // How often the page hears of progress while a folder is read.
    private static readonly TimeSpan ProgressEvery = TimeSpan.FromMilliseconds(150);

    private sealed class Folder(string path)
    {
        public string Path { get; } = path;
        public LocalFolderState State = LocalFolderState.Ready;
        public long Looked;
        public int Done, Total;
        public bool Watched = true;
        public FileSystemWatcher? Watcher;
        // Bumped when the folder is removed or read again, so a reading under way for it stops.
        public int Generation;
    }

    private readonly string _file;
    private readonly Func<string, LocalLyricInfo?> _describe;
    private readonly bool _watch;
    private readonly object _gate = new();
    private readonly List<Folder> _folders = [];
    private readonly Dictionary<string, LocalLyricEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    // Files read that hold no lyrics (music files without any, damaged files): kept with their size and time, so they are not
    // read again at every start.
    private readonly Dictionary<string, (long Size, long Written)> _none = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _chosen = new(StringComparer.Ordinal);
    private readonly HashSet<string> _off = new(StringComparer.Ordinal);
    private long _seq;
    private bool _loaded, _dirty;
    // The songs and the title index, made again after the files change.
    private IReadOnlyList<LocalLyricSong>? _songs;
    private Dictionary<string, LocalLyricSong>? _byKey;
    private Dictionary<string, List<LocalLyricEntry>>? _byTitle;
    private long _version;

    private readonly BlockingCollection<Action> _jobs = new();
    private readonly Thread _worker;
    private readonly CancellationTokenSource _stop = new();
    private readonly HashSet<string> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly Timer _quiet, _missing, _save;
    private DateTime _lastProgress;

    // Raised on the worker thread whenever what the page shows changes (folders, their progress, songs).
    public event Action? Changed;

    // file: where the index is kept. describe: reads a file (LocalLyricFiles.Describe; tests pass their own). watch: whether
    // folders are watched and looked for again when missing (tests read them only when asked).
    public LocalLyricsLibrary(string file, Func<string, LocalLyricInfo?>? describe = null, bool watch = true)
    {
        _file = file;
        _describe = describe ?? LocalLyricFiles.Describe;
        _watch = watch;
        _quiet = new Timer(_ => Enqueue(ApplyPending));
        _missing = new Timer(_ => Enqueue(LookForMissing));
        _save = new Timer(_ => Enqueue(SaveNow));
        _worker = new Thread(Work) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Local lyrics" };
        _worker.Start();
    }

    // Loads the index, watches the folders and, after checkDelay, lists them again for changes made while BrimDeck was closed.
    public void Start(TimeSpan checkDelay)
    {
        Enqueue(Load);
        Enqueue(() =>
        {
            Folder[] folders;
            lock (_gate) folders = [.. _folders];
            foreach (var folder in folders) Watch(folder);
        });
        if (checkDelay <= TimeSpan.Zero) Enqueue(CheckAll);
        else _ = Task.Delay(checkDelay, _stop.Token).ContinueWith(_ => Enqueue(CheckAll), TaskContinuationOptions.OnlyOnRanToCompletion);
        if (_watch) _missing.Change(MissingCheck, MissingCheck);
    }

    // Runs the queued work so far and waits for it (tests).
    public void WaitIdle()
    {
        using var done = new ManualResetEventSlim();
        Enqueue(done.Set);
        done.Wait(TimeSpan.FromMinutes(1));
    }

    public long ChangeVersion { get { lock (_gate) return _version; } }
    public bool Loaded { get { lock (_gate) return _loaded; } }

    public IReadOnlyList<LocalLyricFolder> Folders
    {
        get
        {
            lock (_gate)
            {
                // A song counts in every folder that holds one of its files.
                var songs = Songs;
                return [.. _folders.Select(folder => new LocalLyricFolder(folder.Path, folder.State,
                    songs.Count(song => song.Files.Any(file => Inside(file.Path, folder.Path))), folder.Looked, folder.Done, folder.Total, folder.Watched))];
            }
        }
    }
    public bool Busy { get { lock (_gate) return _folders.Any(folder => folder.State is LocalFolderState.Waiting or LocalFolderState.Looking or LocalFolderState.Reading); } }

    // Every song, the newest first (the newest of its files).
    public IReadOnlyList<LocalLyricSong> Songs
    {
        get
        {
            lock (_gate)
            {
                Index();
                return _songs!;
            }
        }
    }

    // The lyric file to use for a track: the song whose title and artist fit it best, the way lyrics found online are matched
    // (LyricsService.FitOf: the same title, or the same once a note such as "(Live)" is left out; the track's artists; the
    // length within 2 seconds when both are known). A file that names no artist is taken only for its exact title and a length
    // within 2 seconds, or for a track that reports no artist. Of the song's files that fit, the one chosen for it, or else the
    // newest. Null when none fits, the song does not use local lyrics, or its folder is not there.
    public LocalLyricEntry? Find(MediaTrack track)
    {
        if (string.IsNullOrWhiteSpace(track.Title)) return null;
        lock (_gate)
        {
            if (_folders.Count == 0) return null;
            Index();
            if (!_byTitle!.TryGetValue(LyricsService.MatchText(LyricsService.BareTitle(track.Title)), out var candidates)) return null;
            double length = track.Duration.TotalSeconds;
            bool noArtist = string.IsNullOrWhiteSpace(track.Artist);
            var fitting = new List<(LocalLyricEntry Entry, LyricsService.Fit Fit)>();
            foreach (var entry in candidates)
            {
                if (_byKey![entry.Key].Off || !Available(entry.Path)) continue;
                double gap = length > 0 && entry.Seconds > 0 ? Math.Abs(entry.Seconds - length) : 0;
                LyricsService.Fit? fit = entry.Artist.Length > 0 ? LyricsService.FitOf(track, entry.Title, entry.Artist, entry.Seconds > 0 ? entry.Seconds : length)
                    : noArtist ? LyricsService.FitOf(track, entry.Title, "", entry.Seconds > 0 ? entry.Seconds : length)
                    : entry.Seconds > 0 && length > 0 && gap <= 2 && LyricsService.MatchText(entry.Title) == LyricsService.MatchText(track.Title) ? new(0, 1, gap)
                    : null;
                if (fit is { } found) fitting.Add((entry, found));
            }
            if (fitting.Count == 0) return null;
            var best = fitting.MinBy(row => (row.Fit.Title, row.Fit.Artists, row.Fit.Gap)).Entry;
            var files = fitting.Where(row => row.Entry.Key == best.Key).Select(row => row.Entry).ToList();
            return _chosen.TryGetValue(best.Key, out var chosen) && files.FirstOrDefault(file => file.Path.Equals(chosen, StringComparison.OrdinalIgnoreCase)) is { } picked
                ? picked : files.MaxBy(file => file.Seq);
        }
    }

    // Adds folders (the user's choice of several at once). A folder already listed, or inside one, is not added again; a folder
    // that holds listed ones takes their place. Each added folder is read at once.
    public IReadOnlyList<LocalFolderNote> Add(IEnumerable<string> paths)
    {
        var notes = new List<LocalFolderNote>();
        var added = new List<Folder>();
        lock (_gate)
        {
            foreach (string raw in paths)
            {
                string path = Normalize(raw);
                if (path.Length == 0) continue;
                if (_folders.FirstOrDefault(folder => Same(folder.Path, path) || Inside(path, folder.Path)) is { } parent)
                { notes.Add(new(path, parent.Path, [])); continue; }
                var held = _folders.Where(folder => Inside(folder.Path, path)).ToList();
                foreach (var child in held) { StopWatching(child); child.Generation++; _folders.Remove(child); }
                if (held.Count > 0) notes.Add(new(path, "", [.. held.Select(folder => folder.Path)]));
                var folderAdded = new Folder(path) { State = LocalFolderState.Waiting };
                _folders.Add(folderAdded); added.Add(folderAdded);
            }
            if (added.Count > 0) Touch(contents: false);
        }
        foreach (var folder in added) { int generation = folder.Generation; Enqueue(() => { Read(folder, generation, quiet: false); Watch(folder); }); }
        if (added.Count > 0) { Raise(); ScheduleSave(); }
        return notes;
    }

    // Removes a folder: its lyric files are no longer used.
    public void Remove(string path)
    {
        lock (_gate)
        {
            if (_folders.FirstOrDefault(folder => Same(folder.Path, path)) is not { } folder) return;
            folder.Generation++;
            StopWatching(folder);
            _folders.Remove(folder);
            foreach (string file in _entries.Keys.Where(file => Inside(file, folder.Path)).ToArray()) _entries.Remove(file);
            foreach (string file in _none.Keys.Where(file => Inside(file, folder.Path)).ToArray()) _none.Remove(file);
            Touch(contents: true);
        }
        Raise(); ScheduleSave();
    }

    // Reads every folder again, one after another (Settings' "Read again"): each waits its turn, then is listed and its new or
    // changed files read. A folder that is not there stays as it is.
    public void ReadAgain()
    {
        var queued = new List<(Folder Folder, int Generation)>();
        lock (_gate)
        {
            foreach (var folder in _folders.Where(folder => folder.State is LocalFolderState.Ready or LocalFolderState.Missing or LocalFolderState.Denied))
            {
                folder.Generation++;
                Move(folder, LocalFolderState.Waiting); folder.Done = folder.Total = 0; folder.Looked = 0;
                queued.Add((folder, folder.Generation));
            }
        }
        if (queued.Count == 0) return;
        Raise();
        foreach (var (folder, generation) in queued) Enqueue(() => { Read(folder, generation, quiet: false); Watch(folder); });
    }

    // The file used for a song (Settings' "⋯" menu); it stays chosen until another is.
    public void Choose(string key, string path)
    {
        lock (_gate) { _chosen[key] = path; Touch(contents: true); }
        Raise(); ScheduleSave();
    }

    // Whether a song uses local lyrics; one that does not takes lyrics from the internet as before.
    public void SetOff(string key, bool off)
    {
        lock (_gate) { if (off) _off.Add(key); else _off.Remove(key); Touch(contents: true); }
        Raise(); ScheduleSave();
    }

    internal static string SongKey(string title, string artist) => LyricsService.MatchText(title) + "\n" + LyricsService.MatchText(artist);

    // ---- The worker ----

    private void Enqueue(Action job)
    {
        if (_stop.IsCancellationRequested) return;
        try { _jobs.Add(job); } catch (InvalidOperationException) { }
    }

    private void Work()
    {
        try
        {
            foreach (var job in _jobs.GetConsumingEnumerable(_stop.Token))
            {
                try { job(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { }
            }
        }
        catch (OperationCanceledException) { }
    }

    private void CheckAll()
    {
        List<(Folder Folder, int Generation)> folders;
        lock (_gate) folders = [.. _folders.Select(folder => (folder, folder.Generation))];
        foreach (var (folder, generation) in folders) Read(folder, generation, quiet: true);
    }

    // Lists a folder and reads the files that are new or changed since they were last read; files gone are dropped. quiet: a
    // check at start or after Windows lost track of changes, which the page shows no progress for.
    private void Read(Folder folder, int generation, bool quiet) => ReadTree(folder, folder.Path, generation, quiet);

    private void ReadTree(Folder folder, string root, int generation, bool quiet)
    {
        bool Current() { lock (_gate) return folder.Generation == generation && _folders.Contains(folder); }
        if (!Current() || _stop.IsCancellationRequested) return;
        if (!Directory.Exists(root))
        {
            if (Same(root, folder.Path)) SetState(folder, LocalFolderState.Missing);
            return;
        }
        if (!quiet) { lock (_gate) { Move(folder, LocalFolderState.Looking); folder.Looked = 0; } Raise(); }
        var found = new Dictionary<string, (long Size, long Written)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            long looked = 0;
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true, IgnoreInaccessible = true, ReturnSpecialDirectories = false,
                // The recycle bin and System Volume Information are hidden system folders; links are not followed, so a folder
                // linked into itself is not listed forever.
                AttributesToSkip = FileAttributes.System | FileAttributes.ReparsePoint,
            };
            var files = new FileSystemEnumerable<(string Path, long Size, long Written)>(root,
                (ref FileSystemEntry entry) => (entry.ToFullPath(), entry.Length, entry.LastWriteTimeUtc.UtcTicks), options)
            {
                ShouldIncludePredicate = (ref FileSystemEntry entry) =>
                {
                    if (entry.IsDirectory) return false;
                    looked++;
                    return Candidate(entry.FileName);
                },
            };
            foreach (var file in files)
            {
                found[file.Path] = (file.Size, file.Written);
                if (!quiet && DateTime.UtcNow - _lastProgress > ProgressEvery)
                {
                    if (!Current()) return;
                    lock (_gate) folder.Looked = looked;
                    Raise(progress: true);
                }
            }
            lock (_gate) folder.Looked = looked;
        }
        catch (UnauthorizedAccessException) { if (Same(root, folder.Path)) SetState(folder, LocalFolderState.Denied); return; }
        catch (DirectoryNotFoundException) { if (Same(root, folder.Path)) SetState(folder, LocalFolderState.Missing); return; }
        catch (IOException) { if (Same(root, folder.Path)) SetState(folder, Directory.Exists(root) ? LocalFolderState.Denied : LocalFolderState.Missing); return; }
        if (!Current()) return;
        // What changed: files not read before or changed since, and files read before that are gone.
        List<string> read;
        lock (_gate)
        {
            read = [.. found.Where(file => !Known(file.Key, file.Value)).Select(file => file.Key)];
            bool gone = false;
            foreach (string path in _entries.Keys.Where(path => Inside(path, root) && !found.ContainsKey(path)).ToArray()) { _entries.Remove(path); gone = true; }
            foreach (string path in _none.Keys.Where(path => Inside(path, root) && !found.ContainsKey(path)).ToArray()) { _none.Remove(path); _dirty = true; }
            if (gone) Touch(contents: true);
            if (!quiet) { Move(folder, LocalFolderState.Reading); folder.Done = 0; folder.Total = read.Count; }
        }
        if (!quiet) Raise();
        for (int i = 0; i < read.Count; i++)
        {
            if (!Current() || _stop.IsCancellationRequested) return;
            ReadFile(read[i], found[read[i]]);
            if (!quiet)
            {
                lock (_gate) folder.Done = i + 1;
                if (DateTime.UtcNow - _lastProgress > ProgressEvery) Raise(progress: true);
            }
            else if (DateTime.UtcNow - _lastProgress > TimeSpan.FromSeconds(1)) Raise(progress: true);
        }
        if (Same(root, folder.Path)) SetState(folder, LocalFolderState.Ready);
        else Raise();
        ScheduleSave();
    }

    private bool Known(string path, (long Size, long Written) file) =>
        _entries.TryGetValue(path, out var entry) ? entry.Size == file.Size && entry.Written == file.Written
        : _none.TryGetValue(path, out var none) && none == file;

    // Reads one file into the index. A file that cannot be read now (in use, being written) is left as it was and read again
    // at the next change Windows reports or the next start.
    private void ReadFile(string path, (long Size, long Written) file)
    {
        LocalLyricInfo? info;
        try { info = file.Size > LocalLyricFiles.MaxBytes && !LocalLyricFiles.IsMusicFile(path) ? null : _describe(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
        // A file a reader cannot make sense of is kept as holding no lyrics, so it is not read again at every start.
        catch (Exception) { info = null; }
        lock (_gate)
        {
            // Its folder was taken off the list while it was read.
            if (!_folders.Any(folder => Inside(path, folder.Path))) return;
            if (info is null)
            {
                _none[path] = file; _dirty = true;
                if (_entries.Remove(path)) Touch(contents: true);
                return;
            }
            _none.Remove(path);
            _entries[path] = new(path, info.Title.Trim(), info.Artist.Trim(), info.Album.Trim(), info.Seconds, info.Kind, file.Size, file.Written, ++_seq);
            Touch(contents: true);
        }
    }

    private void SetState(Folder folder, LocalFolderState state)
    {
        lock (_gate) { Move(folder, state); folder.Done = folder.Total = 0; }
        Raise();
    }

    // A folder going missing or denied, or coming back, changes which files Find may give (Available) though no file changed:
    // the version moves so that a song looked up before is looked up again. Under _gate.
    private void Move(Folder folder, LocalFolderState state)
    {
        static bool Usable(LocalFolderState s) => s is not (LocalFolderState.Missing or LocalFolderState.Denied);
        if (Usable(folder.State) != Usable(state)) _version++;
        folder.State = state;
    }

    // ---- Watching ----

    private void Watch(Folder folder)
    {
        if (!_watch) return;
        lock (_gate) { if (!_folders.Contains(folder) || folder.Watcher is not null || folder.State == LocalFolderState.Missing) return; }
        FileSystemWatcher? watcher = null;
        try
        {
            watcher = new FileSystemWatcher(folder.Path)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                // 16 KB holds a few hundred changes between two reads; more are taken as lost (Error) and the folder is listed again.
                InternalBufferSize = 16 * 1024,
            };
            // A folder created, removed or renamed is reported for itself only, and its name may hold a dot ("Mr. Children"):
            // these are taken whatever the name; ApplyPending skips files that hold no lyrics.
            watcher.Created += (_, e) => Changed1(e.FullPath);
            watcher.Changed += (_, e) => { if (Candidate(Path.GetFileName(e.FullPath.AsSpan()))) Changed1(e.FullPath); };
            watcher.Deleted += (_, e) => Changed1(e.FullPath);
            watcher.Renamed += (_, e) => { Changed1(e.OldFullPath); Changed1(e.FullPath); };
            watcher.Error += (_, _) => Enqueue(() => Lost(folder));
            watcher.EnableRaisingEvents = true;
            lock (_gate)
            {
                if (!_folders.Contains(folder)) { watcher.Dispose(); return; }
                folder.Watcher = watcher; folder.Watched = true;
            }
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            watcher?.Dispose();
            // A location that cannot be watched (some network shares) is read at each start only.
            bool there = Directory.Exists(folder.Path);
            lock (_gate) folder.Watched = !there;
            if (!there) SetState(folder, LocalFolderState.Missing); else Raise();
        }
    }

    private void Changed1(string path)
    {
        lock (_gate) _pending.Add(path);
        try { _quiet.Change(Quiet, Timeout.InfiniteTimeSpan); }
        catch (ObjectDisposedException) { }
    }

    // Windows lost track of a folder's changes (too many at once), or the folder went away (a drive taken out).
    private void Lost(Folder folder)
    {
        int generation;
        lock (_gate) { if (!_folders.Contains(folder)) return; StopWatching(folder); generation = folder.Generation; }
        if (!Directory.Exists(folder.Path)) { SetState(folder, LocalFolderState.Missing); return; }
        Read(folder, generation, quiet: true);
        Watch(folder);
    }

    private void ApplyPending()
    {
        string[] paths;
        lock (_gate) { paths = [.. _pending]; _pending.Clear(); }
        var gone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in paths)
        {
            Folder? folder;
            lock (_gate) folder = _folders.FirstOrDefault(f => f.State is not (LocalFolderState.Missing or LocalFolderState.Denied) && (Inside(path, f.Path) || Same(path, f.Path)));
            if (folder is null) continue;
            int generation;
            lock (_gate) generation = folder.Generation;
            if (Directory.Exists(path)) { ReadTree(folder, path, generation, quiet: true); continue; }
            FileInfo info = new(path);
            if (info.Exists)
            {
                if (!Candidate(info.Name)) continue;
                var file = (info.Length, info.LastWriteTimeUtc.Ticks);
                bool known;
                lock (_gate) known = Known(path, file);
                if (!known) ReadFile(path, file);
                continue;
            }
            gone.Add(Path.TrimEndingDirectorySeparator(path));
        }
        // Gone: files, or folders with everything in them. Taken together: deleting a folder of covers or caches reports every
        // file, and the index is gone through once for all of them, each file by the folders above it.
        if (gone.Count > 0)
            lock (_gate)
            {
                bool Went(string file)
                {
                    if (gone.Contains(file)) return true;
                    for (string? folder = Path.GetDirectoryName(file); !string.IsNullOrEmpty(folder); folder = Path.GetDirectoryName(folder))
                        if (gone.Contains(folder)) return true;
                    return false;
                }
                bool removed = false;
                foreach (string file in _entries.Keys.Where(Went).ToArray()) removed |= _entries.Remove(file);
                foreach (string file in _none.Keys.Where(Went).ToArray()) { _none.Remove(file); _dirty = true; }
                if (removed) Touch(contents: true);
            }
        Raise(); ScheduleSave();
    }

    private void LookForMissing()
    {
        List<(Folder Folder, int Generation)> back;
        lock (_gate) back = [.. _folders.Where(folder => folder.State == LocalFolderState.Missing && Directory.Exists(folder.Path)).Select(folder => (folder, folder.Generation))];
        foreach (var (folder, generation) in back)
        {
            Read(folder, generation, quiet: true);
            Watch(folder);
        }
    }

    private static void StopWatching(Folder folder)
    {
        folder.Watcher?.Dispose();
        folder.Watcher = null;
    }

    // ---- The index ----

    private void Touch(bool contents)
    {
        _dirty = true;
        if (contents) { _songs = null; _byKey = null; _byTitle = null; _version++; }
    }

    private void Index()
    {
        if (_songs is not null) return;
        var byKey = new Dictionary<string, LocalLyricSong>(StringComparer.Ordinal);
        var byTitle = new Dictionary<string, List<LocalLyricEntry>>(StringComparer.Ordinal);
        foreach (var group in _entries.Values.GroupBy(entry => entry.Key))
        {
            var files = group.OrderByDescending(entry => entry.Seq).ToArray();
            bool chosen = _chosen.TryGetValue(group.Key, out var path) && files.Any(file => file.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
            var use = chosen ? files.First(file => file.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) : files[0];
            byKey[group.Key] = new(group.Key, use, files, chosen, _off.Contains(group.Key));
            foreach (var file in files)
            {
                if (!byTitle.TryGetValue(file.TitleKey, out var list)) byTitle[file.TitleKey] = list = [];
                list.Add(file);
            }
        }
        _byKey = byKey; _byTitle = byTitle;
        _songs = [.. byKey.Values.OrderByDescending(song => song.Files[0].Seq)];
    }

    private bool Available(string path) => _folders.Any(folder => Inside(path, folder.Path) && folder.State is not (LocalFolderState.Missing or LocalFolderState.Denied));

    private void Raise(bool progress = false)
    {
        _lastProgress = DateTime.UtcNow;
        Changed?.Invoke();
    }

    // ---- Keeping the index ----

    private void ScheduleSave() => _save.Change(TimeSpan.FromSeconds(2), Timeout.InfiniteTimeSpan);

    private void Load()
    {
        try
        {
            if (!File.Exists(_file)) return;
            using var document = JsonDocument.Parse(File.ReadAllBytes(_file));
            var root = document.RootElement;
            if (root.TryGetProperty("v", out var v) && v.GetInt32() > Version) return;
            lock (_gate)
            {
                foreach (var folder in Array(root, "folders"))
                    if (folder.GetString() is { Length: > 0 } path && !_folders.Any(f => Same(f.Path, path))) _folders.Add(new(path));
                _seq = root.TryGetProperty("seq", out var seq) ? seq.GetInt64() : 0;
                foreach (var row in Array(root, "files"))
                {
                    if (row.GetArrayLength() < 9) continue;
                    var kind = (LocalLyricKind)row[5].GetInt32();
                    if (!Enum.IsDefined(kind)) kind = LocalLyricKind.Line;
                    var entry = new LocalLyricEntry(row[0].GetString() ?? "", row[1].GetString() ?? "", row[2].GetString() ?? "", row[3].GetString() ?? "",
                        row[4].GetDouble(), kind, row[6].GetInt64(), row[7].GetInt64(), row[8].GetInt64());
                    if (entry.Path.Length > 0) _entries[entry.Path] = entry;
                }
                foreach (var row in Array(root, "none"))
                    if (row.GetArrayLength() >= 3 && row[0].GetString() is { Length: > 0 } path) _none[path] = (row[1].GetInt64(), row[2].GetInt64());
                if (root.TryGetProperty("chosen", out var chosen) && chosen.ValueKind == JsonValueKind.Object)
                    foreach (var pair in chosen.EnumerateObject()) if (pair.Value.GetString() is { Length: > 0 } path) _chosen[pair.Name] = path;
                foreach (var key in Array(root, "off")) if (key.GetString() is { Length: > 0 } text) _off.Add(text);
                _loaded = true;
                Touch(contents: true);
                _dirty = false;
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException or FormatException) { }
        finally
        {
            lock (_gate) _loaded = true;
            Raise();
        }
        static IEnumerable<JsonElement> Array(JsonElement root, string name) =>
            root.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray() : [];
    }

    private void SaveNow()
    {
        byte[] bytes;
        lock (_gate)
        {
            if (!_dirty || !_loaded) return;
            // A choice for a song with no file left, or of a file that is gone, is dropped with the song.
            foreach (string key in _chosen.Keys.Where(key => !_entries.ContainsKey(_chosen[key])).ToArray()) _chosen.Remove(key);
            using var stream = new MemoryStream();
            using (var json = new Utf8JsonWriter(stream))
            {
                json.WriteStartObject();
                json.WriteNumber("v", Version);
                json.WriteStartArray("folders");
                foreach (var folder in _folders) json.WriteStringValue(folder.Path);
                json.WriteEndArray();
                json.WriteNumber("seq", _seq);
                json.WriteStartArray("files");
                foreach (var entry in _entries.Values.OrderBy(entry => entry.Seq))
                {
                    json.WriteStartArray();
                    json.WriteStringValue(entry.Path); json.WriteStringValue(entry.Title); json.WriteStringValue(entry.Artist); json.WriteStringValue(entry.Album);
                    json.WriteNumberValue(entry.Seconds); json.WriteNumberValue((int)entry.Kind); json.WriteNumberValue(entry.Size); json.WriteNumberValue(entry.Written); json.WriteNumberValue(entry.Seq);
                    json.WriteEndArray();
                }
                json.WriteEndArray();
                json.WriteStartArray("none");
                foreach (var (path, file) in _none)
                {
                    json.WriteStartArray(); json.WriteStringValue(path); json.WriteNumberValue(file.Size); json.WriteNumberValue(file.Written); json.WriteEndArray();
                }
                json.WriteEndArray();
                json.WriteStartObject("chosen");
                foreach (var (key, path) in _chosen) json.WriteString(key, path);
                json.WriteEndObject();
                json.WriteStartArray("off");
                foreach (string key in _off) json.WriteStringValue(key);
                json.WriteEndArray();
                json.WriteEndObject();
            }
            bytes = stream.ToArray();
            _dirty = false;
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            string temp = _file + ".tmp";
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, _file, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { lock (_gate) _dirty = true; }
    }

    // ---- Paths ----

    private static readonly string[] Extensions = [".lrc", ".krc", ".qrc", ".ttml", ".mp3", ".flac", ".m4a"];
    private static bool Candidate(ReadOnlySpan<char> name)
    {
        var extension = Path.GetExtension(name);
        foreach (string known in Extensions)
            if (extension.Equals(known, StringComparison.OrdinalIgnoreCase)) return LocalLyricFiles.IsCandidate(name.ToString());
        return false;
    }

    // A full path without a separator at its end, except a drive's root ("D:\").
    public static string Normalize(string path)
    {
        try
        {
            string full = Path.GetFullPath(path.Trim());
            string trimmed = Path.TrimEndingDirectorySeparator(full);
            return Path.GetPathRoot(full) is { } root && trimmed.Length < root.Length ? root : trimmed;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return ""; }
    }

    public static bool Same(string a, string b) => string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);

    // Whether path is inside folder (not the folder itself).
    public static bool Inside(string path, string folder)
    {
        string prefix = Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar;
        return path.Length > prefix.Length && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose()
    {
        if (_stop.IsCancellationRequested) return;
        lock (_gate) foreach (var folder in _folders) StopWatching(folder);
        _quiet.Dispose(); _missing.Dispose(); _save.Dispose();
        _jobs.CompleteAdding();
        // What is being read stops; the index is kept as it stands.
        _stop.Cancel();
        _worker.Join(TimeSpan.FromSeconds(2));
        SaveNow();
        _stop.Dispose();
    }
}
