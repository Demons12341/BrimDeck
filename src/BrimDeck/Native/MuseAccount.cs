using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using BrimDeck.Core;

namespace BrimDeck.Native;

// The Muse account BrimDeck signs in to for its weekly allowance (MuseUsage). The sign-in runs on muse.ai in a browser window with a
// profile of its own in a new folder. muse.ai signs in with a phone number or an email address, not with Google, which refuses a
// browser that can be debugged; so the window is watched over a local DevTools port and closes by itself once muse.ai accepts the
// sign-in. When the user closes it first, the profile is opened again without a window to read the cookies it kept. The folder is
// deleted afterwards. The browser the user normally runs, its profile and the sign-in the Muse desktop app keeps are never touched.
// Each row's session has a DPAPI-protected file of its own.
public sealed class MuseAccount(string folder)
{
    private readonly object _gate = new();
    private string FilePath(Guid login) => Path.Combine(folder, login == Guid.Empty ? "muse-session.dat" : $"muse-session-{login:N}.dat");

    public bool SignedIn(Guid login) => File.Exists(FilePath(login));

    public string? Read(Guid login)
    {
        lock (_gate) return ProtectedFile.ReadText(FilePath(login));
    }

    // Replaces the session of a row still signed in; one signed out while its quota was read stays signed out.
    public void Renew(Guid login, string session)
    {
        lock (_gate) if (SignedIn(login)) ProtectedFile.WriteText(FilePath(login), session);
    }

    public void SignOut(Guid login)
    {
        lock (_gate) { try { File.Delete(FilePath(login)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
    }

    // A failure the settings page shows as it is.
    public sealed class SignInException(string message) : Exception(message);

    // Opens muse.ai and waits up to ten minutes for a sign-in; the session is saved once the quota was read with it. reading is called,
    // on any thread, when the window is done with and the quota is being read, which can take some seconds.
    public async Task SignInAsync(Guid login, Action reading, CancellationToken cancellation)
    {
        var browser = MiMoAccount.FindBrowser() ?? throw new SignInException(Loc.T("未找到 Chrome 或 Edge，无法打开登录页", "Chrome or Edge was not found, so the sign-in page cannot be opened."));
        var profiles = Path.Combine(folder, "muse-sign-in");
        // A profile an earlier sign-in could not delete (its browser still held it) goes now; each sign-in uses a new one.
        if (Directory.Exists(profiles))
            foreach (var stale in Directory.GetDirectories(profiles))
                if (Directory.GetCreationTimeUtc(stale) < DateTime.UtcNow.AddHours(-1)) _ = Task.Run(() => DoubaoQuotaAccount.Delete(stale));
        var profile = Path.Combine(profiles, Convert.ToHexString(RandomNumberGenerator.GetBytes(8)));
        Directory.CreateDirectory(profile);
        Process? window = null;
        try
        {
            window = Start(browser, profile, "--remote-debugging-port=0", "--new-window", MuseUsage.Origin + "/");
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(TimeSpan.FromMinutes(10));
            using var http = MuseUsage.CreateClient();
            var session = await WatchAsync(window, profile, http, deadline.Token);
            reading();
            session ??= await ReadClosedAsync(window, browser, profile, deadline.Token);
            session = await QuotaAsync(http, session, deadline.Token);
            cancellation.ThrowIfCancellationRequested();
            lock (_gate) ProtectedFile.WriteText(FilePath(login), session.Serialize());
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        { throw new SignInException(Loc.T("登录等待超时，请重新登录", "Signing in took too long. Sign in again.")); }
        catch (DoubaoQuotaAccount.SignInException ex) { throw new SignInException(ex.Message); }
        finally
        {
            End(window);
            _ = Task.Run(() => DoubaoQuotaAccount.Delete(profile));
        }
    }

    private static Process Start(string browser, string profile, params string[] arguments)
    {
        var start = new ProcessStartInfo(browser) { UseShellExecute = false };
        foreach (var argument in new[] { "--user-data-dir=" + profile, "--no-first-run", "--no-default-browser-check", "--disable-background-mode" }.Concat(arguments))
            start.ArgumentList.Add(argument);
        return Process.Start(start) ?? throw new SignInException(Loc.T("无法打开登录页", "The sign-in page cannot be opened."));
    }

    private static void End(Process? process)
    {
        try { if (process is { HasExited: false }) process.Kill(true); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        process?.Dispose();
    }

    private static async Task<MuseUsage.Session> SessionAsync(System.Net.WebSockets.ClientWebSocket client, int id, string agent, CancellationToken deadline) =>
        new(MiMoUsage.CookieHeader((await DoubaoQuotaAccount.CallAsync(client, id, "Storage.getCookies", deadline)).Get("cookies").Items()
            .Select(c => (c.Get("name").Text(), c.Get("value").Text(), c.Get("domain").Text())).ToList(), MuseUsage.Host), agent);

    private static async Task<string> AgentAsync(System.Net.WebSockets.ClientWebSocket client, CancellationToken deadline) =>
        (await DoubaoQuotaAccount.CallAsync(client, 1, "Browser.getVersion", deadline)).Get("userAgent").Text().Replace("HeadlessChrome", "Chrome", StringComparison.Ordinal);

    // The session as soon as muse.ai accepts it, with the window closed; null when the window was closed before that.
    private static async Task<MuseUsage.Session?> WatchAsync(Process window, string profile, HttpClient http, CancellationToken deadline)
    {
        var timeout = TimeSpan.FromSeconds(30);
        string tried = "";
        long retryAt = 0;
        while (true)
        {
            using var client = await DoubaoQuotaAccount.ConnectAsync(profile, timeout, deadline);
            if (client is null) return null;
            try
            {
                var agent = await AgentAsync(client, deadline);
                for (int id = 2; ; id++)
                {
                    await Task.Delay(1000, deadline);
                    var session = await SessionAsync(client, id, agent, deadline);
                    // muse.ai is asked when its cookies have changed, and now and then in case it was not ready.
                    if (session.Cookie.Length == 0 || session.Cookie == tried && Environment.TickCount64 < retryAt) continue;
                    tried = session.Cookie;
                    retryAt = Environment.TickCount64 + 10_000;
                    try { session = await MuseUsage.CheckAsync(http, session, deadline); }
                    catch (Exception ex) when (ex is MuseUsage.RejectedException or HttpRequestException || ex is OperationCanceledException && !deadline.IsCancellationRequested) { continue; }
                    // Closed this way the window goes even when another process of the browser holds it.
                    try { await client.SendAsync("""{"id":0,"method":"Browser.close"}"""u8.ToArray(), System.Net.WebSockets.WebSocketMessageType.Text, true, deadline); }
                    catch (System.Net.WebSockets.WebSocketException) { }
                    return session;
                }
            }
            // The window was closed, or its browser restarted and listens elsewhere.
            catch (System.Net.WebSockets.WebSocketException) when (!deadline.IsCancellationRequested)
            { timeout = TimeSpan.FromSeconds(window.HasExited ? 1 : 4); }
        }
    }

    // The cookies the closed window left. A browser drops cookies without an expiry when it starts again, unless it restores the last
    // session.
    private static async Task<MuseUsage.Session> ReadClosedAsync(Process window, string browser, string profile, CancellationToken deadline)
    {
        await window.WaitForExitAsync(deadline);
        // The profile stays locked for a moment after the window ends.
        await Task.Delay(1000, deadline);
        try { File.Delete(Path.Combine(profile, "DevToolsActivePort")); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        var reader = Start(browser, profile, "--headless=new", "--remote-debugging-port=0", "--restore-last-session", "about:blank");
        try
        {
            using var client = await DoubaoQuotaAccount.ConnectAsync(profile, TimeSpan.FromSeconds(30), deadline)
                ?? throw new SignInException(Loc.T("无法读取登录", "The sign-in cannot be read."));
            return await SessionAsync(client, 2, await AgentAsync(client, deadline), deadline);
        }
        finally { End(reader); }
    }

    // Reads the quota once, so a sign-in that cannot read it is not saved.
    private static async Task<MuseUsage.Session> QuotaAsync(HttpClient http, MuseUsage.Session session, CancellationToken deadline)
    {
        static SignInException NotSignedIn() => new(Loc.T("窗口关闭时还没有登录。请重新登录，完成后窗口会自动关闭",
            "The window closed before the sign-in was finished. Sign in again; the window closes by itself."));
        if (session.Cookie.Length == 0) throw NotSignedIn();
        try
        {
            session = await MuseUsage.FindActionAsync(http, session, deadline);
            return (await MuseUsage.ReadAsync(http, session, deadline)).Session;
        }
        catch (MuseUsage.RejectedException) { throw NotSignedIn(); }
        catch (Exception ex) when (ex is MuseUsage.StaleActionException or InvalidDataException or JsonException)
        { throw new SignInException(Loc.T("已登录，但无法读取 Muse 的额度，muse.ai 可能已改版", "Signed in, but the Muse allowance cannot be read. muse.ai may have changed.")); }
    }
}
