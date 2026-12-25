using System.Diagnostics;

namespace BrimDeck.Core;

// A download under way. Speed is in bytes per second, null until the route has sent something; Route is the id of the route in
// use. Testing: other routes are being tested for a faster one. Retrying: the connection broke off and is being made again.
public sealed record UpdateTransfer(long Received, long Size, double? Speed, string Route, bool Testing, bool Retrying);

// One download as the person steers it. Route is the id of the chosen route, "" while it is chosen automatically; choosing
// another one moves the running download there, which goes on from the bytes it has. The reports come from worker threads.
public sealed class UpdateDownload(string route, Action<int> progress, Action<UpdateTransfer>? report = null)
{
    private volatile string _route = route;
    public string Route => _route;
    public Action<int> Progress => progress;
    public Action<UpdateTransfer>? Report => report;
    internal event Action? Chosen;
    public void Choose(string route) { if (_route == route) return; _route = route; Chosen?.Invoke(); }
}

// The speed over the last moments of a transfer, from samples of the bytes received.
public sealed class SpeedMeter(TimeSpan keep)
{
    private readonly List<(TimeSpan At, long Total)> _samples = [];

    public bool Empty => _samples.Count == 0;
    public void Clear() => _samples.Clear();

    public void Add(TimeSpan at, long total)
    {
        // The download began again from 0 (a wrong checksum).
        if (_samples.Count > 0 && total < _samples[^1].Total) _samples.Clear();
        _samples.Add((at, total));
        while (_samples.Count > 2 && at - _samples[1].At >= keep) _samples.RemoveAt(0);
    }

    // Bytes per second over the window, or over the time measured so far; null before there are two samples.
    public double? Over(TimeSpan window)
    {
        if (_samples.Count < 2) return null;
        var last = _samples[^1];
        var from = _samples[0];
        foreach (var sample in _samples) if (last.At - sample.At >= window) from = sample;
        return last.At > from.At ? (last.Total - from.Total) / (last.At - from.At).TotalSeconds : null;
    }

    public TimeSpan Measured => _samples.Count < 2 ? TimeSpan.Zero : _samples[^1].At - _samples[0].At;
}

// Which route a download uses, and its reports. Automatically: GitHub first, at once; while it stays slow the others are tested
// beside the running download, which moves only to one clearly faster; a route that fails is left for the fastest one known.
// A route the person chose is kept until they choose another one or it fails.
internal sealed class RouteSteering
{
    private readonly object _gate = new();
    private readonly DownloadRoutes? _routes;
    private readonly RouteTiming _timing;
    private readonly UpdateDownload _run;
    private readonly Uri _direct;
    private readonly long _size;
    private readonly Func<long> _received;
    private readonly HashSet<string> _failed = [];
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly SpeedMeter _meter;
    private DownloadRoute _current;
    private DownloadRoute? _next;
    private CancellationTokenSource? _attempt;
    private TimeSpan _attemptStart, _lookAt;
    private long _attemptFrom, _brokeAt = -1;
    private int _looks;
    private bool _testing;

    public RouteSteering(DownloadRoutes? routes, UpdateDownload run, Uri direct, long size, Func<long> received)
    {
        _routes = routes; _timing = routes?.Timing ?? new(); _run = run; _direct = direct; _size = size; _received = received;
        _meter = new(_timing.SlowFor > _timing.SpeedOver ? _timing.SlowFor : _timing.SpeedOver);
        _current = routes?.Find(run.Route) ?? routes?.All[0] ?? new("", "", uri => uri);
    }

    private bool Automatic => _routes is not null && _routes.Find(_run.Route) is null;

    // The address to download from now, with a token that ends when the download is moved to another route.
    public (Uri Address, CancellationToken Token) Begin(CancellationToken cancellation)
    {
        lock (_gate)
        {
            if (_next is not null) { _current = _next; _next = null; }
            // Not disposed: a move may still be cancelling the last one.
            _attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            _meter.Clear(); _attemptStart = _clock.Elapsed; _attemptFrom = _received(); _brokeAt = -1;
            return (_current.Address(_direct), _attempt.Token);
        }
    }

    // The download was asked to go on by another route.
    public bool Moving { get { lock (_gate) return _next is not null; } }
    // No other route is left to go on by, so this one is asked more patiently.
    public bool Last { get { lock (_gate) return !Automatic || Candidate() is null; } }
    // The route began to answer: its speed is counted from here.
    public void Answered() { lock (_gate) if (_meter.Empty) _meter.Add(_clock.Elapsed, _received()); }
    public void Broke() { lock (_gate) _brokeAt = _received(); }

    // The current route failed. False when there is none to go on by.
    public bool Fail()
    {
        lock (_gate)
        {
            if (_next is not null) return true;
            _failed.Add(_current.Id);
            if (!Automatic || Candidate() is not { } candidate) return false;
            _next = candidate; return true;
        }
    }

    // The fastest route known, then those not tested yet, then those that could not be reached.
    private DownloadRoute? Candidate() => _routes?.All.Where(route => route != _current && !_failed.Contains(route.Id))
        .OrderByDescending(route => _routes.SpeedOf(route.Id) is not { } speed ? 0 : speed.BytesPerSecond ?? -1).FirstOrDefault();

    private void Chosen()
    {
        CancellationTokenSource? attempt;
        lock (_gate)
        {
            if (_routes?.Find(_run.Route) is not { } route || route == _current && _next is null) return;
            _failed.Remove(route.Id); _next = route; attempt = _attempt;
        }
        _ = attempt?.CancelAsync();
    }

    // Reports the transfer and looks for a faster route until the download ends.
    public async Task WatchAsync(CancellationToken cancellation)
    {
        Task? look = null;
        _run.Chosen += Chosen;
        // Chosen between the start of the download and here.
        if (!Automatic) Chosen();
        try
        {
            Report();
            while (true)
            {
                await Task.Delay(_timing.Tick, cancellation).ConfigureAwait(false);
                bool slow;
                lock (_gate)
                {
                    var now = _clock.Elapsed;
                    if (!_meter.Empty) _meter.Add(now, _received());
                    slow = Automatic && _next is null && _looks < _timing.MaxLooks && now >= _lookAt && look is null or { IsCompleted: true } && Slow(now);
                    if (slow) _looks++;
                }
                Report();
                if (slow) look = LookAsync(cancellation);
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            _run.Chosen -= Chosen;
            if (look is not null) await look.ConfigureAwait(false);
        }
    }

    // A route that has sent nothing for the whole time is slow too.
    private bool Slow(TimeSpan now) => _meter.Over(_timing.SlowFor) is { } speed
        ? _meter.Measured >= _timing.SlowFor && speed < _timing.SlowBelow
        : now - _attemptStart >= _timing.SlowFor;

    private async Task LookAsync(CancellationToken cancellation)
    {
        DownloadRoute from; double before; List<DownloadRoute> others;
        lock (_gate)
        {
            from = _current; before = _meter.Over(_timing.SlowFor) ?? 0; _testing = true;
            others = [.. _routes!.All.Where(route => route != from && !_failed.Contains(route.Id))];
        }
        bool Settled() { lock (_gate) return !Automatic || _current != from || _next is not null; }
        Report();
        CancellationTokenSource? attempt = null;
        try
        {
            DownloadRoute? best = null; double top = 0;
            foreach (var route in others)
            {
                if (Settled()) return;
                if (await _routes.MeasureAsync(route, _direct, _size, _timing.LookAgainAfter, cancellation).ConfigureAwait(false) is { } speed && speed > top) { best = route; top = speed; }
                // Nothing comes by the current route: the first one that works will do.
                if (best is not null && _received() == _attemptFrom) break;
            }
            // The current route may have begun to send, or recovered, during the tests: it is given the time to show its speed.
            bool Unmeasured() { lock (_gate) return _received() != _attemptFrom && _meter.Measured < _timing.SpeedOver; }
            while (best is not null && !Settled() && Unmeasured()) await Task.Delay(_timing.Tick, cancellation).ConfigureAwait(false);
            lock (_gate)
            {
                // The tests take their share of the connection, so the speed before them counts as well.
                double now = Math.Max(before, Math.Max(_meter.Over(_timing.SlowFor) ?? 0, _meter.Over(_timing.SpeedOver) ?? 0));
                if (best is null || Settled() || top < now * _timing.Faster) return;
                _next = best; attempt = _attempt;
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            lock (_gate) { _testing = false; _lookAt = _clock.Elapsed + _timing.LookAgainAfter; }
            if (attempt is not null) _ = attempt.CancelAsync();
        }
    }

    private void Report()
    {
        if (_run.Report is not { } report) return;
        UpdateTransfer transfer;
        lock (_gate)
        {
            var received = _received(); bool retrying = _brokeAt == received;
            // Over a moment shorter than this the speed says nothing.
            double? speed = _meter.Measured >= _timing.Tick / 4 ? _meter.Over(_timing.SpeedOver) : null;
            transfer = new(received, _size, retrying ? 0 : speed, (_next ?? _current).Id, _testing, retrying);
        }
        report(transfer);
    }
}

// The words for a download under way.
public static class TransferText
{
    private const double Kilobyte = 1024, Megabyte = 1024 * 1024;

    public static string Speed(double bytesPerSecond) => bytesPerSecond < 999.5 * Kilobyte ? $"{bytesPerSecond / Kilobyte:0} KB/s" : $"{bytesPerSecond / Megabyte:0.0} MB/s";

    // What follows the speed: how much has arrived, and the time left or what the download waits for.
    public static string Rest(UpdateTransfer transfer)
    {
        var amount = $"{transfer.Received / Megabyte:0.0} / {transfer.Size / Megabyte:0.0} MB";
        var state = transfer.Retrying ? Loc.T("连接中断，正在重试", "Connection lost, trying again")
            : transfer.Speed is not { } speed ? Loc.T("正在连接…", "Connecting…") : Left(transfer.Size - transfer.Received, speed);
        return state.Length == 0 ? amount : amount + " · " + state;
    }

    // Empty while hardly anything arrives.
    public static string Left(long bytes, double speed)
    {
        if (speed < Kilobyte) return "";
        double seconds = Math.Max(1, Math.Ceiling(bytes / speed));
        if (seconds < 60) return Loc.T($"剩余约 {seconds:0} 秒", $"about {seconds:0} s left");
        double minutes = Math.Round(seconds / 60, MidpointRounding.AwayFromZero);
        return minutes < 60 ? Loc.T($"剩余约 {minutes:0} 分钟", $"about {minutes:0} min left") : Loc.T("剩余超过 1 小时", "over an hour left");
    }
}
