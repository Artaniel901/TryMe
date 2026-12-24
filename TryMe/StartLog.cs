using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace TryMe;

/// <summary>
/// One line for each start with Windows, in %AppData%\TryMe\start.log: how many seconds after the
/// sign-in each part stood on the screen.
/// </summary>
internal static class StartLog
{
    static readonly List<(string Name, DateTime At)> Parts = new();
    static DateTime _signIn;

    /// <summary>The program runs. Opened later by hand, it writes nothing.</summary>
    public static void Begin()
    {
        DateTime signIn = SignIn();
        if (DateTime.Now - signIn > TimeSpan.FromMinutes(5)) return;
        _signIn = signIn;
        using Process me = Process.GetCurrentProcess();
        Parts.Add(("opened", me.StartTime));
        Mark("ready");
    }

    /// <summary>From any thread. The first time counts.</summary>
    public static void Mark(string part)
    {
        if (_signIn == default) return;
        lock (Parts)
            if (!Parts.Exists(p => p.Name == part)) Parts.Add((part, DateTime.Now));
    }

    public static void Write()
    {
        if (_signIn == default) return;
        string path = Path.Combine(Settings.Dir, "start.log"), line;
        try
        {
            lock (Parts)
            {
                Parts.AddRange(BeforeUs(_signIn));
                line = $"{_signIn:yyyy-MM-dd HH:mm:ss} sign-in; seconds after it: "
                    + string.Join(", ", Parts.OrderBy(p => p.At).Select(p => p.Name + (p.At - _signIn).TotalSeconds.ToString(" +0.0", CultureInfo.InvariantCulture)));
            }
            _signIn = default;
            IEnumerable<string> before = File.Exists(path) ? File.ReadLines(path).TakeLast(29).ToList() : [];
            File.WriteAllLines(path, before.Append(line));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { Log.Write(e); }
    }

    /// <summary>What TryMeStart.exe saw: one part in each line, its name and its time as Windows counts it.</summary>
    static List<(string, DateTime)> BeforeUs(DateTime signIn)
    {
        string path = Path.Combine(Settings.Dir, "start.steps");
        if (!File.Exists(path)) return [];
        return File.ReadLines(path).Select(line => line.Split('='))
            .Select(part => (part[0], DateTime.FromFileTime(long.Parse(part[^1], CultureInfo.InvariantCulture))))
            .Where(part => part.Item2 >= signIn.AddSeconds(-5)).ToList(); // older ones are from the start before
    }

    static DateTime SignIn()
    {
        const int currentSession = -1, sessionInfo = 24, signIn = 200; // WTSINFOW.LogonTime
        if (!WTSQuerySessionInformationW(0, currentSession, sessionInfo, out nint info, out int size)) return default;
        try { return size >= signIn + 8 ? DateTime.FromFileTime(Marshal.ReadInt64(info, signIn)) : default; }
        finally { WTSFreeMemory(info); }
    }

    [DllImport("wtsapi32.dll")] static extern bool WTSQuerySessionInformationW(nint server, int session, int what, out nint info, out int size);
    [DllImport("wtsapi32.dll")] static extern void WTSFreeMemory(nint memory);
}
