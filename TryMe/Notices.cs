using System.Runtime.InteropServices;

namespace TryMe;

/// <param name="AppId">What Windows calls the app; opens it from shell:AppsFolder.</param>
internal sealed record Notice(string AppId, string Title, string Text, DateTime When);

/// <summary>
/// The notifications that still wait in Windows' own list, newest first. Windows offers them only
/// to apps from the Store, so they are read from the database behind that list, with the SQLite
/// that comes with Windows and for reading only. Nothing is stored or sent anywhere.
/// </summary>
internal static class Notices
{
    static readonly string Store = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Notifications\wpndatabase.db");
    const string Query = "SELECT h.PrimaryId, n.Payload, n.ArrivalTime FROM Notification n JOIN NotificationHandler h ON h.RecordId = n.HandlerId " +
                         "WHERE n.Type = 'toast' AND (n.ExpiryTime = 0 OR n.ExpiryTime > ?) ORDER BY n.ArrivalTime DESC LIMIT 40";

    /// <summary>Off the UI thread. Null when this Windows keeps them elsewhere.</summary>
    public static List<Notice>? Read(int count)
    {
        const int readOnly = 1, uri = 0x40, row = 100;
        IntPtr db = IntPtr.Zero, query = IntPtr.Zero;
        try
        {
            if (!File.Exists(Store) || sqlite3_open_v2("file:" + Uri.EscapeDataString(Store.Replace('\\', '/')).Replace("%2F", "/").Replace("%3A", ":") + "?mode=ro", out db, readOnly | uri, null) != 0) return null;
            sqlite3_busy_timeout(db, 300);
            if (sqlite3_prepare_v2(db, Query, -1, out query, IntPtr.Zero) != 0) return null;
            sqlite3_bind_int64(query, 1, DateTime.UtcNow.ToFileTimeUtc());
            var found = new List<Notice>();
            while (found.Count < count && sqlite3_step(query) == row)
            {
                var payload = new byte[sqlite3_column_bytes(query, 1)];
                if (payload.Length == 0) continue;
                Marshal.Copy(sqlite3_column_blob(query, 1), payload, 0, payload.Length);
                if (NoticeText.Parse(payload) is not { } words) continue;
                string app = Marshal.PtrToStringUTF8(sqlite3_column_text(query, 0)) ?? "";
                found.Add(new Notice(app, words.Title, words.Text, DateTime.FromFileTimeUtc(sqlite3_column_int64(query, 2)).ToLocalTime()));
            }
            return found;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or ArgumentOutOfRangeException) { return null; }
        finally
        {
            if (query != IntPtr.Zero) sqlite3_finalize(query);
            if (db != IntPtr.Zero) sqlite3_close_v2(db);
        }
    }

    const string Sqlite = "winsqlite3.dll";
    [DllImport(Sqlite)] static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string file, out IntPtr db, int flags, string? vfs);
    [DllImport(Sqlite)] static extern int sqlite3_busy_timeout(IntPtr db, int milliseconds);
    [DllImport(Sqlite)] static extern int sqlite3_prepare_v2(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int bytes, out IntPtr query, IntPtr rest);
    [DllImport(Sqlite)] static extern int sqlite3_bind_int64(IntPtr query, int index, long value);
    [DllImport(Sqlite)] static extern int sqlite3_step(IntPtr query);
    [DllImport(Sqlite)] static extern IntPtr sqlite3_column_text(IntPtr query, int column);
    [DllImport(Sqlite)] static extern IntPtr sqlite3_column_blob(IntPtr query, int column);
    [DllImport(Sqlite)] static extern int sqlite3_column_bytes(IntPtr query, int column);
    [DllImport(Sqlite)] static extern long sqlite3_column_int64(IntPtr query, int column);
    [DllImport(Sqlite)] static extern int sqlite3_finalize(IntPtr query);
    [DllImport(Sqlite)] static extern int sqlite3_close_v2(IntPtr db);
}
