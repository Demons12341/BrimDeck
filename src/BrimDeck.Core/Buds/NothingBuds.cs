namespace BrimDeck.Core;

// Nothing and CMF by Nothing earbuds and headphones over the control channel of the Nothing X app ("NT Link").
// Two reads: the device information, which the app asks for first, then the battery.
//
// Written from the facts of these sources (no code taken):
// - The service aeac4a03-dff5-498f-843a-34487cf133eb, listed in the earbuds' SDP record. ncr/omarchy-headphones (MIT),
//   nothing-bridge; Freeyourgadget/Gadgetbridge (AGPL, facts only), devices/nothing/Ear1Support.java.
// - The frame: 55, a control word (2 bytes, little endian; 0x20 set when a CRC follows), the command (2 bytes, little endian:
//   the low byte the command, the high byte C0 a read, 40 an answer, E0 a change the earbuds announce), the payload length
//   (2 bytes, little endian), an operation byte, the payload, and when the control word says so a CRC-16/MODBUS (poly A001
//   reflected, initial FFFF) of everything before it, little endian. omarchy-headphones nothing-bridge and PROTOCOL.md.
// - The reads, both GETs sent by the app on every connection: 06 the device information (55 60 01 06 C0 00 00 01 91 1F),
//   asked first because a fresh session may ignore what comes before it; 07 the battery (55 60 01 07 C0 00 00 01 AC DF).
//   The battery is answered 40 07 and announced as E0 01 when it changes. omarchy-headphones docs/captures/nothing-cmf-buds-2.txt
//   and nothing-headphone-pro.txt (a CMF Buds 2 and a CMF Headphone Pro, every byte as sent); Gadgetbridge (0xC007, 0xE001).
// - The battery payload: a count, then (part, level) pairs; part 2 left, 3 right, 4 the case, 6 the one battery of a headphone;
//   the level's low 7 bits are the percent and bit 7 is charging. omarchy-headphones nothing-bridge; Gadgetbridge (0x7F, 0x80).
// The device information is not kept: it carries the firmware versions and the serial number.
public static class NothingBuds
{
    public static readonly Guid Service = new("aeac4a03-dff5-498f-843a-34487cf133eb");

    public static IReadOnlyList<BudsProtocol> Protocols { get; } =
    [
        new("nothing", BudsLinks.Named("Nothing", "CMF", "Ear (", "Headphone (1)"), [Service], TimeSpan.FromSeconds(6), () => new Session()),
    ];

    public const byte DeviceInfo = 0x06, Battery = 0x07, BatteryChanged = 0x01;
    public const byte Get = 0xC0, Answer = 0x40, Announced = 0xE0;

    // A read the way the app sends it: control word 0x0160 (with a CRC), operation 1, no payload.
    public static byte[] Request(byte command)
    {
        byte[] frame = [0x55, 0x60, 0x01, command, Get, 0x00, 0x00, 0x01, 0, 0];
        ushort crc = Crc(frame.AsSpan(0, 8));
        frame[8] = (byte)crc;
        frame[9] = (byte)(crc >> 8);
        return frame;
    }

    // CRC-16/MODBUS.
    public static ushort Crc(ReadOnlySpan<byte> data)
    {
        ushort crc = 0xFFFF;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int i = 0; i < 8; i++) crc = (crc & 1) != 0 ? (ushort)((crc >> 1) ^ 0xA001) : (ushort)(crc >> 1);
        }
        return crc;
    }

    private const int MaxPayload = 1024;

    private sealed class Session : IBudsSession
    {
        private readonly List<byte> _buffer = [];
        private bool _asked;

        public IReadOnlyList<byte[]> Opening { get; } = [Request(DeviceInfo)];
        public IReadOnlyList<PartBattery> Parts { get; private set; } = [];
        public bool Single { get; private set; }
        public bool Done { get; private set; }

        public IReadOnlyList<byte[]> Feed(ReadOnlySpan<byte> data)
        {
            _buffer.AddRange(data.ToArray());
            List<byte[]> send = [];
            while (Next() is { } frame)
            {
                var (command, direction, payload) = frame;
                if (Done) continue;
                if (command == DeviceInfo && direction == Answer && !_asked)
                {
                    _asked = true;
                    send.Add(Request(Battery));
                }
                else if ((command == Battery && direction == Answer) || (command == BatteryChanged && direction == Announced))
                    Read(payload);
            }
            return send;
        }

        // The next whole frame, checked when it carries a CRC; null while the rest is not a whole frame yet.
        private (byte Command, byte Direction, byte[] Payload)? Next()
        {
            while (true)
            {
                int start = _buffer.IndexOf(0x55);
                if (start < 0) { _buffer.Clear(); return null; }
                if (start > 0) _buffer.RemoveRange(0, start);
                int? total = Whole(0);
                if (total is null)
                {
                    // A stray 55 can claim a long frame; a whole frame with a good CRC further on shows it was not one.
                    int next = 1;
                    while ((next = _buffer.IndexOf(0x55, next)) > 0 && !(Whole(next) > 0 && (_buffer[next + 1] & 0x20) != 0)) next++;
                    if (next < 0) return null;
                    _buffer.RemoveRange(0, next);
                    continue;
                }
                if (total == 0) { _buffer.RemoveAt(0); continue; }
                byte[] raw = _buffer.GetRange(0, total.Value).ToArray();
                _buffer.RemoveRange(0, total.Value);
                int length = raw[5] | (raw[6] << 8);
                return (raw[3], raw[4], raw[8..(8 + length)]);
            }
        }

        // The length of the whole frame starting at that place; 0 when it cannot be one, null while it is not all here yet.
        private int? Whole(int at)
        {
            if (_buffer.Count < at + 8) return null;
            int control = _buffer[at + 1] | (_buffer[at + 2] << 8);
            int length = _buffer[at + 5] | (_buffer[at + 6] << 8);
            if (length > MaxPayload) return 0;
            int crcSize = (control & 0x20) != 0 ? 2 : 0;
            int total = 8 + length + crcSize;
            if (_buffer.Count < at + total) return null;
            if (crcSize == 0) return total;
            byte[] raw = _buffer.GetRange(at, total).ToArray();
            return Crc(raw.AsSpan(0, 8 + length)) == (raw[8 + length] | (raw[9 + length] << 8)) ? total : 0;
        }

        private void Read(byte[] p)
        {
            if (p.Length < 1 || p.Length < 1 + 2 * p[0]) return;
            PartBattery? left = null, right = null, @case = null, single = null;
            for (int i = 0; i < p[0]; i++)
            {
                byte raw = p[2 + 2 * i];
                PartBattery? part = BudsLinks.Level(raw & 0x7F) is { } level ? new PartBattery(default, level, (raw & 0x80) != 0) : null;
                switch (p[1 + 2 * i])
                {
                    case 0x02: left = part; break;
                    case 0x03: right = part; break;
                    case 0x04: @case = part; break;
                    case 0x06: single = part; break;
                }
            }
            if (single is { } one && left is null && right is null)
            {
                Parts = [one with { Part = BatteryPart.Left }];
                Single = true;
                Done = true;
            }
            else if (BudsLinks.Parts(left, right, @case) is { Count: > 0 } parts)
            {
                Parts = parts;
                Done = true;
            }
        }
    }
}
