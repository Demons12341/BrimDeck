using System.Net;
using System.Text;
using System.Text.Json;
using BrimDeck.Core;

internal static class DoubaoQuotaUsageTests
{
    private const string CombinedSummaryJson = """
    {"code":0,"data":{
      "member_info":{"hasActiveSubscription":true,"hasEnterpriseSubscription":true,"enterprise_type":2,"plan_name":"Pro"},
      "window_limit_section":{"window_limit_groups":[{"feature_group":"chat","feature_group_name":"对话与深度思考","window_limits":[
        {"window_type":1,"used_percent":0,"less_than_one_percent":true,"end_time":1796000000},
        {"window_type":2,"used_percent":42.5,"end_time":1796500000}]}]},
      "enterprise_window_limit_section":{"window_limit_groups":[{"feature_group":"ent_pool","feature_group_name":"团队算力池","window_limits":[{"window_type":4,"item_type":1,"used_percent":65.0,"end_time":1798000000}]}]},
      "enterprise_package_entitlement_groups":[{"feature_group":"ent_pool","entitlements":[
        {"display":{"title":"高级推理"},"total_used_percent":24,"used_amount":120,"total_amount":500},
        {"display":{"title":"文档协作"},"total_used_percent":50,"used_amount":50,"total_amount":100}]}],
      "quota_package_section":{"window_limit_groups":[{"feature_group_name":"生图加油包","window_limits":[{"window_type":3,"used_amount":30,"total_amount":100,"end_time":1799000000}]}]},
      "incentive_quota_section":{"window_limit_groups":[{"feature_group_name":"邀请福利","window_limits":[{"window_type":3,"used_percent":15,"end_time":1799500000}]}]}}}
    """;
    private const string ExemptionSummaryJson = """{"code":0,"data":{"member_info":{"hasActiveSubscription":false,"hasEnterpriseSubscription":true,"enterprise_type":1},"enterprise_window_limit_section":{"window_limit_groups":[{"window_limits":[{"window_type":1,"used_percent":10,"exemption":{"active":true,"end_time":1796000000}}]}]}}}""";
    private const string FreeSummaryJson = """{"code":0,"data":{"member_info":{"hasActiveSubscription":false,"hasEnterpriseSubscription":false}}}""";

    public static async Task Run(string root, Action<string, bool> check)
    {
        var previousLanguage = Loc.Language;
        Loc.Use(Loc.Chinese);
        try
        {
            // Session security, CRLF injection guard, CSRF header, and Doubao vs Dola endpoint routing.
            var session = new DoubaoQuotaUsage.Session(new() { ["sessionid"] = "sess-secret-123", ["passport_csrf_token_default"] = "csrf-fallback-1", ["bad"] = "line1\r\nEvil: 1" }, "user-42");
            var parsed = DoubaoQuotaUsage.Session.Parse(session.Serialize());
            using var cnReq = DoubaoQuotaUsage.BuildRequest(DoubaoQuotaUsage.China, DoubaoQuotaUsage.SummaryPath, parsed!);
            using var intlReq = DoubaoQuotaUsage.BuildRequest(DoubaoQuotaUsage.International, DoubaoQuotaUsage.International.QuotaPath, parsed!);
            check("Doubao/Dola session redacts secrets, strips CRLF cookies, rejects missing auth, and routes summary vs overview with CSRF",
                !session.ToString().Contains("sess-secret-123", StringComparison.Ordinal)
                && parsed is { Account: "user-42" } && parsed.CookieHeader().Contains("sessionid=sess-secret-123") && !parsed.CookieHeader().Contains("Evil")
                && DoubaoQuotaUsage.Session.Parse("""{"Cookies":{"ttwid":"abc"}}""") is null
                && cnReq.RequestUri!.AbsoluteUri == "https://www.doubao.com/alice/commerce/sale/subscription/quota/summary/"
                && cnReq.Headers.GetValues("x-csrf-token").First() == "csrf-fallback-1"
                && intlReq.RequestUri!.AbsoluteUri == "https://www.dola.com/alice/commerce/sale/subscription/overview/");

            // ParseSummary: combined personal/enterprise/packs, exemption unlimited, free account, and auth error codes.
            DoubaoQuotaUsage.Reading Parse(string json) { using var d = JsonDocument.Parse(json); return DoubaoQuotaUsage.ParseSummary(d.RootElement); }
            bool ThrowsRejected(string json) { try { Parse(json); return false; } catch (DoubaoQuotaUsage.RejectedException) { return true; } }
            var combined = Parse(CombinedSummaryJson);
            var monthlyOnly = Parse("""{"code":0,"data":{"member_info":{"hasActiveSubscription":true,"plan_name":"Pro"},"window_limit_section":{"window_limit_groups":[{"feature_group":"chat","feature_group_name":"对话与深度思考","window_limits":[{"window_type":4,"used_percent":30,"end_time":1798000000}]}]}}}""");
            var exempt = Parse(ExemptionSummaryJson);
            var free = Parse(FreeSummaryJson);
            check("Doubao ParseSummary parses combined windows/drill-down/packs/rewards, unlimited exemption, free tier, and auth-error codes",
                combined.Metrics[0] is { Percent: 0.5, Window: 300, Start: null }
                && combined.Metrics.Single(m => m is { Kind: MetricKind.Count, Used: 120, Total: 500 }).Start is null
                && combined.Metrics.Single(m => m is { Kind: MetricKind.Count, Used: 30, Total: 100 }).Start is null
                && combined.Metrics.Single(m => m.Percent == 15).Start is null
                && monthlyOnly.Metrics.Single() is { Percent: 30, Window: null } m1 && m1.ResetAt == DateTimeOffset.FromUnixTimeSeconds(1798000000) && m1.Start == m1.ResetAt!.Value.AddMonths(-1)
                && exempt.Metrics.Single() is { Unlimited: true, Percent: 0 }
                && free is { FreeWithoutQuota: true, Metrics.Count: 0 }
                && ThrowsRejected("""{"data":null,"code":710012001,"msg":"Session expired."}""")
                && ThrowsRejected("""{"code":10001,"msg":"not login"}"""));

            // UsageService end-to-end: unsigned, Doubao live, 401 stale retention, and Dola free overview.
            var now = new DateTimeOffset(2026, 11, 21, 18, 0, 0, TimeSpan.FromHours(8));
            var status = HttpStatusCode.OK; var body = CombinedSummaryJson; string lastHost = "", lastPath = "";
            using var http = new HttpClient(new StubHandler(req => { lastHost = req.RequestUri!.Host; lastPath = req.RequestUri.AbsolutePath; return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") }; }));
            var desktop = new FakeDesktop();
            using var service = new UsageService(desktop, DataLocations.Resolve(root, root, root, null, null), http, () => now);
            var settings = new DeckSettings { Apps = [new AppEntry { Id = ProviderId.Doubao }, new AppEntry { Id = ProviderId.Dola }] };

            var initial = await service.RefreshAsync(settings);
            bool unsignedZeroNet = lastHost == "" && initial.Where(s => s.Id is ProviderId.Doubao or ProviderId.Dola).Count(s => !s.LiveQuota && s.Metrics.Count == 0) == 2;
            desktop.Sessions[ProviderId.Doubao] = parsed!.Serialize();
            var old = new DeckSettings { Apps = [new() { Id = ProviderId.Doubao }, new() { Id = ProviderId.Doubao }] };
            var oldReadings = await service.RefreshAsync(old);
            check("All duplicate Doubao rows retain the previous login on upgrade with one refresh",
                oldReadings.Count(s => s.Id == ProviderId.Doubao) == 1 && old.Apps.All(a => DashboardUsage.Quota(a, oldReadings).LiveQuota));
            var split = old.Copy();
            var row = split.Apps[1];
            row.LoginRevision = Guid.NewGuid();
            var signedOut = await service.RefreshAsync(split);
            check("Signing out one duplicate does not remove the other row's legacy session",
                !old.UnusedLogins(split).Any() && DashboardUsage.Quota(split.Apps[0], signedOut).LiveQuota
                && !DashboardUsage.Quota(row, signedOut).LiveQuota && DashboardUsage.Quota(row, oldReadings).Metrics.Count == 0);
            desktop.Rows[row.LoginKey] = new DoubaoQuotaUsage.Session(new() { ["sessionid"] = "second-account" }, "second").Serialize();
            bool expiredSecond = false;
            using var twoHttp = new HttpClient(new StubHandler(req =>
            {
                bool other = req.Headers.GetValues("Cookie").Single().Contains("second-account");
                return new HttpResponseMessage(other && expiredSecond ? HttpStatusCode.Unauthorized : HttpStatusCode.OK)
                { Content = new StringContent(other ? CombinedSummaryJson.Replace("42.5", "81.5") : CombinedSummaryJson) };
            }));
            using var two = new UsageService(desktop, DataLocations.Resolve(root, root, root, null, null), twoHttp, () => now);
            var pair = await two.RefreshAsync(split);
            bool Correct(IReadOnlyList<ProviderSnapshot> snapshots) =>
                DashboardUsage.Quota(row, snapshots).Metrics.Any(m => m.Percent == 81.5)
                && DashboardUsage.Quota(split.Apps[0], snapshots).Metrics.Any(m => m.Percent == 42.5);
            var last = new UsageLastSeen(Path.Combine(root, "doubao-last.json"), () => now);
            last.Save(pair, split);
            var reloaded = last.Load(split);
            expiredSecond = true;
            var stale = await two.RefreshAsync(split);
            check("Doubao row cookies, stale readings, restart cache and partial refresh stay isolated",
                Correct(pair) && Correct(reloaded) && Correct(stale)
                && DashboardUsage.Quota(row, stale).IsStale && !DashboardUsage.Quota(split.Apps[0], stale).IsStale
                && Correct(UsageLastSeen.Overlay([DashboardUsage.Quota(row, stale)], reloaded)));
            var removed = split.Copy();
            removed.Apps.RemoveAt(0);
            check("Only the last user of an upgraded login releases it and the remaining cache is independent",
                split.UnusedLogins(removed).Single().LoginKey == Guid.Empty && last.Load(removed).Single().LoginKey == row.LoginKey);
            desktop.Sessions[ProviderId.Dola] = parsed!.Serialize();
            var doubaoLive = (await service.RefreshAsync(settings)).Single(s => s.Id == ProviderId.Doubao);
            status = HttpStatusCode.Unauthorized;
            var stale401 = (await service.RefreshAsync(new DeckSettings { Apps = [new AppEntry { Id = ProviderId.Doubao }] })).Single(s => s.Id == ProviderId.Doubao);
            status = HttpStatusCode.OK; body = FreeSummaryJson;
            var freeDola = (await service.RefreshAsync(new DeckSettings { Apps = [new AppEntry { Id = ProviderId.Dola }] })).Single(s => s.Id == ProviderId.Dola);
            check("Doubao and Dola service skips unsigned HTTP, reads live quotas, retains stale on 401, and reports free Dola overview",
                unsignedZeroNet && doubaoLive is { LiveQuota: true, IsStale: false, Metrics.Count: 6 }
                && stale401 is { StatusLabel: "登录已失效", IsStale: true, Metrics.Count: 6 }
                && lastHost == "www.dola.com" && lastPath == DoubaoQuotaUsage.OverviewPath && freeDola.StatusLabel == "无额度");
        }
        finally { Loc.Use(previousLanguage); }
    }

    private sealed class FakeDesktop : IDesktopSources
    {
        public Dictionary<Guid, string> Rows { get; } = [];
        public Dictionary<ProviderId, string> Sessions { get; } = [];
        public string? ReadCursorToken(string database) => null;
        public Task<IReadOnlyList<LocalEndpoint>> FindAntigravityAsync(CancellationToken cancellation) => Task.FromResult<IReadOnlyList<LocalEndpoint>>([]);
        public string? ReadDoubaoQuotaSession(ProviderId id, Guid login) => login == Guid.Empty ? Sessions.GetValueOrDefault(id) : Rows.GetValueOrDefault(login);
    }
    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(respond(request));
    }
}
