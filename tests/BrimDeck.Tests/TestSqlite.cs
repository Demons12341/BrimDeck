using System.Runtime.InteropServices;

// SQLite for the tests that build a real database and have the code read it: Windows' own winsqlite3, as the app uses.
internal static class TestSqlite
{
    // The database at the path, made when it is not there and `write` is set.
    public static IntPtr Open(string path, bool write)
    {
        if (sqlite3_open_v2(path, out var db, write ? 6 : 1, IntPtr.Zero) == 0) return db;
        Close(db);
        throw new InvalidOperationException("Cannot open the test database " + path);
    }

    public static void Close(IntPtr db) { if (db != IntPtr.Zero) sqlite3_close(db); }

    public static void Exec(IntPtr db, string sql)
    {
        if (sqlite3_exec(db, sql, IntPtr.Zero, IntPtr.Zero, out var error) != 0)
            throw new InvalidOperationException(Marshal.PtrToStringUTF8(error));
    }

    // The statement's rows as text; null when the statement does not fit the database (a table an older version lacks).
    public static List<string?[]>? TryRows(IntPtr db, string sql)
    {
        if (sqlite3_prepare_v2(db, sql, -1, out var statement, IntPtr.Zero) != 0) return null;
        try
        {
            var rows = new List<string?[]>();
            int columns = sqlite3_column_count(statement);
            while (sqlite3_step(statement) == 100)
            {
                var row = new string?[columns];
                for (int i = 0; i < columns; i++) row[i] = Marshal.PtrToStringUTF8(sqlite3_column_text(statement, i));
                rows.Add(row);
            }
            return rows;
        }
        finally { sqlite3_finalize(statement); }
    }

    public static List<string?[]> Rows(IntPtr db, string sql) => TryRows(db, sql) ?? throw new InvalidOperationException(sql);

    // What IDesktopSources.QueryDatabase answers for a database file: its rows, read-only; null when the file is not there,
    // cannot be opened or the statement does not fit it.
    public static IReadOnlyList<string?[]>? Read(string path, string sql)
    {
        if (!File.Exists(path)) return null;
        // SQLite gives a handle also for a database it could not open, and that one is closed too.
        int opened = sqlite3_open_v2(path, out var db, 1, IntPtr.Zero);
        try { return opened == 0 ? TryRows(db, sql) : null; }
        finally { Close(db); }
    }

    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out IntPtr db, int flags, IntPtr vfs);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_close(IntPtr db);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_exec(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, IntPtr callback, IntPtr argument, out IntPtr error);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_prepare_v2(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int length, out IntPtr statement, IntPtr tail);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_step(IntPtr statement);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_column_count(IntPtr statement);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr sqlite3_column_text(IntPtr statement, int column);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_finalize(IntPtr statement);
}
