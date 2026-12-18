using BrimDeck.Core;

// The earbuds advertisements of Xiaomi, OPPO and OnePlus (BudsAdvert), checked against the captures of the sources it names.
static class BudsAdvertTests
{
    private static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", ""));

    public static void Run(Action<string, bool> check)
    {
        // Redmi Buds 4, buds-sniffer's capture: left 100 % charging, right 70 % charging, the case 44 %; the address 7C:C9:5E:25:81:D8.
        var v1 = BudsAdvert.XiaomiManufacturer(Hex("16 01 15 0D 4E E4 C6 2C 4B 0A 5F C9 7C 5E D8 81 25 00 C9 7C 5E D8 81 25"));
        check("Buds advert: Xiaomi's first generation reads both buds, the case and the address",
            v1 is { Brand: BudsBrand.Xiaomi, Addresses: ["7CC95E2581D8"] }
            && v1.Parts is [{ Part: BatteryPart.Left, Percent: 100, Charging: true }, { Part: BatteryPart.Right, Percent: 70, Charging: true }, { Part: BatteryPart.Case, Percent: 44, Charging: false }]);
        check("Buds advert: Xiaomi's first generation needs its length byte and version",
            BudsAdvert.XiaomiManufacturer(Hex("16 02 15 0D 4E E4 C6 2C 4B 0A 5F C9 7C 5E D8 81 25 00 C9 7C 5E D8 81 25")) is null
            && BudsAdvert.XiaomiManufacturer(Hex("17 01 15 0D 4E E4 C6 2C 4B 0A 5F C9 7C 5E D8 81 25 00 C9 7C 5E D8 81 25")) is null
            && BudsAdvert.XiaomiManufacturer(Hex("05 01 15 0D 4E E4 C6")) is null);
        // The case reads 0 with the lid closed: not a level.
        var closed = BudsAdvert.XiaomiManufacturer(Hex("16 01 15 0D 4E 5A 5A 00 4B 0A 5F C9 7C 5E D8 81 25 00 C9 7C 5E D8 81 25"));
        check("Buds advert: Xiaomi's case at 0 is left out",
            closed?.Parts is [{ Part: BatteryPart.Left, Percent: 90 }, { Part: BatteryPart.Right, Percent: 90 }]);

        // The second generation: the right bud first (p[12]), then the left (p[13]), then the case; 0xFF not known.
        var v2 = BudsAdvert.XiaomiServiceData(Hex("01 01 05 00 00 00 00 00 00 00 00 00 55 D0 FF"));
        check("Buds advert: Xiaomi's second generation reads right before left, without the unknown case",
            v2 is { Brand: BudsBrand.Xiaomi, Addresses: [] }
            && v2.Parts is [{ Part: BatteryPart.Left, Percent: 80, Charging: true }, { Part: BatteryPart.Right, Percent: 85, Charging: false }]);
        var oneBud = BudsAdvert.XiaomiServiceData(Hex("01 01 05 00 00 00 00 00 00 00 00 00 FF 3C 64"));
        check("Buds advert: a bud not known stays listed without a level",
            oneBud?.Parts is [{ Part: BatteryPart.Left, Percent: 60 }, { Part: BatteryPart.Right, Percent: null }, { Part: BatteryPart.Case, Percent: 100 }]);
        check("Buds advert: Xiaomi's second generation needs version 1 and fifteen bytes",
            BudsAdvert.XiaomiServiceData(Hex("02 01 05 00 00 00 00 00 00 00 00 00 55 D0 FF")) is null
            && BudsAdvert.XiaomiServiceData(Hex("01 01 05 00 00 00 00 00 00 00 00 00 55 D0")) is null
            && BudsAdvert.XiaomiServiceData(Hex("01 01 05 00 00 00 00 00 00 00 00 00 FF FF FF")) is null);

        // OnePlus Buds 3, MacMelody's capture (address masked there; any here): product 063C14, flags 0x907F, both buds 90 %,
        // the case not known with both buds worn; the colour byte and one byte more follow.
        var oppo = BudsAdvert.OppoManufacturer(Hex("14 3C 06 7F 90 03 98 04 D8 81 25 5E C9 7C 1F B5 B5 00 03 00"));
        check("Buds advert: OPPO's reads both buds and the reversed address, the case left out when not known",
            oppo is { Brand: BudsBrand.Oppo, Addresses: ["7CC95E2581D8"] }
            && oppo.Parts is [{ Part: BatteryPart.Left, Percent: 90, Charging: false }, { Part: BatteryPart.Right, Percent: 90, Charging: false }]);
        // No pairing state, address or status: the levels come right after the marker; the case 60 %.
        var bare = BudsAdvert.OppoManufacturer(Hex("14 3C 06 11 00 01 98 A1 9F 79"));
        check("Buds advert: OPPO's fields are found by the flags",
            bare is { Addresses: [] } && bare.Parts is [{ Part: BatteryPart.Left, Percent: 80 }, { Part: BatteryPart.Right, Percent: 79 }, { Part: BatteryPart.Case, Percent: 60 }]);
        check("Buds advert: OPPO's needs the pop-up flag, the 0x98 marker and the battery flag",
            BudsAdvert.OppoManufacturer(Hex("14 3C 06 10 00 01 98 A1 9F 79")) is null
            && BudsAdvert.OppoManufacturer(Hex("14 3C 06 11 00 01 97 A1 9F 79")) is null
            && BudsAdvert.OppoManufacturer(Hex("14 3C 06 01 00 01 98 A1 9F 79")) is null
            && BudsAdvert.OppoManufacturer(Hex("14 3C 06 15 00 01 98 D8 81 25")) is null);

        check("Buds advert: the brand is told by the name",
            BudsAdvert.Brand("Redmi Buds 5 Pro") == BudsBrand.Xiaomi && BudsAdvert.Brand("Xiaomi Buds 4 Pro") == BudsBrand.Xiaomi
            && BudsAdvert.Brand("小米真无线降噪耳机 3") == BudsBrand.Xiaomi && BudsAdvert.Brand("OPPO Enco X4") == BudsBrand.Oppo
            && BudsAdvert.Brand("OnePlus Buds 3") == BudsBrand.Oppo && BudsAdvert.Brand("AirPods Pro") is null
            && BudsAdvert.Brand("HUAWEI FreeBuds Pro 3") is null && BudsAdvert.Brand(null) is null);

        // Each bud may send its own advertisement with the other's level unknown: the latest level of each part counts, and a
        // part not heard within the freshness window leaves.
        var now = DateTimeOffset.UtcNow;
        var fresh = TimeSpan.FromSeconds(30);
        IReadOnlyList<PartBattery> leftOnly = [new(BatteryPart.Left, 70, false), new(BatteryPart.Right, null, false)];
        IReadOnlyList<PartBattery> rightOnly = [new(BatteryPart.Left, null, false), new(BatteryPart.Right, 65, true), new(BatteryPart.Case, 40, false)];
        IReadOnlyList<PartBattery> leftLater = [new(BatteryPart.Left, 60, false), new(BatteryPart.Right, null, false)];
        check("Buds advert: the buds' own advertisements are put together",
            BudsAdvert.Merge([(now.AddSeconds(-5), leftOnly), (now.AddSeconds(-3), rightOnly), (now.AddSeconds(-1), leftLater)], now, fresh)
                is [{ Part: BatteryPart.Left, Percent: 60 }, { Part: BatteryPart.Right, Percent: 65, Charging: true }, { Part: BatteryPart.Case, Percent: 40 }]);
        check("Buds advert: a part not heard lately leaves",
            BudsAdvert.Merge([(now.AddSeconds(-40), rightOnly), (now.AddSeconds(-1), leftOnly)], now, fresh)
                is [{ Part: BatteryPart.Left, Percent: 70 }, { Part: BatteryPart.Right, Percent: null }]
            && BudsAdvert.Merge([(now.AddSeconds(-40), rightOnly)], now, fresh) is []);
    }
}
