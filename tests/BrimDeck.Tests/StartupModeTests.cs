using System.Text.Json;
using BrimDeck.Core;

// 开机自启动's three choices (DeckSettings.StartupMode) and the switch they replaced (SettingsMigrations.StartupModeFromSwitch).
internal static class StartupModeTests
{
    public static void Run(Action<string, bool> check)
    {
        check("Startup mode: a new file is off", new DeckSettings().StartupMode == StartupMode.Off
            && SettingsMigrations.Read("""{"AppVersion":"1.4.2"}""").StartupMode == StartupMode.Off);
        check("Startup mode: the old switch on becomes on, and off stays off",
            SettingsMigrations.Read("""{"AppVersion":"1.4.2","LaunchAtStartup":true}""").StartupMode == StartupMode.On
            && SettingsMigrations.Read("""{"AppVersion":"1.0.0","LaunchAtStartup":true}""").StartupMode == StartupMode.On
            && SettingsMigrations.Read("""{"AppVersion":"1.4.2","LaunchAtStartup":false}""").StartupMode == StartupMode.Off);
        check("Startup mode: a saved mode wins over the old switch written beside it",
            SettingsMigrations.Read("""{"AppVersion":"1.4.2","LaunchAtStartup":true,"StartupMode":2}""").StartupMode == StartupMode.HighPriority);
        check("Startup mode: an unknown mode falls back to off",
            SettingsMigrations.Read("""{"AppVersion":"1.4.2","StartupMode":7}""").StartupMode == StartupMode.Off);
        var written = JsonSerializer.Serialize(new DeckSettings { StartupMode = StartupMode.HighPriority });
        check("Startup mode: the mode is saved, and the old switch written to match it for older versions",
            SettingsMigrations.Read(written).StartupMode == StartupMode.HighPriority && written.Contains("\"LaunchAtStartup\":true")
            && JsonSerializer.Serialize(new DeckSettings()).Contains("\"LaunchAtStartup\":false"));
        check("Startup mode: shared by every profile", !Profiles.IsProfileKey(nameof(DeckSettings.StartupMode)));
    }
}
