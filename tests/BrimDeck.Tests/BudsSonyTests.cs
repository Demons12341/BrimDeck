using BrimDeck.Core;

// Sony's MDR control channel (SonyBuds), played through as the headset answers: a WH-1000XM6 with the answers sonymdr_open
// captured from one (its sonyctl/sim.py), and earbuds with answers made to the layout of its protocol notes.
static class BudsSonyTests
{
    private static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", ""));
    private static byte[] Data(byte seq, string payload) => SonyBuds.Frame(SonyBuds.Table1, seq, Hex(payload));
    private static byte[] Ack(byte seq) => SonyBuds.Frame(SonyBuds.Ack, seq, []);
    private static IBudsSession Start() => SonyBuds.Protocols.Single().Start();
    private static bool Sent(IReadOnlyList<byte[]> sent, params string[] frames)
        => sent.Count == frames.Length && sent.Zip(frames).All(pair => pair.First.AsSpan().SequenceEqual(Hex(pair.Second)));

    // The WH-1000XM6's real answers: protocol version 2 (8 bytes), its table-1 function list (one battery, 0x20), its battery 81 %.
    private const string Xm6Protocol = "01 00 03 00 30 32 00 00";
    private const string Xm6Functions = "07 00 2d 10 ff 12 ff 13 ff 14 ff 15 ff 16 ff 17 ff 23 ff 25 38 27 ff 20 ff 57 13 56 ff 6d 0b 71 02 90 ff a1 14 c1 ff c2 ff e2 1d f1 3a fc 0d 69"
                                      + " 2c f9 43 d1 3d d3 2b 94 ff 41 31 42 3c 44 ff ff 2f d2 22 19 ff eb 10 e5 11 e6 0e e7 1c fd 2d b6 19 b0 44 b2 45 b8 21 b7 17 34 41 f4 25";
    private const string Xm6Battery = "23 00 51 00";

    public static void Run(Action<string, bool> check)
    {
        check("Sony frame: the checksum and the escapes",
            SonyBuds.Frame(SonyBuds.Table1, 0, [0x00, 0x00]).AsSpan().SequenceEqual(Hex("3E 0C 00 00 00 00 02 00 00 0E 3C"))
            && SonyBuds.Frame(SonyBuds.Table1, 0, [0xA8, 0x3C]).AsSpan().SequenceEqual(Hex("3e 0c 00 00 00 00 02 a8 3d 2c f2 3c"))
            && Ack(1).AsSpan().SequenceEqual(Hex("3e 01 01 00 00 00 00 02 3c")) && Ack(0).AsSpan().SequenceEqual(Hex("3e 01 00 00 00 00 00 01 3c")));

        // The headset: acknowledges each request (1 − its sequence), then answers with its own sequence, which is acknowledged.
        var session = Start();
        check("Sony: the session opens with the protocol request", Sent(session.Opening, "3E 0C 00 00 00 00 02 00 00 0E 3C"));
        check("Sony: the headset's acknowledgement alone sends nothing", session.Feed(Ack(1)).Count == 0);
        check("Sony: the protocol answer is acknowledged and the function list asked for, with the acknowledged sequence",
            Sent(session.Feed(Data(0, Xm6Protocol)), "3e 01 01 00 00 00 00 02 3c", "3E 0C 01 00 00 00 02 06 00 15 3C"));
        session.Feed(Ack(0));
        check("Sony: a one-battery headset is asked for its one battery (22 00), never for left and right",
            Sent(session.Feed(Data(1, Xm6Functions)), "3e 01 00 00 00 00 00 01 3c", "3E 0C 00 00 00 00 02 22 00 30 3C"));
        session.Feed(Ack(1));
        var last = session.Feed(Data(0, Xm6Battery));
        check("Sony: the headset's battery is read as one level and the answer acknowledged",
            Sent(last, "3e 01 01 00 00 00 00 02 3c") && session.Done && session.Single
            && session.Parts is [{ Part: BatteryPart.Left, Percent: 81, Charging: false }]);

        // Earbuds: left and right (0x21) and the case (0x22) listed; the right bud at 60 % (0x3C, sent escaped), the left charging.
        session = Start();
        List<byte> stream = [.. Ack(1), .. Data(0, "01 00 03 00 10 04 00 00")];
        var sent = session.Feed([.. stream]);
        check("Sony earbuds: protocol answered", Sent(sent, "3e 01 01 00 00 00 00 02 3c", "3E 0C 01 00 00 00 02 06 00 15 3C"));
        sent = session.Feed([.. Ack(0), .. Data(1, "07 00 03 13 ff 21 ff 22 ff")]);
        check("Sony earbuds: left and right are asked for (22 01)", Sent(sent, "3e 01 00 00 00 00 00 01 3c", "3E 0C 00 00 00 00 02 22 01 31 3C"));
        sent = session.Feed([.. Ack(1), .. Data(0, "23 01 64 01 3C 00")]);
        check("Sony earbuds: then the case (22 02)", Sent(sent, "3e 01 01 00 00 00 00 02 3c", "3E 0C 01 00 00 00 02 22 02 33 3C") && !session.Done);
        sent = session.Feed([.. Ack(0), .. Data(1, "23 02 32 00")]);
        check("Sony earbuds: both buds and the case, the escaped level read",
            Sent(sent, "3e 01 00 00 00 00 00 01 3c") && session.Done && !session.Single
            && session.Parts is [{ Part: BatteryPart.Left, Percent: 100, Charging: true }, { Part: BatteryPart.Right, Percent: 60, Charging: false }, { Part: BatteryPart.Case, Percent: 50, Charging: false }]);

        // The same, every byte fed alone; the answer arriving before the acknowledgement of its request.
        session = Start();
        List<byte[]> all = [];
        foreach (var frame in new[] { Data(0, "01 00 03 00 10 04 00 00"), Ack(1), Data(1, "07 00 02 29 ff 2a ff"), Ack(0), Data(0, "23 09 00 00 1e 00 05 05"), Ack(1), Data(1, "23 0a 65 00 05") })
            foreach (var b in frame) all.AddRange(session.Feed([b]));
        check("Sony earbuds: fed byte by byte, the next request waits for the acknowledgement",
            Sent(all, "3e 01 01 00 00 00 00 02 3c", "3E 0C 01 00 00 00 02 06 00 15 3C", "3e 01 00 00 00 00 00 01 3c", "3E 0C 00 00 00 00 02 22 09 39 3C",
                "3e 01 01 00 00 00 00 02 3c", "3E 0C 01 00 00 00 02 22 0A 3B 3C", "3e 01 00 00 00 00 00 01 3c"));
        check("Sony earbuds: a bud at 0 (not connected) and a case over 100 are not levels",
            session.Done && session.Parts is [{ Part: BatteryPart.Left, Percent: null }, { Part: BatteryPart.Right, Percent: 30 }]);

        session = Start();
        sent = session.Feed([.. Ack(1), .. Data(0, "01 00 40 10")]);
        check("Sony: a version 1 headset (4-byte answer) is acknowledged and not read further",
            Sent(sent, "3e 01 01 00 00 00 00 02 3c") && session.Done && session.Parts.Count == 0);

        session = Start();
        session.Feed([.. Ack(1), .. Data(0, Xm6Protocol)]);
        sent = session.Feed([.. Ack(0), .. Data(1, "07 00 02 13 ff 14 ff")]);
        check("Sony: a function list with no battery ends the session without a request",
            Sent(sent, "3e 01 00 00 00 00 00 01 3c") && session.Done && session.Parts.Count == 0);

        session = Start();
        session.Feed([.. Ack(1), .. Data(0, Xm6Protocol)]);
        sent = session.Feed([.. Ack(0), .. Data(1, "07 00 03 20 ff")]);
        check("Sony: a function list of the wrong length is not trusted", Sent(sent, "3e 01 00 00 00 00 00 01 3c") && session.Done && session.Parts.Count == 0);

        // A repeat of the last frame (same sequence) is acknowledged again but not read twice; other messages (a codec
        // notification, 15 02 …) are acknowledged and passed over; a frame with a bad checksum is dropped.
        session = Start();
        session.Feed(Ack(1));
        var first = session.Feed(Data(0, Xm6Protocol));
        var again = session.Feed(Data(0, Xm6Protocol));
        var bad = Data(1, "15 02 10");
        bad[^2] ^= 0x01;
        var dropped = session.Feed(bad);
        var other = session.Feed(Data(1, "15 02 10"));
        check("Sony: repeats and other messages are acknowledged only, a bad checksum dropped",
            first.Count == 2 && Sent(again, "3e 01 01 00 00 00 00 02 3c") && dropped.Count == 0 && Sent(other, "3e 01 00 00 00 00 00 01 3c") && !session.Done);

        var claims = SonyBuds.Protocols.Single().Claims;
        check("Sony: names claimed",
            claims("WF-1000XM5") && claims("WH-1000XM6") && claims("LE_WF-C510") && claims("LinkBuds S") && claims("WI-C100") && claims("ULT WEAR"));
        check("Sony: other names not claimed", !claims("Galaxy Buds2 Pro") && !claims("AirPods Pro") && !claims("Nothing Ear (2)") && !claims("JBL Tune 230NC TWS"));
        check("Sony: version 2's service before version 1's", SonyBuds.Protocols.Single().Services.SequenceEqual([SonyBuds.ServiceV2, SonyBuds.ServiceV1]));
    }
}
