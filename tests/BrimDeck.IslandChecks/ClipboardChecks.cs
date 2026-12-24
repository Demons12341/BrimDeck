using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.ClipboardSync;
using BrimDeck.Native;
using OleData = System.Runtime.InteropServices.ComTypes.IDataObject;

// Inspect the native OLE data a target would receive without replacing the user's clipboard.
internal static class ClipboardChecks
{
    public static int Run()
    {
        string root = Path.Combine("artifacts", "tmp", $"clipboard-checks-{Guid.NewGuid():N}");
        try
        {
            var copy = new ClipCopy("中文", "", null, 0, 0, "test", Sequence: 42);
            byte[] html = Encoding.UTF8.GetBytes(ClipboardHtml.Wrap("<b>中文</b>") + '\0');
            byte[] rtf = [.. "{\\rtf1\\ansi\\ansicpg936 "u8, 0xD6, 0xD0, 0xCE, 0xC4, 125, 0];
            byte[] binary = [0, 1, 0, 255, 2, 3, 0, 0];
            var rich = new ClipFormats();
            rich.Add("Biff12", _ => binary);
            rich.Add(DataFormats.Rtf, _ => rtf);
            rich.Add(DataFormats.Html, _ => html);
            foreach (var name in new[] { "Preferred DropEffect", "Ole Private Data", "FileContents", "Biff12", "unknown" })
                rich.Add(name, _ => throw new Exception($"Unexpected read of {name}"));

            void Verify(DataObject data)
            {
                Check(data.GetFormats(false).SequenceEqual(["Biff12", DataFormats.Rtf, DataFormats.Html, DataFormats.UnicodeText]), "format order");
                Check(data.GetText() == copy.Text, "Unicode fallback");
                Check(Bytes(data, "Biff12").SequenceEqual(binary), "binary payload");
                Check(Bytes(data, DataFormats.Rtf).SequenceEqual(rtf), "RTF code page");
                Check(Bytes(data, DataFormats.Html).SequenceEqual(html), "HTML byte offsets");
            }
            using (var shelf = new ShelfService(root, Dispatcher.CurrentDispatcher))
            {
                shelf.Copied(copy, rich);
                var entry = shelf.Data.Clips.Single();
                Check(shelf.IsOriginal(entry, 42) && !shelf.IsOriginal(entry, 43) && !shelf.IsOriginal(entry, 0), "sequence guard");
                Verify(shelf.ClipData(entry));
                Check(shelf.ClipData(entry, plain: true).GetFormats(false) is ["UnicodeText"], "plain paste");
                shelf.Save(wait: true);
            }
            using (var shelf = new ShelfService(root, Dispatcher.CurrentDispatcher))
            {
                var entry = shelf.Data.Clips.Single();
                Check(!shelf.IsOriginal(entry, 42), "sequence not persisted");
                Verify(shelf.ClipData(entry));
                shelf.Copied(copy with { Sequence = 43 }, new ClipFormats());
                Check(shelf.Data.Clips.Single() == entry && shelf.ClipData(entry).GetFormats(false) is ["UnicodeText"], "latest copy wins");
                shelf.Save(wait: true);
                string stem = Path.Combine(root, "shelf", entry.Id.ToString("N"));
                Check(!File.Exists(stem + ".formats"), "obsolete formats removed");
                File.WriteAllText(stem + ".html", "<b>old</b>");
                Check(shelf.ClipData(entry).GetFormats(false) is ["HTML Format", "UnicodeText"], "legacy history");
                shelf.DropRich(entry.Id);
                Check(!shelf.IsOriginal(entry, 43) && shelf.ClipData(entry).GetFormats(false) is ["UnicodeText"], "editing");
                shelf.Save(wait: true);
                File.WriteAllBytes(stem + ".formats", [.. "BDF1"u8, 1, 6, .. "Biff12"u8, 255, 255, 255, 127]);
                Check(shelf.ClipData(entry).GetFormats(false) is ["UnicodeText"], "corrupt size fallback");
                shelf.Remove([entry]);
                shelf.Save(wait: true);
                Check(!Directory.EnumerateFiles(Path.GetDirectoryName(stem)!).Any(), "history removal");
            }
            Unreadable(root);
            Console.WriteLine("Clipboard: native byte order, storage, replay, editing, fallback and unreadable lists passed.");
            return 0;
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    // shelf.dat that cannot be read at the start: nothing is written over it, what is added meanwhile joins it once it is read,
    // and a damaged one is moved aside with its pictures kept.
    private static void Unreadable(string root)
    {
        ShelfService Open(string folder, bool apart = false) => new(folder, Dispatcher.CurrentDispatcher, apart);
        ClipCopy Text(string text) => new(text, "", null, 0, 0, "test");
        string New(string name) { string folder = Path.Combine(root, name); Directory.CreateDirectory(folder); return folder; }
        string Fill(string name)
        {
            string folder = New(name);
            using var shelf = Open(folder);
            shelf.Data.ClipCategories.Add(new ShelfCategory { Name = "工作", Keep = true });
            shelf.Data.FileCategories.Add(new ShelfCategory { Name = "待发送" });
            shelf.Copied(Text("history"), new ClipFormats());
            shelf.Copied(Text("kept"), new ClipFormats());
            shelf.Data.Clips[0].Categories.Add(shelf.Data.ClipCategories[1].Id);
            shelf.Save(wait: true);
            return folder;
        }
        // The clipboard itself is not watched: ClipboardRecord is off.
        var clears = new DeckSettings { ClipboardRecord = false, ClipboardKeepHistory = false };

        string used = Fill("in-use"), list = Path.Combine(used, "shelf.dat");
        byte[] original = File.ReadAllBytes(list);
        using (var shelf = Open(used))
            Check(!shelf.Blocked, "readable list");
        var held = new FileStream(list, FileMode.Open, FileAccess.Read, FileShare.None);
        using (var shelf = Open(used))
        {
            shelf.Apply(clears);
            Check(shelf.Blocked && shelf.Trouble == ShelfTrouble.None, "a short hold is not shown");
            shelf.Copied(Text("meanwhile"), new ClipFormats());
            shelf.Copied(new ClipCopy("", "", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], 1, 1, "test"), new ClipFormats());
            shelf.Save(wait: true);
            Thread.Sleep(3100);
            Check(!shelf.Retry() && shelf.Trouble == ShelfTrouble.InUse, "a longer hold is shown");
            held.Dispose();
            Check(File.ReadAllBytes(list).AsSpan().SequenceEqual(original), "a held list is not written over");
            Check(shelf.Retry() && shelf.Trouble == ShelfTrouble.None, "read once free");
            Check(shelf.Data.Clips.Select(clip => clip.Text).SequenceEqual(["", "meanwhile", "kept"]), "joined, with the left-over history cleared");
            Check(shelf.Data.OwnCategories(ShelfSide.Clipboard).Single().Name == "工作" && shelf.Data.FileCategories.Single().Name == "待发送", "categories are back");
            shelf.Save(wait: true);
            Check(shelf.PictureBytes(shelf.Data.Clips[0].Id) is not null, "a picture copied meanwhile is kept");
        }

        held = new FileStream(list, FileMode.Open, FileAccess.Read, FileShare.None);
        using (var shelf = Open(used))
        {
            shelf.Apply(clears);
            shelf.Data.ClipCategories.Add(new ShelfCategory { Name = "新分类" });
            held.Dispose();
            shelf.Exit();
        }
        using (var shelf = Open(used))
            Check(shelf.Data.OwnCategories(ShelfSide.Clipboard).Select(category => category.Name).SequenceEqual(["工作", "新分类"]), "a category made meanwhile is saved at exit");

        // The list is away for a moment while it is waited for, as when another program replaces it: neither it nor its pictures are lost.
        // Without a list at the start, the pictures stay as well.
        var keeps = new DeckSettings { ClipboardRecord = false, ClipboardKeepHistory = true };
        var picture1 = new ClipCopy("", "", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], 1, 1, "test");
        int Pictures(string folder) => Directory.GetFiles(Path.Combine(folder, "shelf")).Count(file => Guid.TryParse(Path.GetFileNameWithoutExtension(file), out _));
        string away = Fill("away"), awayList = Path.Combine(away, "shelf.dat");
        using (var shelf = Open(away)) { shelf.Copied(picture1, new ClipFormats()); shelf.Save(wait: true); }
        held = new FileStream(awayList, FileMode.Open, FileAccess.Read, FileShare.None);
        using (var shelf = Open(away))
        {
            shelf.Apply(keeps);
            shelf.Copied(Text("meanwhile"), new ClipFormats());
            held.Dispose();
            File.Move(awayList, awayList + ".away");
            Check(!shelf.Retry() && Pictures(away) == 1, "a list away for a moment is waited for");
            File.Move(awayList + ".away", awayList);
            Check(shelf.Retry() && shelf.Data.OwnCategories(ShelfSide.Clipboard).Count() == 1 && shelf.Data.Clips.Count == 4, "joined once the list is back");
            // Held against replacing: the save is tried again by itself.
            using (new FileStream(awayList, FileMode.Open, FileAccess.Read, FileShare.Read)) shelf.Save(wait: true);
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Check(shelf.SaveQueued, "a save that failed is tried again");
        }
        held = new FileStream(awayList, FileMode.Open, FileAccess.Read, FileShare.None);
        using (var shelf = Open(away))
        {
            held.Dispose(); File.Delete(awayList);
            Check(!shelf.Retry(), "a deleted list is waited for at first");
            Thread.Sleep(3100);
            Check(shelf.Retry() && Pictures(away) == 1, "a deleted list is given up");
        }
        using (Open(away)) Check(Pictures(away) == 1, "the pictures stay without a list");

        // Not read until the exit: the pictures copied meanwhile go too, also where a damaged list keeps the earlier ones.
        string left = Fill("left");
        Directory.CreateDirectory(Path.Combine(left, "shelf")); File.WriteAllBytes(Path.Combine(left, "shelf", "shelf.unreadable-20260101-000000.dat"), [1]);
        using (new FileStream(Path.Combine(left, "shelf.dat"), FileMode.Open, FileAccess.Read, FileShare.None))
        using (var shelf = Open(left))
        {
            shelf.Apply(keeps); shelf.Copied(picture1, new ClipFormats()); shelf.Exit();
            Check(Pictures(left) == 0, "nothing recorded meanwhile is left behind");
        }

        // A folder in the file's place is refused as a file without permission is.
        string denied = New("denied"); Directory.CreateDirectory(Path.Combine(denied, "shelf.dat"));
        using (var shelf = Open(denied)) Check(shelf.Blocked, "no permission");

        string gone = Path.Combine(root, "gone");
        using (var shelf = Open(gone, apart: true))
        {
            shelf.Copied(Text("lost"), new ClipFormats());
            shelf.Save(wait: true);
            Check(shelf.Blocked && shelf.Data.Clips.Count == 0 && !Directory.Exists(gone), "a folder that is not there is not made");
            Directory.CreateDirectory(gone);
            Check(shelf.Retry(), "the folder is back");
        }
        string back = Fill("back"); Directory.Move(back, gone + "-2");
        using (var shelf = Open(back, apart: true))
        {
            shelf.Apply(keeps); shelf.Data.ClipCategories.Add(new ShelfCategory { Name = "新分类" });
            Directory.Move(gone + "-2", back); shelf.Exit();
        }
        using (var shelf = Open(back, apart: true)) Check(shelf.Data.OwnCategories(ShelfSide.Clipboard).Count() == 2, "a folder back just before the exit is read");

        foreach (var (name, bytes) in new (string, byte[])[] { ("empty", []), ("zeros", new byte[64]), ("cut", original[..(original.Length / 2)]) })
        {
            string folder = New("damaged-" + name), file = Path.Combine(folder, "shelf.dat");
            File.WriteAllBytes(file, bytes);
            Directory.CreateDirectory(Path.Combine(folder, "shelf"));
            string picture = Path.Combine(folder, "shelf", Guid.NewGuid().ToString("N") + ".dat");
            File.WriteAllBytes(picture, [1]);
            string aside;
            using (Open(folder)) { }
            // BrimDeck ended there, before the new list was saved: still told.
            using (var shelf = Open(folder))
            {
                aside = shelf.SetAsidePath!;
                Check(shelf.Trouble == ShelfTrouble.SetAside && File.ReadAllBytes(aside).AsSpan().SequenceEqual(bytes) && !File.Exists(file), name + " list moved aside whole");
                shelf.Data.ClipCategories.Add(new ShelfCategory { Name = "新分类" });
                shelf.Save(wait: true);
            }
            using (var shelf = Open(folder))
            {
                Check(shelf.Trouble == ShelfTrouble.SetAside && shelf.Data.OwnCategories(ShelfSide.Clipboard).Count() == 1, name + " still told after a restart, new list saved");
                shelf.DismissSetAside();
                shelf.Save(wait: true);
            }
            using (var shelf = Open(folder))
                Check(shelf.Trouble == ShelfTrouble.None && File.Exists(aside) && File.Exists(picture), name + " dismissed, file and pictures kept");
            File.Delete(aside);
            using (var shelf = Open(folder)) Check(!File.Exists(picture), name + " pictures go with the file");
        }
    }

    private static void Check(bool passed, string name)
    {
        if (!passed) throw new InvalidOperationException("Clipboard check failed: " + name);
    }

    private static byte[] Bytes(OleData data, string name)
    {
        var format = new FORMATETC { cfFormat = (short)DataFormats.GetDataFormat(name).Id, dwAspect = DVASPECT.DVASPECT_CONTENT,
            lindex = -1, tymed = TYMED.TYMED_HGLOBAL };
        data.GetData(ref format, out var medium);
        try
        {
            Check(ClipboardWatch.ReadBytes(medium.unionmember, 1) == null, "oversized format");
            return ClipboardWatch.ReadBytes(medium.unionmember, 1024 * 1024) ?? throw new Exception("Missing " + name);
        }
        finally { ReleaseStgMedium(ref medium); }
    }
    [DllImport("ole32")] private static extern void ReleaseStgMedium(ref STGMEDIUM medium);
}
