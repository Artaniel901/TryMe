using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using static TryMe.Native;

namespace TryMe;

/// <summary>
/// macOS Sequoia-style tiling popover that appears when hovering over a window's round green button.
/// Shows a live glass preview frame on screen as you hover each tile and snaps the window cleanly
/// into halves, quarters, fill, or centered layout with DWM invisible-border compensation.
/// </summary>
internal sealed class TilePopover : GlassPanel
{
    const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;

    /// <summary>Called on any thread when the pointer rests 420 ms on a window's round green button.</summary>
    public static Action<IntPtr, RECT>? GreenHovered;

    static TilePopover? s_open;

    readonly IntPtr _target;
    readonly RECT _anchorPx;
    readonly Action<IntPtr> _onLeave;
    readonly DispatcherTimer _leaveTimer = new() { Interval = TimeSpan.FromMilliseconds(220) };
    TilePreview? _preview;
    bool _pointerInside;

    TilePopover(IntPtr target, RECT anchorPx, Action<IntPtr> onLeave)
        : base("Window tiling", fromTop: true, takesFocus: false, radius: 14)
    {
        (_target, _anchorPx, _onLeave) = (target, anchorPx, onLeave);
        MouseEnter += (_, _) => { _pointerInside = true; _leaveTimer.Stop(); };
        MouseLeave += (_, _) => { _pointerInside = false; HidePreview(); _leaveTimer.Start(); };
        _leaveTimer.Tick += (_, _) =>
        {
            if (_pointerInside || OverAnchor()) return;
            _leaveTimer.Stop();
            Dismiss(false);
        };
        Closed += (_, _) =>
        {
            _leaveTimer.Stop();
            HidePreview();
            if (s_open == this) s_open = null;
        };
        _leaveTimer.Start();
    }

    public static void ShowFor(IntPtr target, RECT anchorPx, Action<IntPtr> onLeave)
    {
        if (target == IntPtr.Zero || !IsWindow(target) || IsIconic(target)) return;
        if (s_open is { _target: var cur } && cur == target) return;
        s_open?.Dismiss(false);
        var pop = s_open = new TilePopover(target, anchorPx, onLeave);
        pop.Present();
    }

    public static void CloseCurrent() => s_open?.Dismiss(false);

    protected override Point Place(Size panel, Size screen)
    {
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double cx = (_anchorPx.Left + _anchorPx.Right) / 2.0 / scale;
        double top = _anchorPx.Bottom / scale + 6;
        double left = Math.Clamp(cx - panel.Width / 2, 10, screen.Width - panel.Width - 10);
        if (top + panel.Height > screen.Height - 10) top = Math.Max(10, _anchorPx.Top / scale - panel.Height - 6);
        return new Point(left, top);
    }

    protected override UIElement Build()
    {
        var row1 = new StackPanel { Orientation = Orientation.Horizontal };
        var row2 = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        foreach (var (slot, tip) in new[]
        {
            (TileSlot.Left, Say.It("Left half", "Separuh kiri")),
            (TileSlot.Right, Say.It("Right half", "Separuh kanan")),
            (TileSlot.Fill, Say.It("Fill screen", "Penuhi layar")),
            (TileSlot.Center, Say.It("Center", "Tengah")),
        }) row1.Children.Add(MakeTile(slot, tip));

        foreach (var (slot, tip) in new[]
        {
            (TileSlot.TopLeft, Say.It("Top left", "Kiri atas")),
            (TileSlot.TopRight, Say.It("Top right", "Kanan atas")),
            (TileSlot.BottomLeft, Say.It("Bottom left", "Kiri bawah")),
            (TileSlot.BottomRight, Say.It("Bottom right", "Kanan bawah")),
        }) row2.Children.Add(MakeTile(slot, tip));

        var stack = new StackPanel { Margin = new Thickness(10) };
        stack.Children.Add(row1);
        stack.Children.Add(row2);
        return stack;
    }

    UIElement MakeTile(TileSlot slot, string tip)
    {
        var glyph = DrawTileGlyph(slot, hot: false);
        var cell = new ClickTarget
        {
            AutomationName = tip,
            ToolTip = tip,
            Width = 44,
            Height = 32,
            CornerRadius = new CornerRadius(7),
            Margin = new Thickness(3, 0, 3, 0),
            Background = Theme.Control,
            Child = glyph,
            Invoked = () => Apply(slot),
        };
        cell.MouseEnter += (_, _) =>
        {
            cell.Background = Theme.ControlHot;
            cell.Child = DrawTileGlyph(slot, hot: true);
            ShowPreview(slot);
        };
        cell.MouseLeave += (_, _) =>
        {
            cell.Background = Theme.Control;
            cell.Child = DrawTileGlyph(slot, hot: false);
            HidePreview();
        };
        cell.MouseLeftButtonUp += (_, e) => { e.Handled = true; Apply(slot); };
        return cell;
    }

    static UIElement DrawTileGlyph(TileSlot slot, bool hot)
    {
        var outer = new Border
        {
            Width = 28,
            Height = 18,
            CornerRadius = new CornerRadius(3),
            BorderBrush = Theme.Soft,
            BorderThickness = new Thickness(1.2),
            Padding = new Thickness(2),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var canvas = new Grid();
        Brush fill = hot ? Theme.Lit : Theme.Ink;
        var part = new Border { Background = fill, CornerRadius = new CornerRadius(1.5) };
        switch (slot)
        {
            case TileSlot.Fill:
                break;
            case TileSlot.Left:
                part.Width = 10; part.HorizontalAlignment = HorizontalAlignment.Left;
                break;
            case TileSlot.Right:
                part.Width = 10; part.HorizontalAlignment = HorizontalAlignment.Right;
                break;
            case TileSlot.Center:
                part.Width = 14; part.Height = 9;
                part.HorizontalAlignment = HorizontalAlignment.Center;
                part.VerticalAlignment = VerticalAlignment.Center;
                break;
            case TileSlot.TopLeft:
                part.Width = 10; part.Height = 5.5; part.HorizontalAlignment = HorizontalAlignment.Left; part.VerticalAlignment = VerticalAlignment.Top;
                break;
            case TileSlot.TopRight:
                part.Width = 10; part.Height = 5.5; part.HorizontalAlignment = HorizontalAlignment.Right; part.VerticalAlignment = VerticalAlignment.Top;
                break;
            case TileSlot.BottomLeft:
                part.Width = 10; part.Height = 5.5; part.HorizontalAlignment = HorizontalAlignment.Left; part.VerticalAlignment = VerticalAlignment.Bottom;
                break;
            case TileSlot.BottomRight:
                part.Width = 10; part.Height = 5.5; part.HorizontalAlignment = HorizontalAlignment.Right; part.VerticalAlignment = VerticalAlignment.Bottom;
                break;
        }
        canvas.Children.Add(part);
        outer.Child = canvas;
        return outer;
    }

    bool OverAnchor() => GetCursorPos(out POINT p)
        && p.X >= _anchorPx.Left - 14 && p.X <= _anchorPx.Right + 14
        && p.Y >= _anchorPx.Top - 10 && p.Y <= _anchorPx.Bottom + 16;

    Box TargetBox(TileSlot slot)
    {
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(MonitorFromWindow(_target, MONITOR_DEFAULTTONEAREST), ref info);
        RECT w = info.rcWork;
        double scale = AppButtons.Scale(_target);
        return WindowMotionPlan.TileRect(slot, new Box(w.Left, w.Top, w.Right, w.Bottom), (int)Math.Round(8 * scale));
    }

    void ShowPreview(TileSlot slot)
    {
        if (!IsWindow(_target)) return;
        Box box = TargetBox(slot);
        _preview ??= new TilePreview();
        _preview.ShowAt(box);
    }

    void HidePreview()
    {
        _preview?.Close();
        _preview = null;
    }

    void Apply(TileSlot slot)
    {
        IntPtr target = _target;
        Dismiss(false);
        if (!IsWindow(target)) return;
        _onLeave(target);
        if (slot == TileSlot.Fill)
        {
            Changing?.Invoke(target, false);
            PostMessage(target, WM_SYSCOMMAND, SC_MAXIMIZE, 0);
            SetForegroundWindow(target);
            return;
        }
        Box box = TargetBox(slot);
        Changing?.Invoke(target, false);
        if (IsZoomed(target)) ShowWindow(target, SW_RESTORE);
        // Compensate for Windows' invisible DWM resize borders so tiled windows align cleanly edge-to-edge.
        int padL = 0, padT = 0, padR = 0, padB = 0;
        if (GetWindowRect(target, out RECT raw) && DwmGetWindowAttribute(target, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT vis, 16) == 0)
        {
            padL = vis.Left - raw.Left;
            padT = vis.Top - raw.Top;
            padR = raw.Right - vis.Right;
            padB = raw.Bottom - vis.Bottom;
        }
        SetWindowPos(target, IntPtr.Zero,
            box.Left - padL, box.Top - padT,
            box.Width + padL + padR, box.Height + padT + padB,
            SWP_NOZORDER | SWP_NOACTIVATE);
        SetForegroundWindow(target);
    }

    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT value, int size);

    /// <summary>Translucent click-through preview rectangle showing where the tiled window will land.</summary>
    sealed class TilePreview : Window
    {
        public TilePreview()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            IsHitTestVisible = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Content = new Border
            {
                Margin = new Thickness(4),
                CornerRadius = new CornerRadius(12),
                Background = Theme.Of(Theme.Glass.Lit, 0.18),
                BorderBrush = Theme.Of(Theme.Glass.Lit, 0.78),
                BorderThickness = new Thickness(2),
            };
            SourceInitialized += (_, _) =>
            {
                IntPtr h = new WindowInteropHelper(this).Handle;
                AddExStyle(h, WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT);
            };
        }

        public void ShowAt(Box box)
        {
            if (!IsVisible) Show();
            IntPtr h = new WindowInteropHelper(this).Handle;
            SetWindowPos(h, HWND_TOPMOST, box.Left, box.Top, box.Width, box.Height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }
    }
}
