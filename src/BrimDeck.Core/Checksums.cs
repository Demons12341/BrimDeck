namespace BrimDeck.Core;

// The CRC-16 forms device protocols use, each from the start value its protocol names; none takes a final xor.
public static class Checksums
{
    // Polynomial 0x1021, most significant bit first: CRC-16/XMODEM from 0, CRC-16/CCITT-FALSE from 0xFFFF.
    public static ushort Crc16Ccitt(ReadOnlySpan<byte> data, ushort start)
    {
        ushort crc = start;
        foreach (byte b in data)
        {
            crc ^= (ushort)(b << 8);
            for (int bit = 0; bit < 8; bit++) crc = (crc & 0x8000) != 0 ? (ushort)(crc << 1 ^ 0x1021) : (ushort)(crc << 1);
        }
        return crc;
    }

    // Polynomial 0x8005 reflected (0xA001), least significant bit first: CRC-16/ARC from 0, CRC-16/MODBUS from 0xFFFF.
    public static ushort Crc16Arc(ReadOnlySpan<byte> data, ushort start)
    {
        ushort crc = start;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? (ushort)(crc >> 1 ^ 0xA001) : (ushort)(crc >> 1);
        }
        return crc;
    }
}
