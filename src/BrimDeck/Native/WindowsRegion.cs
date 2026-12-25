using System.Runtime.InteropServices;
using System.Text;

namespace BrimDeck.Native;

// The country or region chosen in Windows (设置 › 时间和语言 › 语言和区域 › 国家或地区), as its two-letter code; "" when Windows gives none.
// It is not the regional format, which .NET's RegionInfo.CurrentRegion reads.
internal static class WindowsRegion
{
    public static string Code()
    {
        var name = new StringBuilder(16);
        return GetUserDefaultGeoName(name, name.Capacity) > 0 && name.Length == 2 ? name.ToString().ToUpperInvariant() : "";
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetUserDefaultGeoName(StringBuilder name, int length);
}
