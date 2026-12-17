using BrimDeck.Core;

// The user's lyric folders (LocalLyricsLibrary): which files are read, which song a track takes, the choices kept for a song,
// folders inside one another, changes found again, and the index kept across runs.
internal static class LocalLyricsLibraryTests
{
    public static async Task Run(string root, Action<string, bool> check)
    {
        string home = Path.Combine(root, "local-lyrics");
        string a = Path.Combine(home, "A"), b = Path.Combine(home, "B"), inner = Path.Combine(a, "Inner");
        Directory.CreateDirectory(inner); Directory.CreateDirectory(b);
        // The test reader: "Artist - Title[ - seconds].lrc"; a file whose text is "none" holds no lyrics.
        int reads = 0;
        LocalLyricInfo? Describe(string path)
        {
            Interlocked.Increment(ref reads);
            if (File.ReadAllText(path) == "none") return null;
            string[] parts = Path.GetFileNameWithoutExtension(path).Split(" - ");
            return parts.Length switch
            {
                1 => new(parts[0], "", "", 0, LocalLyricKind.Line),
                2 => new(parts[1], parts[0], "Album", 0, LocalLyricKind.Line),
                _ => new(parts[1], parts[0], "", double.Parse(parts[2]), LocalLyricKind.Word),
            };
        }
        void Write(string path, string text = "[00:01]x") { File.WriteAllText(path, text); }
        Write(Path.Combine(a, "周杰伦 - 晴天.lrc"));
        Write(Path.Combine(a, "周杰倫 - 晴天 (Live).lrc"));
        Write(Path.Combine(inner, "Artist - Song.lrc"));
        Write(Path.Combine(inner, "Lonely.lrc"));
        Write(Path.Combine(a, "song.mp3"), "none");
        Write(Path.Combine(a, "notes.txt"));
        Write(Path.Combine(b, "Artist - Song - 200.krc"));
        string file = Path.Combine(home, "index.json");

        var library = new LocalLyricsLibrary(file, Describe, watch: false);
        library.Start(TimeSpan.Zero); library.WaitIdle();
        check("A new library has no folders and finds nothing", library.Folders.Count == 0 && library.Songs.Count == 0
            && library.Find(new MediaTrack { Title = "Song", Artist = "Artist" }) is null);

        var notes = library.Add([inner]); library.WaitIdle();
        notes = library.Add([a, b, Path.Combine(inner, "..", "Inner")]); library.WaitIdle();
        var folders = library.Folders;
        check("A folder holding a listed one takes its place, and one already listed is not added again",
            folders.Count == 2 && folders.All(f => f.State == LocalFolderState.Ready)
            && notes.Any(n => n.Merged.Count == 1 && LocalLyricsLibrary.Same(n.Merged[0], inner) && LocalLyricsLibrary.Same(n.Folder, a))
            && notes.Any(n => LocalLyricsLibrary.Same(n.Folder, inner) && LocalLyricsLibrary.Same(n.Parent, a)));
        check("Only lyric and music files are read, files without lyrics are not listed, and subfolders are read",
            library.Songs.Count == 4 && !library.Songs.Any(s => s.Use.Path.EndsWith(".txt")) && !library.Songs.Any(s => s.Use.Path.EndsWith(".mp3"))
            && folders.Single(f => LocalLyricsLibrary.Same(f.Path, a)).Songs == 4 && folders.Single(f => LocalLyricsLibrary.Same(f.Path, b)).Songs == 1);

        var song = new MediaTrack { Title = "Song", Artist = "Artist", End = TimeSpan.FromSeconds(200) };
        var songFile = library.Find(song);
        check("A track takes the song with its title and artist; of its files, the newest whose length fits", songFile?.Path.EndsWith(".krc") == true
            && library.Find(song with { End = TimeSpan.FromSeconds(260) })?.Path.EndsWith("Artist - Song.lrc") == true);
        check("Simplified and traditional names and a note at the title's end match",
            library.Find(new MediaTrack { Title = "晴天", Artist = "周杰伦" })?.Path.EndsWith("周杰伦 - 晴天.lrc") == true
            && library.Find(new MediaTrack { Title = "晴天 (Live)", Artist = "周杰伦" })?.Path.EndsWith("周杰倫 - 晴天 (Live).lrc") == true);
        check("A file naming no artist is taken only for a track without one",
            library.Find(new MediaTrack { Title = "Lonely", Artist = "Someone" }) is null && library.Find(new MediaTrack { Title = "Lonely" }) is not null);
        check("Another title or artist finds nothing",
            library.Find(new MediaTrack { Title = "Song 2", Artist = "Artist" }) is null && library.Find(new MediaTrack { Title = "Song", Artist = "Other" }) is null);

        // Two files for one song: the newest is used until another is chosen.
        string again = Path.Combine(b, "artist - SONG.lrc");
        Write(again);
        library.ReadAgain(); library.WaitIdle();
        var songRow = library.Songs.Single(s => s.Files.Any(f => f.Path == again));
        check("Files of one song are offered together; the one found last is used, and the list shows the newest first",
            songRow.Files.Count == 3 && songRow.Use.Path == again && library.Songs[0] == songRow && library.Find(song with { End = TimeSpan.Zero })?.Path == again);
        string older = songRow.Files[1].Path;
        library.Choose(songRow.Key, older); library.WaitIdle();
        Write(Path.Combine(a, "Artist - Song - 1.lrc"));
        library.ReadAgain(); library.WaitIdle();
        check("A file chosen for a song stays in use when newer ones are found",
            library.Songs.Single(s => s.Key == songRow.Key).Use.Path == older && library.Songs.Single(s => s.Key == songRow.Key).Chosen);
        library.SetOff(songRow.Key, true); library.WaitIdle();
        check("A song set not to use local lyrics finds none", library.Find(song with { End = TimeSpan.Zero }) is null && library.Songs.Single(s => s.Key == songRow.Key).Off);
        library.SetOff(songRow.Key, false);

        // Reading again reads only what changed and drops files that are gone.
        int before = reads;
        File.Delete(Path.Combine(inner, "Lonely.lrc"));
        library.ReadAgain(); library.WaitIdle();
        check("Reading again reads no unchanged file and drops files that are gone",
            reads == before && library.Find(new MediaTrack { Title = "Lonely" }) is null);
        File.WriteAllText(Path.Combine(a, "song.mp3"), "now with lyrics");
        File.SetLastWriteTimeUtc(Path.Combine(a, "song.mp3"), DateTime.UtcNow.AddMinutes(1));
        library.ReadAgain(); library.WaitIdle();
        check("A changed file is read again", reads == before + 1 && library.Find(new MediaTrack { Title = "song" }) is not null);

        // The index is kept: a new library reads no file until the folders are checked, and finds the same songs.
        int count = library.Songs.Count;
        library.Dispose();
        before = reads;
        var reopened = new LocalLyricsLibrary(file, Describe, watch: false);
        reopened.Start(TimeSpan.FromHours(1)); reopened.WaitIdle();
        check("The index is kept across runs, with the chosen file", reopened.Songs.Count == count && reads == before
            && reopened.Songs.Single(s => s.Key == songRow.Key).Use.Path == older && reopened.Folders.Count == 2);

        // A folder that is gone stays listed as missing and its songs are not used.
        string moved = b + "-moved";
        Directory.Move(b, moved);
        reopened.ReadAgain(); reopened.WaitIdle();
        check("A folder that is not there is kept as missing, and its lyrics are not used",
            reopened.Folders.Single(f => LocalLyricsLibrary.Same(f.Path, b)).State == LocalFolderState.Missing
            && reopened.Find(song with { End = TimeSpan.Zero })?.Path.StartsWith(b) != true);
        Directory.Move(moved, b);
        reopened.Remove(a); reopened.WaitIdle();
        check("A removed folder's songs are gone", reopened.Folders.Count == 1 && reopened.Songs.All(s => s.Files.All(f => f.Path.StartsWith(b))));
        reopened.Dispose();

        // Windows reports a file written into a watched folder.
        var watched = new LocalLyricsLibrary(Path.Combine(home, "watched.json"), Describe);
        watched.Start(TimeSpan.Zero); watched.Add([b]); watched.WaitIdle();
        Write(Path.Combine(b, "New - Arrival.lrc"));
        bool seen = false;
        for (int i = 0; i < 50 && !seen; i++) { await Task.Delay(100); seen = watched.Find(new MediaTrack { Title = "Arrival", Artist = "New" }) is not null; }
        check("A lyric file written into a watched folder is taken without reading again", seen);
        watched.Dispose();
    }
}
