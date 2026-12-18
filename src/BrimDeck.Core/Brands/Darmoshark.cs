namespace BrimDeck.Core;

// Darmoshark (达摩鲨) mice, and the Motospeed (摩豹) mice that share their maker's (摩记) 8K Realtek receiver. Darmoshark's web
// driver (darmoshark.cc, Keychron Launcher's code with Darmoshark's own mouse protocols added; its device list is the
// deviceFilters in main.47068c4b56a18ed4.js, each product's name and kind from launcher.keychron.com's v2/product/<vid<<16|pid>)
// picks the protocol by the collection a product has, so each read below goes only to its own collection on its listed
// products (each vendor id is a chip maker's, shared with other brands):
// - Telink's 0x248A, usage page 0x8C usage 1 (the web driver's "M" protocol): the receivers FF30 ("RF Dongle") and FF31
//   ("RF-2K-Link"), the M3 on its cable FF12, the N3 on FF10 and the M3S on FF18. Feature report 0x51 (20 bytes) with command
//   0x06 (CMD_BASE_GET_MOUSE_EXT_INFO), read back from the same report: 51 06 <protocol, 2 bytes> <vendor id 8A 24> <product
//   id, 2 bytes> <firmware, 2 bytes> <work mode> <percent> <power state>. The product id is the mouse's own (its cable's), so
//   it names the mouse behind a receiver. The receiver answers into the feature buffer from 10 to 120 ms later and until then
//   the buffer holds the previous answer, so the bond read (0x03, CMD_BASE_GET_BOND_INFO, which the receiver answers itself
//   at once, and which the web driver asks a receiver first) is set first: a buffer still holding it is no answer, and a
//   stale identity cannot be read as a fresh one. The bond answer 51 03 01 <the bonded mouse's vendor and product id> <link>
//   says whether the mouse is linked: through the receiver, a buffer still holding it with link 0 is the mouse asleep or off.
//   The cable does not answer the bond read. Power state: any value but 0 is charging (the web driver's getProtocolVersion
//   reads it with oct2Bin(.., 8, "tail"), whose first character is 1 for any byte but 0). From
//   Barba2k2/darmoshark-m3-configurator's PROTOCOL.md (MIT; the channel, the receiver's "no link" state and the identity
//   layout, measured on an M3) and, facts only, Asuka-Liu/M3-N87-battery-viewer (no license; FF30 interface 1, page 0x8C,
//   the percent offset and the bond read first, measured on an M3 receiver), TheWebDog/quiet-battery (its own license; the N3
//   on FF30, the bond answer's link byte, the echoed ids and the power byte 0 discharging) and the web driver (the command
//   names, FF31, FF18).
// - Nordic's 0x1915, usage page 0xFF0A usage 1, an unnumbered 64-byte output and input report pair (the web driver's "dms"
//   and "dms_v2" protocols): the receivers 0723 (1K), 0725 (4K), 0734 (8K), 0801 (8K, nRF54L) and 0805 (8K NRF), and the
//   mice on their cables (Nordic below). The power query [type 1, 0, command 0x81, sub 1, zeros, checksum] (the 64 bytes sum
//   to 0xA1), with 0x40 added to the type through a receiver (the web driver's setbuf0 for work mode 1). The answer echoes the
//   type (0x41 through a receiver, 1 on a cable: the receiver answers type 1 itself, with its own state, its vendor id at 5
//   and 6, as getReceiverState reads it) and the sub-command. "dms_v2" when bytes 6 and 7 read 15 19 (Nordic's vendor id): then 8 and 9 the
//   mouse's product id, 10 the power state (3 counted as 0), 11 the percent; else ("dms") 5 the power state, 6 the percent.
//   Power state 1 (and 3 in "dms") charging, 2 full. From the web driver (getPower of both protocols, the contract test on
//   bytes 6 and 7, the receiver probe) and ayasaki-exs/darmoshark-battery's PROTOCOL.md and darmoshark_protocol.h (GPL; facts
//   only: the query, its checksum and the receiver's 0x40).
// - Realtek's 0x0BDA, usage page 0xFFC1 usage 1 (Keychron Launcher's "8k" protocol, the version the mouse answers to B5 02
//   choosing the command): CMD_BASE_GET_MOUSE_EXT_INFO 0x06 on output report 0xB3 (versions 3 and 4, as KeychronMice asks
//   it), CMD_BASE_GET_MOUSE_INFO 0x05 on 0xB3 (version 2) or 0x05 on 0xB5 (version 1); each answer is 05 or 06 (after its
//   report id), the power at 19 (20 with the id): bit 7 charging, the percent in the low 7 bits. The 8K receiver FFE0
//   (Darmoshark's and Motospeed's) is asked CMD_BASE_GET_BOND_INFO 0x03 on 0xB5 first, as the web driver asks it before
//   anything else: 03 <linked> <vendor id, 2 bytes> <product id, 2 bytes> <linked> after the report id; not linked is the
//   mouse asleep or off (the web driver says "no device is linked or all are hibernated"), and the ids name it. On a cable the
//   percent is not trusted while charging (the web driver shows "charging" instead of it, and Motospeed's X6 answers a random
//   level there, as OpenMouse's Motospeed module has it), so a charging cable reads as charging alone. The X6's own cable
//   (FFF1) is not asked at all.
[BrandFamilies]
public static class DarmosharkMice
{
    public const int TelinkVendor = 0x248A, NordicVendor = 0x1915, RealtekVendor = 0x0BDA, LemokeyVendor = 0x362D;
    public const int Receiver = 0xFF30, Receiver2K = 0xFF31, M3Cable = 0xFF12, N3Cable = 0xFF10, M3sCable = 0xFF18;
    public const int RealtekReceiver = 0xFFE0;

    // Telink: the mice by their own product id (the cable's, which the receiver's answer carries).
    public static readonly IReadOnlyDictionary<int, string> TelinkMice = new Dictionary<int, string>
    {
        [M3Cable] = "Darmoshark M3", [N3Cable] = "Darmoshark N3", [M3sCable] = "Darmoshark M3S",
    };
    public static readonly int[] TelinkReceivers = [Receiver, Receiver2K];

    // Nordic: the receivers, and the mice by product id (names as the web driver's product list gives them).
    public static readonly int[] NordicReceivers = [0x0723, 0x0725, 0x0734, 0x0801, 0x0805];
    public static readonly IReadOnlyDictionary<int, string> NordicMice = new Dictionary<int, string>
    {
        [0x0722] = "Darmoshark M3S Pro", [0x072D] = "Darmoshark M3 Pro", [0x0733] = "Darmoshark M2", [0x0735] = "Darmoshark N5",
        [0x0736] = "Darmoshark M3XS", [0x0737] = "Darmoshark M5", [0x0738] = "Darmoshark M3 Micro", [0x073A] = "Darmoshark M3 Pro Max",
        [0x073C] = "Darmoshark M3XS Pro", [0x073D] = "Darmoshark M5 Pro", [0x073E] = "Darmoshark M3 Micro Pro", [0x073F] = "Darmoshark M2 Pro",
        [0x0740] = "Darmoshark M3S Max", [0x0744] = "Darmoshark N7", [0x0745] = "Darmoshark N7 Max", [0x0749] = "Darmoshark M5 Air",
        [0x0802] = "Darmoshark M5 Air V2", [0x0803] = "Darmoshark M9", [0x0806] = "Darmoshark M2 SE", [0x0807] = "Darmoshark M3 Ultra",
        [0x0808] = "Darmoshark M5 V2", [0x0809] = "Darmoshark M3 Micro V2", [0x080A] = "Darmoshark M6", [0x0811] = "Darmoshark M4",
        [0x0812] = "Darmoshark M6 Ultra", [0x0814] = "Darmoshark AIR28", [0x0815] = "Darmoshark M5 V2S", [0x0816] = "Darmoshark M9 Pro",
        [0x0817] = "Darmoshark M5 Air V2S", [0x0818] = "Darmoshark M3 Micro V2S", [0x0819] = "Darmoshark M2 Ultra",
    };

    // Realtek: the mice on their cables, and the names the receiver's bond answer can give (the X6 named, never asked).
    public static readonly IReadOnlyDictionary<int, string> RealtekMice = new Dictionary<int, string>
    {
        [0xFFD5] = "Darmoshark M3 8K", [0xFFD9] = "Motospeed X5", [0xFFDA] = "Darmoshark N7", [0xFFEA] = "Darmoshark M3 V2",
        [0xFFEF] = "Darmoshark M3 Small", [0xFFF0] = "Darmoshark N3 Pro",
    };
    public const int MotospeedX6Cable = 0xFFF1;

    // The M2EX on Lemokey's 0x362D (the web driver lists it without saying which collection): read by whichever of the three
    // collections it has.
    public const int M2exProduct = 0xFF10;
    public const string M2exName = "Darmoshark M2EX";

    // ----- Telink -----
    public static byte[] IdentityRequest() => BrandFamilies.Frame(21, 0x51, 0x06);
    public static byte[] BondRequest() => BrandFamilies.Frame(21, 0x51, 0x03);
    public static BatteryRead? Identity(byte[] r)
        => r.Length >= 13 && r[0] == 0x51 && r[1] == 0x06 && r[4] == 0x8A && r[5] == 0x24 && r[11] is > 0 and <= 100
            ? new(r[11], r[12] != 0) : null;
    // Through the receiver: the identity named by the mouse's product id, or the bond answer still in the buffer saying the
    // mouse is not linked.
    public static BatteryRead? ReceiverIdentity(byte[] r)
    {
        if (r.Length >= 8 && r[0] == 0x51 && r[1] == 0x03 && r[7] == 0x00) return new(null, Asleep: true);
        return Identity(r) is { } read ? read with { Model = TelinkMice.GetValueOrDefault(r[6] | r[7] << 8) } : null;
    }

    // ----- Nordic -----
    // The power query, report id 0 first (65 bytes).
    public static byte[] PowerRequest(bool receiver)
    {
        var frame = BrandFamilies.Frame(65, 0x00, (byte)(receiver ? 0x41 : 0x01), 0x00, 0x81, 0x01);
        int sum = 0;
        for (int i = 1; i < 64; i++) sum += frame[i];
        frame[64] = (byte)(0xA1 - sum);
        return frame;
    }
    // The answer without its report id (StripZero): type 0x41 through a receiver, 1 on a cable.
    public static BatteryRead? Power(byte[] r) => Power(r, receiver: true);
    public static BatteryRead? CablePower(byte[] r) => Power(r, receiver: false);
    private static BatteryRead? Power(byte[] r, bool receiver)
    {
        if (r.Length < 12 || r[0] != (receiver ? 0x41 : 0x01) || r[3] != 0x01) return null;
        bool v2 = r[6] == 0x15 && r[7] == 0x19;
        int level = v2 ? r[11] : r[6], state = v2 ? r[10] : r[5];
        if (level is <= 0 or > 100) return null;
        return new(level, state == 1 || !v2 && state == 3) { Model = v2 ? NordicMice.GetValueOrDefault(r[8] | r[9] << 8) : null };
    }

    // ----- Realtek -----
    public static byte[] ExtInfoRequest() => BrandFamilies.Frame(2, 0xB3, 0x06);
    public static byte[] InfoRequestB3() => BrandFamilies.Frame(2, 0xB3, 0x05);
    public static byte[] InfoRequest() => BrandFamilies.Frame(2, 0xB5, 0x05);
    public static byte[] RealtekBondRequest() => BrandFamilies.Frame(2, 0xB5, 0x03);
    // Either info answer, with its report id first.
    public static BatteryRead? Info(byte[] r)
    {
        if (r.Length < 21 || r[1] is not (0x05 or 0x06)) return null;
        int level = r[20] & 0x7F;
        return level is > 0 and <= 100 ? new(level, (r[20] & 0x80) != 0) : null;
    }
    // On a cable: charging alone while it charges.
    public static BatteryRead? CableInfo(byte[] r) => Info(r) is { } read && read.Charging ? new(null, Charging: true) : Info(r);
    // The receiver's bond answer: whether the mouse is linked (null: not this answer).
    public static bool? Linked(byte[] r) => r.Length >= 8 && r[1] == 0x03 ? r[2] != 0 && r[7] != 0 : null;
    // The receiver's bond answer: the mouse behind it by name, "" for one it does not name or none linked.
    public static string? Bonded(byte[] r)
    {
        if (r.Length < 8 || r[1] != 0x03) return null;
        if (r[2] == 0 || r[7] == 0 || (r[3] | r[4] << 8) != RealtekVendor) return "";
        int product = r[5] | r[6] << 8;
        return RealtekMice.GetValueOrDefault(product) ?? (product == MotospeedX6Cable ? "Motospeed X6" : "");
    }

    private static bool TelinkShape(HidShape shape) => MouseShapes.Collection(shape, 0x008C, 0x01) && shape.FeatureLength >= 21;
    private static bool NordicShape(HidShape shape) => MouseShapes.Collection(shape, 0xFF0A, 0x01) && shape.InputLength >= 13 && shape.OutputLength >= 65;
    private static bool RealtekShape(HidShape shape) => MouseShapes.Collection(shape, 0xFFC1, 0x01) && shape.InputLength >= 21;
    private static bool M2ex(HidShape shape) => shape.Vendor == LemokeyVendor && shape.Product == M2exProduct;
    private static bool Telink(HidShape shape) => (shape.Vendor == TelinkVendor && (TelinkMice.ContainsKey(shape.Product) || TelinkReceivers.Contains(shape.Product))
        || M2ex(shape)) && TelinkShape(shape);
    private static bool Nordic(HidShape shape) => (shape.Vendor == NordicVendor && (NordicMice.ContainsKey(shape.Product) || NordicReceivers.Contains(shape.Product))
        || M2ex(shape)) && NordicShape(shape);
    private static bool RealtekCable(HidShape shape) => (shape.Vendor == RealtekVendor && RealtekMice.ContainsKey(shape.Product) || M2ex(shape)) && RealtekShape(shape);

    private static IReadOnlyList<BrandWay> Ways(HidShape shape)
    {
        if (Telink(shape))
            return [new BrandWay("darmoshark.identity", WayTransport.Feature, IdentityRequest(), TelinkReceivers.Contains(shape.Product) && shape.Vendor == TelinkVendor ? ReceiverIdentity : Identity)
                { Before = [BondRequest()], GapMs = 120, FeatureLength = 21 }];
        if (Nordic(shape))
        {
            bool receiver = shape.Vendor == NordicVendor && NordicReceivers.Contains(shape.Product);
            return [new BrandWay("darmoshark.power", WayTransport.Output, PowerRequest(receiver), receiver ? Power : CablePower) { TimeoutMs = 800, StripZero = true }];
        }
        return
        [
            new BrandWay("darmoshark.ext-info", WayTransport.Output, ExtInfoRequest(), CableInfo) { TimeoutMs = 500 },
            new BrandWay("darmoshark.info-b3", WayTransport.Output, InfoRequestB3(), CableInfo) { TimeoutMs = 500 },
            new BrandWay("darmoshark.info", WayTransport.Output, InfoRequest(), CableInfo) { TimeoutMs = 500 },
        ];
    }

    // The bond question goes only where the receiver declares output report 0xB5.
    private static BrandWay ReceiverWay(HidShape shape, string name, byte[] request) => shape.OutputIds.Contains(0xB5)
        ? new(name, WayTransport.Output, request, Info) { TimeoutMs = 500, Gate = RealtekBondRequest(), Gated = Linked, Identify = RealtekBondRequest(), Identity = Bonded }
        : new(name, WayTransport.Output, request, Info) { TimeoutMs = 500 };

    public static IEnumerable<BrandFamily> Families =>
    [
        new("Darmoshark", shape => Telink(shape) || Nordic(shape) || RealtekCable(shape), Ways)
        {
            Kind = _ => DeviceKind.Mouse, Prefix = "darmoshark",
            DisplayName = shape => M2ex(shape) ? M2exName : shape.Vendor switch
            {
                TelinkVendor => TelinkMice.GetValueOrDefault(shape.Product),
                NordicVendor => NordicMice.GetValueOrDefault(shape.Product),
                RealtekVendor => RealtekMice.GetValueOrDefault(shape.Product),
                _ => null,
            },
        },
        // The 8K receiver both brands ship; its old key prefix kept (it was read as the Motospeed X6's alone).
        new("Motospeed and Darmoshark 8K receiver", shape => shape.Vendor == RealtekVendor && shape.Product == RealtekReceiver && RealtekShape(shape), shape =>
        [
            ReceiverWay(shape, "motospeed.status", ExtInfoRequest()), ReceiverWay(shape, "motospeed.info-b3", InfoRequestB3()),
            ReceiverWay(shape, "motospeed.info", InfoRequest()),
        ])
        { Kind = _ => DeviceKind.Mouse, Prefix = "motospeed" },
    ];
}
