using System.IO;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Native;

// Run with "music-launchers". No player installation, running process or registry changes are needed.
internal static class MusicLauncherChecks
{
    public static int Run()
    {
        foreach (var kind in Enum.GetValues<MusicPlayerKind>())
            if (MusicLauncher.Art(kind) is not { IsFrozen: true } art || MusicLauncher.Art(kind) != art)
                throw new InvalidOperationException($"Missing or uncached launcher icon for {kind}.");
        if (MusicLauncher.FullName(MusicPlayerKind.Cloudy) != "Cloudy")
            throw new InvalidOperationException("The Cloudy tile should identify its player.");
        Console.WriteLine("PASS: every launcher has a cached icon and the Cloudy tile has its own name");

        Added().GetAwaiter().GetResult();

        var folder = Directory.CreateTempSubdirectory("Cloudy test ");
        string player = Path.Combine(folder.FullName, "Cloudy.exe");
        string other = Path.Combine(folder.FullName, "Uninstall.exe");
        try
        {
            File.WriteAllBytes(player, []);
            File.WriteAllBytes(other, []);
            if (CloudyInstall.FromRegistry((_, name) => name == "DisplayIcon" ? $"\"{player}\",0" : null) != player)
                throw new InvalidOperationException("Cloudy's display icon should identify the executable.");
            if (CloudyInstall.FromRegistry((_, name) => name == "InstallLocation" ? folder.FullName : other) != player)
                throw new InvalidOperationException("An uninstaller icon should fall back to the installed player.");
            foreach (string extension in new[] { "mp3", "flac" })
            {
                string key = $@"HKEY_CLASSES_ROOT\io.github.nyaowo.cloudnya.{extension}\shell\open\command";
                if (CloudyInstall.FromRegistry((path, name) => path == key && name is null ? $"\"{player}\" \"%1\"" : null) != player)
                    throw new InvalidOperationException($"The {extension} handler should yield only Cloudy's path.");
            }
            File.Delete(player);
            if (CloudyInstall.FromRegistry((_, _) => player) is not null)
                throw new InvalidOperationException("A stale registration should not create a tile.");
            Console.WriteLine("PASS: Cloudy installation, file associations and stale registrations");
            return 0;
        }
        finally { folder.Delete(true); }
    }

    // The players added in the settings follow the detected ones: one that is there has its name and icon, one that is gone or
    // that was detected already has no tile of its own.
    private static async Task Added()
    {
        var known = await MusicLauncher.DetectAsync([]);
        string program = Environment.ProcessPath!;
        LyricPlayer here = new(Path.GetFileName(program), "Here", program);
        List<LyricPlayer> added = [here, new("gone.exe", "Gone", @"C:\no such folder\gone.exe"), new("No.Such.Package_0000000000000!App", "Not installed")];
        if (known.FirstOrDefault(player => player.Executable is not null) is { } detected) added.Add(new("same.player", "Same", detected.Executable!));
        var players = await MusicLauncher.DetectAsync(added);
        if (!players.Take(known.Count).SequenceEqual(known) || players.Skip(known.Count).ToList() is not [{ Name: "Here", Art.IsFrozen: true, AppUserModelId: null } tile]
            || tile.Executable != program)
            throw new InvalidOperationException("Added players: " + string.Join("; ", players.Skip(known.Count)));
        if (!(await MusicLauncher.DetectAsync(added)).SequenceEqual(players))
            throw new InvalidOperationException("Asking again without a change should give the same tiles.");
        if ((await MusicLauncher.DetectAsync([here with { Name = "" }]))[^1].Name != here.AppId || (await MusicLauncher.DetectAsync([])).Count != known.Count)
            throw new InvalidOperationException("The tiles should follow the settings.");
        Console.WriteLine("PASS: added players follow the detected ones, without those that are gone or detected already");
    }
}
