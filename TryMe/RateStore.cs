using System.Diagnostics;

namespace TryMe;

/// <summary>
/// The rates for Spotlight, kept in one small file so a conversion answers at once and also works
/// offline. Fetched only after someone typed an amount of money, at most every few hours.
/// </summary>
internal static class RateStore
{
    const string Source = "https://www.ecb.europa.eu/stats/eurofxref/eurofxref-daily.xml";
    static readonly TimeSpan Fresh = TimeSpan.FromHours(6), Retry = TimeSpan.FromMinutes(5);
    static DateTime s_tried;
    static int s_busy;

    public static RateTable? Current { get; private set; }

    /// <summary>Loads the stored rates and, when they are old, fetches new ones; <paramref name="changed"/> runs on another thread.</summary>
    public static void Prepare(string file, Action changed)
    {
        if (Current is null && File.Exists(file))
        {
            Current = RateTable.Parse(File.ReadAllText(file));
            if (Current is not null) changed();
        }
        bool old = Current is null || DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > Fresh;
        if (!old || DateTime.UtcNow - s_tried < Retry || Interlocked.Exchange(ref s_busy, 1) == 1) return;
        s_tried = DateTime.UtcNow;
        _ = Task.Run(async () =>
        {
            try
            {
                if (await Fetch(file) is not { } table) return;
                Current = table;
                changed();
            }
            finally { Volatile.Write(ref s_busy, 0); }
        });
    }

    /// <summary>
    /// Downloads with the curl that comes with Windows: a web client inside this program would keep
    /// its memory for the rest of the day, for one small file.
    /// </summary>
    static async Task<RateTable?> Fetch(string file)
    {
        string fresh = file + ".baru";
        try
        {
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "curl.exe")) { CreateNoWindow = true, UseShellExecute = false };
            foreach (string a in new[] { "--silent", "--fail", "--proto", "=https", "--max-time", "10", "--max-filesize", "100000", "--output", fresh, Source }) start.ArgumentList.Add(a);
            using Process curl = Process.Start(start)!;
            await curl.WaitForExitAsync();
            if (curl.ExitCode != 0 || RateTable.Parse(await File.ReadAllTextAsync(fresh)) is not { } table) return null;
            File.Move(fresh, file, overwrite: true); // only a file that could be read replaces the old one
            return table;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { return null; }
    }
}
