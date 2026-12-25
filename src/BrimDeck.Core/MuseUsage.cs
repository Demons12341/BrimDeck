using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BrimDeck.Core;

// Muse (muse.ai), Meta's personal agent: the desktop app, the phone apps and the website share one account and one allowance. This is
// not Muse Code, Meta's coding agent for the terminal, whose subscription is separate. Muse works on a computer in the cloud and
// keeps no token records on this PC, so it is a quota-only source.
//
// Sign-in. BrimDeck signs in on muse.ai in a browser window of its own (Native.MuseAccount) and keeps the cookies muse.ai set there.
// They are sent to https://muse.ai only. The sign-in the desktop app keeps is not read.
//
// Quota. muse.ai has no address of its own for it: its settings page calls the site's server function "fetchSubscriptionAction", a
// POST to the page's address that names the function by an id in the Next-Action header. The id is written in the site's scripts and
// changes with some releases of the site; a stale one is refused with HTTP 400, 404 or 409 and is looked up again (FindActionAsync).
// The answer is a list of rows "<number>:<JSON>", one of which is { success: true, subscription }. In subscription:
//   - tier.name: the plan.
//   - usage: { state: METERED, UNLIMITED or UNKNOWN, percentUsed, resetsAt (Unix seconds) }.
//   - usageRowValueLabel: the text beside the bar, which may name what is left: "6% used (470M tokens left)".
//   - topupBalance and topupTotal: what is left of the tokens bought on top, and what was bought. One is worth 25 tokens, the factor
//     Muse's own interface uses. Muse shows them only with a topupRowValueLabel and a total above zero, and so does BrimDeck.
public static partial class MuseUsage
{
    public const string Origin = "https://muse.ai";
    public const string Host = "muse.ai";
    public const string ActionName = "fetchSubscriptionAction";
    private const int TokensPerUnit = 25;
    private const int WeekMinutes = 7 * 24 * 60;
    // A lookup reads at most this many scripts and characters, so a changed site cannot make it download without end.
    private const int MaximumScripts = 800;
    private const long MaximumCharacters = 200_000_000;
    private const int ScriptsAtOnce = 24;

    [GeneratedRegex(@"static/(?:immutable/)?chunks/[A-Za-z0-9_~.\-]+\.js")] private static partial Regex ScriptRegex();
    [GeneratedRegex("\"([0-9a-f]{40,64})\"[^\"]{0,200}\"" + ActionName + "\"")] private static partial Regex ActionRegex();
    [GeneratedRegex(@"^[0-9a-f]+:(\{.*\})\s*$")] private static partial Regex RowRegex();
    [GeneratedRegex(@"(\d[\d.,]*\s?[KMBT]?)\s+tokens?\s+left", RegexOptions.IgnoreCase)] private static partial Regex TokensLeftRegex();

    // What BrimDeck keeps of a sign-in (encrypted, IDesktopSources.ReadMuseSession). Agent is the user agent of the browser that signed
    // in, and Action the id found last. Never shown or logged.
    public sealed record Session(string Cookie, string Agent = "", string Action = "")
    {
        public override string ToString() => nameof(Session);
        public string Serialize() => JsonSerializer.Serialize(new { cookie = Cookie, agent = Agent, action = Action });
        public static Session? Parse(string? json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            try
            {
                using var doc = JsonDocument.Parse(json);
                var session = new Session(doc.RootElement.Get("cookie").Text(), doc.RootElement.Get("agent").Text(), doc.RootElement.Get("action").Text());
                return session.Cookie.Length > 0 ? session : null;
            }
            catch (JsonException) { return null; }
        }
    }

    // muse.ai refused the sign-in.
    public sealed class RejectedException() : Exception("Sign-in rejected");
    // The site no longer knows the id of the server function.
    public sealed class StaleActionException() : Exception("Unknown server function");

    public sealed record Reading(List<UsageMetric> Metrics, string Plan)
    {
        public bool UsedUp => Metrics.Count > 0 && Metrics.All(metric => !metric.Unlimited && metric.UsedPercent >= 100);
    }

    // Each row's sign-in sends its own cookies, so the client keeps none; and a redirect must not carry them to another site.
    public static HttpClient CreateClient() => new(new HttpClientHandler
    { AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(20) };

    private static HttpRequestMessage Request(HttpMethod method, string path, Session session, bool signedIn)
    {
        var request = new HttpRequestMessage(method, Origin + path);
        if (signedIn) request.Headers.TryAddWithoutValidation("Cookie", session.Cookie);
        if (session.Agent.Length > 0) request.Headers.TryAddWithoutValidation("User-Agent", session.Agent);
        // The tokens left are read from an English text.
        request.Headers.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.9");
        return request;
    }

    // muse.ai answers a missing or expired sign-in with its public page and status 200 (X-Matched-Path names it), or sends the browser
    // to its sign-in page.
    private static void CheckSignedIn(HttpResponseMessage response)
    {
        bool challenge = response.Headers.TryGetValues("cf-mitigated", out var mitigated) && mitigated.Contains("challenge");
        bool loggedOut = response.Headers.TryGetValues("x-matched-path", out var matched) && matched.Any(path => path.Contains("logged-out", StringComparison.Ordinal));
        if (loggedOut || (int)response.StatusCode is >= 300 and < 400
            || response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden && !challenge) throw new RejectedException();
    }

    private static Session Renewed(Session session, HttpResponseMessage response) =>
        MiMoUsage.Merge(session.Cookie, MiMoUsage.SetCookies(response)) is { Length: > 0 } cookie ? session with { Cookie = cookie } : session;

    // Reads the quota with the id the session holds. The session returned has the cookies as muse.ai left them and has to be kept.
    public static async Task<(Reading Reading, Session Session)> ReadAsync(HttpClient http, Session session, CancellationToken cancellation)
    {
        if (session.Action.Length == 0) throw new StaleActionException();
        using var request = Request(HttpMethod.Post, "/", session, signedIn: true);
        request.Headers.TryAddWithoutValidation("Accept", "text/x-component");
        request.Headers.TryAddWithoutValidation("Origin", Origin);
        // As the site's own page sends it.
        request.Headers.TryAddWithoutValidation("Sec-Fetch-Site", "same-origin");
        request.Headers.TryAddWithoutValidation("Sec-Fetch-Mode", "cors");
        request.Headers.TryAddWithoutValidation("Sec-Fetch-Dest", "empty");
        request.Headers.TryAddWithoutValidation("Next-Action", session.Action);
        request.Content = new StringContent("[{}]", Encoding.UTF8, "text/plain");
        using var response = await http.SendAsync(request, cancellation);
        CheckSignedIn(response);
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound or HttpStatusCode.Conflict) throw new StaleActionException();
        if (response.StatusCode == HttpStatusCode.TooManyRequests) throw RateLimitedException.From(response);
        response.EnsureSuccessStatusCode();
        return (Parse(await response.Content.ReadAsStringAsync(cancellation)), Renewed(session, response));
    }

    // The signed-in page, and the session with the cookies as muse.ai left them. RejectedException when nobody is signed in.
    private static async Task<(string Page, Session Session)> PageAsync(HttpClient http, Session session, CancellationToken cancellation)
    {
        using var request = Request(HttpMethod.Get, "/", session, signedIn: true);
        request.Headers.TryAddWithoutValidation("Accept", "text/html");
        using var response = await http.SendAsync(request, cancellation);
        CheckSignedIn(response);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadAsStringAsync(cancellation), Renewed(session, response));
    }

    // Asks muse.ai whether the session is signed in, without looking for the quota.
    public static async Task<Session> CheckAsync(HttpClient http, Session session, CancellationToken cancellation) =>
        (await PageAsync(http, session, cancellation)).Session;

    // Finds the id of the server function in the site's scripts: those the signed-in page names, then those named in them, as the
    // settings are loaded only when opened. The scripts are public and asked for without the cookies. There can be hundreds, so many
    // are read at once, a slow one holds up none of the others, and the first with the id ends the search.
    public static async Task<Session> FindActionAsync(HttpClient http, Session session, CancellationToken cancellation)
    {
        (var page, session) = await PageAsync(http, session, cancellation);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var waiting = new Queue<string>();
        void Add(string text) { foreach (Match match in ScriptRegex().Matches(text)) if (seen.Add(match.Value)) waiting.Enqueue(match.Value); }
        Add(page);
        using var search = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        var reading = new HashSet<Task<string>>();
        long characters = 0;
        int read = 0;
        try
        {
            while (true)
            {
                while (reading.Count < ScriptsAtOnce && waiting.Count > 0 && read < MaximumScripts && characters < MaximumCharacters)
                {
                    reading.Add(ScriptAsync(http, session, waiting.Dequeue(), search.Token));
                    read++;
                }
                if (reading.Count == 0) throw new InvalidDataException();
                var done = await Task.WhenAny(reading);
                reading.Remove(done);
                var script = await done;
                if (ActionRegex().Match(script) is { Success: true } found) return session with { Action = found.Groups[1].Value };
                characters += script.Length;
                Add(script);
            }
        }
        finally { search.Cancel(); }
    }

    // "" for a script that cannot be read; the function may be in another.
    private static async Task<string> ScriptAsync(HttpClient http, Session session, string path, CancellationToken cancellation)
    {
        try
        {
            using var request = Request(HttpMethod.Get, "/_next/" + path, session, signedIn: false);
            using var response = await http.SendAsync(request, cancellation);
            return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(cancellation) : "";
        }
        catch (HttpRequestException) { return ""; }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { return ""; }
    }

    public static Reading Parse(string answer)
    {
        foreach (var line in answer.Split('\n'))
        {
            if (RowRegex().Match(line) is not { Success: true } row) continue;
            JsonDocument doc;
            try { doc = JsonDocument.Parse(row.Groups[1].Value); }
            catch (JsonException) { continue; }
            using (doc)
                if (doc.RootElement.Get("success").ValueKind == JsonValueKind.True && doc.RootElement.Get("subscription") is { ValueKind: JsonValueKind.Object } subscription)
                    return ParseSubscription(subscription);
        }
        throw new InvalidDataException();
    }

    private static Reading ParseSubscription(JsonElement subscription)
    {
        var metrics = new List<UsageMetric>();
        var usage = subscription.Get("usage");
        DateTimeOffset? reset = usage.Get("resetsAt").Number() is > 0 and < 100_000_000_000 and var seconds ? DateTimeOffset.FromUnixTimeSeconds((long)seconds) : null;
        switch (usage.Get("state").Text())
        {
            case "METERED":
                // Muse shows a metered allowance without a share as 0% used.
                metrics.Add(new(MetricKind.Percent, "每周额度")
                {
                    Id = "weekly", Window = WeekMinutes, Percent = Math.Clamp(usage.Get("percentUsed").Number() ?? 0, 0, 100), ResetAt = reset,
                    LeftText = TokensLeftRegex().Match(subscription.Get("usageRowValueLabel").Text()) is { Success: true } left
                        ? Loc.T($"剩余 {left.Groups[1].Value} Token", $"{left.Groups[1].Value} tokens left") : ""
                });
                break;
            case "UNLIMITED":
                metrics.Add(new(MetricKind.Percent, "每周额度") { Id = "weekly", Window = WeekMinutes, Percent = 0, Unlimited = true, ResetAt = reset });
                break;
        }
        if (subscription.Get("topupRowValueLabel").Text().Trim().Length > 0
            && subscription.Get("topupTotal").Number() is > 0 and < 1e15 and var total && subscription.Get("topupBalance").Number() is { } balance)
        {
            decimal bought = (decimal)total * TokensPerUnit, kept = (decimal)Math.Clamp(balance, 0, total) * TokensPerUnit;
            metrics.Add(new(MetricKind.Count, "额外 Token") { Id = "topup", Total = bought, Used = bought - kept, Unit = "令牌" });
        }
        return new(metrics, subscription.Get("tier").Get("name").Text().Trim());
    }
}
