namespace BrimDeck.Core;

// Google Fast Pair's Message Stream, which earbuds of many brands serve beside their own channel. Nothing is sent: the earbuds
// push their battery when the stream opens and again when it changes. Tried last, for earbuds no other protocol claims.
//
// Written from the facts of these sources (no code taken):
// - The service df21fe2c-2515-4fdb-8886-f12c4d67927c (RFCOMM), the message (group, code, a 2-byte big-endian length, the
//   data), group 03 code 03 "Battery updated" sent "when Message Stream connects or the battery value changes", its data the
//   same bytes as the battery in the BLE advertisement (left, right, case, each 0bSVVVVVVV: S charging, V the percent,
//   0x7F not known), and the example 03 03 00 03 57 41 7F. Google, Fast Pair specification, Message Stream, Device
//   Information and Battery Notification pages (Google Developers documentation, facts only). Earbuds "shall support levels
//   for three components … For charging case if battery level is not supported send an invalid value of 0xFF": the same,
//   Hearables device feature requirements.
// - Real messages: a OnePlus Buds Z2 sends 03 01 (model), 03 02 (BLE address), then 03 03 00 03 64 64 46 within 0.04 s of the
//   channel opening, with nothing sent to it (maniacx/BudsLink, GPL, facts only, issue #50); a Redmi Buds 6 Lite
//   03 03 00 03 1d 15 ff (the same, issue #63); a JBL Wave Buds 2 03 03 00 03 32 3c 64 and, a bud in the case, 7f 0a a2
//   (ncr/omarchy-headphones, MIT, PROTOCOL.md and docs/captures/jbl-wave-buds-2-fastpair.txt). BlueZ 5.88 reads the same
//   message (profiles/audio/fastpair, GPL-2.0+, facts only).
// - Values not to be trusted: a Redmi Buds 5 sent 0xFE alone and 94 94 (20 % charging) while both buds were at 65 %
//   (omarchy-headphones docs/captures/redmi-buds-5-fastpair.txt), so Redmi Buds 5 is not read here; a JLab JBuds Lux ANC sends
//   all three at 0 % (BudsLink issue #144), so three zeros are not a reading.
// Only three values are taken. The advertisement's battery field may hold one to three (Battery Notification, 0bLLLLTTTT),
// but the one lone value seen on the stream was wrong (the Redmi Buds 5's 0xFE), so other lengths are passed over.
public static class FastPairBuds
{
    public static readonly Guid Service = new("df21fe2c-2515-4fdb-8886-f12c4d67927c");

    private static readonly Func<string, bool> Untrusted = BudsLinks.Named("Redmi Buds 5");

    public static IReadOnlyList<BudsProtocol> Protocols { get; } =
    [
        new("fastpair", name => !Untrusted(name), [Service], TimeSpan.FromSeconds(5), () => new Session()),
    ];

    public const byte DeviceEvent = 0x03, BatteryUpdated = 0x03;

    private const int MaxBuffer = 4096;

    private sealed class Session : IBudsSession
    {
        private readonly List<byte> _buffer = [];

        public IReadOnlyList<byte[]> Opening { get; } = [];
        public IReadOnlyList<PartBattery> Parts { get; private set; } = [];
        public bool Single => false;
        public bool Done { get; private set; }

        public IReadOnlyList<byte[]> Feed(ReadOnlySpan<byte> data)
        {
            _buffer.AddRange(data.ToArray());
            while (_buffer.Count >= 4)
            {
                int length = (_buffer[2] << 8) | _buffer[3];
                if (_buffer.Count < 4 + length)
                {
                    // Nothing in the stream is this long; what is held cannot be a message being received.
                    if (4 + length > MaxBuffer) _buffer.Clear();
                    break;
                }
                byte group = _buffer[0], code = _buffer[1];
                byte[] body = _buffer.GetRange(4, length).ToArray();
                _buffer.RemoveRange(0, 4 + length);
                if (group == DeviceEvent && code == BatteryUpdated && !Done) Read(body);
            }
            return [];
        }

        private void Read(byte[] values)
        {
            switch (values.Length)
            {
                case 3:
                    if (values.All(value => (value & 0x7F) == 0)) return;
                    PartBattery? left = Value(values[0]), right = Value(values[1]);
                    if (left is null && right is null) return;
                    Parts = BudsLinks.Parts(left, right, Value(values[2]));
                    Done = true;
                    return;
            }
        }

        // 0bSVVVVVVV; 0x7F (0xFF with S) and anything over 100 are not a level, and then S says nothing either.
        private static PartBattery? Value(byte value)
            => (value & 0x7F) is var level and <= 100 ? new PartBattery(default, level, (value & 0x80) != 0) : null;
    }
}
