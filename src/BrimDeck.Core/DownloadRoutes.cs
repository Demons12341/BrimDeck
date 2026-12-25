using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;

namespace BrimDeck.Core;

// One way to a file on GitHub: GitHub itself or a mirror. Id is what the settings keep.
public sealed record DownloadRoute(string Id, string Name, Func<Uri, Uri> Address);

// gh-proxy (gh-proxy.org) fetches a public GitHub URL on the caller's behalf: the mirror address is its host followed by
// the full GitHub URL. A mirror could serve any bytes, so only files whose size and SHA-256 were read from GitHub directly
// may be downloaded through one.
public static class GitHubMirrors
{
    public const string GitHub = "github";
    public static readonly string[] Hosts = ["v4.gh-proxy.org", "cdn.gh-proxy.org", "v6.gh-proxy.org", "axisnow.gh-proxy.org"];

    public static IReadOnlyList<DownloadRoute> Routes { get; } = [new(GitHub, "GitHub", direct => direct),
        .. Hosts.Select(host => new DownloadRoute(host, "gh-proxy " + host[..host.IndexOf('.')], direct => new Uri("https://" + host + "/" + direct.AbsoluteUri)))];
}

// How routes are measured and when a download leaves one for another.
public sealed record RouteTiming
{
    // A test receives this much of the file, for this long after its first byte. A route that sends nothing within TestWait counts
    // as unreachable; the mirrors may take several seconds to begin and are fast then.
    public int TestBytes { get; init; } = 2 * 1024 * 1024;
    public TimeSpan TestTime { get; init; } = TimeSpan.FromSeconds(2);
    public TimeSpan TestWait { get; init; } = TimeSpan.FromSeconds(12);
    // A download chosen automatically looks for a faster route once it has stayed below SlowBelow (bytes per second) for SlowFor,
    // and moves to one that is at least Faster times as fast. It looks again no sooner than LookAgainAfter, at most MaxLooks times.
    public double SlowBelow { get; init; } = 1024 * 1024;
    public TimeSpan SlowFor { get; init; } = TimeSpan.FromSeconds(5);
    public double Faster { get; init; } = 1.5;
    public TimeSpan LookAgainAfter { get; init; } = TimeSpan.FromMinutes(1);
    public int MaxLooks { get; init; } = 3;
    // How often the transfer is reported, and the time its speed is averaged over.
    public TimeSpan Tick { get; init; } = TimeSpan.FromSeconds(1);
    public TimeSpan SpeedOver { get; init; } = TimeSpan.FromSeconds(3);
}

// A route's last measurement; no speed means that it could not be reached or offered another file.
public sealed record RouteSpeed(double? BytesPerSecond, DateTimeOffset At);

// The routes a file can be downloaded by and how fast each was when last tested. One route is tested at a time: tested together
// they share the connection, and each looks slower than it is.
public sealed class DownloadRoutes(HttpClient http, IReadOnlyList<DownloadRoute> routes, RouteTiming? timing = null)
{
    private readonly ConcurrentDictionary<string, RouteSpeed> _speeds = new();
    private readonly SemaphoreSlim _one = new(1);
    private volatile string? _testing;

    public IReadOnlyList<DownloadRoute> All => routes;
    public RouteTiming Timing { get; } = timing ?? new();
    // The route being tested. Changed is raised, from any thread, when a test begins or ends.
    public string? Testing => _testing;
    public event Action? Changed;

    public DownloadRoute? Find(string? id) => routes.FirstOrDefault(route => route.Id == id);
    public RouteSpeed? SpeedOf(string id) => _speeds.GetValueOrDefault(id);
    public void Forget() { _speeds.Clear(); Changed?.Invoke(); }

    // The route's speed in bytes per second, or null when it cannot be used. A speed younger than fresh is not measured again; a
    // route that could not be used is asked again each time.
    public async Task<double?> MeasureAsync(DownloadRoute route, Uri direct, long size, TimeSpan fresh, CancellationToken cancellation)
    {
        await _one.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            if (SpeedOf(route.Id) is { BytesPerSecond: { } known } last && DateTimeOffset.UtcNow - last.At < fresh) return known;
            _testing = route.Id; Changed?.Invoke();
            var speed = await TestAsync(route.Address(direct), size, cancellation).ConfigureAwait(false);
            _speeds[route.Id] = new(speed, DateTimeOffset.UtcNow);
            return speed;
        }
        finally { _testing = null; _one.Release(); Changed?.Invoke(); }
    }

    // Counted from the first bytes on: the time a route takes to answer says little about how fast a large file arrives.
    private async Task<double?> TestAsync(Uri uri, long size, CancellationToken cancellation)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(Timing.TestWait);
        var watch = Stopwatch.StartNew();
        long first = 0, rest = 0; var answered = TimeSpan.Zero;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            long wanted = Math.Min(Timing.TestBytes, size);
            request.Headers.Range = new RangeHeaderValue(0, wanted - 1);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            // A partial answer names the whole length in Content-Range; a server that ignores the range sends the whole file.
            var announced = response.Content.Headers.ContentRange?.Length ?? (response.StatusCode == HttpStatusCode.PartialContent ? null : response.Content.Headers.ContentLength);
            if (announced is { } length && length != size) return null;
            await using var body = await response.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
            var buffer = new byte[16384];
            first = await body.ReadAsync(buffer, limit.Token).ConfigureAwait(false);
            if (first == 0) return null;
            answered = watch.Elapsed; limit.CancelAfter(Timing.TestTime);
            int read;
            while (first + rest < wanted && (read = await body.ReadAsync(buffer, limit.Token).ConfigureAwait(false)) > 0) rest += read;
            if (first + rest < wanted) return null;
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested && first > 0) { }
        catch (Exception ex) when (ex is HttpRequestException or IOException || ex is OperationCanceledException && !cancellation.IsCancellationRequested) { return null; }
        var receiving = (watch.Elapsed - answered).TotalSeconds;
        return rest > 0 && receiving > 0 ? rest / receiving : first / watch.Elapsed.TotalSeconds;
    }
}
