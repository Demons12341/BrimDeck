using BrimDeck.Core;
using BrimDeck.Native;

// CpuProvider state machine (kernel times -> counters -> fallback -> Prime), CpuTopology classification, and live PDH smoke test.
internal static class CpuProviderChecks
{
    private const string BusyPath = @"\Processor Information(*)\% Processor Time";
    private const string HypervisorBusyPath = @"\Hyper-V Hypervisor Logical Processor(*)\% Total Run Time";
    private const string PerformancePath = @"\Processor Information(*)\% Processor Performance";
    private const string BasePath = @"\Processor Information(*)\Processor Frequency";

    private sealed class Counters : ICounterSource
    {
        public bool Collects = true;
        public HashSet<string> Added = [];
        public Dictionary<string, List<(string, double)>> Values = [];
        public bool Add(string path) { Added.Add(path); return true; }
        public bool Collect() => Collects;
        public IReadOnlyList<(string Instance, double Value)> Read(string path) => Values.TryGetValue(path, out var list) ? list : [];
    }

    public static void Run(Action<string, bool> check)
    {
        var counters = new Counters();
        long idle = 0, kernel = 0, user = 0;
        int reads = 0;
        (long, long, long)[]? Times() { reads++; return [(idle, kernel, user), (idle, kernel, user), (idle, kernel, user), (idle, kernel, user)]; }
        void Advance(long busy, long free) { idle += free; kernel += busy + free; }
        var cpu = new CpuProvider(counters, Times);

        bool notAttachedInitially = !cpu.Attached;
        Advance(50, 50);
        var first = cpu.Sample(false);
        Advance(25, 75);
        var second = cpu.Sample(false);
        check("cpu: pre-attach uses kernel times after baseline with waiting frequency",
            notAttachedInitially && !first.HasValue && second.TryGet(out var fallback) && fallback.Cores.Count == 4
            && fallback.Cores.All(core => Math.Abs(core.Usage - .25) < 1e-9 && core.FrequencyMhz.Reason == Why.Waiting));

        cpu.Attach();
        counters.Values[BusyPath] = [("0,0", 40), ("0,1", 60)];
        int before = reads;
        var read = cpu.Sample(true);
        int afterFirst = reads;
        cpu.Sample(true); cpu.Sample(true);
        check("cpu: after Attach counters take over and stop reading kernel times",
            cpu.Attached
            && read.TryGet(out var fromCounters) && fromCounters.Cores.Count == 2
            && Math.Abs(fromCounters.Cores[0].Usage - .4) < 1e-9 && Math.Abs(fromCounters.Cores[1].Usage - .6) < 1e-9
            && afterFirst == before + 1 && reads == afterFirst);

        // Counters stop: keep last reading while taking a fresh kernel-times baseline, then report only the new window.
        Advance(900, 100);
        var kept = cpu.Sample(false);
        var keptAgain = cpu.Sample(false);
        Advance(20, 80);
        var resumed = cpu.Sample(false);
        check("cpu: counter loss holds last reading during baseline and resumes kernel times over fresh window",
            kept.TryGet(out var a) && keptAgain.TryGet(out var b) && ReferenceEquals(a, b) && a.Cores.Count == 2
            && resumed.TryGet(out var c) && c.Cores.Count == 4 && c.Cores.All(core => Math.Abs(core.Usage - .2) < 1e-9));

        // Prime resets baselines for counters, counters->times fallback, and kernel times alone.
        var restartCounters = new Counters();
        var restart = new CpuProvider(restartCounters, Times);
        restart.Attach();
        restartCounters.Values[BusyPath] = [("0,0", 40), ("0,1", 60)];
        restart.Sample(true);
        restartCounters.Values[BusyPath] = [("0,0", 10), ("0,1", 10)];
        restart.Prime(true);
        bool waitingAfterPrime = !restart.Sample(false).HasValue;
        restartCounters.Values[BusyPath] = [("0,0", 80), ("0,1", 90)];
        var freshRead = restart.Sample(true);
        restartCounters.Values[BusyPath] = [("0,0", 10), ("0,1", 10)];
        restart.Prime(true);
        restartCounters.Values.Remove(BusyPath);
        bool noStaleOnEmpty = !restart.Sample(true).HasValue;
        check("cpu: Prime discards idle-stretch averages and reports only fresh counter windows",
            waitingAfterPrime && freshRead.TryGet(out var fresh) && Math.Abs(fresh.Cores[0].Usage - .8) < 1e-9 && Math.Abs(fresh.Cores[1].Usage - .9) < 1e-9 && noStaleOnEmpty);

        var swapCounters = new Counters();
        var swap = new CpuProvider(swapCounters, Times);
        swap.Attach();
        swapCounters.Values[BusyPath] = [("0,0", 40), ("0,1", 60)];
        swap.Sample(true);
        swapCounters.Values.Remove(BusyPath);
        Advance(100, 100); swap.Prime(true); Advance(20, 80);
        var swapRead = swap.Sample(true);
        var offTimes = new CpuProvider(new Counters(), Times);
        Advance(50, 50); offTimes.Sample(false); Advance(25, 75); offTimes.Sample(false);
        Advance(900, 100); offTimes.Prime(false); Advance(20, 80);
        check("cpu: Prime on kernel times (after counters or standalone) covers only the new window",
            swapRead.TryGet(out var swapped) && swapped.Cores.All(core => Math.Abs(core.Usage - .2) < 1e-9)
            && offTimes.Sample(false).TryGet(out var window) && window.Cores.All(core => Math.Abs(core.Usage - .2) < 1e-9));

        // Topology classification: hybrid SMT, hybrid no-SMT, and homogeneous SMT.
        var hybridSmt = CpuTopology.Classify(new Dictionary<(int, int), (int, int)>
        {
            [(0, 0)] = (0, 1), [(0, 1)] = (0, 1), [(0, 2)] = (2, 1), [(0, 3)] = (2, 1), [(0, 4)] = (4, 0), [(0, 5)] = (5, 0)
        });
        var hybridNoSmt = CpuTopology.Classify(new Dictionary<(int, int), (int, int)> { [(0, 0)] = (0, 1), [(0, 1)] = (1, 0) });
        var homoSmt = CpuTopology.Classify(new Dictionary<(int, int), (int, int)> { [(0, 0)] = (0, 0), [(0, 1)] = (0, 0), [(0, 2)] = (2, 0), [(0, 3)] = (2, 0) });
        check("cpu topology: classifies hybrid SMT threads, single-thread cores, and homogeneous sequential logical cores",
            hybridSmt[(0, 0)] == new CpuTopology.CoreKind(0, CoreTier.Performance, 1, 1)
            && hybridSmt[(0, 1)] == new CpuTopology.CoreKind(0, CoreTier.Performance, 1, 2)
            && hybridSmt[(0, 4)] == new CpuTopology.CoreKind(1, CoreTier.Efficiency, 1, null)
            && hybridNoSmt[(0, 0)] == new CpuTopology.CoreKind(0, CoreTier.Performance, 1, null)
            && hybridNoSmt[(0, 1)] == new CpuTopology.CoreKind(1, CoreTier.Efficiency, 1, null)
            && homoSmt[(0, 0)] == new CpuTopology.CoreKind(0, CoreTier.Unknown, 1, null)
            && homoSmt[(0, 3)] == new CpuTopology.CoreKind(0, CoreTier.Unknown, 4, null));

        // Hyper-V's counters read 100 % at rest when the power plan disables processor idle (#638): with them offered, the busy time is
        // still Windows' own, in every processor group.
        var hostCounters = new Counters();
        var host = new CpuProvider(hostCounters, Times);
        host.Attach();
        hostCounters.Values[HypervisorBusyPath] = [("Hv LP 0", 100), ("Hv LP 1", 100), ("_Total", 100)];
        hostCounters.Values[BusyPath] = [("0,0", 14.7), ("0,_Total", 14.7), ("1,0", 3.8), ("1,_Total", 3.8), ("_Total", 9.25)];
        hostCounters.Values[BasePath] = [("0,0", 2500), ("1,0", 2500)];
        hostCounters.Values[PerformancePath] = [("0,0", 160), ("1,0", 160)];
        check("cpu: Hyper-V counters stuck at 100 % do not reach the usage, and every processor group is read",
            !hostCounters.Added.Any(path => path.Contains("Hyper-V")) && host.Sample(true).TryGet(out var hosted) && hosted.Cores.Count == 2 && Math.Abs(hosted.Usage - .0925) < 1e-9
            && hosted.Cores.All(core => core.FrequencyMhz.TryGet(out var mhz) && Math.Abs(mhz - 4000) < 1e-9));

        // Live machine smoke test: structure and valid range only.
        using var pdh = new PdhQuery();
        var real = new CpuProvider(pdh);
        real.Sample(false);
        Thread.Sleep(250);
        var kernelRead = real.Sample(false);
        real.Attach();
        check("cpu: live kernel times yield valid per-core shares and PDH counters attach",
            real.Attached && kernelRead.TryGet(out var live) && live.Cores.Count > 0 && live.Cores.All(core => core.Usage is >= 0 and <= 1));
    }
}
