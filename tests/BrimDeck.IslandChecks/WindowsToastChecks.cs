using System.IO;
using System.Runtime.InteropServices;
using BrimDeck.Native;

internal static class WindowsToastChecks
{
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out nint db);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_exec(nint db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, nint callback, nint arg, nint error);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_close(nint db);

    public static void Run()
    {
        string path = Path.Combine(Path.GetTempPath(), $"toast-{Guid.NewGuid():N}.db");
        bool allowed = true;
        var store = new WindowsToastStore(path, () => allowed);
        if (sqlite3_open(path, out var db) != 0) throw new InvalidOperationException("Fixture open failed");
        void Exec(string sql)
        {
            if (sqlite3_exec(db, sql, 0, 0, 0) != 0) throw new InvalidOperationException("Fixture query failed");
        }
        try
        {
            // A missing schema and a locked database must not look like the user cleared the list.
            try { store.Read(); throw new Exception("Missing schema was accepted"); }
            catch (InvalidOperationException) { }
            Exec("""
                CREATE TABLE NotificationHandler(RecordId INTEGER PRIMARY KEY, PrimaryId TEXT);
                CREATE TABLE Notification(Id INTEGER PRIMARY KEY, HandlerId INTEGER, ArrivalTime INTEGER,
                    DataVersion INTEGER, Payload BLOB, Type TEXT, ExpiryTime INTEGER);
                CREATE TABLE NotificationData(NotificationId INTEGER, [Key] TEXT, Value TEXT);
                INSERT INTO NotificationHandler VALUES (1,'Vendor.Sample');
                INSERT INTO Notification VALUES
                    (1,1,133000000000000000,0,NULL,'tile',0),
                    (2,1,133000000000000000,0,NULL,'toastCondensed',0),
                    (3,1,133000000000000000,0,NULL,'toast',133000000000000100),
                    (4,1,133000000000000000,2,CAST('<toast launch="chat"><visual>
                        <binding template="Other"><text>wrong</text></binding>
                        <binding template="ToastGeneric"><text>A &amp; B</text><group><subgroup><text>{body}</text></subgroup></group>
                        <text>{footer}</text></binding></visual><actions><action content="Ignore"/></actions></toast>' AS BLOB),'toast',0),
                    (5,1,133000000000000001,0,'<toast','toast',NULL);
                INSERT INTO NotificationData VALUES (4,'body','动态内容'), (4,'footer','end');
                """);
            var all = store.Read();
            if (all.Count != 2 || !store.Candidates(2).SetEquals([4u, 5u]) || store.One(3) != null || store.One(6) != null)
                throw new Exception("Toast filtering or id lookup failed");
            using var source = new WindowsNoticeSource();
            var item = source.Read(store.One(4)!, 4);
            if (item is not { Title: "A & B", Body: "动态内容\nend", AppId: "Vendor.Sample", WindowsVersion.DataVersion: 2 }
                || item.Launch is null || item.CreatedAt?.ToFileTime() != 133000000000000000
                || source.Read(all[0], 4)?.InstanceKey != item.InstanceKey || source.Read(all[1], 5) != null)
                throw new Exception("Single and list reads must agree, resolve bindings and isolate malformed XML");
            if (source.Read(all[0] with { AppId = WindowsNoticeSource.OwnAppId }, 4) != null
                || WindowsToastPicture.ParseToast(all[0] with { Payload = "<!DOCTYPE toast><toast><visual><binding/></visual></toast>" }) != null)
                throw new Exception("Own toast or DTD was accepted");
            allowed = false;
            try { store.One(4); throw new Exception("Read after permission was revoked"); }
            catch (UnauthorizedAccessException) { }
            if (store.Candidates(2).Count != 0) throw new Exception("Probe after access loss");
            allowed = true;
            Exec("BEGIN EXCLUSIVE");
            try { store.Read(); throw new Exception("Lock treated as clear"); }
            catch (InvalidOperationException) { }
            Exec("ROLLBACK; DELETE FROM Notification");
            if (store.Read().Count != 0) throw new Exception("Empty list not detected");
            Console.WriteLine("PASS: Windows toast store, permission, single and full reads, data bindings and errors");
        }
        finally
        {
            sqlite3_close(db);
            File.Delete(path);
        }
    }
}
