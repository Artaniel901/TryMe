using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using static TryMe.Native;

namespace TryMe;

internal enum Placement { Below, Above, Right }

/// <summary>One row of a menu: check mark, text, shortcut and a chevron for a submenu.</summary>
internal sealed class MenuRow : ClickTarget
{
    public readonly MenuNode Node;
    readonly TextBlock? _shortcut;

    public MenuRow(MenuNode node, bool gutter)
    {
        Node = node;
        Kind = AutomationControlType.MenuItem;
        AutomationName = node.Text;
        IsEnabled = node.Enabled;
        Height = 24;
        CornerRadius = new CornerRadius(7);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gutter ? 21 : 9) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(node.Children is null ? 9 : 22) });
        if (node.Checked) grid.Children.Add(Glyph("", 10, 0));
        var text = new TextBlock
        {
            Text = node.Text, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 420, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        if (node.Shortcut is not null)
        {
            _shortcut = new TextBlock { Text = node.Shortcut, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(28, 0, 0, 0) };
            Grid.SetColumn(_shortcut, 2);
            grid.Children.Add(_shortcut);
        }
        if (node.Children is not null) grid.Children.Add(Glyph("", 9, 3));
        Child = grid;
        SetHot(false);
    }

    static TextBlock Glyph(string glyph, double size, int column)
    {
        var block = new TextBlock
        {
            Text = glyph, FontFamily = Ui.Glyphs, FontSize = size,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
        };
        Grid.SetColumn(block, column);
        return block;
    }

    public void SetHot(bool hot)
    {
        hot &= Node.Enabled;
        Background = hot ? Theme.Lit : Brushes.Transparent;
        // A row that does nothing is a message and stays easy to read; a command that is not available now is faint.
        TextElement.SetForeground(this, hot ? Theme.OnLit : Node.Enabled ? Theme.Ink : Node.Invoke is null ? Theme.Soft : Theme.Faint);
        if (_shortcut is not null) _shortcut.Foreground = hot ? Theme.OnLit : Node.Enabled ? Theme.Soft : Theme.Faint;
    }
}

/// <summary>
/// The menus of the Menu Bar and the Dock. One root window is reused for every
/// menu; it takes keyboard focus while open so Esc and a click elsewhere close it, and it hands
/// focus back to the window the menu belongs to.
/// </summary>
internal sealed class PopupWindow : Window
{
    const double Pad = 28, Radius = 12; // Pad: transparent margin that holds the shadow; it falls lower than it reaches up
    const double PadBelow = Pad + NameLabel.Down;
    static readonly List<PopupWindow> Panes = new();
    static Action? s_onClosed;
    static IntPtr s_restore, s_over;
    static bool s_closing;

    public static bool IsOpen => Panes.Count > 0 && Panes[0].IsVisible;

    readonly int _level;
    readonly Border _panel;
    readonly GlassFace _line = new(line: true, Radius) { IsHitTestVisible = false };
    readonly Image _shadow = new() { Stretch = Stretch.None };
    readonly StackPanel _rows = new() { Background = Brushes.Transparent };
    MenuRow? _hot, _subOwner;

    PopupWindow(int level)
    {
        _level = level;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowActivated = level == 0;
        FontFamily = Ui.Font;
        FontSize = Ui.FontSize;
        UseLayoutRounding = true;

        _panel = new Border { CornerRadius = new CornerRadius(Radius), Padding = new Thickness(5), MinWidth = 120 };
        _shadow.MouseDown += (_, _) => CloseAll(false); // beside the menu is outside the menu
        var layers = new Grid { Margin = new Thickness(Pad, Pad, Pad, PadBelow) };
        layers.Children.Add(new Canvas { Children = { _shadow } });
        layers.Children.Add(_panel);
        layers.Children.Add(_line);
        Content = layers;

        SourceInitialized += (_, _) =>
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            AddExStyle(hwnd, WS_EX_TOOLWINDOW | (level > 0 ? WS_EX_NOACTIVATE : 0));
            if (level > 0) HwndSource.FromHwnd(hwnd)!.AddHook(Submenu);
        };
        _rows.MouseMove += (_, e) => SetHot(FindRow(e.OriginalSource));
        _rows.MouseLeave += (_, _) => SetHot(_subOwner);
        _rows.MouseLeftButtonUp += (_, e) => { if (FindRow(e.OriginalSource) is { } row) Choose(row); };
        if (level == 0)
        {
            Deactivated += (_, _) => { Log.Diag($"popup deactivated: visible={IsVisible}"); CloseAll(false); };
            PreviewKeyDown += (_, e) => e.Handled = OnKey(e.Key);
        }
    }

    /// <summary>
    /// The first menu keeps the focus: a click that took it over would close all menus before the row is chosen.
    /// And the shadow of a submenu lies over the menu it belongs to; the mouse reaches that menu through it.
    /// </summary>
    IntPtr Submenu(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_NCHITTEST = 0x84, HTTRANSPARENT = -1;
        if (msg == (int)WM_MOUSEACTIVATE)
        {
            handled = true;
            return MA_NOACTIVATE; // WS_EX_NOACTIVATE does not hold within a program that is in front already
        }
        if (msg != WM_NCHITTEST) return IntPtr.Zero;
        var at = new Point((short)(lParam.ToInt64() & 0xFFFF), (short)((lParam.ToInt64() >> 16) & 0xFFFF));
        bool Over(PopupWindow pane) => pane.IsVisible && new Rect(pane._panel.RenderSize).Contains(pane._panel.PointFromScreen(at));
        if (Over(this) || !Panes.Take(_level).Any(Over)) return IntPtr.Zero;
        handled = true;
        return HTTRANSPARENT;
    }

    // ---- opening and closing ---------------------------------------------

    /// <summary>Show a menu next to <paramref name="anchor"/> (screen units). A menu already open is replaced.</summary>
    /// <param name="over">The window it lies over, if that is not the desktop: it stays on the screen of that window, and nothing of what is written there shines through.</param>
    public static void ShowMenu(Rect anchor, Placement placement, List<MenuNode> nodes, IntPtr restoreTarget = default, Action? onClosed = null, IntPtr over = default)
    {
        PopupWindow root = Begin(restoreTarget, onClosed);
        s_over = over;
        root.SetRows(nodes);
        root.Present(anchor, placement);
    }

    static PopupWindow Begin(IntPtr restoreTarget, Action? onClosed)
    {
        GlassPanel.Current?.Dismiss(true); // a menu and a panel are never open together
        if (Panes.Count == 0) Panes.Add(new PopupWindow(0));
        HideFrom(1);
        if (restoreTarget != IntPtr.Zero) s_restore = restoreTarget;
        else if (!IsOpen) s_restore = GetForegroundWindow();
        Action? previous = s_onClosed;
        s_onClosed = onClosed;
        previous?.Invoke(); // the menu being replaced is closed now
        return Panes[0];
    }

    /// <summary>Close every menu. With restore, focus returns to the window the menu was opened for.</summary>
    public static void CloseAll(bool restore)
    {
        Log.Diag($"popup close request: open={IsOpen} closing={s_closing} restore={restore}");
        if (!IsOpen || s_closing) return;
        s_closing = true;
        try
        {
            HideFrom(1);
            if (restore && IsWindow(s_restore)) SetForegroundWindow(s_restore);
            PopupWindow root = Panes[0];
            root.Hide();
            root._panel.Child = null;
            root._shadow.Source = null;
            root._rows.Children.Clear();
            Action? closed = s_onClosed;
            s_onClosed = null;
            closed?.Invoke();
            MemoryRelease.Soon();
        }
        finally { s_closing = false; }
    }

    static void HideFrom(int level)
    {
        for (int i = Panes.Count - 1; i >= level; i--)
        {
            if (!Panes[i].IsVisible) continue;
            Panes[i].Hide();
            Panes[i]._shadow.Source = null;
            Panes[i]._rows.Children.Clear();
        }
        if (level >= 1 && level <= Panes.Count) Panes[level - 1]._subOwner = null;
    }

    // ---- content ----------------------------------------------------------

    void SetRows(List<MenuNode> nodes)
    {
        _rows.Children.Clear();
        _hot = _subOwner = null;
        bool gutter = nodes.Any(n => n.Checked);
        bool lastWasRule = true; // no rule at the top, and never two in a row
        foreach (MenuNode node in nodes)
        {
            if (node.Separator)
            {
                if (!lastWasRule) _rows.Children.Add(new Border { Height = 1, Margin = new Thickness(9, 5, 9, 5), Background = Theme.Rule });
                lastWasRule = true;
                continue;
            }
            var row = new MenuRow(node, gutter);
            row.Invoked = () => Choose(row);
            _rows.Children.Add(row);
            lastWasRule = false;
        }
        if (lastWasRule && _rows.Children.Count > 0) _rows.Children.RemoveAt(_rows.Children.Count - 1);
        _panel.Child = _rows;
    }

    void Present(Rect anchor, Placement placement)
    {
        _panel.Background = s_over == IntPtr.Zero ? Theme.Solid : new SolidColorBrush(Color.FromRgb(Theme.Solid.Color.R, Theme.Solid.Color.G, Theme.Solid.Color.B)); // the colours of now
        Rect screen = OnScreen();
        _line.InvalidateVisual();
        TextElement.SetForeground(_panel, Theme.Ink);
        var layers = (FrameworkElement)Content;
        layers.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Size size = layers.DesiredSize; // includes the shadow margin
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX, room = SoftShadow.Room(NameLabel.Blur, scale);
        _shadow.Source = SoftShadow.Picture(size.Width - 2 * Pad, size.Height - Pad - PadBelow, Radius, NameLabel.Blur, NameLabel.Down, NameLabel.Strength, scale);
        Canvas.SetLeft(_shadow, -room);
        Canvas.SetTop(_shadow, -room);
        double left, top;
        switch (placement)
        {
            case Placement.Below:
                left = anchor.Left - Pad;
                top = anchor.Bottom - Pad + 1;
                break;
            case Placement.Above:
                left = anchor.Left + anchor.Width / 2 - size.Width / 2;
                top = anchor.Top - size.Height + PadBelow - 6;
                break;
            default:
                left = anchor.Right - Pad - 2;
                top = anchor.Top - Pad - 5;
                if (left + size.Width - Pad > screen.Right - 4) left = anchor.Left - size.Width + Pad + 2; // open to the left instead
                break;
        }
        Left = Math.Max(screen.Left + 4 - Pad, Math.Min(left, screen.Right - size.Width + Pad - 4));
        Top = Math.Max(screen.Top + 4 - Pad, Math.Min(top, screen.Bottom - size.Height + PadBelow - 4));
        if (!IsVisible) Show();
        if (_level == 0) Log.Diag($"popup shown: visible={IsVisible}");
        if (_level != 0) return;
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (GetForegroundWindow() != hwnd && !SetForegroundWindow(hwnd)) FocusWindow(hwnd);
        Focus();
    }

    /// <summary>The screen this menu belongs on, in its own units. A window has the scaling of the screen it is on, so it goes there before anything is measured.</summary>
    Rect OnScreen()
    {
        const uint Nearest = 2, OnlyMove = 0x15; // SWP_NOSIZE | NOZORDER | NOACTIVATE
        IntPtr monitor = s_over == IntPtr.Zero ? MonitorFromPoint(default, MONITOR_DEFAULTTOPRIMARY) : MonitorFromWindow(s_over, Nearest), hwnd = new WindowInteropHelper(this).EnsureHandle();
        var info = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(monitor, ref info);
        RECT r = info.rcMonitor;
        if (MonitorFromWindow(hwnd, Nearest) != monitor) SetWindowPos(hwnd, IntPtr.Zero, r.Left + r.Width / 2, r.Top + r.Height / 2, 0, 0, OnlyMove);
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        return new Rect(r.Left / scale, r.Top / scale, r.Width / scale, r.Height / scale);
    }

    // ---- interaction ------------------------------------------------------

    static MenuRow? FindRow(object source)
    {
        var current = source as DependencyObject;
        while (current is not null and not MenuRow)
            current = current is Visual ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current);
        return current as MenuRow;
    }

    void SetHot(MenuRow? row)
    {
        if (row == _hot) return;
        _hot?.SetHot(false);
        _hot = row;
        row?.SetHot(true);
        if (row is null) return;
        if (_subOwner is not null && row != _subOwner) HideFrom(_level + 1);
        if (row.Node.Enabled && row.Node.Children is not null && row != _subOwner) OpenSub(row);
    }

    void OpenSub(MenuRow row)
    {
        List<MenuNode>? nodes = row.Node.Children!();
        if (nodes is null || nodes.Count == 0) return;
        while (Panes.Count <= _level + 1) Panes.Add(new PopupWindow(Panes.Count) { Owner = Panes[0] });
        PopupWindow sub = Panes[_level + 1];
        HideFrom(_level + 2);
        sub.SetRows(nodes);
        _subOwner = row;
        sub.Present(Ui.ScreenRect(row), Placement.Right);
    }

    void Choose(MenuRow row)
    {
        if (!row.Node.Enabled) return;
        if (row.Node.Children is not null)
        {
            if (row != _subOwner) OpenSub(row);
            return;
        }
        Action? action = row.Node.Invoke;
        CloseAll(true); // the command must reach its window while that window is active
        action?.Invoke();
    }

    static bool OnKey(Key key)
    {
        PopupWindow pane = Panes.Last(p => p.IsVisible);
        switch (key)
        {
            case Key.Escape: CloseAll(true); return true;
            case Key.Down: pane.MoveHot(1); return true;
            case Key.Up: pane.MoveHot(-1); return true;
            case Key.Enter:
            case Key.Space:
                if (pane._hot is not null) pane.Choose(pane._hot);
                return true;
            case Key.Right:
                if (pane._hot?.Node.Children is not null)
                {
                    pane.Choose(pane._hot);
                    if (pane._level + 1 < Panes.Count && Panes[pane._level + 1].IsVisible) Panes[pane._level + 1].MoveHot(1);
                }
                return true;
            case Key.Left:
                if (pane._level > 0) HideFrom(pane._level);
                return true;
            default: return false;
        }
    }

    void MoveHot(int step)
    {
        var rows = _rows.Children.OfType<MenuRow>().Where(r => r.Node.Enabled).ToList();
        if (rows.Count == 0) return;
        int index = _hot is null ? (step > 0 ? -1 : 0) : rows.IndexOf(_hot);
        MenuRow next = rows[((index + step) % rows.Count + rows.Count) % rows.Count];
        // Keyboard moves only highlight; a submenu opens on Right or Enter.
        if (_subOwner is not null && next != _subOwner) HideFrom(_level + 1);
        _hot?.SetHot(false);
        _hot = next;
        next.SetHot(true);
    }
}
