namespace BrimDeck.Core;

// The level in a controller's Windows.Gaming.Input battery report (GamingBatteries), of its remaining and full capacity.
// - Most controllers give one of four levels there: 100, 70, 40 and 10 %, with no design capacity (Microsoft, "Input practices
//   for games"). Such a level is shown as a step, and gives way to any other source's (DeviceRoster.Merge).
// - An Xbox controller on Bluetooth is given 100 of 1000 mWh whatever its charge (HaloBattery #97: three at 10 % there, at 100,
//   71 and 70 % in Windows' Bluetooth settings; #108), so that report is no level (#644). One really at the lowest step cannot
//   be told from it and shows none either, unless Windows' Bluetooth level is there.
public static class GamepadBattery
{
    // The product ids Microsoft's controllers have on Bluetooth only (SDL's usb_ids.h, zlib): on a cable or the Xbox Wireless
    // Adapter the same controllers have others, and 10 % there is the lowest step.
    public static readonly IReadOnlySet<int> XboxBluetooth = new HashSet<int> { 0x02E0, 0x02FD, 0x0B05, 0x0B0C, 0x0B13, 0x0B20, 0x0B21, 0x0B22 };

    public static BatteryRead Read(int vendor, int product, int? remaining, int? full, int? design)
    {
        if (remaining is not { } left || full is not > 0) return new(null);
        if (vendor == XInputBattery.Microsoft && XboxBluetooth.Contains(product) && left == 100 && full == 1000) return new(null);
        int percent = Devices.Clamp((int)Math.Round(left * 100.0 / full.Value));
        return new(percent, Accuracy: design is null && percent is 10 or 40 or 70 or 100 ? BatteryAccuracy.Steps : BatteryAccuracy.Exact);
    }
}
