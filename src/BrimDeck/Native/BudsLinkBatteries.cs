using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows.Threading;
using BrimDeck.Core;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Rfcomm;
using Windows.Networking.Sockets;
using Windows.Storage.Streams;

namespace BrimDeck.Native;

// Earbuds read over their maker's control channel (BudsLinks): each bud's and the case's charge where neither Windows nor an
// advertisement gives it. For a connected headset or earbuds that a protocol claims by name, whose read switch is on, the
// service records Windows keeps for it are looked up (from its cache; once asked of the device if the cache lists none), the
// first protocol whose service is listed is opened over RFCOMM, its session runs until it has the levels or its time is up, and
// the channel is closed again. A device is read when it connects, when the computer wakes or the user comes back, and on
// DevicePolling.Link's long interval while its sound plays (DeviceUse); one device at a time.
//
// Many earbuds take one program on this channel at a time, so it is held only for the moment a read takes, and one that cannot
// be opened is let be: three failed reads in a row and the device is left until it connects again. If the device drops its
// Bluetooth connection within seconds of the channel opening, that protocol is never tried on it again this run.
internal sealed class BudsLinkBatteries(Dispatcher dispatcher, Action<DeviceSource, IReadOnlyList<DeviceBattery>> report) : IDeviceSource
{
    private static readonly TimeSpan Connect = TimeSpan.FromSeconds(8), Harm = TimeSpan.FromSeconds(10);
    // A reading stands this long without a newer one (three intervals), then the device shows Windows' level again.
    private static readonly TimeSpan Stands = TimeSpan.FromTicks(DevicePolling.Link.Interval.Ticks * 3);
    private const int MostFailures = 3;

    private sealed class Target(DeviceBattery device)
    {
        public DeviceBattery Device = device;
        public long LastAt = DeviceAsk.Never;
        public int Failures;
        public bool AskedDevice;
        public readonly HashSet<string> Harmful = new(StringComparer.Ordinal);
        public (IReadOnlyList<PartBattery> Parts, bool Single, DateTimeOffset At)? Reading;
        public DateTimeOffset? OpenedAt;
        // False while it is kept, disconnected, only for its harm mark, and while the source is stopped.
        public bool Present = true;
        public string? OpenedWith;
    }

    private readonly Dictionary<string, Target> _targets = new(StringComparer.Ordinal);
    private DeviceDemand _demand;
    private DispatcherTimer? _timer;
    private bool _busy;
    private IReadOnlyList<DeviceBattery> _shown = [];

    public bool Listed => true;

    public void Start(DeviceDemand demand)
    {
        _demand = demand;
        if (demand != DeviceDemand.Watch) { Stop(); return; }
        _timer ??= DevicePolling.Link.Timer(dispatcher, () => Pass(atOnce: false));
        _timer.Start();
        // Watched again (the page opened anew): what each device was asked, how often it failed and which protocol upset it are
        // kept from before, so a device is not opened again sooner than its interval allows.
        Pass(atOnce: false);
    }

    public void Stop()
    {
        _demand = DeviceDemand.None;
        _timer?.Stop();
        // Not listened to while stopped: until a list shows it again a device is taken to be away (Consider), and it keeps what
        // it was asked and how it answered.
        foreach (var target in _targets.Values) target.Present = false;
        Publish();
    }

    // The page opened: a device not read yet is read now.
    public void Refresh() => Pass(atOnce: false, unread: true);
    // The computer woke: every device is read again. The user coming back after a while is no reason to open the channel sooner.
    public void ReadNow(bool woke) => Pass(atOnce: woke);
    public void Dispose() => Stop();

    // Every list the Bluetooth source reports (connected devices only, unmerged).
    public void Consider(IReadOnlyList<DeviceBattery> connected)
    {
        var now = DateTimeOffset.UtcNow;
        var keep = new HashSet<string>(StringComparer.Ordinal);
        foreach (var device in connected)
        {
            if (device.Address is null || device.Kind is not (DeviceKind.Earbuds or DeviceKind.Headphones) || BudsLinks.For(device.Name).Count == 0) continue;
            keep.Add(device.Key);
            if (_targets.TryGetValue(device.Key, out var known)) { known.Device = device with { Source = DeviceSource.Bluetooth }; known.Present = true; }
            else _targets[device.Key] = new Target(device with { Source = DeviceSource.Bluetooth });
        }
        foreach (var gone in _targets.Keys.Where(key => !keep.Contains(key)).ToList())
        {
            // Dropped within seconds of the channel opening: that protocol is taken to have upset the device. The target is kept
            // (without its reading) so the mark stays while the device reconnects.
            var target = _targets[gone];
            // Kept while away: since the source stopped (the Bluetooth list starts empty and fills as Windows lists the devices
            // again, which is no sign of a device leaving), or for its harm mark. A device seen to drop only counts while present.
            if (!target.Present) continue;
            if (target.OpenedAt is { } opened && now - opened < Harm && target.OpenedWith is { } id)
            {
                target.Harmful.Add(id);
                NoticeCenter.Log(new InvalidOperationException($"Earbuds control channel {id}: the device disconnected right after it opened; not tried again this run."));
                target.Reading = null;
                target.Present = false;
                target.OpenedAt = null;
                continue;
            }
            _targets.Remove(gone);
        }
        // A device that (re)connects is read at once.
        Publish();
        if (_demand == DeviceDemand.Watch) Pass(atOnce: false, unread: true);
    }

    private void Pass(bool atOnce, bool unread = false)
    {
        Publish();
        if (_demand != DeviceDemand.Watch) return;
        // Every device is due at once; one is read now, the rest one after another (Read passes again when done).
        if (atOnce) foreach (var target in _targets.Values) target.LastAt = DeviceAsk.Never;
        if (_busy) return;
        foreach (var target in _targets.Values.ToList())
        {
            if (!target.Present || DeviceReadSwitches.IsOff(BudsLinks.SwitchKey(target.Device)) || target.Failures >= MostFailures) continue;
            string physical = DeviceUse.Bluetooth(target.Device.Address!);
            var use = DeviceUses.Of(target.Device.Kind) ?? InputFrom.Any;
            bool due;
            if (target.LastAt == DeviceAsk.Never) { due = true; DeviceUse.Asked(physical, use, "link"); }
            // A device whose last read failed is asked again only once it has been used since (#470).
            else if (unread) due = target.Reading is null && DevicePolling.Link.Due(target.LastAt) && DeviceUse.Due(physical, use, "link");
            else due = DevicePolling.Link.Due(target.LastAt) && DeviceUse.Due(physical, use, "link");
            if (!due) continue;
            Read(target);
            return;
        }
    }

    private async void Read(Target target)
    {
        _busy = true;
        target.LastAt = Environment.TickCount64;
        bool read = false;
        try { read = await ReadAsync(target); }
        catch (Exception ex) { NoticeCenter.Log(ex); }
        finally { _busy = false; }
        if (_demand != DeviceDemand.Watch) return;
        target.Failures = read ? 0 : target.Failures + 1;
        Publish();
        // Another device may be due.
        _ = dispatcher.BeginInvoke(DispatcherPriority.Background, () => Pass(atOnce: false, unread: true));
    }

    private async Task<bool> ReadAsync(Target target)
    {
        ulong address = Convert.ToUInt64(target.Device.Address, 16);
        using var device = await BluetoothDevice.FromBluetoothAddressAsync(address);
        if (device is null) return false;
        var protocols = BudsLinks.For(target.Device.Name).Where(protocol => !target.Harmful.Contains(protocol.Id)).ToList();
        var found = await Find(device, protocols, BluetoothCacheMode.Cached);
        // The cache lists none of the services: the device is asked for its records once (a plain SDP query, read only).
        if (found is null && !target.AskedDevice)
        {
            target.AskedDevice = true;
            found = await Find(device, protocols, BluetoothCacheMode.Uncached);
        }
        if (found is not { } use || _demand != DeviceDemand.Watch) return false;

        var session = use.Protocol.Start();
        using var socket = new StreamSocket();
        using var timeout = new CancellationTokenSource(Connect);
        await socket.ConnectAsync(use.Host, use.Service,
            SocketProtectionLevel.BluetoothEncryptionAllowNullAuthentication).AsTask(timeout.Token);
        target.OpenedAt = DateTimeOffset.UtcNow;
        target.OpenedWith = use.Protocol.Id;
        using var writer = new DataWriter(socket.OutputStream);
        using var reader = new DataReader(socket.InputStream) { InputStreamOptions = InputStreamOptions.Partial };
        using var wait = new CancellationTokenSource(use.Protocol.Wait);
        // A device that never takes what is sent would otherwise hold the channel, and every later read, for good.
        async Task Send(IReadOnlyList<byte[]> frames)
        {
            foreach (var frame in frames) { writer.WriteBytes(frame); await writer.StoreAsync().AsTask(wait.Token); }
        }
        try
        {
            await Send(session.Opening);
            while (!session.Done && !wait.IsCancellationRequested && _demand == DeviceDemand.Watch)
            {
                uint count = await reader.LoadAsync(1024).AsTask(wait.Token);
                if (count == 0) break;
                var bytes = new byte[count];
                reader.ReadBytes(bytes);
                await Send(session.Feed(bytes));
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            try { writer.DetachStream(); reader.DetachStream(); } catch { }
        }
        if (session.Parts.Count == 0) return false;
        target.Reading = (session.Parts, session.Single, DateTimeOffset.UtcNow);
        return true;
    }

    // The first protocol whose service the device's records list, in the protocols' order. The records are fetched once for all
    // the protocols: uncached, each fetch is a query sent to the device.
    // Only where to connect is kept: every service object the fetch gave is released here.
    private static async Task<(BudsProtocol Protocol, Windows.Networking.HostName Host, string Service)?> Find(BluetoothDevice device, IReadOnlyList<BudsProtocol> protocols, BluetoothCacheMode mode)
    {
        if (protocols.Count == 0) return null;
        var result = await device.GetRfcommServicesAsync(mode);
        try
        {
            if (result.Error != BluetoothError.Success) return null;
            foreach (var protocol in protocols)
                foreach (var uuid in protocol.Services)
                    if (result.Services.FirstOrDefault(service => service.ServiceId.Uuid == uuid) is { } listed)
                        return (protocol, listed.ConnectionHostName, listed.ConnectionServiceName);
            return null;
        }
        finally
        {
            foreach (var service in result.Services) service.Dispose();
        }
    }

    private void Publish()
    {
        var now = DateTimeOffset.UtcNow;
        List<DeviceBattery> shown = [];
        if (_demand == DeviceDemand.Watch)
            foreach (var target in _targets.Values)
            {
                if (!target.Present || target.Reading is not { } reading || now - reading.At > Stands || DeviceReadSwitches.IsOff(BudsLinks.SwitchKey(target.Device))) continue;
                var device = target.Device;
                if (reading.Single)
                {
                    var one = reading.Parts[0];
                    shown.Add(device with { Source = DeviceSource.Link, Percent = one.Percent, Charging = one.Charging, Parts = [] });
                    continue;
                }
                shown.Add(device.WithParts(reading.Parts, DeviceSource.Link) with { Kind = DeviceKind.Earbuds });
            }
        if (shown.Count == _shown.Count && shown.Zip(_shown).All(pair => pair.First.Same(pair.Second))) return;
        _shown = shown;
        report(DeviceSource.Link, shown);
    }
}
