using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using static BrimDeck.Core.WorkBuddyUsage;

namespace BrimDeck.Core;

public sealed partial class UsageService
{
    private readonly object _workBuddyLock = new();
    private readonly Dictionary<((ProviderId, Guid), string), ProviderSnapshot> _workBuddyLast = [];

    private static Edition WorkBuddyEdition(ProviderId id, Guid login)
        => login == Guid.Empty ? For(id) : For(id) with { SessionKey = login };

    private List<Session> WorkBuddySessions(Edition edition)
    {
        try { return Sessions(secrets?.Read(edition.SessionKey) ?? ""); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException or FormatException) { return []; }
    }

    private void SaveWorkBuddy(Edition edition, List<Session> sessions)
        => secrets!.Write(edition.SessionKey, sessions.Count == 1 ? sessions[0].Serialize() : JsonSerializer.Serialize(sessions));

    public bool WorkBuddyConnected(ProviderId id, Guid login = default) => WorkBuddySessions(WorkBuddyEdition(id, login)).Count > 0;

    private static (string Uid, string Enterprise) Identity(Account account) => (account.Uid, account.EnterpriseId);

    public async Task<bool> ConnectWorkBuddyAsync(ProviderId id, Func<string, bool> open, CancellationToken ct, Guid login = default)
    {
        if (secrets is null) throw new InvalidOperationException("No secrets store");
        var edition = WorkBuddyEdition(id, login);
        var (state, url) = await StartLoginAsync(_http, edition, ct);
        if (!open(url)) throw new InvalidDataException(Loc.T("无法打开默认浏览器", "The default browser could not be opened"));
        var session = await WaitForLoginAsync(_http, edition, state, ct, SignInPause);
        if (session is null) return false;
        lock (_workBuddyLock)
        {
            ct.ThrowIfCancellationRequested();
            // The new sign-in replaces the previous one, whichever account that was.
            SaveWorkBuddy(edition, [session]);
            ForgetReading((id, login));
            foreach (var key in _workBuddyLast.Keys.Where(k => k.Item1 == (id, login)).ToArray()) _workBuddyLast.Remove(key);
        }
        return true;
    }

    public void DisconnectWorkBuddy(ProviderId id, Guid login = default)
    {
        lock (_workBuddyLock)
        {
            secrets?.Delete(WorkBuddyEdition(id, login).SessionKey);
            ForgetReading((id, login));
            foreach (var key in _workBuddyLast.Keys.Where(k => k.Item1 == (id, login)).ToArray()) _workBuddyLast.Remove(key);
        }
    }

    private async Task ReadWorkBuddyAsync(ProviderSnapshot snapshot, Edition edition, DateTimeOffset now, CancellationToken ct)
    {
        var id = edition.Id;
        var name = ProviderCatalog.Name(id);
        if (snapshot.UsageAvailable) snapshot.UsageNote += Loc.T($" · 费用按模型公开单价估算，非 {name} 积分", $" · Costs estimated at public model prices, not {name} credits");
        snapshot.OmitSavedQuota = true;
        var sessions = WorkBuddySessions(edition).ToArray();
        if (sessions.Length == 0)
        {
            ForgetReading(snapshot.ReadingKey);
            snapshot.StatusLabel = Loc.T("未连接", "Not connected");
            snapshot.Status = Loc.T($"请在设置中登录 {name}", $"Sign in to {name} in settings");
            return;
        }

        // A late refresh must never reinstate a signed-out account or overwrite a newer login.
        void Update(int index, Session updated)
        {
            lock (_workBuddyLock)
            {
                var saved = Sessions(secrets!.Read(edition.SessionKey));
                var previous = sessions[index];
                int at = saved.FindIndex(s => s.AccessToken == previous.AccessToken && Identity(s.Identities()[0]) == Identity(previous.Identities()[0]));
                if (at < 0) return;
                saved[at] = updated;
                SaveWorkBuddy(edition, saved);
                sessions[index] = updated;
            }
        }

        // Before enterprise support only the personal UID was saved. Discover its other
        // memberships once, without making the old personal reader depend on a new request.
        for (int i = 0; i < sessions.Length; i++)
        {
            var old = sessions[i];
            if (old.Accounts is not null) continue;
            try
            {
                var accounts = await AccountsAsync(_http, edition, old.AccessToken, old.Domain, ct);
                if (accounts.Any(a => !a.Enterprise && a.Uid == old.Uid))
                    Update(i, old with { Accounts = accounts.OrderByDescending(a => !a.Enterprise && a.Uid == old.Uid).ToArray() });
            }
            catch (Exception ex) when (ex is RejectedException or HttpRequestException or InvalidDataException or JsonException or OperationCanceledException && !ct.IsCancellationRequested) { }
        }

        var targets = sessions.SelectMany((grant, index) => grant.Identities().Select((account, pos) => (account, index, pos)))
            .OrderBy(t => t.pos).DistinctBy(t => Identity(t.account)).OrderBy(t => t.account.Enterprise).ToList();
        bool singlePersonal = targets.Count == 1 && !targets[0].account.Enterprise;
        if (singlePersonal) ReadingFor(snapshot.ReadingKey, targets[0].account.Uid);
        else ForgetReading(snapshot.ReadingKey);

        // Refresh the current identity first. If the server rotates its token, the other
        // requests on this grant must use the replacement and must not race a second renewal.
        var results = new ProviderSnapshot[targets.Count];
        async Task ReadGrant(int index)
        {
            foreach (var (slot, target) in targets.Index().Where(pair => pair.Item.index == index).OrderBy(pair => pair.Item.pos))
                results[slot] = await ReadWorkBuddyColumnAsync(edition, sessions[index], target.account, renewed => Update(index, renewed), now, ct);
        }

        await Task.WhenAll(Enumerable.Range(0, sessions.Length).Select(ReadGrant));
        lock (_workBuddyLock)
        {
            if (!WorkBuddySessions(edition).Select(s => s.AccessToken).SequenceEqual(sessions.Select(s => s.AccessToken))) return;
            if (singlePersonal)
            {
                var account = targets[0].account;
                var column = results[0];
                snapshot.OmitSavedQuota = false;
                snapshot.AccountKey = column.AccountKey;
                if (column.LiveQuota)
                {
                    snapshot.Metrics = column.Metrics;
                    snapshot.Plan = column.Plan;
                    snapshot.PlanSource = column.PlanSource;
                    snapshot.Scope = column.Scope;
                    Connected(snapshot, column.Source, now);
                    KeepReading(snapshot, account.Uid, now);
                }
                else
                {
                    snapshot.StatusLabel = column.StatusLabel;
                    snapshot.Status = column.Status;
                    ShowLastReading(snapshot, now, retrying: column.StatusLabel == Loc.T("读取失败", "Read failed"));
                }
                return;
            }
            SetWorkBuddyColumns(snapshot, results, now);
        }
    }

    private async Task<ProviderSnapshot> ReadWorkBuddyColumnAsync(Edition edition, Session session, Account account,
        Action<Session> save, DateTimeOffset now, CancellationToken ct)
    {
        var column = new ProviderSnapshot(edition.Id)
        {
            AccountKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(account.Uid + "\0" + account.EnterpriseId)))[..24],
            AccountTitle = account.Enterprise
                ? account.Name.Length > 0 ? account.Name : Loc.T("企业版", "Enterprise")
                : Loc.T("个人版", "Personal")
        };
        try
        {
            var reading = await ReadAccountAsync(_http, edition, session, account, save, ct);
            if (reading.Metrics.Count == 0) throw new InvalidDataException();
            column.Metrics = reading.Metrics;
            column.Plan = reading.Plan;
            column.PlanSource = ProviderCatalog.Name(edition.Id) + Loc.T(" 账户", " account");
            column.Scope = "account";
            Connected(column, column.PlanSource, now);
        }
        catch (Exception ex) when (ex is RejectedException or HttpRequestException or InvalidDataException or JsonException or OperationCanceledException)
        {
            bool denied = ex is RejectedException or HttpRequestException { StatusCode: HttpStatusCode.Forbidden };
            column.StatusLabel = denied ? Loc.T("登录已失效", "Sign-in expired") : Loc.T("读取失败", "Read failed");
            column.Status = denied || ex is HttpRequestException { StatusCode: HttpStatusCode.BadRequest } && account.Enterprise
                ? Loc.T("请在设置中重新登录", "Sign in again in Settings.")
                : Loc.T("暂时无法读取积分，稍后重试", "Credits unavailable. Retrying later.");
        }
        return column;
    }

    private void SetWorkBuddyColumns(ProviderSnapshot snapshot, ProviderSnapshot[] results, DateTimeOffset now)
    {
        var id = snapshot.Id;
        var names = new Dictionary<string, int>();
        snapshot.Metrics = [];
        foreach (var column in results)
        {
            var key = (snapshot.ReadingKey, column.AccountKey);
            if (column.LiveQuota) _workBuddyLast[key] = column.Copy();
            else if (_workBuddyLast.TryGetValue(key, out var prev) && prev.QuotaTime is { } time && Recent(time, now))
            {
                column.Metrics = prev.Metrics.Where(m => StillHolds(m, now)).ToList();
                if (column.Metrics.Count > 0)
                {
                    column.Plan = prev.Plan;
                    column.IsStale = column.LiveQuota = true;
                    column.QuotaTime = column.LastSeenAt = time;
                }
            }
            var name = column.AccountTitle;
            var number = names[name] = names.GetValueOrDefault(name) + 1;
            if (number > 1) column.AccountTitle += $" {number}";
            if (column.Plan == column.AccountTitle) column.Plan = "";
            snapshot.AccountQuotas.Add(column);
            // The compact ring and its settings use one list. The dashboard keeps the
            // original, shorter labels in their individual columns.
            snapshot.Metrics.AddRange(column.Metrics.Select(m => m with
            {
                Id = column.AccountKey + "." + m.Id,
                Label = column.AccountTitle + " · " + Loc.Label(m.Label)
            }));
        }
        if (snapshot.Metrics.Count > 0)
        {
            Connected(snapshot, ProviderCatalog.Name(id), now);
            snapshot.IsStale = snapshot.AccountQuotas.Any(c => c.IsStale);
        }
        else
        {
            snapshot.StatusLabel = snapshot.AccountQuotas[0].StatusLabel;
            snapshot.Status = snapshot.AccountQuotas[0].Status;
        }
    }
}
