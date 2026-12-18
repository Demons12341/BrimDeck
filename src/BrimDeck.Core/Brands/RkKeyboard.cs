namespace BrimDeck.Core;

// RK (Royal Kludge) keyboards. From RK's own Windows driver, RK Keyboard Software V4.6 (en.rkgaming.com, 2026-12-08), read and
// not run: DeviceDriver.exe and the Dev\<product>\KB.ini file it keeps for each of its 270 models.
// - 2.4 GHz: the driver asks its receivers on 258A (0x0030, 0x0148, 0x01BB, 0x0233, and any a model's KB.ini names) and the
//   receiver on Apple's borrowed 05AC:024F, each on the vendor collection with usage page 0xFF02 usage 2, 20-byte input and
//   output reports and report 0x13. (It asks 3554:FA09 and 258A:0150 too: Dongles' AULA reader and Bytech916's receiver
//   reader read those, for every keyboard, and name RK's by Identities.) 0x258A is Sinowealth's and the receivers serve
//   other makers' keyboards too, so the keyboard is asked who it is first and read only for an identity one of RK's models
//   lists (KB.ini's Psd, for a model with Fw not 0 and not Wired=1), as the driver does: Identities.
//   A request is 13 <command> 01, zeros, and at 19 the low byte of the sum of bytes 0 to 18. An answer is
//   13 <command> <packages> <index> <length> <data>, byte 19 the same sum (the driver takes the length's low nibble; the
//   request read back has length 0). The identity (command 05) is 6 bytes; the battery (command 4A, CDev3632::GetPower) 2,
//   the percent first, then flags whose high nibble is charging as on the same frames from AULA's and 1khub's receivers (not
//   measured on an RK keyboard). A zero percent is not taken.
// - On the cable a model with Fw 1 or 2 is asked on its 520-byte feature report (usage page 0xFF00 usage 1, or 0xFF02 usage 1
//   or 2) with Bytech 916's command 87, as the driver's CDevG5KB::GetPower does (Bytech916.Request and Battery), where the
//   collection declares that one feature report (as Bytech916's 1khub read). Only the models that also have an identity
//   (that is, run on a battery) are listed: Cables.
// - G-COME keyboards (the K99, R87Pro V2, R98Pro GT, R99, T87 and T98, on 0x19F5, from RK's web driver drive.rkgaming.com):
//   the same frames as NuPhy's G-COME keyboards (55 05 reads the function table, AA answers, FA FB 06 is pushed when the
//   keyboard is gone), on the 65-byte collection on usage page 1 usage 0. RK's driver marks every one of them single-profile
//   and reads only the first function table (0x00 to 0x3F), so the level is asked at 0x20 alone, where G-COME keeps it
//   (NuPhy.Request and Battery; RK's driver itself reads no level there, and no byte from 0x20 to 0x22 is one it uses).
//   NuPhy's reader leaves these products (NuPhy.IsExcluded): it would ask the second table first.
// The R98Pro V2's identity and battery frames were first taken from mousedock's RkKeyboardProtocol.cs (MIT).
[BrandFamilies]
public static class RkKeyboard
{
    public const int Vendor = 0x258A, BorrowedVendor = 0x05AC, BorrowedReceiver = 0x024F;
    public static readonly int[] Receivers = [0x0030, 0x0148, 0x01BB, 0x0233];
    // The M20, the one model of Fw 3, answers the receiver's frames on its cable as well.
    public const int M20Cable = 0x0208;
    public const byte Identity = 0x05, Battery = 0x4A;

    // Every identity RK's models list: 6 bytes, <family> 00 00 00 <number high> <number low>.
    public static readonly (byte Family, ushort Number, string Name)[] Identities =
    [
        (0x03, 0x0001, "RK H81RGB"), (0x03, 0x0005, "RK M75"), (0x03, 0x0011, "RK R87RGB"),
        (0x03, 0x003E, "RK H81RGB N"), (0x03, 0x0053, "RK R98 RGB"), (0x03, 0x006E, "RK R65RGB"),
        (0x03, 0x0071, "RK G98"), (0x03, 0x007F, "RK R75RGB"), (0x03, 0x00A7, "RK M75RGB"),
        (0x03, 0x00B1, "RK S75RGB"), (0x03, 0x00B9, "RK H81RGB N"), (0x03, 0x012F, "RK R65RGB"),
        (0x03, 0x0133, "RK R75"), (0x03, 0x0156, "RK R87Pro"), (0x03, 0x0180, "RK R87Pro"),
        (0x03, 0x0199, "RK F75"), (0x03, 0x01CC, "RK F75"), (0x03, 0x01FC, "RK L75"),
        (0x03, 0x0226, "RK R65"), (0x03, 0x0301, "RK R75"), (0x03, 0x0305, "RK M65"),
        (0x03, 0x0306, "RK M70"), (0x03, 0x030F, "RK R98Pro"), (0x03, 0x0311, "RK L75"),
        (0x03, 0x0316, "RK M65"), (0x03, 0x031C, "RK M70"), (0x03, 0x0341, "RK F99"),
        (0x03, 0x0345, "RK 756"), (0x03, 0x0352, "RK M70"), (0x03, 0x0353, "RK M70"),
        (0x03, 0x0354, "RK M65"), (0x03, 0x0355, "RK M65"), (0x03, 0x0357, "RK Mono61"),
        (0x03, 0x037B, "RK R87S"), (0x03, 0x0390, "RK M70"), (0x03, 0x0395, "RK L75"),
        (0x03, 0x0396, "RK L75"), (0x03, 0x0397, "RK M65"), (0x03, 0x03A9, "RK X104"),
        (0x03, 0x03AA, "RK G87"), (0x03, 0x03AE, "RK K99"), (0x03, 0x03CD, "RK L75"),
        (0x03, 0x0405, "RK68"), (0x03, 0x0524, "RK R75Pro V2"), (0x03, 0x0528, "RK61"),
        (0x03, 0x054E, "RK R104Pro"), (0x03, 0x0554, "RK R104Pro"), (0x03, 0x0556, "RK R104Pro"),
        (0x03, 0x055A, "RK CB68"), (0x03, 0x055B, "RK CB75"), (0x03, 0x055D, "RK R104Pro"),
        (0x03, 0x0560, "RK R104Pro"), (0x03, 0x0572, "RK L75"), (0x03, 0x0576, "RK L75"),
        (0x03, 0x0578, "RK84"), (0x03, 0x0579, "RK F99"), (0x03, 0x057A, "RK F99"),
        (0x03, 0x0587, "RK Mono75"), (0x06, 0x0003, "RK S98RGB"), (0x06, 0x0004, "RK M75"),
        (0x06, 0x000C, "RK N80"), (0x06, 0x000F, "RK S85"), (0x06, 0x001E, "RK M75N"),
        (0x06, 0x0023, "RK S98RGB"), (0x06, 0x0029, "RK N99"), (0x06, 0x002A, "RK M87"),
        (0x06, 0x002C, "RK S98RGB"), (0x06, 0x0039, "RK M87"), (0x06, 0x0049, "RK M87"),
        (0x06, 0x004C, "RK S85"), (0x06, 0x004E, "RK L98"), (0x06, 0x0054, "RK M20"),
        (0x06, 0x0056, "RK A70"), (0x06, 0x0060, "RK M100"), (0x06, 0x006B, "RK S98"),
        (0x06, 0x006C, "RK N80"), (0x06, 0x006D, "RK S98"), (0x06, 0x006E, "RK S98"),
        (0x06, 0x0072, "RK S98"), (0x06, 0x0073, "RK S98"), (0x06, 0x0074, "RK S98"),
        (0x06, 0x0076, "RK M100"), (0x06, 0x0077, "RK S98"), (0x06, 0x0078, "RK S98"),
        (0x06, 0x0079, "RK S98"), (0x06, 0x0089, "RK S104"), (0x06, 0x008A, "RK N99"),
        (0x06, 0x008B, "RK N99"), (0x06, 0x008E, "RK S85"), (0x06, 0x008F, "RK S85"),
        (0x06, 0x0090, "RK S85"), (0x06, 0x0091, "RK M100"), (0x06, 0x0093, "RK M100"),
        (0x06, 0x0096, "RK M87"), (0x06, 0x0097, "RK M87"), (0x06, 0x0098, "RK M87"),
        (0x06, 0x0099, "RK M87"), (0x06, 0x009A, "RK M87"), (0x06, 0x00B1, "RK L75Pro"),
        (0x06, 0x00C6, "RK M100"), (0x06, 0x00CD, "RK N99"), (0x06, 0x00D1, "RK M75"),
        (0x06, 0x00D2, "RK M75"), (0x06, 0x00D6, "RK S104"), (0x06, 0x00E1, "RK S104"),
        (0x06, 0x00E2, "RK S104"), (0x06, 0x00F0, "RK M75"), (0x06, 0x00F1, "RK M75"),
        (0x06, 0x0109, "RK S104"), (0x06, 0x0112, "RK M75"), (0x0A, 0x0004, "RK R87Pro"),
        (0x0A, 0x0006, "RK F75"), (0x0A, 0x0015, "RK T75"), (0x0A, 0x0020, "RK R98Pro"),
        (0x0A, 0x0021, "RK X87"), (0x0A, 0x0022, "RK R98Pro"), (0x0A, 0x0025, "RK A72"),
        (0x0A, 0x003B, "RK R108Pro"), (0x0A, 0x003D, "RK X87"), (0x0A, 0x003F, "RK R98Pro"),
        (0x0A, 0x0043, "RK R98Pro"), (0x0A, 0x0045, "RK K71R Pro"), (0x0A, 0x0046, "RK R98Pro V2"),
    ];

    // The models with a battery that are read on the cable, by product id on 0x258A.
    public static readonly (int Product, string Name)[] Cables =
    [
        (0x0102, "RK H81RGB"), (0x0120, "RK R87RGB"), (0x013E, "RK H81RGB N"), (0x0143, "RK R98 RGB"),
        (0x0147, "RK M75"), (0x014A, "RK R65RGB"), (0x014C, "RK G98"), (0x0151, "RK R75RGB"),
        (0x0163, "RK M75RGB"), (0x0169, "RK S75RGB"), (0x0171, "RK H81RGB N"), (0x0174, "RK S98RGB"),
        (0x0175, "RK M75"), (0x017E, "RK R75"), (0x0187, "RK N80"), (0x0193, "RK S85"),
        (0x019F, "RK R87Pro"), (0x01A2, "RK M87"), (0x01AC, "RK M75N"), (0x01AD, "RK R65RGB"),
        (0x01AF, "RK S98RGB"), (0x01B8, "RK N99"), (0x01BE, "RK R87Pro"), (0x01BF, "RK S98RGB"),
        (0x01C6, "RK F75"), (0x01CB, "RK R87Pro"), (0x01D0, "RK F75"), (0x01D2, "RK F75"),
        (0x01D6, "RK M87"), (0x01DE, "RK F75"), (0x01E5, "RK L75"), (0x01F4, "RK T75"),
        (0x01F5, "RK M87"), (0x01F7, "RK R65"), (0x01FA, "RK S85"), (0x01FB, "RK L98"),
        (0x01FC, "RK R75"), (0x01FD, "RK M65"), (0x01FE, "RK M70"), (0x0200, "RK R98Pro"),
        (0x0201, "RK L75"), (0x0202, "RK M65"), (0x0203, "RK M70"), (0x0207, "RK X87"),
        (0x020C, "RK R98Pro"), (0x020F, "RK A70"), (0x0210, "RK R98Pro"), (0x0211, "RK M100"),
        (0x0215, "RK R98Pro"), (0x0216, "RK A72"), (0x0218, "RK F99"), (0x021E, "RK S98"),
        (0x021F, "RK 756"), (0x0221, "RK N80"), (0x0222, "RK R98Pro"), (0x0223, "RK S98"),
        (0x0224, "RK S98"), (0x0225, "RK R98Pro"), (0x0227, "RK M70"), (0x0228, "RK M70"),
        (0x022B, "RK S98"), (0x022C, "RK M65"), (0x022D, "RK M65"), (0x022E, "RK Mono61"),
        (0x022F, "RK S98"), (0x0230, "RK S98"), (0x023B, "RK M100"), (0x023F, "RK S98"),
        (0x0240, "RK S98"), (0x0241, "RK S98"), (0x0242, "RK R87S"), (0x0245, "RK M70"),
        (0x0249, "RK L75"), (0x024A, "RK L75"), (0x024B, "RK M65"), (0x0256, "RK X104"),
        (0x0257, "RK G87"), (0x0258, "RK K99"), (0x025A, "RK S104"), (0x025E, "RK N99"),
        (0x025F, "RK N99"), (0x0263, "RK S85"), (0x0264, "RK S85"), (0x0265, "RK S85"),
        (0x0266, "RK M100"), (0x026B, "RK M100"), (0x026E, "RK L75"), (0x0272, "RK M87"),
        (0x0273, "RK M87"), (0x0274, "RK M87"), (0x0275, "RK M87"), (0x0276, "RK M87"),
        (0x0298, "RK R108Pro"), (0x029A, "RK X87"), (0x02A0, "RK R98Pro"), (0x02A2, "RK L75Pro"),
        (0x02AC, "RK68"), (0x02B0, "RK R98Pro"), (0x02B1, "RK M100"), (0x02B4, "RK K71R Pro"),
        (0x02B8, "RK R98Pro V2"), (0x02BA, "RK N99"), (0x02C0, "RK M75"), (0x02C2, "RK R75Pro V2"),
        (0x02C3, "RK M75"), (0x02D1, "RK S104"), (0x02D4, "RK61"), (0x02DA, "RK S104"),
        (0x02DB, "RK S104"), (0x02E5, "RK M75"), (0x02E6, "RK M75"), (0x02EB, "RK R104Pro"),
        (0x02EC, "RK R104Pro"), (0x02ED, "RK R104Pro"), (0x02F0, "RK CB68"), (0x02F1, "RK CB75"),
        (0x02F2, "RK R104Pro"), (0x02F4, "RK R104Pro"), (0x02F6, "RK S104"), (0x02FE, "RK L75"),
        (0x0300, "RK L75"), (0x0302, "RK84"), (0x0303, "RK F99"), (0x0304, "RK F99"),
        (0x030D, "RK Mono75"), (0x111E, "RK M75"),
    ];

    // The G-COME products on 0x19F5: the receivers, then the cables (their upgraders, on page 0xFF00, are not read).
    public static readonly (int Product, string? Name)[] Gcome =
    [
        (0x8F0B, null), (0x8F1F, "RK R99"), (0x8F21, "RK R99"), (0x8F22, "RK K99"),
        (0xA01C, "RK K99"), (0xA021, "RK R87Pro V2"), (0xA023, "RK T98"), (0xA024, "RK T87"), (0xA02C, "RK R99"),
        (0xA042, "RK R98Pro GT"), (0xA043, "RK R99"), (0xA045, "RK R99"), (0xA049, "RK K99"),
    ];
    public const int GcomeVendor = 0x19F5;
    public static bool IsGcome(int product) => Gcome.Any(g => g.Product == product);

    public static byte[] Request(byte command)
    {
        var frame = BrandFamilies.Frame(20, 0x13, command, 0x01);
        frame[19] = (byte)(0x13 + command + 1);
        return frame;
    }

    private static bool Valid(byte[] r, byte command, int length)
    {
        if (r.Length != 20 || r[0] != 0x13 || r[1] != command || r[2] != 0x01 || r[3] != 0x00 || (r[4] & 0x0F) < length) return false;
        int sum = 0;
        for (int i = 0; i < 19; i++) sum += r[i];
        return (byte)sum == r[19];
    }

    // The model an answer to 13 05 names; null for another answer, or an identity no RK model lists.
    public static string? Model(byte[] r)
    {
        if (!Valid(r, Identity, 6) || r[6] != 0 || r[7] != 0 || r[8] != 0) return null;
        int number = r[9] << 8 | r[10];
        foreach (var (family, n, name) in Identities)
            if (r[5] == family && number == n) return name;
        return null;
    }
    // An answer to 13 05 at all (the request read back is not): what Bytech916's receiver names its keyboards by.
    public static bool IsIdentityAnswer(byte[] r) => Valid(r, Identity, 6);
    // The gate: true for an RK model's identity, null for anything else (another maker's keyboard is never read).
    public static bool? IsRk(byte[] r) => Model(r) is not null ? true : null;
    public static BatteryRead? Level(byte[] r) => Valid(r, Battery, 2) && r[5] is > 0 and <= 100 ? new(r[5], (r[6] & 0xF0) != 0) : null;
    public static string? CableName(int product) => Cables.FirstOrDefault(c => c.Product == product).Name;

    private static bool Frames(HidShape s) => s.UsagePage == 0xFF02 && s.Usage == 0x0002 && s.InputLength == 20 && s.OutputLength == 20
        && s.OutputIds.Contains(0x13);
    private static bool TakesReceiver(HidShape s) => Frames(s) && (s.Vendor == Vendor && (Receivers.Contains(s.Product) || s.Product == M20Cable)
        || s.Vendor == BorrowedVendor && s.Product == BorrowedReceiver);
    private static bool TakesCable(HidShape s) => s.Vendor == Vendor && CableName(s.Product) is not null
        && (s.UsagePage == 0xFF00 && s.Usage == 0x0001 || s.UsagePage == 0xFF02 && s.Usage is 0x0001 or 0x0002)
        && s.FeatureLength == Bytech916.FeatureLength && s.FeatureIds.Count == 1;

    private static bool TakesGcome(HidShape s) => s.Vendor == GcomeVendor && IsGcome(s.Product) && s.UsagePage == 0x0001 && s.Usage == 0x0000
        && s.InputLength == 65 && s.OutputLength == 65;

    public static IEnumerable<BrandFamily> Families =>
    [
        new("RK", TakesReceiver,
            _ => [new BrandWay("rk.13", WayTransport.Output, Request(Battery), Level)
            {
                Gate = Request(Identity), Gated = IsRk, Identify = Request(Identity), Identity = Model, TimeoutMs = 1000,
            }])
        { Kind = _ => DeviceKind.Keyboard, Prefix = "rk" },
        new("RK cable", TakesCable, s =>
        {
            byte id = s.FeatureIds.First();
            return [new BrandWay("rk.cable", WayTransport.Feature, Bytech916.Request(id), r => Bytech916.Battery(id, r))
            {
                GapMs = 25, FeatureLength = Bytech916.FeatureLength, TimeoutMs = 600,
            }];
        })
        { Kind = _ => DeviceKind.Keyboard, Prefix = "rk", DisplayName = s => CableName(s.Product) },
        new("RK G-COME", TakesGcome,
            _ => [new BrandWay("rk.gcome", WayTransport.Output, NuPhy.Request(NuPhy.Profile0BatteryOffset), r => NuPhy.Battery(r, NuPhy.Profile0BatteryOffset))
            {
                TimeoutMs = NuPhy.StepTimeoutMs, Attempts = 1, StripZero = true,
            }])
        { Kind = _ => DeviceKind.Keyboard, Prefix = "rk", DisplayName = s => Gcome.FirstOrDefault(g => g.Product == s.Product).Name },
    ];
}
