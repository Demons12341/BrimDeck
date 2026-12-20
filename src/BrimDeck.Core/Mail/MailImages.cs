using System.Net;
using System.Net.Sockets;

namespace BrimDeck.Core.Mail;

// Image addresses come from untrusted mail. Direct connections use only checked addresses.
// Never forward cookies or credentials, or follow redirects supplied by an image host.
public static class MailImages
{
    private const int MaxBytes = 2 << 20;
    private static readonly HttpClient Client = CreateClient(null);

    private static HttpClient CreateClient(Uri? proxy) => new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false, UseProxy = proxy != null,
        Proxy = proxy == null ? null : new WebProxy(proxy), ConnectCallback = proxy == null ? ConnectAsync : null,
        MaxConnectionsPerServer = 4, PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    }) { MaxResponseContentBufferSize = MaxBytes, Timeout = TimeSpan.FromSeconds(6) };

    public static Uri? RemoteUri(string source)
        => source.Length <= 8192 && Uri.TryCreate(source, UriKind.Absolute, out var uri)
            && uri.Scheme is "https" or "http" && uri.IsDefaultPort && uri.UserInfo.Length == 0 && !uri.IsLoopback
            && (uri.HostNameType == UriHostNameType.Dns || IPAddress.TryParse(uri.IdnHost, out var ip) && Public(ip))
            ? uri : null;

    private static readonly System.Net.IPNetwork[] Reserved =
    [
        .. new[] { "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16",
            "172.16.0.0/12", "192.0.0.0/24", "192.0.2.0/24", "192.88.99.0/24", "192.168.0.0/16",
            "198.18.0.0/15", "198.51.100.0/24", "203.0.113.0/24", "224.0.0.0/3",
            "2001::/23", "2001:db8::/32", "2002::/16", "3fff::/20" }.Select(System.Net.IPNetwork.Parse)
    ];
    private static readonly System.Net.IPNetwork GlobalV6 = System.Net.IPNetwork.Parse("2000::/3");
    private static readonly System.Net.IPNetwork Synthetic = System.Net.IPNetwork.Parse("198.18.0.0/15");

    // Local proxy clients can return synthetic DNS addresses. Only pass the original HTTPS hostname
    // through the user's configured proxy. Never connect to the synthetic address itself.
    private static async Task<HttpClient?> ProxyClientAsync(Uri uri, CancellationToken stop)
    {
        if (uri.Scheme != "https" || uri.HostNameType != UriHostNameType.Dns || !uri.IdnHost.Contains('.')
            || HttpClient.DefaultProxy.IsBypassed(uri) || HttpClient.DefaultProxy.GetProxy(uri) is not { } proxy
            || proxy == uri || proxy.UserInfo.Length != 0) return null;
        var addresses = await Dns.GetHostAddressesAsync(uri.IdnHost, stop).ConfigureAwait(false);
        if (addresses.Length == 0 || addresses.Any(ip => !Public(ip) && !(proxy.IsLoopback && Synthetic.Contains(ip))))
            return null;
        return ProxyClients.GetOrAdd(proxy, CreateClient);
    }
    // One client for each proxy address, kept: a mail's pictures share its connections instead of opening one each.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Uri, HttpClient> ProxyClients = new();

    internal static bool Public(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily == AddressFamily.InterNetworkV6 && !GlobalV6.Contains(address)) return false;
        return !Reserved.Any(range => range.Contains(address));
    }

    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken stop)
    {
        var endpoint = context.DnsEndPoint;
        var addresses = await Dns.GetHostAddressesAsync(endpoint.Host, stop).ConfigureAwait(false);
        var allowed = addresses.Where(Public).ToArray();
        if (allowed.Length == 0) throw new HttpRequestException();
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(allowed, endpoint.Port, stop).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch { socket.Dispose(); throw; }
    }

    // Bounded batches so a long newsletter cannot keep downloading indefinitely.
    public static async Task LoadAsync(IEnumerable<string> sources, Func<string, byte[], Task> display, CancellationToken stop,
        HttpClient? client = null)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop);
        deadline.CancelAfter(TimeSpan.FromSeconds(12));
        int remaining = 8 << 20;
        foreach (var batch in sources.Distinct().Where(s => RemoteUri(s) != null).Take(30).Chunk(4))
        {
            if (deadline.IsCancellationRequested) break;
            var results = await Task.WhenAll(batch.Select(s => ReadAsync(client, s, deadline.Token)));
            for (int i = 0; i < results.Length; i++)
            {
                if (stop.IsCancellationRequested) return;
                if (results[i] is not { } bytes || bytes.Length > remaining) continue;
                remaining -= bytes.Length;
                await display(batch[i], bytes);
            }
            if (remaining == 0) break;
        }
    }

    private static async Task<byte[]?> ReadAsync(HttpClient? client, string source, CancellationToken stop)
    {
        try
        {
            var uri = new Uri(source);
            var proxy = client == null ? await ProxyClientAsync(uri, stop).ConfigureAwait(false) : null;
            using var response = await (client ?? proxy ?? Client).GetAsync(uri, stop).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            string? type = response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant();
            if (type is not (null or "application/octet-stream" or "image/png" or "image/jpeg" or "image/gif" or "image/webp" or "image/bmp")) return null;
            var bytes = await response.Content.ReadAsByteArrayAsync(stop).ConfigureAwait(false);
            return bytes.Length <= MaxBytes && IsBitmap(bytes) ? bytes : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or SocketException
            or NotSupportedException or ArgumentException) { return null; }
    }

    // Some mail CDNs serve PNGs as application/octet-stream. Check the actual format before WIC
    // attempts to decode it, including when the server supplied an image media type.
    private static bool IsBitmap(ReadOnlySpan<byte> bytes) =>
        bytes is [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, ..] or [0xff, 0xd8, 0xff, ..]
        || bytes.StartsWith("GIF87a"u8) || bytes.StartsWith("GIF89a"u8) || bytes.StartsWith("BM"u8)
        || bytes.Length >= 12 && bytes.StartsWith("RIFF"u8) && bytes[8..].StartsWith("WEBP"u8);
}
