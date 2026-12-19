using System.ComponentModel;
using System.Text.Json;
using BrimDeck.Core.Agents;

namespace BrimDeck.Core;

internal static class CopilotUsage
{
    // Only show a cached Copilot response matching the VS Code profile. Other clients use this cache too.
    internal static (JsonElement Data, DateTimeOffset Time)? VsCode(DataLocations locations, IDesktopSources desktop, DateTimeOffset now)
    {
        foreach (var editor in new[] { "Code", "Code - Insiders" })
        {
            try
            {
                string folder = desktop.UserDataDirectory(editor) ?? Path.Combine(locations.EditorAppData ?? locations.Roaming, editor);
                string database = Path.Combine(folder, "User", "globalStorage", "state.vscdb");
                var rows = desktop.QueryDatabase(database, "SELECT value FROM ItemTable WHERE key='chat.setupContext' LIMIT 1");
                if (rows is not [{ Length: 1 }] || rows[0][0] is not { Length: > 0 } json) continue;
                using var doc = JsonDocument.Parse(json);
                var tracking = doc.RootElement.Get("copilotTrackingId").Text();
                if (tracking.Length > 0 && Cached(locations.Local, now, tracking) is { } result) return result;
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        }
        return null;
    }

    // Copilot keeps one disposable response per identity/credential. Never combine accounts or present a cache hit as live.
    internal static (JsonElement Data, DateTimeOffset Time)? Cached(string local, DateTimeOffset now, string tracking)
    {
        string path = Path.Combine(local, "copilot", "copilot-user-cache.json");
        if (!File.Exists(path)) return null;
        using var file = SharedFile.Open(path);
        if (file.Length > 4 * 1024 * 1024) return null;
        using var doc = JsonDocument.Parse(file, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
        var cache = doc.RootElement.Get("copilotUserCache");
        if (cache.ValueKind != JsonValueKind.Object) return null;
        (JsonElement Data, DateTimeOffset Time)? latest = null;
        foreach (var item in cache.EnumerateObject())
        {
            var raw = item.Value.Get("response");
            if (tracking.Length == 0 || raw.Get("analytics_tracking_id").Text() != tracking) continue;
            var reset = raw.Get("quota_reset_date_utc").Date() ?? raw.Get("quota_reset_date").Date();
            if (raw.Get("login").Text().Length == 0 || raw.Get("quota_snapshots").ValueKind != JsonValueKind.Object ||
                item.Value.Get("retrievedAt").Date() is not { } at || at > now || now - at > TimeSpan.FromDays(7) || reset <= now) continue;
            if (latest is { } saved)
            {
                if (!string.Equals(saved.Data.Get("login").Text(), raw.Get("login").Text(), StringComparison.OrdinalIgnoreCase)) return null;
                if (saved.Time >= at) continue;
            }
            latest = (raw.Clone(), at);
        }
        return latest;
    }

    // The desktop app stores its default account id in data.db, and its github.com OAuth grant in the Windows vault.
    // Only use that exact entry for the fixed first-party endpoint. Never persist the grant or pass it to another process.
    internal static async Task<JsonElement?> DesktopAsync(string home, IDesktopSources desktop, HttpClient http, CancellationToken ct)
    {
        var database = Path.Combine(home, "data.db");
        if (home.Length == 0 || !File.Exists(database)) return null;
        var rows = desktop.QueryDatabase(database, "SELECT id FROM accounts WHERE host='github.com' AND kind='github' AND is_default=1 LIMIT 2");
        if (rows is not [{ Length: 1 }] || !Guid.TryParseExact(rows[0][0], "D", out var id)) return null;
        var token = WindowsCredential.Read(id + ".github-copilot-app");
        if (token is null || !token.StartsWith("gho_", StringComparison.Ordinal) || token.Length is < 24 or > 256 ||
            !token.Skip(4).All(char.IsAsciiLetterOrDigit)) return null;
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/copilot_internal/user");
        request.Headers.UserAgent.ParseAdd("BrimDeck");
        request.Headers.Authorization = new("Bearer", token);
        using var answer = await http.SendAsync(request, ct);
        if (answer.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden) return null;
        answer.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await answer.Content.ReadAsStreamAsync(ct));
        return doc.RootElement.Clone();
    }

    internal static void Apply(ProviderSnapshot snapshot, JsonElement root)
    {
        bool sdk = root.Get("quotaSnapshots").ValueKind == JsonValueKind.Object;
        var quotas = root.Get(sdk ? "quotaSnapshots" : "quota_snapshots");
        if (quotas.ValueKind != JsonValueKind.Object) throw new InvalidDataException();
        var reset = root.Get("quota_reset_date_utc").Date() ?? root.Get("quota_reset_date").Date();
        // The free SKU also reports copilot_plan = individual.
        snapshot.Plan = root.Get("access_type_sku").Text() == "free_limited_copilot" ? "Copilot Free" : root.Get("copilot_plan").Text() switch
        {
            "individual_edu" => "Copilot Student", "individual_max" => "Copilot Max",
            "individual" => "Copilot Pro", "individual_pro" => "Copilot Pro+", "business" => "Copilot Business",
            "enterprise" => "Copilot Enterprise", "free" => "Copilot Free", var plan => plan
        };
        var metrics = new List<UsageMetric>();
        foreach (var key in new[] { "premium_interactions", "chat", "completions" })
        {
            var q = quotas.Get(key);
            if (q.ValueKind != JsonValueKind.Object) continue;
            bool credits = key != "completions" && (q.Get("token_based_billing").ValueKind == JsonValueKind.True ||
                q.Get("token_based_billing").ValueKind == JsonValueKind.Undefined && root.Get("token_based_billing").ValueKind == JsonValueKind.True);
            string label = key switch
            {
                "completions" => Loc.T("代码补全", "Completions"),
                "chat" when sdk => Loc.T("对话额度", "Chat quota"),
                "premium_interactions" when sdk => Loc.T("高级额度", "Premium quota"),
                "chat" => credits ? Loc.T("对话 AI 积分", "Chat AI credits") : Loc.T("对话请求", "Chat requests"),
                _ => credits ? Loc.T("AI 积分", "AI credits") : Loc.T("高级请求", "Premium requests")
            };
            string id = "copilot:" + key;
            if (q.Get(sdk ? "isUnlimitedEntitlement" : "unlimited").ValueKind == JsonValueKind.True || sdk && q.Get("entitlementRequests").Number() == -1)
            {
                metrics.Add(new(MetricKind.Text, label) { Id = id, Value = Loc.T("无上限", "Unlimited"), Unlimited = true });
                continue;
            }
            // A disabled quota is returned as a zero-sized placeholder even when the other quotas are active.
            if (q.Get(sdk ? "entitlementRequests" : "entitlement").Number() is not double allowance || allowance is <= 0 or > 1e15) continue;
            decimal total = (decimal)allowance;
            double? left = q.Get("quota_remaining").Number() ?? q.Get("remaining").Number();
            decimal used;
            if (sdk && q.Get("usedRequests").Number() is double spent && spent is >= 0 and <= 1e15) used = (decimal)spent;
            else if (left is >= -1e15 and <= 1e15) used = Math.Max(0, total - (decimal)left.Value);
            else if (q.Get(sdk ? "remainingPercentage" : "percent_remaining").Number() is double percent && percent is >= 0 and <= 100)
                used = total * (100 - (decimal)percent) / 100;
            else continue;
            metrics.Add(new(MetricKind.Count, label)
            {
                Id = id, Unit = sdk && key != "completions" ? "" : credits ? "积分" : "次", Total = total, Used = used,
                ResetAt = sdk ? q.Get("resetDate").Date() : q.Get("quota_reset_at").Number() is > 0 ? q.Get("quota_reset_at").Date() : reset
            });
        }
        snapshot.Metrics = metrics;
    }
}

public sealed partial class UsageService
{
    internal Func<CancellationToken, Task<JsonElement?>>? CopilotAccount { get; init; }
    internal Func<string?, CancellationToken, Task<JsonElement?>>? CopilotCli { get; init; }

    private async Task ReadCopilotAsync(ProviderSnapshot snapshot, DateTimeOffset now, CancellationToken ct)
    {
        // The on-disk totals are machine-wide, but a previous account's quota must not follow an account switch.
        snapshot.OmitSavedQuota = true;
        snapshot.Configurations.Add(_copilotAccountId ?? "");
        bool selected = !string.IsNullOrEmpty(_copilotAccountId);
        bool failed = false;
        async Task<bool> TryRead(string source, Func<Task<JsonElement?>> read, DateTimeOffset? cachedAt = null)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (await read() is not { } root) return false;
                CopilotUsage.Apply(snapshot, root);
                if (snapshot.Metrics.Count == 0) { snapshot.Plan = ""; return false; }
                var login = root.Get("login").Text();
                snapshot.PlanSource = source;
                snapshot.Source = login.Length > 0 ? source + " · " + login : source;
                if (cachedAt is null) Connected(snapshot, snapshot.Source, now);
                else
                {
                    snapshot.IsStale = true;
                    snapshot.QuotaTime = cachedAt;
                    snapshot.StatusLabel = Loc.T("本机快照", "Local snapshot");
                    snapshot.Status = Loc.T("显示 Copilot 上次保存的配额，可能已过时。", "Last saved by Copilot. Quotas may have changed.");
                }
                return true;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is IOException or JsonException or Win32Exception
                or UnauthorizedAccessException or HttpRequestException or InvalidDataException or OperationCanceledException)
            { failed = true; return false; }
        }

        if (!selected && await TryRead(Loc.T("Copilot 桌面版", "Copilot app"),
            () => CopilotAccount?.Invoke(ct) ?? CopilotUsage.DesktopAsync(_locations.CopilotHome, desktop, _http, ct))) return;

        if (await TryRead(selected ? Loc.T("手动登录的 Copilot 账户", "Selected Copilot account") : "Copilot CLI", () =>
        {
            if (CopilotCli is not null) return CopilotCli(_copilotAccountId, ct);
            return CopilotRuntime.Find(_locations, AgentPaths.Current()) is { } path
                ? CopilotRuntime.QuotaAsync(path, _copilotAccountId, ct) : Task.FromResult<JsonElement?>(null);
        })) return;

        if (!selected && CopilotUsage.VsCode(_locations, desktop, now) is { } cache &&
            await TryRead("VS Code · Copilot", () => Task.FromResult<JsonElement?>(cache.Data), cache.Time)) return;

        snapshot.StatusLabel = failed ? Loc.T("读取失败", "Read failed") : Loc.T("未连接", "Not connected");
        snapshot.Status = selected
            ? Loc.T("无法读取已选择的 Copilot 账户，请退出登录后重试。", "Cannot read the selected Copilot account. Sign out and try again.")
            : Loc.T("请在 Copilot 中登录并使用一次，或在配额来源中登录。", "Sign in and use Copilot, or sign in under Quota source.");
    }
}
