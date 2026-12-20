using BrimDeck.Core;

// Fast Pair's Message Stream (FastPairBuds), fed messages that earbuds sent: the specification's example, a OnePlus Buds Z2
// (BudsLink issue #50), a Redmi Buds 6 Lite (issue #63), a JBL Wave Buds 2 and a Redmi Buds 5 (omarchy-headphones captures).
static class BudsFastPairTests
{
    private static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", ""));
    private static IBudsSession Start() => FastPairBuds.Protocols.Single().Start();

    private static IBudsSession Fed(string messages)
    {
        var session = Start();
        session.Feed(Hex(messages));
        return session;
    }

    public static void Run(Action<string, bool> check)
    {
        var session = Start();
        check("Fast Pair: nothing is sent", session.Opening.Count == 0 && session.Feed(Hex("03 03 00 03 57 41 7f")).Count == 0);
        check("Fast Pair: the specification's example, the case not known",
            session.Done && !session.Single
            && session.Parts is [{ Part: BatteryPart.Left, Percent: 87, Charging: false }, { Part: BatteryPart.Right, Percent: 65, Charging: false }]);

        // OnePlus Buds Z2: model ID, BLE address, battery, as one read and byte by byte.
        const string OnePlus = "03 01 00 03 11 48 28" + "03 02 00 06 47 6e a2 c7 b9 9c" + "03 03 00 03 64 64 46";
        session = Fed(OnePlus);
        check("Fast Pair OnePlus Buds Z2: the battery after the model and the address",
            session.Done && session.Parts is [{ Part: BatteryPart.Left, Percent: 100 }, { Part: BatteryPart.Right, Percent: 100 }, { Part: BatteryPart.Case, Percent: 70, Charging: false }]);
        session = Start();
        foreach (var b in Hex(OnePlus)) session.Feed([b]);
        check("Fast Pair OnePlus Buds Z2: fed byte by byte", session.Done && session.Parts is [{ Percent: 100 }, { Percent: 100 }, { Percent: 70 }]);
        session = Start();
        session.Feed(Hex("03 01 00 03 11 48 28 03 03 00"));
        check("Fast Pair: half a message is held", !session.Done);
        session.Feed(Hex("03 64 64 46"));
        check("Fast Pair: and read when the rest arrives", session.Done && session.Parts.Count == 3);

        session = Fed("03 03 00 03 1d 15 ff");
        check("Fast Pair Redmi Buds 6 Lite: the case at 0xFF (not supported) is left out",
            session.Done && session.Parts is [{ Part: BatteryPart.Left, Percent: 29 }, { Part: BatteryPart.Right, Percent: 21 }]);

        session = Fed("03 03 00 03 32 3c 64");
        check("Fast Pair JBL Wave Buds 2", session.Parts is [{ Percent: 50 }, { Percent: 60 }, { Part: BatteryPart.Case, Percent: 100 }]);
        session = Fed("03 03 00 03 7f 0a a2");
        check("Fast Pair JBL Wave Buds 2: a bud not known, the case charging",
            session.Parts is [{ Part: BatteryPart.Left, Percent: null }, { Part: BatteryPart.Right, Percent: 10, Charging: false }, { Part: BatteryPart.Case, Percent: 34, Charging: true }]);

        // Values not taken: the Redmi Buds 5's two-byte and one-byte messages, the JLab's three zeros, nothing but unknowns,
        // levels over 100, other messages of group 3 (remaining time, 03 04).
        check("Fast Pair: a two-byte battery is passed over", !Fed("03 03 00 02 94 94").Done);
        check("Fast Pair: the Redmi Buds 5's lone 0xFE is passed over", !Fed("03 03 00 01 fe").Done);
        check("Fast Pair: three zeros are not a reading", !Fed("03 03 00 03 00 00 00").Done && !Fed("03 03 00 03 80 80 00").Done);
        check("Fast Pair: no bud known is not a reading", !Fed("03 03 00 03 7f ff 50").Done && !Fed("03 03 00 03 65 e6 50").Done);
        check("Fast Pair: other messages are passed over", !Fed("03 04 00 01 f0" + "01 01 00 00" + "03 09 00 05 31 2e 30 2e 30").Done);

        session = Fed("03 03 00 02 94 94" + "03 03 00 03 64 64 46");
        check("Fast Pair: a good message after a bad one", session.Done && session.Parts.Count == 3);
        session = Fed("03 03 00 03 41 c2 7f" + "03 03 00 03 10 10 10");
        check("Fast Pair: the first reading is kept",
            session.Parts is [{ Percent: 65, Charging: false }, { Percent: 66, Charging: true }]);

        check("Fast Pair: one value alone is not taken", !Fed("03 03 00 01 c8").Done);

        session = Start();
        session.Feed(Hex("ff ff ff ff"));
        session.Feed(Hex("03 03 00 03 64 64 46"));
        check("Fast Pair: a length no message has is dropped, and reading goes on", session.Done && session.Parts.Count == 3);

        var claims = FastPairBuds.Protocols.Single().Claims;
        check("Fast Pair: any name is claimed", claims("OnePlus Buds Z2") && claims("JBL Wave Buds 2") && claims("Redmi Buds 6 Lite") && claims("My earbuds") && claims(""));
        check("Fast Pair: Redmi Buds 5 is not", !claims("Redmi Buds 5") && !claims("Xiaomi Redmi Buds 5 Pro"));
        check("Fast Pair: its service", FastPairBuds.Protocols.Single().Services.SequenceEqual([FastPairBuds.Service]));
        check("Fast Pair: tried after every other protocol", BudsLinks.All.Last().Id == "fastpair");
    }
}
