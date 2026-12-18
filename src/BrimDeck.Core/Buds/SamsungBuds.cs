namespace BrimDeck.Core;

// Samsung Galaxy Buds over their SPP control channel. The earbuds send their status as soon as the channel opens; nothing is sent.
//
// Written from the facts of these sources (no code taken):
// - The services: Buds2 and later (Buds2, Buds2 Pro, Buds FE, Buds3 / 3 Pro / 3 FE, Buds Core, Buds4 / 4 Pro)
//   2e73a4ad-332d-41fc-90e2-16bef06523f2; Buds+, Buds Live and Buds Pro the standard SPP 00001101-…-00805F9B34FB; the first
//   Galaxy Buds 00001102-0000-1000-8000-00805f9b34fd (note the last group). timschneeb/GalaxyBudsClient (GPL, facts only),
//   Model/Constants.cs and the ServiceUuid of each Model/Specifications/*DeviceSpec.cs.
// - The frame: Buds+ and later FD, a 16-bit little-endian header (the low 10 bits the size; 0x2000 marks a fragment, which only
//   carries firmware data), the message id, the payload, a CRC, DD. The first Buds FE, a type byte, a one-byte size, then the
//   same, and EE. The size counts the id, the payload and the CRC. The CRC is CRC-16 with polynomial 0x1021 and initial value 0
//   (XMODEM) over the id and the payload, little endian. GalaxyBudsClient, Message/SppMessage.cs, Message/SppMessageEnums.cs
//   (MsgConstants), Utils/Crc16.cs; the same in BatteryHub (krisgfx9/Wireless-Device-Battery-Monitor, GPL, facts only),
//   src/drivers/galaxy_buds_protocol.h. Checked against GalaxyBudsClient's captured test frames (GalaxyBudsClient.Tests/
//   TestData/ExtendedStatusUpdate/*.bin), whose CRCs this reads.
// - The levels: message 0x61 EXTENDED_STATUS_UPDATED has the left bud at payload[2], the right at [3] and, from the Buds+ on,
//   the case at [7]; message 0x60 STATUS_UPDATED has them at [1], [2] and [6] (the first Buds: [1], [2], no case).
//   GalaxyBudsClient, Message/Decoder/ExtendedStatusUpdateDecoder.cs and StatusUpdateDecoder.cs. A level 0 is a part not
//   connected (BatteryHub's notes); the case reads 0 with the buds out of it (BatteryHub's Windows test on a Buds2 Pro, its issue
//   #135: "L 96%, R 100%", no case) and 101 when not known (GalaxyBudsClient hides a case outside 1–100, Gadgetbridge issue
//   #2642 "101 means value not available"): both are not levels.
// - Nothing is sent: the earbuds push 0x61 when the channel opens (GalaxyBudsClient answers only after it arrives,
//   App.axaml.cs OnExtendedStatusUpdate; BatteryHub sends nothing and read a Buds2 Pro on Windows that way). GalaxyBudsClient's
//   notes guess that a status "probably expects a response"; BatteryHub reads without one, so none is sent.
// Not taken: the charging flags. Where they sit depends on the model and its status revision (GalaxyBudsClient's
// Features.ChargingState rules), which a session cannot tell, so charging stays false.
public static class SamsungBuds
{
    public static readonly Guid Buds2Service = new("2e73a4ad-332d-41fc-90e2-16bef06523f2");
    public static readonly Guid StandardSpp = new("00001101-0000-1000-8000-00805F9B34FB");
    public static readonly Guid FirstBudsService = new("00001102-0000-1000-8000-00805f9b34fd");

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    public static IReadOnlyList<BudsProtocol> Protocols { get; } =
    [
        // Buds2 and later can be renamed; their service is Samsung's own, so a name that keeps the model is claimed too
        // (BatteryHub's tester had renamed a Buds2 Pro "Buds2 Pro de ana").
        new("samsung", BudsLinks.Named("Galaxy Buds", "Buds2", "Buds3", "Buds4", "Buds FE", "Buds Core"), [Buds2Service], Wait, () => new Session(legacy: false)),
        // The standard SPP is anyone's: only the names these models come with.
        new("samsung-spp", BudsLinks.Named("Galaxy Buds+", "Galaxy Buds Live", "Galaxy Buds Pro"), [StandardSpp], Wait, () => new Session(legacy: false)),
        new("samsung-first", name => name.Contains("Galaxy Buds (", StringComparison.OrdinalIgnoreCase), [FirstBudsService], Wait, () => new Session(legacy: true)),
    ];

    public const byte StatusUpdated = 0x60, ExtendedStatusUpdated = 0x61;

    // CRC-16, polynomial 0x1021, initial value 0.
    public static ushort Crc(ReadOnlySpan<byte> data)
    {
        ushort crc = 0;
        foreach (byte b in data)
        {
            crc ^= (ushort)(b << 8);
            for (int bit = 0; bit < 8; bit++) crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ 0x1021) : (ushort)(crc << 1);
        }
        return crc;
    }

    private sealed class Session(bool legacy) : IBudsSession
    {
        private readonly List<byte> _buffer = [];

        public IReadOnlyList<byte[]> Opening => [];
        public IReadOnlyList<PartBattery> Parts { get; private set; } = [];
        public bool Single => false;
        public bool Done { get; private set; }

        public IReadOnlyList<byte[]> Feed(ReadOnlySpan<byte> data)
        {
            _buffer.AddRange(data.ToArray());
            while (!Done && Next() is { } frame) Read(frame.Id, frame.Payload);
            return [];
        }

        // The next whole frame with a good CRC, dropping what comes before it; null while the rest is not a whole frame yet.
        private (byte Id, byte[] Payload)? Next()
        {
            byte start = legacy ? (byte)0xFE : (byte)0xFD;
            while (true)
            {
                int at = _buffer.IndexOf(start);
                if (at < 0) { _buffer.Clear(); return null; }
                if (at > 0) _buffer.RemoveRange(0, at);
                switch (Check(0, out int size, out bool fragment))
                {
                    case Frame.Bad:
                        _buffer.RemoveAt(0);
                        continue;
                    case Frame.Short:
                        // A stray start byte can claim a long frame; a whole frame further on shows it was not one.
                        int next = 1;
                        while ((next = _buffer.IndexOf(start, next)) > 0 && Check(next, out _, out _) != Frame.Whole) next++;
                        if (next < 0) return null;
                        _buffer.RemoveRange(0, next);
                        continue;
                }
                var body = _buffer.GetRange(3, size).ToArray();
                _buffer.RemoveRange(0, 3 + size + 1);
                if (fragment) continue;
                return (body[0], body[1..(size - 2)]);
            }
        }

        private enum Frame { Whole, Short, Bad }

        // Whether a whole frame with a good CRC starts at that place.
        private Frame Check(int at, out int size, out bool fragment)
        {
            fragment = false;
            size = 0;
            if (_buffer.Count < at + 3) return Frame.Short;
            if (legacy) size = _buffer[at + 2];
            else
            {
                int header = _buffer[at + 1] | (_buffer[at + 2] << 8);
                size = header & 0x3FF;
                fragment = (header & 0x2000) != 0;
            }
            if (size < 3) return Frame.Bad;
            if (_buffer.Count < at + 3 + size + 1) return Frame.Short;
            var body = _buffer.GetRange(at + 3, size).ToArray();
            bool whole = _buffer[at + 3 + size] == (legacy ? 0xEE : 0xDD) && Crc(body.AsSpan(0, size - 2)) == (body[size - 2] | (body[size - 1] << 8));
            return whole ? Frame.Whole : Frame.Bad;
        }

        private void Read(byte id, byte[] p)
        {
            int left, right, @case;
            if (id == ExtendedStatusUpdated && p.Length >= 4) { left = 2; right = 3; @case = legacy ? -1 : 7; }
            else if (id == StatusUpdated && p.Length >= 3) { left = 1; right = 2; @case = legacy ? -1 : 6; }
            else return;
            var parts = BudsLinks.Parts(Level(p, left), Level(p, right), Level(p, @case));
            if (parts.Count == 0) return;
            Parts = parts;
            Done = true;
        }

        // A level 1–100 at that place; 0 (not connected, the case with the buds out) and 101 (not known) are not levels.
        private static PartBattery? Level(byte[] p, int at)
            => at >= 0 && at < p.Length && p[at] is >= 1 and <= 100 ? new PartBattery(default, p[at], false) : null;
    }
}
