using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text.Json;
using BrimDeck.Core;

namespace BrimDeck.Native;

// The Doubao (www.doubao.com, covering both Doubao and DoubaoWork) and Dola (www.dola.com) browser sign-ins used to read
// subscription quotas (DoubaoQuotaUsage). The desktop apps keep exclusive locks on their Chromium Cookies databases while
// running, so BrimDeck opens the edition's sign-in page in an isolated browser profile with a local DevTools port, captures
// the session cookies once the server accepts them, closes that window, deletes the temporary profile, and stores the session
// encrypted with DPAPI for the current Windows user. The user's normal browser profile is never touched.
public sealed class DoubaoQuotaAccount(string folder)
{
    private readonly object _gate = new();
    public event Action<ProviderId>? Changed;

    private string FilePath(ProviderId id, Guid login)
    {
        var file = DoubaoQuotaUsage.For(id).SessionFile;
        return Path.Combine(folder, login == Guid.Empty ? file : $"{Path.GetFileNameWithoutExtension(file)}-{login:N}.dat");
    }

    public bool SignedIn(ProviderId id, Guid login) => File.Exists(FilePath(id, login));

    public string? Read(ProviderId id, Guid login)
    {
        var path = FilePath(id, login);
        lock (_gate) return ProtectedFile.ReadText(path);
    }

    public void Save(ProviderId id, Guid login, string session)
    {
        var path = FilePath(id, login);
        lock (_gate) ProtectedFile.WriteText(path, session);
        Changed?.Invoke(id);
    }

    public void SignOut(ProviderId id, Guid login)
    {
        var path = FilePath(id, login);
        lock (_gate) { try { File.Delete(path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
        Changed?.Invoke(id);
    }

    // A failure the settings page shows as it is.
    public sealed class SignInException(string message) : Exception(message);

    // Opens the edition's sign-in page and waits up to ten minutes for a sign-in the server accepts; the session is saved.
    // If the user closes the window between polls, check the session the browser saved on exit.
    public async Task SignInAsync(ProviderId id, Guid login, CancellationToken cancellation)
    {
        var edition = DoubaoQuotaUsage.For(id);
        var browser = MiMoAccount.FindBrowser() ?? throw new SignInException(Loc.T("未找到 Chrome 或 Edge，无法打开登录页", "Chrome or Edge was not found, so the sign-in page cannot be opened."));
        var profiles = Path.Combine(folder, "doubao-sign-in");
        // A profile an earlier sign-in could not delete (its browser still held it) goes now; each sign-in uses a new one.
        if (Directory.Exists(profiles))
            foreach (var stale in Directory.GetDirectories(profiles))
                if (Directory.GetCreationTimeUtc(stale) < DateTime.UtcNow.AddHours(-1)) _ = Task.Run(() => Delete(stale));
        var profile = Path.Combine(profiles, Convert.ToHexString(RandomNumberGenerator.GetBytes(8)));
        Directory.CreateDirectory(profile);
        // Google refuses to sign in to a browser that can be debugged ("This browser or app may not be secure"), and Dola offers
        // Google sign-in. So the Dola window opens without remote debugging; once it is closed, the profile is opened again without
        // a window to read the session (ReadClosedAsync). Doubao offers no Google sign-in, so its window is watched while open.
        bool afterClose = !edition.China;
        var start = new ProcessStartInfo(browser) { UseShellExecute = false };
        foreach (var argument in new[] { "--user-data-dir=" + profile, "--no-first-run", "--no-default-browser-check", "--disable-background-mode", "--new-window" })
            start.ArgumentList.Add(argument);
        if (!afterClose) start.ArgumentList.Add("--remote-debugging-port=0");
        start.ArgumentList.Add(edition.LoginUrl);
        Process? process = null;
        try
        {
            process = Process.Start(start) ?? throw new SignInException(Loc.T("无法打开登录页", "The sign-in page cannot be opened."));
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(TimeSpan.FromMinutes(10));
            var session = afterClose ? null : await WaitAsync(process, profile, edition, deadline.Token);
            session ??= await ReadClosedAsync(process, browser, profile, edition, deadline.Token);
            cancellation.ThrowIfCancellationRequested();
            Save(edition.Id, login, session.Serialize());
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        { throw new SignInException(Loc.T("登录等待超时，请重新登录", "Signing in took too long. Sign in again.")); }
        finally
        {
            try { if (process is { HasExited: false }) process.Kill(true); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            process?.Dispose();
            _ = Task.Run(() => Delete(profile));
        }
    }

    // The browser and its crash reporter leave the folder locked for a while after they end.
    internal static async Task Delete(string profile)
    {
        for (int attempt = 0; attempt < 60; attempt++)
        {
            try { if (Directory.Exists(profile)) Directory.Delete(profile, true); return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { await Task.Delay(1000); }
        }
    }

    private static Uri? Endpoint(string profile)
    {
        const string prefix = "/devtools/browser/";
        try
        {
            var lines = File.ReadAllLines(Path.Combine(profile, "DevToolsActivePort"));
            if (lines.Length >= 2 && int.TryParse(lines[0], out var port) && port is > 0 and <= 65535
                && lines[1].StartsWith(prefix, StringComparison.Ordinal) && Guid.TryParseExact(lines[1][prefix.Length..], "D", out _))
                return new Uri($"ws://127.0.0.1:{port}{lines[1]}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return null;
    }

    // Chromium can hand the window to another process and exit. Follow the endpoint in this sign-in's
    // random profile, including when a restart replaces the port file or leaves the previous address behind.
    internal static async Task<ClientWebSocket?> ConnectAsync(string profile, TimeSpan timeout, CancellationToken deadline)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(deadline);
        wait.CancelAfter(timeout);
        try
        {
            while (true)
            {
                wait.Token.ThrowIfCancellationRequested();
                if (Endpoint(profile) is { } socket)
                {
                    var client = new ClientWebSocket();
                    client.Options.Proxy = null;
                    try
                    {
                        await client.ConnectAsync(socket, wait.Token);
                        return client;
                    }
                    catch (WebSocketException) { client.Dispose(); }
                    catch { client.Dispose(); throw; }
                }
                await Task.Delay(300, wait.Token);
            }
        }
        catch (OperationCanceledException) when (!deadline.IsCancellationRequested) { return null; }
    }

    // Waits for the sign-in window to be closed, then opens the profile again without a window and with remote debugging to
    // read the session it kept; nothing signs in while this browser can be debugged.
    private static async Task<DoubaoQuotaUsage.Session> ReadClosedAsync(Process window, string browser, string profile, DoubaoQuotaUsage.Edition edition, CancellationToken deadline)
    {
        await window.WaitForExitAsync(deadline);
        // The profile stays locked for a moment after the window ends.
        await Task.Delay(1000, deadline);
        try { File.Delete(Path.Combine(profile, "DevToolsActivePort")); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        var start = new ProcessStartInfo(browser) { UseShellExecute = false };
        foreach (var argument in new[] { "--user-data-dir=" + profile, "--headless=new", "--remote-debugging-port=0", "--no-first-run", "--no-default-browser-check", "--disable-background-mode", "about:blank" })
            start.ArgumentList.Add(argument);
        using var reader = Process.Start(start) ?? throw new SignInException(Loc.T("无法读取登录", "The sign-in cannot be read."));
        try
        {
            using var client = await ConnectAsync(profile, TimeSpan.FromSeconds(30), deadline)
                ?? throw new SignInException(Loc.T("无法读取登录", "The sign-in cannot be read."));
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(15) };
            var all = (await CallAsync(client, 1, "Storage.getCookies", deadline)).Get("cookies");
            var cookies = ExtractCookies(all, edition);
            var session = new DoubaoQuotaUsage.Session(cookies);
            if (DoubaoQuotaUsage.Session.HasAuthCookie(cookies))
                return await AcceptedAsync(http, edition, session, deadline) ? session
                    : throw new SignInException(edition.China
                        ? Loc.T("已读取豆包登录信息，但未能验证配额，请稍后重试", "Doubao sign-in found, but the quota could not be verified. Try again later.")
                        : Loc.T("读取到了 Dola 登录，但 Dola 不接受它，请重新登录", "A Dola sign-in was found, but Dola does not accept it. Sign in again."));
            if (edition.China)
                throw new SignInException(Loc.T("未检测到豆包登录，请在浏览器中完成登录后再关闭窗口", "No Doubao sign-in found. Finish signing in before closing the window."));
            // Only the names say which step did not finish: a Google account signed in to, or Dola's own sign-in.
            bool google = all.Items().Any(c => c.Get("domain").Text().EndsWith("google.com", StringComparison.OrdinalIgnoreCase)
                && c.Get("name").Text() is "SID" or "__Secure-1PSID" or "__Secure-3PSID");
            throw new SignInException(google
                ? Loc.T("Google 已登录，但关闭窗口时 Dola 没有登录，请在 Dola 页面完成登录后再关闭", "Google is signed in, but Dola was not when the window closed. Finish signing in on the Dola page before closing it.")
                : Loc.T("关闭窗口时还没有登录，请登录完成、看到 Dola 页面后再关闭", "Nothing was signed in when the window closed. Close it once the Dola page shows you signed in."));
        }
        finally
        {
            try { if (!reader.HasExited) reader.Kill(true); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
    }

    private static async Task<DoubaoQuotaUsage.Session?> WaitAsync(Process process, string profile, DoubaoQuotaUsage.Edition edition, CancellationToken deadline)
    {
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(15) };
        string tried = "";
        long retryAt = 0;
        var timeout = TimeSpan.FromSeconds(30);
        while (true)
        {
            using var client = await ConnectAsync(profile, timeout, deadline);
            // A browser that stops accepting connections may still be showing the sign-in page.
            // Let the user finish and close it, then read its stored session in ReadClosedAsync.
            if (client is null) return null;
            try
            {
                for (int id = 1; ; id++)
                {
                    await Task.Delay(1000, deadline);
                    var cookies = ExtractCookies((await CallAsync(client, id, "Storage.getCookies", deadline)).Get("cookies"), edition);
                    if (!DoubaoQuotaUsage.Session.HasAuthCookie(cookies)) continue;
                    var session = new DoubaoQuotaUsage.Session(cookies);
                    var header = session.CookieHeader();
                    if (header.Length == 0 || (header == tried && Environment.TickCount64 < retryAt)) continue;
                    if (await AcceptedAsync(http, edition, session, deadline)) return session;
                    tried = header;
                    retryAt = Environment.TickCount64 + 10_000;
                }
            }
            catch (WebSocketException) when (!deadline.IsCancellationRequested)
            {
                timeout = TimeSpan.FromSeconds(4);
            }
            finally
            {
                // On handoff, the original process cannot close the isolated window for us.
                if (process.HasExited && client.State == WebSocketState.Open)
                {
                    using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    try { await client.SendAsync("""{"id":0,"method":"Browser.close"}"""u8.ToArray(), WebSocketMessageType.Text, true, stop.Token); }
                    catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or InvalidOperationException) { }
                }
            }
        }
    }

    private static Dictionary<string, string> ExtractCookies(JsonElement list, DoubaoQuotaUsage.Edition edition)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (list.ValueKind != JsonValueKind.Array) return result;
        var suffix = "." + (edition.China ? "doubao.com" : "dola.com");
        // Apply broader domain cookies first, then exact host cookies so the more specific cookie wins.
        var matching = list.Items()
            .Select(c => (Name: c.Get("name").Text(), Value: c.Get("value").Text(), Domain: c.Get("domain").Text()))
            .Where(c => c.Name.Length > 0 && c.Value.Length > 0 && MatchesDomain(c.Domain, edition.CookieDomains, suffix))
            .OrderBy(c => c.Domain.StartsWith('.') ? 0 : 1);
        foreach (var cookie in matching) result[cookie.Name] = cookie.Value;
        return result;
    }

    private static bool MatchesDomain(string domain, IReadOnlyList<string> allowed, string suffix)
    {
        if (domain.Length == 0) return false;
        foreach (var candidate in allowed)
            if (domain.Equals(candidate, StringComparison.OrdinalIgnoreCase)) return true;
        return domain.EndsWith(suffix, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<bool> AcceptedAsync(HttpClient http, DoubaoQuotaUsage.Edition edition, DoubaoQuotaUsage.Session session, CancellationToken cancellation)
    {
        try
        {
            await DoubaoQuotaUsage.ReadAsync(http, edition, session, cancellation);
            return true;
        }
        catch (Exception ex) when (ex is DoubaoQuotaUsage.RejectedException or HttpRequestException or JsonException or InvalidDataException)
        { return false; }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { return false; }
    }

    internal static async Task<JsonElement> CallAsync(ClientWebSocket client, int id, string method, CancellationToken cancellation)
    {
        var command = JsonSerializer.SerializeToUtf8Bytes(new { id, method });
        await client.SendAsync(command, WebSocketMessageType.Text, true, cancellation);
        var buffer = new byte[64 * 1024];
        while (true)
        {
            using var message = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await client.ReceiveAsync(buffer, cancellation);
                if (result.MessageType == WebSocketMessageType.Close) throw new WebSocketException(WebSocketError.ConnectionClosedPrematurely);
                message.Write(buffer, 0, result.Count);
                if (message.Length > 8 * 1024 * 1024) throw new SignInException(Loc.T("无法读取登录结果", "The sign-in cannot be read."));
            } while (!result.EndOfMessage);
            using var doc = JsonDocument.Parse(message.ToArray());
            if (doc.RootElement.Get("id").Number() != id) continue;
            return doc.RootElement.Get("result").Clone();
        }
    }
}
