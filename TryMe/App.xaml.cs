using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Microsoft.CSharp.RuntimeBinder;
using static TryMe.Native;

namespace TryMe;

/// <summary>Starts the Menu Bar and Dock next to Explorer and ties their shared state together.</summary>
public partial class App : Application
{
    Mutex? _mutex;
    Settings _settings = null!;
    WindowTracker _tracker = null!;
    Panels _panels = null!;
    MenuBarWindow? _bar;
    DockWindow _dock = null!;
    TaskbarAutoHide _taskbar = null!;
    readonly TaskbarHider _hider = new();
    WindowSizer _sizer = null!;
    SettingsWindow? _settingsWindow;
    bool _fullscreen, _ended;
    IntPtr _fullWindow; // the last window seen covering the screen
    const int SW_SHOWMINNOACTIVE = 7;
    readonly DispatcherTimer _recheck = new() { Interval = TimeSpan.FromMilliseconds(400) };
    SystemChanges _system = null!;
    KeyHook? _keys;
    AppSwitcher? _switcher;
    Hotkeys? _hotkeys;
    readonly DispatcherTimer _corners = new() { Interval = TimeSpan.FromMilliseconds(100) };
    readonly CornerTracker _cornerTracker = new();
    SpotlightWindow? _spotlight;
    LaunchpadWindow? _launchpad;
    MissionControl? _mission;
    QuickLookWindow? _quickLook;
    LiveDesktop? _desktop;
    ExplorerGlass? _explorer;
    AppButtons? _buttons;
    SpaceSlide? _spaces;
    TouchpadSwipe? _touchpad;
    WindowScale? _scale;
    readonly DispatcherTimer _autoTheme = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Drawn on the CPU: Direct3D is never loaded, and a full-screen overlay no longer leaves
        // driver buffers behind. Measured 2026-11-24, same scenario: committed memory 52 instead of
        // 74 MB at start and 92 instead of 124-173 MB after Launchpad and Mission Control, with the
        // same CPU while the Dock magnifies. The blur glass is DWM's, so it is unaffected.
        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        _mutex = new Mutex(true, @"Local\TryMe.SingleInstance", out bool first);
        // "TryMe.exe --quit" asks the running copy to exit cleanly (same as Keluar in the tray menu).
        var quit = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\TryMe.Quit");
        if (!first)
        {
            if (e.Args.Contains("--quit")) quit.Set();
            Shutdown(); // already running
            return;
        }
        _settings = Settings.Load();
        Say.Language = _settings.Language;
        _taskbar = new TaskbarAutoHide(ReadTaskbarState, WriteTaskbarState, _settings.TaskbarPrevState, () => Taskbar);
        _system = new SystemChanges(_settings, () => _taskbar.Previous ?? ReadTaskbarState());
        if (e.Args.Contains("--quit"))
        {
            // Nothing is running (it may have crashed): give back the taskbar and every Windows setting.
            RestoreTaskbar();
            _system.RestoreAll();
            ExplorerGlass.Restore();
            Shutdown();
            return;
        }
        StartLog.Begin();
        SessionQuestion.TakeOver();
        ThreadPool.RegisterWaitForSingleObject(quit, (_, _) => Dispatcher.BeginInvoke(() => Shutdown()), null, Timeout.Infinite, true);
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Write(args.Exception);
            args.Handled = true;
        };
        // Even a crash must not leave the user without a taskbar.
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex) Log.Write(ex);
            GiveBack();
        };
        LiveDesktop.Start(_settings);
        Theme.Update(_settings);
        _settings.Changed += () => Say.Language = _settings.Language; // before anyone else hears of it and writes text

        if (_settings.Pinned is null)
        {
            _settings.Pinned = DefaultPins();
            _settings.Save();
        }
        // The Menu Bar and the Dock come first; whatever has to wait for Explorer follows in Settle. Only a
        // taskbar that is in the way goes before them, or the Dock would start above it and jump down.
        AppBar.Wait = Taskbar == IntPtr.Zero || _settings.HideTaskbar && _taskbar.Previous is not null;
        if (!AppBar.Wait) ApplyTaskbarPreference();
        _settings.Changed += ApplyTaskbarPreference;

        _tracker = new WindowTracker();
        _sizer = new WindowSizer(_settings);
        _tracker.WindowCreated += _sizer.OnCreated;
        _panels = new Panels(_settings, _tracker);
        _bar = new MenuBarWindow(_settings, _tracker, _panels, OpenSettings, () => Shutdown());
        _dock = new DockWindow(_settings, _tracker, _panels, OpenSettings);
        _tracker.ForegroundMoved += CheckFullscreen;
        _bar.FullscreenHint += () =>
        {
            CheckFullscreen();
            _recheck.Stop(); // the window may still be resizing when Windows sends the hint
            _recheck.Start();
        };
        _recheck.Tick += (_, _) =>
        {
            _recheck.Stop();
            CheckFullscreen();
        };
        _bar.EnvironmentChanged += _dock.Relayout;
        _bar.ShellRestarted += ApplyTaskbarPreference; // a new Explorer brings a new taskbar; it goes before the Dock finds its place
        _bar.ShellRestarted += _dock.OnShellRestarted;
        _bar.SessionEnds += EndSession;

        StartLog.Mark("windows made");
        StartPicture.Wait([_bar.Handle, .. _dock.Handles]);
        _bar.Show();
        _dock.ShowDock();
        Dispatcher.BeginInvoke(DispatcherPriority.Background, async () =>
        {
            POINT? click = await StartPicture.Swap(_settings.HideTaskbar);
            Settle();
            if (click is { Y: StartPicture.InDock } inDock) _dock.PressResting(inDock.X);
            else if (click is { } place) _bar?.PressAt(place);
        });
    }

    /// <summary>The second part of the start, once the Menu Bar and the Dock are on the screen.</summary>
    void Settle()
    {
        if (_bar is null) return;
        StartLog.Mark("Menu Bar and Dock");
        _tracker.Start();

        // ---- the desktop itself ----
        _desktop = new LiveDesktop(_settings);
        _desktop.Woke += _bar.UpdateClock;
        _desktop.Woke += CheckAutoTheme;
        _bar.EnvironmentChanged += _desktop.Refresh;
        _bar.ShellRestarted += _desktop.Refresh;
        _tracker.ForegroundMoved += _desktop.Look;
        _bar.WallpaperChanged += () => Theme.Update(_settings);

        // ---- places on the screen, the taskbar, the tray ----
        if (AppBar.Wait)
        {
            AppBar.Wait = false;
            ApplyTaskbarPreference();
            _dock.Relayout();
        }
        _bar.Settle();

        // ---- Mac features ----
        _system.Apply();
        _settings.Changed += _system.Apply;
        _bar.ColorsChanged += _system.Apply;
        _bar.ShellRestarted += _system.Apply;
        _explorer = new ExplorerGlass(new ExplorerMenu(_settings).Open);
        _buttons = new AppButtons(_explorer.Has);
        Native.Changing = _buttons.Changing;
        _buttons.Filled += window => Dispatcher.BeginInvoke(() => _sizer.Leave(window));
        ApplyExplorer();
        _settings.Changed += ApplyExplorer;
        _tracker.WindowCreated += _explorer.OnCreated;
        _tracker.WindowCreated += _buttons.OnCreated;
        _bar.ShellRestarted += _explorer.Renew;
        _bar.ColorsChanged += () => { ApplyExplorer(); _explorer.Renew(); _buttons.Renew(); };
        _bar.EnvironmentChanged += _buttons.Rescaled;
        _bar.OpenSpotlight = ToggleSpotlight;
        _dock.OpenLaunchpad = ToggleLaunchpad;
        _switcher = new AppSwitcher(_tracker);
        _spaces = new SpaceSlide(_bar.Handle, _dock.Handles);
        _scale = new WindowScale(_bar.Handle, _dock.Handles, w =>
        {
            try { return Dispatcher.Invoke(() => _dock.IconPixelBox(w), DispatcherPriority.Send, CancellationToken.None, TimeSpan.FromMilliseconds(40)); }
            catch { return null; }
        });
        WindowScale.OnMinimize = (w, commit) => _scale?.Minimize(w, commit) == true;
        _dock.OnRestore = (w, icon) => _scale?.Restore(w, icon) == true;
        TilePopover.GreenHovered = (w, r) => Dispatcher.BeginInvoke(() =>
        {
            if (_settings.WindowTiling && !_fullscreen) TilePopover.ShowFor(w, r, _sizer.Leave);
        });
        _touchpad = new TouchpadSwipe();
        _touchpad.Swiped += OnTouchpadSwipe;
        _keys = new KeyHook { VolumeKeys = _panels.Audio.Available, Control = _explorer.Soon, SpaceStep = _spaces.Step };
        _keys.Step += back => _switcher.Step(back);
        _keys.Commit += () => _switcher.Commit();
        _keys.Cancel += () => _switcher.Cancel();
        _keys.QuickLookToggle += ToggleQuickLook;
        _keys.Volume += step =>
        {
            if (step == 0) _panels.ToggleMute();
            else _panels.StepVolume(step);
        };
        _panels.Audio.Changed += () => _keys.VolumeKeys = _panels.Audio.Available;
        _hotkeys = new Hotkeys();
        _hotkeys.Pressed += id =>
        {
            switch (id)
            {
                case Hotkeys.Id.Spotlight: ToggleSpotlight(); break;
                case Hotkeys.Id.MissionControl: ToggleMissionControl(); break;
                case Hotkeys.Id.Launchpad: ToggleLaunchpad(); break;
                case Hotkeys.Id.Screenshot: ScreenshotHud.Begin(); break;
            }
        };
        _autoTheme.Tick += (_, _) => CheckAutoTheme();
        _corners.Tick += (_, _) => CheckCorners();
        ApplyFeatures();
        _settings.Changed += ApplyFeatures;

        var later = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(15) };
        later.Tick += (_, _) =>
        {
            later.Stop();
            Calm();
        };
        later.Start();
    }

    /// <summary>The third part, when the sign-in is over: what nobody sees.</summary>
    void Calm()
    {
        StartLog.Write();
        if (!_system.ReturnWallpaper())
        {
            var again = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(10) };
            again.Tick += (_, _) => { if (_system.ReturnWallpaper()) again.Stop(); };
            again.Start();
        }
        _dock.RenewIcons();
        _panels.Audio.Look();
        KeepPicture();
    }

    /// <summary>The picture for the next sign-in is made now as well, in case the PC goes off without a word.</summary>
    async void KeepPicture()
    {
        await Task.Run(Autostart.Renew);
        if (!Autostart.Known || _bar is null || _ended) return;
        await StartPicture.Save(_settings, _bar, _dock);
        MemoryRelease.Soon();
    }

    // ---- the end ------------------------------------------------------------

    /// <summary>
    /// The PC starts anew or the user signs out. When TryMe opens with the next session, the desktop
    /// stays as it is, so that nothing else shows up before it; otherwise the user gets everything back.
    /// </summary>
    void EndSession()
    {
        if (_ended) return;
        _ended = true;
        if (Autostart.Known)
        {
            _hider.Show(); // hidden by itself again at the next start; but if a program still stops the end, there is a taskbar
            _system.KeepForNextStart(LiveDesktop.NextStill(_settings));
            if (_bar is not null) StartPicture.Save(_settings, _bar, _dock, goingOff: true);
        }
        else GiveBack();
    }

    /// <summary>Everything as the user had it without TryMe.</summary>
    void GiveBack()
    {
        WindowScale.OnMinimize = null;
        TilePopover.GreenHovered = null;
        _scale?.Dispose();
        _spaces?.Stop();
        _buttons?.Stop();
        _explorer?.Stop();
        _desktop?.LetGo(); // before the icons come back
        _system.RestoreAll();
        RestoreTaskbar();
    }

    /// <summary>The look of the windows: File Explorer in glass, and the round buttons of the others.</summary>
    void ApplyExplorer()
    {
        _explorer?.Set(_settings.GlassExplorer, _settings.ExplorerToolbar, _settings.LightExplorerGlass);
        _buttons?.Set(_settings.RoundButtons, _explorer?.Style == ExplorerStyle.DarkGlass);
    }

    void ApplyFeatures()
    {
        bool motion = _settings.Motion && Ui.Moves && !_fullscreen;
        bool spaceSlide = _settings.SpaceSlide && motion;
        if (_spaces is not null) _spaces.Enabled = spaceSlide;
        if (_scale is not null) _scale.Enabled = _settings.DockScale && motion;
        _touchpad?.Set(_settings.TouchpadSwipe && !_fullscreen);
        if (_keys is not null)
        {
            _keys.AltTab = _settings.AppSwitcher;
            _keys.SpaceSlide = spaceSlide;
            _keys.QuickLook = _settings.QuickLook && !_fullscreen;
            _keys.Suspended = _fullscreen;
        }
        _hotkeys?.Set(_settings.Shortcuts);
        ScheduleAutoTheme();
        bool corners = _settings.HotCorners && new[] { _settings.CornerTopLeft, _settings.CornerTopRight, _settings.CornerBottomLeft, _settings.CornerBottomRight }
            .Any(c => c != CornerAction.None);
        if (corners != _corners.IsEnabled)
        {
            if (corners) _corners.Start();
            else _corners.Stop();
        }
    }

    void ScheduleAutoTheme()
    {
        _autoTheme.Stop();
        if (_settings.Appearance != ThemeChoice.Auto) return;
        DateTime now = DateTime.Now;
        TimeSpan wait = AutoAppearance.NextSwitch(now) - now + TimeSpan.FromSeconds(1);
        if (wait < TimeSpan.FromSeconds(2)) wait = TimeSpan.FromSeconds(2);
        _autoTheme.Interval = wait;
        _autoTheme.Start();
    }

    void CheckAutoTheme()
    {
        if (_settings.Appearance != ThemeChoice.Auto) return;
        _system.Apply();
        ApplyExplorer();
        _buttons?.Renew();
        ScheduleAutoTheme();
    }

    void OnTouchpadSwipe(SwipeKind kind)
    {
        if (_fullscreen || !_settings.TouchpadSwipe) return;
        Log.Diag("touchpad gesture: " + kind);
        if (kind is SwipeKind.Next or SwipeKind.Prev)
        {
            CloseOverlays();
            PopupWindow.CloseAll(false);
            List<IntPtr> windows = VisibleAppWindows();
            IntPtr active = ActiveStripWindow(windows);
            bool animate = _settings.SpaceSlide && _settings.Motion && Ui.Moves;
            _spaces?.SlideApp(kind == SwipeKind.Next ? 1 : -1, windows, active, animate);
        }
        else if (kind == SwipeKind.Up)
        {
            if (_mission is null) ToggleMissionControl();
        }
        else if (kind == SwipeKind.Down)
        {
            if (_mission is not null) _mission.Dismiss();
            else { CloseOverlays(); PressWinKey(0x44); } // Win+D Show Desktop
        }
        else if (kind == SwipeKind.Pinch)
        {
            ToggleLaunchpad();
        }
        else if (kind == SwipeKind.Spread)
        {
            CloseOverlays();
            PopupWindow.CloseAll(false);
            PressWinKey(0x44); // Win+D Show Desktop
        }
    }

    List<IntPtr> VisibleAppWindows()
    {
        var list = new List<IntPtr>();
        foreach (RunningApp app in _tracker.Apps)
            foreach (IntPtr w in app.Windows)
                if (IsWindow(w) && IsWindowVisible(w) && !IsIconic(w))
                    list.Add(w);
        return list;
    }

    static IntPtr ActiveStripWindow(IReadOnlyList<IntPtr> windows)
    {
        IntPtr fg = GetForegroundWindow();
        if (windows.Contains(fg)) return fg;
        if (fg != IntPtr.Zero)
        {
            IntPtr owner = GetWindow(fg, GW_OWNER);
            if (owner != IntPtr.Zero && windows.Contains(owner)) return owner;
        }
        return IntPtr.Zero;
    }

    // ---- overlays ----------------------------------------------------------

    /// <summary>One at a time: opening one closes the others.</summary>
    void CloseOverlays()
    {
        _spotlight?.Dismiss(false);
        _launchpad?.Dismiss();
        _mission?.Dismiss();
        _quickLook?.Dismiss(false);
        TilePopover.CloseCurrent();
    }

    void ToggleQuickLook(IntPtr explorerHwnd)
    {
        if (_quickLook is not null) { _quickLook.Dismiss(true); return; }
        if (!_settings.QuickLook || _fullscreen || explorerHwnd == IntPtr.Zero) return;
        string? path = ExplorerSelection.SelectedPath(explorerHwnd);
        if (path is null) return;
        CloseOverlays();
        PopupWindow.CloseAll(false);
        var w = _quickLook = new QuickLookWindow(path);
        if (_keys is not null) _keys.QuickLookOpen = true;
        w.Leaving += () =>
        {
            if (_quickLook == w) _quickLook = null;
            if (_keys is not null) _keys.QuickLookOpen = false;
        };
        w.Closed += (_, _) =>
        {
            if (_quickLook == w) _quickLook = null;
            if (_keys is not null) _keys.QuickLookOpen = false;
        };
        w.Present();
        Log.Diag("quick look opened: " + Path.GetFileName(path));
    }

    void ToggleSpotlight()
    {
        if (_spotlight is not null) { _spotlight.Dismiss(true); return; }
        CloseOverlays();
        PopupWindow.CloseAll(false);
        var w = _spotlight = new SpotlightWindow(_settings);
        w.Leaving += () => { if (_spotlight == w) _spotlight = null; };
        w.Present();
        Log.Diag("spotlight opened");
    }

    void ToggleLaunchpad()
    {
        if (_launchpad is not null) { _launchpad.Dismiss(); return; }
        CloseOverlays();
        PopupWindow.CloseAll(false);
        var w = _launchpad = new LaunchpadWindow();
        w.Closed += (_, _) => { if (_launchpad == w) _launchpad = null; };
        w.Present();
        Log.Diag($"launchpad opened: {AppCatalog.Current.Count} apps known");
    }

    void ToggleMissionControl()
    {
        if (_mission is not null) { _mission.Dismiss(); return; }
        if (!MissionControl.HasWindows(_tracker)) return; // never open an empty blurred screen when no window is open
        CloseOverlays();
        PopupWindow.CloseAll(false);
        var w = _mission = new MissionControl(_tracker);
        w.Closed += (_, _) => { if (_mission == w) _mission = null; };
        w.Present();
    }

    // ---- hot corners --------------------------------------------------------

    void CheckCorners()
    {
        // On the Secure Desktop (Ctrl+Alt+Del, UAC, Lock screen), GetCursorPos fails and leaves (0, 0),
        // which would otherwise look like resting in the top-left hot corner (Mission Control).
        if (!GetCursorPos(out POINT p))
        {
            _cornerTracker.Reset();
            return;
        }
        RECT m = PrimaryMonitor().monitor;
        Corner corner = _cornerTracker.Sample(p.X, p.Y, new Area(m.Left, m.Top, m.Width, m.Height), _corners.Interval.TotalSeconds);
        // Nothing while a game or video is fullscreen, while dragging, or while a menu is open.
        if (corner == Corner.None || _fullscreen || LeftButtonDown() || PopupWindow.IsOpen) return;
        CornerAction action = corner switch
        {
            Corner.TopLeft => _settings.CornerTopLeft,
            Corner.TopRight => _settings.CornerTopRight,
            Corner.BottomLeft => _settings.CornerBottomLeft,
            _ => _settings.CornerBottomRight,
        };
        Log.Diag($"hot corner {corner}: {action}");
        switch (action)
        {
            case CornerAction.MissionControl: ToggleMissionControl(); break;
            case CornerAction.Launchpad: ToggleLaunchpad(); break;
            case CornerAction.Spotlight: ToggleSpotlight(); break;
            case CornerAction.Desktop: CloseOverlays(); PressWinKey(0x44); break; // Win+D
            case CornerAction.Notifications: Ui.Open("ms-actioncenter:"); break;
        }
    }

    // ---- backups ------------------------------------------------------------

    bool RestoreBackup(string path)
    {
        bool ok = _system.Restore(path, state =>
        {
            RestoreTaskbar(); // let go of the held taskbar change first
            if (state is int saved) WriteTaskbarState(saved);
        });
        Log.Diag("backup restored: " + Path.GetFileName(path) + " ok=" + ok);
        return ok;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_bar is not null)
        {
            CloseOverlays();
            _autoTheme.Stop();
            WindowScale.OnMinimize = null;
            TilePopover.GreenHovered = null;
            _keys?.Dispose();
            _touchpad?.Dispose();
            _scale?.Dispose();
            _spaces?.Dispose();
            _hotkeys?.Dispose();
            _corners.Stop();
            _desktop?.Dispose();
            if (_ended)
            {
                _buttons?.Stop();
                _explorer?.Stop();
            }
            else GiveBack();
            _panels.Dispose();
            _bar.Cleanup();
            _dock.Cleanup();
            _tracker.Dispose();
        }
        _mutex?.Dispose();
        base.OnExit(e);
    }

    void OpenSettings()
    {
        if (_settingsWindow is not null)
        {
            _settingsWindow.Activate();
            return;
        }
        _settingsWindow = new SettingsWindow(_settings, _system, RestoreBackup, _hotkeys?.Taken ?? Enumerable.Empty<string>());
        _settingsWindow.Closed += (_, _) =>
        {
            _settingsWindow = null;
            MemoryRelease.Soon();
        };
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    // ---- Windows taskbar ---------------------------------------------------

    /// <summary>Zero while Explorer is still starting.</summary>
    static IntPtr Taskbar => FindWindow("Shell_TrayWnd", null);

    static APPBARDATA TaskbarData() => new() { cbSize = (uint)Marshal.SizeOf<APPBARDATA>(), hWnd = Taskbar };

    static int ReadTaskbarState()
    {
        APPBARDATA data = TaskbarData();
        return (int)SHAppBarMessage(ABM_GETSTATE, ref data).ToUInt32();
    }

    static void WriteTaskbarState(int state)
    {
        APPBARDATA data = TaskbarData();
        data.lParam = state;
        SHAppBarMessage(ABM_SETSTATE, ref data);
    }

    /// <summary>
    /// While the user keeps "hide the taskbar" on, the Windows taskbar is off the screen: auto-hide
    /// frees its space for the Dock and the bar itself is hidden so it never slides up. The
    /// auto-hide state from before is kept in the settings file, so it survives a crash and a new
    /// start of the PC, and both are put back when the option is turned off or the app exits.
    /// </summary>
    void ApplyTaskbarPreference()
    {
        if (_settings.HideTaskbar)
        {
            if (Taskbar != IntPtr.Zero && (_taskbar.Previous is null || (ReadTaskbarState() & TaskbarAutoHide.AutoHideBit) == 0))
            {
                if (_taskbar.Previous is null) _system.Backup(Say.It("Before hiding the taskbar", "Sebelum menyembunyikan taskbar"), true);
                _taskbar.Enable();
            }
            _hider.Hide();
        }
        else if (_hider.Active || _taskbar.Previous is not null)
        {
            _hider.Show();
            _taskbar.Restore();
        }
        if (_settings.TaskbarPrevState == _taskbar.Previous) return;
        _settings.TaskbarPrevState = _taskbar.Previous;
        _settings.Save();
    }

    void RestoreTaskbar()
    {
        try
        {
            _taskbar.Restore();
            _hider.Show();
            _settings.TaskbarPrevState = _taskbar.Previous;
            _settings.Save();
        }
        catch (Exception e) { Log.Write(e); }
    }

    // ---- fullscreen -------------------------------------------------------

    /// <summary>Step aside while another app covers the whole screen (video, games, F11).</summary>
    void CheckFullscreen()
    {
        if (_bar is null) return;
        IntPtr front = GetForegroundWindow();
        if (front == IntPtr.Zero) return;
        GetWindowThreadProcessId(front, out uint pid);
        if (pid == AppResolver.OwnPid) return;
        string cls = ClassName(front);
        bool full;
        if (cls is "Progman" or "WorkerW") full = false; // the desktop itself
        else if (cls == "Windows.UI.Core.CoreWindow" || (AppResolver.IsExplorer(pid) && cls is not ("CabinetWClass" or "ExploreWClass")))
            return; // Start, search, Alt+Tab and the taskbar say nothing about the app underneath
        else
        {
            GetWindowRect(front, out RECT r);
            RECT m = PrimaryMonitor().monitor;
            full = r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom;
        }
        if (full) _fullWindow = front;
        else if (_fullWindow != IntPtr.Zero && front != _fullWindow) TuckAwayFullscreen(front);
        if (full == _fullscreen) return;
        _fullscreen = full;
        bool motion = _settings.Motion && Ui.Moves && !full;
        bool spaceSlide = _settings.SpaceSlide && motion;
        if (_spaces is not null) _spaces.Enabled = spaceSlide;
        if (_scale is not null) _scale.Enabled = _settings.DockScale && motion;
        _touchpad?.Set(_settings.TouchpadSwipe && !full);
        if (_keys is not null)
        {
            _keys.Suspended = full; // a game keeps Windows' own Alt+Tab and volume keys
            _keys.SpaceSlide = spaceSlide;
            _keys.QuickLook = _settings.QuickLook && !full;
        }
        if (full) { _quickLook?.Dismiss(false); TilePopover.CloseCurrent(); }
        _bar.SetHidden(full);
        _dock.SetHidden(full);
        if (_desktop is not null) _desktop.FullScreen = full;
    }

    /// <summary>
    /// Like a fullscreen app's own Space on the Mac: once the user moves on to another app, the
    /// fullscreen window (video, game) goes to the Dock instead of staying behind and showing
    /// around the Dock and the Menu Bar. Its Dock icon brings it back fullscreen.
    /// </summary>
    void TuckAwayFullscreen(IntPtr front)
    {
        IntPtr full = _fullWindow;
        _fullWindow = IntPtr.Zero;
        if (!_settings.FullscreenSpaces || !IsWindow(full) || IsIconic(full)) return;
        GetWindowThreadProcessId(full, out uint fullPid);
        GetWindowThreadProcessId(front, out uint frontPid);
        if (fullPid == frontPid) return; // its own dialog or another window of the same app
        // Only when the new app is on the same monitor and the window still covers that monitor.
        IntPtr monitor = MonitorFromWindow(full, 2);
        if (monitor != MonitorFromWindow(front, 2)) return;
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(monitor, ref info);
        GetWindowRect(full, out RECT r);
        RECT m = info.rcMonitor;
        if (r.Left > m.Left || r.Top > m.Top || r.Right < m.Right || r.Bottom < m.Bottom) return;
        ShowWindow(full, SW_SHOWMINNOACTIVE);
        Log.Diag($"fullscreen window minimized: {ClassName(full)} after switching to {ClassName(front)}");
    }

    // ---- first run --------------------------------------------------------

    /// <summary>Start with File Explorer, the apps pinned to the Windows taskbar, and Settings.</summary>
    static List<PinnedApp> DefaultPins()
    {
        var apps = new List<AppIdentity> { AppResolver.ForExe(AppResolver.ExplorerPath) };
        try
        {
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
            if (Directory.Exists(folder) && Type.GetTypeFromProgID("WScript.Shell") is { } type)
            {
                dynamic shell = Activator.CreateInstance(type)!;
                foreach (string shortcut in Directory.GetFiles(folder, "*.lnk"))
                {
                    string target = shell.CreateShortcut(shortcut).TargetPath ?? "";
                    if (target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(target)) apps.Add(AppResolver.ForExe(target));
                }
            }
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or RuntimeBinderException)
        {
            Log.Write(e);
        }
        apps.Add(AppResolver.ForAumid("windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel", "Settings"));
        return apps.DistinctBy(a => a.Key).Take(10).Select(a => new PinnedApp { Key = a.Key, Target = a.Target, Name = a.Name }).ToList();
    }
}
