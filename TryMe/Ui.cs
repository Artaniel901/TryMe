using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using static TryMe.Native;

namespace TryMe;

/// <summary>Shared look and small helpers for the Menu Bar, Dock and menus.</summary>
internal static class Ui
{
    public static readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI");
    public static readonly FontFamily Glyphs = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    public const double FontSize = 13;

    /// <summary>False when "Animation effects" is off in Windows: then everything is where it belongs at once.</summary>
    public static bool Moves => SystemParameters.ClientAreaAnimation;

    public static SolidColorBrush Brush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    /// <summary>Bounds of an element on the screen, in device-independent units.</summary>
    public static Rect ScreenRect(FrameworkElement element)
    {
        DpiScale dpi = VisualTreeHelper.GetDpi(element);
        Point p = element.PointToScreen(new Point(0, 0));
        return new Rect(p.X / dpi.DpiScaleX, p.Y / dpi.DpiScaleY, element.ActualWidth, element.ActualHeight);
    }

    /// <summary>Open a file, app or ms-settings link the way Explorer would.</summary>
    public static bool Open(string target, string? arguments = null)
    {
        try
        {
            using var _ = Process.Start(new ProcessStartInfo(target, arguments ?? "") { UseShellExecute = true });
            return true;
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223)
        {
            return true; // the user said no to the Windows permission prompt: nothing went wrong
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            Log.Write("Could not open " + target + ": " + e.Message);
            return false;
        }
    }
}

/// <summary>A clickable area that screen readers and UI Automation see as a real control.</summary>
internal class ClickTarget : Border
{
    public string AutomationName = "";
    public AutomationControlType Kind = AutomationControlType.Button;
    /// <summary>Runs when assistive technology activates the control.</summary>
    public Action? Invoked;
    /// <summary>For a switch or a choice: whether it is on. Null for a plain button.</summary>
    public bool? Checked;

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    sealed class Peer : FrameworkElementAutomationPeer, IInvokeProvider, IToggleProvider
    {
        readonly ClickTarget _owner;
        public Peer(ClickTarget owner) : base(owner) { _owner = owner; }
        protected override AutomationControlType GetAutomationControlTypeCore() => _owner.Kind;
        protected override string GetNameCore() => _owner.AutomationName;
        protected override string GetClassNameCore() => nameof(ClickTarget);
        protected override bool IsControlElementCore() => true;
        protected override bool IsContentElementCore() => true;
        public override object? GetPattern(PatternInterface pattern) =>
            pattern == PatternInterface.Invoke || pattern == PatternInterface.Toggle && _owner.Checked is not null ? this : base.GetPattern(pattern);

        public ToggleState ToggleState => _owner.Checked == true ? ToggleState.On : ToggleState.Off;
        public void Toggle() => Invoke();

        public void Invoke()
        {
            if (!_owner.IsEnabled) throw new ElementNotEnabledException();
            _owner.Dispatcher.BeginInvoke(() => _owner.Invoked?.Invoke());
        }
    }
}

/// <summary>Reserves a strip of the screen edge so maximized windows stay clear of it.</summary>
internal sealed class AppBar
{
    /// <summary>During the start: take the strip at the edge without asking Explorer, which at the sign-in is busy or not there yet.</summary>
    public static bool Wait;

    readonly IntPtr _hwnd;
    readonly uint _edge, _message;
    bool _registered;
    RECT _last;

    public AppBar(IntPtr hwnd, uint edge, uint callbackMessage)
    {
        _hwnd = hwnd;
        _edge = edge;
        _message = callbackMessage;
    }

    APPBARDATA Data() => new()
    {
        cbSize = (uint)Marshal.SizeOf<APPBARDATA>(), hWnd = _hwnd, uCallbackMessage = _message, uEdge = _edge,
    };

    /// <summary>Reserve the strip and return where Windows placed it, in pixels.</summary>
    public RECT Reserve(int thickness)
    {
        APPBARDATA data = Data();
        data.rc = PrimaryMonitor().monitor;
        if (_edge == ABE_TOP) data.rc.Bottom = data.rc.Top + thickness;
        else data.rc.Top = data.rc.Bottom - thickness;
        if (Wait) return data.rc;
        if (!_registered)
        {
            SHAppBarMessage(ABM_NEW, ref data);
            _registered = true;
            _last = default;
        }
        SHAppBarMessage(ABM_QUERYPOS, ref data); // Windows moves the strip clear of the taskbar and other bars
        if (_edge == ABE_TOP) data.rc.Bottom = data.rc.Top + thickness;
        else data.rc.Top = data.rc.Bottom - thickness;
        // Setting an unchanged position would notify every other bar, which would answer in kind.
        RECT rc = data.rc;
        if (rc.Left != _last.Left || rc.Top != _last.Top || rc.Right != _last.Right || rc.Bottom != _last.Bottom)
        {
            SHAppBarMessage(ABM_SETPOS, ref data);
            _last = rc;
        }
        return rc;
    }

    public void Remove()
    {
        if (!_registered) return;
        APPBARDATA data = Data();
        SHAppBarMessage(ABM_REMOVE, ref data);
        _registered = false;
    }

    /// <summary>Explorer restarted and forgot every reservation.</summary>
    public void Forget() => _registered = false;
}
