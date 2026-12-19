using System.Diagnostics;
using System.Text;
using System.Text.Json;
using BrimDeck.Core.Agents;

namespace BrimDeck.Core;

// Copilot SDK's stdio protocol. No model session, external authentication fallback or tool execution.
// The runtime owns the browser callback and stores the sign-in. Only an opaque account id returns to settings.
public static class CopilotRuntime
{
    internal static string? Find(DataLocations locations, AgentPaths paths)
    {
        static string? Latest(string folder, string relative)
        {
            if (!Directory.Exists(folder)) return null;
            return Directory.EnumerateDirectories(folder, "*", new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint })
                .OrderByDescending(d => Version.TryParse(Path.GetFileName(d).Split('-')[0], out var v) ? v : null)
                .Select(d => Path.Combine(d, relative)).FirstOrDefault(File.Exists);
        }
        string arch = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? "win32-arm64" : "win32-x64";
        string npm = Path.Combine(locations.Roaming, "npm", "node_modules", "@github", "copilot", "node_modules", "@github", "copilot-" + arch, "copilot.exe");
        if (File.Exists(npm)) return npm;
        var cli = paths.OnPath("copilot.exe").FirstOrDefault(File.Exists);
        if (cli is not null) return cli;
        return Latest(Path.Combine(locations.Local, "copilot-sdk", "cli"), "copilot-runtime.exe")
            ?? Latest(Path.Combine(locations.Local, "copilot", "pkg", arch), Path.Combine("prebuilds", arch, "copilot-runtime.exe"));
    }

    public static async Task<string?> SignInAsync(Action<string> open, CancellationToken ct)
    {
        var path = Find(DataLocations.Detect(), AgentPaths.Current());
        if (path is null) return null;
        return await RunAsync(path, TimeSpan.FromMinutes(5), async (rpc, token) =>
        {
            var begin = await rpc.Call("account.authenticate.begin", new { kind = "gitHub", method = "web" }, token);
            var flowId = begin.Get("flowId").Text();
            if (flowId.Length == 0) throw new InvalidDataException();
            var step = await rpc.Call("account.authenticate.advance", new { flowId }, token);
            if (step.Get("kind").Text() != "open-url" || !IsAuthorizationUrl(step.Get("url").Text())) throw new InvalidDataException();
            open(step.Get("url").Text());
            step = await rpc.Call("account.authenticate.advance", new { flowId }, token);
            // Do not grant a plaintext-storage consent request.
            var account = step.Get("account");
            return step.Get("kind").Text() == "completed" && account.Get("accountId").Text() is { Length: > 0 and <= 512 } id ? id : null;
        }, ct);
    }

    internal static bool IsAuthorizationUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri is { Scheme: "https", Host: "github.com", IsDefaultPort: true, UserInfo: "", AbsolutePath: "/login/oauth/authorize" };

    internal static Task<JsonElement?> QuotaAsync(string path, string? selected, CancellationToken ct)
        => RunAsync<JsonElement?>(path, TimeSpan.FromSeconds(12), async (rpc, token) =>
        {
            var accounts = await rpc.Call("account.list", new { }, token);
            // "warning" also means the SDK has not checked availability yet. Let the quota request decide.
            var candidates = accounts.Items().Where(a => a.Get("host").Text().TrimEnd('/') is "github.com" or "https://github.com"
                && a.Get("kind").Text() == "gitHub" && a.Get("health").Text() is "" or "available" or "warning"
                && a.Get("authSource").Text().Length == 0 && a.Get("accountId").Text().Length > 0
                && (string.IsNullOrEmpty(selected) || a.Get("accountId").Text() == selected)).Take(2).ToArray();
            if (candidates.Length != 1) return null;
            var account = candidates[0];
            var quota = await rpc.Call("account.getQuota", new { accountId = account.Get("accountId").Text() }, token);
            if (quota.Get("quotaSnapshots").ValueKind != JsonValueKind.Object) throw new InvalidDataException();
            return JsonSerializer.SerializeToElement(new { login = account.Get("login").Text(), quotaSnapshots = quota.Get("quotaSnapshots") });
        }, ct);

    private static async Task<T> RunAsync<T>(string path, TimeSpan timeout, Func<Rpc, CancellationToken, Task<T>> work, CancellationToken ct)
    {
        var start = new ProcessStartInfo(path, "--headless --no-auto-update --stdio --no-auto-login --log-level none")
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(path)!,
            RedirectStandardOutput = true, RedirectStandardInput = true, RedirectStandardError = true
        };
        foreach (var variable in new[] { "GH_TOKEN", "GITHUB_TOKEN", "COPILOT_GITHUB_TOKEN" }) start.Environment.Remove(variable);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(timeout);
        using var process = Process.Start(start) ?? throw new IOException();
        using var cancel = deadline.Token.Register(() => Stop(process));
        _ = process.StandardError.BaseStream.CopyToAsync(Stream.Null, deadline.Token);
        try { return await work(new Rpc(process.StandardInput.BaseStream, new BufferedStream(process.StandardOutput.BaseStream)), deadline.Token); }
        finally
        {
            try { process.StandardInput.Close(); } catch (IOException) { }
            using var exit = new CancellationTokenSource(1000);
            try { await process.WaitForExitAsync(exit.Token); }
            catch (OperationCanceledException) { Stop(process); }
        }
    }

    private static void Stop(Process process)
    {
        try { if (!process.HasExited) process.Kill(true); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    internal sealed class Rpc(Stream input, Stream output)
    {
        private int _id;
        public async Task<JsonElement> Call(string method, object parameters, CancellationToken ct)
        {
            int id = ++_id;
            var body = JsonSerializer.SerializeToUtf8Bytes(new { jsonrpc = "2.0", id, method, @params = parameters });
            await input.WriteAsync(Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n"), ct);
            await input.WriteAsync(body, ct);
            await input.FlushAsync(ct);
            var header = new byte[4096];
            while (true)
            {
                int n = 0;
                do
                {
                    if (n == header.Length) throw new InvalidDataException();
                    await output.ReadExactlyAsync(header.AsMemory(n++, 1), ct);
                } while (!header.AsSpan(0, n).EndsWith("\r\n\r\n"u8));
                var length = Encoding.ASCII.GetString(header, 0, n).Split("\r\n")
                    .FirstOrDefault(line => line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
                if (length is null || !int.TryParse(length.AsSpan(15), out int count) || count is < 1 or > 1048576) throw new InvalidDataException();
                byte[] response = new byte[count];
                await output.ReadExactlyAsync(response, ct);
                using var doc = JsonDocument.Parse(response);
                var root = doc.RootElement;
                if (root.Get("id").Number() != id) continue;
                if (root.Get("result").ValueKind == JsonValueKind.Undefined) throw new InvalidDataException();
                return root.Get("result").Clone();
            }
        }
    }
}
