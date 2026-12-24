using System.Diagnostics;
using static TryMe.LiveNative;

namespace TryMe;

/// <summary>
/// The video behind the desktop icons. Its first picture stands there all the time; the video itself
/// runs in a small process above it (<see cref="VideoHost"/>) and only while somebody can see it, so
/// the 150 MB of the graphics driver never stay behind. Used by the live thread only.
/// </summary>
internal sealed class DesktopVideo : IDisposable
{
    const float FadeSeconds = 0.7f; // together with the shade in DeskFront
    readonly string _program;
    string? _video;
    StillLayer? _still;
    PlayerLayer? _player;
    ILayer? _leaving;                // fades out and uncovers what lies under it
    float _left, _risen = 1;
    double _coveredSince = -1, _retry, _playerSince;
    int _failures;
    bool _seen;

    /// <summary>Told once when a video cannot be shown.</summary>
    public Action<string>? Failed;

    /// <param name="program">This program; started with <c>--video file</c> it becomes the player.</param>
    public DesktopVideo(string program) => _program = program;

    public bool Playing => _player is { Visible: true };

    /// <summary>The player's process number, 0 without one (for the measurements).</summary>
    public int PlayerId => _player?.Id ?? 0;

    /// <summary>Do what is due. Returns the time at which it wants to be called again.</summary>
    public double Step(double now, float seconds, string? video, Surroundings around)
    {
        if (_still is { Fits: false }) Clear(); // Explorer started again or the screen has another size
        if (video != _video || video is not null && _still is null && now >= _retry) Change(video, now);

        if (_leaving is not null)
        {
            _left -= seconds / FadeSeconds;
            _leaving.Alpha(Smooth(Math.Max(0, _left)));
            if (_left > 0) return now + 1 / 60.0;
            _leaving.Dispose();
            _leaving = null;
        }
        if (_still is null) return video is null ? double.MaxValue : _retry;
        if (_risen < 1)
        {
            _risen = Math.Min(1, _risen + seconds / FadeSeconds);
            _still.Alpha(Smooth(_risen));
            return now + 1 / 60.0;
        }

        if (!around.Covered) _coveredSince = -1;
        else if (_coveredSince < 0) _coveredSince = now;
        switch (LivePace.Video(around, around.Covered ? now - _coveredSince : 0))
        {
            case VideoPace.Play when _player is null:
                if (now >= _retry && _failures < 4) (_player, _playerSince) = (new PlayerLayer(_program, video!), now);
                break;
            case VideoPace.Play when !_player.Alive:
                // It ended by itself: another screen size, a new graphics driver, or it cannot play this file.
                if (now - _playerSince > 30) _failures = 0;
                if (_player.Failed && ++_failures == 4) Failed?.Invoke(video!);
                _retry = now + (_player.Failed ? 2 * _failures * _failures : 0.5);
                _player.Dispose();
                _player = null;
                break;
            case VideoPace.Play:
                _player.Hold(false);
                if (!_seen && _player.Visible)
                {
                    _seen = true;
                    StartLog.Mark("video");
                }
                break;
            case VideoPace.Hold:
                _player?.Hold(true);
                break;
            case VideoPace.Off when _player is not null:
                if (around.FullScreen || around.Away) _player.Dispose();
                else (_leaving, _left) = (_player, 1); // the glass of the Menu Bar still shows it: melt into the still picture
                _player = null;
                return now + 1 / 60.0;
        }
        return now + 0.5;
    }

    static float Smooth(float k) => k * k * (3 - 2 * k);

    void Change(string? video, double now)
    {
        (_video, _failures, _retry) = (video, 0, 0);
        _leaving?.Dispose();
        _leaving = null;
        if (_player is { Visible: false })
        {
            _player.Dispose(); // it was still starting
            _player = null;
        }
        StillLayer? old = _still;
        ILayer? top = (ILayer?)_player ?? old;
        _still = null;
        if (video is not null)
        {
            try
            {
                _still = new StillLayer(System.IO.Path.ChangeExtension(video, ".jpg"), behind: top?.Window ?? IntPtr.Zero);
                StartLog.Mark("wallpaper");
            }
            catch (System.ComponentModel.Win32Exception) { _retry = now + 0.2; } // Explorer is not ready yet
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or System.IO.IOException or OutOfMemoryException)
            {
                _retry = double.MaxValue;
                Failed?.Invoke(video + ": " + e.Message);
            }
        }
        if (_player is not null) old?.Dispose(); // it lies unseen under the video
        if (top is null)
        {
            _risen = 0; // over his own wallpaper
            return;
        }
        _still?.Alpha(1);
        (_leaving, _left, _risen, _player) = (top, 1, 1, null);
    }

    void Clear()
    {
        _leaving?.Dispose();
        _player?.Dispose();
        _still?.Dispose();
        (_leaving, _player, _still, _risen) = (null, null, null, 0);
    }

    public void Dispose() => Clear();
}

/// <summary>Something that covers the desktop behind the icons.</summary>
internal interface ILayer : IDisposable
{
    IntPtr Window { get; }
    void Alpha(float alpha);
}

/// <summary>Windows directly behind the desktop icons.</summary>
internal static class BehindIcons
{
    /// <summary>
    /// A see-through window as large as the main screen, still invisible. A wallpaper lies behind the
    /// shade and the clock (<see cref="DeskFront"/>) or behind another wallpaper; those two lie directly behind the icons.
    /// </summary>
    public static IntPtr Create(string title, int width, int height, IntPtr behind = default, bool front = false)
    {
        IntPtr desktop = FindWindowW("Progman", null), icons = Icons();
        // Asks Explorer to draw its own wallpaper in a separate window below the icons.
        SendMessageTimeoutW(desktop, 0x052C, 0xD, 1, 0, 1000, out _);
        IntPtr window = CreateWindow(WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOREDIRECTIONBITMAP, title, 0, 0, width, height, desktop, child: true);
        SetLayeredWindowAttributes(window, 0, 0, 2);
        if (behind == IntPtr.Zero && !front) behind = FindWindowExW(desktop, IntPtr.Zero, "Static", DeskFront.Title);
        // With more screens the desktop window starts left of or above the main one.
        SetWindowPos(window, behind != IntPtr.Zero ? behind : icons, -GetSystemMetrics(76), -GetSystemMetrics(77), width, height, 0x50);
        return window;
    }

    /// <summary>Explorer's window with the desktop icons. Right after the sign-in there is none yet.</summary>
    public static IntPtr Icons()
    {
        IntPtr icons = FindWindowExW(FindWindowW("Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null);
        return icons != IntPtr.Zero ? icons : throw new System.ComponentModel.Win32Exception("Explorer has no desktop yet");
    }

    /// <summary>Explorer may make the window with its own wallpaper anew, above everything that lies behind the icons: put it back to the bottom.</summary>
    public static void Straighten()
    {
        const uint next = 2;
        IntPtr explorers = IntPtr.Zero;
        for (IntPtr w = FindWindowExW(FindWindowW("Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null); (w = GetWindow(w, next)) != IntPtr.Zero;)
        {
            string kind = Native.ClassName(w);
            if (kind == "WorkerW") explorers = w;
            else if (explorers != IntPtr.Zero && kind == "Static")
            {
                SetWindowPos(explorers, new IntPtr(1), 0, 0, 0, 0, 0x13); // HWND_BOTTOM; keeps size and place, takes no focus
                Log.Diag("Explorer's wallpaper went back below the live one");
                return;
            }
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window, uint which);
}

/// <summary>The first picture of a video, standing still. Windows keeps it; this process holds no pixels.</summary>
internal sealed class StillLayer : ILayer
{
    readonly int _w = GetSystemMetrics(0), _h = GetSystemMetrics(1);
    readonly LiveSurface _picture;
    readonly Stage _stage;
    public IntPtr Window { get; }

    public StillLayer(string picture, IntPtr behind)
    {
        BehindIcons.Icons(); // before the work with the picture
        _picture = Picture.Load(picture);
        try
        {
            Window = BehindIcons.Create("TryMe Still", _w, _h, behind);
            _stage = new Stage(Window);
            double scale = Math.Max(_w / (double)_picture.Width, _h / (double)_picture.Height), w = _w / scale, h = _h / scale;
            _stage.Add(_picture, (_picture.Width - w) / 2, (_picture.Height - h) / 2, w, h, 0, 0, _w, _h);
            _picture.Present();
            _picture.Finish();
            _stage.Commit();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>False once Explorer took the window away or the screen has another size.</summary>
    public bool Fits => IsWindow(Window) && _w == GetSystemMetrics(0) && _h == GetSystemMetrics(1);

    public void Alpha(float alpha) => SetLayeredWindowAttributes(Window, 0, (byte)(alpha * 255), 2);

    public void Dispose()
    {
        _stage?.Dispose();
        _picture.Dispose();
        DestroyWindow(Window);
    }
}

/// <summary>The playing video: this program once more, as a small process that only plays.</summary>
internal sealed class PlayerLayer : ILayer
{
    readonly Process _process;
    bool _hold;

    public PlayerLayer(string program, string video)
    {
        var start = new ProcessStartInfo(program) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true };
        start.ArgumentList.Add(VideoHost.Switch);
        start.ArgumentList.Add(video);
        _process = Process.Start(start)!;
    }

    public int Id => _process.Id;
    public bool Alive => !_process.HasExited;
    public bool Failed => _process.HasExited && _process.ExitCode != 0;

    public IntPtr Window
    {
        get
        {
            IntPtr desktop = FindWindowW("Progman", null), window = IntPtr.Zero;
            while ((window = FindWindowExW(desktop, window, "Static", VideoHost.Title)) != IntPtr.Zero)
            {
                _ = GetWindowThreadProcessId(window, out int owner);
                if (owner == _process.Id) return window;
            }
            return IntPtr.Zero;
        }
    }

    /// <summary>Its first picture is on the desktop.</summary>
    public bool Visible => Alive && GetLayeredWindowAttributes(Window, out _, out byte alpha, out _) && alpha > 0;

    public void Hold(bool hold)
    {
        if (hold == _hold) return;
        _hold = hold;
        Tell(hold ? "hold" : "play");
    }

    public void Alpha(float alpha) => SetLayeredWindowAttributes(Window, 0, (byte)(alpha * 255), 2);

    void Tell(string word)
    {
        try { _process.StandardInput.WriteLine(word); }
        catch (System.IO.IOException) { } // it has just ended; Alive tells
    }

    /// <summary>Its input ends, so it ends. The same happens by itself when TryMe is gone.</summary>
    public void Dispose()
    {
        try { _process.StandardInput.Close(); }
        catch (System.IO.IOException) { } // it was faster
        _process.Dispose();
    }
}
