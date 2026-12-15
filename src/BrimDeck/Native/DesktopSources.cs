using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using BrimDeck.Core;

namespace BrimDeck.Native;

public sealed class DesktopSources(MiMoAccount? mimo = null, DoubaoQuotaAccount? doubaoQuota = null) : IDesktopSources
{
    private readonly DesktopDataDirectories _directories = new();
    public string? UserDataDirectory(string application) => _directories.Find(application);
    public string? ReadMiMoSession() => mimo?.Read();
    public void SaveMiMoSession(string session) => mimo?.Save(session);
    public string? ReadDoubaoQuotaSession(ProviderId id) => doubaoQuota?.Read(id);
    public ClaudeDesktopState ReadClaudeDesktop(DataLocations locations) => ClaudeDesktopReader.Read(locations);
    public GrokBotSignIn ReadGrokBotDesktop(DataLocations locations) => GrokBotDesktopReader.Read(locations);
    public string? ReadQoderDesktopSignIn(string folder) => QoderDesktopReader.ReadSignIn(folder);
    public string? ReadQwenWorkSignIn(string folder) => QoderDesktopReader.ReadSignIn(folder, QwenWorkUsage.SignInFile);

    // Starts `codeagentcli auth status` without a window, with the environment the codeagent launcher sets (its certificates,
    // no proxy) and the data folder BrimDeck reads, and waits until the sign-in file holds a later expiry or the CLI ends. The
    // CLI writes the renewed sign-in within a few seconds; it is ended once that is written, or after 30 seconds.
    public async Task<bool> RenewCodeAgentAsync(string home, CancellationToken cancellation)
    {
        var cli = CodeAgentUsage.FindCli(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetEnvironmentVariable("PATH"));
        if (cli is null) return false;
        long before = CodeAgentUsage.StoredExpiry(home);
        var install = Path.GetDirectoryName(Path.GetDirectoryName(cli))!;
        var start = new ProcessStartInfo(cli, "auth status --json")
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath(),
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        var cert = Path.Combine(install, "custom", "cert.pem");
        if (File.Exists(cert)) { start.Environment["NODE_EXTRA_CA_CERTS"] = cert; start.Environment["SSL_CERT_FILE"] = cert; }
        foreach (var name in new[] { "http_proxy", "https_proxy", "HTTP_PROXY", "HTTPS_PROXY" }) start.Environment.Remove(name);
        start.Environment["CODEAGENT3_CONFIG_DIR"] = home;
        using var process = Process.Start(start);
        if (process is null) return false;
        process.StandardInput.Close();
        _ = process.StandardOutput.ReadToEndAsync(cancellation); _ = process.StandardError.ReadToEndAsync(cancellation);
        bool Renewed() { try { return CodeAgentUsage.StoredExpiry(home) > before; } catch (IOException) { return false; } }
        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (!Renewed() && !process.HasExited && DateTime.UtcNow < deadline) await Task.Delay(300, cancellation);
            // The CLI may still be writing the file when it ends; give it a moment.
            if (!Renewed() && process.HasExited) await Task.Delay(1000, cancellation);
            // A renewed CLI may still be writing the rest of the sign-in; it is left a few seconds to end by itself.
            if (Renewed()) for (int wait = 0; wait < 10 && !process.HasExited; wait++) await Task.Delay(300, cancellation);
            return Renewed();
        }
        finally { try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { } }
    }

    public async Task<string?> ReadAntigravityCliAsync(CancellationToken cancellation)
    {
        var result = await ReadAntigravityCliResultAsync(cancellation).ConfigureAwait(false);
        return result.Status == AntigravityCliStatus.Ok ? result.Report : null;
    }

    public async Task<AntigravityCliResult> ReadAntigravityCliResultAsync(CancellationToken cancellation)
    {
        var installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "agy", "bin");
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Prepend(installed);
        var cli = folders.Select(folder => folder.Trim().Trim('"')).Where(Path.IsPathFullyQualified)
            .Select(folder => Path.Combine(folder, "agy.exe")).FirstOrDefault(File.Exists);
        if (cli is null) return new(AntigravityCliStatus.NotInstalled);

        // Restrict browser launcher lookup and monitor stdout/stderr
        // so any OAuth URL or sign-in prompt aborts immediately instead of hanging or opening Chrome.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        var startInfo = new ProcessStartInfo(cli)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath(),
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        startInfo.ArgumentList.Add("-p");
        startInfo.ArgumentList.Add("/usage");
        // The CLI updater can open its own console during an otherwise hidden quota poll.
        startInfo.Environment["AGY_CLI_DISABLE_AUTO_UPDATE"] = "true";
        // agy opens OAuth URLs by looking up rundll32 on Windows.
        startInfo.Environment["PATH"] = "";
        startInfo.Environment["NoDefaultCurrentDirectoryInExePath"] = "1";

        using var process = new Process { StartInfo = startInfo };
        bool started = false;
        int authDetected = 0;
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();

        async Task DrainAsync(StreamReader reader, StringBuilder buffer, CancellationToken ct)
        {
            const int MaxChars = 65_536;
            while (true)
            {
                var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (line is null) break;
                if (buffer.Length < MaxChars)
                {
                    if (buffer.Length > 0) buffer.Append('\n');
                    int take = Math.Min(line.Length, MaxChars - buffer.Length);
                    if (take > 0) buffer.Append(line, 0, take);
                }
                // Startup diagnostics can mention missing auth before silent refresh succeeds.
                if (line.Contains("Authentication required. Please visit the URL", StringComparison.OrdinalIgnoreCase))
                {
                    Interlocked.Exchange(ref authDetected, 1);
                    try { stop.Cancel(); } catch (ObjectDisposedException) { }
                    break;
                }
            }
        }

        try
        {
            started = process.Start();
            if (!started) return new(AntigravityCliStatus.Failed);
            process.StandardInput.Close();
            using var stdoutReader = process.StandardOutput;
            using var stderrReader = process.StandardError;
            var output = DrainAsync(stdoutReader, stdout, stop.Token);
            var errors = DrainAsync(stderrReader, stderr, stop.Token);
            await Task.WhenAll(output, errors, process.WaitForExitAsync(stop.Token)).ConfigureAwait(false);
            if (Volatile.Read(ref authDetected) != 0) return new(AntigravityCliStatus.AuthRequired);
            return AntigravityUsage.ClassifyCliOutput(process.ExitCode, stdout.ToString(), stderr.ToString());
        }
        catch (OperationCanceledException) when (Volatile.Read(ref authDetected) != 0 && !cancellation.IsCancellationRequested)
        {
            return new(AntigravityCliStatus.AuthRequired);
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            return new(AntigravityCliStatus.TimedOut);
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
        {
            return new(AntigravityCliStatus.Failed);
        }
        finally
        {
            try { if (started && !process.HasExited) process.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException) { }
        }
    }

    public string? UnprotectUserData(string base64)
    {
        byte[]? plain = null;
        try
        {
            plain = ProtectedData.Unprotect(Convert.FromBase64String(base64), null, DataProtectionScope.CurrentUser);
            return System.Text.Encoding.UTF8.GetString(plain);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException) { return null; }
        finally { if (plain is not null) CryptographicOperations.ZeroMemory(plain); }
    }

    // Newer Cursor clients store the access token as "cursor-safe-storage:v1:" and the base64 of a value encrypted with
    // Cursor's own os_crypt key (Local State in %APPDATA%\Cursor); older clients store the token itself.
    private const string CursorSafeStorage = "cursor-safe-storage:v1:";

    public string? ReadCursorToken(string database)
    {
        if (!File.Exists(database)) return null;
        string? value;
        IntPtr db = IntPtr.Zero, statement = IntPtr.Zero;
        try
        {
            if (sqlite3_open_v2(database, out db, 1, IntPtr.Zero) != 0) return null; // SQLITE_OPEN_READONLY
            sqlite3_busy_timeout(db, 1000);
            if (sqlite3_prepare_v2(db, "SELECT value FROM ItemTable WHERE key='cursorAuth/accessToken' LIMIT 1", -1, out statement, IntPtr.Zero) != 0) return null;
            value = sqlite3_step(statement) == 100 ? Marshal.PtrToStringUTF8(sqlite3_column_text(statement, 0)) : null;
        }
        finally
        {
            if (statement != IntPtr.Zero) sqlite3_finalize(statement);
            if (db != IntPtr.Zero) sqlite3_close(db);
        }
        if (value is null || !value.StartsWith(CursorSafeStorage, StringComparison.Ordinal)) return value;
        // database is %APPDATA%\Cursor\User\globalStorage\state.vscdb.
        var folder = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(database)))!;
        try { return ChromiumSecrets.DecryptUtf8(Path.Combine(folder, "Local State"), value[CursorSafeStorage.Length..]).Trim(); }
        catch (CryptographicException ex) { throw new IOException("The Cursor sign-in cannot be decrypted.", ex); }
    }

    public IReadOnlyList<string?[]>? QueryDatabase(string database, string sql)
        => QueryDatabase(database, sql, 1000);

    internal IReadOnlyList<string?[]>? QueryDatabase(string database, string sql, int busyMilliseconds)
        => QueryDatabase(database, sql, busyMilliseconds, out _);

    internal IReadOnlyList<string?[]>? QueryDatabase(string database, string sql, int busyMilliseconds, out bool busy)
    {
        busy = false;
        if (!File.Exists(database)) return null;
        IntPtr db = IntPtr.Zero;
        try
        {
            int status = sqlite3_open_v2(database, out db, 1, IntPtr.Zero); // SQLITE_OPEN_READONLY
            if (status != 0) { busy = status is 5 or 6; return null; }
            sqlite3_busy_timeout(db, busyMilliseconds);
            var rows = ExecuteQuery(db, sql);
            if (rows is null) busy = (sqlite3_errcode(db) & 255) is 5 or 6; // SQLITE_BUSY or SQLITE_LOCKED
            return rows;
        }
        finally
        {
            if (db != IntPtr.Zero) sqlite3_close(db);
        }
    }

    public unsafe bool ReadBlobs(string database, string sql, Action<ReadOnlySpan<byte>> visit)
    {
        if (!File.Exists(database)) return false;
        IntPtr db = IntPtr.Zero, statement = IntPtr.Zero;
        try
        {
            if (sqlite3_open_v2(database, out db, 1, IntPtr.Zero) != 0) return false;
            sqlite3_busy_timeout(db, 1000);
            if (sqlite3_prepare_v2(db, sql, -1, out statement, IntPtr.Zero) != 0 || sqlite3_column_count(statement) != 1) return false;
            int step;
            while ((step = sqlite3_step(statement)) == 100)
            {
                // SQLite owns this buffer until the next step. Consume it synchronously:
                // converting a whole conversation to hex and then UTF-16 took four times its size.
                var data = sqlite3_column_blob(statement, 0);
                int bytes = sqlite3_column_bytes(statement, 0);
                if (bytes > 0 && data == IntPtr.Zero) return false;
                visit(new ReadOnlySpan<byte>(data.ToPointer(), bytes));
            }
            return step == 101;
        }
        finally
        {
            if (statement != IntPtr.Zero) sqlite3_finalize(statement);
            if (db != IntPtr.Zero) sqlite3_close(db);
        }
    }

    // The last result of each Trae query, with its fast pre-open stamp and full version (TraeUsage.Database.Version).
    private static readonly ConcurrentDictionary<(string Database, string Sql), (TraeUsage.Database.FastStamp Stamp, byte[] Version, IReadOnlyList<string?[]> Rows)> _trae = new();

    internal static void ClearTraeCache()
    {
        _trae.Clear();
        TraeUsage.ClearParsedCache();
    }

    // Queries Trae's SQLCipher 4 database (plus committed WAL frames) through TraeSqliteFiles, which decrypts only the pages
    // SQLite reads, one at a time; no plaintext database is held whole or written to disk. While the files stay as they were,
    // the last result is returned without opening, hashing, or decrypting them again.
    public IReadOnlyList<string?[]>? QueryTraeDatabase(string database, string sql)
    {
        var key = (database, sql);
        var fast = TraeUsage.Database.ReadFastStamp(database);
        if (fast is { } stamp && _trae.TryGetValue(key, out var cached) && cached.Stamp.Matches(stamp))
            return cached.Rows;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            fast = TraeUsage.Database.ReadFastStamp(database);
            using var data = TraeUsage.Database.Open(database);
            if (data is null) return null;
            if (_trae.TryGetValue(key, out var kept) && kept.Version.AsSpan().SequenceEqual(data.Version))
            {
                if (fast is { } s) _trae[key] = (s, kept.Version, kept.Rows);
                return kept.Rows;
            }
            var rows = TraeSqliteFiles.Query(data, sql, ExecuteQuery);
            // Trae writing meanwhile can leave pages from two moments in what was read; read it again.
            if (!data.Unchanged()) continue;
            if (rows is not null)
            {
                var post = TraeUsage.Database.ReadFastStamp(database);
                if (fast is { } before && post is { } after && before.Matches(after))
                    _trae[key] = (before, data.Version, rows);
                else if (post is { } afterOnly)
                    _trae[key] = (afterOnly, data.Version, rows);
            }
            return rows;
        }
        return null;
    }

    private static List<string?[]>? ExecuteQuery(IntPtr db, string sql)
    {
        IntPtr statement = IntPtr.Zero;
        try
        {
            if (sqlite3_prepare_v2(db, sql, -1, out statement, IntPtr.Zero) != 0) return null;
            var rows = new List<string?[]>();
            int columns = sqlite3_column_count(statement), step;
            while ((step = sqlite3_step(statement)) == 100) // SQLITE_ROW
            {
                var row = new string?[columns];
                for (int i = 0; i < columns; i++) row[i] = Marshal.PtrToStringUTF8(sqlite3_column_text(statement, i));
                rows.Add(row);
            }
            return step == 101 ? rows : null; // SQLITE_DONE
        }
        finally
        {
            if (statement != IntPtr.Zero) sqlite3_finalize(statement);
        }
    }

    // Discovery reads the service files of the language servers and agy hubs (both Windows and active WSL distros when
    // Antigravity Desktop connects to WSL), otherwise asks WMI for the language servers' command lines. Its result is kept
    // for as long as that process lives and still listens on the same ports.
    private sealed record AntigravityProcess(int Id, DateTime Started, IReadOnlyList<LocalEndpoint> Endpoints, string? WslCmdlinePath = null, bool RequireWslListener = true);
    private readonly record struct WslProcessFingerprint(int WslExeCount, int WslExeXor, int ListenerCount, int ListenerXor);
    private AntigravityProcess[] _antigravity = [];
    private WslProcessFingerprint _antigravityWslFingerprint;
    private readonly object _wslAntigravityGate = new();
    private Task<List<AntigravityProcess>>? _wslAntigravityScan;
    private Task<AntigravityProcess[]>? _wslAntigravityAliveCheck;
    public bool AntigravityUnreadable { get; private set; }

    public async Task<IReadOnlyList<LocalEndpoint>> FindAntigravityAsync(CancellationToken cancellation)
    {
        AntigravityUnreadable = false;
        var listeners = TcpListeners.Read();
        // Lightweight Toolhelp snapshot to see which environments are active without touching WMI or WSL UNC shares.
        bool languageServer = false, agy = false, wsl = false;
        ProcessSnapshot.Any(name =>
        {
            if (IsLanguageServer(name)) languageServer = true;
            else if (IsAgy(name)) agy = true;
            else if (IsWslProcess(name)) wsl = true;
            return languageServer && agy && wsl;
        });
        var wslFingerprint = wsl ? ComputeWslFingerprint(listeners) : default;
        var cached = _antigravity;
        if (cached.Length > 0)
        {
            var known = await FilterAliveCachedAntigravityAsync(cached, listeners, cancellation);
            bool allAlive = known.Length > 0 && known.Length == cached.Length;
            bool hasWindowsCached = known.Any(p => p.WslCmdlinePath is null);
            bool hasWslCached = known.Any(p => p.WslCmdlinePath is not null);
            bool windowsNeedsScan = (languageServer || agy) && !hasWindowsCached;
            bool wslNeedsScan = wsl && !hasWslCached && wslFingerprint != _antigravityWslFingerprint;
            if (allAlive && !windowsNeedsScan && !wslNeedsScan)
                return known.SelectMany(p => p.Endpoints).Distinct().ToList();
        }
        if (!languageServer && !agy && !wsl) { _antigravity = []; _antigravityWslFingerprint = default; return []; }
        var found = languageServer || agy ? FromServiceFiles(listeners) : [];
        // The command lines are asked for only for a language server: an agy hub always writes its service file, and a user who
        // runs the agy CLI in a terminal (no hub) would otherwise cost a WMI query on every refresh.
        if (found.Count == 0 && languageServer)
        {
            // A WMI query has no timeout of its own; a stalled service must not hold the refresh.
            var processes = await Task.Run(FindAntigravityProcesses, cancellation).WaitAsync(TimeSpan.FromSeconds(15), cancellation);
            foreach (var (pid, command) in processes)
            {
                var match = Regex.Match(command, "--csrf_token(?:=|\\s+)\"?([^\\s\"]+)");
                // WMI returns no command line for a process that runs as administrator when BrimDeck does not.
                if (!match.Success) { AntigravityUnreadable |= command.Length == 0; continue; }
                if (StartTime(pid) is not { } started) continue;
                var endpoints = listeners.Where(l => l.ProcessId == pid).Select(l => l.Port).Distinct()
                    .SelectMany(port => new LocalEndpoint[] { new(port, "https", match.Groups[1].Value), new(port, "http", match.Groups[1].Value) }).ToList();
                if (endpoints.Count > 0) found.Add(new(pid, started, endpoints));
            }
        }
        // Always merge WSL endpoints when WSL is active so a Windows hub returning empty quotas cannot shadow a live WSL hub.
        bool wslScanned = !wsl;
        if (wsl)
        {
            try
            {
                var wslFound = await RunBoundedWslScanAsync(listeners, cancellation);
                found.AddRange(wslFound);
                wslScanned = true;
            }
            catch (TimeoutException) when (!cancellation.IsCancellationRequested && found.Count > 0) { }
        }
        _antigravityWslFingerprint = wslScanned ? wslFingerprint : default;
        _antigravity = [.. found];
        return found.SelectMany(p => p.Endpoints).Distinct().ToList();
    }

    // The Antigravity app runs language_server_*.exe. Antigravity IDE, a separate product (seen with 1.107.0), starts the agy CLI
    // as its hub ("agy.exe --hub --csrf_token=…"), which writes the same hub_<port>.json service file and answers the same requests.
    private static bool IsLanguageServer(ReadOnlySpan<char> file) => file.Contains("language_server", StringComparison.OrdinalIgnoreCase);
    private static bool IsAgy(ReadOnlySpan<char> file) => file.Equals("agy.exe", StringComparison.OrdinalIgnoreCase);
    private static bool IsWslProcess(ReadOnlySpan<char> file)
        => file.Equals("wsl.exe", StringComparison.OrdinalIgnoreCase) || file.Equals("wslrelay.exe", StringComparison.OrdinalIgnoreCase);

    private static WslProcessFingerprint ComputeWslFingerprint(List<TcpListeners.Listener> listeners)
    {
        var wslPids = ProcessSnapshot.Ids("wsl.exe");
        int pidXor = 0;
        foreach (int pid in wslPids) pidXor ^= pid;
        int listenerCount = 0, listenerXor = 0;
        foreach (var l in listeners)
        {
            if (!IsWslListenerPid(l.ProcessId)) continue;
            listenerCount++;
            listenerXor ^= (l.Port * 397) ^ l.ProcessId;
        }
        return new(wslPids.Count, pidXor, listenerCount, listenerXor);
    }

    private static bool IsWslListenerPid(int pid)
    {
        if (pid is 0 or 4) return true;
        string image = Path.GetFileName(AppIdentity.ImagePath(pid));
        return image.Equals("wslrelay.exe", StringComparison.OrdinalIgnoreCase)
            || image.Equals("wslhost.exe", StringComparison.OrdinalIgnoreCase)
            || image.Equals("wslservice.exe", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsCachedWindowsAntigravityAlive(AntigravityProcess p, List<TcpListeners.Listener> listeners)
        => Alive(p.Id, p.Started) && p.Endpoints.All(e => listeners.Any(l => l.ProcessId == p.Id && l.Port == e.Port));

    private static bool IsCachedWslHostAlive(AntigravityProcess p, List<TcpListeners.Listener> listeners)
    {
        if (p.Id > 4 && !Alive(p.Id, p.Started)) return false;
        return p.Endpoints.All(e => p.RequireWslListener
            ? listeners.Any(l => l.Port == e.Port && IsWslListenerPid(l.ProcessId))
            : !listeners.Any(l => l.Port == e.Port && !IsWslListenerPid(l.ProcessId)));
    }

    // Bounds cached WSL /proc/<pid>/cmdline reads under the same timeout/cancellation budget and reuses any in-flight check.
    private async Task<AntigravityProcess[]> FilterAliveCachedAntigravityAsync(AntigravityProcess[] cached, List<TcpListeners.Listener> listeners, CancellationToken cancellation)
    {
        var alive = new List<AntigravityProcess>(cached.Length);
        var wslCandidates = new List<AntigravityProcess>();
        foreach (var p in cached)
        {
            if (p.WslCmdlinePath is null)
            {
                if (IsCachedWindowsAntigravityAlive(p, listeners)) alive.Add(p);
            }
            else if (IsCachedWslHostAlive(p, listeners))
            {
                wslCandidates.Add(p);
            }
        }
        if (wslCandidates.Count == 0) return [.. alive];
        Task<AntigravityProcess[]> checkTask;
        lock (_wslAntigravityGate)
        {
            if (_wslAntigravityAliveCheck is { IsCompleted: false } running)
            {
                checkTask = running;
            }
            else
            {
                var snapshot = wslCandidates.ToArray();
                checkTask = Task.Run(() => snapshot.Where(p => AntigravityUsage.IsLiveWslLanguageServer(p.WslCmdlinePath!)).ToArray(), CancellationToken.None);
                _ = checkTask.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
                _wslAntigravityAliveCheck = checkTask;
            }
        }
        var liveWsl = await checkTask.WaitAsync(TimeSpan.FromSeconds(15), cancellation);
        var liveSet = liveWsl.ToHashSet();
        alive.AddRange(wslCandidates.Where(liveSet.Contains));
        return [.. alive];
    }

    // Reuses an in-flight WSL discovery scan across refreshes so a stalled UNC read cannot pile up background threads.
    private async Task<List<AntigravityProcess>> RunBoundedWslScanAsync(List<TcpListeners.Listener> listeners, CancellationToken cancellation)
    {
        Task<List<AntigravityProcess>> scanTask;
        lock (_wslAntigravityGate)
        {
            if (_wslAntigravityScan is { IsCompleted: false } running)
            {
                scanTask = running;
            }
            else
            {
                var listenerCopy = listeners.ToList();
                scanTask = Task.Run(() => FindWslAntigravityAsync(listenerCopy), CancellationToken.None);
                _ = scanTask.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
                _wslAntigravityScan = scanTask;
            }
        }
        return await scanTask.WaitAsync(TimeSpan.FromSeconds(15), cancellation);
    }

    // A service file is used while its process is a language server or an agy hub listening on the ports it names; the files of
    // servers that have ended stay behind.
    private static List<AntigravityProcess> FromServiceFiles(List<TcpListeners.Listener> listeners)
    {
        var found = new List<AntigravityProcess>();
        var folder = AntigravityUsage.DaemonFolder(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        foreach (var server in AntigravityUsage.ReadLanguageServers(folder).GroupBy(s => s.ProcessId))
        {
            int pid = server.Key;
            var endpoints = server.SelectMany(s => new LocalEndpoint[] { new(s.HttpsPort, "https", s.Token), new(s.HttpPort, "http", s.Token) })
                .Where(e => e.Port > 0 && listeners.Any(l => l.ProcessId == pid && l.Port == e.Port)).Distinct().ToList();
            if (endpoints.Count == 0 || Path.GetFileName(AppIdentity.ImagePath(pid)) is var image && !IsLanguageServer(image) && !IsAgy(image)
                || StartTime(pid) is not { } started) continue;
            found.Add(new(pid, started, endpoints));
        }
        return found;
    }

    // Discovers Antigravity language servers running inside already-active WSL distros without waking stopped distros.
    private static async Task<List<AntigravityProcess>> FindWslAntigravityAsync(List<TcpListeners.Listener> listeners)
    {
        var found = new List<AntigravityProcess>();
        var running = await WslNoticeBridge.RunningDistributionsAsync(CancellationToken.None, anyWsl1: false).ConfigureAwait(false);
        if (running.Count == 0) return found;
        var wslProcesses = FindWslProcesses();
        if (wslProcesses.Count == 0) return found;
        string? defaultDistro = WslLocations.DefaultDistribution();
        bool hasWslListeners = listeners.Any(l => IsWslListenerPid(l.ProcessId));
        var targets = AntigravityUsage.ResolveWslTargets(wslProcesses, defaultDistro, running, hasWslListeners);
        foreach (var (distro, (wslPid, direct)) in targets)
        {
            foreach (var server in AntigravityUsage.ReadWslLanguageServers(@"\\wsl.localhost\" + distro))
            {
                var candidates = new List<LocalEndpoint>(2);
                if (server.HttpsPort > 0) candidates.Add(new(server.HttpsPort, "https", server.Token));
                if (server.HttpPort > 0) candidates.Add(new(server.HttpPort, "http", server.Token));
                var relayed = candidates.Where(e => listeners.Any(l => l.Port == e.Port && IsWslListenerPid(l.ProcessId))).Distinct().ToList();
                bool requireWslListener = true;
                List<LocalEndpoint> endpoints;
                if (relayed.Count > 0) endpoints = relayed;
                else if (direct)
                {
                    // WSL2 mirrored networking may expose Linux loopback ports without a wslrelay entry in GetExtendedTcpTable;
                    // still reject any port owned by an unrelated Windows process.
                    endpoints = candidates.Where(e => !listeners.Any(l => l.Port == e.Port && !IsWslListenerPid(l.ProcessId))).Distinct().ToList();
                    requireWslListener = false;
                }
                else continue;
                if (endpoints.Count == 0) continue;
                int ownerPid = wslPid;
                DateTime started = ownerPid > 4 ? StartTime(ownerPid) ?? DateTime.MinValue : DateTime.MinValue;
                if (ownerPid > 4 && started == DateTime.MinValue) ownerPid = 0;
                found.Add(new(ownerPid, started, endpoints, server.ProcCmdlinePath, requireWslListener));
            }
        }
        return found;
    }

    private static List<(int Id, string Command)> FindWslProcesses()
    {
        var processes = new List<(int Id, string Command)>();
        var locatorType = Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
        if (locatorType is null) return processes;
        dynamic locator = Activator.CreateInstance(locatorType)!;
        dynamic? service = null, rows = null;
        try
        {
            service = locator.ConnectServer(".", "root\\cimv2");
            rows = service.ExecQuery("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name = 'wsl.exe'");
            foreach (dynamic row in rows)
            {
                try
                {
                    int pid = Convert.ToInt32(WmiProperty(row, "ProcessId"));
                    string command = WmiProperty(row, "CommandLine") as string ?? "";
                    if (command.Length > 0) processes.Add((pid, command));
                }
                finally { Marshal.FinalReleaseComObject(row); }
            }
        }
        finally
        {
            if (rows is not null) Marshal.FinalReleaseComObject(rows);
            if (service is not null) Marshal.FinalReleaseComObject(service);
            Marshal.FinalReleaseComObject(locator);
        }
        return processes;
    }

    private static DateTime? StartTime(int pid)
    {
        try { using var process = Process.GetProcessById(pid); return process.StartTime; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
    }
    private static bool Alive(int pid, DateTime started) => StartTime(pid) == started;

    private static List<(int Id, string Command)> FindAntigravityProcesses()
    {
        // WMI reads only the matching local process metadata; credentials never leave this method's result in memory.
        var processes = new List<(int Id, string Command)>();
        var locatorType = Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
        if (locatorType is null) return processes;
        dynamic locator = Activator.CreateInstance(locatorType)!;
        dynamic? service = null, rows = null;
        try
        {
            service = locator.ConnectServer(".", "root\\cimv2");
            rows = service.ExecQuery("SELECT ProcessId, CommandLine, ExecutablePath FROM Win32_Process WHERE Name LIKE '%language_server%'");
            foreach (dynamic row in rows)
            {
                try
                {
                    int pid = Convert.ToInt32(WmiProperty(row, "ProcessId"));
                    // The process handle still gives the path of a process that runs as administrator, which WMI leaves empty.
                    string path = WmiProperty(row, "ExecutablePath") as string is { Length: > 0 } listed ? listed : AppIdentity.ImagePath(pid);
                    string command = WmiProperty(row, "CommandLine") as string ?? "";
                    if (path.Contains("antigravity", StringComparison.OrdinalIgnoreCase)) processes.Add((pid, command));
                }
                finally { Marshal.FinalReleaseComObject(row); }
            }
        }
        finally
        {
            if (rows is not null) Marshal.FinalReleaseComObject(rows);
            if (service is not null) Marshal.FinalReleaseComObject(service);
            Marshal.FinalReleaseComObject(locator);
        }
        return processes;
    }

    private static object? WmiProperty(object row, string name)
    {
        // Use named SWbemPropertySet access. Dynamic property access on SWbemObject
        // failed after the first query in repeated-refresh testing (0x80004005).
        dynamic? properties = null, property = null;
        try
        {
            properties = ((dynamic)row).Properties_;
            property = properties.Item(name);
            return property.Value;
        }
        finally
        {
            if (property is not null) Marshal.FinalReleaseComObject(property);
            if (properties is not null) Marshal.FinalReleaseComObject(properties);
        }
    }

    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_errcode(IntPtr db);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out IntPtr db, int flags, IntPtr vfs);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_prepare_v2(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int length, out IntPtr statement, IntPtr tail);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_step(IntPtr statement);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr sqlite3_column_text(IntPtr statement, int column);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr sqlite3_column_blob(IntPtr statement, int column);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_column_bytes(IntPtr statement, int column);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_finalize(IntPtr statement);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_close(IntPtr db);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_busy_timeout(IntPtr db, int milliseconds);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_column_count(IntPtr statement);
}
