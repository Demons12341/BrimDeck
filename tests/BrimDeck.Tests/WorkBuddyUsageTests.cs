using System.Net;
using System.Text.Json;
using BrimDeck.Core;

static class WorkBuddyUsageTests
{
    private const string TrialSummary = """
        {"code":0,"msg":"OK","data":{"Packages":[{"PackageCode":"TCACA_code_008_cfWoLwvjU4","CycleTotalCapacity":"500","CycleRemainCapacity":"420","CycleUsedCapacity":"80","CapacityUnit":"credits"},
           {"PackageCode":"TCACA_code_009_0XmEQc2xOf","CycleTotalCapacity":"200","CycleRemainCapacity":"200","CycleUsedCapacity":"0","CapacityUnit":"credits"}],
         "TotalCredits":"500","SubscriptionPackageName":"体验版","IsPaidUser":false,
         "CreditGroups":[{"Kind":"plan_base","Name":"套餐基础积分","CycleTotalCapacity":"500","CycleRemainCapacity":"420","CycleUsedCapacity":"80"},
           {"Kind":"addon","Name":"购买积分","CycleTotalCapacity":"200","CycleRemainCapacity":"200","CycleUsedCapacity":"0"}]}}
        """;

    public static async Task Run(string root, Action<string, bool> check)
    {
        // LogReader for WorkBuddy CN & WorkBuddy AI + Pricing PriceModel fallback.
        var home = Path.Combine(root, "workbuddy-home");
        var folder = Path.Combine(home, "projects", "c-Users-test-WorkBuddy-2026-11-13"); Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "session.jsonl");
        var now = DateTimeOffset.Now; var time = now.AddMinutes(-1).ToUnixTimeMilliseconds();
        string Reply(string messageId, int step, string model = "hy4-free") => JsonSerializer.Serialize(new
        {
            id = Guid.NewGuid().ToString(), timestamp = time, type = "message", role = "assistant",
            providerData = new
            {
                messageId, stepSeq = step, model, requestModelId = "hy4free", requestModelName = "Hy4",
                rawUsage = new { prompt_tokens = 31505, completion_tokens = 1103, total_tokens = 32608, prompt_tokens_details = new { cached_tokens = 13312 } },
                usage = new { inputTokens = 31505, outputTokens = 1103, inputTokensDetails = new[] { new { cached_tokens = 13312 } } }
            },
            status = "completed"
        });
        var summaryOnly = JsonSerializer.Serialize(new { id = "s1", timestamp = time, type = "message", role = "assistant", providerData = new { messageId = "m2", stepSeq = 1, model = "glm-5.2", usage = new { inputTokens = 500, outputTokens = 40, inputTokensDetails = new[] { new { cached_tokens = 200 } } } } });
        File.WriteAllText(file, Reply("m1", 1) + "\n" + Reply("m1", 2) + "\n" + summaryOnly + "\n");
        File.WriteAllText(Path.Combine(folder, "copy.jsonl"), Reply("m1", 1) + "\n");
        var reader = new LogReader();
        var data = reader.Read(ProviderId.WorkBuddy, home, now);
        var aiHome = Path.Combine(root, "workbuddy-ai-home"); var aiFolder = Path.Combine(aiHome, "projects", "p"); Directory.CreateDirectory(aiFolder);
        File.WriteAllText(Path.Combine(aiFolder, "session.jsonl"), JsonSerializer.Serialize(new { id = "a1", timestamp = time, type = "message", role = "assistant", providerData = new { messageId = "m1", stepSeq = 1, model = "glm-5.3", requestModelName = "GLM-5.3", rawUsage = new { prompt_tokens = 1000, completion_tokens = 50, prompt_tokens_details = new { cached_tokens = 400 } } } }) + "\n");
        var aiEntry = reader.Read(ProviderId.WorkBuddyAi, aiHome, now).Entries.Single();
        var priceFolder = Path.Combine(root, "workbuddy-prices"); Directory.CreateDirectory(priceFolder);
        TokenPrices Price(int n) => new(n * .000001m, n * .000005m, n * .0000001m, null, null);
        File.WriteAllText(Path.Combine(priceFolder, "model-prices.json"), JsonSerializer.Serialize(new { updatedAt = DateTimeOffset.UtcNow.AddHours(-1), models = new[] { new ModelPrice("tencent/hy4", Price(1), []), new ModelPrice("z-ai/glm-5.2", Price(2), []) } }));
        using var pricing = new Pricing(priceFolder);
        var pEntry = new TokenEntry("wb:test", now, "hy4-free", 1000, 2000, 0, 0, 100);
        decimal Cost(int n) { var p = Price(n); return 1000 * p.Input + 100 * p.Output + 2000 * p.CacheRead!.Value; }
        check("WorkBuddy & WorkBuddy AI deduplicate steps, separate cached prompt tokens, fall back to summary, and price by PriceModel",
            data.Entries.Count == 3 && data.Entries.First() is { Input: 18193, CacheRead: 13312, Output: 1103, Model: "hy4-free", PriceModel: "Hy4" }
            && data.Entries.Single(e => e.Model == "glm-5.2") is { Input: 300, CacheRead: 200, Output: 40 }
            && reader.Read(ProviderId.WorkBuddy, home, now, now.LocalDateTime.Date.AddDays(1)).Entries.Count == 0
            && !reader.Read(ProviderId.WorkBuddy, Path.Combine(root, "no-workbuddy"), now).UsageAvailable
            && aiEntry is { Input: 600, CacheRead: 400, Output: 50, PriceModel: "GLM-5.3" } && aiEntry.Key.StartsWith("wbai:")
            && pricing.Estimate(pEntry with { PriceModel = "Hy4" }) == Cost(1) && pricing.Estimate(pEntry) is null
            && pricing.Estimate(pEntry with { Model = "glm-5.2", PriceModel = "GLM-5.2 (WorkBuddy)" }) == Cost(2));

        var cbHome = Path.Combine(root, "cb");
        var cbFile = Path.Combine(Directory.CreateDirectory(Path.Combine(cbHome, "projects", "test")).FullName, "s.jsonl");
        var call = $$"""{"timestamp":{{time}},"type":"function_call","providerData":{"messageId":"m","stepSeq":1,"model":"hy4-flash-free","rawUsage":{"prompt_tokens":19412,"completion_tokens":113,"credit":0} } }""";
        var reply = $$"""{"timestamp":{{time}},"type":"message","role":"assistant","providerData":{"messageId":"m","stepSeq":2,"model":"hy4-flash-free","rawUsage":{"prompt_tokens":19550,"completion_tokens":16,"prompt_cache_hit_tokens":19392} } }""";
        File.WriteAllText(cbFile, call + "\n");
        var craft = Directory.CreateDirectory(Path.Combine(root, "CodeBuddyExtension", "Data", "user", "CodeBuddyIDE", "user", "history", "project", "session")).FullName;
        var message = Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(Path.Combine(craft, "messages"));
        File.WriteAllText(Path.Combine(craft, "messages", message + ".json"), """{"extra":"{\"modelId\":\"deepseek-v4.1-flash\"}"}""");
        var index = Path.Combine(craft, "index.json");
        void WriteIndex(int output) => File.WriteAllText(index, JsonSerializer.Serialize(new
        {
            messages = new string('x', 66000),
            requests = new[] { new { id = "r", startedAt = time, messages = new[] { message }, usage = new { inputTokens = 11607, outputTokens = output, cacheTokens = 0 } } }
        }));
        WriteIndex(199);
        var first = reader.ReadCodeBuddy(cbHome, root, now);
        File.AppendAllText(cbFile, call + "\n" + reply + "\n");
        WriteIndex(1000);
        var second = reader.ReadCodeBuddy(cbHome, root, now);
        check("CodeBuddy includes tool steps once, reads Craft message metadata, and replaces rewritten indexes",
            first.Entries.Count == 2 && first.Entries.Single(e => e.Model == "deepseek-v4.1-flash").Total == 11806
            && second.Entries.Count == 3 && second.Entries.Sum(e => e.Total) == 39091 + 12607
            && second.Entries.Single(e => e.Output == 16) is { Input: 158, CacheRead: 19392 });
        foreach (var (provider, host) in new[] { (ProviderId.CodeBuddy, "www.codebuddy.ai"), (ProviderId.CodeBuddyCn, "www.codebuddy.cn") })
        {
            var edition = WorkBuddyUsage.For(provider);
            using var http = new HttpClient(new Site(req => req.RequestUri!.Host != host ? (HttpStatusCode.BadRequest, "{}") : req.RequestUri.PathAndQuery switch
            {
                "/v2/plugin/auth/state?platform=cli" => (HttpStatusCode.OK, JsonSerializer.Serialize(new { code = 0, data = new { state = "s", authUrl = $"https://{host}/login?platform=cli&state=s" } })),
                "/billing/meter/get-user-resource-summary" => (HttpStatusCode.OK, TrialSummary),
                _ => (HttpStatusCode.OK, """{"code":0,"data":{"Accounts":[]}}""")
            }));
            var login = await WorkBuddyUsage.StartLoginAsync(http, edition, default);
            var credits = await WorkBuddyUsage.ReadAsync(http, edition, new("test", "", "user", host), _ => { }, default);
            check($"{host} sign-in and credit summary", login.State == "s" && credits.Metrics[0] is { Total: 500, Used: 80 });
        }
        {
            // CodeBuddy CN has no statistics of its own, so a refresh must read it for its quota rows alone.
            using var http = new HttpClient(new Site(req => req.RequestUri!.Host != "www.codebuddy.cn" ? (HttpStatusCode.BadRequest, "{}")
                : req.RequestUri.AbsolutePath == "/billing/meter/get-user-resource-summary" ? (HttpStatusCode.OK, TrialSummary) : (HttpStatusCode.OK, """{"code":0,"data":{"Accounts":[]}}""")));
            var store = new Secrets();
            store.Write(WorkBuddyUsage.CodeBuddyCn.SessionKey, new WorkBuddyUsage.Session("t", "", "user", "www.codebuddy.cn") { Accounts = [new("user", "", "")] }.Serialize());
            var cnSettings = new DeckSettings { Apps = [new AppEntry { QuotaSource = ProviderId.CodeBuddyCn, UsageSource = ProviderId.CodeBuddy }] };
            cnSettings.Normalize();
            using var service = new UsageService(new Desktop(), new DataLocations("", "", "", "", ""), http, () => DateTimeOffset.Now, store) { SignInPause = (_, _) => Task.CompletedTask };
            var read = await service.RefreshAsync(cnSettings);
            check("CodeBuddy CN quota is read on refresh though it has no statistics of its own",
                read.SingleOrDefault(s => s.Id == ProviderId.CodeBuddyCn) is { LiveQuota: true } cn && cn.Metrics[0] is { Total: 500, Used: 80 });
        }

        // Quota parsing, login URL pinning, Session round-trip, token renewal, reset/expiry computation, and International edition.
        using var doc = JsonDocument.Parse(TrialSummary);
        var reset = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.FromHours(8));
        var expires = new DateTimeOffset(2027, 1, 15, 10, 0, 0, TimeSpan.FromHours(8));
        var parsed = WorkBuddyUsage.Parse(doc.RootElement.Get("data"), new Dictionary<string, WorkBuddyUsage.KindTime> { ["plan_base"] = new(reset, null), ["addon"] = new(null, expires) });
        using var pkgDoc = JsonDocument.Parse("""{"Packages":[{"CycleTotalCapacity":"300","CycleRemainCapacity":"100"},{"CycleTotalCapacity":200,"CycleRemainCapacity":200}]}""");
        check("WorkBuddy parses credit groups, package sum fallback, CST CycleEnd, login URL pinning, and Session serialization",
            parsed.Plan == "体验版" && parsed.Metrics[0] is { Total: 500, Used: 80, ExpiresAt: null } && parsed.Metrics[0].ResetAt == reset
            && parsed.Metrics[1].ExpiresAt == expires && WorkBuddyUsage.Parse(pkgDoc.RootElement).Metrics.Single() is { Total: 500, Used: 200 }
            && WorkBuddyUsage.CycleEnd("2026-11-30 23:59:59") == new DateTimeOffset(2026, 11, 30, 23, 59, 59, TimeSpan.FromHours(8)) && WorkBuddyUsage.CycleEnd("") is null
            && WorkBuddyUsage.LoginUrlMatches(WorkBuddyUsage.China, "https://www.workbuddy.cn/login?platform=brimdeck&state=abc", "abc")
            && !WorkBuddyUsage.LoginUrlMatches(WorkBuddyUsage.China, "https://www.workbuddy.cn/login?state=other", "abc")
            && WorkBuddyUsage.LoginUrlMatches(WorkBuddyUsage.International, "https://www.workbuddy.ai/login?platform=brimdeck&state=abc", "abc")
            && !WorkBuddyUsage.LoginUrlMatches(WorkBuddyUsage.International, "https://www.workbuddy.cn/login?platform=brimdeck&state=abc", "abc")
            && WorkBuddyUsage.Session.Parse(new WorkBuddyUsage.Session("a", "r", "u", "www.workbuddy.cn").Serialize()) is { AccessToken: "a", Uid: "u" }
            && WorkBuddyUsage.Session.Parse("{broken") is null);

        await CheckReadingAndInternationalAsync(now, check);
        await CheckKeptReadingAsync(root, check);
        await CheckEnterpriseAsync(root, check);
    }

    private static async Task CheckEnterpriseAsync(string root, Action<string, bool> check)
    {
        const string accounts = """
            {"code":0,"data":{"accounts":[
              {"uid":"u","lastLogin":true},
              {"uid":"u","enterpriseId":"one","enterpriseName":"Company One"},
              {"uid":"u","enterpriseId":"one","enterpriseName":"Duplicate"},
              {"uid":"two-user","enterpriseId":"two","enterpriseName":"Company Two"},
              {"uid":"bad","isCurrentOneIdEnterprise":true}]}}
            """;
        const string member = """
            {"code":0,"data":{"data":{"credit":23,"limitNum":2000,"cycleEndTime":"2030-01-31 23:59:59",
              "exclusiveGift":{"hasGift":true,"totalCredits":500,"usedCredits":100,"remainCredits":400,"expireAt":"2030-01-25 12:00:00"}}}}
            """;
        const string second = """{"code":0,"data":{"limitNum":-1,"credit":18}}""";
        var now = DateTimeOffset.Now;
        var store = new Secrets();
        var cn = WorkBuddyUsage.China;
        var settings = new DeckSettings { Apps = [new AppEntry { QuotaSource = cn.Id }] };
        settings.Normalize();
        var enterpriseOnly = false;
        var unavailable = false;
        int renewals = 0;
        using var http = new HttpClient(new Site(req =>
        {
            if (req.RequestUri!.Host != "www.workbuddy.cn") throw new InvalidOperationException();
            var path = req.RequestUri.AbsolutePath;
            if (path == "/v2/plugin/auth/state") return (HttpStatusCode.OK, """{"code":0,"data":{"state":"s","authUrl":"https://www.workbuddy.cn/login?state=s"}}""");
            if (path == "/v2/plugin/auth/token") return (HttpStatusCode.OK, """{"code":0,"data":{"accessToken":"separate","refreshToken":"s2","domain":"www.workbuddy.cn"}}""");
            if (path == "/v2/plugin/auth/token/refresh")
            {
                Interlocked.Increment(ref renewals);
                return (HttpStatusCode.OK, """{"code":0,"data":{"accessToken":"new","refreshToken":"r2"}}""");
            }
            var token = req.Headers.Authorization!.Parameter;
            if (path == "/v2/plugin/accounts") return (HttpStatusCode.OK, enterpriseOnly ?
                """{"code":0,"data":{"accounts":[{"uid":"u","enterpriseId":"one","enterpriseName":"Company One","isCurrentOneIdEnterprise":true}]}}""" : accounts);
            var uid = req.Headers.GetValues("X-User-Id").Single();
            if (path == "/v2/billing/meter/get-enterprise-user-usage")
            {
                var org = req.Headers.GetValues("X-Enterprise-Id").Single();
                if (req.Headers.GetValues("X-Tenant-Id").Single() != org || req.Method != HttpMethod.Post ||
                    req.Headers.GetValues("X-Domain").Single() != "www.workbuddy.cn") throw new InvalidOperationException();
                if (org == "two" && uid == "two-user" && token == "new") return (HttpStatusCode.OK, second);
                if (org != "one" || uid != "u" || token != (enterpriseOnly ? "separate" : "new")) throw new InvalidOperationException();
                return unavailable ? (HttpStatusCode.Forbidden, "{}") : (HttpStatusCode.OK, member);
            }
            if (uid != "u" || req.Headers.Contains("X-Enterprise-Id") || req.Headers.Contains("X-Tenant-Id")) throw new InvalidOperationException();
            if (token == "old") return (HttpStatusCode.Unauthorized, "{}");
            return (HttpStatusCode.OK, path.EndsWith("summary") ? TrialSummary : """{"code":0,"data":{"Accounts":[]}}""");
        }));
        store.Write(cn.SessionKey, new WorkBuddyUsage.Session("old", "r", "u", "www.workbuddy.cn").Serialize());
        using var service = new UsageService(new Desktop(), new DataLocations("", "", "", "", "") { WorkBuddyHome = Path.Combine(root, "workbuddy-home") }, http, () => now, store) { SignInPause = (_, _) => Task.CompletedTask };
        async Task<ProviderSnapshot> Read() => (await service.RefreshAsync(settings)).Single(s => s.Id == cn.Id);
        var first = await Read();
        var columns = DashboardUsage.Columns(settings, [first]);
        check("WorkBuddy migrates personal sessions, renews once and shows all unique member quotas beside a single local history",
            renewals == 1 && columns.Count == 3 && columns.Select(c => c.Entry.InstanceId).Distinct().Count() == 3
            && columns.Count(c => c.ShowUsage) == 1 && DashboardUsage.Statistics(settings, [first]).Single().Entries.Count == 3
            && columns[0].Quota.Plan == "体验版" && columns[1].Entry.Name.Contains("Company One")
            && columns[1].Quota.Metrics[0] is { Total: 500, Used: 100, ExpiresAt: not null }
            && columns[1].Quota.Metrics[1] is { Total: 2000, Used: 23 } shared && shared.ResetAt == WorkBuddyUsage.CycleEnd("2030-02-01 00:00:00")
            && columns[2].Quota.Metrics.Single() is { Unlimited: true, Amount: 18, UsedPercent: null }
            && first.Metrics.Count == 5 && first.Metrics.DistinctBy(m => m.Id).Count() == 5);
        var path = Path.Combine(root, "workbuddy-cache.json");
        var cache = new UsageLastSeen(path, () => now);
        cache.Save([first], settings);
        check("WorkBuddy account names and identifiers stay out of the unencrypted usage cache",
            !File.ReadAllText(path).Contains("Company") && !File.ReadAllText(path).Contains(first.AccountQuotas[1].AccountKey)
            && cache.Load(settings).Single().Metrics.Count == 0);
        unavailable = true;
        now = now.AddMinutes(5);
        var partial = await Read();
        check("WorkBuddy isolates denied membership and keeps only that membership's last reading",
            !partial.AccountQuotas[0].IsStale && !partial.AccountQuotas[2].IsStale &&
            partial.AccountQuotas[1] is { IsStale: true, Metrics.Count: 2 } && renewals == 1);
        enterpriseOnly = true;
        unavailable = false;
        var otherRow = new AppEntry { Id = cn.Id, LoginRevision = Guid.NewGuid() };
        bool otherConnected = await service.ConnectWorkBuddyAsync(cn.Id, _ => true, CancellationToken.None, otherRow.LoginKey);
        var otherSettings = new DeckSettings { Apps = [otherRow] };
        var otherReading = (await service.RefreshAsync(otherSettings)).Single();
        check("WorkBuddy a second row can sign in to a separate enterprise without replacing the upgraded grant",
            otherConnected && otherReading.AccountQuotas.Single().LiveQuota
            && WorkBuddyUsage.Sessions(store.Read(cn.SessionKey)).Single().AccessToken == "new"
            && WorkBuddyUsage.Sessions(store.Read(otherRow.LoginKey)).Single().AccessToken == "separate");
        service.DisconnectWorkBuddy(cn.Id, otherRow.LoginKey);
        check("WorkBuddy disconnecting the second row only removes its own grant",
            service.WorkBuddyConnected(cn.Id) && !service.WorkBuddyConnected(cn.Id, otherRow.LoginKey));
        var connected = await service.ConnectWorkBuddyAsync(cn.Id, _ => true, CancellationToken.None);
        var appended = await Read();
        check("WorkBuddy a new sign-in replaces the previous account and its columns within a single login",
            connected && appended.AccountQuotas.Single() is { LiveQuota: true, IsStale: false }
            && WorkBuddyUsage.Sessions(store.Read(cn.SessionKey)).Single().AccessToken == "separate"
            && !store.Read(cn.SessionKey).TrimStart().StartsWith('['));
        var saved = new[] { new WorkBuddyUsage.Session("older", "r", "a", "d"), new WorkBuddyUsage.Session("latest", "r", "b", "d") };
        check("WorkBuddy reads only the latest of the sign-ins an earlier version kept",
            WorkBuddyUsage.Sessions(System.Text.Json.JsonSerializer.Serialize(saved)).Single().AccessToken == "latest");
        service.DisconnectWorkBuddy(cn.Id);
        var enterprise = await WorkBuddyUsage.WaitForLoginAsync(http, cn, "s", CancellationToken.None, (_, _) => Task.CompletedTask);
        store.Write(cn.SessionKey, enterprise!.Serialize());
        unavailable = true;
        var denied = await Read();
        check("WorkBuddy enterprise-only sign-in never uses personal summary or a signed-out account's cache",
            denied.AccountQuotas.Single() is { LiveQuota: false, Metrics.Count: 0 });
        using var malformed = JsonDocument.Parse("""{"credit":30}""");
        try { WorkBuddyUsage.ParseEnterprise(malformed.RootElement); check("Missing enterprise limit", false); }
        catch (InvalidDataException) { check("WorkBuddy rejects malformed enterprise data", true); }
    }

    private static async Task CheckReadingAndInternationalAsync(DateTimeOffset now, Action<string, bool> check)
    {
        var cst = now.ToOffset(TimeSpan.FromHours(8));
        string StartOf(int days) => cst.AddDays(days).ToString("yyyy-MM-dd") + " 00:00:00";
        string End(int days) => cst.AddDays(days).ToString("yyyy-MM-dd") + " 23:59:59";
        long Valid(int days) => cst.AddDays(days).ToUnixTimeMilliseconds();
        using var handler = new Site(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/v2/plugin/auth/token/refresh")
                return request.Headers.GetValues("X-Refresh-Token").Single() switch
                {
                    "old-refresh" => (HttpStatusCode.OK, """{"code":0,"data":{"accessToken":"new-token","refreshToken":"new-refresh","domain":"www.workbuddy.cn"}}"""),
                    "forbidden-refresh" => (HttpStatusCode.Forbidden, "{}"),
                    "bad-request-refresh" => (HttpStatusCode.BadRequest, """{"code":10001}"""),
                    _ => (HttpStatusCode.Unauthorized, """{"code":12153}""")
                };
            if (request.Headers.Authorization?.Parameter != "new-token") return (HttpStatusCode.Unauthorized, "{}");
            return path switch
            {
                "/billing/meter/get-user-resource-summary" => (HttpStatusCode.OK, TrialSummary),
                "/billing/meter/get-user-resource-free-packages" => (HttpStatusCode.OK, "{\"code\":0,\"data\":{\"Accounts\":[{\"PackageCode\":\"TCACA_code_008_cfWoLwvjU4\",\"CycleStartTime\":\"" + StartOf(-12) + "\",\"CycleEndTime\":\"" + End(17) + "\",\"DeductionEndTime\":" + Valid(3000) + "},{\"PackageCode\":\"TCACA_code_008_cfWoLwvjU4\",\"CycleStartTime\":\"" + StartOf(18) + "\",\"CycleEndTime\":\"" + End(47) + "\",\"DeductionEndTime\":" + Valid(3000) + "}]}}"),
                "/billing/meter/get-user-resource-paid-packages" => (HttpStatusCode.OK, "{\"code\":0,\"data\":{\"Accounts\":[{\"PackageCode\":\"TCACA_code_009_0XmEQc2xOf\",\"CycleEndTime\":\"" + End(3) + "\",\"DeductionEndTime\":" + Valid(-2) + "},{\"PackageCode\":\"TCACA_code_009_0XmEQc2xOf\",\"CycleEndTime\":\"" + End(3) + "\",\"DeductionEndTime\":" + Valid(40) + "}]}}"),
                _ => (HttpStatusCode.NotFound, "{}")
            };
        });
        using var http = new HttpClient(handler);
        WorkBuddyUsage.Session? saved = null;
        var reading = await WorkBuddyUsage.ReadAsync(http, WorkBuddyUsage.China, new("old-token", "old-refresh", "uid-1", "www.workbuddy.cn"), s => saved = s, CancellationToken.None);
        async Task<string> Renewal(string refresh)
        {
            try { await WorkBuddyUsage.ReadAsync(http, WorkBuddyUsage.China, new("old-token", refresh, "uid-1", ""), _ => { }, CancellationToken.None); return "read"; }
            catch (WorkBuddyUsage.RejectedException) { return "rejected"; }
            catch (HttpRequestException ex) { return "failed " + (int?)ex.StatusCode; }
        }
        var validIntl = now.AddDays(25);
        using var intlHttp = new HttpClient(new Site(req => req.RequestUri!.AbsolutePath switch
        {
            "/billing/meter/get-user-resource-summary" => (HttpStatusCode.OK, """{"code":0,"data":{"Packages":[{"PackageCode":"TCACA_code_035_ArVxJcGDsm","CycleTotalCapacity":"100","CycleRemainCapacity":"60"},{"PackageCode":"TCACA_code_008_cfWoLwvjU4","CycleTotalCapacity":"300","CycleRemainCapacity":"300"}],"SubscriptionPackageName":"Free","CreditGroups":[{"Kind":"plan_base","CycleTotalCapacity":"100","CycleRemainCapacity":"60"},{"Kind":"benefit","CycleTotalCapacity":"300","CycleRemainCapacity":"300"}]}}"""),
            "/billing/meter/get-user-resource-free-packages" => (HttpStatusCode.OK, "{\"code\":0,\"data\":{\"Accounts\":[{\"PackageCode\":\"TCACA_code_035_ArVxJcGDsm\",\"CycleEndTime\":\"" + End(10) + "\",\"DeductionEndTime\":" + Valid(3000) + "},{\"PackageCode\":\"TCACA_code_008_cfWoLwvjU4\",\"CycleEndTime\":\"" + End(2) + "\",\"DeductionEndTime\":" + validIntl.ToUnixTimeMilliseconds() + "}]}}"),
            "/billing/meter/get-user-resource-paid-packages" => (HttpStatusCode.OK, """{"code":0,"data":{"Accounts":[]}}"""),
            _ => (HttpStatusCode.NotFound, "{}")
        }));
        var intlReading = await WorkBuddyUsage.ReadAsync(intlHttp, WorkBuddyUsage.International, new("token", "refresh", "uid", "www.workbuddy.ai"), _ => { }, CancellationToken.None);
        var started = new List<string>();
        using var signInHttp = new HttpClient(new Site(req => { started.Add(req.RequestUri!.Host + req.RequestUri.PathAndQuery); return (HttpStatusCode.OK, "{\"code\":0,\"data\":{\"state\":\"s1\",\"authUrl\":\"https://" + req.RequestUri.Host + "/login?platform=x&state=s1\"}}"); }));
        await WorkBuddyUsage.StartLoginAsync(signInHttp, WorkBuddyUsage.International, CancellationToken.None);
        await WorkBuddyUsage.StartLoginAsync(signInHttp, WorkBuddyUsage.China, CancellationToken.None);
        check("WorkBuddy renews 401 tokens, computes CST reset/pack expiry, rejects 401/403 only, and handles International cli login & package mapping",
            saved is { AccessToken: "new-token", RefreshToken: "new-refresh" }
            && reading.Metrics.Single(m => m.Label == "套餐积分") is { ResetAt: { } at, Start: { } wbStart }
            && at.Offset == TimeSpan.FromHours(8) && at.ToString("yyyy-MM-dd HH:mm:ss") == cst.AddDays(18).ToString("yyyy-MM-dd") + " 00:00:00"
            && wbStart.Offset == TimeSpan.FromHours(8) && wbStart.ToString("yyyy-MM-dd HH:mm:ss") == StartOf(-12)
            && reading.Metrics.Single(m => m.Label == "购买积分") is { ResetAt: null, Start: null } packs && packs.ExpiresAt == DateTimeOffset.FromUnixTimeMilliseconds(Valid(40))
            && await Renewal("bad-refresh") == "rejected" && await Renewal("forbidden-refresh") == "rejected" && await Renewal("bad-request-refresh") == "failed 400"
            && started.SequenceEqual(["www.workbuddy.ai/v2/plugin/auth/state?platform=cli", "www.workbuddy.cn/v2/plugin/auth/state?platform=brimdeck"])
            && intlReading.Metrics.Single(m => m.Label == "套餐积分") is { Total: 100, Used: 40, ResetAt: not null }
            && intlReading.Metrics.Single(m => m.Label == "奖励积分").ExpiresAt == DateTimeOffset.FromUnixTimeMilliseconds(validIntl.ToUnixTimeMilliseconds()));
    }

    private static async Task CheckKeptReadingAsync(string root, Action<string, bool> check)
    {
        var start = DateTimeOffset.Now; var clock = start; string mode = "ok";
        using var handler = new Site(req => mode switch
        {
            "down" => (HttpStatusCode.ServiceUnavailable, "{}"),
            "refused" => (HttpStatusCode.Unauthorized, """{"code":12153}"""),
            _ => req.RequestUri!.AbsolutePath == "/billing/meter/get-user-resource-summary" ? (HttpStatusCode.OK, TrialSummary) : (HttpStatusCode.OK, """{"code":0,"data":{"Accounts":[]}}""")
        });
        using var http = new HttpClient(handler);
        var secrets = new Secrets();
        void SignIn(string uid) => secrets.Write(WorkBuddyUsage.China.SessionKey, new WorkBuddyUsage.Session("token", "refresh", uid, "www.workbuddy.cn").Serialize());
        SignIn("uid-1");
        var settings = new DeckSettings { Apps = [new AppEntry { QuotaSource = ProviderId.WorkBuddy }] }; settings.Normalize();
        using var service = new UsageService(new Desktop(), new DataLocations("", "", "", "", "") { WorkBuddyHome = Path.Combine(root, "no-workbuddy") }, http, () => clock, secrets) { SignInPause = (_, _) => Task.CompletedTask };
        async Task<ProviderSnapshot> Read() => (await service.RefreshAsync(settings)).Single(s => s.Id == ProviderId.WorkBuddy);

        var live = await Read();
        clock = start.AddMinutes(5); mode = "down"; var down = await Read();
        mode = "refused"; var refused = await Read();
        clock = start.AddHours(25); mode = "down"; var tooOld = await Read();
        clock = start.AddMinutes(10); mode = "ok"; await Read();
        SignIn("uid-2"); mode = "down"; var otherAcct = await Read();
        SignIn("uid-1"); mode = "ok"; await Read(); service.DisconnectWorkBuddy(ProviderId.WorkBuddy);
        SignIn("uid-1"); mode = "down"; var afterSignOut = await Read();
        using var next = new UsageService(new Desktop(), new DataLocations("", "", "", "", "") { WorkBuddyHome = Path.Combine(root, "no-workbuddy") }, http, () => clock, secrets) { SignInPause = (_, _) => Task.CompletedTask };
        next.RestoreLastReadings([new ProviderSnapshot(ProviderId.WorkBuddy) { Metrics = live.Metrics, Plan = "体验版", QuotaTime = start, LastSeenAt = start, IsStale = true }]);
        var restored = (await next.RefreshAsync(settings)).Single(s => s.Id == ProviderId.WorkBuddy);
        check("WorkBuddy keeps stale reading on 503/401/restart, expires >24h, and clears on account switch or disconnect",
            live is { LiveQuota: true, IsStale: false, Metrics.Count: 2 }
            && down is { LiveQuota: true, IsStale: true, Metrics.Count: 2 } && down.QuotaTime == start
            && refused is { IsStale: true, Metrics.Count: 2 } && refused.StatusLabel == Loc.T("登录已失效", "Sign-in expired")
            && !tooOld.LiveQuota && tooOld.Metrics.Count == 0
            && !otherAcct.LiveQuota && !afterSignOut.LiveQuota
            && restored is { LiveQuota: true, IsStale: true, LastSeenAt: null, Metrics.Count: 2 } && restored.QuotaTime == start);
    }

    private sealed class Secrets : IProviderSecrets
    {
        private readonly Dictionary<Guid, string> _values = [];
        public string Read(Guid instanceId) => _values.TryGetValue(instanceId, out var value) ? value : "";
        public void Write(Guid instanceId, string secret) => _values[instanceId] = secret;
        public void Delete(Guid instanceId) => _values.Remove(instanceId);
    }
    private sealed class Site(Func<HttpRequestMessage, (HttpStatusCode Status, string Body)> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        { var (s, b) = answer(request); return Task.FromResult(new HttpResponseMessage(s) { Content = new StringContent(b, System.Text.Encoding.UTF8, "application/json") }); }
    }
    private sealed class Desktop : IDesktopSources
    {
        public string? ReadCursorToken(string database) => throw new InvalidOperationException("Unexpected credential read");
        public Task<IReadOnlyList<LocalEndpoint>> FindAntigravityAsync(CancellationToken cancellation) => throw new InvalidOperationException("Unexpected service discovery");
    }
}
