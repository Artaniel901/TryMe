using System.Runtime.InteropServices;
using Microsoft.CSharp.RuntimeBinder;

namespace TryMe;

internal sealed record CatalogApp(string Name, string Target);

/// <summary>
/// Every app in the Windows "All apps" list (shell:AppsFolder), desktop and Store apps alike, and
/// the shortcuts on the desktop that are not in it: TryMe hides the icons there. Read on a
/// background thread; the last list is kept so Launchpad opens at once.
/// </summary>
internal static class AppCatalog
{
    const string Folder = @"shell:AppsFolder\";
    static List<CatalogApp> s_apps = new(), s_all = new();
    static DateTime s_read;
    static Task<List<CatalogApp>>? s_reading;

    // The last list, on disk, so Launchpad and Spotlight never read the whole shell list while open.
    static readonly string StoreFile =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TryMe", "apps.tsv");

    public static IReadOnlyList<CatalogApp> Current => s_all;

    /// <summary>
    /// For Launchpad and Spotlight opening: the stored list if there is one (no shell work while the
    /// overlay is on screen); only the very first time is the list read now. True if it is being read.
    /// </summary>
    public static bool Prepare(Action whenRead)
    {
        if (s_apps.Count == 0) Load();
        s_all = WithDesktop(s_apps);
        if (s_apps.Count > 0) return false;
        var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        _ = Refresh().ContinueWith(_ => dispatcher.BeginInvoke(whenRead));
        return true;
    }

    /// <summary>
    /// After Launchpad or Spotlight closed: read the list again if it is older than two minutes, so
    /// new apps show next time. Done after closing, so its memory never adds to the overlay's.
    /// </summary>
    public static void RefreshAfterUse()
    {
        if (DateTime.UtcNow - s_read < TimeSpan.FromMinutes(2)) return;
        var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        _ = Refresh().ContinueWith(_ => dispatcher.BeginInvoke(MemoryRelease.Soon));
    }

    /// <summary>The list, read again when it is older than a minute.</summary>
    public static Task<List<CatalogApp>> Refresh()
    {
        if (s_reading is { IsCompleted: false }) return s_reading;
        if (DateTime.UtcNow - s_read < TimeSpan.FromMinutes(1) && s_apps.Count > 0) return Task.FromResult(s_apps);
        s_reading = Task.Run(ReadOnStaThread).ContinueWith(t =>
        {
            if (t.Result.Count > 0)
            {
                s_apps = t.Result;
                s_all = WithDesktop(s_apps);
                s_read = DateTime.UtcNow;
                Save(t.Result);
            }
            return s_apps;
        }, TaskScheduler.Default);
        return s_reading;
    }

    static void Load()
    {
        try
        {
            if (!File.Exists(StoreFile)) return;
            var list = new List<CatalogApp>();
            foreach (string line in File.ReadLines(StoreFile))
                if (line.Split('\t') is [var name, var target] && name.Length > 0 && target.StartsWith(Folder, StringComparison.OrdinalIgnoreCase))
                    list.Add(new CatalogApp(name, target));
            if (list.Count == 0) return;
            s_apps = list;
            s_read = File.GetLastWriteTimeUtc(StoreFile);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static void Save(List<CatalogApp> apps)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StoreFile)!);
            string temp = StoreFile + ".tmp";
            File.WriteAllLines(temp, apps.Where(a => !a.Name.Contains('\t') && !a.Target.Contains('\t')).Select(a => a.Name + "\t" + a.Target));
            File.Move(temp, StoreFile, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Open an app the way the Start menu does, a shortcut the way the desktop does.</summary>
    public static bool Launch(CatalogApp app) =>
        app.Target.StartsWith(Folder, StringComparison.OrdinalIgnoreCase) ? Ui.Open(AppResolver.ExplorerPath, "\"" + app.Target + "\"") : Ui.Open(app.Target);

    static List<CatalogApp> WithDesktop(List<CatalogApp> apps)
    {
        var names = new HashSet<string>(apps.Select(a => a.Name), StringComparer.OrdinalIgnoreCase);
        var all = new List<CatalogApp>(apps);
        foreach (var folder in new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory })
        {
            try
            {
                foreach (string path in Directory.EnumerateFiles(Environment.GetFolderPath(folder)))
                    if (Path.GetExtension(path).ToLowerInvariant() is ".lnk" or ".url" && names.Add(Path.GetFileNameWithoutExtension(path)))
                        all.Add(new CatalogApp(Path.GetFileNameWithoutExtension(path), path));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { Log.Write(e); }
        }
        all.Sort(ByName);
        return all;
    }

    static int ByName(CatalogApp a, CatalogApp b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);

    static List<CatalogApp> ReadOnStaThread()
    {
        var result = new List<CatalogApp>();
        var thread = new Thread(() =>
        {
            try
            {
                if (Type.GetTypeFromProgID("Shell.Application") is not { } type) return;
                dynamic shell = Activator.CreateInstance(type)!;
                dynamic folder = shell.NameSpace(Folder.TrimEnd('\\'));
                dynamic items = folder.Items();
                int count = items.Count;
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < count; i++)
                {
                    dynamic item = items.Item(i);
                    string name = ((string?)item.Name ?? "").Trim(), path = item.Path ?? ""; // some start with a space nobody sees
                    if (path.Length == 0 || !AppFilter.IsApp(name, path) || !seen.Add(name + "|" + path)) continue;
                    result.Add(new CatalogApp(name, Folder + path));
                }
                Marshal.FinalReleaseComObject(shell);
            }
            catch (Exception e) when (e is COMException or RuntimeBinderException or InvalidCastException) { Log.Write(e); }
        }) { IsBackground = true, Name = "App catalog" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        result.Sort(ByName);
        return result;
    }
}

internal sealed record FoundFile(string Name, string Path);

/// <summary>
/// File names in the user's own folders for Spotlight. Built in the background when Spotlight
/// opens, capped in depth and count, and dropped a while after Spotlight closes so it costs no
/// memory while unused.
/// </summary>
internal static class FileIndex
{
    public const int MaxFiles = 15000, MaxDepth = 4;
    static List<FoundFile>? s_files;
    static DateTime s_built;
    static Task? s_building;
    static readonly System.Windows.Threading.DispatcherTimer Drop = new() { Interval = TimeSpan.FromMinutes(2) };

    static FileIndex() => Drop.Tick += (_, _) =>
    {
        Drop.Stop();
        s_files = null;
        MemoryRelease.Soon();
    };

    public static bool Ready => s_files is not null;

    /// <summary>Start (re)building unless a fresh index exists; <paramref name="done"/> runs on the UI thread.</summary>
    public static void Prepare(Action done)
    {
        Drop.Stop();
        if (s_files is not null && DateTime.UtcNow - s_built < TimeSpan.FromMinutes(5)) return;
        if (s_building is { IsCompleted: false }) return;
        var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        s_building = Task.Run(() =>
        {
            List<FoundFile> files = Build();
            dispatcher.BeginInvoke(() =>
            {
                s_files = files;
                s_built = DateTime.UtcNow;
                done();
            });
        });
    }

    /// <summary>Spotlight closed: keep the index for a little while in case it opens again.</summary>
    public static void Release() => Drop.Start();

    public static List<FoundFile> Search(string query, int max)
    {
        if (s_files is null || query.Trim().Length < 2) return new();
        return s_files.Select(f => (f, score: SearchMatch.Score(query, f.Name)))
            .Where(x => x.score >= 400) // no scattered-letter matches among thousands of files
            .OrderByDescending(x => x.score).ThenBy(x => x.f.Name.Length)
            .Take(max).Select(x => x.f).ToList();
    }

    static List<FoundFile> Build()
    {
        var files = new List<FoundFile>();
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true, MaxRecursionDepth = MaxDepth, IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.Temporary,
        };
        foreach (Environment.SpecialFolder folder in new[]
                 {
                     Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures,
                     Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.MyMusic,
                 })
            Add(Environment.GetFolderPath(folder));
        Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));
        return files;

        void Add(string root)
        {
            if (root.Length == 0 || !Directory.Exists(root)) return;
            try
            {
                foreach (string path in Directory.EnumerateFiles(root, "*", options))
                {
                    if (files.Count >= MaxFiles) return;
                    if (path.Contains(@"\node_modules\", StringComparison.OrdinalIgnoreCase) || path.Contains(@"\.git\")) continue;
                    files.Add(new FoundFile(Path.GetFileName(path), path));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
