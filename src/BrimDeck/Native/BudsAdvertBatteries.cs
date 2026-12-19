using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows.Threading;
using BrimDeck.Core;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;

namespace BrimDeck.Native;

// Xiaomi, Redmi, OPPO and OnePlus earbuds: each bud's and the case's charge, from the advertisement of their makers' pop-up
// (BudsAdvert), as AppleBatteries reads AirPods. A passive scan (no requests sent) runs only while the page or the collapsed
// reading shows and earbuds of that brand are connected over Bluetooth (by their name, BudsAdvert.Brand), one watcher for each
// advertisement shape, filtered by the stack to that shape. An advertisement that names the earbuds' classic address counts for
// the connected device of that address only, at any signal; one that names none (Xiaomi's second generation, OPPO's without the
// address flag) counts only with a strong signal (the buds next to the PC) while one device of the brand is connected, as the
// AirPods' does. Its entry takes the connected device's key, replacing the single level Windows has for it.
internal sealed class BudsAdvertBatteries(Dispatcher dispatcher, Action<DeviceSource, IReadOnlyList<DeviceBattery>> report) : IDeviceSource
{
    private const short StrongSignal = -60;
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(5), LastRetry = TimeSpan.FromMinutes(5);
    // Identical payloads from one sender are passed on at most every RefreshMs (< Fresh), so the reading stays fresh.
    private const long RefreshMs = 10_000;

    // One advertisement shape: the brand it belongs to, the pattern the stack filters by, and its parser (given the section's
    // data after the company id or UUID).
    private sealed record Shape(BudsBrand Brand, byte DataType, byte[] Prefix, Func<byte[], BudsAdvertReading?> Parse);
    private static readonly Shape[] Shapes =
    [
        new(BudsBrand.Xiaomi, 0xFF, Little(BudsAdvert.XiaomiCompany), data => BudsAdvert.XiaomiManufacturer(data)),
        new(BudsBrand.Xiaomi, 0x16, Little(BudsAdvert.XiaomiService), data => BudsAdvert.XiaomiServiceData(data)),
        new(BudsBrand.Oppo, 0xFF, Little(BudsAdvert.OppoCompany), data => BudsAdvert.OppoManufacturer(data)),
        new(BudsBrand.Oppo, 0xFF, Little(BudsAdvert.OnePlusCompany), data => BudsAdvert.OppoManufacturer(data)),
    ];
    private static byte[] Little(ushort value) => [(byte)value, (byte)(value >> 8)];

    private sealed class Scan(Shape shape)
    {
        public Shape Shape { get; } = shape;
        public BluetoothLEAdvertisementWatcher? Watcher;
        public DispatcherTimer? Retry;
        public TimeSpan BackOff = FirstRetry;
        // Per sender (its rotating LE address): the last payload and when it was passed on. Touched on the watcher's thread.
        public readonly Dictionary<ulong, (byte[] Bytes, long At)> Last = [];
    }
    private readonly Scan[] _scans = Shapes.Select(shape => new Scan(shape)).ToArray();

    private DeviceDemand _demand;
    // The connected devices of each brand, from the Bluetooth source's list.
    private IReadOnlyList<DeviceBattery> _targets = [];
    // The readings heard for each device key, with when; merged per part when shown (BudsAdvert.Merge).
    private readonly Dictionary<string, List<(DateTimeOffset At, IReadOnlyList<PartBattery> Parts)>> _heard = new(StringComparer.Ordinal);
    private DispatcherTimer? _stale;
    private IReadOnlyList<DeviceBattery> _shown = [];

    // It adds to what the Bluetooth source lists; it never lists a device of its own.
    public bool Listed => true;

    public void Start(DeviceDemand demand) { _demand = demand; Update(); }
    public void Stop() { _demand = DeviceDemand.None; _targets = []; _heard.Clear(); Update(); }
    public void Refresh() { }
    public void ReadNow(bool woke) { }
    public void Dispose() => Stop();

    // Every list the Bluetooth source reports (connected devices only, unmerged): which brands' earbuds are connected.
    public void Consider(IReadOnlyList<DeviceBattery> connected)
    {
        var targets = connected.Where(device => device.Address is not null && device.Kind is DeviceKind.Earbuds or DeviceKind.Headphones && BudsAdvert.Brand(device.Name) is not null)
            .Select(device => device with { Source = DeviceSource.Bluetooth }).ToList();
        var keys = targets.Select(device => device.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var gone in _heard.Keys.Where(key => !keys.Contains(key)).ToList()) _heard.Remove(gone);
        _targets = targets;
        Update();
    }

    private void Update()
    {
        foreach (var scan in _scans)
        {
            bool wanted = _demand == DeviceDemand.Watch && _targets.Any(device => BudsAdvert.Brand(device.Name) == scan.Shape.Brand);
            if (!wanted) { scan.Retry?.Stop(); scan.BackOff = FirstRetry; }
            if (wanted && scan.Watcher is null && scan.Retry?.IsEnabled != true) Begin(scan);
            else if (!wanted && scan.Watcher is not null) Drop(scan);
        }
        Publish();
    }

    private void Begin(Scan scan)
    {
        try
        {
            var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Passive };
            watcher.AdvertisementFilter.BytePatterns.Add(new BluetoothLEAdvertisementBytePattern(scan.Shape.DataType, 0, scan.Shape.Prefix.AsBuffer()));
            watcher.Received += (sender, args) => Received(scan, sender, args);
            watcher.Stopped += (sender, args) => Stopped(scan, sender, args);
            watcher.Start();
            scan.Watcher = watcher;
        }
        catch { scan.Watcher = null; }
    }

    private static void Drop(Scan scan)
    {
        if (scan.Watcher is not { } watcher) return;
        scan.Watcher = null;
        try { watcher.Stop(); } catch { }
        lock (scan.Last) scan.Last.Clear();
    }

    // Stopped by the stack rather than by Drop: started again after a while, doubling up to five minutes, while it is still wanted.
    private void Stopped(Scan scan, BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementWatcherStoppedEventArgs args)
    {
        if (args.Error == BluetoothError.Success) return;
        dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (sender != scan.Watcher) return;
            Drop(scan);
            if (_demand != DeviceDemand.Watch) return;
            scan.Retry ??= new DispatcherTimer(DispatcherPriority.Background, dispatcher);
            scan.Retry.Tick -= RetryTick; scan.Retry.Tick += RetryTick;
            scan.Retry.Interval = scan.BackOff;
            scan.Retry.Start();
            scan.BackOff = TimeSpan.FromTicks(Math.Min(scan.BackOff.Ticks * 2, LastRetry.Ticks));
        });
    }
    private void RetryTick(object? sender, EventArgs e) { (sender as DispatcherTimer)?.Stop(); Update(); }

    private void Received(Scan scan, BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementReceivedEventArgs args)
    {
        if (sender != scan.Watcher) return;
        foreach (var section in args.Advertisement.DataSections)
        {
            if (section.DataType != scan.Shape.DataType) continue;
            var bytes = section.Data.ToArray();
            if (bytes.Length < 2 || bytes[0] != scan.Shape.Prefix[0] || bytes[1] != scan.Shape.Prefix[1]) continue;
            long now = Environment.TickCount64;
            lock (scan.Last)
            {
                if (scan.Last.TryGetValue(args.BluetoothAddress, out var last) && last.Bytes.AsSpan().SequenceEqual(bytes) && now - last.At < RefreshMs) continue;
                scan.Last[args.BluetoothAddress] = (bytes, now);
                // A crowded room's senders are not kept for ever.
                if (scan.Last.Count > 64) foreach (var old in scan.Last.Where(entry => now - entry.Value.At > RefreshMs * 3).Select(entry => entry.Key).ToList()) scan.Last.Remove(old);
            }
            if (scan.Shape.Parse(bytes[2..]) is not { } reading) continue;
            bool strong = args.RawSignalStrengthInDBm >= StrongSignal;
            dispatcher.BeginInvoke(DispatcherPriority.Background, () => Heard(scan, reading, strong));
        }
    }

    private void Heard(Scan scan, BudsAdvertReading reading, bool strong)
    {
        // The (re)started scan hears again: a later abort starts the back-off from the beginning.
        scan.BackOff = FirstRetry;
        if (_demand != DeviceDemand.Watch) return;
        var brand = _targets.Where(device => BudsAdvert.Brand(device.Name) == reading.Brand).ToList();
        DeviceBattery? target = reading.Addresses.Count > 0
            ? _targets.FirstOrDefault(device => reading.Addresses.Contains(device.Address!, StringComparer.Ordinal))
            : strong && brand.Count == 1 ? brand[0] : null;
        if (target is null) return;
        if (!_heard.TryGetValue(target.Key, out var list)) _heard[target.Key] = list = [];
        var now = DateTimeOffset.UtcNow;
        list.RemoveAll(entry => now - entry.At > Fresh);
        list.Add((now, reading.Parts));
        if (list.Count > 16) list.RemoveRange(0, list.Count - 16);
        Publish();
    }

    private void Expire(object? sender, EventArgs e) { _stale?.Stop(); Publish(); }

    private void Publish()
    {
        _stale?.Stop();
        var now = DateTimeOffset.UtcNow;
        List<DeviceBattery> shown = [];
        DateTimeOffset? oldest = null;
        if (_demand == DeviceDemand.Watch)
            foreach (var target in _targets)
            {
                if (!_heard.TryGetValue(target.Key, out var list)) continue;
                var parts = BudsAdvert.Merge(list, now, Fresh);
                if (parts.Count == 0) continue;
                foreach (var entry in list) if (now - entry.At <= Fresh && (oldest is null || entry.At < oldest)) oldest = entry.At;
                var buds = parts.Where(part => part.Part != BatteryPart.Case && part.Percent is not null).ToList();
                shown.Add(target with
                {
                    Source = DeviceSource.Broadcast, Kind = parts.Any(part => part.Part != BatteryPart.Case) ? DeviceKind.Earbuds : target.Kind,
                    Percent = buds.Count > 0 ? buds.Min(part => part.Percent) : target.Percent, Parts = parts,
                    Charging = buds.Count > 0 && buds.All(part => part.Charging)
                });
            }
        // Each part leaves once its latest level is no longer fresh, without waiting for another advertisement.
        if (oldest is { } first)
        {
            _stale ??= new DispatcherTimer(DispatcherPriority.Background, dispatcher);
            _stale.Tick -= Expire; _stale.Tick += Expire;
            _stale.Interval = Fresh - (now - first) + TimeSpan.FromMilliseconds(50);
            _stale.Start();
        }
        if (shown.Count == 0 && _shown.Count == 0) return;
        if (shown.Count == _shown.Count && shown.Zip(_shown).All(pair => pair.First.Same(pair.Second))) return;
        _shown = shown;
        report(DeviceSource.Broadcast, shown);
    }
}
