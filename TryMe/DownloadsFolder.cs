using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace TryMe;

/// <summary>The user's Downloads folder, wherever he keeps it, and word when something in it changes.</summary>
internal sealed class DownloadsFolder : IDisposable
{
    readonly FileSystemWatcher? _watcher;
    readonly DispatcherTimer _settle = new() { Interval = TimeSpan.FromMilliseconds(400) }; // a download changes its name several times

    public string Path { get; }

    /// <summary>Raised on the UI thread.</summary>
    public event Action? Changed;

    public DownloadsFolder()
    {
        var id = new Guid("374DE290-123F-4565-9164-39C4925E467B");
        string path = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        if (SHGetKnownFolderPath(id, 0, IntPtr.Zero, out IntPtr text) == 0)
        {
            path = Marshal.PtrToStringUni(text)!;
            Native.CoTaskMemFree(text);
        }
        Path = path;
        _settle.Tick += (_, _) =>
        {
            _settle.Stop();
            Changed?.Invoke();
        };
        try
        {
            _watcher = new FileSystemWatcher(path) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite };
            void Heard(object sender, FileSystemEventArgs e) => _settle.Dispatcher.BeginInvoke(() => { _settle.Stop(); _settle.Start(); });
            _watcher.Created += Heard;
            _watcher.Deleted += Heard;
            _watcher.Renamed += Heard;
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException) { Log.Write("Downloads: " + e.Message); }
    }

    /// <summary>Everything in it, folders too; off the UI thread.</summary>
    public List<DownloadEntry> Read()
    {
        try
        {
            return new DirectoryInfo(Path).EnumerateFileSystemInfos()
                .Select(f => new DownloadEntry(f.FullName, f.CreationTimeUtc > f.LastWriteTimeUtc ? f.CreationTimeUtc : f.LastWriteTimeUtc, (f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0))
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write("Downloads: " + e.Message);
            return new List<DownloadEntry>();
        }
    }

    public void Dispose()
    {
        _settle.Stop();
        _watcher?.Dispose();
    }

    [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath(in Guid folder, uint flags, IntPtr token, out IntPtr path);
}
