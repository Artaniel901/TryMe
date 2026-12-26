using System.Windows;

namespace TryMe;

/// <summary>
/// Applies the Windows-wide looks the user picked (dark or light mode, TryMe's desktop picture
/// and pointers, hidden desktop icons). Each Windows value is written to the change journal before it is changed, and a
/// backup is saved first, so closing TryMe or turning the option off puts the user's own value back,
/// also when a crash or a new start of the PC came between.
/// </summary>
internal sealed class SystemChanges
{
    readonly Settings _settings;
    readonly ChangeJournal _journal;
    readonly ISystemSetting[] _all = { new ThemeSetting(), new WallpaperSetting(), new CursorSetting(), new DesktopIconsSetting(), new TouchpadSetting() };
    readonly Func<int?> _taskbarOriginal;
    public readonly BackupStore Backups = new(Path.Combine(Settings.Dir, "backups"));
    string? _ourWallpaper;
    bool _applying, _cursorsSet;
    bool? _iconsAsked; // the wish Explorer heard last

    /// <summary>The desktop picture was not replaced because Windows shows a slideshow.</summary>
    public bool WallpaperBlocked { get; private set; }

    public SystemChanges(Settings settings, Func<int?> taskbarOriginal)
    {
        _settings = settings;
        _taskbarOriginal = taskbarOriginal;
        _journal = new ChangeJournal(Path.Combine(Settings.Dir, "changes.json"), _all);
    }

    /// <summary>
    /// The session ends and TryMe opens with the next one: everything stays as it is, and Windows
    /// shows the first picture of the next video from the first moment, until TryMe is there.
    /// </summary>
    public void KeepForNextStart(string? still)
    {
        if (still is null || _settings.MacWallpaper || Scene.IsBuiltIn(_settings.LiveVideo) || !WallpaperSetting.CanReturn() || !WallpaperIsHere) return;
        _journal.Change("wallpaper", () => WallpaperSetting.SetPicture(still));
    }

    /// <summary>
    /// The live desktop lies over the Windows wallpaper now: put the user's own back behind it.
    /// False while the user is on another virtual desktop than the one it belongs to.
    /// </summary>
    public bool ReturnWallpaper()
    {
        if (_settings.MacWallpaper || Scene.IsBuiltIn(_settings.LiveVideo)) return true;
        if (!WallpaperIsHere) return false;
        Undo("wallpaper", IsOurPicture);
        return true;
    }

    bool WallpaperIsHere => WallpaperSetting.IsHere(_journal.Original("wallpaper"));

    public void Apply()
    {
        if (_applying) return;
        _applying = true;
        try
        {
            ApplyTheme();
            Theme.Update(_settings);
            ApplyWallpaper();
            ApplyCursors();
            ApplyIcons();
            ApplyTouchpad();
        }
        catch (Exception e) { Log.Write(e); }
        finally { _applying = false; }
    }

    void ApplyTheme()
    {
        if (_settings.Appearance == ThemeChoice.FollowWindows)
        {
            Undo("theme", _ => true);
            return;
        }
        bool dark = _settings.Appearance == ThemeChoice.Auto
            ? AutoAppearance.IsDark(DateTime.Now.TimeOfDay)
            : _settings.Appearance == ThemeChoice.Dark;
        if (ThemeSetting.WindowsIsDark() == dark) return; // Windows already looks like that
        Change("theme", Say.It("Before changing dark or light mode", "Sebelum mengubah mode gelap/terang"), () => ThemeSetting.Set(dark));
    }

    void ApplyWallpaper()
    {
        WallpaperBlocked = false;
        bool builtIn = Scene.IsBuiltIn(_settings.LiveVideo);
        if (!_settings.MacWallpaper && !builtIn)
        {
            if (_ourWallpaper is not null) ReturnWallpaper(); // one that stands in at the start stays a moment longer
            _ourWallpaper = null;
            return;
        }
        if (!_journal.Holds("wallpaper") && WallpaperSetting.IsSlideshow())
        {
            WallpaperBlocked = true;
            return;
        }
        var (w, h) = ScreenPixels();
        string path = builtIn ? Art.ThemeWallpaper(_settings.LiveVideo!, w, h) : Art.Wallpaper(w, h, Theme.Dark);
        if (path == _ourWallpaper) return;
        if (_journal.Holds("wallpaper") && RegValues.Text(new WallpaperSetting().Read()["Wallpaper"]) == path)
        {
            _ourWallpaper = path; // still there from the last session
            return;
        }
        Change("wallpaper", Say.It("Before setting TryMe's wallpaper", "Sebelum memasang wallpaper TryMe"), () => WallpaperSetting.SetPicture(path));
        _ourWallpaper = path;
        MemoryRelease.Soon(); // drawing the picture used a large bitmap
    }

    void ApplyCursors()
    {
        if (!_settings.MacCursors)
        {
            Undo("cursors", IsOurPointer);
            _cursorsSet = false;
            return;
        }
        if (_cursorsSet) return;
        _cursorsSet = true;
        Dictionary<string, string> files = Art.Cursors();
        if (_journal.Holds("cursors") && RegValues.Text(new CursorSetting().Read()["Arrow"]) == files["Arrow"]) return; // still there from the last session
        Change("cursors", Say.It("Before setting TryMe's pointers", "Sebelum memasang kursor TryMe"), () => CursorSetting.Set(files));
        MemoryRelease.Soon();
    }

    /// <summary>
    /// No backup for this one: no file is touched, Explorer only stops drawing them. Asked once for
    /// each wish, so whoever switches them on the desktop itself meanwhile keeps that.
    /// </summary>
    void ApplyIcons()
    {
        bool wanted = _settings.DesktopIcons;
        if (_iconsAsked == wanted || !DesktopIcons.Ready) return; // Explorer's message at its start brings it here again
        _iconsAsked = wanted;
        if (_journal.Original("icons") is { } theirs && theirs["Shown"] == (wanted ? "sz:yes" : "sz:no")) _journal.Restore("icons");
        else if (DesktopIcons.Shown != wanted) _journal.Change("icons", () => DesktopIcons.Shown = wanted);
        Log.Diag("desktop icons " + (wanted ? "shown" : "hidden"));
    }

    void ApplyTouchpad()
    {
        if (!_settings.TouchpadSwipe || !TouchpadSwipe.Available)
        {
            Undo("touchpad", TouchpadSetting.IsDisabled);
            return;
        }
        if (TouchpadSetting.IsDisabled()) return;
        Change("touchpad", Say.It("Before changing 3-finger touchpad swipe", "Sebelum mengubah geser touchpad 3 jari"), () => TouchpadSetting.Set(0));
    }

    static bool IsOurPicture(Dictionary<string, string?> now) =>
        RegValues.Text(now.GetValueOrDefault("Wallpaper")) is { } path
        && (path.StartsWith(Art.Dir, StringComparison.OrdinalIgnoreCase) || path.StartsWith(LiveDesktop.Folder, StringComparison.OrdinalIgnoreCase));

    static bool IsOurPointer(Dictionary<string, string?> now) =>
        RegValues.Text(now.GetValueOrDefault("Arrow"))?.StartsWith(Art.Dir, StringComparison.OrdinalIgnoreCase) == true;

    void Change(string name, string reason, Action apply)
    {
        if (!_journal.Holds(name)) Backup(reason, true);
        _journal.Change(name, apply);
        Log.Diag("system change: " + name);
    }

    /// <summary>Put the user's value back, unless they changed it in Windows themselves meanwhile.</summary>
    void Undo(string name, Func<Dictionary<string, string?>, bool> stillOurs)
    {
        if (!_journal.Holds(name)) return;
        ISystemSetting setting = _all.First(s => s.Name == name);
        if (stillOurs(setting.Read())) _journal.Restore(name);
        else _journal.Forget(name);
        Log.Diag("system restore: " + name);
    }

    /// <summary>Everything back as the user had it.</summary>
    public void RestoreAll()
    {
        try
        {
            foreach (string name in _journal.Held.ToList())
            {
                if (name == "wallpaper" && !WallpaperIsHere) continue; // at the next start
                ISystemSetting setting = _all.First(s => s.Name == name);
                var current = setting.Read();
                bool ours = name switch
                {
                    "wallpaper" => IsOurPicture(current),
                    "cursors" => IsOurPointer(current),
                    "touchpad" => TouchpadSetting.IsDisabled(current),
                    _ => true,
                };
                if (ours) _journal.Restore(name);
                else _journal.Forget(name);
            }
            (_ourWallpaper, _cursorsSet, _iconsAsked) = (null, false, null);
        }
        catch (Exception e) { Log.Write(e); }
    }

    // ---- backups -------------------------------------------------------------

    /// <summary>Save TryMe's preferences and the user's own Windows values (not TryMe's replacements).</summary>
    public string? Backup(string reason, bool automatic)
    {
        try
        {
            var backup = new Backup
            {
                Created = DateTime.Now, Reason = reason, Automatic = automatic, TryMe = _settings.ToJson(), TaskbarState = _taskbarOriginal(),
            };
            foreach (ISystemSetting s in _all) backup.Windows[s.Name] = _journal.Original(s.Name) ?? s.Read();
            string? path = Backups.Save(backup);
            if (path is not null) Log.Diag("backup saved: " + Path.GetFileName(path) + " " + reason);
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write(e);
            return null;
        }
    }

    /// <summary>
    /// Restore a backup: TryMe's own changes are undone, the saved Windows values written, then
    /// TryMe's saved preferences applied (which may change Windows again, journaled as usual).
    /// </summary>
    public bool Restore(string path, Action<int?> restoreTaskbar)
    {
        Backup? backup = BackupStore.Load(path);
        if (backup is null) return false;
        Backup(Say.It("Before restoring the backup of ", "Sebelum memulihkan cadangan ") + backup.Created.ToString("d MMM yyyy ", Say.Culture) + Say.Time(backup.Created), false); // the restore itself can be undone
        RestoreAll();
        foreach (ISystemSetting s in _all)
            if (backup.Windows.TryGetValue(s.Name, out var values))
                s.Write(values);
        restoreTaskbar(backup.TaskbarState);
        if (backup.TryMe.Length > 0 && !_settings.CopyFrom(backup.TryMe)) return false;
        _settings.Commit();
        return true;
    }

    static (int w, int h) ScreenPixels()
    {
        var (monitor, _) = Native.PrimaryMonitor();
        return (monitor.Right - monitor.Left, monitor.Bottom - monitor.Top);
    }
}
