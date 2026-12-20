namespace BrimDeck.Core;

// Earbuds whose makers' own control channel, an RFCOMM service beside the audio, gives each bud's and the case's charge: the
// channel their phone apps use. BudsLinkBatteries (in the app) opens it on a connected device whose name a protocol claims and
// whose service records list the protocol's service, now and then, runs one session over it and closes it again. A session
// sends only reads (or nothing, where the earbuds send their state once the channel opens), and the replies the earbuds wait
// for (acknowledgements, the time they ask), never a setting, a mode or a firmware command.

// One reading of a channel: its own transport and framing are the protocol's (Feed takes the bytes as they come, in pieces of
// any size). Made afresh for each opening of the channel, on one thread at a time.
public interface IBudsSession
{
    // The frames to send once the channel opens, in order; empty to listen only.
    IReadOnlyList<byte[]> Opening { get; }
    // Bytes the earbuds sent; the frames to send back now, in order (an acknowledgement, the next read), empty for none.
    IReadOnlyList<byte[]> Feed(ReadOnlySpan<byte> data);
    // The parts read: left and right (both listed when either is known, the unknown one without a level), then the case when
    // known; empty while nothing is read. A one-piece headset gives its one level as Left alone (Single).
    IReadOnlyList<PartBattery> Parts { get; }
    // A headset with one level, not earbuds: Parts then holds that level alone.
    bool Single { get; }
    // Whether the session has what it came for: the channel is closed then. Without it, it closes at the protocol's Wait.
    bool Done { get; }
}

// A protocol: the stable id its reads are known by (logs, tests), the names it claims, the RFCOMM services it is spoken on (tried
// in this order; one the device's records do not list is never opened), how long a session may take, and a new session.
public sealed record BudsProtocol(string Id, Func<string, bool> Claims, IReadOnlyList<Guid> Services, TimeSpan Wait, Func<IBudsSession> Start);

public static class BudsLinks
{
    // Every protocol, the makers' own first, the Google Fast Pair stream (spoken by many makers' earbuds) last.
    public static IReadOnlyList<BudsProtocol> All { get; } =
        [.. HuaweiBuds.Protocols, .. VivoBuds.Protocols, .. OppoBuds.Protocols, .. SamsungBuds.Protocols, .. SonyBuds.Protocols,
         .. NothingBuds.Protocols, .. FastPairBuds.Protocols];

    // The protocols that may be tried on a device of this name, in order. Asked for every device each time the list is drawn
    // (Readable); a computer knows a handful of names, so each is worked out once.
    public static IReadOnlyList<BudsProtocol> For(string? name) =>
        name is null ? [] : Claimed.GetOrAdd(name, static name => [.. All.Where(protocol => protocol.Claims(name))]);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, IReadOnlyList<BudsProtocol>> Claimed = new(StringComparer.Ordinal);

    // Whether a device's control channel may be read: a Bluetooth headset or earbuds that some protocol claims. The Fast Pair
    // stream claims every name (whether the device speaks it is known only from its service records), so a device it alone
    // claims counts once it has been read over it (DeviceSource.Link).
    public static bool Readable(DeviceBattery device)
        => device.Address is not null && device.Kind is DeviceKind.Earbuds or DeviceKind.Headphones
            && (device.Source == DeviceSource.Link || DeviceReadSwitches.IsOff(SwitchKey(device))
                || For(device.Name).Any(protocol => !FastPairBuds.Protocols.Contains(protocol)));

    // The key of the device's read switch (DeviceChoice.Hardware, DeviceReadSwitches): its Bluetooth address, which stays the same
    // whichever source reads it (two pairs of one model have one vendor and product but two switches).
    public static string SwitchKey(DeviceBattery device) => "BT:" + device.Address;

    // A name that contains any of these, case ignored.
    public static Func<string, bool> Named(params string[] words) => name => words.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase));

    // A level 0–100, or null outside it.
    public static int? Level(int value) => value is >= 0 and <= 100 ? value : null;

    // Left and right (both, when either is known), then the case when known; a one-piece headset's level alone.
    public static IReadOnlyList<PartBattery> Parts(PartBattery? left, PartBattery? right, PartBattery? @case)
    {
        List<PartBattery> parts = [];
        if (left?.Percent is not null || right?.Percent is not null)
        {
            parts.Add(left?.Percent is not null ? left.Value with { Part = BatteryPart.Left } : new(BatteryPart.Left, null, false));
            parts.Add(right?.Percent is not null ? right.Value with { Part = BatteryPart.Right } : new(BatteryPart.Right, null, false));
        }
        if (@case?.Percent is not null) parts.Add(@case.Value with { Part = BatteryPart.Case });
        return parts;
    }
}
