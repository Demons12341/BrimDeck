using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using BrimDeck.Core;

internal static class DownloadRouteTests
{
    private const string GitHub = "github.test", V4 = "v4.gh-proxy.org", Cdn = "cdn.gh-proxy.org", V6 = "v6.gh-proxy.org", Axisnow = "axisnow.gh-proxy.org";
    private static readonly Uri Direct = new("https://github.test/releases/download/v0.2.0/BrimDeck-0.2.0-Setup.exe");
    // The app's rules at a fraction of their time; speeds are in bytes per second.
    private static readonly RouteTiming Timing = new() { TestBytes = 60_000, TestTime = TimeSpan.FromMilliseconds(150), TestWait = TimeSpan.FromMilliseconds(400),
        SlowBelow = 500_000, SlowFor = TimeSpan.FromMilliseconds(300), Tick = TimeSpan.FromMilliseconds(20), SpeedOver = TimeSpan.FromMilliseconds(60) };

    // For the tests in which no route is slow: a pause of the computer running them is not taken for one.
    private static readonly RouteTiming Patient = Timing with { SlowFor = TimeSpan.FromMinutes(1) };

    public static async Task Run(string root, Action<string, bool> check)
    {
        Words(check);
        var file = RandomNumberGenerator.GetBytes(300_000);
        var manifest = new UpdateManifest("0.2.0", "notes", "BrimDeck-0.2.0-Setup.exe", file.Length, Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant());
        var server = new RouteServer(file) { Manifest = manifest.ToJson() };
        using var http = new HttpClient(server);
        int runs = 0; var timing = Timing;
        InstallerUpdateBackend Backend() => new(http, new Uri("https://github.test/latest/update.json"), (_, _) => Direct, "0.1.0", Path.Combine(root, "routes-" + ++runs),
            UpdateMode.Installer, _ => true, routes: new DownloadRoutes(http, GitHubMirrors.Routes, timing)) { ResumeWait = TimeSpan.Zero };
        async Task<(Exception? Error, bool Intact, List<UpdateTransfer> Reports)> Download(string route = "", Action<UpdateDownload, UpdateTransfer>? during = null, CancellationToken cancellation = default)
        {
            var backend = Backend(); var release = await backend.CheckAsync(CancellationToken.None);
            var reports = new List<UpdateTransfer>(); UpdateDownload? run = null;
            run = new(route, _ => { }, transfer => { lock (reports) reports.Add(transfer); during?.Invoke(run!, transfer); });
            Exception? error = null;
            try { await backend.DownloadAsync(release!, run, cancellation); } catch (Exception ex) { error = ex; }
            var saved = Path.Combine(root, "routes-" + runs, manifest.File);
            return (error, File.Exists(saved) && File.ReadAllBytes(saved).AsSpan().SequenceEqual(file) && !File.Exists(saved + ".partial"), reports);
        }

        server.Speeds[GitHub] = 1_500_000;
        var (error, intact, reports) = await Download();
        check("a fast enough GitHub is used alone: no mirror is contacted", error is null && intact && server.Hosts.All(host => host == GitHub) && server.Tests.Count == 0);
        check("the transfer is reported with its speed and route", reports.Any(r => r.Speed is > 700_000 and < 3_000_000 && r.Route == GitHubMirrors.GitHub && r.Size == file.Length && r.Received > 0));

        server.Reset(); server.Speeds[GitHub] = 100_000; server.Speeds[V4] = 120_000; server.Speeds[Cdn] = 700_000; server.Speeds[V6] = 400_000; server.Speeds[Axisnow] = 3_000_000;
        (error, intact, reports) = await Download();
        check("a slow GitHub is left for the fastest route, which goes on from the bytes received", error is null && intact
            && server.Starts.Select(s => s.Host).SequenceEqual([GitHub, Axisnow]) && server.Starts[1].From > 0 && server.Starts[1].From < file.Length);
        check("the other routes are tested one after another while the download goes on", server.Tests.SequenceEqual([V4, Cdn, V6, Axisnow]) && server.MostTests == 1
            && reports.Any(r => r.Testing) && reports.Any(r => r.Route == Axisnow));

        server.Reset(); foreach (var host in GitHubMirrors.Hosts.Append(GitHub)) server.Speeds[host] = 200_000;
        (error, intact, _) = await Download();
        check("a slow route is kept when no other is clearly faster, and the search is not repeated at once", error is null && intact && server.Starts.Count == 1 && server.Tests.Count == 4);

        server.Reset(); server.Silent.Add(GitHub); server.Silent.Add(V4);
        (error, intact, _) = await Download();
        check("a GitHub that never answers is left for the first route that works", error is null && intact && server.Starts.SequenceEqual([(Cdn, 0L)]) && server.Tests.SequenceEqual([V4, Cdn]));

        // GitHub answers while the mirrors are being tested, and is faster than they are.
        server.Reset(); server.Late[GitHub] = 380; server.Speeds[GitHub] = 1_000_000;
        foreach (var host in GitHubMirrors.Hosts) { server.Late[host] = 100; server.Speeds[host] = 300_000; }
        (error, intact, _) = await Download();
        check("a GitHub that begins to send during the tests is measured before it is left", error is null && intact && server.Starts.SequenceEqual([(GitHub, 0L)]));

        server.Reset(); server.Speeds[Cdn] = 300_000;
        (error, intact, _) = await Download(Cdn);
        check("a chosen route is kept although it is slow", error is null && intact && server.Hosts.All(host => host == Cdn) && server.Tests.Count == 0);

        timing = Patient;
        server.Reset(); server.Failing.Add(V6);
        (error, intact, reports) = await Download(V6);
        check("a chosen route that fails ends the download without using another", error is HttpRequestException && !intact && server.Hosts.All(host => host == V6)
            && reports.All(r => r.Route == V6));

        server.Reset(); server.Speeds[GitHub] = 600_000;
        (error, intact, _) = await Download(during: (run, transfer) => { if (transfer.Received > 50_000) run.Choose(V4); });
        check("choosing another route moves the running download, which keeps what it has", error is null && intact
            && server.Starts.Select(s => s.Host).SequenceEqual([GitHub, V4]) && server.Starts[1].From > 50_000);

        // Failures: a damaged file, one that breaks off, and cancelling.
        server.Reset(); server.Corrupt.Add(GitHub); server.Corrupt.Add(V4);
        (error, intact, _) = await Download();
        check("a damaged file is dropped and the next route starts from the beginning", error is null && intact && server.Starts.SequenceEqual([(GitHub, 0L), (V4, 0L), (Cdn, 0L)]));

        server.Reset(); foreach (var host in GitHubMirrors.Hosts.Append(GitHub)) server.Corrupt.Add(host);
        (error, intact, _) = await Download();
        check("when every route sends a damaged file the download fails and leaves nothing", error is InvalidDataException && !intact && server.Starts.Count == 5
            && !File.Exists(Path.Combine(root, "routes-" + runs, manifest.File + ".partial")));

        server.Reset(); server.Cuts[GitHub] = new([20_000, 0]);
        (error, intact, _) = await Download();
        check("a route that stops sending hands over, and the next goes on from the bytes received",
            error is null && intact && server.Starts.SequenceEqual([(GitHub, 0L), (GitHub, 20_000L), (V4, 20_000L)]));

        server.Reset(); server.Corrupt.Add(GitHub); server.Cuts[GitHub] = new([20_000, 0]);
        (error, intact, _) = await Download();
        check("a route that went on from another's damaged bytes is tried again from the beginning",
            error is null && intact && server.Starts.SequenceEqual([(GitHub, 0L), (GitHub, 20_000L), (V4, 20_000L), (V4, 0L)]));

        server.Reset(); server.Speeds[GitHub] = 600_000; server.Speeds[V4] = 600_000; server.Corrupt.Add(V4); int moves = 0;
        (error, intact, _) = await Download(during: (run, transfer) =>
        {
            if (moves == 0 && transfer.Received > 50_000) { moves = 1; run.Choose(V4); }
            else if (moves == 1 && transfer.Route == V4 && transfer.Received > 120_000) { moves = 2; run.Choose(GitHubMirrors.GitHub); }
        });
        check("a file damaged between two parts of the same route is tried again from that route alone", error is null && intact
            && server.Starts.Select(s => s.Host).SequenceEqual([GitHub, V4, GitHub, GitHub]) && server.Starts[3].From == 0);

        server.Reset();
        using var late = new CancellationTokenSource();
        var backend = Backend(); var release = await backend.CheckAsync(CancellationToken.None);
        error = null;
        try { await backend.DownloadAsync(release!, percent => { if (percent == 100) late.Cancel(); }, late.Token); } catch (Exception ex) { error = ex; }
        check("cancelled as the last bytes arrive, a download leaves no update behind", error is OperationCanceledException && backend.PendingRelease is null);

        File.WriteAllText(Path.Combine(root, "routes-" + (runs + 1)), "");
        (error, _, _) = await Download();
        check("a folder that cannot be made is a failure to save, not of a route", error is UpdateWriteException && server.Starts.Count == 1);

        server.Reset(); server.Speeds[GitHub] = 600_000;
        using var cancel = new CancellationTokenSource();
        (error, intact, _) = await Download(during: (_, transfer) => { if (transfer.Received > 0) cancel.Cancel(); }, cancellation: cancel.Token);
        check("a cancelled download stops without trying another route", error is OperationCanceledException && !intact && server.Starts.Count == 1);

        // Longer tests: a speed taken over a few hundredths of a second is unreliable on a busy computer.
        timing = Patient with { TestBytes = 240_000, TestTime = TimeSpan.FromMilliseconds(500) };
        await Choosing(root, server, Backend, check);
    }

    // The route a person chooses, as the update service keeps it, and the speeds shown beside the routes.
    private static async Task Choosing(string root, RouteServer server, Func<InstallerUpdateBackend> backend, Action<string, bool> check)
    {
        server.Reset(); server.Failing.Add(V6); server.WrongSize.Add(Cdn);
        server.Speeds[GitHub] = 400_000; server.Speeds[V4] = 1_200_000;
        var data = Path.Combine(root, "route-choice");
        var updates = new AppUpdates(backend(), data);
        await updates.CheckAsync(true);
        var routes = updates.Routes!;
        check("routes are named and mirror addresses hold the full GitHub address", routes.All.Count == 5 && routes.All[1].Name == "gh-proxy v4"
            && routes.All[1].Address(Direct).AbsoluteUri == "https://v4.gh-proxy.org/" + Direct.AbsoluteUri && updates.Route is null);
        await updates.MeasureRoutesAsync(false);
        double Speed(string id) => routes.SpeedOf(id)?.BytesPerSecond ?? -1;
        check("tests tell a fast route from a slow one, and a failing or wrong file from both",
            Speed(GitHubMirrors.GitHub) is > 100_000 and < 800_000 && Speed(V4) > Speed(GitHubMirrors.GitHub) * 1.5
            && routes.SpeedOf(V6) is { BytesPerSecond: null } && routes.SpeedOf(Cdn) is { BytesPerSecond: null });
        int tested = server.Hosts.Count;
        await updates.MeasureRoutesAsync(false);
        bool kept = server.Hosts.Count == tested + 2;
        await updates.MeasureRoutesAsync(true);
        check("speeds just measured are kept until asked for again; routes that failed are tried again", kept && server.Hosts.Count == tested * 2 + 2);

        updates.Route = routes.Find(V6);
        var reopened = new AppUpdates(backend(), data);
        await reopened.CheckAsync(true); await reopened.DownloadAsync();
        check("the chosen route is remembered, and its failure names it", reopened.Route?.Id == V6 && reopened.Stage == AppUpdateStage.Available
            && reopened.Error!.Contains("gh-proxy v6") && reopened.Transfer is null);
        reopened.Route = null; await reopened.DownloadAsync();
        check("choosing automatically again downloads by GitHub", reopened.Stage == AppUpdateStage.Ready && reopened.Error is null);
        var file = Path.Combine(data, "update-state.json");
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"Route\":\"\"", "\"Route\":\"gone.example\""));
        check("a remembered route that no longer exists chooses automatically", new AppUpdates(backend(), data).Route is null);
    }

    private static void Words(Action<string, bool> check)
    {
        static TimeSpan At(double seconds) => TimeSpan.FromSeconds(seconds);
        var meter = new SpeedMeter(At(5));
        bool none = meter.Over(At(3)) is null;
        meter.Add(At(0), 0); none &= meter.Over(At(3)) is null;
        for (int i = 1; i <= 10; i++) meter.Add(At(i), i <= 7 ? i * 100 : 700);
        check("speed is averaged over the window asked for", none && meter.Over(At(3)) == 0 && meter.Over(At(5)) == 40 && meter.Measured >= At(5) && meter.Measured < At(7));
        meter.Add(At(11), 50);
        check("a download that starts again is measured anew", meter.Over(At(3)) is null);

        string language = Loc.Language; Loc.Use(Loc.Chinese);
        const double MB = 1024 * 1024;
        check("speeds change from KB/s to MB/s without showing 1000 KB/s", TransferText.Speed(0) == "0 KB/s" && TransferText.Speed(999.4 * 1024) == "999 KB/s"
            && TransferText.Speed(999.5 * 1024) == "1.0 MB/s" && TransferText.Speed(2.44 * MB) == "2.4 MB/s");
        check("the time left is given in seconds, minutes or as over an hour", TransferText.Left(0, MB) == "剩余约 1 秒" && TransferText.Left((long)(59 * MB), MB) == "剩余约 59 秒"
            && TransferText.Left((long)(60 * MB), MB) == "剩余约 1 分钟" && TransferText.Left((long)(3569 * MB), MB) == "剩余约 59 分钟" && TransferText.Left((long)(3570 * MB), MB) == "剩余超过 1 小时"
            && TransferText.Left((long)MB, 1023) == "");
        var transfer = new UpdateTransfer((long)(47.6 * MB), (long)(126.2 * MB), 2.4 * MB, "github", false, false);
        check("the line under the title says how much has arrived and what it waits for", TransferText.Rest(transfer) == "47.6 / 126.2 MB · 剩余约 33 秒"
            && TransferText.Rest(transfer with { Speed = null }) == "47.6 / 126.2 MB · 正在连接…" && TransferText.Rest(transfer with { Speed = 0, Retrying = true }) == "47.6 / 126.2 MB · 连接中断，正在重试"
            && TransferText.Rest(transfer with { Speed = 0 }) == "47.6 / 126.2 MB");
        Loc.Use(language);
    }

    private sealed class RouteServer(byte[] file) : HttpMessageHandler
    {
        private int _testing;
        // Bytes per second of a host; without one it sends at once.
        public Dictionary<string, int> Speeds { get; } = [];
        public HashSet<string> Failing { get; } = [];
        public HashSet<string> Silent { get; } = [];
        // Milliseconds before a host answers.
        public Dictionary<string, int> Late { get; } = [];
        public HashSet<string> WrongSize { get; } = [];
        public HashSet<string> Corrupt { get; } = [];
        public Dictionary<string, Queue<int>> Cuts { get; } = [];
        // Every request for the file by host; the downloads among them with the byte each starts from; the tests; the most tests at once.
        public List<string> Hosts { get; } = [];
        public List<(string Host, long From)> Starts { get; } = [];
        public List<string> Tests { get; } = [];
        public int MostTests { get; private set; }
        public string Manifest { get; set; } = "";

        public void Reset()
        {
            Speeds.Clear(); Failing.Clear(); Silent.Clear(); Late.Clear(); WrongSize.Clear(); Corrupt.Clear(); Cuts.Clear();
            lock (Hosts) { Hosts.Clear(); Starts.Clear(); Tests.Clear(); MostTests = 0; }
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            if (uri.AbsolutePath.EndsWith("/update.json")) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Manifest) };
            var host = uri.Host; var range = request.Headers.Range?.Ranges.SingleOrDefault(); bool test = range?.To is not null;
            lock (Hosts) { Hosts.Add(host); if (test) Tests.Add(host); }
            if (Silent.Contains(host)) await Task.Delay(Timeout.Infinite, cancellationToken);
            if (Late.TryGetValue(host, out var wait)) await Task.Delay(wait, cancellationToken);
            if (Failing.Contains(host)) throw new HttpRequestException("unreachable");
            if (host != GitHub && uri.PathAndQuery.TrimStart('/') != Direct.AbsoluteUri) return new HttpResponseMessage(HttpStatusCode.NotFound);
            long from = range?.From ?? 0, end = Math.Min(range?.To ?? long.MaxValue, file.Length - 1);
            int? limit = null;
            if (!test)
            {
                lock (Hosts) Starts.Add((host, from));
                if (Cuts.TryGetValue(host, out var cuts) && cuts.TryDequeue(out var cut)) limit = cut;
            }
            byte[] body = Corrupt.Contains(host) ? [.. file.Select(b => (byte)(b ^ 0xFF))] : file;
            if (test) lock (Hosts) MostTests = Math.Max(MostTests, ++_testing);
            var content = new StreamContent(new PacedStream(body[(int)from..(int)(end + 1)], limit, Speeds.TryGetValue(host, out var speed) ? speed : null,
                () => { if (test) lock (Hosts) _testing--; }));
            content.Headers.ContentLength = end + 1 - from;
            if (range is null) return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
            content.Headers.ContentRange = new ContentRangeHeaderValue(from, end, WrongSize.Contains(host) ? file.Length + 1 : file.Length);
            return new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = content };
        }
    }

    // Sends its bytes at a speed, and breaks off after a limit.
    private sealed class PacedStream(byte[] data, int? limit, int? speed, Action closed) : Stream
    {
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private int _at;
        private bool _closed;
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_at == data.Length) return 0;
            if (limit is { } most && _at >= most) throw new IOException("The connection was reset.");
            int n = Math.Min(buffer.Length, (limit ?? data.Length) - _at);
            if (speed is { } rate)
            {
                int due;
                while ((due = (int)Math.Min(data.Length, _clock.Elapsed.TotalSeconds * rate) - _at) <= 0) await Task.Delay(5, cancellationToken);
                n = Math.Min(n, due);
            }
            data.AsSpan(_at, n).CopyTo(buffer.Span); _at += n;
            return n;
        }
        protected override void Dispose(bool disposing) { if (!_closed) { _closed = true; closed(); } base.Dispose(disposing); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _at; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
