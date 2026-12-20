using System.Diagnostics;
using System.Runtime.InteropServices;
using BrimDeck.Core;

namespace BrimDeck.Native;

// Per-process non-loopback network download and upload rates, read from Microsoft-Windows-TCPIP ETW events.
// Works without administrator privileges for members of the Performance Log Users group (S-1-5-32-559), the same
// permission FrameRates uses (FramePermission). Only the 8 event IDs needed for TCP connection ownership, TCP send/recv,
// and UDP send/recv are delivered through an event ID filter, and the session runs only while the process list is open
// and sorted by Network.
// Want and RefreshPermission are called on the UI thread; Sample is called on the sampler's thread; OnEvent runs on the
// ProcessTrace reader thread.
internal sealed class ProcessNetwork : IDisposable
{
    private const string SessionPrefix = "BrimDeck Net";
    private static readonly string Session = $"{SessionPrefix} {Environment.ProcessId}";
    private static readonly Guid TcpIp = new("2F07E2EE-15DB-40F1-90EF-9D7BA282188A");
    private const uint TcpIpData1 = 0x2F07E2EE;
    // SendPath (0x100000000) | ReceivePath (0x200000000) | ConnectPath (0x400000000)
    // | Endpoint (0x400) | TcpipDiagnosis (0x80) | TcpipTcb (0x4) | TcpipListener (0x2).
    private const ulong EnableKeywords = 0x0000000700000486;
    private const ulong CaptureKeywords = 0x0000000400000484;
    private static readonly ushort[] EventIds = [1017, 1033, 1038, 1074, 1159, 1169, 1170, 1300];
    private static readonly ushort[] CaptureIds = [1300];

    private static readonly TimeSpan FlushEvery = TimeSpan.FromMilliseconds(250);
    private const double MinSampleSeconds = 0.25;
    private const int MaxTcbs = 16_384;
    private const int MaxPids = 4_096;

    private readonly object _lock = new();
    private readonly object _flushLock = new();
    private readonly EventRecordCallback _callback;
    private ulong _session, _trace;
    private Thread? _reader;
    private IntPtr _loggerName, _flushProps;
    private Timer? _flusher;
    private bool _wanted, _refused, _reset = true;
    private ProcessNetworkState _state = ProcessNetworkState.Inactive;
    private string? _reason;
    private double _restarted = double.NegativeInfinity;
    private double _sampleAt = double.NaN;

    // Guarded by _tcbsLock so rapid stop/restart can never race an exiting reader thread.
    private readonly object _tcbsLock = new();
    private readonly Dictionary<long, (int Pid, bool Loopback)> _tcbs = [];
    // Shared under _lock: accumulated non-loopback bytes since the previous Sample.
    private Dictionary<int, (long Down, long Up)> _totals = [];
    private Dictionary<int, (long Down, long Up)> _drained = [];
    // Sampler thread only: published rates for the last completed window.
    private readonly Dictionary<int, (double Down, double Up)> _rates = [];

    public ProcessNetwork() => _callback = OnEvent;

    public ProcessNetworkState State { get { lock (_lock) return _state; } }

    public void Want(bool on)
    {
        lock (_lock)
        {
            if (on == _wanted) return;
            _wanted = on;
            _reset = true;
            if (!on)
            {
                StopTrace();
                _state = ProcessNetworkState.Inactive;
                _reason = null;
                return;
            }
            // Refused before: turned on again, it is tried again unless the account still lacks the right (a failure of another
            // kind, such as every trace session in use, can pass).
            if (_refused)
            {
                var access = FramePermission.Current();
                if (access != FrameAccess.Allowed) { UpdateDeniedState(access); return; }
                _refused = false;
            }
            TryStart();
        }
    }

    // Re-evaluates permission after the user completes the Performance Log Users grant prompt.
    public void RefreshPermission()
    {
        lock (_lock)
        {
            if (!_wanted) return;
            var access = FramePermission.Current();
            if (access == FrameAccess.Allowed)
            {
                _refused = false;
                _reason = null;
                StopTrace();
                _reset = true;
                TryStart();
            }
            else if (_refused)
            {
                UpdateDeniedState(access);
            }
        }
    }

    private void UpdateDeniedState(FrameAccess? known = null)
    {
        var access = known ?? FramePermission.Current();
        if (access == FrameAccess.SignInAgain)
        {
            _state = ProcessNetworkState.SignInAgain;
            _reason = null;
        }
        else if (access == FrameAccess.Missing)
        {
            _state = ProcessNetworkState.AccessDenied;
            _reason = null;
        }
        else
        {
            _state = ProcessNetworkState.Unavailable;
        }
    }

    private void TryStart()
    {
        try
        {
            StartTrace();
            _state = ProcessNetworkState.Waiting;
            _reason = null;
        }
        catch (TraceRefused ex)
        {
            MonitorLog.Note("process network trace", ex);
            StopTrace();
            _refused = true;
            if (ex.Error == 5 /* ERROR_ACCESS_DENIED */) UpdateDeniedState();
            else
            {
                _state = ProcessNetworkState.Unavailable;
                _reason = ex.Message;
            }
        }
    }

    public (ProcessNetworkState State, IReadOnlyDictionary<int, (double Down, double Up)>? Rates, string? Reason) Sample(double now)
    {
        Dictionary<int, (long Down, long Up)>? totals = null;
        double seconds;
        ProcessNetworkState state;
        string? reason;
        lock (_lock)
        {
            if (!_wanted) return (ProcessNetworkState.Inactive, null, null);
            if (_refused) return (_state, null, _reason);
            // If the session was stopped externally while still wanted, restart at most every 5 seconds.
            if (_reader is { IsAlive: false } && now - _restarted >= 5)
            {
                _restarted = now;
                StopTrace();
                _reset = true;
                TryStart();
                if (_refused) return (_state, null, _reason);
            }
            if (_reset)
            {
                _reset = false;
                _totals.Clear();
                _sampleAt = now;
                _state = ProcessNetworkState.Waiting;
                return (_state, null, null);
            }
            seconds = now - _sampleAt;
            if (!double.IsFinite(seconds) || seconds < MinSampleSeconds)
            {
                return (_state == ProcessNetworkState.Active ? ProcessNetworkState.Active : ProcessNetworkState.Waiting,
                    _state == ProcessNetworkState.Active ? _rates : null, null);
            }
            totals = _totals;
            _totals = _drained;
            _totals.Clear();
            _sampleAt = now;
            _state = ProcessNetworkState.Active;
            state = _state;
            reason = _reason;
        }

        _rates.Clear();
        foreach (var (pid, (down, up)) in totals)
        {
            if (down > 0 || up > 0)
                _rates[pid] = (down / seconds, up / seconds);
        }
        totals.Clear();
        lock (_lock) _drained = totals;
        return (state, _rates, reason);
    }

    private void StartTrace()
    {
        StopLeftSessions();
        lock (_tcbsLock) _tcbs.Clear();
        IntPtr properties = Properties();
        try
        {
            uint error = StartTraceW(out _session, Session, properties);
            if (error != 0) throw new TraceRefused("StartTrace", error);
        }
        finally { Marshal.FreeHGlobal(properties); }

        uint enableError = Enable(_session, TcpIp, EnableKeywords, EventIds, code: 1);
        if (enableError != 0) throw new TraceRefused("EnableTraceEx2", enableError);

        IntPtr logfile = Zeroed(448);
        try
        {
            _loggerName = Marshal.StringToHGlobalUni(Session);
            Marshal.WriteIntPtr(logfile, 8, _loggerName);
            Marshal.WriteInt32(logfile, 28, 0x100 | 0x10000000 | 0x1000);
            Marshal.WriteIntPtr(logfile, 424, Marshal.GetFunctionPointerForDelegate(_callback));
            _trace = OpenTraceW(logfile);
            if (_trace == ulong.MaxValue) throw new TraceRefused("OpenTrace", (uint)Marshal.GetLastWin32Error());
        }
        finally { Marshal.FreeHGlobal(logfile); }

        ulong trace = _trace;
        _reader = new Thread(() => ProcessTrace([trace], 1, IntPtr.Zero, IntPtr.Zero))
        {
            IsBackground = true,
            Name = "BrimDeck network events"
        };
        _reader.Start();

        // Populate _tcbs for TCP connections that were already open before tracing started (event 1300).
        Enable(_session, TcpIp, CaptureKeywords, CaptureIds, code: 2);

        lock (_flushLock) _flushProps = Properties();
        _flusher = new Timer(_ => FlushTrace(), null, FlushEvery, FlushEvery);
    }

    private void FlushTrace()
    {
        lock (_flushLock)
        {
            if (_flushProps == IntPtr.Zero) return;
            ResetProperties(_flushProps);
            ControlTraceW(0, Session, _flushProps, 3 /* EVENT_TRACE_CONTROL_FLUSH */);
        }
    }

    private void StopTrace()
    {
        if (_session != 0) { Control(0, Session, 1); _session = 0; }
        if (_trace != 0 && _trace != ulong.MaxValue) CloseTrace(_trace);
        _trace = 0;
        _reader = null;
        _flusher?.Dispose();
        _flusher = null;
        lock (_flushLock)
        {
            if (_flushProps != IntPtr.Zero) { Marshal.FreeHGlobal(_flushProps); _flushProps = IntPtr.Zero; }
        }
        if (_loggerName != IntPtr.Zero) { Marshal.FreeHGlobal(_loggerName); _loggerName = IntPtr.Zero; }
        _totals.Clear();
        _drained.Clear();
    }

    private static void StopLeftSessions()
    {
        const int Most = 64, Size = 120 + 2048;
        var properties = new IntPtr[Most];
        try
        {
            for (int i = 0; i < Most; i++)
            {
                properties[i] = Zeroed(Size);
                Marshal.WriteInt32(properties[i], 0, Size);
                Marshal.WriteInt32(properties[i], 112, 120 + 1024);
                Marshal.WriteInt32(properties[i], 116, 120);
            }
            if (QueryAllTracesW(properties, Most, out uint count) != 0) return;
            for (int i = 0; i < count && i < Most; i++)
            {
                string? name = Marshal.PtrToStringUni(properties[i] + Marshal.ReadInt32(properties[i], 116));
                if (name is null || !name.StartsWith(SessionPrefix + " ", StringComparison.Ordinal)) continue;
                bool alive = int.TryParse(name.AsSpan(SessionPrefix.Length).Trim(), out int pid) && pid != Environment.ProcessId && Running(pid);
                if (!alive) Control(0, name, 1);
            }
        }
        finally
        {
            foreach (var p in properties) if (p != IntPtr.Zero) Marshal.FreeHGlobal(p);
        }
    }

    private static bool Running(int pid)
    {
        try { using var process = Process.GetProcessById(pid); return !process.HasExited; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }

    private static uint Enable(ulong session, Guid provider, ulong any, ushort[] ids, uint code)
    {
        int size = 4 + 2 * ids.Length;
        IntPtr filter = Zeroed(size), descriptor = Zeroed(16), parameters = Zeroed(48);
        try
        {
            Marshal.WriteByte(filter, 0, 1);
            Marshal.WriteInt16(filter, 2, (short)ids.Length);
            for (int i = 0; i < ids.Length; i++) Marshal.WriteInt16(filter, 4 + 2 * i, (short)ids[i]);
            Marshal.WriteIntPtr(descriptor, 0, filter);
            Marshal.WriteInt32(descriptor, 8, size);
            Marshal.WriteInt32(descriptor, 12, unchecked((int)0x80000200));
            Marshal.WriteInt32(parameters, 0, 2);
            Marshal.WriteIntPtr(parameters, 32, descriptor);
            Marshal.WriteInt32(parameters, 40, 1);
            return EnableTraceEx2(session, provider, code, 4, any, 0, 0, parameters);
        }
        finally
        {
            Marshal.FreeHGlobal(filter);
            Marshal.FreeHGlobal(descriptor);
            Marshal.FreeHGlobal(parameters);
        }
    }

    private void OnEvent(IntPtr record)
    {
        if ((uint)Marshal.ReadInt32(record, 24) != TcpIpData1) return;
        ushort id = (ushort)Marshal.ReadInt16(record, 40);
        int len = (ushort)Marshal.ReadInt16(record, 86);
        IntPtr data = Marshal.ReadIntPtr(record, 96);
        if (data == IntPtr.Zero || len < 12) return;
        int ptrSize = (Marshal.ReadInt16(record, 4) & 0x40) != 0 ? 8 : 4;

        switch (id)
        {
            case 1074: // TCP receive: Tcb, NumBytes
            {
                if (len < ptrSize + 4) return;
                long tcb = ReadPtr(data, 0, ptrSize);
                uint bytes = (uint)Marshal.ReadInt32(data, ptrSize);
                if (bytes > 0 && TryGetTcb(tcb, out var conn) && !conn.Loopback) Add(conn.Pid, bytes, 0);
                return;
            }
            case 1159: // TCP send: Tcb, Injected (UTF-16LE Z-string), NumBytes
            {
                if (len < ptrSize + 6) return;
                long tcb = ReadPtr(data, 0, ptrSize);
                int off = ptrSize;
                while (off + 1 < len && Marshal.ReadInt16(data, off) != 0) off += 2;
                off += 2;
                if (off + 4 > len) return;
                uint bytes = (uint)Marshal.ReadInt32(data, off);
                if (bytes > 0 && TryGetTcb(tcb, out var conn) && !conn.Loopback) Add(conn.Pid, 0, bytes);
                return;
            }
            case 1169: // UDP send: Endpoint, NumMessages, NumBytes, LocalSockAddr, RemoteSockAddr, Pid
            case 1170: // UDP receive
            {
                int off = ptrSize + 4;
                if (off + 4 > len) return;
                uint bytes = (uint)Marshal.ReadInt32(data, off);
                if (bytes == 0) return;
                off += 4;
                if (!TrySkipSockAddr(data, len, ref off, out bool l1)) return;
                if (!TrySkipSockAddr(data, len, ref off, out bool l2)) return;
                if (l1 || l2 || off + 4 > len) return;
                int pid = Marshal.ReadInt32(data, off);
                if (pid > 0) Add(pid, id == 1170 ? bytes : 0, id == 1169 ? bytes : 0);
                return;
            }
            case 1300: // TCP connection rundown: Tcb, LocalAddr, RemoteAddr, State, Pid
            {
                if (len < ptrSize + 16) return;
                long tcb = ReadPtr(data, 0, ptrSize);
                int off = ptrSize;
                if (!TrySkipSockAddr(data, len, ref off, out bool l1)) return;
                if (!TrySkipSockAddr(data, len, ref off, out bool l2)) return;
                if (off + 8 > len) return;
                int pid = Marshal.ReadInt32(data, off + 4);
                if (pid > 0) SetTcb(tcb, pid, l1 || l2);
                return;
            }
            case 1017: // TCP accept complete
            case 1033: // TCP connect complete
            {
                int off = 0;
                if (!TrySkipSockAddr(data, len, ref off, out bool l1)) return;
                if (!TrySkipSockAddr(data, len, ref off, out bool l2)) return;
                if (off + 12 + ptrSize > len) return;
                int status = Marshal.ReadInt32(data, off);
                int pid = Marshal.ReadInt32(data, off + 4);
                long tcb = ReadPtr(data, off + 12, ptrSize);
                if (status == 0 && pid > 0) SetTcb(tcb, pid, l1 || l2);
                return;
            }
            case 1038: // TCP close issued
            {
                int off = 0;
                if (!TrySkipSockAddr(data, len, ref off, out _)) return;
                if (!TrySkipSockAddr(data, len, ref off, out _)) return;
                if (off + 12 + ptrSize > len) return;
                long tcb = ReadPtr(data, off + 12, ptrSize);
                RemoveTcb(tcb);
                return;
            }
        }
    }

    private bool TryGetTcb(long tcb, out (int Pid, bool Loopback) conn)
    {
        lock (_tcbsLock) return _tcbs.TryGetValue(tcb, out conn);
    }

    private void SetTcb(long tcb, int pid, bool loopback)
    {
        lock (_tcbsLock)
        {
            if (_tcbs.Count >= MaxTcbs && !_tcbs.ContainsKey(tcb)) _tcbs.Clear();
            _tcbs[tcb] = (pid, loopback);
        }
    }

    private void RemoveTcb(long tcb)
    {
        lock (_tcbsLock) _tcbs.Remove(tcb);
    }

    private void Add(int pid, long down, long up)
    {
        lock (_lock)
        {
            if (!_wanted) return;
            if (_totals.TryGetValue(pid, out var current))
                _totals[pid] = (current.Down + down, current.Up + up);
            else if (_totals.Count < MaxPids)
                _totals[pid] = (down, up);
        }
    }

    private static long ReadPtr(IntPtr data, int offset, int ptrSize)
        => ptrSize == 8 ? Marshal.ReadInt64(data, offset) : (uint)Marshal.ReadInt32(data, offset);

    private static bool TrySkipSockAddr(IntPtr data, int len, ref int off, out bool loopback)
    {
        loopback = false;
        if (off + 4 > len) return false;
        int slen = Marshal.ReadInt32(data, off);
        off += 4;
        if (slen < 0 || off + slen > len) return false;
        if (slen >= 8)
        {
            ushort family = (ushort)Marshal.ReadInt16(data, off);
            if (family == 2 /* AF_INET */)
            {
                uint addr = (uint)Marshal.ReadInt32(data, off + 4);
                loopback = IsLoopbackIpv4(addr);
            }
            else if (family == 23 /* AF_INET6 */ && slen >= 24)
            {
                Span<byte> addr = stackalloc byte[16];
                for (int i = 0; i < 16; i++) addr[i] = Marshal.ReadByte(data, off + 8 + i);
                loopback = IsLoopbackIpv6(addr);
            }
        }
        off += slen;
        return true;
    }

    // Network byte order IPv4 read as little-endian uint32 has the first octet in the low byte.
    internal static bool IsLoopbackIpv4(uint littleEndianAddress) => (littleEndianAddress & 0xFF) == 127;

    // Matches ::1 and IPv4-mapped ::ffff:127.0.0.0/104.
    internal static bool IsLoopbackIpv6(ReadOnlySpan<byte> addr)
    {
        if (addr.Length < 16) return false;
        bool zeros10 = true;
        for (int i = 0; i < 10; i++) if (addr[i] != 0) { zeros10 = false; break; }
        if (!zeros10) return false;
        if (addr[10] == 0 && addr[11] == 0 && addr[12] == 0 && addr[13] == 0 && addr[14] == 0 && addr[15] == 1) return true;
        return addr[10] == 0xFF && addr[11] == 0xFF && addr[12] == 127;
    }

    private static void Control(ulong session, string? name, uint code)
    {
        IntPtr properties = Properties();
        try { ControlTraceW(session, name, properties, code); }
        finally { Marshal.FreeHGlobal(properties); }
    }

    private const int PropertiesSize = 120 + 512;
    private static IntPtr Properties()
    {
        IntPtr p = Marshal.AllocHGlobal(PropertiesSize);
        ResetProperties(p);
        return p;
    }

    private static void ResetProperties(IntPtr p)
    {
        Marshal.Copy(Zeros, 0, p, PropertiesSize);
        Marshal.WriteInt32(p, 0, PropertiesSize);
        Marshal.WriteInt32(p, 40, 1);
        Marshal.WriteInt32(p, 44, 0x20000);
        Marshal.WriteInt32(p, 48, 32);
        Marshal.WriteInt32(p, 52, 2);
        Marshal.WriteInt32(p, 56, 16);
        Marshal.WriteInt32(p, 64, 0x100);
        Marshal.WriteInt32(p, 68, 1);
        Marshal.WriteInt32(p, 116, 120);
    }

    private static readonly byte[] Zeros = new byte[120 + 2048];
    private static IntPtr Zeroed(int size)
    {
        IntPtr p = Marshal.AllocHGlobal(size);
        Marshal.Copy(Zeros, 0, p, size);
        return p;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _wanted = false;
            _state = ProcessNetworkState.Inactive;
            StopTrace();
        }
    }

    private sealed class TraceRefused(string call, uint error) : Exception($"{call} failed: {error}")
    {
        public uint Error { get; } = error;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void EventRecordCallback(IntPtr record);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern uint StartTraceW(out ulong handle, string name, IntPtr properties);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern uint ControlTraceW(ulong handle, string? name, IntPtr properties, uint code);
    [DllImport("advapi32.dll")] private static extern uint EnableTraceEx2(ulong handle, in Guid provider, uint code, byte level, ulong any, ulong all, uint timeout, IntPtr parameters);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern ulong OpenTraceW(IntPtr logfile);
    [DllImport("advapi32.dll")] private static extern uint ProcessTrace(ulong[] handles, uint count, IntPtr start, IntPtr end);
    [DllImport("advapi32.dll")] private static extern uint CloseTrace(ulong handle);
    [DllImport("advapi32.dll")] private static extern uint QueryAllTracesW([In] IntPtr[] properties, uint count, out uint loggers);
}
