using BrimDeck.Core;

// Nothing's control channel (NothingBuds), fed the bytes a CMF Buds 2 and a CMF Headphone Pro sent, as recorded in
// ncr/omarchy-headphones (MIT) docs/captures/nothing-cmf-buds-2.txt and nothing-headphone-pro.txt.
static class BudsNothingTests
{
    private static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", ""));
    private static IBudsSession Start() => NothingBuds.Protocols.Single().Start();
    private static bool Sent(IReadOnlyList<byte[]> sent, params string[] frames)
        => sent.Count == frames.Length && sent.Zip(frames).All(pair => pair.First.AsSpan().SequenceEqual(Hex(pair.Second)));

    // CMF Buds 2: the device information answer, the battery answer, the case event, an ANC event.
    private const string BudsInfo = "55 60 01 06 40 47 00 01 04 32 2c 32 2c 31 2e 30 2e 31 2e 35 32 0a 0a 32 2c 34 2c 31 33 35 31 39 38 32 35 31 30 30 32 37 35 38 31 0a 33 2c 32 2c 31 2e 30 2e 31 2e 35 32 0a 0a 33 2c 34 2c 31 33 35 31 39 38 32 35 31 30 30 32 37 35 38 31 0a e0 d0";
    private const string BudsBattery = "55 60 01 07 40 05 00 01 02 02 64 03 64 32 89";
    private const string BudsCaseEvent = "55 20 01 01 e0 07 00 00 03 02 64 03 64 04 55 2d 75";
    private const string AncEvent = "55 20 01 03 e0 06 00 00 01 05 00 02 01 00 31 c4";

    // CMF Headphone Pro: what came before the device information answer, the answer, the battery answer and its event (no CRC).
    private const string HeadphoneEarly = "55 60 01 41 40 01 00 ff 00 91 99" + "55 60 06 09 7c 03 00 ff 00 04 00 71 7d" + "55 00 03 19 e0 02 00 00 01 00"
                                        + "55 00 03 03 e0 06 00 00 01 04 00 02 04 00";
    private const string HeadphoneInfo = "55 60 01 06 40 3f 00 01 04 36 2c 31 2c 31 2e 30 2e 30 2e 32 0a 36 2c 32 2c 31 2e 30 2e 31 2e 34 34 0a 36 2c 34 2c 78 78 78 78 78 78 78 78 78 78 78 78 78 78 78 78 0a 36 2c 36 2c 46 45 36 46 33 43 45 45 42 45 32 43 a5 4b";
    // The recording replaced the serial number in that answer with x's and kept the old CRC, which no longer matches; the
    // test puts a CRC of the bytes as recorded.
    private static byte[] HeadphoneInfoChecked()
    {
        var frame = Hex(HeadphoneInfo);
        var crc = NothingBuds.Crc(frame.AsSpan(0, frame.Length - 2));
        frame[^2] = (byte)crc;
        frame[^1] = (byte)(crc >> 8);
        return frame;
    }
    private const string HeadphoneBattery = "55 60 01 07 40 03 00 01 01 06 0f 0b 8e";
    private const string HeadphoneEvent = "55 00 03 01 e0 03 00 00 01 06 0f";

    private const string AskInfo = "55 60 01 06 c0 00 00 01 91 1f";
    private const string AskBattery = "55 60 01 07 c0 00 00 01 ac df";

    public static void Run(Action<string, bool> check)
    {
        check("Nothing: the two reads are byte for byte the app's",
            NothingBuds.Request(NothingBuds.DeviceInfo).AsSpan().SequenceEqual(Hex(AskInfo)) && NothingBuds.Request(NothingBuds.Battery).AsSpan().SequenceEqual(Hex(AskBattery))
            && NothingBuds.Crc(Hex("313233343536373839")) == 0x4B37);

        var session = Start();
        check("Nothing CMF Buds 2: the session opens with the device information read", Sent(session.Opening, AskInfo));
        check("Nothing CMF Buds 2: its answer is followed by the battery read", Sent(session.Feed(Hex(BudsInfo)), AskBattery) && !session.Done);
        check("Nothing CMF Buds 2: left 100, right 100, the case left out while the answer has none",
            session.Feed(Hex(BudsBattery)).Count == 0 && session.Done && !session.Single
            && session.Parts is [{ Part: BatteryPart.Left, Percent: 100, Charging: false }, { Part: BatteryPart.Right, Percent: 100, Charging: false }]);

        // The case arrives in the earbuds' own event; an ANC event before it is passed over. Fed byte by byte.
        session = Start();
        List<byte[]> sent = [];
        foreach (var b in Hex(BudsInfo + AncEvent + BudsCaseEvent)) sent.AddRange(session.Feed([b]));
        check("Nothing CMF Buds 2: fed byte by byte, the battery event read with the case",
            Sent(sent, AskBattery) && session.Done
            && session.Parts is [{ Part: BatteryPart.Left, Percent: 100 }, { Part: BatteryPart.Right, Percent: 100 }, { Part: BatteryPart.Case, Percent: 85, Charging: false }]);

        // The headphone sends four other frames before the device information answer; its battery is a headset's one level.
        session = Start();
        check("Nothing CMF Headphone Pro: the frames before the answer are passed over", session.Feed(Hex(HeadphoneEarly)).Count == 0 && !session.Done);
        check("Nothing CMF Headphone Pro: the answer and the battery stuck together",
            Sent(session.Feed([.. HeadphoneInfoChecked(), .. Hex(HeadphoneBattery)]), AskBattery) && session.Done && session.Single
            && session.Parts is [{ Part: BatteryPart.Left, Percent: 15, Charging: false }]);

        session = Start();
        check("Nothing CMF Headphone Pro: the answer as recorded fails its CRC and is not taken", session.Feed(Hex(HeadphoneInfo)).Count == 0);

        session = Start();
        check("Nothing CMF Headphone Pro: its event without a CRC is read too",
            session.Feed(Hex(HeadphoneEvent)).Count == 0 && session.Done && session.Single && session.Parts is [{ Percent: 15 }]);

        // Made to the layout: left charging at 40 (0xA8), right at 127 (not a level), the case at 0x80 + 101 (not a level).
        session = Start();
        session.Feed(Frame(0x07, 0x40, "03 02 a8 03 7f 04 e5"));
        check("Nothing: charging bit and levels over 100",
            session.Done && session.Parts is [{ Part: BatteryPart.Left, Percent: 40, Charging: true }, { Part: BatteryPart.Right, Percent: null }]);

        session = Start();
        var bad = Hex(BudsBattery);
        bad[^1] ^= 0x01;
        session.Feed([.. bad, .. Frame(0x07, 0x40, "02 02 7f 03 7f"), .. Frame(0x07, 0x40, "03 02 32")]);
        check("Nothing: a bad CRC, no level and a short payload are not read", !session.Done && session.Parts.Count == 0);
        session.Feed(Hex("00 11 22" + BudsBattery));
        check("Nothing: a good frame after noise is", session.Done && session.Parts is [{ Percent: 100 }, { Percent: 100 }]);

        // A stray 55 whose length runs past what has arrived does not hold back the frame after it.
        session = Start();
        session.Feed(Hex("55 60 01 00 00 ff 03 00" + BudsBattery));
        check("Nothing: a stray start byte does not hold back a whole frame", session.Done && session.Parts.Count == 2);

        session = Start();
        session.Feed(Hex(BudsInfo));
        check("Nothing: the battery read is sent once", session.Feed(Hex(BudsInfo)).Count == 0);

        var claims = NothingBuds.Protocols.Single().Claims;
        check("Nothing: names claimed",
            claims("Nothing Ear (2)") && claims("Ear (stick)") && claims("Nothing Ear (a)") && claims("CMF Buds 2") && claims("CMF Headphone Pro") && claims("Headphone (1)"));
        check("Nothing: other names not claimed", !claims("Galaxy Buds2 Pro") && !claims("WF-1000XM5") && !claims("Redmi Buds 5") && !claims("AirPods Pro"));
        check("Nothing: its service", NothingBuds.Protocols.Single().Services.SequenceEqual([NothingBuds.Service]));
    }

    // An answer (40) or event (E0) with a CRC, operation 1.
    private static byte[] Frame(byte command, byte direction, string payload)
    {
        var p = Hex(payload);
        List<byte> frame = [0x55, 0x60, 0x01, command, direction, (byte)p.Length, (byte)(p.Length >> 8), 0x01, .. p];
        var crc = NothingBuds.Crc([.. frame]);
        frame.Add((byte)crc);
        frame.Add((byte)(crc >> 8));
        return [.. frame];
    }
}
