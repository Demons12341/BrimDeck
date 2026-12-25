using BrimDeck.Core;

// Core vendor protocols: Logitech HID++ & Centurion, Razer (+ Viper V4 Pro & Unlisted guard), Dongles (Compx/CompxSplit/F83/LAMZU/
// BitMouse/ATK NANO/VGN/Endgame/VAXEE/Nordic/Inphic/AJAZZ/LINGBAO/NZXT/StatusBlock/VGN N87), ASUS & ROG Omni, SteelSeries mice,
// Pushed reports (Beken/Delux/Rapoo/SteamPuck/JBL/Pulse3D/CloudFlight2), Corsair & Void, Classic Headsets (SteelSeries/HyperX),
// PlayStation controllers, standard HID battery usages, and Apple (AirPods + Magic).
static class DeviceProtocolTests
{
    public static void Run(Action<string, bool> check)
    {
        Logitech(check);
        RazerReports(check);
        DongleFrames(check);
        AsusAndSteelSeries(check);
        Pushed(check);
        Corsairs(check);
        HeadsetReplies(check);
        ControllersAndUsages(check);
        Apple(check);
    }

    private static byte[] Bytes(string hex) => Convert.FromHexString(hex.Replace(" ", ""));
    private static byte[] Pad(int length, params byte[] head) { var frame = new byte[length]; head.CopyTo(frame, 0); return frame; }
    private static byte[] Long(byte device, byte feature, int function, params byte[] parameters)
    {
        var report = new byte[20];
        report[0] = 0x11; report[1] = device; report[2] = feature; report[3] = (byte)((function << 4) | Hidpp.SoftwareId);
        parameters.CopyTo(report, 4);
        return report;
    }

    private static void Logitech(Action<string, bool> check)
    {
        check("HID++ framing: long request, reply matching, 2.0/1.0/ping errors, receiver indices and device kinds",
            Hidpp.Request(1, 0x00, 1, 0, 0, 0x5A).SequenceEqual(new byte[] { 0x11, 1, 0, 0x1E, 0, 0, 0x5A, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 })
            && Hidpp.Match(Long(1, 0x08, 1, 55, 4, 1), 1, 0x08, 1).Reply is [55, 4, 1, ..]
            && Hidpp.Match(Long(2, 0x08, 1, 55), 1, 0x08, 1) == (null, null)
            && Hidpp.Match(Long(1, 0x08, 0, 55), 1, 0x08, 1) == (null, null)
            && Hidpp.Match([0x11, 1, 0x08, 0x00, 50, 0, 0], 1, 0x08, 0) == (null, null)
            && Hidpp.Match([0x11, 1, 0xFF, 0x08, 0x1E, 0x05, 0, 0], 1, 0x08, 1).Error == 0x05
            && Hidpp.Match([0x10, 1, 0x8F, 0x00, 0x1E, 0x01, 0], 1, 0x00, 1).Error == Hidpp.InvalidSubId
            && Hidpp.Match(Bytes("10 03 8F 00 1E 08 00"), 3, 0x00, 1) is { Error: Hidpp.UnknownDevice }
            && Hidpp.Match(Pad(20, 0x11, 0x03, 0xFF, 0x00, 0x1E, 0x04), 3, 0x00, 1) is { Error: Hidpp.ConnectFail }
            && Hidpp.Ping(0x08) == Hidpp.PingError.Empty && Hidpp.Ping(0x09) == Hidpp.PingError.Off && Hidpp.Ping(0x04) == Hidpp.PingError.Off
            && Hidpp.Ping(0x01) == Hidpp.PingError.Legacy && Hidpp.Ping(0x05) == Hidpp.PingError.Other
            && Hidpp.Indices(Hidpp.IsReceiver(0xC52B, "USB Receiver")).Count == 6
            && Hidpp.Indices(Hidpp.IsReceiver(0xC08B, "G502 HERO")).SequenceEqual(new byte[] { 0xFF })
            && Hidpp.IsReceiver(0xC548, "") && Hidpp.IsReceiver(0x1234, "LIGHTSPEED Receiver")
            && Hidpp.Kind(0) == DeviceKind.Keyboard && Hidpp.Kind(3) == DeviceKind.Mouse && Hidpp.Kind(8) == DeviceKind.Headphones && Hidpp.Kind(7) == DeviceKind.Other
            && Hidpp.HeadsetName(0x0AC4) == "Logitech G535" && Hidpp.HeadsetName(0xC52B) is null);

        check("HID++ 0x1004 & 0x1000: exact percentages, step flags, charging status (1..3 unified, 1..4 status), and out-of-range/invalid flags rejected",
            Hidpp.Unified([55, 4, 1, 0]) == new BatteryRead(55, true) && Hidpp.Unified([1, 0, 0]) == new BatteryRead(1)
            && Hidpp.Unified([100, 0, 0]) == new BatteryRead(100) && Hidpp.Unified([101, 8, 0]) is null
            && Hidpp.Unified([0, 8, 3, 0]) == new BatteryRead(90, true, BatteryAccuracy.Steps)
            && Hidpp.Unified([0, 4, 0]) == new BatteryRead(50, false, BatteryAccuracy.Steps)
            && Hidpp.Unified([0, 2, 0]) == new BatteryRead(20, false, BatteryAccuracy.Steps)
            && Hidpp.Unified([0, 1, 0]) == new BatteryRead(5, false, BatteryAccuracy.Steps)
            && Hidpp.Unified([0, 0, 0]) is null && Hidpp.Unified([0, 0x0C, 0]) is null && Hidpp.Unified([0, 0x10, 0]) is null
            && new byte[] { 1, 2, 3 }.All(s => Hidpp.Unified([60, 0, s]) is { Charging: true })
            && Hidpp.Unified([60, 0, 4]) is { Charging: false }
            && new byte[] { 1, 2, 3, 4 }.All(s => Hidpp.Status([40, 0, s]) is { Charging: true })
            && Hidpp.Unified([60, 0, 5]) is { Charging: false } && Hidpp.Status([70, 50, 0]) == new BatteryRead(70)
            && Hidpp.Status([95, 0, 3]) == new BatteryRead(100, true) && Hidpp.Status([0, 0, 3]) == new BatteryRead(100, true) && Hidpp.Status([0, 0, 1]) is null && Hidpp.Status([101, 0, 0]) is null);

        byte[] plugged = [0x11, 0x01, 0x06, 0x00, 0x5A, 0x08, 0x01, 0x01, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        check("HID++ events, 0x41 connection notices, receiver flags and GATT BatteryService charging",
            Hidpp.Event(plugged) is { Device: 1, Feature: 6, Event: 0 } e && Hidpp.Unified(e.Parameters) == new BatteryRead(90, true)
            && Hidpp.Event([0x11, 0x01, 0x06, 0x1E, 0x5A, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]) is null
            && Hidpp.Event([0x10, 0x01, 0x06, 0x00, 0, 0, 0]) is null && Hidpp.Event([0x11, 0x01, 0x41, 0x00, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]) is null
            && Hidpp.Connection([0x10, 0x02, 0x41, 0x04, 0x01, 0x47, 0x40]) == (2, true)
            && Hidpp.Connection([0x10, 0x02, 0x41, 0x04, 0x41, 0x47, 0x40]) == (2, false)
            && Hidpp.Flags([0x10, 0xFF, 0x81, 0x00, 0x00, 0x01, 0x00]) is [0, 1, 0] && Hidpp.Flags([0x10, 0x01, 0x81, 0x00, 0, 1, 0]) is null
            && Hidpp.RegisterWrite(0xFF, Hidpp.NotificationFlags, 0x10, 0x01, 0x00).SequenceEqual(new byte[] { 0x10, 0xFF, 0x80, 0x00, 0x10, 0x01, 0x00 })
            && BatteryService.Charging([0x00, 0x20, 0x00]) == true && BatteryService.Charging([0x00, 0x40, 0x00]) == false
            && BatteryService.Charging([0x00, 0x02, 0x00]) == true && BatteryService.Charging([0x00, 0x00, 0x00]) is null && BatteryService.Charging([0x00]) is null);

        check("HID++ 0x1001 voltage, 0x1F20 ADC (incl. G535 curve), and HID++ 1.0 registers 0x0D/0x07",
            Hidpp.Voltage([0x09, 0xC3, 0x00]) is null && Hidpp.Voltage([0x09, 0xC4, 0x00]) == new BatteryRead(0, false, BatteryAccuracy.Voltage)
            && Hidpp.Voltage([0x0F, 0x50, 0x00]) == new BatteryRead(70, false, BatteryAccuracy.Voltage)
            && Hidpp.Voltage([0x10, 0x5A, 0x80]) == new BatteryRead(100, true, BatteryAccuracy.Voltage)
            && Hidpp.VoltageToPercent(4300) == 100 && Hidpp.VoltageToPercent(3400) == 0 && Hidpp.VoltageToPercent(3811) == 50
            && Hidpp.Adc([0x0F, 0xA0, 0x07]) == new BatteryRead(81, true, BatteryAccuracy.Voltage)
            && Hidpp.Adc([0x0F, 0xA0, 0x01]) == new BatteryRead(81, false, BatteryAccuracy.Voltage)
            && Hidpp.Adc([0x09, 0xC3, 0x03]) is null && Hidpp.Adc([0, 0, 0]) is null && Hidpp.Adc([0x0F, 0xA0, 0x02]) is null
            && Hidpp.Adc([0x0E, 0xB6, 0x01], g535: true) is { Percent: 30 } && Hidpp.Adc([0x0E, 0xB6, 0x01]) is { Percent: not 30 } && Hidpp.G535Percent(4200) == 100
            && Hidpp.Mileage([80, 0, 0x50]) == new BatteryRead(80, true) && Hidpp.Mileage([100, 0, 0x9A]) == new BatteryRead(100, true)
            && Hidpp.Mileage([50, 0, 0x40]) == new BatteryRead(50) && Hidpp.Mileage([0, 0, 0x50]) is null && Hidpp.Mileage([101, 0, 0x30]) is null
            && Hidpp.Level([7, 0]) == new BatteryRead(90, false, BatteryAccuracy.Steps) && Hidpp.Level([3, 0x22]) == new BatteryRead(20, true, BatteryAccuracy.Steps)
            && Hidpp.Level([5, 0x20]) is { Charging: false } && Hidpp.Level([4, 0x21]) == new BatteryRead(20, true, BatteryAccuracy.Steps)
            && Hidpp.Level([6, 0x24]) == new BatteryRead(50, true, BatteryAccuracy.Steps) && Hidpp.Level([2, 0x23]) == new BatteryRead(5, false, BatteryAccuracy.Steps)
            && Hidpp.Level([0, 0]) is null && Hidpp.Level([8, 0]) is null
            && Hidpp.RegisterRequest(2, 0x0D).SequenceEqual(new byte[] { 0x10, 2, 0x81, 0x0D, 0, 0, 0 }));

        var long11 = new HashSet<byte> { 0x10, 0x11 };
        var centurion = BrandFamilyTests.Shape(0x046D, 0x0AF7, 0xFFA0, 1, outputIds: [0x51]);
        check("Logitech headsets: 0xFF43/0x0202 long HID++, G535 consumer 0x000C exception alone, and PRO X 2 Centurion protocol",
            Hidpp.HeadsetCollection(0x0A87, 0xFF43, 0x0202, 20, long11) && Hidpp.HeadsetCollection(0x0A87, 0x43FF, 0x0202, 20, new HashSet<byte> { 0x11 })
            && !Hidpp.HeadsetCollection(0x0A87, 0xFF43, 0x0202, 20, new HashSet<byte> { 0x10 }) && !Hidpp.HeadsetCollection(0x0A87, 0x000C, 0x0001, 20, long11)
            && Hidpp.HeadsetCollection(Hidpp.G535, 0x000C, 0x0001, 20, long11) && !Hidpp.HeadsetCollection(Hidpp.G535, 0xFF43, 0x0202, 20, long11)
            && !Hidpp.HeadsetCollection(Hidpp.G535, 0x000C, 0x0001, 7, long11) && !Hidpp.HeadsetCollection(Hidpp.G535, 0x000C, 0x0002, 20, long11)
            && Hidpp.Request(0xFF, 0x00, 0, Hidpp.FeatureParameters(Hidpp.AdcMeasurement)).SequenceEqual(Pad(20, 0x11, 0xFF, 0x00, 0x0E, 0x1F, 0x20))
            && BrandFamilies.Find(centurion) is { Family.Brand: "Logitech Centurion", Ways.Count: 1 }
            && BrandFamilies.Find(centurion with { Product = 0x0AF8 }) is null && BrandFamilies.Find(centurion with { UsagePage = 0xA0FF }) is null
            && LogitechCenturion.Request().Take(10).SequenceEqual(Bytes("51 08 00 03 1A 00 03 00 04 0A")) && LogitechCenturion.Request().Length == 64
            && LogitechCenturion.Battery(Bytes("51 0B 00 03 1A 00 03 00 04 0A 2D 00 00")) == new BatteryRead(45)
            && LogitechCenturion.Battery(Bytes("51 0B 00 03 1A 00 03 00 04 0A 2B 00 02")) == new BatteryRead(43, true)
            && LogitechCenturion.Battery(Bytes("51 05 00 00 00 00 00 00 00 00 00 00 00")) == new BatteryRead(null, Asleep: true)
            && LogitechCenturion.Battery(Bytes("51 0B 00 03 1A 00 03 00 05 0A 2B 00 02")) is null && LogitechCenturion.Battery(LogitechCenturion.Request()) is null);

        // The HID++ collections on any of Logitech's vendor pages, as G HUB and Logi Options+ take them: report 0x11 of 20 bytes
        // (0x10 of 7 for a short one) declared both ways on a vendor page with a HID++ usage; the G headsets' collection and the
        // G535's consumer one as before; everything else on those pages (webcams, the G321, Centurion, ASTRO, very long reports) not.
        static HidShape Hid(int product, int page, int usage, byte id, int length = 0, int input = -1, int output = -1, byte[]? inIds = null, byte[]? outIds = null, string name = "")
            => BrandFamilyTests.Shape(0x046D, product, page, usage, input: input < 0 ? length : input, output: output < 0 ? length : output,
                outputIds: outIds ?? [id], name: name) with { InputIds = (inIds ?? [id]).ToHashSet() };
        static HidShape LongOne(int product, int page, int usage, string name = "") => Hid(product, page, usage, 0x11, 20, name: name);
        static HidShape ShortOne(int product, int page, int usage) => Hid(product, page, usage, 0x10, 7);
        var headset = BrandFamilyTests.Shape(0x046D, 0x0A87, 0xFF43, 0x0202, input: 20, output: 20, outputIds: [0x10, 0x11], name: "G935 Receiver")
            with { InputIds = new HashSet<byte> { 0x10, 0x11 } };
        var g535 = headset with { Product = Hidpp.G535, UsagePage = 0x000C, Usage = 0x0001, Name = "G535 Receiver" };
        check("Logitech HID++ collections: every vendor page with HID++ reports both ways; receivers by product, headset dongles never",
            Hidpp.LongCollection(LongOne(0xC547, 0xFF00, 0x0002)) && Hidpp.ShortCollection(ShortOne(0xC547, 0xFF00, 0x0001))
            && Hidpp.LongCollection(LongOne(0xC547, 0x00FF, 0x0002)) && Hidpp.LongCollection(LongOne(0xC33F, 0xFF43, 0x0602))
            && Hidpp.LongCollection(LongOne(0xC54F, 0xFF43, 0x0302)) && Hidpp.LongCollection(LongOne(0xC0A9, 0xFF43, 0x0302))
            && Hidpp.LongCollection(headset) && Hidpp.LongCollection(g535) && !Hidpp.LongCollection(headset with { Vendor = 0x1234 })
            && !Hidpp.LongCollection(Hid(0xC54F, 0xFF43, 0x0302, 0x11, 20, inIds: [])) && !Hidpp.LongCollection(Hid(0xC54F, 0xFF43, 0x0302, 0x11, 20, outIds: []))
            && !Hidpp.LongCollection(Hid(0xC54F, 0xFF43, 0x0302, 0x11, input: 20, output: 7)) && !Hidpp.LongCollection(Hid(0xC54F, 0xFF43, 0x0302, 0x11, input: 7, output: 20))
            && !Hidpp.LongCollection(Hid(0xC54F, 0xFF43, 0x0302, 0x10, 20)) && !Hidpp.LongCollection(LongOne(0xC54F, 0x000C, 0x0302))
            && !Hidpp.LongCollection(LongOne(0xC54F, 0xFF43, 0x0301)) && !Hidpp.LongCollection(Hid(0xC33F, 0xFF43, 0x0604, 0x12, 64))
            && !Hidpp.LongCollection(Hid(0x0919, 0xFF00, 0x0002, 0x11, 20, inIds: [], outIds: []))
            && !Hidpp.LongCollection(Hid(0x0B39, 0xFF00, 0x0212, 0x24, 64)) && !Hidpp.LongCollection(Hid(0x0AF7, 0xFFA0, 0x0001, 0x51, 64))
            && !Hidpp.LongCollection(Hid(0x0B18, 0xFFA0, 0x0001, 0x50, 64)) && !Hidpp.LongCollection(Hid(0x0B1C, 0xFF32, 0x0074, 0x02, 64))
            && Hidpp.ShortCollection(ShortOne(0xC54F, 0xFF43, 0x0301)) && !Hidpp.ShortCollection(Hid(0xC547, 0xFF00, 0x0001, 0x10, input: 7, output: 0))
            && !Hidpp.ShortCollection(Hid(0xC547, 0xFF00, 0x0001, 0x10, 7, inIds: [])) && !Hidpp.ShortCollection(ShortOne(0xC547, 0x0001, 0x0001))
            && !Hidpp.ShortCollection(Hid(0x0AF7, 0xFFA0, 0x0001, 0x51, 64))
            && Hidpp.Pair(LongOne(0xC547, 0xFF00, 0x0002), ShortOne(0xC547, 0xFF00, 0x0001)) && Hidpp.Pair(LongOne(0xC54F, 0xFF43, 0x0302), ShortOne(0xC54F, 0xFF43, 0x0301))
            && !Hidpp.Pair(LongOne(0xC54F, 0xFF43, 0x0302), ShortOne(0xC54F, 0xFF43, 0x0201)) && !Hidpp.Pair(LongOne(0xC54F, 0xFF43, 0x0302), ShortOne(0xC54F, 0xFF00, 0x0001))
            && Hidpp.LongRank(0xFF00) == Hidpp.LongRank(0x00FF) && Hidpp.LongRank(0xFF00) < Hidpp.LongRank(0x000C) && Hidpp.LongRank(0x000C) < Hidpp.LongRank(0xFF43)
            && Hidpp.HeadsetName(0x0AD8) == "Logitech G735"
            && Hidpp.ReceiverCollection(LongOne(0xC54F, 0xFF43, 0x0302, "USB Receiver")) && !Hidpp.ReceiverCollection(LongOne(0xC0A9, 0xFF43, 0x0302, "PRO X3 SUPERSTRIKE"))
            && Hidpp.ReceiverCollection(LongOne(0xC547, 0xFF00, 0x0002, "USB Receiver")) && Hidpp.ReceiverCollection(LongOne(0x1234, 0xFF00, 0x0002, "LIGHTSPEED Receiver"))
            && !Hidpp.ReceiverCollection(LongOne(0xC08B, 0xFF00, 0x0002, "G502 HERO")) && !Hidpp.ReceiverCollection(headset)
            && !Hidpp.ReceiverCollection(headset with { Product = 0x0AFF }) && !Hidpp.ReceiverCollection(LongOne(0x0AD8, 0xFF00, 0x0002, "G735 Wireless Receiver"))
            && !Hidpp.ReceiverCollection(g535)
            && !Hidpp.LongCollection(headset with { InputIds = new HashSet<byte>() }) && !Hidpp.LongCollection(g535 with { OutputLength = 7 })
            && Hidpp.CarriesShort(headset) && !Hidpp.CarriesShort(headset with { InputIds = new HashSet<byte> { 0x11 } })
            && !Hidpp.CarriesShort(LongOne(0xC54F, 0xFF43, 0x0302))
            && Hidpp.NoticePair(LongOne(0xC547, 0xFF00, 0x0002), ShortOne(0xC547, 0xFF00, 0x0001))
            && !Hidpp.NoticePair(LongOne(0xC54F, 0xFF00, 0x0302), ShortOne(0xC54F, 0xFF00, 0x0301))
            && !Hidpp.NoticePair(LongOne(0xC54F, 0xFF43, 0x0302), ShortOne(0xC54F, 0xFF43, 0x0301))
            && !Hidpp.NoticePair(LongOne(0xC547, 0xFF00, 0x0002), null) && !Hidpp.NoticePair(headset, null));

        // The Centurion 0x50 headsets: routing by product and interface, the frames, and the reads through the bridge and direct,
        // with the dongle's notices, refusals, other programs' answers and errors, and short answers.
        static byte[] F(string hex) => LogitechCenturion.Frame(Bytes(hex));
        var g522 = BrandFamilyTests.Shape(0x046D, 0x0B18, 0xFFA0, 1, iface: 3, outputIds: [0x50]);
        var a20x = BrandFamilyTests.Shape(0x046D, 0x0B35, 0xFFA0, 1, iface: 5, outputIds: [0x50]);
        var a20xCable = BrandFamilyTests.Shape(0x046D, 0x0B2E, 0xFFA0, 1, iface: 3, outputIds: [0x50]);
        var root = F("00 01 03 00 00");                    // Root: the bridge is feature 3
        var ack = F("03 11");                              // the dongle took the message
        var lookup = F("03 10 00 06 00 00 01 07 00 00");   // the headset's Root: the battery is feature 7
        var soc = F("03 10 00 06 00 07 01 48 48 01");      // the battery: 72 %, charging
        var bridged = new ScriptedLink([root], [ack, lookup], [ack, soc]);
        var cable = new ScriptedLink([F("00 01 05 00 00")], [F("05 01 58 58 00")]);
        var off = new ScriptedLink([root], [F("03 00 00 00")]);
        var refused = new ScriptedLink([root], [F("FF 03 11 05")], [F("03 01 03 E8 00 00 01")]);
        var silent = new ScriptedLink([root], [ack], [F("03 01 03 E8 00 00 01")]);
        var stillOn = new ScriptedLink([root], [ack], [F("03 01 03 E8 00 01 01")]);
        var others = new ScriptedLink([root], [ack, F("03 10 00 05 00 FF 00 0D 05"), F("03 10 00 06 00 00 0D 07 00 00"), lookup],
            [ack, F("03 10 00 05 00 FF 07 0D 05"), soc]);
        var error = new ScriptedLink([root], [ack, F("03 10 00 05 00 FF 00 01 05")]);
        var shortRoot = new ScriptedLink([F("00 01 03")]);
        var shortLookup = new ScriptedLink([root], [ack, F("03 10 00 04 00 00 01 07")]);
        var shortThenWhole = new ScriptedLink([F("00 01 05 00"), F("00 01 05 00 00")], [F("05 01 58 58 00")]);
        var otherTarget = new ScriptedLink([root], [ack, F("03 10 10 06 00 00 01 09 00 00"), lookup], [ack, F("03 10 10 06 00 07 01 01 05 00"), soc]);
        var rootAbsent = new ScriptedLink([F("00 01 00 00 00")]);
        var unacked = new ScriptedLink([root], []);
        var offWhileAsked = new ScriptedLink([root], [F("FF 03 11 05")], [F("03 00 00 00")]);
        var spent = new ScriptedLink([root]);
        check("Logitech Centurion 0x50 headsets (G522, PRO X 3, ASTRO A20 X): routing, frames, reads, offline and stray answers",
            BrandFamilies.Find(g522) is { Family.Brand: "Logitech Centurion", Ways: [{ Name: "logitech.centurion50", Transport: WayTransport.Converse }] }
            && BrandFamilies.Find(g522 with { Product = 0x0B45 }) is { Ways.Count: 1 } && BrandFamilies.Find(a20x) is { Ways.Count: 1 }
            && BrandFamilies.Find(a20xCable) is { Ways.Count: 1 } && BrandFamilies.Find(g522 with { Interface = 2 }) is null
            && BrandFamilies.Find(g522 with { Interface = -1 }) is null && BrandFamilies.Find(a20x with { Interface = 3 }) is null
            && BrandFamilies.Find(BrandFamilyTests.Shape(0x046D, 0x0AF7, 0xFFA0, 1, outputIds: [0x51])) is { Ways: [{ Name: "logitech.centurion" }] }
            && LogitechCenturion.Frame(Bytes("00 01 00 03")).Take(8).SequenceEqual(Bytes("50 23 05 00 00 01 00 03")) && LogitechCenturion.Frame([]).Length == 64
            && LogitechCenturion.Payload(F("00 01 00 03")) is [0x00, 0x01, 0x00, 0x03] && LogitechCenturion.Payload(Bytes("50 23 05 01 00 01 00 03")) is null
            && LogitechCenturion.Payload(Bytes("50 23 09 00 00 01")) is null && LogitechCenturion.Payload(Bytes("51 23 05 00 00 01 00 03")) is null
            && LogitechCenturion.Soc([72, 70, 0]) == new BatteryRead(72) && LogitechCenturion.Soc([72, 70, 2]) == new BatteryRead(72, true)
            && LogitechCenturion.Soc([100, 100, 3]) == new BatteryRead(100, true) && LogitechCenturion.Soc([101, 100, 0]) is null
            && LogitechCenturion.Read(bridged, bridged: true) == new BatteryRead(72, true)
            && bridged.Sent is [var s0, var s1, var s2] && s0.Take(8).SequenceEqual(Bytes("50 23 05 00 00 01 00 03"))
            && s1.Take(13).SequenceEqual(Bytes("50 23 0A 00 03 11 00 05 00 00 01 01 04")) && s2.Take(11).SequenceEqual(Bytes("50 23 08 00 03 11 00 03 00 07 01"))
            && LogitechCenturion.Read(cable, bridged: false) == new BatteryRead(88)
            && cable.Sent is [var c0, var c1] && c0.Take(8).SequenceEqual(Bytes("50 23 05 00 00 01 01 04")) && c1.Take(6).SequenceEqual(Bytes("50 23 03 00 05 01"))
            && LogitechCenturion.Read(off, bridged: true) == new BatteryRead(null, Asleep: true)
            && LogitechCenturion.Read(refused, bridged: true) == new BatteryRead(null, Asleep: true) && refused.Sent[2].Take(6).SequenceEqual(Bytes("50 23 03 00 03 01"))
            && LogitechCenturion.Read(silent, bridged: true, timeoutMs: 900) == new BatteryRead(null, Asleep: true)
            && LogitechCenturion.Read(stillOn, bridged: true, timeoutMs: 900) is null
            && LogitechCenturion.Read(others, bridged: true) == new BatteryRead(72, true)
            && LogitechCenturion.Read(error, bridged: true) is null && error.Sent.Count == 2
            && LogitechCenturion.Read(shortRoot, bridged: true) is null && shortRoot.Sent.Count == 1
            && LogitechCenturion.Read(shortLookup, bridged: true) is null && shortLookup.Sent.Count == 3 && shortLookup.Sent[2].Take(6).SequenceEqual(Bytes("50 23 03 00 03 01"))
            && LogitechCenturion.Read(shortThenWhole, bridged: false) == new BatteryRead(88)
            && LogitechCenturion.Read(otherTarget, bridged: true) == new BatteryRead(72, true) && otherTarget.Sent[2].Take(11).SequenceEqual(Bytes("50 23 08 00 03 11 00 03 00 07 01"))
            && LogitechCenturion.Read(rootAbsent, bridged: true) is null && rootAbsent.Sent.Count == 1
            && LogitechCenturion.Read(unacked, bridged: true) is null && unacked.Sent.Count == 2
            && LogitechCenturion.Read(offWhileAsked, bridged: true) == new BatteryRead(null, Asleep: true)
            && LogitechCenturion.Read(spent, bridged: true, timeoutMs: 0) is null && spent.Sent.Count == 0
            && Throws(() => LogitechCenturion.Frame(new byte[61])) && LogitechCenturion.Frame(new byte[60]).Length == 64);
    }

    private static bool Throws(Action action) { try { action(); return false; } catch (ArgumentOutOfRangeException) { return true; } }

    // A collection that answers each request written with its own replies, in order, then nothing.
    private sealed class ScriptedLink(params byte[][][] answers) : IHidExchange
    {
        private Queue<byte[]> _pending = new();
        public List<byte[]> Sent { get; } = [];
        public string Key => "test-centurion";
        public void Write(byte[] report) { _pending = new(Sent.Count < answers.Length ? answers[Sent.Count] : []); Sent.Add(report); }
        public byte[]? Read(int timeoutMs) => _pending.Count > 0 ? _pending.Dequeue() : null;
    }

    private static void RazerReports(Action<string, bool> check)
    {
        var request = Razer.Request(0x1F, Razer.Battery);
        var reply = (byte[])request.Clone(); reply[0] = Razer.Success; reply[9] = 0xFF; reply[88] = Razer.Checksum(reply);
        var garbled = (byte[])reply.Clone(); garbled[10] ^= 1;
        var chargeReq = Razer.Request(0x1F, Razer.ChargingState);
        check("Razer protocol: 90-byte battery/charging requests, checksum, reply parsing, floor scaling, no-charging list and unique catalog",
            request.Length == 90 && request.Take(8).SequenceEqual(new byte[] { 0x00, 0x1F, 0x00, 0x00, 0x00, 0x02, 0x07, 0x80 })
            && request[88] == (0x02 ^ 0x07 ^ 0x80) && request[89] == 0 && request.Skip(8).Take(80).All(b => b == 0)
            && chargeReq[7] == 0x84 && chargeReq[88] == 0x81
            && Razer.Reply(reply, Razer.Battery) == (Razer.Success, 0xFF)
            && Razer.Reply(garbled, Razer.Battery) is null && Razer.Reply(reply, Razer.ChargingState) is null && Razer.Reply(reply[..89], Razer.Battery) is null
            && Razer.Percent(0) == 0 && Razer.Percent(127) == 49 && Razer.Percent(152) == 59 && Razer.Percent(255) == 100
            && Razer.NoCharging.Contains(0x0094) && Razer.NoCharging.Contains(0x00B8) && !Razer.NoCharging.Contains(0x00C1)
            && Razer.Find(0x00C1) is { Transaction: 0x1F, Kind: DeviceKind.Mouse, Name: "Razer Viper V3 Pro" }
            && Razer.Find(0x0296) is { Transaction: 0x9F, Interface: 2, Kind: DeviceKind.Keyboard }
            && Razer.Find(0x0557) is { Transaction: 0x3F, Kind: DeviceKind.Headphones }
            && Razer.Find(0x0094) is { Transaction: 0x1F } && Razer.Find(0x00E0) is { Transaction: 0x1F } && Razer.Find(0x0095) is null
            && Razer.Catalog.Select(m => m.Product).Distinct().Count() == Razer.Catalog.Count);

        // Mice on a replaceable cell show tens, on the receiver and on Bluetooth alike; below ten the figure stays, so 0 is only 0.
        static BatteryRead Tens(int percent) => new(percent, Accuracy: BatteryAccuracy.Steps);
        check("Razer replaceable-cell mice: level in tens, below ten as it is, other devices untouched (#644)",
            Razer.Level("1532:0094", 89) == Tens(80) && Razer.Level("1532:0094", 80) == Tens(80) && Razer.Level("1532:0095", 79) == Tens(70)
            && Razer.Level("1532:0094", 100) == Tens(100) && Razer.Level("1532:0094", 10) == Tens(10)
            && Razer.Level("1532:0094", 9) == Tens(9) && Razer.Level("1532:0094", 0) == Tens(0)
            && Razer.Level("1532:00C1", 83) == new BatteryRead(83) && Razer.Level("045E:0094", 83) == new BatteryRead(83) && Razer.Level(null, 83) == new BatteryRead(83));

        var unnumbered = new HashSet<byte> { 0 };
        byte[] ViperReply(byte raw) { var d = Razer.Request(0x1F, Razer.Battery); d[0] = Razer.Success; d[9] = raw; d[88] = Razer.Checksum(d); return [0x00, .. d]; }
        var v4 = ViperReply(184);
        static byte[] With(byte[] b, int at, byte v) { var c = (byte[])b.Clone(); c[at] = v; return c; }
        check("Razer Viper V4 Pro: strict interface 3 / 000C:0001 / 91B unnumbered guard and level/charging replies",
            Razer.IsViperV4(0x00E5) && Razer.IsViperV4(0x00E6) && !Razer.IsViperV4(0x00E2)
            && Razer.ViperV4Collection(3, 0x000C, 0x0001, 91, unnumbered)
            && !Razer.ViperV4Collection(2, 0x000C, 0x0001, 91, unnumbered) && !Razer.ViperV4Collection(3, 0xFF00, 0x0001, 91, unnumbered)
            && !Razer.ViperV4Collection(3, 0x000C, 0x0002, 91, unnumbered) && !Razer.ViperV4Collection(3, 0x000C, 0x0001, 90, unnumbered)
            && !Razer.ViperV4Collection(3, 0x000C, 0x0001, 91, new HashSet<byte> { 0, 1 })
            && Razer.ViperV4Level(v4) == 72 && Razer.ViperV4Level(ViperReply(255)) == 100 && Razer.ViperV4Level(ViperReply(0)) is null
            && Razer.ViperV4Level(With(v4, 1, Razer.Busy)) is null && Razer.ViperV4Level(With(v4, 2, 0x3F)) is null
            && Razer.ViperV4Level(With(v4, 8, 0x84)) is null && Razer.ViperV4Level(v4[..90]) is null
            && Razer.ViperV4Charging(With(With(v4, 8, 0x84), 10, 0x01)) == true && Razer.ViperV4Charging(With(With(v4, 8, 0x84), 10, 0x00)) == false
            && Razer.ViperV4Charging(v4) is null);

        // Safety guard: unlisted Razer probing excludes wired Huntsman keyboards, catalog/headset PIDs, BT Orochi V2 (0095) and Barracuda X (0552).
        var tid08Reply = Razer.Request(0x08, Razer.Battery); tid08Reply[0] = Razer.Success; tid08Reply[9] = 0x80; tid08Reply[88] = Razer.Checksum(tid08Reply);
        check("Razer unlisted safety guard: wireless names matched, wired Huntsman/catalog/headset/KeptOut excluded, collection order and tid fallback",
            Razer.UnlistedWords.All(w => Razer.Unlisted(0x0FFE, "Razer " + w.ToUpperInvariant() + " Thing"))
            && new[] { "Razer Huntsman", "Razer Huntsman V3 Pro", "Razer BlackWidow V4", "Razer DeathAdder Essential", "" }.All(n => !Razer.Unlisted(0x0FFE, n))
            && Razer.Catalog.All(m => !Razer.Unlisted(m.Product, "Razer Wireless Receiver"))
            && new[] { 0x0528, 0x0555, 0x053A, 0x056C, 0x057D, 0x057A, 0x052E, 0x0095, 0x00CB, 0x0552 }.All(pid => !Razer.Unlisted(pid, "Razer BlackShark Wireless Receiver"))
            && Razer.KeptOut.SequenceEqual(new[] { 0x052E, 0x053A, 0x0095, 0x00CB, 0x0552 })
            && new[] { (0x000C, 1), (0xFF01, -1), (0xFF00, 2), (0x0001, 0), (0xFF00, -1) }.OrderBy(c => Razer.UnlistedOrder(c.Item1, c.Item2))
                .SequenceEqual(new[] { (0x0001, 0), (0xFF00, 2), (0xFF00, -1), (0x000C, 1), (0xFF01, -1) })
            && Razer.UnlistedTransactions.SequenceEqual(new byte[] { 0x1F, 0x3F, 0xFF, 0x9F, 0x08 })
            && Razer.UnlistedTransactions.Select(Razer.UnlistedWay).SequenceEqual(new[] { "razer.tid-1f", "razer.tid-3f", "razer.tid-ff", "razer.tid-9f", "razer.tid-08" })
            && Razer.Reply(tid08Reply, Razer.Battery) is { Status: Razer.Success, Value: 0x80 });
    }

    private static void DongleFrames(Action<string, bool> check)
    {
        // Compx 17-byte framed, official-driver safety allowlist, Pulsar receivers, and CompxSplit (iRocks/DAREU/XM2we).
        var compx = Dongles.CompxRequest(0x04);
        int[] otherPages = [0xFF00, 0xFF01, 0xFF04, 0xFF0B, 0xFF1C, 0xFFA0, 0x0001, 0x000C];
        int[] pulsarReceivers = [0x5502, 0x5504, 0x5407, 0x5601, 0x5603];
        check("Compx framed & official allowlist: 17B checksum/parsing, all CompxOfficial pairs restricted to 0xFF02/2, Pulsar receivers listed, status byte 0 required",
            compx.Length == 17 && compx[0] == 0x08 && compx[1] == 0x04 && compx[16] == 0x49 && compx.Sum(b => b) % 256 == 0x55
            && Dongles.CompxFrame(Bytes("08 04 00 00 00 02 5F 00 10 01 00 00 00 00 00 00 D7")) == new BatteryRead(95)
            && Dongles.CompxFrame(Bytes("08 04 00 00 00 02 5F 01 10 61 00 00 00 00 00 00 76")) == new BatteryRead(95, true)
            && Dongles.CompxFrame(Bytes("08 04 00 00 00 02 5F 00 10 01 00 00 00 00 00 00 D8")) is null
            && Dongles.CompxFrame(Bytes("08 03 00 00 00 01 01 CB B3 8D 00 00 00 00 00 00 3D")) is null && Dongles.CompxFrame(compx) is null
            && Dongles.CompxBattery([0x08, 0x04, 0, 0, 0, 1, 63, 1, 0x0F, 0xA0, 0, 0, 0, 0, 0, 0, 0]) == new BatteryRead(63, true)
            && Dongles.CompxBattery([0x08, 0x04, 0, 0, 0, 1, 63, 2]) == new BatteryRead(63)
            && Dongles.Find(0x373B, 0x12DA, 0xFF02, "ATK Wireless Charging dongle", 0, 1, 2, 17, 17) == Dongles.Protocol.CompxFramed
            && Dongles.Find(0x373B, 0x101B, 0xFF05, "", 0, 1, 1, 64, 64) is null && Dongles.Find(0x373B, 0x1273, 0xFF05, "", 0, 1, 1, 64, 64) == Dongles.Protocol.BitMouse
            && Dongles.CompxOfficial.All(p => Dongles.Find(p.Vendor, p.Product, 0xFF02, "", 0, 1, 2, 17, 17) == Dongles.Protocol.CompxFramed
                && Dongles.Find(p.Vendor, p.Product, 0xFF02, "", 65, 1, 2, 64, 64) is null
                && otherPages.All(page => Dongles.Find(p.Vendor, p.Product, page, "", 65, 1, 1, 64, 64) is null))
            && pulsarReceivers.All(p => Dongles.IsCompxOfficial(0x3710, p) && Dongles.Find(0x3710, p, 0xFF02, "", 0, 1, 2, 17, 17) == Dongles.Protocol.CompxFramed)
            && Dongles.CompxFrame(Bytes("08 04 01 00 00 02 5F 00 10 01 00 00 00 00 00 00 D6"), pulsar: true) is null
            && Dongles.CompxFrame(Bytes("08 04 01 00 00 02 5F 00 10 01 00 00 00 00 00 00 D6")) == new BatteryRead(95)
            && Dongles.CompxKind(0x3554, 0xF523) == DeviceKind.Keyboard && Dongles.CompxKind(0x3554, 0xF505) == DeviceKind.Mouse
            && Dongles.CompxName(0x3554, 0xFB44) == "ATTACK SHARK R11 Ultra" && Dongles.CompxName(0x3554, 0xF508) == "Compx");

        static byte[] CompxSum(params byte[] head) { var f = new byte[17]; head.CopyTo(f, 0); f[16] = (byte)(0x55 - f.Take(16).Sum(b => b)); return f; }
        var dareu = Dongles.CompxSplitFind(0x260D, 0x1074)!;
        var irocks = Dongles.CompxSplitFind(0x14A5, 0xC009)!;
        var xm2we = Dongles.CompxSplitFind(0x3367, 0x1961)!;
        check("Compx split: iRocks, DAREU A950 and XM2we feature collection, reply length rules, and iRocks online 0x03",
            Dongles.Find(0x14A5, 0xC009, 0xFF02, "", 17, 1, 2, 0, 0) == Dongles.Protocol.CompxSplit
            && Dongles.Find(0x14A5, 0xC009, 0x02FF, "", 17, 1, 2, 0, 0) == Dongles.Protocol.CompxSplit
            && Dongles.Find(0x14A5, 0xC009, 0xFF01, "", 0, 1, 0, 17, 0) is null
            && Dongles.CompxSplitReply(0xFF01, 0x0000, 17) && !Dongles.CompxSplitReply(0xFF01, 0x0001, 17)
            && Dongles.CompxSplitBattery(dareu, CompxSum(0x09, 0x04, 0x00, 0x00, 0x00, 0x0B, 0x5A)) == new BatteryRead(90)
            && Dongles.CompxSplitBattery(dareu, CompxSum(0x09, 0x04, 0x01, 0x00, 0x00, 0x02, 0x5A)) is null
            && Dongles.CompxSplitBattery(xm2we, CompxSum(0x09, 0x04, 0x00, 0x00, 0x00, 0x0B, 0x5A)) is null
            && Dongles.CompxSplitBattery(xm2we, CompxSum(0x09, 0x04, 0x00, 0x00, 0x00, 0x02, 0x5A)) == new BatteryRead(90)
            && Dongles.CompxSplitBattery(irocks, CompxSum(0x08, 0x04, 0x00, 0x00, 0x00, 0x02, 55, 1)) == new BatteryRead(55, true)
            && Dongles.CompxSplitBattery(dareu, compx) is null && Dongles.CompxSplitBattery(dareu, Bytes("09 04 00 00 00 02 5A 00 00 00 00 00 00 00 00 00 ED")) is null
            && Dongles.CompxSplitOnline(CompxSum(0x09, 0x03, 0x00, 0x00, 0x00, 0x01, 0x01)) == true
            && Dongles.CompxSplitOnline(CompxSum(0x09, 0x03, 0x00, 0x00, 0x00, 0x01, 0x00)) == false
            && irocks.Online && !dareu.Online);

        // #651: the AJAZZ AJ199 on Areson's shared ids, with K-X-L-U/aj199-control's captures.
        var areson = Dongles.CompxSplitFind(0x25A7, 0xFA7C)!;
        check("Compx split: 25A7:FA7C / FA7B take the feature collection only and read the captured level and charging",
            new[] { 0xFA7C, 0xFA7B }.All(p => Dongles.Find(0x25A7, p, 0xFF02, "2.4G Wireless Receiver", 17, 1, 2, 0, 0) == Dongles.Protocol.CompxSplit
                && Dongles.Find(0x25A7, p, 0xFF04, "", 8, 1, 2, 0, 0) is null && Dongles.CompxSplitFind(0x25A7, p) is { Shared: true, Online: false })
            && Dongles.CompxSplitBattery(areson, Bytes("09 04 00 00 00 02 55 00 00 00 00 00 00 00 00 00 F1")) == new BatteryRead(85)
            && Dongles.CompxSplitBattery(areson, CompxSum(0x09, 0x04, 0x00, 0x00, 0x00, 0x02, 0x5F, 0x01)) == new BatteryRead(95, true)
            && Dongles.CompxSplitBattery(areson, CompxSum(0x09, 0x04, 0x00, 0x00, 0x00, 0x02, 101)) is null);
        var ask = Dongles.CompxIdentityRequest();
        check("Compx identity: the captured AJ199 answer names it, another mouse stays unnamed, other reports are passed over",
            ask.Length == 17 && ask.AsSpan(0, 6).SequenceEqual(Bytes("08 01 00 00 00 08")) && ask.Sum(b => b) % 256 == 0x55
            && Dongles.CompxIdentity(Bytes("09 01 00 00 00 08 83 36 A8 C0 40 01 00 00 00 00 E1")) == "AJAZZ AJ199"
            && Dongles.CompxIdentity(CompxSum(0x09, 0x01, 0, 0, 0, 0x08, 0x84, 0x70, 0xDE, 0x12, 0x2A, 0x02)) == "Fallen Pantera Pro"
            && Dongles.CompxIdentity(CompxSum(0x09, 0x01, 0, 0, 0, 0x08, 1, 2, 3, 4, 0x40, 0x02)) == ""
            && Dongles.CompxIdentity(CompxSum(0x09, 0x01, 1, 0, 0, 0x08, 1, 2, 3, 4, 0x40, 0x01)) is null
            && Dongles.CompxIdentity(ask) is null && Dongles.CompxIdentity(CompxSum(0x09, 0x04, 0, 0, 0, 0x02, 0x55)) is null);
        check("Compx split: a shared id must declare reports 08 and 09, the other models are asked as before",
            Dongles.CompxSplitDeclared(areson, new HashSet<byte> { 8 }, new HashSet<byte> { 9 })
            && !Dongles.CompxSplitDeclared(areson, new HashSet<byte> { 6 }, new HashSet<byte> { 9 })
            && !Dongles.CompxSplitDeclared(areson, new HashSet<byte> { 8 }, new HashSet<byte>())
            && Dongles.CompxSplitDeclared(irocks, new HashSet<byte>(), new HashSet<byte>()));
        var onReceiver = new DeviceBattery("compx:25A7:FA7C", "AJAZZ AJ199", DeviceKind.Mouse, DeviceSource.Hid, 95) { Hardware = "25A7:FA7C" };
        var onCable = onReceiver with { Key = "compx:25A7:FA7B", Hardware = "25A7:FA7B", Charging = true };
        bool Hidden(DeviceBattery receiver, DeviceBattery cable) => Dongles.Shadowed(receiver, [receiver, cable]) && !Dongles.Shadowed(cable, [receiver, cable]);
        check("The AJ199 on its cable is listed once, by the cable, and never in place of another model's receiver",
            Hidden(onReceiver, onCable) && !Dongles.Shadowed(onReceiver, [onReceiver])
            && !Hidden(onReceiver, onCable with { Percent = null }) && !Hidden(onReceiver with { Name = "Fallen Pantera Pro" }, onCable)
            && !Hidden(onReceiver with { Name = "2.4G Wireless Receiver" }, onCable)
            && Hidden(onReceiver with { Name = "2.4G Wireless Receiver" }, onCable with { Name = "2.4G Dual Mode Mouse" }));

        // 0x83 (WLmouse, G-Wolves, MCHOSE A5, LAMZU brand-wide) + WLmouse heartbeat + Twins/CableWins shadowing.
        var beast = Dongles.F83Find(0x36A7, 0xA880)!;
        var f83Req = Dongles.F83Request(beast);
        var gwolves = Dongles.F83Find(0x33E4, 0x3854)!;
        var oldGw = Dongles.F83Find(0x33E4, 0x5804)!;
        var lamzu = Dongles.F83Find(0x37B0, 0x0048)!;
        check("0x83 F83 & WLmouse heartbeat: WLmouse, G-Wolves, MCHOSE A5 clamp, LAMZU 0x37B0 brand-wide, and bootloader/LCD/DFU exclusions",
            f83Req.Length == 65 && f83Req[..7].SequenceEqual(new byte[] { 0, 0, 0, 2, 2, 0, 0x83 })
            && Dongles.F83Battery(beast, Bytes("00 A1 00 02 02 00 83 00 4B 00")) == new BatteryRead(75)
            && Dongles.F83Battery(beast, Bytes("A1 00 02 02 00 83 01 4B 00")) == new BatteryRead(75, true)
            && Dongles.F83Battery(beast, Bytes("00 A2 00 02 02 00 83 00 00 00")) is null && Dongles.F83Battery(beast, f83Req) is null
            && Dongles.F83Battery(gwolves, Bytes("00 A2 00 02 02 00 83 00 00 00")) == new BatteryRead(null, Asleep: true)
            && Dongles.F83Battery(oldGw, Bytes("00 A1 02 8F 00 01 50 00")) == new BatteryRead(80, true)
            && Dongles.F83Battery(Dongles.F83Find(0x2023, 0xF013)!, Bytes("00 A1 00 02 02 00 83 01 6E 00")) == new BatteryRead(100, true)
            && Dongles.Find(0x33E4, 0x3854, 0xFFFF, "", 65, 1, 1, 64, 64) == Dongles.Protocol.F83
            && Dongles.Find(0x33E4, 0x3854, 0xFF02, "", 0, 1, 0x0002, 17, 17) == Dongles.Protocol.CompxFramed
            && Dongles.Find(0x33E4, 0x3817, 0xFF02, "", 0, 1, 0x0002, 17, 17) is null
            && Dongles.Find(0x36A7, 0xA880, 0xFFFF, "WLmouse Beast X Max", 513) is null
            && Dongles.Find(0x36A7, 0xA856, 0xFFFF, "BEAST X V2 DFU", 65) is null && Dongles.Find(0x36A7, 0xA857, 0xFFFF, "WLmouse Boot", 65) is null
            && Dongles.F83Collection(lamzu, 2, 0xFF00, 65, "LAMZU Orbital 8K Dongle") && Dongles.F83Collection(lamzu, 1, 0xFF00, 65)
            && !Dongles.F83Collection(lamzu, 0, 0xFFFF, 65) && !Dongles.F83Collection(lamzu, 2, 0xFFFF, 513)
            && !Dongles.F83Collection(lamzu, 2, 0xFFFF, 65, "LAMZU DFU") && !Dongles.F83Collection(lamzu, 2, 0xFFFF, 65, "LAMZU Bootloader")
            && Dongles.F83Battery(lamzu, Bytes("00 A1 00 02 02 02 83 01 55")) == new BatteryRead(85, true)
            && new[] { 0x0002, 0x0004, 0x0006, 0x0008, 0x000A, 0x0012, 0x0018, 0x002F, 0x0033, 0x0037, 0x0041, 0x0043 }.All(pid => Dongles.F83Find(0x37B0, pid) is null)
            && Dongles.F83Find(0x373E, 0x001F) is null && Dongles.F83Find(0x37B0, 0x0099) is { BrandOnly: true }
            && Dongles.WlmouseHeartbeat(Bytes("03 00 55 00")) == new BatteryRead(85) && Dongles.WlmouseHeartbeat(Bytes("00 03 00 40 01")) == new BatteryRead(64, true)
            && Dongles.WlmouseHeartbeat(Bytes("03 00 00 00")) is null && Dongles.WlmouseHeartbeat(Bytes("03 00 50 02")) is null);

        DeviceBattery Dev(string hw, bool asleep, bool charging = false)
            => new("f83:" + hw, "Device", DeviceKind.Mouse, DeviceSource.Hid, 60) { Asleep = asleep, Charging = charging, Hardware = hw };
        var gwRx = Dev("33E4:3854", asleep: true);
        check("Twins & CableWins shadowing: sleeping receiver or CableWins receiver yields to active cable",
            Dongles.Shadowed(gwRx, [gwRx, Dev("33E4:4719", false)]) && !Dongles.Shadowed(gwRx, [gwRx])
            && !Dongles.Shadowed(Dev("33E4:3854", false), [Dev("33E4:4719", false)])
            && Dongles.Shadowed(Dev("36A7:A882", false), [Dev("36A7:A882", false), Dev("36A7:A899", false, true)])
            && Dongles.Shadowed(Dev("36B0:3071", false), [Dev("36B0:3071", false), Dev("36B0:3075", false)])
            && Dongles.Shadowed(Dev("1532:0577", false), [Dev("1532:0577", false), Dev("1532:0576", false)])
            && Dongles.Shadowed(Dev("19F5:8F01", false), [Dev("19F5:8F01", false), Dev("19F5:6139", false, true)])
            && Dongles.Twins.Contains(("37B0:0048", "37B0:0044")) && Dongles.Twins.Contains(("36F9:AA20", "36F9:AA10")));

        // BitMouse, ATK NANO (373B:1216), AULA FA09, VGN 5088 / ATK Evision keyboards.
        static byte[] Sum20(params byte[] head) { var f = new byte[20]; head.CopyTo(f, 0); f[19] = (byte)f.Take(19).Sum(b => b); return f; }
        check("BitMouse & ATK NANO: request/reply/charging, NANO 0xFF05/1 64B collection and single input ID guard",
            Dongles.BitMouseRequest(0x07).Take(8).SequenceEqual(new byte[] { 0x08, 0x7D, 0x72, 0x02, 0x00, 0x01, 0x07, 0x01 })
            && Dongles.BitMouseBattery([0x08, 0x72, 0x00, 0x00, 0x01, 0x07, 0x01, 87, 0x10, 0x0F]) == new BatteryRead(87)
            && Dongles.BitMouseBattery([0x08, 0x72, 0x01, 0x00, 0x01, 0x07, 0x01, 87, 0x10, 0x0F]) is null
            && Dongles.BitMouseCharging([0x08, 0x72, 0x00, 0x00, 0x01, 0x0F, 0x01, 1]) == true
            && Dongles.Find(0x373B, 0x1216, 0xFF05, "", 0, 1, 1, 64, 64, -1, new HashSet<byte> { 0x08 }) == Dongles.Protocol.BitMouse
            && Dongles.Find(0x373B, 0x1216, 0xFF05, "", 0, 1, 2, 64, 64) is null && Dongles.Find(0x373B, 0x1216, 0xFF05, "", 0, 1, 1, 64, 65) is null
            && Dongles.AtkNanoInput(64, new HashSet<byte> { 0x08 }) == 0x08 && Dongles.AtkNanoInput(64, new HashSet<byte> { 0x08, 0x09 }) is null
            && Dongles.AtkNanoBattery(Pad(64, 0x08, 0x00, 0x00, 0x00, 0x01, 0x07, 0x01, 77), 0x08) == new BatteryRead(77)
            && Dongles.AtkNanoBattery(Pad(64, 0x08, 0x00, 0x00, 0x00, 0x01, 0x07, 0x01, 77), 0x05) is null
            && Dongles.AtkNanoBattery(Pad(64, 0x08, 0x00, 0x00, 0x00, 0x01, 0x07, 0x01, 101), 0x08) is null
            && Dongles.AtkNanoCharging(Pad(64, 0x08, 0x00, 0x00, 0x00, 0x01, 0x0F, 0x01, 1), 0x08) == true
            && Dongles.AtkNanoCharging(Pad(64, 0x08, 0x00, 0x00, 0x00, 0x01, 0x07, 0x01, 1), 0x08) is null);

        var vgn = Pad(64, 0x04, 0, 0, 0x1A, 0x06, 0, 0, 0, 93, 0);
        check("AULA FA09 & VGN/ATK Evision keyboards: checksum/charging/asleep boundaries",
            Dongles.AulaRequest(0x05) is { Length: 20 } ar && ar[0] == 0x13 && ar[19] == (byte)(ar.Take(19).Sum(b => b) & 0xFF)
            && Dongles.AulaBattery(Sum20(0x13, 0x0A, 0x01, 0x00, 0x04, 0x05, 87, 0x01), null) == new BatteryRead(87)
            && Dongles.AulaBattery(Sum20(0x13, 0x05, 0x01, 0x00, 0x0A, 0x03), null) is null
            && Dongles.VgnRequest().Take(5).SequenceEqual(new byte[] { 0x04, 0, 0, 0x1A, 0x06 })
            && Dongles.VgnBattery(vgn) == new BatteryRead(93) && Dongles.VgnBattery(Pad(64, 0x04, 0, 0, 0x1A, 0x06, 0, 0, 0, 93, 1)) == new BatteryRead(93, true)
            && Dongles.VgnBattery(Pad(64, 0x04, 0, 0, 0xFF, 0x06)) == new BatteryRead(null, Asleep: true)
            && Dongles.VgnBattery(Pad(64, 0x04, 0, 0, 0x1A, 0x00, 0, 0, 0, 93)) is null && Dongles.VgnBattery(Dongles.VgnRequest()) is null
            && Dongles.EvisionKeyboardBattery(Pad(64, 0x04, 0, 0, 0x1A, 0x06, 0, 0, 0, 92, 1)) == new BatteryRead(92, true)
            && Dongles.AtkKeyboardBattery(Pad(64, 0x04, 0, 0, 0x1A, 0x06, 0, 0, 0, 92, 2)) == new BatteryRead(92, true)
            && Dongles.AtkKeyboardBattery(Pad(64, 0x04, 0, 0, 0x1A, 0x06, 0, 0, 0, 92, 1)) == new BatteryRead(92)
            && Dongles.AtkKeyboard(0x1012) == "ATK Z87 Pro" && Dongles.AtkKeyboard(0x118F) == "ATK S87" && Dongles.AtkKeyboard(0x1014) is null);

        // Endgame Gear, VAXEE (+ Pulsar X2), Nordic, Inphic/Machenike, AJAZZ/IN9, LINGBAO, NZXT, Block 0x1A, VGN N87.
        var endgame = new byte[32]; endgame[0] = 0xA1; endgame[1] = 0x01; endgame[16] = 77;
        var nordic = new byte[32]; nordic[0] = 0x05; nordic[9] = 52; nordic[12] = 1;
        var nordicOff = (byte[])nordic.Clone(); nordicOff[12] = 0;
        var nordicChg = (byte[])nordic.Clone(); nordicChg[10] = 1;
        check("Endgame Gear, VAXEE (+ Pulsar X2) and Nordic receivers",
            Dongles.EndgameRequest(32)[..2].SequenceEqual(new byte[] { 0xA1, 0xB4 }) && Dongles.EndgameBattery(endgame) == new BatteryRead(77)
            && Dongles.EndgameBattery([0xA1, 0x03, .. new byte[30]]) is null
            && Dongles.VaxeeRequest(8)[..5].SequenceEqual(new byte[] { 0x0E, 0xA5, 0x0B, 0x01, 0x01 })
            && Dongles.VaxeeBattery([0x0E, 0, 0, 0, 0, 17]) == new BatteryRead(85, Accuracy: BatteryAccuracy.Steps)
            && Dongles.Find(0x3710, 0x9604, 0xFF05, "", 64) == Dongles.Protocol.Vaxee && Dongles.Find(0x3710, 0x9606, 0xFF05, "", 64) is null
            && Dongles.NordicRequest(32)[..5].SequenceEqual(new byte[] { 0x05, 0x15, 0, 0, 0x01 })
            && Dongles.NordicBattery(nordic) == new BatteryRead(52) && Dongles.NordicBattery(nordicChg) == new BatteryRead(52, true)
            && Dongles.NordicBattery(nordicOff) == new BatteryRead(null, Asleep: true)
            && Dongles.Find(0x1915, 0xAE1C, 0xFFA0, "", 33) == Dongles.Protocol.Nordic && Dongles.Find(0x1915, 0x7777, 0xFFA0, "", 33) is null);

        var inphic = new byte[33]; inphic[0] = 0x0C; inphic[2] = 0x20; inphic[6] = 1; inphic[0x12] = 66; inphic[0x13] = 2;
        static byte[] WithByte(byte[] f, int at, byte v) { var c = (byte[])f.Clone(); c[at] = v; return c; }
        static byte[] Coded(byte[] f, string code) { var c = (byte[])f.Clone(); System.Text.Encoding.ASCII.GetBytes(code).CopyTo(c, 8); return c; }
        var m7 = Coded(WithByte(inphic, 0x12, 100), "M263");
        var sentSeq = new List<byte>(); int fetches = 0; byte nextSeq = 0;
        var emptyInphic = new byte[33]; emptyInphic[0] = 0x0C; emptyInphic[2] = 0x20;
        var late = Dongles.InphicExchange(s => { sentSeq.Add(s); return true; }, () => ++fetches < 3 ? emptyInphic : inphic, _ => { }, () => ++nextSeq);
        int fetchesLate = fetches; sentSeq.Clear(); fetches = 0;
        var never = Dongles.InphicExchange(s => { sentSeq.Add(s); return true; }, () => { fetches++; return emptyInphic; }, _ => { }, () => ++nextSeq);
        check("Inphic IN9 & Machenike 0x0C: battery/charging/model-code rules and multi-fetch exchange retry",
            Dongles.InphicRequest(0x20, 3) is { Length: 33 } ir && ir[..6].SequenceEqual(new byte[] { 0x0C, 0x01, 0x20, 0x00, 0x03, 0 })
            && Dongles.InphicBattery(inphic) == new BatteryRead(66, true) && Dongles.InphicBattery(WithByte(inphic, 0x13, 0)) == new BatteryRead(66)
            && Dongles.InphicBattery(WithByte(inphic, 6, 0)) is null && Dongles.InphicBattery(WithByte(inphic, 0x12, 101)) is null
            && Dongles.InphicBattery(WithByte(m7, 0x13, 1)) == new BatteryRead(null, true) && Dongles.InphicBattery(WithByte(m7, 0x13, 2)) == new BatteryRead(100, true)
            && Dongles.InphicBattery(WithByte(Coded(m7, "M909"), 0x13, 1)) == new BatteryRead(100, true)
            && Dongles.InphicModel(m7) == "Machenike M7 Pro" && Dongles.InphicModel(Coded(inphic, "M909")) == "Inphic IN9" && Dongles.InphicModel(inphic) is null
            && late?.Read == new BatteryRead(66, true) && fetchesLate == 3 && never is null && fetches == 8 && sentSeq.SequenceEqual(new byte[] { 2, 3 })
            && Dongles.InphicExchange(_ => false, () => inphic, _ => { }, () => 1) is null);

        var awake = new byte[32]; awake[0] = 0x10; awake[2] = 0x01; awake[3] = 0x0B; "M041"u8.ToArray().CopyTo(awake, 4); awake[10] = 0x11; awake[13] = 92; awake[14] = 1;
        var asleep = (byte[])awake.Clone(); asleep[13] = 82; asleep[14] = 0;
        byte[] withId = [0, .. awake];
        DeviceBattery AjazzDev(string hw, string name, bool isAsleep) => new("ajazz:" + hw, name, DeviceKind.Mouse, DeviceSource.Hid, 82) { Asleep = isAsleep, Hardware = hw };
        var ajRx = AjazzDev("249A:5C2F", "M041", true);
        check("AJAZZ / Inphic IN9: 0x10 awake/asleep/cable, passive 0xC0 with charging, model name and shadowing",
            Dongles.AjazzInfoRequest() is { Length: 33 } ar2 && ar2[1] == 0x10 && ar2[32] == 0
            && Dongles.IsAjazz(0x249A, 0x5C2F) && Dongles.IsAjazz(0x248A, 0x5C2E) && !Dongles.IsAjazz(0x249A, 0x5B2F)
            && Dongles.AjazzCollection(2, 0x01, 0x00, 33, 33) && !Dongles.AjazzCollection(0, 0x01, 0x02, 33, 33)
            && Dongles.AjazzParseInfo(awake) == new Dongles.AjazzInfo(92, false, true, "M041")
            && Dongles.AjazzParseInfo(withId) == new Dongles.AjazzInfo(92, false, true, "M041")
            && Dongles.AjazzBattery(Dongles.AjazzParseInfo(asleep)!.Value) == new BatteryRead(82, Asleep: true)
            && Dongles.AjazzBattery(Dongles.AjazzParseInfo(asleep)!.Value, cable: true) == new BatteryRead(82)
            && Dongles.AjazzParseInfo([0x10, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 101, 1]) is null
            && Dongles.AjazzParseStatus([0xC0, 1, 55, 1]) == (true, 55, true) && Dongles.AjazzParseStatus([0x00, 0xC0, 0, 40]) == (false, 40, false)
            && Dongles.AjazzModel("M910") == "Inphic IN9" && Dongles.AjazzModel("M041") is null
            && Dongles.AjazzShadowed(ajRx, [ajRx, AjazzDev("248A:5C2E", "M041", false)])
            && !Dongles.AjazzShadowed(ajRx, [ajRx, AjazzDev("248A:5C2E", "M179", false)]));

        check("AJAZZ AJ139P V3 MC receiver: Gmouse on FF01:0010 with a 65-byte output report 0",
            Dongles.Find(0xA8A5, 0x2266, 0xFF01, "", 0, usage: 0x10, outputLength: 65, outputIds: new HashSet<byte> { 0 }) == Dongles.Protocol.Gmouse
            && Dongles.Find(0xA8A5, 0x2266, 1, "", 0, usage: 2, outputLength: 65) is null
            && Dongles.Find(0xA8A5, 0x2266, 0xFF01, "", 0, usage: 0x10, outputLength: 64) is null
            && Dongles.Find(0xA8A5, 0x2266, 0xFF01, "", 0, usage: 0x10, outputLength: 65, outputIds: new HashSet<byte> { 0xF0 }) is null
            && Dongles.Find(0xA8A5, 0x2267, 0xFF01, "AJAZZ", 0, usage: 0x10, outputLength: 65) is null);

        var nzxt = Bytes("4e 02 97 00 01 40 01 86 0f fd ff 40 01 f6 00 43 00 4d 00 64 00 1e 00 08 00 40 01");
        var nzxtCable = WithByte(nzxt, 22, 1);
        var n87 = Pad(64, 0xF0, 0x30, 0x02, 0x00, 0x02, 0x00, 0x00, 0x00, 0x41, 0x01);
        int n87Sum = 0; for (int i = 4; i < 64; i++) n87Sum += n87[i]; n87[3] = (byte)n87Sum;
        check("LINGBAO 402D, NZXT Lift Elite, Block 0x1A (CHERRY/HECATE) and VGN N87",
            Dongles.LingbaoFallbackName == "2.4G Wireless Receiver"
            && Dongles.Find(0x3151, 0x402D, 0xFFFF, "", 65, 2, 2) == Dongles.Protocol.Lingbao
            && Dongles.LingbaoBattery(Bytes("00 00 00 5f 01 00 01 02")) == new BatteryRead(95)
            && Dongles.LingbaoBattery(Bytes("00 00 00 5a 01 01 01 02")) == new BatteryRead(90, true) && Dongles.LingbaoBattery(Dongles.LingbaoRequest()) is null
            && Dongles.NzxtRequest()[..5].SequenceEqual(new byte[] { 0x4E, 0x02, 0x81, 0x00, 0xB0 })
            && Dongles.NzxtBattery(nzxt) == new BatteryRead(77) && Dongles.NzxtBattery(nzxtCable) == new BatteryRead(77, true) && Dongles.NzxtBattery(Bytes("4e e5 00 00")) is null
            && Dongles.StatusBlockBattery(Dongles.StatusBlock.Cherry, Bytes("04 00 00 1a 04 00 00 00 31 01 00 00")) == new BatteryRead(49, true)
            && Dongles.StatusBlockBattery(Dongles.StatusBlock.Hecate, Bytes("04 00 00 1a 00 00 00 00 16 01 00")) == new BatteryRead(22, true)
            && Dongles.StatusBlockBattery(Dongles.StatusBlock.Hecate, Bytes("04 aa 00 aa 00 00 00 00 ff 00 00")) is null
            && Dongles.Find(0xA8A4, 0x2355, 0xFF01, "", 0, 2, 0x10, 64, 64, -1, new HashSet<byte> { 0xF0 }) == Dongles.Protocol.Gmouse
            && Dongles.Find(0xA8A4, 0x2355, 0xFF01, "", 0, 2, 0x10, 65, 65, -1, new HashSet<byte> { 0x00 }) is null
            && Dongles.N87Battery(n87) == new BatteryRead(65, true) && Dongles.N87Battery(WithByte(n87, 3, (byte)(n87[3] + 1))) is null
            && Dongles.N87Battery(Dongles.N87Request()) is null);
    }

    private static void AsusAndSteelSeries(Action<string, bool> check)
    {
        byte[] Answer(byte id, params byte[] head) { var frame = new byte[65]; frame[0] = id; head.CopyTo(frame, 1); return frame; }
        var gladius = Asus.Find(0x0B05, 0x197F)!;
        var chakram = Asus.Find(0x0B05, 0x18E5)!;
        var azoth = Asus.Find(0x0B05, 0x1A83)!;
        var falchion = Asus.Find(0x0B05, 0x193E)!;
        var delta = Asus.Find(0x0B05, 0x1AFA)!;
        var nova = Asus.Find(0x0B05, 0x1AD3)!;

        var mouseReply = Answer(0, 0x12, 0x07, 0, 0, 64, 0, 0, 0, 0, 1);
        var mouseStandby = Answer(0, 0x12, 0x07);
        var mouseZeroChg = Answer(0, 0x12, 0x07, 0, 0, 0, 0, 0, 0, 0, 1);
        var kbReply = Answer(0, 0x12, 0x01, 0, 0, 0, 0x5F);
        var falchionReply = Answer(0, 0x12, 0x01, 0, 0, 0, 0, 0, 0, 1, 0, 70);
        var deltaReply = Answer(0xCC, 0x12, 0x07, 0, 0, 5, 89);
        var buds = Answer(0xCC, 0x12, 0x07, 0, 0, 5, 77, 60, 20);
        var omniTable = Asus.OmniTable(Bytes("01 A0 00 02 00 B0 1A 02 04 65 1B 03 02 00 00"))!;
        var omniReply = new byte[64]; Bytes("02 12 01 00 00 00 5F 02 01 00 14 5F BC 10").CopyTo(omniReply, 0);

        check("ASUS: mice (exact, 4-step, standby 0 vs charging 0, refused), keyboards, Delta II, Cetra SpeedNova earbuds, ROG Omni, and collection guards",
            Asus.Request(gladius)[..3].SequenceEqual(new byte[] { 0, 0x12, 0x07 }) && Asus.Reply(gladius, mouseReply) is BatteryRead { Percent: 64, Charging: true }
            && Asus.Reply(gladius, mouseStandby) is BatteryRead { Percent: null, Asleep: true }
            && Asus.Reply(gladius, mouseZeroChg) is BatteryRead { Percent: 0, Charging: true, Asleep: false }
            && Asus.Reply(chakram, Answer(0, 0x12, 0x07, 0, 0, 3)) is BatteryRead { Percent: 75, Accuracy: BatteryAccuracy.Steps }
            && Asus.Reply(gladius, Answer(0, 0xFF, 0xAA)) == Asus.Refused && Asus.Reply(gladius, new byte[65]) == Asus.Refused
            && Asus.Reply(gladius, Answer(0, 0x12, 0x04)) is null
            && Asus.Reply(azoth, kbReply) is BatteryRead { Percent: 95, Charging: false }
            && Asus.Reply(falchion, falchionReply) is BatteryRead { Percent: 70, Charging: true }
            && Asus.Reply(delta, deltaReply) is BatteryRead { Percent: 89 } && Asus.Charging(delta, [0xCC, 0x12, 0x08, 0, 0, 1]) == true
            && Asus.Reply(nova, buds) is BatteryRead { Percent: 60 } && Asus.Parts(nova, buds).SequenceEqual([new(BatteryPart.Left, 77, false), new(BatteryPart.Right, 60, false), new(BatteryPart.Case, 20, false)])
            && Asus.Kind(nova) == DeviceKind.Earbuds && Asus.Charging(nova, Answer(0xCC, 0x12, 0x08, 0, 0, 2)) == true
            && Asus.Collection(gladius, 0, -1, 0xFF00, 65) && !Asus.Collection(gladius, 0, -1, 0x00FF, 65) && !Asus.Collection(gladius, 1, -1, 0xFF00, 65)
            && Asus.Collection(delta, 3, -1, 0xFF00, 65) && !Asus.Collection(delta, 3, -1, 0x00FF, 65)
            && Asus.OmniTableRequest()[..3].SequenceEqual(new byte[] { 0x01, 0xA0, 0x00 }) && omniTable.Count == 2
            && omniTable[0] is { Product: 0x1AB0, ReportId: 2, Family: Asus.Family.Keyboard } && Asus.Reply(omniTable[0], omniReply) is BatteryRead { Percent: 95, Charging: false });

        var aerox = SteelSeriesMice.Find(0x1038, 0x1838)!;
        var rival = SteelSeriesMice.Find(0x1038, 0x1830)!;
        check("SteelSeries mice: Aerox steps/percent/asleep, Rival 3 layouts, interface 3 vs 0, and headset exclusion",
            SteelSeriesMice.Request(aerox).SequenceEqual(new byte[] { 0x00, 0xD2 })
            && SteelSeriesMice.Request(SteelSeriesMice.Find(0x1038, 0x183A)!).SequenceEqual(new byte[] { 0x00, 0x92 })
            && SteelSeriesMice.Battery(aerox, [0x00, 0xD2, 0x10]) == new BatteryRead(75, Accuracy: BatteryAccuracy.Steps)
            && SteelSeriesMice.Battery(aerox, [0x00, 0xD2, 0xC5]) == new BatteryRead(69, true)
            && SteelSeriesMice.Battery(aerox, [0x00, 0xD2, 0x00]) == new BatteryRead(null, Asleep: true)
            && SteelSeriesMice.Battery(rival, [0x00, 75, 0x00, 0x01]) == new BatteryRead(75, true)
            && SteelSeriesMice.Battery(rival, [0xAA, 80, 0x00, 0x00]) == new BatteryRead(80) && SteelSeriesMice.Battery(rival, [75, 0x00, 0x07]) is null
            && Dongles.Find(0x1038, 0x1838, 0xFFC0, "", 0, 3, 1, 65, 65) == Dongles.Protocol.SteelSeries
            && Dongles.Find(0x1038, 0x1838, 0xFFC0, "", 0, 0, 1, 65, 65) is null
            && Dongles.Find(0x1038, 0x1726, 0xFFC0, "", 0, 0, 1, 33, 33) == Dongles.Protocol.SteelSeries
            && Dongles.Find(0x1038, 0x12AD, 0xFFC0, "", 0, 5, 1, 33, 33) is null);
    }

    private static void Pushed(Action<string, bool> check)
    {
        check("Pushed Beken / Delux / Inphic FA6x: percent, tenths, dock charging states, model names and collection disambiguation",
            Pushes.Battery(Pushes.Kind.Beken, Bytes("03 B1 40 01 5A")) == new BatteryRead(90)
            && Pushes.Battery(Pushes.Kind.Beken, Bytes("03 10 40 03 09")) == new BatteryRead(90, true, BatteryAccuracy.Steps)
            && Pushes.Battery(Pushes.Kind.Beken, Bytes("03 B1 41 80 50")) == new BatteryRead(80, true)
            && Pushes.Battery(Pushes.Kind.Beken, Bytes("03 B1 40 01 00")) is null && Pushes.Battery(Pushes.Kind.Beken, Bytes("03 10 42 01 09")) is null
            && Pushes.Name(Pushes.Kind.Beken, Bytes("03 8E 40 01 5B")) == "AULA SC650" && Pushes.Name(Pushes.Kind.Beken, Bytes("03 10 40 01 09")) == "ATTACK SHARK X3 / R1"
            && Pushes.Battery(Pushes.Kind.Delux, Bytes("03 30 40 03 59")) == new BatteryRead(89, true)
            && Pushes.Battery(Pushes.Kind.Delux, Bytes("03 30 40 02 59")) == new BatteryRead(100)
            && Pushes.Battery(Pushes.Kind.Delux, Bytes("03 93 40 01 50")) == new BatteryRead(80) && Pushes.Battery(Pushes.Kind.Delux, Bytes("03 93 40 03 50")) is null
            && Pushes.Name(Pushes.Kind.Delux, Bytes("03 93 40 01 50")) == "Inphic IN10"
            && Pushes.Battery(Pushes.Kind.InphicZhen, Bytes("03 76 41 03 54")) == new BatteryRead(84, true)
            && Pushes.Battery(Pushes.Kind.InphicZhen, Bytes("03 71 40 02 54")) == new BatteryRead(84) && Pushes.Battery(Pushes.Kind.InphicZhen, Bytes("03 93 40 00 50")) is null
            && Pushes.Find(0x1D57, 0xFA65, 0x000A, 0, 2, 5) == Pushes.Kind.Delux && Pushes.Find(0x1D57, 0xFA65, 0xFF00, 1, 2, 5) == Pushes.Kind.InphicZhen
            && Pushes.Find(0x1D57, 0xFA60, 0x000A, 0, 2, 5) == Pushes.Kind.Beken && Pushes.Find(0x1D57, 0xFA60, 0x000A, 0, 1, 5) is null);

        byte[] RapooReport(byte state, byte level, byte link = 0x20, byte radio = 0xD2) { var r = new byte[19]; r[0] = 0x07; r[1] = link; r[7] = state; r[8] = level; r[18] = radio; return r; }
        var vt7 = Bytes("07 10 02 02 08 02 08 01 2C 00 03 08 01 13 46 01 02 00 C1");
        var ba = new HashSet<byte> { 0xBA };
        check("Rapoo pushed 0x07, Gen1 & 0xBA query: states 0..3, settling 0/1 null, radio-down asleep, VT7 naming, and ID disjointness",
            Pushes.Battery(Pushes.Kind.Rapoo, RapooReport(1, 95)) == new BatteryRead(95)
            && Pushes.Battery(Pushes.Kind.Rapoo, RapooReport(2, 60)) == new BatteryRead(60, true)
            && Pushes.Battery(Pushes.Kind.Rapoo, RapooReport(3, 100)) == new BatteryRead(100, true)
            && Pushes.Battery(Pushes.Kind.Rapoo, RapooReport(2, 1)) is null && Pushes.Battery(Pushes.Kind.Rapoo, RapooReport(1, 0)) is null
            && Pushes.Apply(Pushes.Kind.Rapoo, new BatteryRead(95), RapooReport(1, 95, radio: 0x7F)) == new BatteryRead(95, Asleep: true)
            && Pushes.Battery(Pushes.Kind.Rapoo, vt7) == new BatteryRead(44)
            && Pushes.Battery(Pushes.Kind.Rapoo, RapooReport(0, 80)) is null && Pushes.Battery(Pushes.Kind.Rapoo, RapooReport(4, 80)) is null
            && Pushes.Battery(Pushes.Kind.Rapoo, RapooReport(2, 70)[..13]) == new BatteryRead(70, true) && Pushes.Battery(Pushes.Kind.Rapoo, RapooReport(1, 70)[..8]) is null
            && Pushes.Battery(Pushes.Kind.RapooKeyboard, RapooReport(0, 80)) == new BatteryRead(80) && Pushes.Battery(Pushes.Kind.RapooKeyboard, RapooReport(1, 70)[..13]) is null
            && Pushes.RapooStatus(0x1423, 0xFF00, 0x0002, 13) && !Pushes.RapooStatus(0x1999, 0xFF00, 0x0002, 13) && Pushes.RapooStatus(0x1999, 0xFF00, 0x0002, 19)
            && Pushes.Name(Pushes.Kind.Rapoo, null, 0x1413) == "Rapoo VT7" && Pushes.Name(Pushes.Kind.Rapoo, null, 0x4613) == "Rapoo VT7"
            && Pushes.Name(Pushes.Kind.Rapoo, null, 0x1406) == "Rapoo Mouse"
            && !Pushes.RapooMice.Keys.Intersect(Pushes.RapooKeyboards).Any() && !Pushes.RapooMice.Keys.Intersect(Pushes.RapooTelinkKeyboards).Any()
            && Dongles.RapooGen1Request(cable: false).SequenceEqual(new byte[] { 0xBA, 0xA5, 0xAA, 0, 0, 0, 0, 0 })
            && Dongles.RapooGen1Battery(Bytes("BA 01 02 37 00")) == new BatteryRead(55, true) && Dongles.RapooGen1Battery(Bytes("BA 02 01 37 00")) is null
            && Dongles.Find(0x24AE, 0x1231, 0xFF00, "", 0, 1, 1, 33, 33) == Dongles.Protocol.RapooGen1
            && Dongles.Find(0x24AE, 0x1870, 0xFF00, "", 0, 1, 0x0E, 32, 32, 3, ba) == Dongles.Protocol.RapooQuery
            && Dongles.Find(0x24AE, 0x1870, 0x0001, "", 0, 1, 0x06, 9, 2, 0, ba) is null && Dongles.Find(0x24AE, 0x14A5, 0xFF00, "", 0, 1, 0x0E, 33, 33, -1, ba) is null);

        var steam = new byte[15]; steam[0] = 0x43; steam[1] = 2; steam[2] = 55;
        check("Pushed AULA G9, Steam puck, JBL Quantum 910, PULSE 3D and Cloud Flight 2 stateful Apply",
            Pushes.Battery(Pushes.Kind.AulaG9, Bytes("AB 47 4D 86 00 00 50 02")) == new BatteryRead(80, true) && Pushes.Battery(Pushes.Kind.AulaG9, Bytes("AB 47 4D 86 00 00 00 00")) is null
            && Pushes.Battery(Pushes.Kind.SteamPuck, steam) == new BatteryRead(55, true)
            && Pushes.Apply(Pushes.Kind.SteamPuck, new BatteryRead(55, true), [0x79, 0x01]) == new BatteryRead(55, Asleep: true)
            && Pushes.Apply(Pushes.Kind.SteamPuck, new BatteryRead(55, Asleep: true), [0x46, 0x02]) == new BatteryRead(55)
            && Pushes.Apply(Pushes.Kind.Jbl, null, [0x08, 0x1E]) == new BatteryRead(30) && Pushes.Apply(Pushes.Kind.Jbl, new BatteryRead(30), [0x09, 0x00]) == new BatteryRead(30, Asleep: true)
            && Pushes.Apply(Pushes.Kind.Pulse3D, null, Bytes("B0 00 00 50 08 00 00 00")) == new BatteryRead(80, Accuracy: BatteryAccuracy.Steps)
            && Pushes.Apply(Pushes.Kind.Pulse3D, new BatteryRead(80, Accuracy: BatteryAccuracy.Steps), Bytes("B0 00 00 80 08 00 00 00")) == new BatteryRead(80, true, BatteryAccuracy.Steps)
            && Pushes.Apply(Pushes.Kind.Pulse3D, new BatteryRead(80, Accuracy: BatteryAccuracy.Steps), Bytes("B0 00 00 50 00 00 00 00")) == new BatteryRead(80, Accuracy: BatteryAccuracy.Steps, Asleep: true)
            && Pushes.Apply(Pushes.Kind.CloudFlight2, null, Bytes("fb 13 00 28 5f")) == new BatteryRead(40)
            && Pushes.Apply(Pushes.Kind.CloudFlight2, new BatteryRead(40), Bytes("fb 09 01")) == new BatteryRead(40, true)
            && Pushes.Apply(Pushes.Kind.CloudFlight2, new BatteryRead(95, true), Bytes("fb 0a 00")) == new BatteryRead(95, true, Asleep: true)
            && Pushes.Apply(Pushes.Kind.CloudFlight2, null, Bytes("51 02 2c 00 1a 00 0e c0")) == new BatteryRead(44));
    }

    private static void Corsairs(Action<string, bool> check)
    {
        var darkCore = Corsair.Find(0x1B1C, 0x1B7F)!;
        var virtuoso = Corsair.Find(0x1B1C, 0x0A3E)!;
        check("Corsair Bragi & Slipstream: framed/bare requests, tenths parsing, routes, AsksCharging policy and Void 0xFFC5",
            Corsair.Request(darkCore, Corsair.Level) is { Length: 65 } dc && dc[..4].SequenceEqual(new byte[] { 0x00, 0x09, 0x02, 0x0F })
            && Corsair.Request(virtuoso, Corsair.ChargeState, Corsair.RouteReceiver)[..4].SequenceEqual(new byte[] { 0x02, 0x08, 0x02, 0x10 })
            && Corsair.Percent(Bytes("01 02 00 26 02 00")) == 55 && Corsair.Percent(Bytes("01 01 02 00 fd 02 00")) == 76
            && Corsair.Percent(Bytes("01 02 00 00 00 00")) is null && Corsair.Percent(Bytes("01 02 00 70 17 00")) is null
            && Corsair.Value(Bytes("01 00 02 00 4C 03"), Corsair.RouteReceiver) == 844 && Corsair.Value(Bytes("01 00 02 00 4C 03")) is null
            && Corsair.Charging(Bytes("01 01 02 00 01 00")) == true && Corsair.Charging(Bytes("01 01 02 00 02 00")) == false
            && Corsair.Routes(Corsair.Find(0x1B1C, 0x0A3D)!).SequenceEqual(new byte[] { 0x08, 0x09 })
            && Corsair.Routes(virtuoso).SequenceEqual(new byte[] { 0x09, 0x08 })
            && Corsair.AsksCharging(Corsair.Find(0x1B1C, 0x0A40)!) && Corsair.AsksCharging(Corsair.Find(0x1B1C, 0x0A62)!)
            && !Corsair.AsksCharging(Corsair.Find(0x1B1C, 0x2A08)!) && !Corsair.AsksCharging(Corsair.Find(0x1B1C, 0x0A97)!)
            && BrandFamilies.Find(BrandFamilyTests.Shape(0x1B1C, 0x0A55, 0xFFC5, 1, input: 5, outputIds: [0xC9])) is { Family.Brand: "Corsair Void", Ways.Count: 1 }
            && BrandFamilies.Find(BrandFamilyTests.Shape(0x1B1C, 0x1B27, 0xFFC5, 1, input: 5, output: 2, outputIds: [0xC9])) is { Family.Brand: "Corsair Void" }
            && BrandFamilies.Find(BrandFamilyTests.Shape(0x1B1C, 0x0A55, 0xFF42, 1, input: 5, outputIds: [0xC9])) is null
            && CorsairVoid.Battery(Bytes("64 00 C8 B1 01")) == new BatteryRead(72) && CorsairVoid.Battery(Bytes("64 00 32 B1 05")) == new BatteryRead(50, true)
            && CorsairVoid.Battery(Bytes("64 00 32 B1 00")) == new BatteryRead(null, Asleep: true) && CorsairVoid.Battery(Bytes("64 00 32 B1 03")) is null
            && CorsairVoid.Battery(CorsairVoid.Request()) is null);
    }

    private static void HeadsetReplies(Action<string, bool> check)
    {
        byte[] Pro(byte level, byte state) { var r = new byte[31]; r[0] = 0x06; r[1] = 0xB0; r[6] = level; r[15] = state; return r; }
        check("Classic SteelSeries headsets: Arctis 7 (linked/plain), Arctis 9, Nova 7 (link 02 asleep), Nova Pro, GameDAC 1280 excluded and interface guards",
            Headsets.Find(0x1038, 0x12AD) == Headsets.Kind.Arctis7Linked && Headsets.Find(0x1038, 0x1260) == Headsets.Kind.Arctis7
            && Headsets.Find(0x1038, 0x12C2) == Headsets.Kind.Arctis9 && Headsets.Find(0x1038, 0x12E0) == Headsets.Kind.NovaPro
            && Headsets.Find(0x1038, 0x1280) is null && SteelSeriesHeadsets.Find(0x1280) is null
            && Headsets.Reads(Headsets.Kind.Arctis7Linked, 5, 0xFF00, 1) && !Headsets.Reads(Headsets.Kind.Arctis7Linked, 3, 0xFF00, 1)
            && Headsets.Reads(Headsets.Kind.NovaPro, 3, 0xFFC0, 1) && !Headsets.Reads(Headsets.Kind.NovaPro, 5, 0xFF00, 1) && Headsets.AsksOne(Headsets.Kind.NovaPro)
            && Headsets.Connected(Headsets.Kind.Arctis7Linked, Bytes("06 14 03 00")) == true && Headsets.Connected(Headsets.Kind.Arctis7Linked, Bytes("06 14 01 00")) == false
            && Headsets.Battery(Headsets.Kind.Arctis7Linked, Bytes("06 18 50 00")) == new BatteryRead(80)
            && Headsets.Battery(Headsets.Kind.Arctis7Linked, Bytes("06 18 C8 00")) == new BatteryRead(100)
            && Headsets.Battery(Headsets.Kind.Arctis7, Bytes("06 18 00 00")) == new BatteryRead(null, Asleep: true)
            && Headsets.Battery(Headsets.Kind.Arctis9, Bytes("AA 01 00 9A 01")) == new BatteryRead(100, true)
            && Headsets.Battery(Headsets.Kind.Arctis9, Bytes("AA 01 00 64 00")) == new BatteryRead(0)
            && Headsets.Battery(Headsets.Kind.Arctis9, Bytes("55 01 00 80 00")) == new BatteryRead(null, Asleep: true)
            && Headsets.Battery(Headsets.Kind.Nova7Percent, Bytes("B0 03 50 03")) == new BatteryRead(80)
            && Headsets.Battery(Headsets.Kind.Nova7Percent, Bytes("B0 02 50 03")) == new BatteryRead(null, Asleep: true)
            && Headsets.Battery(Headsets.Kind.Nova7Steps, Bytes("B0 00 03 01")) == new BatteryRead(75, true, BatteryAccuracy.Steps)
            && Headsets.Battery(Headsets.Kind.Nova7Steps, Bytes("B0 00 09 03")) is null
            && Headsets.Battery(Headsets.Kind.NovaPro, Pro(5, 0x02)) == new BatteryRead(62, true, BatteryAccuracy.Steps)
            && Headsets.Battery(Headsets.Kind.NovaPro, Pro(5, 0x01)) == new BatteryRead(null, Asleep: true)
            && Headsets.Battery(Headsets.Kind.NovaPro, Pro(9, 0x08)) is null);

        var kingston = Headsets.Kind.CloudIIKingston;
        check("HyperX headsets: Cloud II Kingston/HP, Cloud Alpha (connection + battery), Cloud Flight voltage, Cloud III/III S and Cloud Alpha 2",
            Headsets.Find(0x0951, 0x1718) == kingston && Headsets.Reads(kingston, -1, 0xFF13, 1) && !Headsets.Reads(kingston, -1, 0xFF00, 1)
            && Headsets.Battery(kingston, Bytes("0B 00 BB 02 00 0F 50 4B")) == new BatteryRead(75)
            && Headsets.Charging(kingston, Bytes("0B 00 BB 03 02")) == true && Headsets.Charging(kingston, Bytes("0B 00 BB 03 07")) is null
            && Headsets.Battery(Headsets.Kind.CloudII, [0x06, 0xFF, 0xBB, 0x02, 0, 0x0F, 0xA0, 81]) == new BatteryRead(81)
            && Headsets.Connected(Headsets.Kind.CloudAlpha, [0x21, 0xBB, 0x03, 0x02]) == true && Headsets.Connected(Headsets.Kind.CloudAlpha, [0x21, 0xBB, 0x03, 0x01]) == false
            && Headsets.Battery(Headsets.Kind.CloudAlpha, [0x21, 0xBB, 0x0B, 58]) == new BatteryRead(58) && Headsets.Charging(Headsets.Kind.CloudAlpha, [0x21, 0xBB, 0x0C, 1]) == true
            && Headsets.Battery(Headsets.Kind.CloudFlight, [0x21, 0xFF, 0x05, 0x0E, 0xA0]) is { Accuracy: BatteryAccuracy.Voltage, Percent: 29 }
            && Headsets.Battery(Headsets.Kind.CloudFlight, [0x21, 0xFF, 0x05, 0x10, 0x40]) is { Charging: true, Percent: null }
            && Headsets.Find(0x03F0, 0x0FCC) == Headsets.Kind.CloudIII && Headsets.Battery(Headsets.Kind.CloudIII, Bytes("66 89 0e d7 30 00")) == new BatteryRead(48)
            && Headsets.Charging(Headsets.Kind.CloudIII, Bytes("66 8a 02 00")) == true && Headsets.Charging(Headsets.Kind.CloudIII, Bytes("66 8a 00 00")) == false
            && Headsets.Battery(Headsets.Kind.CloudIIIS, Bytes("0c 02 03 01 00 06 37")) == new BatteryRead(55)
            && Headsets.Battery(Headsets.Kind.CloudIIIS, Bytes("0d 00 00 00 01 3c")) == new BatteryRead(60)
            && Headsets.Charging(Headsets.Kind.CloudIIIS, Bytes("0d 00 00 00 0a 02")) == true
            && Headsets.Reads(Headsets.Kind.CloudAlpha2, -1, 0xFF13, 0xFF00) && !Headsets.Reads(Headsets.Kind.CloudAlpha2, -1, 0xFF13, 0x0001)
            && Headsets.Battery(Headsets.Kind.CloudAlpha2, Bytes("51 02 43 00 1a 00 80")) == new BatteryRead(67, true)
            && Headsets.Battery(Headsets.Kind.CloudAlpha2, Bytes("61 02 43 00 1a 00 80")) is null);
    }

    private static void ControllersAndUsages(Action<string, bool> check)
    {
        var usb = new byte[64]; usb[0] = 0x01; usb[53] = 0x07;
        var bt = new byte[78]; bt[0] = 0x31; bt[54] = 0x15;
        var full = new byte[64]; full[0] = 0x01; full[53] = 0x2A;
        var padded = new byte[78]; padded[0] = 0x01;
        var ds4 = new byte[64]; ds4[0] = 0x01; ds4[30] = 0x08;
        var ds4Cable = new byte[78]; ds4Cable[0] = 0x11; ds4Cable[32] = 0x1B;
        var ds4Charging = (byte[])ds4Cable.Clone(); ds4Charging[32] = 0x15;
        var ds4Short = new byte[547]; ds4Short[0] = 0x01;
        check("PlayStation DualSense & DualShock 4: USB/BT reports and padded short BT report rejected",
            PlayStation.Battery(0x0CE6, usb, bluetooth: false) == new BatteryRead(75)
            && PlayStation.Battery(0x0CE6, bt, bluetooth: true) == new BatteryRead(55, true)
            && PlayStation.Battery(0x0CE6, full, bluetooth: false) == new BatteryRead(100)
            && PlayStation.Battery(0x0CE6, padded, bluetooth: true) is null
            && PlayStation.Battery(0x09CC, ds4, bluetooth: false) == new BatteryRead(85)
            && PlayStation.Battery(0x09CC, ds4Cable, bluetooth: true) == new BatteryRead(100)
            && PlayStation.Battery(0x09CC, ds4Charging, bluetooth: true) == new BatteryRead(55, true)
            && PlayStation.Battery(0x09CC, ds4Short, bluetooth: true) is null);

        check("HID usages & scaling: byte-swapped vendor pages, standard battery usages (incl. 0x85:0x64) and logical range scaling",
            UsagePages.Is(0x00FF, 0xFF00) && UsagePages.Vendor(0x00FF) && UsagePages.Vendor(0xA0FF)
            && !UsagePages.Vendor(0x0001) && !UsagePages.Vendor(0x000C) && !UsagePages.Vendor(0x0085)
            && HidBattery.IsBattery(0x06, 0x20) && HidBattery.IsBattery(0x0D, 0x3B) && HidBattery.IsBattery(0x85, 0x64) && HidBattery.IsBattery(0x85, 0x66)
            && !HidBattery.IsBattery(0x01, 0x02)
            && HidBattery.Percent(50, 0, 100) == 50 && HidBattery.Percent(3, 0, 4) == 75 && HidBattery.Percent(300, 0, 255) is null);
    }

    private static void Apple(Action<string, bool> check)
    {
        byte[] pro = [0x07, 0x19, 0x01, 0x0E, 0x20, 0x2B, 0x86, 0x43, 0, 0];
        byte[] flipped = [0x07, 0x19, 0x01, 0x0E, 0x20, 0x0B, 0x86, 0x1F, 0, 0];
        byte[] max = [0x07, 0x19, 0x01, 0x0A, 0x20, 0x2B, 0x07, 0x1F, 0, 0];
        byte[] four = [0x07, 0x19, 0x01, 0x19, 0x20, 0x2B, 0x86, 0x43, 0, 0];
        byte[] maxUsbC = [0x07, 0x19, 0x01, 0x1F, 0x20, 0x2B, 0x07, 0x1F, 0, 0];
        byte[] unknownBuds = [0x07, 0x19, 0x01, 0x99, 0x20, 0x2B, 0x86, 0x43, 0, 0];
        byte[] loneLow = [0x07, 0x19, 0x01, 0x99, 0x20, 0x2B, 0xF7, 0x1F, 0, 0];
        byte[] loneHigh = [0x07, 0x19, 0x01, 0x99, 0x20, 0x2B, 0x7F, 0x2F, 0, 0];
        check("AirPods advertisements: earbuds parts, flipped swap, single-piece Max, unknown model fallback and model naming",
            AppleAdvert.Model(pro) == "AirPods Pro" && AppleAdvert.Parts(pro) is [PartBattery { Part: BatteryPart.Left, Percent: 60, Charging: false },
                PartBattery { Part: BatteryPart.Right, Percent: 80, Charging: false }, PartBattery { Part: BatteryPart.Case, Percent: 30, Charging: true }]
            && AppleAdvert.Parts(flipped) is [PartBattery { Part: BatteryPart.Left, Percent: 80, Charging: false }, PartBattery { Part: BatteryPart.Right, Percent: 60, Charging: true }]
            && AppleAdvert.Model(max) == "AirPods Max" && AppleAdvert.Single(max) == new BatteryRead(70, true, BatteryAccuracy.Steps)
            && AppleAdvert.Model(four) == "AirPods 4" && AppleAdvert.Product(maxUsbC) == "AirPods Max USB-C"
            && AppleAdvert.Model(unknownBuds) is null && AppleAdvert.Parts(unknownBuds) is { Count: 3 }
            && AppleAdvert.Single(loneLow) == new BatteryRead(70, true, BatteryAccuracy.Steps) && AppleAdvert.Single(loneHigh) == new BatteryRead(70, true, BatteryAccuracy.Steps)
            && AppleAdvert.Shown("AirPods", "AirPods 4") == "AirPods 4" && AppleAdvert.Shown("Koooki's AirPods", "AirPods 4") == "Koooki's AirPods"
            && AppleAdvert.Parts([0x10, 0x05, 0, 0, 0, 0, 0, 0]) is null);

        // Regression (#415): renamed AirPods owned by Apple VID 004C on Earbuds/Headphones, never Trackpad/iPhone/other vendor.
        static DeviceBattery BtDev(string name, DeviceKind kind, string? hw, string? addr = "AABBCCDDEEFF")
            => new("bt:x", name, kind, DeviceSource.Bluetooth, null) { Address = addr, Hardware = hw };
        check("AirPods ownership & family fit (#415): renamed AirPods by 004C audio kind, excluding non-audio/other vendors",
            AppleAdvert.Owns(BtDev("Koooki's AirPods Pro", DeviceKind.Earbuds, null))
            && AppleAdvert.Owns(BtDev("我的耳机 - Find My", DeviceKind.Headphones, "004C:2027"))
            && !AppleAdvert.Owns(BtDev("Magic Trackpad", DeviceKind.Mouse, "004C:0265"))
            && !AppleAdvert.Owns(BtDev("iPhone", DeviceKind.Phone, "004C:0000"))
            && !AppleAdvert.Owns(BtDev("WH-1000XM5", DeviceKind.Headphones, "054C:0CE0"))
            && !AppleAdvert.Owns(BtDev("AirPods", DeviceKind.Earbuds, "004C:2014", addr: null))
            && AppleAdvert.Fits("AirPods Pro", "Koooki's AirPods Pro") && !AppleAdvert.Fits("AirPods Pro", "Powerbeats Pro")
            && AppleAdvert.Fits("AirPods Pro", "我的耳机 - Find My") && AppleAdvert.Fits(null, "Powerbeats Pro"));

        // Regression (#415): renamed AirPods 3 showed the headphones of their Bluetooth class; the advertisement's model tells
        // the kind, and the roster keeps it for the device also while the buds are quiet in their case.
        byte[] three = [0x07, 0x19, 0x01, 0x13, 0x20, 0x2B, 0x87, 0x43, 0, 0];
        byte[] studio = [0x07, 0x19, 0x01, 0x17, 0x20, 0x2B, 0x07, 0x1F, 0, 0];
        var renamed = new DeviceBattery("bt:AABBCCDDEEFF", "我的耳机 - Find My", DeviceKind.Headphones, DeviceSource.Bluetooth, null) { Address = "AABBCCDDEEFF", Hardware = "004C:2013" };
        var told = new Dictionary<string, DeviceKind> { ["bt:AABBCCDDEEFF"] = DeviceKind.Earbuds };
        check("AirPods kind from the advertisement (#415): in-ear and over-ear models, unknown models, and the roster keeping it",
            AppleAdvert.Kind(three) == DeviceKind.Earbuds && AppleAdvert.Kind(pro) == DeviceKind.Earbuds && AppleAdvert.Kind(four) == DeviceKind.Earbuds
            && AppleAdvert.Kind(max) == DeviceKind.Headphones && AppleAdvert.Kind(maxUsbC) == DeviceKind.Headphones && AppleAdvert.Kind(studio) == DeviceKind.Headphones
            && AppleAdvert.Kind(unknownBuds) == DeviceKind.Earbuds && AppleAdvert.Kind(loneLow) is null && AppleAdvert.Kind([0x10, 0x05, 0, 0, 0, 0, 0, 0]) is null
            && DeviceRoster.Merge([renamed], told: told) is [{ Kind: DeviceKind.Earbuds }]
            && DeviceRoster.Merge([renamed, renamed with { Source = DeviceSource.Apple, Percent = 70 }], told: told) is [{ Kind: DeviceKind.Earbuds, Percent: 70 }]
            && DeviceRoster.Merge([renamed]) is [{ Kind: DeviceKind.Headphones }]);

        // Apple Magic Trackpad / Mouse / Keyboard (merged from AppleMagicTests).
        var rep90 = new HashSet<byte> { 0x90 };
        check("Apple Magic: BT (004C) & USB (05AC) trackpad/mouse/keyboard matching, AA-cell exclusion, 0x90 report parsing and BT roster merge",
            AppleMagic.Find(0x004C, 0x0265) is { Name: "Magic Trackpad", Kind: DeviceKind.Mouse }
            && AppleMagic.Find(0x05AC, 0x0323) is not null && AppleMagic.Find(0x004C, 0x029C) is { Kind: DeviceKind.Keyboard }
            && AppleMagic.Find(0x05AC, 0x030D) is null && AppleMagic.Find(0x004C, 0x024F) is null && AppleMagic.Find(0x046D, 0x0265) is null
            && AppleMagic.Collection(0x004C, 0x0265, rep90, 3) && !AppleMagic.Collection(0x004C, 0x0265, new HashSet<byte> { 0x31 }, 64)
            && !AppleMagic.Collection(0x004C, 0x0265, rep90, 2)
            && AppleMagic.Battery([0x90, 0x03, 0x64]) == new BatteryRead(100, Charging: true)
            && AppleMagic.Battery([0x90, 0x04, 0x5F]) == new BatteryRead(95)
            && AppleMagic.Battery([0x90, 0x02, 0x2A, 0, 0, 0, 0, 0]) == new BatteryRead(42, Charging: true)
            && AppleMagic.Battery([0x9B, 0x03, 0x64]) is null && AppleMagic.Battery([0x90, 0x00, 0x65]) is null && AppleMagic.Battery([]) is null
            && Devices.AddressIn(@"BTHENUM\{00001124-0000-1000-8000-00805F9B34FB}_VID&0002004C_PID&0265\9&73B8B28&0&D0C050CC8C4D_C00000000") == "D0C050CC8C4D"
            && DeviceRoster.Merge([
                new DeviceBattery("bt:D0C050CC8C4D", "Magic Trackpad", DeviceKind.Mouse, DeviceSource.Bluetooth, null) { Address = "D0C050CC8C4D", Hardware = "004C:0265" },
                new DeviceBattery("apple:004C:0265", "Magic Trackpad", DeviceKind.Mouse, DeviceSource.Hid, 74) { Address = "D0C050CC8C4D", Hardware = "004C:0265" },
            ]) is [{ Key: "bt:D0C050CC8C4D", Percent: 74 }]);
    }
}
