using BrimDeck.Core;

// The HeyMelody / realme Link OPOv1 control channel (OppoBuds), checked against captures and protocol rules from its sources.
static class BudsOppoTests
{
    private static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", ""));
    private static bool Same(byte[] a, byte[] b) => a.AsSpan().SequenceEqual(b);

    public static void Run(Action<string, bool> check)
    {
        var fixedTime = DateTimeOffset.FromUnixTimeSeconds(0x6789ABCD);

        // Protocols: primary (079A, 1107) then realme-only standard SPP (1101) fallback with a distinct id.
        check("Buds OPPO: two protocols in order with distinct ids and expected service UUIDs",
            OppoBuds.Protocols.Count == 2
            && OppoBuds.Protocols[0].Id != OppoBuds.Protocols[1].Id
            && OppoBuds.Protocols[0].Services is
            [
                var s0, var s1
            ]
            && s0 == new Guid("0000079A-D102-11E1-9B23-00025B00A5A5")
            && s1 == new Guid("00001107-D102-11E1-9B23-00025B00A5A5")
            && OppoBuds.Protocols[1].Services is [var s2]
            && s2 == new Guid("00001101-0000-1000-8000-00805F9B34FB"));

        var primary = OppoBuds.Protocols[0];
        var realmeSpp = OppoBuds.Protocols[1];
        check("Buds OPPO: primary protocol claims OPPO, Enco, OnePlus, 一加, Nord Buds, realme and DIZO",
            primary.Claims("OPPO Enco X4") && primary.Claims("Enco Free4") && primary.Claims("OnePlus Buds Pro 3")
            && primary.Claims("一加 Buds 3") && primary.Claims("Nord Buds 3 Pro")
            && primary.Claims("OnePlus Bullets Wireless Z2 ANC")
            && primary.Claims("realme Buds T310") && primary.Claims("DIZO GoPods"));
        check("Buds OPPO: standard SPP fallback claims only realme and DIZO, never OPPO or OnePlus",
            realmeSpp.Claims("realme Buds Air Pro") && realmeSpp.Claims("DIZO GoPods")
            && !realmeSpp.Claims("OPPO Enco X4") && !realmeSpp.Claims("Enco Buds2 Pro")
            && !realmeSpp.Claims("OnePlus Buds 4") && !realmeSpp.Claims("一加 Buds 3")
            && !realmeSpp.Claims("Nord Buds 3 Pro"));
        check("Buds OPPO: unrelated brands are not claimed by either protocol",
            !primary.Claims("Redmi Buds 5 Pro") && !realmeSpp.Claims("Redmi Buds 5 Pro")
            && !primary.Claims("HUAWEI FreeBuds Pro 3") && !realmeSpp.Claims("HUAWEI FreeBuds Pro 3")
            && !primary.Claims("Sony WH-1000XM5") && !primary.Claims("AirPods Pro")
            && !primary.Claims("Galaxy Buds3 Pro") && !primary.Claims("Nothing Ear")
            && !primary.Claims("vivo TWS 4") && !primary.Claims("Nordic Headset"));
        var forRealme = BudsLinks.For("realme Buds T310");
        check("Buds OPPO: BudsLinks.For places primary OPOv1 before realme standard SPP fallback",
            forRealme.Count >= 2 && forRealme[0].Id == primary.Id && forRealme[1].Id == realmeSpp.Id);

        // Opening sends only the read-only 0x0106 battery query, no subscriptions.
        var enc = new OppoSession(() => fixedTime);
        var expectedOpening = Hex("AA 07 00 00 06 01 F0 00 00");
        check("Buds OPPO: Opening sends only the 0x0106 battery query frame",
            enc.Opening.Count == 1 && Same(enc.Opening[0], expectedOpening)
            && !enc.Done && !enc.Single && enc.Parts.Count == 0);

        // Full read using live OPPO Enco X4 capture (EncoDeck PROTOCOL_FINDINGS.md): left 70% charging, right 70% charging, case 70%.
        var x4Reply = enc.Feed(Hex("AA 0F 00 00 06 81 F0 08 00 00 03 01 C6 02 C6 03 46"));
        check("Buds OPPO: Enco X4 live 0x8106 capture parses left, right, case and completes",
            x4Reply.Count == 0 && enc.Done && !enc.Single
            && enc.Parts is
            [
                { Part: BatteryPart.Left, Percent: 70, Charging: true },
                { Part: BatteryPart.Right, Percent: 70, Charging: true },
                { Part: BatteryPart.Case, Percent: 70, Charging: false }
            ]);

        // Full read using live OnePlus Buds Pro 3 capture (oneplus-buds-pro-3 REPORT.md): 00 03 01 E4 02 E4 03 5A.
        var pro3 = new OppoSession(() => fixedTime);
        var pro3Reply = pro3.Feed(Hex("AA 0F 00 00 06 81 F0 08 00 00 03 01 E4 02 E4 03 5A"));
        check("Buds OPPO: OnePlus Buds Pro 3 live 0x8106 capture parses 100% charging buds and 90% case",
            pro3Reply.Count == 0 && pro3.Done
            && pro3.Parts is
            [
                { Part: BatteryPart.Left, Percent: 100, Charging: true },
                { Part: BatteryPart.Right, Percent: 100, Charging: true },
                { Part: BatteryPart.Case, Percent: 90, Charging: false }
            ]);

        // realme Buds T100 / T110 reply with their own SEQ; realme Buds Air Pro live payload 00 03 01 64 02 64 03 3C.
        var seqless = new OppoSession(() => fixedTime);
        seqless.Feed(Hex("AA 0F 00 00 06 81 01 08 00 00 03 01 64 02 64 03 3C"));
        check("Buds OPPO: 0x8106 with device-chosen SEQ is accepted",
            seqless.Done
            && seqless.Parts is
            [
                { Part: BatteryPart.Left, Percent: 100, Charging: false },
                { Part: BatteryPart.Right, Percent: 100, Charging: false },
                { Part: BatteryPart.Case, Percent: 60, Charging: false }
            ]);

        // Earbud requests 0x0500 (time, with 4 zero bytes as Nord Buds 3 Pro or empty as Buds 4) and 0x051C (host capabilities).
        var requests = new OppoSession(() => fixedTime);
        var timeReplyNord = requests.Feed(Hex("AA 0B 00 00 00 05 07 04 00 00 00 00 00"));
        var timeReplyEmpty = requests.Feed(Hex("AA 07 00 00 00 05 01 00 00"));
        var capReply = requests.Feed(Hex("AA 07 00 00 1C 05 09 00 00"));
        check("Buds OPPO: 0x0500 replies with 0x8500 echoing SEQ and u32 LE Unix time, 0x051C with 0x851C 00 00 00",
            timeReplyNord.Count == 1 && Same(timeReplyNord[0], Hex("AA 0C 00 00 00 85 07 05 00 00 CD AB 89 67"))
            && timeReplyEmpty.Count == 1 && Same(timeReplyEmpty[0], Hex("AA 0C 00 00 00 85 01 05 00 00 CD AB 89 67"))
            && capReply.Count == 1 && Same(capReply[0], Hex("AA 0A 00 00 1C 85 09 03 00 00 00 00"))
            && !requests.Done && requests.Parts.Count == 0);

        // Byte-by-byte fragmented feeding across 0x0500, 0x051C and 0x8106.
        var byteByByte = new OppoSession(() => fixedTime);
        byte[] stream =
        [
            .. Hex("AA 07 00 00 00 05 22 00 00"),
            .. Hex("AA 07 00 00 1C 05 23 00 00"),
            .. Hex("AA 0F 00 00 06 81 F0 08 00 00 03 01 C6 02 C6 03 46")
        ];
        List<byte[]> collectedReplies = [];
        for (int i = 0; i < stream.Length; i++)
        {
            var r = byteByByte.Feed(stream.AsSpan(i, 1));
            collectedReplies.AddRange(r);
        }
        check("Buds OPPO: byte-by-byte feeding produces both replies and completes on 0x8106",
            collectedReplies.Count == 2
            && Same(collectedReplies[0], Hex("AA 0C 00 00 00 85 22 05 00 00 CD AB 89 67"))
            && Same(collectedReplies[1], Hex("AA 0A 00 00 1C 85 23 03 00 00 00 00"))
            && byteByByte.Done
            && byteByByte.Parts is
            [
                { Part: BatteryPart.Left, Percent: 70, Charging: true },
                { Part: BatteryPart.Right, Percent: 70, Charging: true },
                { Part: BatteryPart.Case, Percent: 70, Charging: false }
            ]);

        // Coalesced frames: two frames glued together in a single Feed call.
        var gluedRequests = new OppoSession(() => fixedTime);
        var gluedReplies = gluedRequests.Feed(Hex("AA 07 00 00 00 05 04 00 00 AA 07 00 00 1C 05 05 00 00"));
        check("Buds OPPO: two glued requests return both replies in order",
            gluedReplies.Count == 2
            && Same(gluedReplies[0], Hex("AA 0C 00 00 00 85 04 05 00 00 CD AB 89 67"))
            && Same(gluedReplies[1], Hex("AA 0A 00 00 1C 85 05 03 00 00 00 00"))
            && !gluedRequests.Done);

        var gluedFinish = new OppoSession(() => fixedTime);
        var gluedFinishReplies = gluedFinish.Feed(Hex("AA 07 00 00 00 05 0A 00 00 AA 0D 00 00 06 81 F0 06 00 00 02 01 5A 02 55"));
        check("Buds OPPO: glued 0x0500 + 0x8106 replies to 0x0500 and parses battery",
            gluedFinishReplies.Count == 1
            && Same(gluedFinishReplies[0], Hex("AA 0C 00 00 00 85 0A 05 00 00 CD AB 89 67"))
            && gluedFinish.Done
            && gluedFinish.Parts is
            [
                { Part: BatteryPart.Left, Percent: 90, Charging: false },
                { Part: BatteryPart.Right, Percent: 85, Charging: false }
            ]);

        // Unknown values: level 0 (realme Buds Air7 Pro closed case), 0x80 (level 0 with charging bit), >100, unknown part ids,
        // single earbud out (OnePlus Buds 4), non-zero status, count 0, truncated list.
        var zeroCase = new OppoSession(() => fixedTime);
        zeroCase.Feed(Hex("AA 0F 00 00 06 81 F0 08 00 00 03 01 64 02 5A 03 00"));
        check("Buds OPPO: case level 0 is treated as unknown and omitted",
            zeroCase.Done
            && zeroCase.Parts is
            [
                { Part: BatteryPart.Left, Percent: 100, Charging: false },
                { Part: BatteryPart.Right, Percent: 90, Charging: false }
            ]);

        var zeroChargingAndOutOfRange = new OppoSession(() => fixedTime);
        zeroChargingAndOutOfRange.Feed(Hex("AA 13 00 00 06 81 F0 0C 00 00 05 01 50 02 65 03 80 FF 40 04 32"));
        check("Buds OPPO: level > 100, 0x80 (0% charging) and unknown part ids are treated as unknown",
            zeroChargingAndOutOfRange.Done
            && zeroChargingAndOutOfRange.Parts is
            [
                { Part: BatteryPart.Left, Percent: 80, Charging: false },
                { Part: BatteryPart.Right, Percent: null, Charging: false }
            ]);

        var oneBud = new OppoSession(() => fixedTime);
        oneBud.Feed(Hex("AA 0B 00 00 06 81 F0 04 00 00 01 01 5A"));
        check("Buds OPPO: single bud in 0x8106 lists both buds with missing side null",
            oneBud.Done && !oneBud.Single
            && oneBud.Parts is
            [
                { Part: BatteryPart.Left, Percent: 90, Charging: false },
                { Part: BatteryPart.Right, Percent: null, Charging: false }
            ]);

        var badReplies = new OppoSession(() => fixedTime);
        badReplies.Feed(Hex("AA 0F 00 00 06 81 F0 08 00 01 03 01 64 02 64 03 50")); // status != 0
        badReplies.Feed(Hex("AA 09 00 00 06 81 F0 02 00 00 00")); // count == 0
        badReplies.Feed(Hex("AA 0D 00 00 06 81 F0 06 00 00 03 01 64 02 64")); // count=3 exceeds payload
        badReplies.Feed(Hex("AA 0D 00 00 06 81 F0 06 00 00 02 01 00 03 7F")); // all unknown levels
        check("Buds OPPO: non-zero status, zero count, truncated list and all-unknown values do not complete session",
            !badReplies.Done && badReplies.Parts.Count == 0);

        // Unrelated frames are ignored: 0x8100 capability reply, 0x0204 ANC/wearing/battery pushes, 0x0501, 0x0502.
        var unrelated = new OppoSession(() => fixedTime);
        var ignored1 = unrelated.Feed(Hex("AA 10 00 00 00 81 01 09 00 00 FF 77 5A EA 67 0E 20 07"));
        var ignored2 = unrelated.Feed(Hex("AA 0C 00 00 04 02 FF 05 00 03 01 01 08 00")); // ANC push (Buds 4 capture)
        var ignored3 = unrelated.Feed(Hex("AA 0F 00 00 04 02 FF 08 00 01 03 01 64 02 64 03 14")); // 0x0204 battery push
        var ignored4 = unrelated.Feed(Hex("AA 07 00 00 01 05 02 00 00 AA 08 00 00 02 05 03 01 00 06")); // 0x0501 + 0x0502
        check("Buds OPPO: unrelated replies, pushes and 0x0501/0x0502 are ignored without replies",
            ignored1.Count == 0 && ignored2.Count == 0 && ignored3.Count == 0 && ignored4.Count == 0
            && !unrelated.Done && unrelated.Parts.Count == 0);

        // Link-layer slicing (CTRL 01 / 02 / 03 with FSN), plus orphan middle/last slices ignored.
        var sliced = new OppoSession(() => fixedTime);
        sliced.Feed(Hex("AA 06 02 00 00 11 22 33")); // orphan middle slice
        sliced.Feed(Hex("AA 06 03 00 01 44 55 66")); // orphan last slice
        sliced.Feed(Hex("AA 08 01 00 00 06 81 F0 08 00")); // first slice: CMD + SEQ + PLEN
        sliced.Feed(Hex("AA 07 02 00 01 00 03 01 C6")); // middle slice
        sliced.Feed(Hex("AA 07 03 00 02 02 C6 03 46")); // last slice
        check("Buds OPPO: link-layer sliced 0x8106 is reassembled and orphan slices are dropped",
            sliced.Done
            && sliced.Parts is
            [
                { Part: BatteryPart.Left, Percent: 70, Charging: true },
                { Part: BatteryPart.Right, Percent: 70, Charging: true },
                { Part: BatteryPart.Case, Percent: 70, Charging: false }
            ]);

        // Two-byte LEB128 frame length (124-byte payload => TotalLen = 131 = 0x83 0x01) followed by 0x8106.
        var longFrame = new byte[1 + 2 + 7 + 124];
        longFrame[0] = 0xAA;
        longFrame[1] = 0x83;
        longFrame[2] = 0x01;
        longFrame[5] = 0x00;
        longFrame[6] = 0x81; // 0x8100 unrelated long reply
        longFrame[7] = 0x01;
        longFrame[8] = 124;
        longFrame[9] = 0x00;
        var leb128 = new OppoSession(() => fixedTime);
        leb128.Feed([.. longFrame, .. Hex("AA 0F 00 00 06 81 F0 08 00 00 03 01 50 02 55 03 60")]);
        check("Buds OPPO: 2-byte LEB128 unrelated frame is skipped before 0x8106",
            leb128.Done
            && leb128.Parts is
            [
                { Part: BatteryPart.Left, Percent: 80, Charging: false },
                { Part: BatteryPart.Right, Percent: 85, Charging: false },
                { Part: BatteryPart.Case, Percent: 96, Charging: false }
            ]);

        // Noise / bogus 0xAA resync and CTRL high bits (0x08) with 2 trailing bytes after payload.
        var resync = new OppoSession(() => fixedTime);
        resync.Feed(Hex("11 22 AA FF FF FF AA 50 01 02 AA 20 00 00 06 81 F0 FF 00 AA 11 08 00 06 81 F0 08 00 00 03 01 5A 02 50 03 46 BE EF"));
        check("Buds OPPO: resyncs past noise/bogus 0xAA and accepts CTRL 0x08 with trailing bytes",
            resync.Done
            && resync.Parts is
            [
                { Part: BatteryPart.Left, Percent: 90, Charging: false },
                { Part: BatteryPart.Right, Percent: 80, Charging: false },
                { Part: BatteryPart.Case, Percent: 70, Charging: false }
            ]);

        // System clock factory via Protocols[0].Start() answers 0x0500 with a valid current Unix timestamp.
        var before = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var liveSession = primary.Start();
        var liveTimeReplies = liveSession.Feed(Hex("AA 07 00 00 00 05 0B 00 00"));
        var after = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        uint echoedUnix = liveTimeReplies.Count == 1 && liveTimeReplies[0].Length == 14
            ? BitConverter.ToUInt32(liveTimeReplies[0], 10)
            : 0;
        check("Buds OPPO: protocol Start uses system clock for 0x0500 reply",
            liveTimeReplies.Count == 1 && liveTimeReplies[0].Length == 14
            && liveTimeReplies[0][6] == 0x0B && liveTimeReplies[0][9] == 0x00
            && echoedUnix >= before && echoedUnix <= after);
    }
}
