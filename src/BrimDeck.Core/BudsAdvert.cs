namespace BrimDeck.Core;

// The makers whose earbuds carry each bud's and the case's charge in their Bluetooth LE advertisement, read as AirPods are
// (AppleAdvert): by a passive scan, nothing sent to the earbuds.
public enum BudsBrand { Xiaomi, Oppo }

// One advertisement's reading: the parts it carries a level for, and the earbuds' classic Bluetooth address when it names it
// (12 hex digits, upper case, as DeviceBattery.Address; null when it does not), which ties it to the connected device.
public sealed record BudsAdvertReading(BudsBrand Brand, IReadOnlyList<PartBattery> Parts, IReadOnlyList<string> Addresses);

// The layouts, written from the facts of these sources (no code taken):
// - Xiaomi and Redmi, the advertisement of Xiaomi's quick connect pop-up, two generations. The first, manufacturer data of company
//   0x038F: p[0] is its length less 2, p[1] is 1, p[5], p[6], p[7] the left bud, right bud and case, and the earbuds' classic
//   address twice, permuted, at p[11..16] and p[18..23] (p[12] p[11] p[13] p[16] p[15] p[14] in the usual order). The second,
//   service data of UUID 0xFD2D: p[0] is 1, p[12], p[13], p[14] the right bud, left bud and case (right first), and no address.
//   Each level byte: 0xFF unknown, else the low seven bits the percent and bit 7 charging. Sources: JKWTCN/BatteryMonitor
//   (MIT, read on Windows from Redmi Buds 5 Pro), Neisvestney/buds-sniffer (MIT, from Xiaomi's own Android service and a Redmi
//   Buds 4 capture, which also has the case byte 0 with the lid closed).
// - OPPO and OnePlus, the advertisement of ColorOS's and HeyMelody's pop-up: manufacturer data of company 0x079A (OPPO; OnePlus
//   Buds 3 send it too) or 0x072F (OnePlus). p[0..2] the product id, p[3..4] flags (little endian; bit 0 set on the pop-up
//   packet), p[6] 0x98 with p[5] 1 or 3, then the fields the flags name in order: bit 1 one byte of pairing state, bit 2 the
//   classic address (six bytes, reversed), bit 3 one byte of status, bit 4 three bytes left, right, case. Each level byte: bit 0
//   says it is known, the level is the next seven bits; no charging. Sources: spizganed/QuickBuds' protocol notes (GPL, facts
//   only), checked byte for byte against the OnePlus Buds 3 capture of Omraj09/MacMelody (MIT): left and right 0xB5, 90 %,
//   the case 0x00, not known, with both buds worn.
public static class BudsAdvert
{
    public const ushort XiaomiCompany = 0x038F, XiaomiService = 0xFD2D, OppoCompany = 0x079A, OnePlusCompany = 0x072F;

    // The brand a connected device's name tells, whose advertisement is listened for; null for none of these.
    public static BudsBrand? Brand(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var text = name.ToLowerInvariant();
        if (XiaomiNames.Any(text.Contains)) return BudsBrand.Xiaomi;
        if (OppoNames.Any(text.Contains)) return BudsBrand.Oppo;
        return null;
    }
    private static readonly string[] XiaomiNames = ["xiaomi", "redmi", "小米", "红米", "flipbuds", "openwear", "airdots", "mi true wireless", "mi air", "mi buds"];
    private static readonly string[] OppoNames = ["oppo", "enco", "oneplus", "一加", "nord buds"];

    // Xiaomi's first generation: the manufacturer data of company 0x038F, without the company id.
    public static BudsAdvertReading? XiaomiManufacturer(ReadOnlySpan<byte> p)
    {
        if (p.Length < 24 || p[0] != p.Length - 2 || p[1] != 0x01) return null;
        var parts = Parts(Xiaomi(p[5]), Xiaomi(p[6]), Xiaomi(p[7], isCase: true));
        if (parts.Count == 0) return null;
        List<string> addresses = [];
        foreach (int at in new[] { 11, 18 })
            if (Address([p[at + 1], p[at], p[at + 2], p[at + 5], p[at + 4], p[at + 3]]) is { } address && !addresses.Contains(address)) addresses.Add(address);
        return new(BudsBrand.Xiaomi, parts, addresses);
    }

    // Xiaomi's second generation: the service data of UUID 0xFD2D, without the UUID.
    public static BudsAdvertReading? XiaomiServiceData(ReadOnlySpan<byte> p)
    {
        if (p.Length < 15 || p[0] != 0x01) return null;
        var parts = Parts(Xiaomi(p[13]), Xiaomi(p[12]), Xiaomi(p[14], isCase: true));
        return parts.Count == 0 ? null : new(BudsBrand.Xiaomi, parts, []);
    }

    // OPPO's and OnePlus': the manufacturer data of company 0x079A or 0x072F, without the company id.
    public static BudsAdvertReading? OppoManufacturer(ReadOnlySpan<byte> p)
    {
        if (p.Length < 7) return null;
        int flags = p[3] | (p[4] << 8);
        if ((flags & 0x01) == 0 || p[6] != 0x98 || p[5] is not (0x01 or 0x03)) return null;
        int at = 7;
        if ((flags & 0x02) != 0) at += 1;
        string? address = null;
        if ((flags & 0x04) != 0)
        {
            if (p.Length < at + 6) return null;
            address = Address([p[at + 5], p[at + 4], p[at + 3], p[at + 2], p[at + 1], p[at]]);
            at += 6;
        }
        if ((flags & 0x08) != 0) at += 1;
        if ((flags & 0x10) == 0 || p.Length < at + 3) return null;
        var parts = Parts(Oppo(p[at]), Oppo(p[at + 1]), Oppo(p[at + 2]));
        return parts.Count == 0 ? null : new(BudsBrand.Oppo, parts, address is null ? [] : [address]);
    }

    // A Xiaomi level byte. The case reads 0 with its lid closed, which is not a level: a case at 0 % sends nothing at all.
    private static PartBattery? Xiaomi(byte value, bool isCase = false)
    {
        if (value == 0xFF || (value & 0x7F) > 100 || isCase && (value & 0x7F) == 0) return null;
        return new(default, value & 0x7F, (value & 0x80) != 0);
    }

    private static PartBattery? Oppo(byte value) => (value & 0x01) == 0 || (value >> 1) > 100 ? null : new(default, value >> 1, false);

    // Left and right when either is known (the earbuds' entry lists both, the unknown one without a level), then the case.
    private static List<PartBattery> Parts(PartBattery? left, PartBattery? right, PartBattery? @case)
    {
        List<PartBattery> parts = [];
        if (left is not null || right is not null)
        {
            parts.Add(left is { } l ? l with { Part = BatteryPart.Left } : new(BatteryPart.Left, null, false));
            parts.Add(right is { } r ? r with { Part = BatteryPart.Right } : new(BatteryPart.Right, null, false));
        }
        if (@case is { } c) parts.Add(c with { Part = BatteryPart.Case });
        return parts;
    }

    // Six bytes in the usual order (the first is the most significant) as DeviceBattery.Address; null for none (all zero or all
    // 0xFF, a placeholder).
    private static string? Address(byte[] bytes)
    {
        if (bytes.All(b => b == 0) || bytes.All(b => b == 0xFF)) return null;
        return Convert.ToHexString(bytes);
    }

    // The parts of the latest readings put together, each part the latest that has a level: Xiaomi's buds may each send their
    // own advertisement, one carrying its own level and 0xFF for the other's. A part whose latest level is older than fresh is
    // left out.
    public static IReadOnlyList<PartBattery> Merge(IEnumerable<(DateTimeOffset At, IReadOnlyList<PartBattery> Parts)> readings, DateTimeOffset now, TimeSpan fresh)
    {
        var latest = new Dictionary<BatteryPart, (DateTimeOffset At, PartBattery Part)>();
        foreach (var (at, parts) in readings)
        {
            if (now - at > fresh) continue;
            foreach (var part in parts)
                if (part.Percent is not null && (!latest.TryGetValue(part.Part, out var known) || known.At <= at)) latest[part.Part] = (at, part);
        }
        List<PartBattery> merged = [];
        bool buds = latest.ContainsKey(BatteryPart.Left) || latest.ContainsKey(BatteryPart.Right);
        foreach (var side in new[] { BatteryPart.Left, BatteryPart.Right })
            if (latest.TryGetValue(side, out var found)) merged.Add(found.Part); else if (buds) merged.Add(new(side, null, false));
        if (latest.TryGetValue(BatteryPart.Case, out var @case)) merged.Add(@case.Part);
        return merged;
    }
}
