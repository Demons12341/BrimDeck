using System.Net;
using System.Text;
using BrimDeck.Core;

internal static class MuseUsageTests
{
    private const string FirstId = "00aa11bb22cc33dd44ee55ff66aa77bb88cc99dd";
    private const string NewId = "7f00aa11bb22cc33dd44ee55ff66aa77bb88cc99dd";

    private static string Answer(string usage, string more = "") =>
        "0:{\"a\":\"$@1\",\"f\":\"\",\"b\":\"x\"}\n1:{\"success\":true,\"subscription\":{\"tier\":{\"name\":\"Muse Plus\",\"isPaid\":true},\"usage\":" + usage + more + "}}\n";
    private static readonly string Metered = Answer("""{"state":"METERED","percentUsed":6,"resetsAt":1798300800,"quotaStatus":"SUFFICIENT"}""",
        ""","usageRowValueLabel":"6% used (470M tokens left)","topupBalance":300,"topupTotal":1000,"topupRowValueLabel":"7.5K tokens left" """);

    public static async Task Run(string root, Action<string, bool> check)
    {
        var previousLanguage = Loc.Language;
        Loc.Use(Loc.Chinese);
        try
        {
            Parsing(check);
            await Requests(check);
            await Service(root, check);
        }
        finally { Loc.Use(previousLanguage); }
    }

    private static void Parsing(Action<string, bool> check)
    {
        var full = MuseUsage.Parse(Metered);
        // No share, no tokens left, and bought tokens Muse itself would not show: no label, or nothing bought.
        var bare = MuseUsage.Parse(Answer("""{"state":"METERED","percentUsed":null,"resetsAt":null}""", ""","topupBalance":5,"topupTotal":10,"topupRowValueLabel":" " """));
        var none = MuseUsage.Parse(Answer("""{"state":"UNKNOWN"}""", ""","topupBalance":0,"topupTotal":0,"topupRowValueLabel":"0 tokens" """));
        var unlimited = MuseUsage.Parse(Answer("""{"state":"UNLIMITED"}"""));
        var over = MuseUsage.Parse(Answer("""{"state":"METERED","percentUsed":130}""", ""","topupBalance":-1,"topupTotal":10,"topupRowValueLabel":"0 tokens left" """));
        bool Invalid(string answer) { try { MuseUsage.Parse(answer); return false; } catch (InvalidDataException) { return true; } }
        check("Muse parses the weekly share, reset, plan, tokens left and additional tokens",
            full is { Plan: "Muse Plus", UsedUp: false, Metrics.Count: 2 }
            && full.Metrics[0] is { Kind: MetricKind.Percent, Percent: 6, Window: 10080, LeftText: "剩余 470M Token" } weekly && weekly.ResetAt == DateTimeOffset.FromUnixTimeSeconds(1798300800)
            && full.Metrics[1] is { Kind: MetricKind.Count, Total: 25000, Used: 17500 });
        check("Muse leaves out figures that were not returned, clamps shares, and refuses an unknown answer",
            bare.Metrics.Single() is { Percent: 0, LeftText: "", ResetAt: null } && none.Metrics.Count == 0
            && unlimited.Metrics.Single() is { Unlimited: true } && !unlimited.UsedUp
            && over is { UsedUp: true, Metrics.Count: 2 } && over.Metrics[0].Percent == 100 && over.Metrics[1].Used == 250
            && Invalid("") && Invalid("0:{\"a\":\n1:{\"success\":false}\n"));
    }

    private static async Task Requests(Action<string, bool> check)
    {
        var session = new MuseUsage.Session("sid=secret", "Agent/1", FirstId);
        check("Muse session is redacted, survives saving, and needs cookies",
            !session.ToString().Contains("secret") && MuseUsage.Session.Parse(session.Serialize()) == session
            && MuseUsage.Session.Parse("""{"cookie":"","action":"x"}""") is null && MuseUsage.Session.Parse("not json") is null);

        var site = new Site { Id = NewId };
        using var http = new HttpClient(site);
        var found = await MuseUsage.FindActionAsync(http, session, default);
        var (_, kept) = await MuseUsage.ReadAsync(http, found, default);
        check("Muse finds the function in nested scripts, sends cookies only with the page, and keeps renewed cookies",
            found.Action == NewId && site.ScriptsWithCookies == 0 && site.Scripts == 2 && kept.Cookie.Contains("sid=renewed") && !kept.Cookie.Contains("secret"));

        async Task<string> Failure(HttpStatusCode status, bool loggedOut = false)
        {
            using var client = new HttpClient(new Stub(_ =>
            {
                var response = new HttpResponseMessage(status) { Content = new StringContent("<html>") };
                if (loggedOut) response.Headers.TryAddWithoutValidation("x-matched-path", "/oidc/logged-out");
                return response;
            }));
            try { await MuseUsage.ReadAsync(client, session, default); return ""; } catch (Exception ex) { return ex.GetType().Name; }
        }
        check("Muse tells a signed-out answer, a stale function and a rate limit apart",
            await Failure(HttpStatusCode.OK, loggedOut: true) == nameof(MuseUsage.RejectedException)
            && await Failure(HttpStatusCode.Redirect) == nameof(MuseUsage.RejectedException)
            && await Failure(HttpStatusCode.Unauthorized) == nameof(MuseUsage.RejectedException)
            && await Failure(HttpStatusCode.NotFound) == nameof(MuseUsage.StaleActionException)
            && await Failure(HttpStatusCode.TooManyRequests) == nameof(RateLimitedException)
            && await Failure(HttpStatusCode.OK) == nameof(InvalidDataException));
    }

    private static async Task Service(string root, Action<string, bool> check)
    {
        var now = new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
        var site = new Site { Id = FirstId };
        using var http = new HttpClient(site);
        var desktop = new FakeDesktop();
        using var service = new UsageService(desktop, DataLocations.Resolve(root, root, root, null, null), http, () => now);
        var settings = new DeckSettings { Apps = [new AppEntry { Id = ProviderId.Muse }] };
        async Task<ProviderSnapshot> Refresh() => (await service.RefreshAsync(settings)).Single(s => s.Id == ProviderId.Muse);

        var unsigned = await Refresh();
        check("Muse without a sign-in sends nothing", unsigned is { StatusLabel: "未连接", LiveQuota: false } && site.Pages + site.Reads == 0);

        desktop.Session = new MuseUsage.Session("sid=secret", "", FirstId).Serialize();
        var live = await Refresh();
        int pagesBefore = site.Pages;
        site.Id = NewId;
        var moved = await Refresh();
        check("Muse reads the allowance, and finds and keeps the new function after a release of the site",
            live is { LiveQuota: true, Plan: "Muse Plus", Metrics.Count: 2 } && pagesBefore == 0
            && moved is { LiveQuota: true, IsStale: false } && site.Pages == 1 && MuseUsage.Session.Parse(desktop.Session) is { Action: NewId });

        // The function is gone from the scripts: the site is searched once an hour, not with every refresh.
        site.Id = "";
        var lost = await Refresh();
        now = now.AddMinutes(59); await Refresh();
        int withinHour = site.Pages;
        now = now.AddMinutes(1); await Refresh();
        check("Muse keeps the last reading when the function cannot be found and searches again after an hour",
            lost is { IsStale: true, Metrics.Count: 2 } && withinHour == 2 && site.Pages == 3);

        site.SignedOut = true;
        var expired = await Refresh();
        check("Muse shows the last reading of an expired sign-in", expired is { StatusLabel: "登录已失效", IsStale: true, Metrics.Count: 2 });
    }

    // muse.ai with one server function, named in a script that only another script names. Id "" is a site without it.
    private sealed class Site : HttpMessageHandler
    {
        public string Id = "";
        public bool SignedOut;
        public int Pages, Reads, Scripts, ScriptsWithCookies;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
        {
            HttpResponseMessage Text(string body, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = new StringContent(body, Encoding.UTF8) };
            HttpResponseMessage answer;
            string path = request.RequestUri!.AbsolutePath;
            if (request.RequestUri.Host != MuseUsage.Host) answer = Text("", HttpStatusCode.NotFound);
            else if (path != "/")
            {
                Scripts++;
                if (request.Headers.Contains("Cookie")) ScriptsWithCookies++;
                answer = path == "/_next/static/chunks/main-1.js" ? Text("load(\"static/chunks/settings-2.js\")")
                    : Text(Id.Length > 0 ? $"let a=(0,r.createServerReference)(\"{Id}\",r.callServer,void 0,r.findSourceMapURL,\"fetchSubscriptionAction\")" : "let a=1");
            }
            else if (SignedOut) { answer = Text("<html>"); answer.Headers.TryAddWithoutValidation("x-matched-path", "/oidc/logged-out"); }
            else if (request.Method == HttpMethod.Get) { Pages++; answer = Text("<script src=\"/_next/static/chunks/main-1.js\"></script>"); }
            else
            {
                Reads++;
                answer = Id.Length > 0 && request.Headers.GetValues("Next-Action").Single() == Id ? Text(Metered) : Text("", HttpStatusCode.NotFound);
                answer.Headers.TryAddWithoutValidation("Set-Cookie", "sid=renewed; Path=/; Secure; HttpOnly");
            }
            return Task.FromResult(answer);
        }
    }
    private sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation) => Task.FromResult(respond(request));
    }
    private sealed class FakeDesktop : IDesktopSources
    {
        public string? Session;
        public string? ReadCursorToken(string database) => null;
        public Task<IReadOnlyList<LocalEndpoint>> FindAntigravityAsync(CancellationToken cancellation) => Task.FromResult<IReadOnlyList<LocalEndpoint>>([]);
        public string? ReadMuseSession(Guid login) => Session;
        public void SaveMuseSession(Guid login, string session) => Session = session;
    }
}
