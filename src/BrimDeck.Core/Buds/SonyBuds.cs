namespace BrimDeck.Core;

// Sony headphones and earbuds (WF, WH, WI, LinkBuds, ULT WEAR) over the "MDR" control channel of Sony's Headphones Connect /
// Sound Connect app. Protocol version 2 only, read with three requests, each a GET, and the acknowledgements the protocol needs.
//
// Written from the facts of these sources (no code taken):
// - The services: v2 956c7b26-d49a-4ba8-b03f-b17d393cb6e2, v1 96cc203e-5068-46ad-b32d-e316f5e069ba; v2 is used when both are
//   listed. Freeyourgadget/Gadgetbridge (AGPL, facts only), SonyHeadphonesSupport.java (getSupportedService);
//   Shiven-saini/sonymdr_open (no licence stated, facts only), README (a WH-1000XM6 lists only v2).
// - The frame: 3E, the type, the sequence number, the payload length (4 bytes, big endian), the payload, a checksum (the low
//   byte of the sum of the type, sequence, length and payload bytes), 3C. Inside it 3C, 3D and 3E are sent as 3D and the byte
//   AND 0xEF; a 3D is undone by OR 0x10. Types: 0x01 an acknowledgement; 0x0C table 1 of the commands, 0x0E table 2.
//   Gadgetbridge, protocol/Message.java, MessageType.java; sonymdr_open README §2.
// - The acknowledgements: stop and wait with a one-bit sequence. The headset acknowledges a request of sequence s with an ACK of
//   sequence 1 − s, which the host uses for its next request; the host acknowledges each data frame of sequence r with an ACK of
//   sequence 1 − r (3E 01 01 00 00 00 00 02 3C or 3E 01 00 00 00 00 00 01 3C), and a repeat of r is acknowledged again but not
//   read twice. The types that need one: 0x00, 0x02, 0x07, 0x09, 0x0A, 0x0C, 0x0D, 0x0E, 0x27, 0x2C, 0x2D. sonymdr_open
//   README §3 and sonyctl/transport.py (ACK_REQUIRED); the same in BatteryHub (krisgfx9/Wireless-Device-Battery-Monitor, GPL,
//   facts only), src/drivers/sony_headphones.cpp.
// - The requests, all reads (GET): 00 00 CONNECT_GET_PROTOCOL_INFO, answered 01 00 … with 8 bytes in version 2 and 4 bytes in
//   version 1 (Gadgetbridge, SonyHeadphonesProtocol.java, lists real replies of both); 06 00 CONNECT_GET_SUPPORT_FUNCTION,
//   answered 07 00 n (function, priority) × n, exactly 3 + 2n bytes; 22 t POWER_GET_STATUS, answered 23 t … and pushed as
//   25 t … when it changes. sonymdr_open docs/protocol/connect_common_power.md §1, §2.1, §2.3–2.5, §4.2; Gadgetbridge
//   PayloadTypeV2.java. The app itself sends 00 00 and 06 00 first on every connection (sonymdr_open §1) and reads the battery
//   the same way after it; BatteryHub sends these three on Windows (tested on a WF-C510 and a WH-1000XM5, its pull requests
//   #4223, #4615). None of them sets anything.
// - Which battery to ask for comes from the function list: 0x20 or 0x28 one battery (ask t = 00 or 08), 0x21 or 0x29 left and
//   right (01 or 09), 0x22 or 0x2A the case (02 or 0A). sonymdr_open §2.5 and §4.2 ("BatterySupportType"). Asking a headset for
//   a battery it does not list is not done: a WH-1000XM5 asked for left and right answers 23 with a left of 0 and a right of
//   any level (BatteryHub pull request #4615; the same on a WH-1000XM6, #4843).
// - The levels: t 00 / 02 level, status; 01 left level, left status, right level, right status; 08 / 09 / 0A the same followed
//   by threshold bytes. Levels 0–100; status 00 not charging, 01 charging, 02 not known, 03 charged. sonymdr_open §0, §4.2;
//   Gadgetbridge SonyProtocolImplV1.java handleBattery (a bud's level 0 is a bud not connected and is not reported).
// Not taken: version 1 (the WH-1000XM3, WF-1000XM3, WF-SP800N, WI-SP600N): it answers with no function list, and which battery
// it has was known to Gadgetbridge only per model; a session that gets a 4-byte protocol answer stops without reading. Status 03
// (charged) is not taken as charging.
public static class SonyBuds
{
    public static readonly Guid ServiceV2 = new("956c7b26-d49a-4ba8-b03f-b17d393cb6e2");
    public static readonly Guid ServiceV1 = new("96cc203e-5068-46ad-b32d-e316f5e069ba");

    public static IReadOnlyList<BudsProtocol> Protocols { get; } =
    [
        new("sony", BudsLinks.Named("WF-", "WH-", "WI-", "LinkBuds", "ULT WEAR"), [ServiceV2, ServiceV1], TimeSpan.FromSeconds(8), () => new Session()),
    ];

    public const byte Ack = 0x01, Table1 = 0x0C;
    private static readonly HashSet<byte> NeedAck = [0x00, 0x02, 0x07, 0x09, 0x0A, 0x0C, 0x0D, 0x0E, 0x27, 0x2C, 0x2D];

    // One frame, escaped.
    public static byte[] Frame(byte type, byte seq, ReadOnlySpan<byte> payload)
    {
        List<byte> raw = [type, seq, (byte)(payload.Length >> 24), (byte)(payload.Length >> 16), (byte)(payload.Length >> 8), (byte)payload.Length, .. payload];
        byte sum = 0;
        foreach (byte b in raw) sum += b;
        raw.Add(sum);
        List<byte> frame = [0x3E];
        foreach (byte b in raw)
            if (b is 0x3C or 0x3D or 0x3E) { frame.Add(0x3D); frame.Add((byte)(b & 0xEF)); }
            else frame.Add(b);
        frame.Add(0x3C);
        return [.. frame];
    }

    private enum Step { Protocol, Functions, Buds, Single, Case }

    private sealed class Session : IBudsSession
    {
        private readonly List<byte> _buffer = [];
        private Step _step = Step.Protocol;
        // The sequence number of the next request, set by the headset's acknowledgements.
        private byte _seq;
        private bool _acknowledged;
        private byte[]? _next;
        private int _lastReceived = -1;
        private byte _budsType, _caseType, _singleType;
        private bool _hasCase;
        private PartBattery? _left, _right;

        public IReadOnlyList<byte[]> Opening { get; } = [Frame(Table1, 0, [0x00, 0x00])];
        public IReadOnlyList<PartBattery> Parts { get; private set; } = [];
        public bool Single { get; private set; }
        public bool Done { get; private set; }

        public IReadOnlyList<byte[]> Feed(ReadOnlySpan<byte> data)
        {
            _buffer.AddRange(data.ToArray());
            List<byte[]> send = [];
            while (Next() is { } frame)
            {
                if (frame.Type == Ack) { _seq = frame.Seq; _acknowledged = true; }
                else if (NeedAck.Contains(frame.Type))
                {
                    send.Add(Frame(Ack, (byte)(1 - frame.Seq), []));
                    if (frame.Seq != _lastReceived)
                    {
                        _lastReceived = frame.Seq;
                        if (frame.Type == Table1 && !Done) Read(frame.Payload);
                    }
                }
                // The next request waits for the headset's acknowledgement of the last one and for its answer.
                if (_next is { } request && _acknowledged && !Done)
                {
                    send.Add(Frame(Table1, _seq, request));
                    _next = null;
                    _acknowledged = false;
                }
            }
            return send;
        }

        // The next whole frame with a good checksum, unescaped; null while the rest is not a whole frame yet.
        private (byte Type, byte Seq, byte[] Payload)? Next()
        {
            while (true)
            {
                int start = _buffer.IndexOf(0x3E);
                if (start < 0) { _buffer.Clear(); return null; }
                if (start > 0) _buffer.RemoveRange(0, start);
                int end = 1;
                while (end < _buffer.Count && _buffer[end] is not (0x3C or 0x3E)) end++;
                if (end >= _buffer.Count) return null;
                if (_buffer[end] == 0x3E) { _buffer.RemoveRange(0, end); continue; }
                List<byte> raw = [];
                bool bad = false;
                for (int i = 1; i < end; i++)
                    if (_buffer[i] == 0x3D) { if (++i >= end) { bad = true; break; } raw.Add((byte)(_buffer[i] | 0x10)); }
                    else raw.Add(_buffer[i]);
                _buffer.RemoveRange(0, end + 1);
                if (bad || raw.Count < 7) continue;
                long length = ((long)raw[2] << 24) | ((long)raw[3] << 16) | ((long)raw[4] << 8) | raw[5];
                if (length != raw.Count - 7) continue;
                byte sum = 0;
                for (int i = 0; i < raw.Count - 1; i++) sum += raw[i];
                if (sum != raw[^1]) continue;
                return (raw[0], raw[1], raw.GetRange(6, raw.Count - 7).ToArray());
            }
        }

        private void Read(byte[] p)
        {
            switch (_step)
            {
                case Step.Protocol when p is [0x01, 0x00, ..]:
                    // Version 1 (a 4-byte answer) has no function list: not read.
                    if (p.Length != 8) { Done = true; return; }
                    Ask(Step.Functions, [0x06, 0x00]);
                    return;
                case Step.Functions when p is [0x07, 0x00, ..] && p.Length >= 3:
                    int count = p[2];
                    if (p.Length != 3 + 2 * count) { Done = true; return; }
                    bool buds = false, single = false;
                    for (int i = 0; i < count; i++)
                        switch (p[3 + 2 * i])
                        {
                            case 0x21: buds = true; _budsType = 0x01; break;
                            case 0x29 when !buds: buds = true; _budsType = 0x09; break;
                            case 0x20: single = true; _singleType = 0x00; break;
                            case 0x28 when !single: single = true; _singleType = 0x08; break;
                            case 0x22: _hasCase = true; _caseType = 0x02; break;
                            case 0x2A when !_hasCase: _hasCase = true; _caseType = 0x0A; break;
                        }
                    if (buds) Ask(Step.Buds, [0x22, _budsType]);
                    else if (single) Ask(Step.Single, [0x22, _singleType]);
                    else Done = true;
                    return;
                case Step.Buds when Battery(p, _budsType) && p.Length >= 6:
                    _left = Bud(p[2], p[3]);
                    _right = Bud(p[4], p[5]);
                    Parts = BudsLinks.Parts(_left, _right, null);
                    if (_hasCase) Ask(Step.Case, [0x22, _caseType]);
                    else Done = true;
                    return;
                case Step.Single when Battery(p, _singleType) && p.Length >= 4:
                    if (BudsLinks.Level(p[2]) is { } level)
                    {
                        Parts = [new PartBattery(BatteryPart.Left, level, p[3] == 0x01)];
                        Single = true;
                    }
                    Done = true;
                    return;
                case Step.Case when Battery(p, _caseType) && p.Length >= 4:
                    Parts = BudsLinks.Parts(_left, _right, Bud(p[2], p[3]));
                    Done = true;
                    return;
            }
        }

        private void Ask(Step step, byte[] request) { _step = step; _next = request; }

        // A battery answer (23) or a pushed change (25) of that type.
        private static bool Battery(byte[] p, byte type) => p.Length >= 2 && p[0] is (0x23 or 0x25) && p[1] == type;

        // A bud's or the case's level: 0 is a part not connected, not a level.
        private static PartBattery? Bud(byte level, byte status)
            => level is >= 1 and <= 100 ? new PartBattery(default, level, status == 0x01) : null;
    }
}
