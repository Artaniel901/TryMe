using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using static TryMe.Native;

namespace TryMe;

/// <summary>
/// The apps that keep running beside the open windows: the ones that put an icon in Windows'
/// notification area and run now. Windows' own ones are left out; they have their place already.
/// </summary>
internal static class BackgroundApps
{
    const string Known = @"Control Panel\NotifyIconSettings";
    static readonly string[] Silent = { "nvcontainer.exe" }; // no window and nothing to choose

    /// <summary>One process per app, off the UI thread; <see cref="AppResolver"/> then gives its name.</summary>
    public static List<uint> Read()
    {
        var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (RegistryKey? all = Registry.CurrentUser.OpenSubKey(Known))
            foreach (string name in all?.GetSubKeyNames() ?? Array.Empty<string>())
            {
                using RegistryKey? one = all!.OpenSubKey(name);
                if (one?.GetValue("ExecutablePath") is string path) listed.Add(Expand(path));
            }
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
        listed.RemoveWhere(p => p.StartsWith(windows, StringComparison.OrdinalIgnoreCase) || Silent.Contains(Path.GetFileName(p), StringComparer.OrdinalIgnoreCase)
                                || p.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase));
        var found = new List<uint>();
        var ids = new uint[4096];
        if (!K32EnumProcesses(ids, ids.Length * sizeof(uint), out int bytes)) return found;
        for (int i = 0; i < bytes / sizeof(uint); i++)
        {
            IntPtr process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, ids[i]);
            if (process == IntPtr.Zero) continue;
            var path = new StringBuilder(1024);
            uint size = (uint)path.Capacity;
            bool known = QueryFullProcessImageName(process, 0, path, ref size);
            CloseHandle(process);
            if (known && listed.Remove(path.ToString())) found.Add(ids[i]); // an app with many processes counts once
        }
        return found;
    }

    /// <summary>Windows writes well-known folders as {id}\rest.</summary>
    static string Expand(string path)
    {
        int end = path.IndexOf('}');
        if (!path.StartsWith('{') || end < 0 || !Guid.TryParse(path[..(end + 1)], out Guid folder)) return path;
        if (SHGetKnownFolderPath(folder, 0, IntPtr.Zero, out IntPtr text) != 0) return path;
        string start = Marshal.PtrToStringUni(text)!;
        CoTaskMemFree(text);
        return start + path[(end + 1)..];
    }

    [DllImport("kernel32.dll")] static extern bool K32EnumProcesses([Out] uint[] ids, int size, out int needed);
    [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath(in Guid folder, uint flags, IntPtr token, out IntPtr path);
}
