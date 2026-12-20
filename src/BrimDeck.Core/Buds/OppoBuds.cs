using System.Buffers.Binary;

namespace BrimDeck.Core;

// The HeyMelody / realme Link OPOv1 control channel for OPPO Enco, OnePlus Buds and realme / DIZO earbuds (TL family).
//
// Written from the protocol facts of these sources (no code taken):
// - Services and framing: 0000079A-D102-11E1-9B23-00025B00A5A5 (primary, e.g. Enco X4, OnePlus Buds Pro 3, realme Buds T310),
//   00001107-D102-11E1-9B23-00025B00A5A5 (secondary, e.g. OPPO Enco Buds2 Pro lists only 1107), and plain SPP
//   00001101-0000-1000-8000-00805F9B34FB as a separate fallback claimed only by realme / DIZO (realme Link uses 1101 for most
//   TL models, whereas OnePlus Buds 4 / Pro 3 put a silent BES TOTA channel on 1101).
//   Wire frame (no auth, no checksum): 0xAA | LEB128 remaining length | CTRL | 0x00 | [FSN if (CTRL & 0x03) != 0] |
//   CMD (u16 LE) | SEQ (u8) | PLEN (u16 LE) | Payload (PLEN bytes). CTRL low two bits: 0 whole, 1 first, 2 middle, 3 last
//   slice; higher bits (such as 0x08 on T310/Bullets Z3 or 0x04 on T200 Lite) do not affect framing. Buds 4 firmware may
//   append two trailing bytes after Payload, so PLEN delimits the payload.
// - Battery query and reply: 0x0106 (empty payload; always allowed without sending 0x0100 or subscribing) replies with 0x8106
//   and payload [status=0, count, (part, raw) x count]. Part 1 = left, 2 = right, 3 = case; level = raw & 0x7F, charging =
//   (raw & 0x80) != 0. Level 0 means unknown (realme Buds Air7 Pro and OPPO Enco Buds2 report case level 0 with the lid
//   closed). Replies are matched by command 0x8106 regardless of SEQ because realme Buds T100 / T110 reply with their own SEQ.
// - Earbud-initiated requests: some firmwares (such as OnePlus Nord Buds 3 Pro) send 0x0500 on connect and reset the RFCOMM
//   link within 3-5 s if unanswered; reply with 0x8500 echoing SEQ and payload [0x00, unix seconds u32 LE]. For 0x051C (host
//   capabilities query), reply with 0x851C echoing SEQ and payload [0x00, 0x00, 0x00]. Neither changes persistent earbud state.
// - Sources: bharathvsnair/EncoBudsTray (Apache-2.0, Enco Buds2 on Windows), Lulzx/oneplus-buds-pro-3 (MIT, live OnePlus Buds
//   Pro 3 capture), uninner/EncoFree4-Control (MIT), Alenbosh/Realme-Buds (MIT, live realme Buds T310), TIANLI0/EncoDeck
//   (GPL-3.0, facts only, live Enco X4 capture), spizganed/QuickBuds (GPL-3.0, facts only, live OnePlus Buds 4 / Nord Buds 3
//   Pro / realme Buds Air Pro / Air7 Pro captures), Omega-Destroyer/PairFree (GPL-3.0, facts only, Enco Buds2 Pro report and
//   realme Link transport rules).
public static class OppoBuds
{
    private static readonly Guid PrimaryService = new("0000079A-D102-11E1-9B23-00025B00A5A5");
    private static readonly Guid SecondaryService = new("00001107-D102-11E1-9B23-00025B00A5A5");
    private static readonly Guid StandardSppService = new("00001101-0000-1000-8000-00805F9B34FB");
    private static readonly TimeSpan SessionWait = TimeSpan.FromSeconds(5);

    public static IReadOnlyList<BudsProtocol> Protocols { get; } =
    [
        new(
            Id: "oppo",
            Claims: BudsLinks.Named("oppo", "enco", "oneplus", "一加", "nord buds", "realme", "dizo"),
            Services: [PrimaryService, SecondaryService],
            Wait: SessionWait,
            Start: () => new OppoSession(() => DateTimeOffset.UtcNow)),
        new(
            Id: "realme-spp",
            Claims: BudsLinks.Named("realme", "dizo"),
            Services: [StandardSppService],
            Wait: SessionWait,
            Start: () => new OppoSession(() => DateTimeOffset.UtcNow))
    ];
}

internal sealed class OppoSession : IBudsSession
{
    private const byte Preamble = 0xAA;
    private const byte BatteryQuerySeq = 0xF0;
    private const ushort CmdBatteryQuery = 0x0106;
    private const ushort CmdBatteryReply = 0x8106;
    private const ushort CmdTimeRequest = 0x0500;
    private const ushort CmdTimeReply = 0x8500;
    private const ushort CmdCapabilitiesRequest = 0x051C;
    private const ushort CmdCapabilitiesReply = 0x851C;
    private const int MaxFrameLength = 4096;
    private const int MaxMessageLength = 8192;

    private static readonly byte[] BatteryQueryFrame = EncodeFrame(CmdBatteryQuery, BatteryQuerySeq, []);
    private static readonly byte[] CapabilitiesReplyPayload = [0x00, 0x00, 0x00];

    private readonly Func<DateTimeOffset> _clock;
    private readonly List<byte> _buffer = [];
    private List<byte>? _fragments;

    public OppoSession(Func<DateTimeOffset> clock) => _clock = clock;

    public IReadOnlyList<byte[]> Opening { get; } = [BatteryQueryFrame];
    public IReadOnlyList<PartBattery> Parts { get; private set; } = [];
    public bool Single => false;
    public bool Done { get; private set; }

    public IReadOnlyList<byte[]> Feed(ReadOnlySpan<byte> data)
    {
        if (Done || data.IsEmpty) return [];
        for (int i = 0; i < data.Length; i++) _buffer.Add(data[i]);

        List<byte[]> replies = [];
        while (!Done && _buffer.Count > 0)
        {
            int start = _buffer.IndexOf(Preamble);
            if (start < 0)
            {
                _buffer.Clear();
                break;
            }
            if (start > 0) _buffer.RemoveRange(0, start);
            if (_buffer.Count < 2) break;

            // Decode LEB128 remaining length (1-3 bytes, covering everything after the length field).
            int totalLen = 0, shift = 0, pos = 1;
            bool incompleteVarint = false, invalidHeader = false;
            while (true)
            {
                if (pos >= _buffer.Count) { incompleteVarint = true; break; }
                byte b = _buffer[pos++];
                totalLen |= (b & 0x7F) << shift;
                if ((b & 0x80) == 0) break;
                shift += 7;
                if (shift > 14) { invalidHeader = true; break; }
            }
            if (incompleteVarint) break;
            if (invalidHeader || totalLen < 4 || totalLen > MaxFrameLength)
            {
                _buffer.RemoveAt(0);
                continue;
            }

            if (_buffer.Count < pos + 2) break;
            byte ctrl = _buffer[pos];
            byte reserved = _buffer[pos + 1];
            int slice = ctrl & 0x03;
            if (reserved != 0x00 || (slice == 0 && totalLen < 7))
            {
                _buffer.RemoveAt(0);
                continue;
            }

            if (slice == 0 && _buffer.Count >= pos + 7)
            {
                int declaredPayLen = _buffer[pos + 5] | (_buffer[pos + 6] << 8);
                if (declaredPayLen > totalLen - 7)
                {
                    _buffer.RemoveAt(0);
                    continue;
                }
            }

            int frameEnd = pos + totalLen;
            if (_buffer.Count < frameEnd) break;

            var body = new byte[totalLen];
            _buffer.CopyTo(pos, body, 0, totalLen);
            _buffer.RemoveRange(0, frameEnd);

            HandleLinkFrame(slice, body, replies);
        }
        return replies;
    }

    private void HandleLinkFrame(int slice, byte[] body, List<byte[]> replies)
    {
        switch (slice)
        {
            case 0:
                HandleAppMessage(body.AsSpan(2), replies);
                break;
            case 1:
                _fragments = new List<byte>(body.Length - 3);
                for (int i = 3; i < body.Length; i++) _fragments.Add(body[i]);
                break;
            case 2:
                if (_fragments is null) break;
                if (_fragments.Count + (body.Length - 3) > MaxMessageLength) { _fragments = null; break; }
                for (int i = 3; i < body.Length; i++) _fragments.Add(body[i]);
                break;
            case 3:
                if (_fragments is null) break;
                if (_fragments.Count + (body.Length - 3) > MaxMessageLength) { _fragments = null; break; }
                for (int i = 3; i < body.Length; i++) _fragments.Add(body[i]);
                var joined = _fragments.ToArray();
                _fragments = null;
                HandleAppMessage(joined, replies);
                break;
        }
    }

    private void HandleAppMessage(ReadOnlySpan<byte> app, List<byte[]> replies)
    {
        if (app.Length < 5) return;
        ushort command = BinaryPrimitives.ReadUInt16LittleEndian(app[..2]);
        byte sequence = app[2];
        ushort payloadLength = BinaryPrimitives.ReadUInt16LittleEndian(app.Slice(3, 2));
        var payload = app.Slice(5, Math.Min(payloadLength, app.Length - 5));

        switch (command)
        {
            case CmdBatteryReply:
                if (TryParseBattery(payload, out var parts))
                {
                    Parts = parts;
                    Done = true;
                }
                break;
            case CmdTimeRequest:
                replies.Add(EncodeTimeReply(sequence));
                break;
            case CmdCapabilitiesRequest:
                replies.Add(EncodeFrame(CmdCapabilitiesReply, sequence, CapabilitiesReplyPayload));
                break;
        }
    }

    private byte[] EncodeTimeReply(byte sequence)
    {
        long seconds = _clock().ToUnixTimeSeconds();
        uint unix = seconds > 0 ? (uint)Math.Min(seconds, uint.MaxValue) : 0u;
        Span<byte> payload = stackalloc byte[5];
        payload[0] = 0x00;
        BinaryPrimitives.WriteUInt32LittleEndian(payload[1..], unix);
        return EncodeFrame(CmdTimeReply, sequence, payload);
    }

    private static bool TryParseBattery(ReadOnlySpan<byte> payload, out IReadOnlyList<PartBattery> parts)
    {
        parts = [];
        if (payload.Length < 2 || payload[0] != 0x00) return false;
        int count = payload[1];
        if (count == 0 || 2 + count * 2 > payload.Length) return false;

        PartBattery? left = null, right = null, @case = null;
        for (int i = 0; i < count; i++)
        {
            byte partId = payload[2 + i * 2];
            byte raw = payload[2 + i * 2 + 1];
            int level = raw & 0x7F;
            if (level == 0 || BudsLinks.Level(level) is not { } percent) continue;
            var reading = new PartBattery(default, percent, (raw & 0x80) != 0);
            switch (partId)
            {
                case 0x01: left = reading; break;
                case 0x02: right = reading; break;
                case 0x03: @case = reading; break;
            }
        }

        var parsed = BudsLinks.Parts(left, right, @case);
        if (parsed.Count == 0) return false;
        parts = parsed;
        return true;
    }

    private static byte[] EncodeFrame(ushort command, byte sequence, ReadOnlySpan<byte> payload)
    {
        int totalLen = 7 + payload.Length;
        Span<byte> lengthBytes = stackalloc byte[3];
        int lengthCount = 0;
        int remaining = totalLen;
        do
        {
            byte b = (byte)(remaining & 0x7F);
            remaining >>= 7;
            if (remaining > 0) b |= 0x80;
            lengthBytes[lengthCount++] = b;
        } while (remaining > 0);

        var frame = new byte[1 + lengthCount + totalLen];
        frame[0] = Preamble;
        lengthBytes[..lengthCount].CopyTo(frame.AsSpan(1));
        int body = 1 + lengthCount;
        frame[body] = 0x00;
        frame[body + 1] = 0x00;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(body + 2, 2), command);
        frame[body + 4] = sequence;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(body + 5, 2), (ushort)payload.Length);
        payload.CopyTo(frame.AsSpan(body + 7));
        return frame;
    }
}
