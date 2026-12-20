using BrimDeck.Core;

// Samsung Galaxy Buds' control channel (SamsungBuds), fed the status frames GalaxyBudsClient keeps as captured test data
// (GalaxyBudsClient.Tests/TestData/ExtendedStatusUpdate: the bytes the earbuds sent).
static class BudsSamsungTests
{
    private static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", ""));

    // Buds2 Pro, status revision 13: both buds 100 % in the case, the case 88 %.
    private const string Buds2Pro = "fd 31 00 61 0d 04 64 64 01 00 33 58 00 01 bf 22 00 01 46 01 46 01 00 00 03 35 00 03 00 10 01 01 01 01 32 03 01 01 01 00 0c ae 01 00 03 00 01 00 01 01 b6 37 dd";
    // Buds+, revision 13: left 87 %, right 84 %, both worn, the case 101 (not known).
    private const string BudsPlus = "fd 1b 10 61 0d 00 57 54 01 00 11 65 00 00 00 03 00 22 01 04 01 04 01 00 00 00 03 00 1e 55 dd";
    // Buds4 Pro, revision 4: left 70 %, right 89 %, both worn, the case 0 (the buds out of it).
    private const string Buds4Pro = "fd 41 10 61 04 0d 46 59 01 01 11 00 00 00 ff 22 01 00 67 01 67 01 07 00 04 9a 00 02 04 10 00 00 00 00 11 02 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 01 01 00 00 00 ff 01 01 00 00 00 0c 00 01 38 25 dd";
    // The first Galaxy Buds, revision 3: left 70 %, right 95 %, no case.
    private const string FirstBuds = "fe 01 12 61 03 00 46 5f 01 00 00 00 00 02 01 07 00 22 01 a5 75 ee";

    private static IBudsSession Start(string id) => SamsungBuds.Protocols.Single(protocol => protocol.Id == id).Start();

    public static void Run(Action<string, bool> check)
    {
        check("Samsung CRC: XMODEM, as the captured frames carry it",
            SamsungBuds.Crc(Hex("61 0d 04 64 64 01 00 33 58 00 01 bf 22 00 01 46 01 46 01 00 00 03 35 00 03 00 10 01 01 01 01 32 03 01 01 01 00 0c ae 01 00 03 00 01 00 01 01")) == 0x37B6
            && SamsungBuds.Crc("123456789"u8) == 0x31C3);

        var session = Start("samsung");
        var sent = session.Feed(Hex(Buds2Pro));
        check("Samsung: nothing is sent, on opening or after a frame", session.Opening.Count == 0 && sent.Count == 0);
        check("Samsung: the extended status gives both buds and the case, without charging",
            session.Done && !session.Single
            && session.Parts is [{ Part: BatteryPart.Left, Percent: 100, Charging: false }, { Part: BatteryPart.Right, Percent: 100, Charging: false }, { Part: BatteryPart.Case, Percent: 88, Charging: false }]);

        session = Start("samsung");
        foreach (var b in Hex(Buds2Pro)) session.Feed([b]);
        check("Samsung: a frame fed byte by byte reads the same",
            session.Done && session.Parts is [{ Percent: 100 }, { Percent: 100 }, { Part: BatteryPart.Case, Percent: 88 }]);

        session = Start("samsung-spp");
        session.Feed(Hex(BudsPlus));
        check("Samsung: a case at 101 is not known and left out",
            session.Done && session.Parts is [{ Part: BatteryPart.Left, Percent: 87 }, { Part: BatteryPart.Right, Percent: 84 }]);

        session = Start("samsung");
        session.Feed(Hex(Buds4Pro));
        check("Samsung: a case at 0 is left out", session.Done && session.Parts is [{ Percent: 70 }, { Percent: 89 }]);

        session = Start("samsung-first");
        session.Feed(Hex(FirstBuds));
        check("Samsung: the first Buds' framing reads both buds and no case",
            session.Done && session.Parts is [{ Part: BatteryPart.Left, Percent: 70 }, { Part: BatteryPart.Right, Percent: 95 }]);

        // Noise before the frame, and a frame of another message (id 0x99) with a good CRC first.
        var other = Frame(0x99, Hex("01 02 03"));
        session = Start("samsung");
        session.Feed([0x00, 0xDD, 0xFD, .. other, .. Hex(Buds2Pro)]);
        check("Samsung: noise and other messages are passed over", session.Done && session.Parts is [{ Percent: 100 }, { Percent: 100 }, { Percent: 88 }]);

        session = Start("samsung");
        session.Feed(other);
        check("Samsung: another message alone reads nothing", !session.Done && session.Parts.Count == 0);

        var broken = Hex(Buds2Pro);
        broken[8] ^= 0x01;
        session = Start("samsung");
        session.Feed(broken);
        check("Samsung: a frame with a bad CRC is not read", !session.Done && session.Parts.Count == 0);

        // A fragment (header bit 0x2000) with a good CRC: firmware data, never a status.
        var fragment = Frame(0x61, Hex("0d 04 64 64 01 00 33 58"), fragmentBit: true);
        session = Start("samsung");
        session.Feed(fragment);
        check("Samsung: a fragment is not read as a status", !session.Done);

        // A status update (0x60) and an extended one stuck together: the first read ends the session.
        var status = Frame(0x60, Hex("0d 32 3c 01 00 11 4b 00"));
        session = Start("samsung");
        session.Feed([.. status, .. Hex(Buds2Pro)]);
        check("Samsung: the status update reads left, right and case at 1, 2 and 6",
            session.Done && session.Parts is [{ Percent: 50 }, { Percent: 60 }, { Part: BatteryPart.Case, Percent: 75 }]);

        session = Start("samsung");
        session.Feed(Frame(0x61, Hex("0d 04 00 00 01 00 33 00")));
        check("Samsung: all levels 0 reads nothing", !session.Done && session.Parts.Count == 0);

        session = Start("samsung");
        session.Feed(Frame(0x61, Hex("0d 04 00 46 01 00 11 00")));
        check("Samsung: a bud at 0 stays listed without a level",
            session.Done && session.Parts is [{ Part: BatteryPart.Left, Percent: null }, { Part: BatteryPart.Right, Percent: 70 }]);

        bool Claims(string id, string name) => SamsungBuds.Protocols.Single(protocol => protocol.Id == id).Claims(name);
        check("Samsung: names claimed",
            Claims("samsung", "Galaxy Buds2 Pro (3CB0)") && Claims("samsung", "Buds2 Pro de ana") && Claims("samsung", "Galaxy Buds3 Pro")
            && Claims("samsung", "Galaxy Buds FE") && Claims("samsung-spp", "Galaxy Buds+ (A1B2)") && Claims("samsung-spp", "Galaxy Buds Live (1F2E)")
            && Claims("samsung-spp", "Galaxy Buds Pro (77AA)") && Claims("samsung-first", "Galaxy Buds (1234)"));
        check("Samsung: other names not claimed",
            !Claims("samsung", "OnePlus Buds 3") && !Claims("samsung", "Redmi Buds 5 Pro") && !Claims("samsung", "Pixel Buds Pro 2")
            && !Claims("samsung-spp", "Galaxy Buds2 Pro (3CB0)") && !Claims("samsung-spp", "CMF Buds Pro 2") && !Claims("samsung-spp", "OnePlus Buds Pro 2")
            && !Claims("samsung-first", "Galaxy Buds2 (1234)") && !Claims("samsung-first", "Galaxy Buds+ (1234)"));
        check("Samsung: each protocol speaks on its own service",
            SamsungBuds.Protocols.Select(protocol => protocol.Services.Single()).SequenceEqual([SamsungBuds.Buds2Service, SamsungBuds.StandardSpp, SamsungBuds.FirstBudsService]));
    }

    // A Buds+-style frame with a good CRC.
    private static byte[] Frame(byte id, byte[] payload, bool fragmentBit = false)
    {
        byte[] body = [id, .. payload];
        int size = body.Length + 2, header = size | (fragmentBit ? 0x2000 : 0);
        ushort crc = SamsungBuds.Crc(body);
        return [0xFD, (byte)header, (byte)(header >> 8), .. body, (byte)crc, (byte)(crc >> 8), 0xDD];
    }
}
