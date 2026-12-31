// Reads the newest dictation from Handy's history. Read-only, never writes.
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

enum HistoryStatus { Found, Nothing, Error }

static class History
{
    const string Dll = "winsqlite3.dll"; // part of Windows
    const int ReadOnly = 1, OpenUri = 0x40, Row = 100, Done = 101, TypeNull = 5;

    [DllImport(Dll), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int sqlite3_open_v2(byte[] name, out IntPtr db, int flags, IntPtr vfs);
    [DllImport(Dll)] static extern int sqlite3_close_v2(IntPtr db);
    [DllImport(Dll)] static extern int sqlite3_busy_timeout(IntPtr db, int ms);
    [DllImport(Dll)] static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int len, out IntPtr st, IntPtr tail);
    [DllImport(Dll)] static extern int sqlite3_step(IntPtr st);
    [DllImport(Dll)] static extern int sqlite3_finalize(IntPtr st);
    [DllImport(Dll)] static extern int sqlite3_column_type(IntPtr st, int col);
    [DllImport(Dll)] static extern IntPtr sqlite3_column_text(IntPtr st, int col);
    [DllImport(Dll)] static extern int sqlite3_column_bytes(IntPtr st, int col);

    public static string DefaultPath
    {
        get
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "com.pais.handy", "history.db");
        }
    }

    static byte[] Utf8(string s) { return Encoding.UTF8.GetBytes(s + "\0"); }

    public static HistoryStatus Latest(string path, out string text)
    {
        text = null;
        if (!File.Exists(path)) return HistoryStatus.Nothing;
        IntPtr db = IntPtr.Zero;
        try
        {
            string name = path;
            int flags = ReadOnly;
            // A database in "WAL" mode with no side file would make SQLite create one. Avoid that.
            if (IsWal(path) && !File.Exists(path + "-wal"))
            {
                name = new Uri(path).AbsoluteUri + "?immutable=1";
                flags |= OpenUri;
            }
            if (sqlite3_open_v2(Utf8(name), out db, flags, IntPtr.Zero) != 0) return HistoryStatus.Error;
            sqlite3_busy_timeout(db, 1000);
            // Same choice as Handy's own "Copy Last Transcript" (get_latest_completed_entry).
            const string sql = "SELECT transcription_text, post_processed_text FROM transcription_history " +
                               "WHERE transcription_text != ''{0} ORDER BY timestamp DESC LIMIT 1";
            IntPtr st;
            int rc = sqlite3_prepare_v2(db, Utf8(string.Format(sql, " AND source_name IS NULL")), -1, out st, IntPtr.Zero);
            if (rc == 1) // older Handy versions have no source_name column
                rc = sqlite3_prepare_v2(db, Utf8(string.Format(sql, "")), -1, out st, IntPtr.Zero);
            if (rc != 0) return HistoryStatus.Error;
            try
            {
                rc = sqlite3_step(st);
                if (rc == Done) return HistoryStatus.Nothing;
                if (rc != Row) return HistoryStatus.Error;
                string found = Column(st, sqlite3_column_type(st, 1) != TypeNull ? 1 : 0);
                if (found.Trim().Length == 0) return HistoryStatus.Nothing;
                text = found;
                return HistoryStatus.Found;
            }
            finally { sqlite3_finalize(st); }
        }
        catch (Exception) { return HistoryStatus.Error; }
        finally { if (db != IntPtr.Zero) sqlite3_close_v2(db); }
    }

    static string Column(IntPtr st, int col)
    {
        IntPtr p = sqlite3_column_text(st, col);
        byte[] b = new byte[sqlite3_column_bytes(st, col)];
        if (b.Length > 0) Marshal.Copy(p, b, 0, b.Length);
        return Encoding.UTF8.GetString(b);
    }

    static bool IsWal(string path)
    {
        using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            f.Seek(18, SeekOrigin.Begin);
            return f.ReadByte() == 2;
        }
    }
}
