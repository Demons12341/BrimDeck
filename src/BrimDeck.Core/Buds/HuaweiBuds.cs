using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace BrimDeck.Core;

// Protocol facts only, no code taken:
// - CenSher/EZBuds PROTOCOL.md (GPL-3.0), FreeClip 2 capture: standard SPP, 5A framing and CRC-16/XMODEM,
//   0108 reads empty tags 1, 2 and 3, 0127 reports changes. Tag 1 is overall, 2 and 3 give levels and charging
//   in left/right/case order. Nshpiter/HuaweiPods (GPL-3.0) also reads separate flags but accepts any nonzero
//   value. Use only the documented 01. OpenFreebuds reports a single combined charging state instead.
// - melianmiko/OpenFreebuds (GPL-3.0): Studio uses the overall reading, Earbuds 2 and S2 use Huawei SPP.
//   Its issue #142 reports that FreeBuds 5i disconnects without a capability exchange, so leave that model out.
//   EncoDeck applies the 5i's zero-as-missing rule to all Huawei parts. Keep EZBuds' 0-100 range for the
//   models here, as that observation was specific to the excluded 5i.
// - TIANLI0/EncoDeck (GPL-3.0), HuaweiModels, HonorDeviceProfile and HonorDeviceController: model names, neckbands,
//   Honor SPP, battery tags and commands. Nezerkill/honor-earbuds (MIT per README) tested the empty 0108 on
//   HONOR CHOICE Earbuds X5 and lists X5 Pro. The regular HONOR Earbuds X5 takes the three tags.
public static class HuaweiBuds
{
    private static readonly Guid Spp = new("00001101-0000-1000-8000-00805F9B34FB");
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(3);

    public static IReadOnlyList<BudsProtocol> Protocols { get; } =
    [
        new("huawei", Earbuds, [Spp], Wait, () => new Session()),
        new("huawei-headset", Headset, [Spp], Wait, () => new Session(single: true)),
        new("honor-choice-x5", Choice, [Spp], Wait, () => new Session(choice: true))
    ];

    // SPP is shared by unrelated devices. Match a whole model, allowing a Bluetooth suffix such as (A1B2).
    private static readonly Func<string, bool> Family = BudsLinks.Named("FreeBuds", "FreeClip", "FreeLace", "FreeArc", "HONOR", "荣耀");

    private static string Model(string name)
    {
        if (!Family(name)) return "";
        name = name.Trim();
        if (name.Length >= 6 && name[^6] == '(' && name[^1] == ')'
            && name.AsSpan(^5..^1).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0) name = name[..^6];
        string text = new string(name.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        if (text.StartsWith("HUAWEIFREE", StringComparison.Ordinal)) return text[6..];
        if (text.StartsWith("华为FREE", StringComparison.Ordinal)) return text[2..];
        if (text.StartsWith("荣耀亲选CHOICE", StringComparison.Ordinal)) return "HONOR" + text[4..];
        if (text.StartsWith("荣耀亲选", StringComparison.Ordinal)) return "HONORCHOICE" + text[4..];
        if (text.StartsWith("荣耀", StringComparison.Ordinal)) return "HONOR" + text[2..];
        return text;
    }

    private static bool Earbuds(string name)
    {
        string model = Model(name);
        if (model.StartsWith("FREEBUDS", StringComparison.Ordinal))
            return model[8..] is "3" or "3I" or "4E" or "4I" or "5" or "6" or "6I" or "7" or "7I"
                or "PRO" or "PRO2" or "PRO3" or "PRO4" or "PRO5" or "SE" or "SE2" or "SE4" or "SE4ANC";
        if (model.StartsWith("HONOREARBUDS", StringComparison.Ordinal))
            return model[12..] is "2" or "2SE" or "2LITE" or "SE" or "S2" or "3PRO" or "3I" or "3IPREMIUM"
                or "3I尊享版" or "X3I" or "X3LITE" or "X3SE" or "X5";
        return model is "FREECLIP" or "FREECLIP2" or "FREECLIP2典藏版" or "FREEARC";
    }

    private static bool Headset(string name) => Model(name) is "FREEBUDSSTUDIO" or "FREELACEPRO" or "FREELACEPRO2";

    private static bool Choice(string name) => Model(name) is "HONORCHOICEEARBUDSX5" or "HONORCHOICEEARBUDSX5PRO"
        or "HONORCHOICEX5" or "HONORCHOICEX5PRO";

    private sealed class Session(bool single = false, bool choice = false) : IBudsSession
    {
        private readonly List<byte> _pending = [];
        public IReadOnlyList<byte[]> Opening { get; } =
            [Convert.FromHexString(choice ? "5A0003000108DF73" : "5A0009000108010002000300FBB9")];
        public IReadOnlyList<PartBattery> Parts { get; private set; } = [];
        public bool Single => single;
        public bool Done => Parts.Count > 0;

        public IReadOnlyList<byte[]> Feed(ReadOnlySpan<byte> data)
        {
            if (Done) return [];
            _pending.AddRange(data);
            ReadOnlySpan<byte> bytes = CollectionsMarshal.AsSpan(_pending);
            while (!Done && !bytes.IsEmpty)
            {
                int start = bytes.IndexOf((byte)0x5A);
                if (start < 0) { bytes = []; break; }
                bytes = bytes[start..];
                if (bytes.Length < 3) break;
                int length = BinaryPrimitives.ReadUInt16BigEndian(bytes[1..]);
                // The length includes control, service and command. Bound the TLVs to 4 KiB as in EncoDeck.
                if (length is < 3 or > 4099 || bytes.Length > 3 && bytes[3] > 3) { bytes = bytes[1..]; continue; }
                int size = length + 5;
                if (bytes.Length < size) break;
                var frame = bytes[..size];
                bytes = bytes[size..];
                if (frame[3] != 0 || frame[4] != 1 || frame[5] is not (0x08 or 0x27)) continue;
                if (Crc(frame[..^2]) == BinaryPrimitives.ReadUInt16BigEndian(frame[^2..])) ReadBattery(frame[6..^2]);
            }
            _pending.RemoveRange(0, _pending.Count - bytes.Length);
            return [];
        }

        private void ReadBattery(ReadOnlySpan<byte> fields)
        {
            ReadOnlySpan<byte> overall = [], levels = [], flags = [];
            while (!fields.IsEmpty)
            {
                if (fields.Length < 2 || fields[1] > fields.Length - 2) return;
                var value = fields.Slice(2, fields[1]);
                switch (fields[0])
                {
                    case 1: overall = value; break;
                    case 2: levels = value; break;
                    case 3: flags = value; break;
                    case 0x7F: return; // Command result, not a reading.
                }
                fields = fields[(2 + value.Length)..];
            }
            if (Single)
            {
                var level = overall.Length == 1 ? overall : levels;
                if (level.Length == 1 && BudsLinks.Level(level[0]) is int percent)
                    Parts = [new(BatteryPart.Left, percent, flags is [1])];
                return;
            }

            // Never assign the overall level or a single charging flag to one of the buds.
            if (levels.Length is not (2 or 3)) return;
            Parts = BudsLinks.Parts(Part(levels, flags, 0), Part(levels, flags, 1), Part(levels, flags, 2));
        }

        private static PartBattery? Part(ReadOnlySpan<byte> levels, ReadOnlySpan<byte> flags, int index)
            => index >= levels.Length ? null : new(default, BudsLinks.Level(levels[index]),
                flags.Length is 2 or 3 && index < flags.Length && flags[index] == 1);
    }

    private static ushort Crc(ReadOnlySpan<byte> data)
    {
        int value = 0;
        foreach (byte b in data)
        {
            value ^= b << 8;
            for (int bit = 0; bit < 8; bit++)
                value = (value << 1) ^ ((value & 0x8000) == 0 ? 0 : 0x1021);
        }
        return (ushort)(value & 0xFFFF);
    }
}
