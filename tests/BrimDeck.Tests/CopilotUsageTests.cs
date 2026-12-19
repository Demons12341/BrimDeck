using System.Text.Json;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Protocol;

static class CopilotUsageTests
{
    public static async Task Run(string root, Action<string, bool> check)
    {
        var now = DateTimeOffset.Parse("2026-12-19T12:00:00Z");
        var home = Path.Combine(root, "copilot-home");
        var locations = DataLocations.Resolve(root, root, root, null, null)
            .WithOverrides(root, key => key == "COPILOT_HOME" ? home : null);
        var settings = new DeckSettings { Apps = [new AppEntry { QuotaSource = ProviderId.Copilot }] };
        check("Copilot quota and token sources round-trip independently", locations.CopilotHome == home
            && settings.Apps.Single().UsageSource == ProviderId.Copilot && ProviderCatalog.IsBuiltIn(ProviderId.Copilot)
            && JsonSerializer.Deserialize<AppEntry>(JsonSerializer.Serialize(settings.Apps.Single()))!.QuotaSource == ProviderId.Copilot);

        const string row = """
            {"type":"session.usage_record","timestamp":"2026-12-19T11:36:15.081Z","id":"one","data":{"usage":{"model":"mai-code-2-flash","inputTokens":3720,"outputTokens":17,"reasoningTokens":10,"cacheReadTokens":1536,"cacheWriteTokens":0,"duration":1565,"timeToFirstTokenMs":1511.75}}}
            """;
        var dir = Directory.CreateDirectory(Path.Combine(home, "session-state", Guid.NewGuid().ToString())).FullName;
        string file = Path.Combine(dir, "events.jsonl");
        File.WriteAllText(file, row + "\n" + row + "\n{\"type\":\"session.shutdown\",\"data\":{\"modelMetrics\":{}}}\n" + row.Replace("one", "two"));
        File.SetLastWriteTimeUtc(file, now.UtcDateTime);
        JsonElement? account = JsonSerializer.Deserialize<JsonElement>("""
            {"login":"example","access_type_sku":"free_limited_copilot","copilot_plan":"individual","quota_reset_date_utc":"2027-01-01T00:00:00Z",
             "quota_snapshots":{"chat":{"token_based_billing":true,"quota_remaining":198.1,"remaining":198,"entitlement":200},
              "completions":{"remaining":0,"entitlement":2000,"has_quota":false},"premium_interactions":{"entitlement":0,"remaining":0}}}
            """);
        int calls = 0;
        JsonElement? cli = null;
        bool desktopFailed = false;
        using var service = new UsageService(new Desktop(), locations, clock: () => now)
        {
            CopilotAccount = _ => { calls++; if (desktopFailed) throw new HttpRequestException(); return Task.FromResult(account); },
            CopilotCli = (_, _) => Task.FromResult(cli)
        };
        var read = (await service.RefreshAsync(settings)).Single();
        check("Copilot Free shows fractional credits, exhausted completions, UTC reset and no empty premium bucket",
            read.LiveQuota && read.Plan == "Copilot Free" && read.Metrics is [{ Used: 1.9m, Total: 200 }, { Used: 2000, Total: 2000 }]
            && read.Metrics[0].ResetAt == DateTimeOffset.Parse("2027-01-01T00:00:00Z") && read.Metrics[0].CountFigure(true) == "198.1 / 200");
        check("Copilot counts cache and reasoning once and defers the unfinished line",
            read.Entries is [{ Input: 2184, CacheRead: 1536, Output: 17, Total: 3737 }]);
        File.AppendAllText(file, "\n");
        File.SetLastWriteTimeUtc(file, now.UtcDateTime.AddSeconds(1));
        var desktopAccount = account;
        account = null;
        read = (await service.RefreshAsync(settings)).Single();
        check("Copilot signed out keeps local entries and finishes the appended line", !read.LiveQuota && read.Entries.Count == 2);
        settings.Apps = [new AppEntry { QuotaSource = ProviderId.Dsh, UsageSource = ProviderId.Copilot }];
        File.WriteAllText(file, row + "\n");
        File.SetLastWriteTimeUtc(file, now.UtcDateTime.AddSeconds(2));
        read = (await service.RefreshAsync(settings)).Single(s => s.Id == ProviderId.Copilot);
        check("Copilot statistics alone skip online access and handle truncation", calls == 2 && read.Entries.Count == 1);

        CopilotUsage.Apply(read, JsonSerializer.Deserialize<JsonElement>("""
            {"quota_snapshots":{"chat":{"unlimited":true},"premium_interactions":{"entitlement":300,"percent_remaining":25}}}
            """));
        check("Copilot handles unlimited chat and percentage-only premium requests", read.Metrics is [{ Used: 225, Total: 300 }, { Unlimited: true }]);
        CopilotUsage.Apply(read, JsonSerializer.Deserialize<JsonElement>("""
            {"quotaSnapshots":{"chat":{"isUnlimitedEntitlement":false,"entitlementRequests":200,"usedRequests":2.3,"resetDate":"2027-01-01T00:00:00Z"},
            "completions":{"entitlementRequests":-1},"premium_interactions":{"entitlementRequests":0}}}
            """));
        check("Copilot SDK quotas retain fractional amounts and unlimited entitlements",
            read.Metrics is [{ Used: 2.3m, Total: 200 }, { Unlimited: true }] && read.Metrics[0].CountFigure(true) == "197.7 / 200");

        var cache = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "copilot")).FullName, "copilot-user-cache.json");
        const string cached = """
            // Disposable cache
            {"copilotUserCache":{"a":{"retrievedAt":"2026-12-19T10:00:00Z","response":{"login":"example","quota_snapshots":{"chat":{"entitlement":200,"quota_remaining":199}}}},
            "b":{"retrievedAt":"2026-12-19T11:00:00Z","response":{"login":"EXAMPLE","quota_snapshots":{"chat":{"entitlement":200,"quota_remaining":198.1}}}}}}
            """;
        File.WriteAllText(cache, cached.Replace("\"quota_snapshots\"", "\"analytics_tracking_id\":\"track\",\"quota_snapshots\""));
        settings.Apps = [new AppEntry { QuotaSource = ProviderId.Copilot }];
        read = (await service.RefreshAsync(settings)).Single();
        check("Copilot client cache selects the latest matching account snapshot and never reports it as live",
            read.IsStale && !read.LiveQuota && read.QuotaTime == now.AddHours(-1) && read.Metrics.Single().Used == 1.9m);
        cli = JsonSerializer.Deserialize<JsonElement>("""{"login":"cli","quotaSnapshots":{"chat":{"entitlementRequests":100,"usedRequests":40}}}""");
        desktopFailed = true;
        read = (await service.RefreshAsync(settings)).Single();
        check("Copilot desktop failure falls through to CLI ahead of VS Code", read.LiveQuota && read.Metrics.Single().Used == 40);
        desktopFailed = false;
        account = desktopAccount;
        read = (await service.RefreshAsync(settings)).Single();
        check("Copilot desktop precedes CLI", read.LiveQuota && read.Metrics.Count == 2);
        settings.Apps[0].CopilotAccountId = "selected";
        int before = calls;
        read = (await service.RefreshAsync(settings)).Single();
        check("Copilot manual account bypasses the desktop", calls == before && read.Metrics.Single().Used == 40);
        cli = null;
        read = (await service.RefreshAsync(settings)).Single();
        check("Copilot selected accounts cannot silently fall back to the shared cache", read.Metrics.Count == 0);
        settings.Apps[0].CopilotAccountId = "";
        read = (await service.RefreshAsync(settings)).Single();
        check("Signing out of Copilot restores automatic detection starting with the desktop account",
            calls == before + 1 && read.LiveQuota && read.Metrics.Count == 2);
        File.WriteAllText(cache, File.ReadAllText(cache).Replace("EXAMPLE", "other"));
        check("Copilot never merges multiple cached accounts", CopilotUsage.Cached(root, now, "track") is null);
        File.Delete(cache);

        // Settings saved by the single-selector version, including a hidden row.
        var legacy = SettingsMigrations.Read($$"""
            {"CopilotAccountId":"old-account","Apps":[{"QuotaSource":{{(int)ProviderId.Copilot}}},{"QuotaSource":{{(int)ProviderId.Copilot}},"Enabled":false}]}
            """);
        check("Copilot upgrade keeps the selection on every existing row including hidden rows",
            legacy.Apps.Count == 2 && legacy.Apps.All(a => a.CopilotAccountId == "old-account") && legacy.CopilotAccountId == "");
        var independent = legacy.Copy();
        var second = independent.Apps[1];
        second.Enabled = true;
        second.LoginRevision = Guid.NewGuid();
        second.CopilotAccountId = "other-account";
        using var accounts = new UsageService(new Desktop(), locations, clock: () => now)
        {
            CopilotCli = (id, _) => Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new
            {
                login = id, quotaSnapshots = new { chat = new { entitlementRequests = 100, usedRequests = id == "old-account" ? 17 : 63 } }
            }))
        };
        var separate = await accounts.RefreshAsync(independent);
        var columns = DashboardUsage.Columns(independent, separate);
        check("Copilot two account selectors produce separate quotas with one shared local usage history",
            columns.Count == 2 && columns[0].Quota.Metrics.Single().Used == 17 && columns[1].Quota.Metrics.Single().Used == 63
            && ReferenceEquals(columns[0].Usage, columns[1].Usage) && DashboardUsage.Statistics(independent, separate).Count == 1);
        var store = new SettingsStore(Path.Combine(root, "login-rows"));
        store.Save(independent);
        var reopened = store.Load();
        reopened.Apps.Reverse();
        check("Copilot selections survive restart and reordering and are omitted from configuration exports",
            reopened.Apps[0].CopilotAccountId == "other-account" && reopened.Apps[1].CopilotAccountId == "old-account"
            && DashboardUsage.Quota(reopened.Apps[0], separate).Metrics.Single().Used == 63
            && !ConfigBackup.SettingsText(reopened).Contains("-account\""));
        reopened.Apps[0].LoginRevision = Guid.NewGuid();
        reopened.Apps[0].CopilotAccountId = "";
        check("An in-flight Copilot read from the previous selection cannot appear after sign-out",
            DashboardUsage.Quota(reopened.Apps[0], separate).Metrics.Count == 0
            && DashboardUsage.Quota(reopened.Apps[1], separate).Metrics.Single().Used == 17);
        check("Copilot OAuth limits browser URLs to the official authorization page",
            CopilotRuntime.IsAuthorizationUrl("https://github.com/login/oauth/authorize?client_id=example")
            && !CopilotRuntime.IsAuthorizationUrl("https://github.com.evil.invalid/login/oauth/authorize")
            && !CopilotRuntime.IsAuthorizationUrl("https://github.com:8443/login/oauth/authorize"));

        static string Frame(string body) => $"Content-Length: {System.Text.Encoding.UTF8.GetByteCount(body)}\r\n\r\n{body}";
        var reply = Frame("""{"jsonrpc":"2.0","method":"notice"}""") + Frame("""{"jsonrpc":"2.0","id":1,"result":{"value":"用量"}}""");
        using var output = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(reply));
        using var input = new MemoryStream();
        var result = await new CopilotRuntime.Rpc(input, output).Call("account.list", new { }, CancellationToken.None);
        check("Copilot SDK consumes framed UTF-8 replies and skips unsolicited notifications",
            result.Get("value").Text() == "用量" && System.Text.Encoding.UTF8.GetString(input.ToArray()).Contains("account.list"));

        var speed = new CopilotSpeed();
        speed.Add(row); speed.Add(row);
        check("Copilot timing uses request duration and measured first token time", AgentSpeedFeeds.Supports("copilot")
            && speed.Timed().Single() is { Input: 2184, CacheRead: 1536, Output: 17, Timing.StreamMs: 53.25 });
        var failed = AgentHook.Plan("copilot", "copilot", "GitHub Copilot",
            JsonSerializer.Deserialize<JsonElement>("""{"sessionId":"s","toolName":"view","toolCallId":"v"}"""), false, "postToolUseFailure");
        check("Copilot tool failure releases its approval without ending the turn",
            failed.Report is { State: AgentSessionStates.Working, RequestId: "v" });
    }

    private sealed class Desktop : IDesktopSources
    {
        public IReadOnlyList<string?[]>? QueryDatabase(string db, string sql) =>
            sql.Contains("chat.setupContext") ? [["""{"copilotTrackingId":"track"}"""]] : null;
        public string? ReadCursorToken(string database) => null;
        public Task<IReadOnlyList<LocalEndpoint>> FindAntigravityAsync(CancellationToken cancellation) => throw new NotSupportedException();
    }
}
