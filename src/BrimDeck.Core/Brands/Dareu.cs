namespace BrimDeck.Core;

// DAREU's own firmware (Togran, the "Tg" and "Hs" devices of DAREU's web driver dr.dareu.com, v1.3.26: js/device/tgdevice.js,
// js/device.js and each model's products/<pid>/<pid>.json): its keyboards, its mice and their 2.4 GHz receivers, on the
// consumer-control collection (usage page 0x0C, usage 1) whose only report is a 65-byte feature report, report 0 where the
// collection numbers none ("Tg" firmware) and 0x0A on the "Hs" firmware. A command is set as that feature report and got
// back: <target> <length> <class> <command> .., the target 0 for the device on the cable and slot << 4 for a device behind a
// receiver; the answer echoes the class and command, the low nibble of its first byte 1 while the receiver is still asking the
// device and 2 once answered, its high nibble the target. Two reads only, as the driver sends them:
// - the battery, class 7 (power) command 0x80 (GET | battery status): from byte 6 after the target, the state (1 or 2 charging,
//   as the driver's battery page shows it), the level and its maximum (0 taken as 100);
// - on a receiver, its links, class 0 command 0xA0 (GET | wireless connect status): from byte 6 the number of slots, then three
//   bytes each, 1 when the slot's device is linked and its product id (big endian), which names the model behind it.
// Measured by others (not by us): myfinder-device-battery (A98 behind 260D:0037, report 0: 85 % then 84 %; the A980 Pro behind
// 260D:1131, report 0x0A: 95 % then 90 %; two users' listings of the EK75's 260D:0042 show the collection with no report id at
// all, so report 0 is sent there too, BrandWay.UnlistedFeature, not confirmed) and TaskbarVitals (the EK75 Pro's cable 260D:0046 and the A980 Pro's 260D:1148, report 0x0A). The other ids are the driver's
// models that declare a battery, on the same firmware; the receiver 260D:0112 carries the A75 PRO, which the driver asks with
// length 4 there.
[BrandFamilies]
public static class Dareu
{
    public const int Vendor = 0x260D;
    public const byte Unnumbered = 0x00, Numbered = 0x0A;
    private const int Length = 65;

    // The models with a battery, by product id: on their own cable, and as a receiver names the device in a slot.
    public static readonly IReadOnlyDictionary<int, (string Name, DeviceKind Kind)> Models = new Dictionary<int, (string, DeviceKind)>
    {
        [0x0030] = ("Z82", DeviceKind.Keyboard), [0x0043] = ("A104", DeviceKind.Keyboard), [0x0045] = ("EK75", DeviceKind.Keyboard),
        [0x0046] = ("EK75 Pro", DeviceKind.Keyboard), [0x0051] = ("A98", DeviceKind.Keyboard), [0x0056] = ("A87 PRO", DeviceKind.Keyboard),
        [0x0060] = ("EK87 PRO", DeviceKind.Keyboard), [0x0070] = ("Z82 PRO", DeviceKind.Keyboard), [0x0078] = ("A75 PRO", DeviceKind.Keyboard),
        [0x0101] = ("EK75", DeviceKind.Keyboard), [0x0136] = ("A98 RT", DeviceKind.Keyboard), [0x0161] = ("COOL 98", DeviceKind.Keyboard),
        [0x0178] = ("FK98", DeviceKind.Keyboard), [0x0206] = ("A104 PRO 8K V2", DeviceKind.Keyboard), [0x0210] = ("FLEX 87", DeviceKind.Keyboard),
        [0x1082] = ("CM610 PRO", DeviceKind.Mouse), [0x1129] = ("A980 PRO MAX", DeviceKind.Mouse), [0x1130] = ("A980 PRO", DeviceKind.Mouse),
        [0x1147] = ("A950 AIR", DeviceKind.Mouse), [0x1148] = ("A980 PRO", DeviceKind.Mouse), [0x1150] = ("A980 PRO MAX", DeviceKind.Mouse),
        [0x1151] = ("A980 PRO MAX", DeviceKind.Mouse), [0x1166] = ("A980 PRO", DeviceKind.Mouse), [0x1169] = ("A950 AIR", DeviceKind.Mouse),
    };
    // The models asked on their own cable: all but the A75 PRO, whose cable runs another firmware (the driver reads it only
    // behind 260D:0112).
    private static bool Cable(int product) => product != 0x0078 && Models.ContainsKey(product);
    // The receivers and what their devices are: the keyboards' 0037, 0042 and 0211, the A75 PRO's 0112, the mice's 1131.
    public static readonly IReadOnlyDictionary<int, DeviceKind> Receivers = new Dictionary<int, DeviceKind>
    {
        [0x0037] = DeviceKind.Keyboard, [0x0042] = DeviceKind.Keyboard, [0x0112] = DeviceKind.Keyboard, [0x0211] = DeviceKind.Keyboard,
        [0x1131] = DeviceKind.Mouse,
    };
    // The receiver's device is asked in its first slot (target 0x10), the one the driver opens; a receiver with no device
    // linked there has it off or asleep.
    private const int Slot1 = 1;

    // The battery question to a target (0 on the cable, slot << 4 behind a receiver).
    public static byte[] Request(byte report, byte target, byte length = 3) => BrandFamilies.Frame(Length, report, target, length, 0x07, 0x80);
    // The receiver's links.
    public static byte[] LinkRequest(byte report) => BrandFamilies.Frame(Length, report, 0x00, 0x07, 0x00, 0xA0);

    // The feature report as got back (report id first): the answer to class and command from target, or false.
    private static bool Answer(byte[] r, byte report, byte target, byte @class, byte command)
        => r.Length >= 11 && r[0] == report && (r[1] & 0x0F) == 2 && (r[1] & 0xF0) == target && r[3] == @class && r[4] == command;

    public static BatteryRead? Battery(byte[] r, byte report, byte target)
    {
        if (!Answer(r, report, target, 0x07, 0x80)) return null;
        int level = r[8], maximum = r[9];
        if (maximum == 0)
        {
            if (level is < 1 or > 100) return null;
            maximum = 100;
        }
        if (level > maximum || maximum > 100) return null;
        return new((int)Math.Round(level * 100.0 / maximum), r[7] is 1 or 2);
    }

    // A slot's entry in the receiver's answer: (linked, product id), not linked where the receiver lists fewer slots, or null
    // when this is not that answer.
    private static (bool Linked, int Product)? Slot(byte[] r, byte report, int slot)
    {
        if (!Answer(r, report, 0x00, 0x00, 0xA0)) return null;
        int count = r[7], at = 8 + (slot - 1) * 3;
        if (slot > count) return (false, 0);
        if (at + 2 >= r.Length) return null;
        return (r[at] == 1, r[at + 1] << 8 | r[at + 2]);
    }
    public static bool? Linked(byte[] r, byte report, int slot) => Slot(r, report, slot)?.Linked;
    // The model in the slot ("DAREU A98"), "" for a product not in Models.
    public static string? SlotModel(byte[] r, byte report, int slot)
        => Slot(r, report, slot) is not { } entry ? null : Models.TryGetValue(entry.Product, out var model) ? "DAREU " + model.Name : "";

    private static bool Takes(HidShape s) => s.Vendor == Vendor && (Cable(s.Product) || Receivers.ContainsKey(s.Product))
        && s.UsagePage == 0x000C && s.Usage == 0x0001 && s.FeatureLength == Length;

    // Both reports are offered; HidShape.Declares keeps the one the collection numbers (report 0 also where it numbers none).
    private static IReadOnlyList<BrandWay> Ways(HidShape s)
    {
        var ways = new List<BrandWay>();
        foreach (byte report in new[] { Unnumbered, Numbered })
        {
            string firmware = report == Unnumbered ? "dareu.tg" : "dareu.hs";
            if (!Receivers.ContainsKey(s.Product))
            {
                ways.Add(new BrandWay(firmware, WayTransport.Feature, Request(report, 0x00), r => Battery(r, report, 0x00)) { GapMs = 60, Attempts = 4, FeatureLength = Length, UnlistedFeature = true, RetryRefused = true });
                continue;
            }
            byte length = s.Product == 0x0112 ? (byte)4 : (byte)3;
            const byte target = Slot1 << 4;
            ways.Add(new BrandWay(firmware + ".slot1", WayTransport.Feature, Request(report, target, length), r => Battery(r, report, target))
            {
                GapMs = 60, Attempts = 4, FeatureLength = Length, UnlistedFeature = true, RetryRefused = true,
                Gate = LinkRequest(report), Gated = r => Linked(r, report, Slot1),
                Identify = LinkRequest(report), Identity = r => SlotModel(r, report, Slot1),
            });
        }
        return ways;
    }

    private static DeviceKind KindOf(HidShape s) => Receivers.TryGetValue(s.Product, out var kind) ? kind : Models.TryGetValue(s.Product, out var model) ? model.Kind : DeviceKind.Other;

    public static IEnumerable<BrandFamily> Families =>
    [
        new("DAREU", Takes, Ways)
        {
            Kind = s => KindOf(s), Prefix = "dareu",
            DisplayName = s => Models.TryGetValue(s.Product, out var model) && Cable(s.Product) ? "DAREU " + model.Name : "DAREU " + Devices.KindName(KindOf(s)),
        },
    ];
}
