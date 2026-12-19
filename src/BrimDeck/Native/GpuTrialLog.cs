using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;
using BrimDeck.Core;

namespace BrimDeck.Native;

// Only for the render-gpu trial. One query for the process, regardless of the number of displays.
internal static class GpuTrialLog
{
    private const string Dedicated = @"\GPU Process Memory(*)\Dedicated Usage";
    private const string Shared = @"\GPU Process Memory(*)\Shared Usage";
    private const string Engine = @"\GPU Engine(*)\Running Time";
    private static readonly string PathName = Path.Combine(AppContext.BaseDirectory, "render-gpu.log");
    private static volatile int _tier;

    public static void Start(CancellationToken stop, string environment)
    {
        // Tier belongs to the WPF dispatcher. PDH, DXGI and even opening the log stay off it.
        _tier = RenderCapability.Tier >> 16;
        RenderCapability.TierChanged += (_, _) => _tier = RenderCapability.Tier >> 16;
        _ = Task.Run(() => Run(stop, environment));
    }

    private static async Task Run(CancellationToken stop, string environment)
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
            string header = $"{DateTimeOffset.Now:O} pid={process.Id} d3d9={GetModuleHandleW("d3d9.dll") != 0} {environment} tier={_tier} units=bytes";
            Write(header, null);

            using var query = new PdhQuery();
            query.Add(Dedicated);
            query.Add(Shared);
            query.Add(Engine);
            var adapters = GpuAdapters.Read().Adapters;
            var last = new Dictionary<ulong, long>();
            while (await timer.WaitForNextTickAsync(stop))
            {
                process.Refresh();
                var line = new StringBuilder($"{DateTimeOffset.Now:O} private={process.PrivateMemorySize64} workingSet={process.WorkingSet64} tier={_tier}");
                if (query.Collect())
                {
                    var dedicated = Read(query, Dedicated);
                    var shared = Read(query, Shared);
                    var running = Read(query, Engine);
                    var ids = dedicated.Keys.Union(shared.Keys).Union(running.Keys).ToArray();
                    if (ids.Any(id => !adapters.ContainsKey(id) && !last.ContainsKey(id))) adapters = GpuAdapters.Read().Adapters;
                    // Memory alone does not identify the renderer on a hybrid laptop. Report every
                    // adapter on which this PID's cumulative 3D engine time advanced in this interval.
                    foreach (ulong id in ids.Union(adapters.Values.Where(a => !a.Software).Select(a => a.Luid)))
                    {
                        string activity = !running.TryGetValue(id, out long time) ? "NA"
                            : time > last.GetValueOrDefault(id) ? "active" : "idle";
                        line.Append($" [{adapters.GetValueOrDefault(id)?.Name} {id:x16} 3D={activity}");
                        line.Append($" dedicated={Bytes(dedicated, id)}");
                        line.Append($" shared={Bytes(shared, id)}]");
                    }
                    if (ids.Length == 0) line.Append(" no-pid-counters");
                    last = running;
                }
                else line.Append(" PDH=unavailable");
                Write(header, line.ToString());
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception ex) { Write($"{DateTimeOffset.Now:O} sampling stopped {ex.GetType().Name}", null); }
    }

    private static Dictionary<ulong, long> Read(PdhQuery query, string path)
    {
        var sums = new Dictionary<ulong, long>();
        foreach (var (name, value) in query.Read(path))
        {
            if (GpuReadings.Pid(name) != Environment.ProcessId || GpuReadings.Luid(name) is not { } id) continue;
            if (path == Engine && !name.EndsWith("_engtype_3D", StringComparison.OrdinalIgnoreCase)) continue;
            sums[id] = sums.GetValueOrDefault(id) + (long)value;
        }
        return sums;
    }

    private static string Bytes(Dictionary<ulong, long> values, ulong id) => values.TryGetValue(id, out long value) ? value.ToString() : "NA";

    private static void Write(string header, string? sample)
    {
        try
        {
            var file = new FileInfo(PathName);
            if (!file.Exists || file.Length > 1024 * 1024) File.WriteAllText(PathName, header + Environment.NewLine);
            else if (sample is null) File.AppendAllText(PathName, header + Environment.NewLine);
            if (sample is not null) File.AppendAllText(PathName, sample + Environment.NewLine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string name);
}
