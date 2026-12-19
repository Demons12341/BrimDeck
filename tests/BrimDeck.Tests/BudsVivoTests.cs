using BrimDeck.Core;

static class BudsVivoTests
{
    private static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", ""));

    public static void Run(Action<string, bool> check)
    {
        var protocol = VivoBuds.Protocols.Single();
        check("vivo: private RFCOMM service only", protocol.Services is [var service]
            && service == new Guid("00000837-D102-11E1-9B23-00025B00A5A5"));
        foreach (string name in new[] { "vivo TWS 3e", "VIVO TWS 4 Hi-Fi", "vivo TWS Air3 Pro 长续航", "vivo TWS Neo",
            "iQOO TWS Air3 Pro", "iqoo tws 1i", "iQOO TWS 5e" })
            check($"vivo: recognizes {name}", protocol.Claims(name));
        foreach (string name in new[] { "vivo Headphones", "iQOO Headphones", "vivo X100", "TWS 4", "Other vivo TWS 4",
            "iQOO TWS 3e", "vivo TWS 50", "vivo TWS" })
            check($"vivo: leaves {name} alone", !protocol.Claims(name));

        var buds = protocol.Start();
        check("vivo: only the version 4 battery query, no handshake or registration", !buds.Done && !buds.Single
            && buds.Parts.Count == 0 && buds.Opening is [var request] && request.SequenceEqual(Hex("FF 04 00 00 00 1B 02 07")));
        // ex1side/vivo-tws, reports.rs, with the RFCOMM header.
        var reply = Hex("FF 04 00 05 00 1B 82 07 00 50 50 64 06");
        check("vivo: right and case charging, no acknowledgement", buds.Feed(reply).Count == 0 && buds.Done
            && buds.Parts is [{ Part: BatteryPart.Left, Percent: 80, Charging: false }, { Part: BatteryPart.Right, Percent: 80, Charging: true },
                { Part: BatteryPart.Case, Percent: 100, Charging: true }]);
        var split = protocol.Start();
        bool quiet = true;
        foreach (byte b in reply) quiet &= !split.Done && split.Parts.Count == 0 && split.Feed([b]).Count == 0;
        check("vivo: byte by byte", quiet && split.Done && split.Parts.SequenceEqual(buds.Parts));

        // VivoPopup test_popup.py: a v3 noise report followed by a short battery reply.
        var shortReply = protocol.Start();
        check("vivo: skips v3, reads a short report without charging flags",
            shortReply.Feed(Hex("FF 03 00 02 00 1B 82 30 00 00 FF 04 00 04 00 1B 82 07 00 40 3F FF")).Count == 0
            && shortReply.Done && shortReply.Parts is [{ Percent: 64, Charging: false }, { Percent: 63, Charging: false }]);

        var filtered = protocol.Start();
        check("vivo: wrong vendor, command, version, failure, short payload and unknown levels do not finish a session",
            filtered.Feed(Hex("FF 04 00 05 00 0A 82 07 00 50 50 64 06 FF 04 00 05 00 1B 82 0D 00 50 50 64 06 "
                + "FF 03 00 05 00 1B 82 07 00 50 50 64 06 FF 04 00 05 00 1B 82 07 01 50 50 64 06 "
                + "FF 04 00 03 00 1B 82 07 00 50 50 FF 04 00 05 00 1B 82 07 00 FF 65 FE 07")).Count == 0
            && !filtered.Done && filtered.Parts.Count == 0);
        // EncoDeck VivoCodecTests payload, with an XOR trailer.
        check("vivo: zero and FF are distinct, and a later frame cannot replace the first reading",
            filtered.Feed([.. Hex("FF 04 01 05 00 1B 82 07 00 00 FF 50 05 CB"), .. reply]).Count == 0 && filtered.Done
            && filtered.Parts is [{ Percent: 0, Charging: true }, { Percent: null, Charging: false }, { Percent: 80, Charging: true }]);

        var extended = protocol.Start();
        var longReply = Hex("FF 04 03 00 05 00 1B 82 07 00 50 50 64 06 01");
        check("vivo: discards a bad checksum and waits for the next frame's trailer",
            extended.Feed([.. longReply[..^1], 0, .. longReply[..^1]]).Count == 0 && !extended.Done && extended.Parts.Count == 0);
        check("vivo: extended length and valid XOR", extended.Feed([1]).Count == 0 && extended.Done && extended.Parts.SequenceEqual(buds.Parts));
        var other = protocol.Start();
        check("vivo: an unrelated 256-byte payload can contain bytes resembling a battery frame",
            other.Feed([.. Hex("FF 03 02 01 00 00 1B 82 24"), .. reply, .. new byte[256 - reply.Length]]).Count == 0
            && !other.Done && other.Parts.Count == 0 && other.Feed(reply).Count == 0 && other.Done && other.Parts.SequenceEqual(buds.Parts));
    }
}
