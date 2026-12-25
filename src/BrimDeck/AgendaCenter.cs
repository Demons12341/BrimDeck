using System.IO;
using System.Windows;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;
using BrimDeck.Core.Notices;

namespace BrimDeck;

// The planner's data for the whole application: every panel draws from this one AgendaBook and changes it here. It reads the
// planner's folder (AgendaFolder: "agenda" next to settings.json, one iCalendar file an item) in the background at the start,
// moving an earlier version's agenda.json into it, saves a second after the last change (only the items that changed,
// AgendaLedger), and writes what is left at exit. A folder that cannot be read for now (in use, no permission) is read again
// every half minute, and nothing is written until it has been: what is changed meanwhile joins what it holds.
//
// The folder may be changed by others: a sync tool keeping it in step with a calendar server. A FileSystemWatcher tells of
// changes; a second after the last one the folder is looked through (only files whose time or size changed are read) and the
// changes join the book, unless the same item was changed here and not written yet. Reading and writing run one after
// another off the UI thread (_work). Runs on the UI thread.
//
// It also gives the events' reminders (AgendaReminders) once the file was read, as notices of BrimDeck's own (Notices). Each check
// gives the reminders since the last one: one due within NoticeClock.MissedLimit shows as it arrives; one missed longer (BrimDeck
// was not running, the PC slept) is listed unread while its time has not ended, and dropped after. The time checked up to is
// kept in agenda.json (AgendaData.RemindedTo) when a reminder was given and at exit, so a later start knows what it missed. A
// reminder put off ("稍后提醒") is kept only while BrimDeck runs.
//
// With AgendaLeftTodos.Move it also moves the unfinished to-dos of earlier days to today (AgendaBook.MoveToToday): once the file
// was read, on the first check of reminders on a new day (they are checked at least once a minute, so no timer of its own runs),
// and when the setting is switched to Move (ApplySettings).
internal sealed class AgendaCenter : IDisposable
{
    // The planner's habits as the settings have them now (DeckSettings.AgendaWeekStart and the rest, the same for every profile);
    // a new DeckSettings's where there is no App.
    internal static DeckSettings Habits => (Application.Current as App)?.Settings ?? NoSettings;
    private static readonly DeckSettings NoSettings = new();

    private static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(1), RetryDelay = TimeSpan.FromSeconds(30), ScanDelay = TimeSpan.FromSeconds(1);
    // Reminders are rechecked at least this often when one is scheduled (clock changes and wakeups also recheck via SystemEvents).
    private static readonly TimeSpan RemindRecheck = TimeSpan.FromMinutes(15);
    // Missed reminders are looked for this far back at most.
    private static readonly TimeSpan RemindLookBack = TimeSpan.FromDays(2);
    private readonly AgendaFolder _folder;
    private readonly AgendaLedger _ledger = new();
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _save, _retry, _scan, _rescan, _rezone;
    private FileSystemWatcher? _watcher;
    private readonly PromptTimer _remind;
    // The time reminders were checked up to; null until the file was read.
    private DateTime? _checkedTo;
    // The day the to-dos left on earlier days were last moved to (AgendaLeftTodos.Move).
    private DateOnly? _movedOn;
    // Reminders put off: the event, the start of its time, and when to remind again (AtStart: at that start, wherever it moves).
    private readonly List<(string Id, DateTime Start, DateTime At, bool AtStart)> _snoozed = [];
    // The reminders given since the start, by the moment they were due. A change to another time zone and back brings the same
    // moment round again, which reminds no second time; the same wall time in another zone is another moment and does.
    private readonly HashSet<(string Id, DateTimeOffset At)> _given = [];
    // The time zone the book's times are in. It follows DeckTime.Zone once the files have been read again in it (Rezone).
    private TimeZoneInfo _zone = DeckTime.Zone;
    // _rezoning: the files are being read again for another zone. _reread: they were, but what was read was not taken into the book.
    private bool _rezoning, _reread;
    // The clock jumped forward with the zone: the wall time it jumped from, and the events that keep their moment. The times
    // jumped over have come for the others.
    private (DateTime From, IReadOnlySet<string> Anchored)? _jumped;
    // The readings and writes of the folder in the background, one after another.
    private Task _work = Task.CompletedTask;
    // _loaded: the folder was read, so it may be written. _dirty: changes not written yet. _indexStale: the folder's index is
    // behind what was read or written.
    private bool _loaded, _loading, _merging, _dirty, _indexStale, _disposed;

    public AgendaBook Book { get; } = new();
    // How the last reading went; null until the first one has finished.
    public AgendaReadState? ReadState { get; private set; }
    // The name the unreadable file was given when it was moved aside (ReadState Recovered).
    public string? KeptAs { get; private set; }
    // The last write failed; it is tried again.
    public bool SaveFailed { get; private set; }
    // How many files of the folder cannot be read (left as they are, not shown).
    public int Unreadable { get; private set; }
    public string FolderPath => _folder.RootPath;

    // The bytes of a picture of the day's note: one not written yet from the book, else read from the note's files. Null when it
    // cannot be found or read.
    public byte[]? NotePicture(DateOnly day, AgendaPicture picture)
        => Book.PendingPicture(picture.Key) ?? _folder.ReadPictures(_ledger.NotePaths(day)).GetValueOrDefault(picture.Key);

    // Every picture of the day's note that can be found, by Key, read at once (to show the note).
    public Dictionary<string, byte[]> NotePictures(DateOnly day)
    {
        var found = _folder.ReadPictures(_ledger.NotePaths(day));
        foreach (var picture in Book.NotePictures(day)) if (Book.PendingPicture(picture.Key) is { } bytes) found[picture.Key] = bytes;
        return found;
    }

    // The pictures of what was written are in the folder now; the book lets their bytes go.
    private void Written(IReadOnlyList<AgendaFileOp> ops, AgendaFolderWrite result)
    {
        var failed = result.Failed.ToHashSet();
        foreach (var op in ops) if (op.Item?.Bytes is { Count: > 0 } bytes && !failed.Contains(op)) Book.PicturesWritten(bytes.Keys);
    }
    // Raised after the data changed or was read, and after the reading or saving state changed.
    public event Action? Changed;
    // Raised once the book's times are in another time zone: the events whose first times moved, and by how much. BrimDeck's own stay.
    // The function gives where a time of an event that started at the wall time given starts now: clocks that change move a series' times by
    // different amounts, the first one maybe by none.
    public event Action<IReadOnlyDictionary<string, TimeSpan>, Func<string, DateTime, DateTime>>? Rezoned;

    // "查看" from elsewhere (the notices page): the planner page shows Day, switched to View, with ItemId marked. The request
    // waits in PendingReveal until a page takes it (TakeReveal), so a page opened afterwards still finds it.
    public AgendaReveal? PendingReveal { get; private set; }
    public event Action<AgendaReveal>? RevealRequested;

    // Where reminders go; set once the notices take notices in (App), which looks for the reminders due. Without it (the README
    // renderer) nothing reminds.
    public NoticeCenter? Notices { get => _notices; set { _notices = value; ScheduleReminders(); } }
    private NoticeCenter? _notices;
    // The clock reminders are worked out by, in the zone of the book's times; the README renderer may set another.
    public Func<DateTime> Clock { get; set; }

    // apart: the planner is kept in a folder of its own (DataHome); it is read only once that folder is there.
    public AgendaCenter(string dataFolder, Dispatcher dispatcher) : this(dataFolder, dispatcher, false) { }
    public AgendaCenter(string dataFolder, Dispatcher dispatcher, bool apart)
    {
        Clock = () => TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, _zone).DateTime;
        _folder = new AgendaFolder(dataFolder, apart);
        _dispatcher = dispatcher;
        _save = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = SaveDelay };
        _save.Tick += (_, _) => { _save.Stop(); _save.Interval = SaveDelay; Save(); };
        _retry = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = RetryDelay };
        _retry.Tick += (_, _) => { _retry.Stop(); Load(); };
        _scan = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = ScanDelay };
        _scan.Tick += (_, _) => { _scan.Stop(); Scan(); };
        _rescan = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = RetryDelay };
        _rescan.Tick += (_, _) => { _rescan.Stop(); Scan(); };
        _rezone = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = RetryDelay };
        _rezone.Tick += (_, _) => { _rezone.Stop(); ZoneChanged(); };
        _remind = new PromptTimer(dispatcher, CheckReminders);
        Book.Changed += BookChanged;
        Microsoft.Win32.SystemEvents.TimeChanged += ClockMoved;
        Microsoft.Win32.SystemEvents.PowerModeChanged += PowerChanged;
        Load();
    }

    // from: whatever asks, such as the panel whose notices page asked, so a page can tell a request meant for its own panel.
    public void Reveal(DateOnly day, AgendaView view, string? itemId = null, object? from = null)
    {
        var reveal = new AgendaReveal(day, view, itemId, from);
        PendingReveal = reveal;
        RevealRequested?.Invoke(reveal);
    }

    public AgendaReveal? TakeReveal()
    {
        var reveal = PendingReveal;
        PendingReveal = null;
        return reveal;
    }

    private void BookChanged()
    {
        if (!_merging) { _dirty = true; QueueSave(); }
        Changed?.Invoke();
        // An event added, moved or given another reminder: the next reminder may be another one.
        ScheduleReminders();
    }

    // ---- Reminders ----

    private void ClockMoved(object? sender, EventArgs e) => _dispatcher.BeginInvoke(ScheduleReminders);

    // BrimDeck shows another time zone. BrimDeck's own times name no zone, so 8:00 stays 8:00 and is now 8:00 there; a time that
    // another program wrote with its zone is worked out again. What was changed here is written first, in the zone it was made in:
    // written in the new one, such a time would be another moment. While it cannot be written, the planner stays in the old zone and
    // tries again every half minute.
    public void ZoneChanged() { if (!_rezoning) Rezone(); }

    private void Rezone(int tries = 0)
    {
        _rezone.Stop();
        var zone = DeckTime.Zone;
        if (_disposed || !_loaded || zone.Id == _zone.Id && !_reread) { _rezoning = false; ScheduleReminders(); return; }
        _rezoning = _reread = true;
        _remind.Stop();
        if (_dirty) { _save.Stop(); Save(); }
        Queue(() => ScanFolder(zone, all: true), scan =>
        {
            if (DeckTime.Zone.Id != zone.Id) { Rezone(); return; }
            // Changed again meanwhile: that is written first too.
            if (_ledger.Unwritten(Book))
            {
                if (tries < 3) { Rezone(tries + 1); return; }
                _rezoning = false;
                ScheduleReminders();
                _rezone.Start();
                return;
            }
            var from = _zone;
            var before = Book.Events.Where(item => !item.AllDay).ToDictionary(item => item.Id, item => item.Start);
            var known = Book.Events.ToDictionary(item => item.Id, StringComparer.Ordinal);
            var anchored = known.Values.Where(item => item.Zones is not null).Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
            _zone = zone;
            _reread = false;
            Merge(scan);
            DateTime Moved(DateTime wall) => TimeZoneInfo.ConvertTime(DeckTime.Moment(wall, from), zone).DateTime;
            var moved = Book.Events.Where(item => !item.AllDay && before.TryGetValue(item.Id, out var start) && item.Start != start && item.Start == Moved(start))
                .ToDictionary(item => item.Id, item => item.Start - before[item.Id]);
            anchored.UnionWith(moved.Keys);
            anchored.UnionWith(Book.Events.Where(item => item.Zones is not null).Select(item => item.Id));
            DateTime MovedTime(string id, DateTime start) => known.TryGetValue(id, out var old) && Book.FindEvent(id) is { } item ? item.Moved(old, start) : start;
            for (int i = 0; i < _snoozed.Count; i++)
            {
                var (id, start, at, atStart) = _snoozed[i];
                start = MovedTime(id, start);
                _snoozed[i] = (id, start, atStart ? start : Moved(at), atStart);
            }
            // The reminders were checked up to this moment, which another wall time names now.
            if (_checkedTo is { } checkedTo)
            {
                _checkedTo = Moved(checkedTo);
                _jumped = _checkedTo > checkedTo ? (checkedTo, anchored) : null;
            }
            _rezoning = false;
            // The index says which zone its times are in.
            _indexStale = true; QueueSave();
            Rezoned?.Invoke(moved, MovedTime);
            MoveLeftTodos();
            ScheduleReminders();
            Keep(AgendaTime.Second(Clock()));
        });
    }

    private void PowerChanged(object? sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        if (e.Mode != Microsoft.Win32.PowerModes.Resume) return;
        ClockMoved(sender, e);
        // What a sync tool did while the PC slept may not have been told.
        _dispatcher.BeginInvoke(Poke);
    }

    // The events that remind: BrimDeck's own, and those of other programs' calendars when the settings say so.
    private IEnumerable<AgendaEvent> Reminding => Habits.AgendaRemindOthers ? Book.Events : Book.Events.Where(item => _ledger.IsOwn(item.Id));

    // Gives what is due and waits for the next reminder.
    private void ScheduleReminders()
    {
        if (_disposed || !_loaded) return;
        CheckReminders();
    }

    // Gives the reminders since the last check and waits for the next one, at most RemindRecheck at a time.
    private void CheckReminders()
    {
        _remind.Stop();
        if (_disposed || !_loaded || _rezoning) return;
        // A move changes the book, which checks the reminders once more from here (BookChanged); this check then finds them done.
        MoveLeftTodos();
        var now = AgendaTime.Second(Clock());
        if (_checkedTo is null)
        {
            // The first start that reminds: nothing earlier is looked for. Kept at once, so the next start does not miss what is
            // due meanwhile.
            _checkedTo = Book.RemindedTo ?? now;
            if (Book.RemindedTo is null) Keep(now);
        }
        var from = _checkedTo.Value;
        if (from > now) from = now;
        if (from < now - RemindLookBack) from = now - RemindLookBack;
        bool gave = false;
        if (Notices is { } notices)
        {
            var dues = AgendaReminders.Due(Reminding, from, now);
            if (_jumped is { } jumped) dues.InsertRange(0, AgendaReminders.Due(Reminding.Where(item => !jumped.Anchored.Contains(item.Id)), jumped.From, from));
            _jumped = null;
            foreach (var due in dues)
                if (_given.Add((due.Event.Id, DeckTime.Moment(due.At, _zone)))) gave |= Give(notices, due.Event, due.At, now);
            for (int i = _snoozed.Count - 1; i >= 0; i--)
            {
                var (id, start, at, _) = _snoozed[i];
                if (at > now) continue;
                _snoozed.RemoveAt(i);
                if (AgendaReminders.Find(Book.FindEvent(id), start) is { } time) gave |= Give(notices, time, at, now);
            }
        }
        _checkedTo = now;
        if (gave) Keep(now);
        if (_given.Count > 200) { var old = DeckTime.Moment(now, _zone) - RemindLookBack - RemindLookBack; _given.RemoveWhere(each => each.At < old); }
        var next = Notices is not null ? AgendaReminders.Next(Reminding, now) : null;
        if (Notices is not null)
            foreach (var (_, _, at, _) in _snoozed) if (next is null || at < next) next = at;
        if (Habits.AgendaLeftTodos == AgendaLeftTodos.Move && Book.Todos.Any(todo => !todo.Done && todo.Day is not null))
        {
            var midnight = AgendaTime.Midnight(DateOnly.FromDateTime(now).AddDays(1)).AddSeconds(1);
            if (next is null || midnight < next) next = midnight;
        }
        if (next is not { } then) return;
        var wait = then - Clock();
        _remind.Interval = wait < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : wait > RemindRecheck ? RemindRecheck : wait;
        _remind.Start();
    }

    // Gives one reminder, unless its time has ended. Whether a notice was posted.
    private bool Give(NoticeCenter notices, AgendaEvent time, DateTime at, DateTime now)
    {
        bool ended = time.AllDay ? time.LastDay < DateOnly.FromDateTime(now) : time.End <= now;
        if (ended) return false;
        notices.Post(AgendaReminders.Notice(time, now, missed: now - at > NoticeClock.MissedLimit, _zone, Habits.AgendaSnoozeMinutes));
        return true;
    }

    // The reminders up to time were given: written with the next save.
    private void Keep(DateTime time)
    {
        Book.RemindedTo = time;
        _dirty = true; QueueSave();
    }

    // The time of its event a reminder's notice is about, as the book has it now, or null when the notice is not a reminder or that
    // time is gone.
    private AgendaEvent? TimeOf(Notice notice) => AgendaReminders.Parse(notice.InstanceKey) is { } key
        ? AgendaReminders.Find(Book.FindEvent(key.Id), key.Start, notice.Timing?.StartsAt, _zone) : null;

    // When that time starts; null for an all-day event.
    public DateTimeOffset? StartOf(Notice notice) => TimeOf(notice) is { AllDay: false } time ? DeckTime.Moment(time.Start, _zone) : null;

    // "稍后提醒" on a reminder's notice: it goes, and the reminder comes again after delay, or at the event's start when atStart.
    // False when the notice is not a reminder or its event's time is gone.
    public bool Snooze(Notice notice, TimeSpan delay, bool atStart = false)
    {
        if (Notices is not { } notices || TimeOf(notice) is not { } time) return false;
        _snoozed.RemoveAll(item => item.Id == time.Id && item.Start == time.Start);
        _snoozed.Add((time.Id, time.Start, atStart ? time.Start : AgendaTime.Second(Clock() + delay), atStart));
        notices.Delete(notice);
        ScheduleReminders();
        return true;
    }

    // The island's "5 分钟后再提醒": the delay as the settings have it when the button is pressed.
    public static TimeSpan SnoozeDelay => TimeSpan.FromMinutes(AgendaReminders.SnoozeMinutes(Habits.AgendaSnoozeMinutes));

    // ---- To-dos left on earlier days ----

    // The settings changed: switched to Move, what is left moves now.
    public void ApplySettings()
    {
        _movedOn = null;
        MoveLeftTodos();
        ScheduleReminders();
    }

    // With AgendaLeftTodos.Move, once a day: the unfinished to-dos of earlier days become today's.
    private void MoveLeftTodos()
    {
        if (_disposed || !_loaded || Habits.AgendaLeftTodos != AgendaLeftTodos.Move) return;
        var today = DateOnly.FromDateTime(Clock());
        if (_movedOn == today) return;
        _movedOn = today;
        Book.MoveToToday(today, todo => _ledger.IsOwn(todo.Id));
    }

    // "查看日程": the day and the event a reminder's notice is about, or null when the event is gone.
    public AgendaReveal? RevealFor(Notice notice, object? from)
    {
        if (AgendaReminders.Parse(notice.InstanceKey) is not { } key || Book.FindEvent(key.Id) is null) return null;
        return new AgendaReveal(DateOnly.FromDateTime(TimeOf(notice)?.Start ?? key.Start), AgendaView.Events, key.Id, from);
    }

    private void QueueSave()
    {
        if (!_loaded || _disposed || _save.IsEnabled) return;
        _save.Start();
    }

    // Runs work off the UI thread after what is queued before it, then done with its result on the UI thread.
    private void Queue<T>(Func<T> work, Action<T> done)
    {
        var previous = _work;
        _work = Task.Run(async () =>
        {
            try { await previous.ConfigureAwait(false); } catch (Exception) { }
            var result = work();
            _ = _dispatcher.BeginInvoke(() => { if (!_disposed) done(result); });
        });
    }

    private async void Load()
    {
        if (_loading || _loaded || _disposed) return;
        _loading = true;
        AgendaFolderRead read;
        // Anything else going wrong (a path the system refuses) is treated as a folder that cannot be reached now.
        var zone = _zone = DeckTime.Zone;
        try { read = await Task.Run(() => _folder.Open(DeckTime.Clock, zone, DateTime.UtcNow)); }
        catch (Exception) { read = new(AgendaReadState.Unavailable, [], null, null, null, false, false, 0); }
        finally { _loading = false; }
        if (_disposed) return;
        ReadState = read.State;
        if (read.KeptAs is not null) KeptAs = read.KeptAs;
        if (read.State is AgendaReadState.Loaded or AgendaReadState.Recovered or AgendaReadState.Empty)
        {
            _loaded = true;
            var data = _ledger.Load(read);
            Unreadable = _ledger.Unreadable;
            _merging = true;
            try { Book.MergeLoaded(data); }
            finally { _merging = false; }
            _indexStale = read.IndexStale;
            // Changed before the folder could be read: what was changed is written now, together with what it held.
            if (_dirty || _indexStale) QueueSave();
            Watch();
            if (read.Retry) _rescan.Start();
            MoveLeftTodos();
            ScheduleReminders();
            ZoneChanged();
        }
        else _retry.Start();
        Changed?.Invoke();
    }

    private void Save()
    {
        if (!_loaded || _disposed) return;
        _dirty = false;
        var (ops, state) = _ledger.Plan(Book.Snapshot());
        if (ops.Count == 0 && state is null && !_indexStale) return;
        var index = _ledger.Index();
        _indexStale = false;
        var zone = _zone;
        Queue(() =>
        {
            AgendaFolderWrite result;
            try { result = _folder.Apply(ops, state, zone, DateTime.UtcNow); }
            catch (Exception) { result = new(ops, state is not null, 0); }
            if (result.Failed.Count == 0) _folder.WriteIndex(index, zone);
            return result;
        }, result =>
        {
            _ledger.Done(ops, result);
            Written(ops, result);
            bool failed = result.Failed.Count > 0 || result.StateFailed;
            if (failed)
            {
                // Written again, with whatever changed since, after a while.
                _dirty = true; _indexStale = true;
                _save.Stop(); _save.Interval = RetryDelay; _save.Start();
            }
            Watch();
            if (failed != SaveFailed) { SaveFailed = failed; Changed?.Invoke(); }
        });
    }

    // ---- Changes made by others ----

    // Watches the folder for changes made by others (a sync tool). Its own writes are told too; the scan finds nothing new in them.
    private void Watch()
    {
        if (_watcher is not null || _disposed || !Directory.Exists(_folder.RootPath)) return;
        try
        {
            var watcher = new FileSystemWatcher(_folder.RootPath)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size
            };
            watcher.Created += Touched; watcher.Changed += Touched; watcher.Deleted += Touched; watcher.Renamed += Touched;
            // Too many changes at once (the buffer ran over): the whole folder is compared again, as a scan does anyway.
            watcher.Error += (_, _) => _dispatcher.BeginInvoke(Poke);
            watcher.EnableRaisingEvents = true;
            _watcher = watcher;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { }
    }

    // Runs on a thread of the watcher's.
    private void Touched(object sender, FileSystemEventArgs e)
    {
        var name = e.Name ?? "";
        if (name.StartsWith(AgendaFolder.Meta, StringComparison.OrdinalIgnoreCase) || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) return;
        _dispatcher.BeginInvoke(Poke);
    }

    // A scan a second after the last change told, so the many files of one sync are read at once.
    private void Poke()
    {
        if (_disposed || !_loaded) return;
        _scan.Stop(); _scan.Start();
    }

    private void Scan()
    {
        if (_disposed || !_loaded) return;
        // The files are being read again in another zone (Rezone), or were since: a scan in the old one is not taken.
        if (_rezoning) { Poke(); return; }
        var zone = _zone;
        Queue(() => ScanFolder(zone), scan => { if (zone.Id == _zone.Id) Merge(scan); else { _rescan.Stop(); _rescan.Start(); } });
    }

    private AgendaFolderScan ScanFolder(TimeZoneInfo zone, bool all = false)
    {
        try { return _folder.Scan(zone, all); }
        catch (Exception) { return new AgendaFolderScan([], [], true, false, 0); }
    }

    // Takes what a scan found into the book.
    private void Merge(AgendaFolderScan scan)
    {
        if (scan.Missing)
        {
            // The folder was removed: what the planner shows is written into a new one.
            _watcher?.Dispose(); _watcher = null;
            _ledger.Forget();
            _indexStale = true; _dirty = true;
            QueueSave();
            return;
        }
        int unreadable = Unreadable;
        _merging = true;
        try { _ledger.Merge(scan, Book); }
        finally { _merging = false; }
        if (scan.Changed.Count > 0 || scan.Removed.Count > 0) { _indexStale = true; QueueSave(); }
        if (scan.Retry) { _rescan.Stop(); _rescan.Start(); }
        Unreadable = _ledger.Unreadable;
        if (Unreadable != unreadable) Changed?.Invoke();
    }

    // On exit: the work under way finishes, and what is not written yet is written now.
    public void Flush()
    {
        if (!_loaded) return;
        _save.Stop();
        // The reminders checked while running count as given: a later start looks for those missed from here on.
        if (_checkedTo is { } checkedTo && !(Book.RemindedTo >= checkedTo)) Book.RemindedTo = checkedTo;
        try { _work.Wait(TimeSpan.FromSeconds(5)); } catch (AggregateException) { }
        var (ops, state) = _ledger.Plan(Book.Snapshot());
        if (ops.Count == 0 && state is null && !_indexStale) return;
        var zone = _zone;
        try
        {
            var result = _folder.Apply(ops, state, zone, DateTime.UtcNow);
            _ledger.Done(ops, result);
            Written(ops, result);
            _folder.WriteIndex(_ledger.Index(), zone);
            _indexStale = false;
        }
        catch (Exception) { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        Flush();
        _disposed = true;
        _save.Stop(); _retry.Stop(); _remind.Stop(); _scan.Stop(); _rescan.Stop(); _rezone.Stop();
        _watcher?.Dispose(); _watcher = null;
        Book.Changed -= BookChanged;
        Microsoft.Win32.SystemEvents.TimeChanged -= ClockMoved;
        Microsoft.Win32.SystemEvents.PowerModeChanged -= PowerChanged;
    }
}
