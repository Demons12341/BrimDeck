using BrimDeck.Core;

static class BudsHuaweiTests
{
    private static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", ""));
    private static IBudsSession Start(string name) => HuaweiBuds.Protocols.Single(p => p.Claims(name)).Start();

    public static void Run(Action<string, bool> check)
    {
        var read = Hex("5A 00 09 00 01 08 01 00 02 00 03 00 FB B9");
        var empty = Hex("5A 00 03 00 01 08 DF 73");
        check("Huawei and Honor use only standard SPP", HuaweiBuds.Protocols.All(p =>
            p.Services is [var service] && service == new Guid("00001101-0000-1000-8000-00805F9B34FB")));
        foreach (string name in new[] { "Huawei FreeBuds Pro 3 (A1B2)", "FreeBuds 4i", "华为 FreeClip 2 典藏版", "FreeArc",
            "HONOR Earbuds 2 Lite", "荣耀Earbuds S2", "HONOR Earbuds X3i", "荣耀Earbuds 3i 尊享版", "HONOR Earbuds X5" })
        {
            var session = Start(name);
            check($"Huawei: {name} asks for tags 1, 2 and 3", !session.Done && !session.Single && session.Parts.Count == 0
                && session.Opening is [var request] && request.SequenceEqual(read));
        }
        foreach (string name in new[] { "HONOR CHOICE Earbuds X5", "Honor Choice Earbuds X5 Pro", "荣耀亲选 Earbuds X5 Pro", "荣耀亲选 CHOICE X5" })
        {
            var session = Start(name);
            check($"Honor: {name} asks without tags", !session.Single && session.Opening is [var request] && request.SequenceEqual(empty));
        }
        foreach (string name in new[] { "HONOR CHOICE Earbuds X5s Pro", "荣耀亲选 X5s Pro", "HONOR Earbuds X3", "Earbuds X5",
            "HONOR Earbuds X5 Pro", "HUAWEI FreeBuds 5i", "FreeBuds SE 3", "FreeLace", "HUAWEI Watch", "Other FreeBuds 3" })
            check($"Huawei: leaves {name} alone", !HuaweiBuds.Protocols.Any(p => p.Claims(name)));

        // EZBuds, FreeClip 2 on Windows. Overall 96, plus three separate levels and extra fields.
        var clip = Hex("5A 00 1B 00 01 08 01 01 60 02 03 63 60 45 03 03 00 00 00 04 02 14 0A 05 02 00 00 06 01 0A CB FB");
        var buds = Start("HUAWEI FreeClip 2");
        check("Huawei: FreeClip 2 reads the parts, with no reply", buds.Feed(clip).Count == 0 && buds.Done
            && buds.Parts is [{ Part: BatteryPart.Left, Percent: 99, Charging: false }, { Part: BatteryPart.Right, Percent: 96, Charging: false },
                { Part: BatteryPart.Case, Percent: 69, Charging: false }]);
        var split = Start("FreeClip 2");
        bool quiet = true;
        foreach (byte b in clip) quiet &= !split.Done && split.Parts.Count == 0 && split.Feed([b]).Count == 0;
        check("Huawei: even the final CRC byte is required", quiet && split.Done && split.Parts.SequenceEqual(buds.Parts));

        // EncoDeck HonorTests fixture, also framed as a battery change.
        var reply = Hex("5A 00 0D 00 01 08 02 03 50 46 3C 03 03 00 01 00 14 A9");
        var change = Hex("5A 00 0D 00 01 27 02 03 50 46 3C 03 03 00 01 00 35 E0");
        var honor = Start("HONOR CHOICE Earbuds X5");
        check("Honor: CHOICE reads the same per-part fields", honor.Feed(reply).Count == 0 && honor.Done
            && honor.Parts is [{ Percent: 80, Charging: false }, { Percent: 70, Charging: true }, { Percent: 60, Charging: false }]);
        var push = Start("荣耀Earbuds S2");
        var unrelated = Hex("5A 00 08 00 01 07 02 03 50 46 3C 9B 2E");
        check("Honor: ignores another command before 0127, stops at the first reading",
            push.Feed([.. unrelated, .. change, .. clip]).Count == 0 && push.Done && push.Parts.SequenceEqual(honor.Parts));

        // OpenFreebuds test_battery.py, legacy overall-only report.
        var overall = Hex("5A 00 09 00 01 08 01 01 40 03 01 00 ED 2E");
        foreach (string name in new[] { "FreeBuds Studio", "HUAWEI FreeLace Pro", "FreeLace Pro 2" })
        {
            var one = Start(name);
            check($"Huawei: {name} reads one level", one.Opening is [var request] && request.SequenceEqual(read)
                && one.Feed(overall).Count == 0 && one.Done && one.Single
                && one.Parts is [{ Part: BatteryPart.Left, Percent: 64, Charging: false }]);
        }
        var headset = Start("FreeBuds Studio");
        check("Huawei: a one-piece headset can report one charging flag",
            headset.Feed(Hex("5A 00 09 00 01 08 02 01 54 03 01 01 E2 B9")).Count == 0
            && headset.Done && headset.Parts is [{ Part: BatteryPart.Left, Percent: 84, Charging: true }]);

        var partial = Start("FreeBuds Pro 4");
        var bad = (byte[])clip.Clone();
        bad[^1] ^= 1;
        check("Huawei: no reading from overall only, bad CRC, truncated TLV, command result or all unknown levels",
            partial.Feed([.. overall, .. bad, .. Hex("5A 00 0B 00 01 08 02 03 50 46 3C 03 03 01 2C C8"),
                .. Hex("5A 00 0E 00 01 08 02 03 50 46 3C 7F 04 00 01 86 A0 35 EF"),
                .. Hex("5A 00 08 00 01 08 02 03 FF 65 FE 65 3B")]).Count == 0 && !partial.Done && partial.Parts.Count == 0);
        check("Huawei: unknown flags and absent levels never show charging",
            partial.Feed(Hex("5A 00 0D 00 01 08 02 03 41 FF 65 03 03 02 01 01 F1 41")).Count == 0 && partial.Done
            && partial.Parts is [{ Percent: 65, Charging: false }, { Percent: null, Charging: false }]);
        var right = Start("FreeBuds 7");
        check("Huawei: two levels without a case, after an invalid length",
            right.Feed(Hex("5A FF FF 5A 00 0B 00 01 27 02 02 FF 64 03 02 00 01 59 79")).Count == 0 && right.Done
            && right.Parts is [{ Part: BatteryPart.Left, Percent: null }, { Part: BatteryPart.Right, Percent: 100, Charging: true }]);
        var caseOnly = Start("FreeClip");
        check("Huawei: a known case alone does not imply a headset",
            caseOnly.Feed(Hex("5A 00 0D 00 01 08 02 03 FF FF 64 03 03 00 00 01 CC FC")).Count == 0 && caseOnly.Done
            && !caseOnly.Single && caseOnly.Parts is [{ Part: BatteryPart.Case, Percent: 100, Charging: true }]);
        var zero = Start("HONOR Earbuds X5");
        check("Honor: zero is in range, one charging flag cannot identify a bud",
            zero.Feed(Hex("5A 00 0B 00 01 08 02 03 00 32 00 03 01 01 CD 65")).Count == 0 && zero.Done
            && zero.Parts is [{ Percent: 0, Charging: false }, { Percent: 50, Charging: false }, { Percent: 0, Charging: false }]);
    }
}
