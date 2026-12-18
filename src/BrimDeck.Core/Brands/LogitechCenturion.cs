namespace BrimDeck.Core;

// Logitech's headsets that speak Centurion rather than HID++, on vendor usage page 0xFFA0 usage 1 with 64-byte reports.
//
// The G PRO X 2 LIGHTSPEED on its receiver (046D:0AF7) takes output report 0x51 with the fixed legacy battery request
// 51 08 00 03 1A 00 03 00 04 0A, zeros to 64 bytes, and answers 51 0B .. with 04 at 8, the percent at 10 and the state at 12
// (0 on battery, 2 charging). 51 03 is an acknowledgement and 51 05 a power notice, neither a reading; a power notice with 00
// at 6 says the headset is off. From vigil-watt's CenturionCodec (MIT; measured on the receiver on Windows, so the page as
// is: 45 % on battery, 43 % charging), HeadsetControl's logitech_gpro_x2_lightspeed.hpp (GPL; facts only: the legacy request,
// the acknowledgement and the power notices) and HaloBattery v1.18.0's logitech_centurion.py (MIT; the same).
//
// The later ones frame every message as report 0x50, address 0x23: 50 23 <length> <flags> <payload>, the length counting the
// flags byte and the payload, flags 0 for a message in one frame, zeros to 64 bytes. A payload is [feature index, function << 4
// | software id, parameters...]; an answer repeats the first two bytes, an error is [FF, feature index, function | software id,
// code]. Root (index 0) function 0 finds a feature: parameters its id, high byte first; answer [index, type, version], index 0
// when absent. Their battery feature is 0x0104 (function 0: [percent, a rounded percent, state], state 0 on battery, 1 and 2
// charging, 3 charged: on the charger, so charging here as for HID++). On a wireless dongle the headset sits behind the
// dongle's bridge feature 0x0003: function 1 sends the headset a message [0x00, feature index, function | software id,
// parameters] as [bridge, 1 << 4 | software id, length high nibble, length low byte, message]; the dongle acknowledges with
// [bridge, 1 << 4 | software id] and delivers the headset's answer as [bridge, 0x10, length, length, 0x00, answer or error];
// [bridge, 0x00, 0x00, connected] tells a headset coming on (1) or going off (0), and [FF, bridge, 1 << 4 | software id, code]
// refuses a message. With no headset on, a dongle may refuse a message or acknowledge it and never answer: the bridge's own
// function 0 then answers [.., .., count high, count low, ..], a count of 0 meaning none is connected. The models, their
// interfaces and whether a dongle bridges: G522 LIGHTSPEED 046D:0B18 (interface 3), G PRO X 3 LIGHTSPEED 0B45 (3) and ASTRO
// A20 X 0B35 (5) through the bridge, the A20 X on its cable 0B2E (3) direct. All facts from HeadsetControl's
// logitech_centurion_protocol.hpp and its device files, measured on Windows with its software id 1 (GPL; facts only), and
// Solaar's centurion.py (GPL; facts only: the battery states); the code is BrimDeck's own. Only reads are sent: feature
// lookups, the battery and the bridge's status.
[BrandFamilies]
public static class LogitechCenturion
{
    public const int Vendor = 0x046D, Product = 0x0AF7;

    public static byte[] Request() => BrandFamilies.Frame(64, 0x51, 0x08, 0x00, 0x03, 0x1A, 0x00, 0x03, 0x00, 0x04, 0x0A);
    public static BatteryRead? Battery(byte[] r)
    {
        if (r.Length >= 7 && r[0] == 0x51 && r[1] == 0x05 && r[6] == 0x00) return new(null, Asleep: true);
        return r.Length >= 13 && r[0] == 0x51 && r[1] == 0x0B && r[8] == 0x04 && r[10] <= 100 ? new(r[10], r[12] == 0x02) : null;
    }

    // ----- The 0x50 frames -----

    public sealed record Model(int Product, int Interface, bool Bridged, string Name);
    public static readonly IReadOnlyList<Model> Models =
    [
        new(0x0B18, 3, true, "G522 LIGHTSPEED"), new(0x0B45, 3, true, "PRO X 3 LIGHTSPEED"),
        new(0x0B35, 5, true, "ASTRO A20 X"), new(0x0B2E, 3, false, "ASTRO A20 X"),
    ];
    public static Model? Find(int product) => Models.FirstOrDefault(model => model.Product == product);

    public const byte SoftwareId = 0x01;
    public const int Bridge = 0x0003, BatterySoc = 0x0104;
    private const int FrameLength = 64;

    // A message framed: 50 23, the length of flags and payload, flags 0, the payload, zeros to the report's length.
    public static byte[] Frame(byte[] payload, int length = FrameLength)
    {
        if (payload.Length > FrameLength - 4) throw new ArgumentOutOfRangeException(nameof(payload));
        var frame = new byte[Math.Max(FrameLength, length)];
        frame[0] = 0x50; frame[1] = 0x23; frame[2] = (byte)(payload.Length + 1);
        payload.CopyTo(frame, 4);
        return frame;
    }

    // A frame's payload; null for any other report or a message in more than one frame.
    public static byte[]? Payload(byte[]? report)
    {
        if (report is not { Length: >= 5 } || report[0] != 0x50 || report[1] != 0x23 || report[3] != 0x00) return null;
        int length = report[2];
        return length >= 2 && 3 + length <= report.Length ? report[4..(3 + length)] : null;
    }

    // The battery feature's answer.
    public static BatteryRead? Soc(byte[] data) => data.Length >= 1 && data[0] <= 100 ? new(data[0], data.Length >= 3 && data[2] is 1 or 2 or 3) : null;

    private static byte Function(int function) => (byte)(function << 4 | SoftwareId);

    // What came of one request: its answer's data, an error, the dongle saying the headset went off or refusing the message,
    // or nothing in time (Acked: the dongle took the message first).
    private enum Outcome { Data, Error, Off, Refused, Silent }
    private readonly record struct Result(Outcome Outcome, byte[] Data, bool Acked = false);

    // A request to a feature of the collection's own device, answered by the same index and function with at least `need`
    // bytes of data (a shorter answer is waited past) or an error for both. Asking a bridge its status (bridge: its index), its
    // notice that the headset went off answers too. Nothing is sent once the time is up.
    private static Result Direct(IHidExchange link, byte index, int function, byte[] parameters, long deadline, int length, int need = 0, byte? bridge = null)
    {
        if (Left(deadline) <= 0) return new(Outcome.Silent, []);
        byte fn = Function(function);
        link.Write(Frame([index, fn, .. parameters], length));
        while (Left(deadline) is > 0 and var left && link.Read(left) is { } report)
        {
            if (Payload(report) is not { Length: >= 2 } p) continue;
            if (p[0] == index && p[1] == fn) { if (p.Length - 2 >= need) return new(Outcome.Data, p[2..]); continue; }
            if (p.Length >= 4 && p[0] == 0xFF && p[1] == index && p[2] == fn) return new(Outcome.Error, []);
            if (bridge is { } b && p.Length >= 4 && p[0] == b && p[1] == 0x00 && p[3] == 0x00) return new(Outcome.Off, []);
        }
        return new(Outcome.Silent, []);
    }

    // A request to a feature of the headset behind the dongle's bridge (target 0), answered as Direct is.
    private static Result Bridged(IHidExchange link, byte bridge, byte index, int function, byte[] parameters, long deadline, int length, int need = 0)
    {
        if (Left(deadline) <= 0) return new(Outcome.Silent, []);
        byte fn = Function(function), send = Function(1);
        byte[] message = [0x00, index, fn, .. parameters];
        link.Write(Frame([bridge, send, (byte)(message.Length >> 8 & 0x0F), (byte)message.Length, .. message], length));
        bool acked = false;
        while (Left(deadline) is > 0 and var left && link.Read(left) is { } report)
        {
            if (Payload(report) is not { Length: >= 2 } p) continue;
            if (p.Length >= 4 && p[0] == 0xFF && p[1] == bridge && p[2] == send) return new(Outcome.Refused, []);
            if (p[0] != bridge) continue;
            if (p[1] == 0x00 && p.Length >= 4) { if (p[3] == 0x00) return new(Outcome.Off, []); continue; }
            if (p[1] == send) { acked = true; continue; }
            if (p[1] != 0x10 || p.Length < 7) continue;
            // The headset's answer: byte 2's high nibble names the target it comes from (only ours, 0), its low nibble and byte
            // 3 its length; then its message.
            int size = (p[2] & 0x0F) << 8 | p[3];
            if (p[2] >> 4 != 0 || size < 3 || 4 + size > p.Length || p[4] != 0x00) continue;
            var answer = p[5..(4 + size)];
            if (answer[0] == index && answer[1] == fn) { if (answer.Length - 2 >= need) return new(Outcome.Data, answer[2..], acked); continue; }
            if (answer.Length >= 4 && answer[0] == 0xFF && answer[1] == index && answer[2] == fn) return new(Outcome.Error, [], acked);
        }
        return new(Outcome.Silent, [], acked);
    }

    private static int Left(long deadline) => (int)Math.Max(0, deadline - Environment.TickCount64);

    // A feature's index from Root's whole answer [index, type, version] (asked with need 3); null when absent.
    private static byte? Index(Result result) => result is { Outcome: Outcome.Data, Data: { Length: >= 3 } data } && data[0] is not (0 or 0xFF) ? data[0] : null;
    private static byte[] Id(int feature) => [(byte)(feature >> 8), (byte)feature];

    // The whole read, within one time limit: the battery's level, the headset asleep when the dongle says it is off, or null.
    public static BatteryRead? Read(IHidExchange link, bool bridged, int length = FrameLength, int timeoutMs = 1500)
    {
        long deadline = Environment.TickCount64 + timeoutMs;
        if (!bridged)
        {
            if (Index(Direct(link, 0x00, 0, Id(BatterySoc), deadline, length, need: 3)) is not { } own) return null;
            return Direct(link, own, 0, [], deadline, length, need: 1) is { Outcome: Outcome.Data } soc ? Soc(soc.Data) : null;
        }
        if (Index(Direct(link, 0x00, 0, Id(Bridge), deadline, length, need: 3)) is not { } bridge) return null;
        // A message through the bridge waits at most 600 ms and leaves 300 ms of the limit for asking the bridge's status.
        long Step() => Math.Min(deadline - 300, Environment.TickCount64 + 600);
        var lookup = Bridged(link, bridge, 0x00, 0, Id(BatterySoc), Step(), length, need: 3);
        if (Settled(link, bridge, lookup, deadline, length) is { } off) return off;
        if (Index(lookup) is not { } battery) return null;
        var read = Bridged(link, bridge, battery, 0, [], Step(), length, need: 1);
        if (Settled(link, bridge, read, deadline, length) is { } gone) return gone;
        return read.Outcome == Outcome.Data ? Soc(read.Data) : null;
    }

    // A headset the dongle says is off, or one it refused a message for or took one for and left unanswered while the bridge
    // counts no headset connected (or says it went off meanwhile): asleep. Anything else: null, and the read goes on or gives nothing.
    private static BatteryRead? Settled(IHidExchange link, byte bridge, Result result, long deadline, int length)
    {
        if (result.Outcome == Outcome.Off) return new(null, Asleep: true);
        if (result.Outcome is not (Outcome.Refused or Outcome.Silent) || result.Outcome == Outcome.Silent && !result.Acked) return null;
        var status = Direct(link, bridge, 0, [], deadline, length, need: 4, bridge: bridge);
        if (status.Outcome == Outcome.Off) return new(null, Asleep: true);
        return status is { Outcome: Outcome.Data, Data: var count } && count[2] == 0 && count[3] == 0 ? new(null, Asleep: true) : null;
    }

    private static bool Takes(HidShape shape)
    {
        if (shape.Vendor != Vendor || shape.UsagePage != 0xFFA0 || shape.Usage != 0x0001 || shape.InputLength < 64 || shape.OutputLength < 64) return false;
        if (shape.Product == Product) return true;
        return Find(shape.Product) is { } model && shape.Interface == model.Interface;
    }

    public static IEnumerable<BrandFamily> Families =>
    [
        new("Logitech Centurion", Takes,
            shape => Find(shape.Product) is { } model
                ? [new BrandWay("logitech.centurion50", WayTransport.Converse, [0x50], _ => null)
                    { TimeoutMs = 1500, Converse = link => Read(link, model.Bridged, shape.OutputLength) }]
                : [new BrandWay("logitech.centurion", WayTransport.Output, Request(), Battery) { TimeoutMs = 800 }])
        {
            Kind = _ => DeviceKind.Headphones, Prefix = "centurion",
            DisplayName = shape => shape.Name.Length > 0 ? null : Find(shape.Product)?.Name ?? "PRO X 2 LIGHTSPEED",
        },
    ];
}
