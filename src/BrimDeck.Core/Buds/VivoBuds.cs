using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace BrimDeck.Core;

// Protocol facts only, no code taken:
// - Zhaoyi-ya/TWS-Pods-PC, vivo/PROTOCOL.md and vivo_protocol.py (GPL-3.0), TWS 3e captures: RFCOMM UUID,
//   GAIA header, extended length and XOR, version 4 battery query and report. The captures show a 0300 handshake
//   but do not establish that it leaves persistent state alone. Send only 0207, without event registration.
// - ex1side/vivo-tws (MIT, TWS 4) and hdzw1155/vivo-tws-watch-control (MIT, Air3 Pro): status, left, right,
//   case and charging bits 0/1/2. Jackson-Xxc/VivoPopup (no license found) also tests a reply without the flags.
// - TIANLI0/EncoDeck (GPL-3.0), VivoCatalog and VivoCodecTests: vivo and iQOO names, zero is a level.
public static class VivoBuds
{
    private static readonly Guid Service = new("00000837-D102-11E1-9B23-00025B00A5A5");
    public static IReadOnlyList<BudsProtocol> Protocols { get; } =
        [new("vivo", Claims, [Service], TimeSpan.FromSeconds(3), () => new Session())];

    private static readonly Func<string, bool> Family = BudsLinks.Named("vivo", "iQOO");

    private static bool Claims(string name)
    {
        if (!Family(name)) return false;
        string model = new string(name.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        bool vivo = model.StartsWith("VIVOTWS", StringComparison.Ordinal);
        if (!vivo && !model.StartsWith("IQOOTWS", StringComparison.Ordinal)) return false;
        return model[7..] switch
        {
            "1" or "2" or "5" or "5I" or "5E" or "AIR" or "AIRPRO" or "AIR2" or "AIR3" or "AIR3PRO" => true,
            "1E" or "1I" => !vivo,
            "NEO" or "2E" or "3" or "3PRO" or "3E" or "3I" or "3I长续航" or "3ILONGBATTERY" or "4" or "4HIFI"
                or "5HIFI" or "5PRO" or "AIR3PRO长续航" or "AIR3PROLONGBATTERY" or "A1" or "A1PRO" or "X1"
                or "A2" or "A3" or "A4" or "A5" => vivo,
            _ => false
        };
    }

    private sealed class Session : IBudsSession
    {
        private readonly List<byte> _pending = [];
        public IReadOnlyList<byte[]> Opening { get; } = [Convert.FromHexString("FF040000001B0207")];
        public IReadOnlyList<PartBattery> Parts { get; private set; } = [];
        public bool Single => false;
        public bool Done => Parts.Count > 0;

        public IReadOnlyList<byte[]> Feed(ReadOnlySpan<byte> data)
        {
            if (Done) return [];
            _pending.AddRange(data);
            ReadOnlySpan<byte> bytes = CollectionsMarshal.AsSpan(_pending);
            while (!Done && !bytes.IsEmpty)
            {
                int start = bytes.IndexOf((byte)0xFF);
                if (start < 0) { bytes = []; break; }
                bytes = bytes[start..];
                if (bytes.Length < 5) break;
                if (bytes[1] is not (3 or 4) || bytes[2] > 3) { bytes = bytes[1..]; continue; }

                // Both versions can share the stream. Length counts only bytes after vendor and command.
                bool extended = (bytes[2] & 2) != 0;
                int header = extended ? 9 : 8;
                int length = extended ? BinaryPrimitives.ReadUInt16BigEndian(bytes[3..]) : bytes[3];
                int checksum = bytes[2] & 1;
                int size = header + length + checksum;
                if (bytes.Length < size) break;
                var frame = bytes[..size];
                bytes = bytes[size..];
                if (frame[1] != 4 || frame[(header - 4)..header] is not [0, 0x1B, 0x82, 7]) continue;
                if (checksum != 0 && Xor(frame) != 0) continue;
                var payload = frame.Slice(header, length);
                if (length is not (4 or 5) || payload[0] != 0) continue;
                int flags = length == 5 ? payload[4] : 0;
                Parts = BudsLinks.Parts(new(default, BudsLinks.Level(payload[1]), (flags & 1) != 0),
                    new(default, BudsLinks.Level(payload[2]), (flags & 2) != 0),
                    new(default, BudsLinks.Level(payload[3]), (flags & 4) != 0));
            }
            _pending.RemoveRange(0, _pending.Count - bytes.Length);
            return [];
        }

        private static byte Xor(ReadOnlySpan<byte> frame)
        {
            byte result = 0;
            foreach (byte value in frame) result ^= value;
            return result;
        }
    }
}
