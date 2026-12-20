using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace BrimDeck.Core;

// WorkBuddy, WorkBuddy AI, CodeBuddy CN and CodeBuddy share the plugin sign-in and credit
// APIs. BrimDeck signs in separately at each website, without reading client credentials.
//
// Sign-in: POST /v2/plugin/auth/state?platform=<Edition.Platform> returns {state, authUrl} (<website>/login?platform&state); the
// browser opens authUrl, and GET /v2/plugin/auth/token?state= answers code 11217 until the user has signed in, then {accessToken,
// refreshToken, expiresIn, refreshExpiresIn, domain}. GET /v2/plugin/accounts lists the accounts of that sign-in; each identity
// has its own uid and, for an enterprise member, an enterpriseId. An expired token is renewed with POST /v2/plugin/auth/token/refresh (X-Refresh-Token).
//
// Quota: POST /billing/meter/get-user-resource-summary answers {SubscriptionPackageName, TotalCredits, Packages: [{PackageCode,
// CycleTotalCapacity, CycleRemainCapacity, CycleUsedCapacity}], CreditGroups: [{Kind: plan_base | plan_bonus | addon | benefit,
// Name, CycleTotalCapacity, CycleRemainCapacity, CycleUsedCapacity}]}, the numbers as strings, and no times. The packages' own
// records come from get-user-resource-paid-packages and -free-packages, which take the package codes: the current cycle
// (CycleStartTime, CycleEndTime, "yyyy-MM-dd HH:mm:ss" in China Standard Time) and the time the package is valid to
// (DeductionEndTime, milliseconds). Each kind of credits shows one of these times (KindTimesAsync).
public static class WorkBuddyUsage
{
    // CodeBuddy Code and both IDEs share one profile. Never install into a WorkBuddy profile,
    // even when WORKBUDDY_CONFIG_DIR independently overrides the other edition.
    internal static string CodeBuddyConfig(string home, Func<string, string?> variable)
    {
        var folder = ProfilePath(variable("CODEBUDDY_CONFIG_DIR"));
        if (folder is null || IsDefault(folder, home, ".workbuddy") || IsDefault(folder, home, ".workbuddy-ai")
            || WorkBuddyEdition(folder) is not null) return Path.Combine(home, ".codebuddy");
        return folder;
    }

    private static string? ProfilePath(string? value) => DataLocations.AbsolutePath(value?.Trim().Trim('"', '\'').Trim());

    private static bool IsDefault(string folder, string home, string name) =>
        Path.TrimEndingDirectorySeparator(folder).Equals(Path.Combine(home, name), StringComparison.OrdinalIgnoreCase);

    // A shared override belongs to WorkBuddy only if the snapshots identify one edition.
    // Reserve CodeBuddy's default location even when an override names that very folder.
    internal static string? ConfigOverride(string home, Func<string, string?> variable, out string? edition)
    {
        edition = null;
        var value = variable("WORKBUDDY_CONFIG_DIR");
        if (string.IsNullOrWhiteSpace(value)) value = variable("CODEBUDDY_CONFIG_DIR");
        if (ProfilePath(value) is not { } folder || IsDefault(folder, home, ".codebuddy")) return null;
        edition = WorkBuddyEdition(folder);
        return edition is null ? null : folder;
    }

    private static string? WorkBuddyEdition(string folder)
    {
        string? edition = null;
        try
        {
            var snapshots = Path.Combine(folder, "product-snapshots");
            if (!Directory.Exists(snapshots)) return null;
            foreach (var file in Directory.EnumerateFiles(snapshots, "acc-product-config-v3-*.json"))
            {
                using var doc = SharedFile.Parse(file);
                var name = doc.RootElement.Get("dataFolderName").Text();
                if (name is not (".workbuddy" or ".workbuddy-ai") || edition is not null && name != edition) return null;
                edition = name;
            }
            return edition;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    // An edition's website, the id the secrets store keeps its sign-in under (apart from the keys of the rows entered by hand), which
    // kind of credits each of its packages is (KindsFor), and the platform its sign-in names. After signing in, the international
    // website's page opens the client the platform names, and an app it does not know as vscode://; only "cli" opens nothing, so
    // both CodeBuddy sites and WorkBuddy AI use it. WorkBuddy China accepts BrimDeck directly.
    public sealed record Edition(ProviderId Id, string Origin, Guid SessionKey, IReadOnlyDictionary<string, string> PackageKinds, string Platform);
    public static readonly Edition China = new(ProviderId.WorkBuddy, "https://www.workbuddy.cn", new("6b3f1d2e-8a4c-4f57-9c1e-2d7a5b0e4f81"), KindsFor(international: false), "brimdeck");
    public static readonly Edition International = new(ProviderId.WorkBuddyAi, "https://www.workbuddy.ai", new("c41e7a90-3d52-4b8f-a6e1-95f0b2d7c368"), KindsFor(international: true), "cli");
    public static readonly Edition CodeBuddy = new(ProviderId.CodeBuddy, "https://www.codebuddy.ai", new("44bb4b13-d96e-41d0-93a1-be4483060c3f"), KindsFor(international: true), "cli");
    public static readonly Edition CodeBuddyCn = new(ProviderId.CodeBuddyCn, "https://www.codebuddy.cn", new("c4570e62-10aa-4faf-84de-8d7b4cea73f7"), KindsFor(international: false), "cli");
    public static Edition For(ProviderId id) => id switch
    {
        ProviderId.WorkBuddyAi => International, ProviderId.WorkBuddy => China,
        ProviderId.CodeBuddy => CodeBuddy, ProviderId.CodeBuddyCn => CodeBuddyCn,
        _ => throw new ArgumentOutOfRangeException(nameof(id))
    };

    public sealed record Account(string Uid, string EnterpriseId, string Name)
    {
        [System.Text.Json.Serialization.JsonIgnore]
        public bool Enterprise => EnterpriseId.Length > 0;
    }

    // One browser grant can list several identities. Keep its current identity first so a separate
    // enterprise sign-in takes precedence over a membership also listed by the personal sign-in.
    public sealed record Session(string AccessToken, string RefreshToken, string Uid, string Domain)
    {
        public Account[]? Accounts { get; init; }
        internal Account[] Identities() => Accounts is { Length: > 0 } ? Accounts : [new(Uid, "", "")];

        public string Serialize() => JsonSerializer.Serialize(this);
        public static Session? Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            try { return JsonSerializer.Deserialize<Session>(text) is { AccessToken.Length: > 0, Uid.Length: > 0 } session ? session : null; }
            catch (JsonException) { return null; }
        }
    }

    // One sign-in per website, as with every other source; a new one replaces it. Earlier versions kept a list of sign-ins,
    // appending each new one, so of a saved list only the latest counts.
    internal static List<Session> Sessions(string text)
    {
        if (!text.TrimStart().StartsWith('[')) return Session.Parse(text) is { } one ? [one] : [];
        try { return JsonSerializer.Deserialize<List<Session>>(text) is { Count: > 0 } all ? [all[^1]] : []; }
        catch (JsonException) { return []; }
    }

    // The website refused the sign-in (HTTP 401), or a renewal was refused.
    public sealed class RejectedException() : Exception("HTTP 401");

    public sealed record Reading(List<UsageMetric> Metrics, string Plan);

    // Starts a sign-in: the address to open in the browser and the state to wait on. The address must be the website's own
    // login page for this state, so a changed answer never sends the browser elsewhere.
    public static async Task<(string State, string Url)> StartLoginAsync(HttpClient http, Edition edition, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{edition.Origin}/v2/plugin/auth/state?platform={edition.Platform}") { Content = Json("{}") };
        request.Headers.TryAddWithoutValidation("X-No-Authorization", "true");
        request.Headers.TryAddWithoutValidation("X-No-User-Id", "true");
        using var doc = await SendAsync(http, request, ct);
        var data = doc.RootElement.Get("data");
        string state = data.Get("state").Text(), link = data.Get("authUrl").Text();
        if (doc.RootElement.Get("code").Number() != 0 || state.Length == 0) throw new InvalidDataException(Loc.T($"{ProviderCatalog.Name(edition.Id)} 官网暂时无法创建登录请求", $"The {ProviderCatalog.Name(edition.Id)} website cannot start a sign-in right now"));
        if (!LoginUrlMatches(edition, link, state)) throw new InvalidDataException(Loc.T($"{ProviderCatalog.Name(edition.Id)} 官网返回的登录地址无效", $"The {ProviderCatalog.Name(edition.Id)} website returned an invalid sign-in address"));
        return (state, link);
    }

    public static bool LoginUrlMatches(Edition edition, string link, string state) =>
        Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.GetLeftPart(UriPartial.Authority) == edition.Origin && uri.AbsolutePath == "/login"
        && uri.Query.TrimStart('?').Split('&').Any(pair => pair == "state=" + Uri.EscapeDataString(state));

    // Waits for the user to finish signing in, up to ten minutes, then lists the authorized identities. Null when the time ran out.
    public static async Task<Session?> WaitForLoginAsync(HttpClient http, Edition edition, string state, CancellationToken ct, Func<TimeSpan, CancellationToken, Task>? pause = null)
    {
        var until = DateTime.UtcNow.AddMinutes(10);
        while (DateTime.UtcNow < until)
        {
            await (pause ?? Task.Delay)(TimeSpan.FromSeconds(2), ct);
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{edition.Origin}/v2/plugin/auth/token?state={Uri.EscapeDataString(state)}");
            request.Headers.TryAddWithoutValidation("X-No-Authorization", "true");
            JsonDocument doc;
            try { doc = await SendAsync(http, request, ct, allowBadRequest: true); }
            // A poll that could not get through, or took too long, is simply tried again.
            catch (HttpRequestException ex) when (ex.StatusCode is null) { continue; }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { continue; }
            using (doc)
            {
                if (doc.RootElement.Get("code").Number() == 11217) continue;
                if (doc.RootElement.Get("code").Number() != 0) throw new InvalidDataException(Loc.T($"{ProviderCatalog.Name(edition.Id)} 登录请求已失效，请重新登录", $"The {ProviderCatalog.Name(edition.Id)} sign-in request has expired. Sign in again."));
                var auth = doc.RootElement.Get("data");
                string token = auth.Get("accessToken").Text(), refresh = auth.Get("refreshToken").Text(), domain = auth.Get("domain").Text();
                if (token.Length == 0) throw new InvalidDataException(Loc.T($"{ProviderCatalog.Name(edition.Id)} 官网没有返回登录凭据", $"The {ProviderCatalog.Name(edition.Id)} website returned no sign-in"));
                var accounts = await AccountsAsync(http, edition, token, domain, ct);
                return new Session(token, refresh, accounts[0].Uid, domain) { Accounts = accounts };
            }
        }
        return null;
    }

    internal static async Task<Account[]> AccountsAsync(HttpClient http, Edition edition, string token, string domain, CancellationToken ct)
    {
        using var request = Authorized(edition, HttpMethod.Get, "/v2/plugin/accounts", token, "", domain);
        using var doc = await SendAsync(http, request, ct);
        var accounts = new List<(Account Account, int Priority)>();
        if (doc.RootElement.Get("code").Number() == 0)
            foreach (var row in doc.RootElement.Get("data").Get("accounts").Items())
            {
                var uid = row.Get("uid").Text().Trim();
                var field = row.Get("enterpriseId");
                var enterprise = field.ValueKind == JsonValueKind.Number ? field.GetRawText() : field.Text().Trim();
                if (enterprise == "personal") enterprise = "";
                bool currentEnterprise = row.Get("isCurrentOneIdEnterprise").ValueKind == JsonValueKind.True;
                if (uid.Length == 0 || uid.Any(char.IsControl) || enterprise.Any(char.IsControl)) continue;
                if (enterprise.Length == 0 && (currentEnterprise || row.Get("type").Text() is "ultimate" or "exclusive" or "enterprise")) continue;
                var name = row.Get("enterpriseName").Text().Trim();
                if (name.Length == 0) name = row.Get("enterprise").Get("name").Text().Trim();
                var current = currentEnterprise || row.Get("isCurrentOneIdPersonal").ValueKind == JsonValueKind.True;
                accounts.Add((new(uid, enterprise, name), current ? 0 : row.Get("lastLogin").ValueKind == JsonValueKind.True ? 1 : 2));
            }
        if (accounts.Count == 0) throw new InvalidDataException(Loc.T($"{ProviderCatalog.Name(edition.Id)} 没有返回可用账号，请在官网确认登录身份。", $"{ProviderCatalog.Name(edition.Id)} returned no usable accounts. Check the identity on the website."));
        return accounts.OrderBy(x => x.Priority).Select(x => x.Account).DistinctBy(x => (x.Uid, x.EnterpriseId)).ToArray();
    }

    // Reads the credits with the session; a refused token is renewed once and the new session handed to save before the credits
    // are read again, since the website may replace the refresh token as well.
    public static async Task<Reading> ReadAsync(HttpClient http, Edition edition, Session session, Action<Session> save, CancellationToken ct)
    {
        return await ReadAccountAsync(http, edition, session, session.Identities()[0], save, ct);
    }

    internal static async Task<Reading> ReadAccountAsync(HttpClient http, Edition edition, Session session, Account account, Action<Session> save, CancellationToken ct)
    {
        async Task<Reading> Read(Session grant) => account.Enterprise
            ? await EnterpriseAsync(http, edition, grant, account, ct)
            : await ReadOnceAsync(http, edition, grant with { Uid = account.Uid }, ct);
        try { return await Read(session); }
        catch (RejectedException) when (session.RefreshToken.Length > 0 && account == session.Identities()[0])
        {
            var renewed = await RenewAsync(http, edition, session, ct);
            save(renewed);
            return await Read(renewed);
        }
    }

    private static async Task<Session> RenewAsync(HttpClient http, Edition edition, Session session, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{edition.Origin}/v2/plugin/auth/token/refresh") { Content = Json("{}") };
        request.Headers.TryAddWithoutValidation("X-Refresh-Token", session.RefreshToken);
        request.Headers.TryAddWithoutValidation("X-Auth-Refresh-Source", "plugin");
        if (session.Domain.Length > 0) request.Headers.TryAddWithoutValidation("X-Domain", session.Domain);
        // A refresh token the website no longer accepts is answered with HTTP 401 (code 12153, "refresh token failed"); 403 is
        // read the same way. Other failures, such as a 400 for a request without a refresh token, are not a lost sign-in.
        JsonDocument doc;
        try { doc = await SendAsync(http, request, ct); }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.Forbidden) { throw new RejectedException(); }
        using (doc)
        {
            var data = doc.RootElement.Get("data");
            var token = data.Get("accessToken").Text();
            if (doc.RootElement.Get("code").Number() != 0 || token.Length == 0) throw new RejectedException();
            var refresh = data.Get("refreshToken").Text();
            var domain = data.Get("domain").Text();
            return session with { AccessToken = token, RefreshToken = refresh.Length > 0 ? refresh : session.RefreshToken, Domain = domain.Length > 0 ? domain : session.Domain };
        }
    }

    // The desktop client uses /v2 and the account page uses the unversioned route. Both
    // refer to this member's allowance, not the entire organization's balance.
    private static async Task<Reading> EnterpriseAsync(HttpClient http, Edition edition, Session session, Account account, CancellationToken ct)
    {
        const string path = "/billing/meter/get-enterprise-user-usage";
        async Task<JsonDocument> Fetch(string route)
        {
            using var request = Authorized(edition, HttpMethod.Post, route, session.AccessToken, account.Uid, session.Domain, "{}");
            request.Headers.Add("X-Enterprise-Id", account.EnterpriseId);
            request.Headers.Add("X-Tenant-Id", account.EnterpriseId);
            return await SendAsync(http, request, ct);
        }
        JsonDocument doc;
        try { doc = await Fetch("/v2" + path); }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed)
        { doc = await Fetch(path); }
        using (doc)
        {
            var data = doc.RootElement;
            for (int depth = 0; depth < 2; depth++)
            {
                if (data.Get("code").Number() is not (null or 0)) throw new InvalidDataException();
                if (data.Get("data").ValueKind != JsonValueKind.Object) break;
                data = data.Get("data");
            }
            return ParseEnterprise(data);
        }
    }

    internal static Reading ParseEnterprise(JsonElement data)
    {
        static decimal Credits(JsonElement value) =>
            decimal.TryParse(value.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var amount) && amount >= 0
                ? amount : throw new InvalidDataException();
        static DateTimeOffset? Time(JsonElement v) => CycleEnd(v.Text()) ?? v.Date();
        if (data.ValueKind != JsonValueKind.Object) throw new InvalidDataException();
        var limit = data.TryGetProperty("limitNum", out var value) ? value : data.Get("limit_num");
        bool unlimited = limit.Number() == -1;
        var credit = data.TryGetProperty("credit", out value) ? value : data.Get("used_num");
        var used = credit.ValueKind == JsonValueKind.Undefined ? 0 : Credits(credit);
        var reset = Time(data.Get("cycleEndTime"))?.AddSeconds(1) ?? Time(data.Get("cycleResetTime"));
        var gift = data.Get("exclusiveGift");
        var metrics = new List<UsageMetric>();
        if (gift.Get("hasGift").ValueKind == JsonValueKind.True && gift.Get("totalCredits").Number() > 0)
        {
            var total = Credits(gift.Get("totalCredits"));
            var spent = gift.Get("usedCredits").Number() is not null ? Credits(gift.Get("usedCredits"))
                : gift.Get("remainCredits").Number() is not null ? Math.Max(0, total - Credits(gift.Get("remainCredits"))) : 0;
            metrics.Add(new(MetricKind.Count, Loc.T("专属赠送积分", "Gift credits"))
            {
                Id = "gift", Total = total, Used = spent, Unit = "积分", ResetAt = Time(gift.Get("nextResetAt"))?.AddSeconds(1), ExpiresAt = Time(gift.Get("expireAt"))
            });
        }
        var label = Loc.T("企业积分", "Enterprise credits");
        metrics.Add(unlimited
            ? new(MetricKind.Spend, label) { Id = "enterprise", Amount = used, Unit = "积分", Unlimited = true, ResetAt = reset }
            : new(MetricKind.Count, label) { Id = "enterprise", Total = Credits(limit), Used = used, Unit = "积分", ResetAt = reset });
        return new(metrics, Loc.T("企业版", "Enterprise"));
    }

    private static async Task<Reading> ReadOnceAsync(HttpClient http, Edition edition, Session session, CancellationToken ct)
    {
        using var request = Authorized(edition, HttpMethod.Post, "/billing/meter/get-user-resource-summary", session.AccessToken, session.Uid, session.Domain, "{}");
        using var summary = await SendAsync(http, request, ct);
        if (summary.RootElement.Get("code").Number() != 0) throw new InvalidDataException(Loc.T($"{ProviderCatalog.Name(edition.Id)} 没有返回积分", $"{ProviderCatalog.Name(edition.Id)} returned no credits"));
        var data = summary.RootElement.Get("data");
        var codes = data.Get("Packages").Items().Select(p => p.Get("PackageCode").Text()).Where(edition.PackageKinds.ContainsKey).Distinct().ToList();
        var times = new Dictionary<string, KindTime>();
        // The times are a nicety: when they cannot be read, the credits are shown without them.
        if (codes.Count > 0)
            try { times = await KindTimesAsync(http, edition, session, codes, DateTimeOffset.UtcNow, ct); }
            catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or JsonException or OperationCanceledException && !ct.IsCancellationRequested) { }
        return Parse(data, times);
    }

    // Which kind of credits (CreditGroups' Kind) each package is, as the WorkBuddy 5.9 clients sort them: the plan itself (monthly and
    // yearly plans and their trials, the youth, advanced, flagship and BuddyOne plans, and the international free plan), the plan's
    // bonus, credit packs bought, and growth and activity credits. The China edition counts the trial plan (体验版, 008) as the plan;
    // the international edition counts it, and the gift package (006), as reward credits. Packages sorted into none, such as the
    // China edition's daily free credits, are left out.
    private static Dictionary<string, string> KindsFor(bool international)
    {
        var kinds = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var code in new[] { "TCACA_code_002_AkiJS3ZHF5", "TCACA_code_005_maRGyrHhw1", "TCACA_code_003_FAnt7lcmRT", "TCACA_code_023_4xbGhMrE6q",
            "TCACA_code_026_BaESVICNoi", "TCACA_code_027_0FCGVA6vSa", "TCACA_code_043_6oIkxT7Z0S", "TCACA_code_035_ArVxJcGDsm",
            "TCACA_code_039_KRcQj7wUat", "TCACA_code_040_mi9rCYg46x" }) kinds[code] = "plan_base";
        foreach (var code in new[] { "TCACA_code_028_NtpWi0jzXs", "TCACA_code_037_WxOD3MpI2o" }) kinds[code] = "plan_bonus";
        foreach (var code in new[] { "TCACA_code_009_0XmEQc2xOf", "TCACA_code_038_OhvqZtiPKr", "TCACA_code_036_lupO5WgNdG" }) kinds[code] = "addon";
        foreach (var code in new[] { "TCACA_code_007_nzdH5h4Nl0", "TCACA_code_029_6wCGEWquYy", "TCACA_code_030_BjSt89qTvr" }) kinds[code] = "benefit";
        kinds["TCACA_code_008_cfWoLwvjU4"] = international ? "benefit" : "plan_base";
        if (international) kinds["TCACA_code_006_DbXS0lrypC"] = "benefit";
        return kinds;
    }

    // The one time each kind of credits shows, as the WorkBuddy client shows it: the plan's credits and its bonus renew when their
    // cycle ends, so they show when the earliest cycle ends (one second after its last second, "2026-11-30 23:59:59" → 12-01 00:00);
    // bought and activity credits do not renew, so they show when the first package still in use expires (DeductionEndTime).
    public sealed record KindTime(DateTimeOffset? Reset, DateTimeOffset? Expires, DateTimeOffset? Start = null);

    public static async Task<Dictionary<string, KindTime>> KindTimesAsync(HttpClient http, Edition edition, Session session, List<string> codes, DateTimeOffset now, CancellationToken ct)
    {
        var today = now.ToOffset(ChinaTime);
        var records = new List<(string Kind, DateTimeOffset? CycleStart, DateTimeOffset? CycleEnd, DateTimeOffset? Expires)>();
        foreach (var (path, extra) in new (string, Dictionary<string, object>)[]
        {
            ("/billing/meter/get-user-resource-paid-packages", new() { ["NeedRenewInfo"] = true }),
            ("/billing/meter/get-user-resource-free-packages", new() { ["SlicePeriodStartTime"] = today.ToString("yyyy-MM-dd 00:00:00", CultureInfo.InvariantCulture),
                ["SlicePeriodEndTime"] = today.ToString("yyyy-MM-dd 23:59:59", CultureInfo.InvariantCulture) }),
        })
        {
            var body = new Dictionary<string, object> { ["PageNumber"] = 1, ["PageSize"] = 200, ["PackageCodes"] = codes, ["Status"] = new[] { 0, 3 } };
            foreach (var (key, value) in extra) body[key] = value;
            using var request = Authorized(edition, HttpMethod.Post, path, session.AccessToken, session.Uid, session.Domain, JsonSerializer.Serialize(body));
            using var doc = await SendAsync(http, request, ct);
            foreach (var account in doc.RootElement.Get("data").Get("Accounts").Items())
                if (edition.PackageKinds.TryGetValue(account.Get("PackageCode").Text(), out var kind))
                    records.Add((kind, CycleEnd(account.Get("CycleStartTime").Text()), CycleEnd(account.Get("CycleEndTime").Text()), Milliseconds(account.Get("DeductionEndTime"))));
        }
        var times = new Dictionary<string, KindTime>();
        foreach (var group in records.GroupBy(r => r.Kind))
        {
            if (group.Key is "plan_base" or "plan_bonus")
            {
                var earliest = group.Where(r => r.CycleEnd > now).OrderBy(r => r.CycleEnd).ThenBy(r => r.CycleStart is null ? 1 : 0).FirstOrDefault();
                if (earliest.CycleEnd is { } end) times[group.Key] = new(end.AddSeconds(1), null, earliest.CycleStart);
            }
            else if (group.Select(r => r.Expires).Where(end => end > now).Min() is { } expires)
            {
                times[group.Key] = new(null, expires);
            }
        }
        return times;
    }

    private static readonly TimeSpan ChinaTime = TimeSpan.FromHours(8);
    public static DateTimeOffset? CycleEnd(string text) =>
        DateTime.TryParseExact(text, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var local) ? new DateTimeOffset(local, ChinaTime) : null;
    private static DateTimeOffset? Milliseconds(JsonElement value) =>
        value.Number() is { } ms && ms > 0 && ms < 253402300799999 ? DateTimeOffset.FromUnixTimeMilliseconds((long)ms) : null;

    // One metric for each kind of credits the account has: the plan's own, the plan's bonus, bought and rewarded, each with the
    // time its kind shows (KindTimesAsync). Without CreditGroups the packages are added up into one.
    public static Reading Parse(JsonElement data, IReadOnlyDictionary<string, KindTime>? times = null)
    {
        var metrics = new List<UsageMetric>();
        static decimal Amount(JsonElement row, string field) => (decimal)Math.Max(0, row.Get(field).Number() ?? 0);
        void Add(string id, string label, decimal total, decimal left, KindTime? time = null)
        {
            if (total <= 0 && left <= 0) return;
            total = Math.Max(total, left);
            metrics.Add(new UsageMetric(MetricKind.Count, label) { Id = id, Unit = "积分", Total = total, Used = total - left, Start = time?.Start, ResetAt = time?.Reset, ExpiresAt = time?.Expires });
        }
        var groups = data.Get("CreditGroups");
        if (groups.ValueKind == JsonValueKind.Array)
            foreach (var group in groups.EnumerateArray())
            {
                var kind = group.Get("Kind").Text();
                var label = kind switch { "plan_base" => "套餐积分", "plan_bonus" => "套餐赠送积分", "addon" => "购买积分", "benefit" => "奖励积分", _ => group.Get("Name").Text() };
                if (label.Length == 0) continue;
                Add(kind.Length > 0 ? kind : label, label, Amount(group, "CycleTotalCapacity"), Amount(group, "CycleRemainCapacity"), times?.GetValueOrDefault(kind));
            }
        else
        {
            decimal total = 0, left = 0;
            foreach (var row in data.Get("Packages").Items()) { total += Amount(row, "CycleTotalCapacity"); left += Amount(row, "CycleRemainCapacity"); }
            Add("credits", "积分", total, left);
        }
        return new(metrics, data.Get("SubscriptionPackageName").Text());
    }

    private static HttpRequestMessage Authorized(Edition edition, HttpMethod method, string path, string token, string uid, string domain, string? body = null)
    {
        var request = new HttpRequestMessage(method, edition.Origin + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (uid.Length > 0) request.Headers.TryAddWithoutValidation("X-User-Id", uid);
        if (domain.Length > 0) request.Headers.TryAddWithoutValidation("X-Domain", domain);
        request.Headers.TryAddWithoutValidation("Accept-Language", Loc.Language.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? "zh" : "en");
        if (body is not null) request.Content = Json(body);
        return request;
    }

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    // A 401 is a refused sign-in; other failures keep their status. allowBadRequest reads the body of a 400, which the sign-in
    // poll answers while it waits.
    private static async Task<JsonDocument> SendAsync(HttpClient http, HttpRequestMessage request, CancellationToken ct, bool allowBadRequest = false)
    {
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.UserAgent.ParseAdd("BrimDeck/1.0");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct); deadline.CancelAfter(TimeSpan.FromSeconds(15));
        using var response = await http.SendAsync(request, deadline.Token);
        if (response.StatusCode == HttpStatusCode.Unauthorized) throw new RejectedException();
        if (!response.IsSuccessStatusCode && !(allowBadRequest && response.StatusCode == HttpStatusCode.BadRequest))
            throw new HttpRequestException($"HTTP {(int)response.StatusCode}", null, response.StatusCode);
        var bytes = await response.Content.ReadAsByteArrayAsync(deadline.Token);
        if (bytes.Length > 2 << 20) throw new InvalidDataException(Loc.T("网站返回的数据过大", "The website returned too much data"));
        return JsonDocument.Parse(bytes);
    }
}
