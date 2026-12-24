using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static TryMe.Native;

namespace TryMe;

/// <summary>The face of a sheet of glass: its tint, or the line of light round it, brightest where the corners catch it.</summary>
internal sealed class GlassFace(bool line, double radius) : FrameworkElement
{
    /// <summary>Without blur behind it the glass is nearly solid.</summary>
    public bool Solid;

    protected override void OnRender(DrawingContext dc)
    {
        var all = new Rect(0, 0, ActualWidth, ActualHeight);
        if (!line) dc.DrawRoundedRectangle(Solid ? Theme.Solid : Theme.Sheet, null, all, radius, radius);
        else DrawLine(dc, all, radius);
    }

    public static void DrawLine(DrawingContext dc, Rect all, double radius)
    {
        void Stroke(Brush brush, double inset, double width)
        {
            var pen = new Pen(brush, width);
            pen.Freeze();
            double middle = inset + width / 2;
            dc.DrawRoundedRectangle(null, pen, Rect.Inflate(all, -middle, -middle), radius - middle, radius - middle);
        }
        // A faint glow inwards from the edge: two soft inner shadows of white, ring by ring.
        for (int i = 0; i < 12; i++) Stroke(Theme.Of(0xFFFFFF, 0.13 * Fall(i + 0.5, 7) + 0.20 * Fall(i + 0.5, 1.5)), i, 1);
        if (!Theme.Dark) Stroke(Theme.Of(Theme.Glass.Ink, 0.24), 0, 0.5);
        Stroke(Theme.Of(0xFFFFFF, 0.34), 0, 1.25);
        Stroke(Corner(all.TopLeft, 130, 0.98), 0, 1.25);
        Stroke(Corner(all.TopRight, 130, 0.98), 0, 1.25);
        Stroke(Corner(all.BottomRight, 110, 0.85), 0, 1.25);
        Stroke(Corner(all.BottomLeft, 110, 0.85), 0, 1.25);
    }

    /// <summary>What is left of a blurred edge at this distance inside it.</summary>
    static double Fall(double distance, double sigma) => 0.5 * Math.Exp(-0.717 * distance / sigma - 0.416 * distance * distance / sigma / sigma);

    static Brush Corner(Point at, double reach, double strength)
    {
        Color white = Color.FromArgb((byte)(strength * 255), 255, 255, 255);
        var brush = new RadialGradientBrush(white, Color.FromArgb(0, 255, 255, 255))
        {
            MappingMode = BrushMappingMode.Absolute, Center = at, GradientOrigin = at, RadiusX = reach, RadiusY = reach,
        };
        brush.Freeze();
        return brush;
    }
}

/// <summary>
/// The light line of the Dock's plate as a finished picture in three parts: while the Dock grows
/// and shrinks only the middle one is stretched, and nothing is drawn anew.
/// </summary>
internal sealed class GlassLine
{
    const double Cap = 140; // the light of a corner reaches 130
    (double High, double Radius, double Scale, Glass Glass) _for;
    CroppedBitmap? _left, _middle, _right;

    public void Draw(DrawingContext dc, Rect all, double radius, double scale)
    {
        double cap = Math.Round(Cap * scale) / scale, middle = 8 / scale;
        if (all.Width <= 2 * cap + middle)
        {
            GlassFace.DrawLine(dc, all, radius);
            return;
        }
        var wanted = (all.Height, radius, scale, Theme.Glass);
        if (_left is null || wanted != _for)
        {
            _for = wanted;
            var visual = new DrawingVisual();
            using (DrawingContext one = visual.RenderOpen()) GlassFace.DrawLine(one, new Rect(0, 0, 2 * cap + middle, all.Height), radius);
            int side = (int)Math.Round(cap * scale), high = (int)Math.Round(all.Height * scale);
            var whole = new RenderTargetBitmap(2 * side + 8, high, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            whole.Render(visual);
            CroppedBitmap Part(int x, int w)
            {
                var part = new CroppedBitmap(whole, new Int32Rect(x, 0, w, high));
                part.Freeze();
                return part;
            }
            (_left, _middle, _right) = (Part(0, side), Part(side, 8), Part(side + 8, side));
        }
        dc.DrawImage(_left, new Rect(all.X, all.Y, cap, all.Height));
        dc.DrawImage(_middle, new Rect(all.X + cap, all.Y, all.Width - 2 * cap, all.Height));
        dc.DrawImage(_right, new Rect(all.Right - cap, all.Y, cap, all.Height));
    }
}

/// <summary>
/// A panel of glass above everything else. Windows draws the blur and the shadow, this window the
/// rest. It slides eight units into place while it fades in; one panel is open at a time, and Esc
/// or a click elsewhere closes it. Built when opened, dropped when closed.
/// </summary>
internal abstract class GlassPanel : Window
{
    const double Travel = 8, FadeMs = 160, SlideMs = 340, Room = 90; // Room: for the shadow
    static GlassPanel? s_open;

    /// <summary>The open panel, if any.</summary>
    public static GlassPanel? Current => s_open;

    readonly Backdrop _backdrop;
    readonly double _radius;
    readonly bool _fromTop, _takesFocus;
    readonly Border _body = new();
    readonly GlassFace _tint, _line;
    readonly List<Action> _undo = new();
    readonly DispatcherTimer _motion = new(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(8) };
    readonly System.Diagnostics.Stopwatch _clock = new();
    IntPtr _hwnd, _restore;
    Point _at;
    double _alpha, _from, _last, _slowest;
    bool _leaving, _ready;

    /// <summary>The panel starts to close, for whatever reason.</summary>
    public event Action? Leaving;

    /// <param name="fromTop">It hangs under the Menu Bar; otherwise it stands on the Dock.</param>
    /// <param name="takesFocus">False: the window the user works in stays active, and he closes nothing.</param>
    protected GlassPanel(string title, bool fromTop, bool takesFocus = true, double radius = 20)
    {
        (_fromTop, _takesFocus, _radius) = (fromTop, takesFocus, radius);
        _backdrop = new Backdrop(title + " backdrop");
        Title = title;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = takesFocus;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        FontFamily = Ui.Font;
        FontSize = Ui.FontSize;
        UseLayoutRounding = true;
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        _tint = new GlassFace(line: false, radius) { Solid = !_backdrop.Works };
        _line = new GlassFace(line: true, radius) { IsHitTestVisible = false };
        var layers = new Grid();
        layers.Children.Add(_tint);
        layers.Children.Add(_body);
        layers.Children.Add(_line);
        Content = layers;
        _body.SizeChanged += (_, _) => _body.Clip = Rounded(_body.RenderSize);
        new WindowInteropHelper(this).Owner = _backdrop.Handle; // the glass stays directly beneath it
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            AddExStyle(_hwnd, WS_EX_TOOLWINDOW | (takesFocus ? 0 : WS_EX_NOACTIVATE));
            Cloak(true); // until the first picture is finished
        };
        SizeChanged += (_, _) => Settle();
        ContentRendered += (_, _) => Appear();
        if (takesFocus) Deactivated += (_, _) => Dismiss(false);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            if (EscapeCloses()) Dismiss(true);
        };
        _motion.Tick += (_, _) => Step();
        Theme.Changed += OnThemeChanged;
    }

    Geometry Rounded(Size size)
    {
        var shape = new RectangleGeometry(new Rect(size), _radius, _radius);
        shape.Freeze();
        return shape;
    }

    // ---- for the panels themselves -----------------------------------------------

    /// <summary>The content, in the colours of now. Called again when the colours change.</summary>
    protected abstract UIElement Build();

    /// <summary>Where the top left corner belongs.</summary>
    protected abstract Point Place(Size panel, Size screen);

    /// <summary>What the keyboard is on when the panel opens.</summary>
    protected virtual UIElement? First => null;

    /// <summary>Esc closes, unless the panel first uses it (to clear a search).</summary>
    protected virtual bool EscapeCloses() => true;

    /// <summary>Whether it slides and fades. The app switcher is there at once.</summary>
    protected virtual bool Moves => Ui.Moves;

    /// <summary>Do this when the panel closes or is built again: stop a timer, stop listening.</summary>
    protected void Later(Action undo) => _undo.Add(undo);

    protected bool Closing_ => _leaving;

    protected void Rebuild()
    {
        Undo();
        _body.Child = Build();
        TextElement.SetForeground(_body, Theme.Ink);
        _tint.InvalidateVisual();
        _line.InvalidateVisual();
        Settle();
    }

    protected virtual void OnThemeChanged()
    {
        if (!_leaving) Rebuild();
    }

    void Undo()
    {
        foreach (Action undo in _undo) undo();
        _undo.Clear();
    }

    // ---- opening and closing ----------------------------------------------------------

    public void Present()
    {
        PopupWindow.CloseAll(false);
        _clock.Restart();
        IntPtr front = GetForegroundWindow();
        _restore = s_open is { } other && other._hwnd == front ? other._restore : front;
        s_open?.Dismiss(false);
        s_open = this;
        Rebuild();
        Show();
        // Never left invisible, even if the first-picture event does not come.
        var guard = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        guard.Tick += (_, _) => { guard.Stop(); Appear(); };
        guard.Start();
        if (!_takesFocus) return;
        if (GetForegroundWindow() != _hwnd && !SetForegroundWindow(_hwnd)) FocusWindow(_hwnd);
        (First ?? this).Focus();
    }

    void Appear()
    {
        if (_ready || _leaving) return;
        _ready = true;
        Settle(); // a panel that keeps its first size got that size before it had a window to place
        Log.Diag($"panel {Title} open, first picture after {_clock.ElapsedMilliseconds} ms");
        if (!Moves)
        {
            Fade(1);
            Move(0);
            _backdrop.Show(true);
            Cloak(false);
            return;
        }
        Fade(0);
        _backdrop.Show(true);
        Cloak(false);
        StartMotion();
        Step();
    }

    /// <param name="restore">The window from before gets the keyboard back.</param>
    public void Dismiss(bool restore)
    {
        if (_leaving) return;
        _leaving = true;
        if (s_open == this) s_open = null;
        IsHitTestVisible = false;
        Theme.Changed -= OnThemeChanged;
        Leaving?.Invoke();
        if (restore && _takesFocus && IsWindow(_restore)) SetForegroundWindow(_restore);
        if (!_ready)
        {
            End();
            return;
        }
        if (!Moves)
        {
            End();
            return;
        }
        _from = _alpha;
        StartMotion();
    }

    void StartMotion()
    {
        (_last, _slowest) = (0, 0);
        _clock.Restart();
        _motion.Start();
    }

    /// <summary>Close it without any motion: a game starts or TryMe ends.</summary>
    public static void DropAll()
    {
        if (s_open is not { } panel) return;
        panel._ready = false;
        panel.Dismiss(false);
    }

    void End()
    {
        _motion.Stop();
        Undo();
        Close();
        _backdrop.Dispose();
        MemoryRelease.Soon();
    }

    void Step()
    {
        double ms = _clock.Elapsed.TotalMilliseconds;
        (_slowest, _last) = (Math.Max(_slowest, ms - _last), ms);
        if (_leaving)
        {
            double t = Math.Min(1, ms / FadeMs);
            Fade(_from * (1 - t));
            Move((_fromTop ? -1 : 1) * Travel * t * t);
            if (t < 1) return;
            Log.Diag($"panel {Title} closed, slowest picture {_slowest:0} ms");
            End();
            return;
        }
        double fade = Math.Min(1, ms / FadeMs), slide = Math.Min(1, ms / SlideMs);
        if (_alpha < 1) Fade(fade * (2 - fade));
        Move((_fromTop ? -1 : 1) * Travel * Math.Pow(1 - slide, 5));
        if (slide < 1) return;
        _motion.Stop();
        Log.Diag($"panel {Title} in place, slowest picture {_slowest:0} ms");
    }

    // ---- both windows together ----------------------------------------------------------

    /// <summary>
    /// The whole finished window becomes see-through; WPF does not draw it again for that.
    /// </summary>
    void Fade(double alpha)
    {
        _alpha = alpha;
        _backdrop.Opacity = alpha;
        var blend = new LiveNative.BLENDFUNCTION { Alpha = (byte)Math.Round(alpha * 255), Format = 1 };
        UpdateLayeredWindow(_hwnd, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, ref blend, 2);
    }

    double Scale => VisualTreeHelper.GetDpi(this).DpiScaleX;

    /// <summary>The size changed or the panel is new: put the glass under it.</summary>
    void Settle()
    {
        if (_hwnd == IntPtr.Zero || ActualWidth == 0) return;
        double k = Scale;
        RECT screen = PrimaryMonitor().monitor;
        _at = Place(new Size(ActualWidth, ActualHeight), new Size(screen.Width / k, screen.Height / k));
        _backdrop.CastShadow(k);
        _backdrop.Shape(Room * k, Room * k, ActualWidth * k, ActualHeight * k, _radius * k);
        SetWindowPos(_backdrop.Handle, IntPtr.Zero, 0, 0, (int)((ActualWidth + 2 * Room) * k), (int)((ActualHeight + 2 * Room) * k), SWP_NOACTIVATE | SWP_NOZORDER | SWP_NOMOVE);
        if (!_motion.IsEnabled) Move(0);
    }

    void Move(double offset)
    {
        double k = Scale;
        int x = (int)Math.Round(_at.X * k), y = (int)Math.Round((_at.Y + offset) * k), room = (int)Math.Round(Room * k);
        const uint only = SWP_NOACTIVATE | SWP_NOZORDER | SWP_NOSIZE;
        IntPtr both = BeginDeferWindowPos(2);
        both = DeferWindowPos(both, _backdrop.Handle, IntPtr.Zero, x - room, y - room, 0, 0, only);
        both = DeferWindowPos(both, _hwnd, IntPtr.Zero, x, y, 0, 0, only);
        EndDeferWindowPos(both);
    }

    void Cloak(bool on)
    {
        int value = on ? 1 : 0;
        LiveNative.DwmSetWindowAttribute(_hwnd, 13, ref value, sizeof(int));
    }

    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, IntPtr position, IntPtr size, IntPtr dc, IntPtr source, uint key, ref LiveNative.BLENDFUNCTION blend, uint flags);
    [DllImport("user32.dll")] static extern IntPtr BeginDeferWindowPos(int count);
    [DllImport("user32.dll")] static extern IntPtr DeferWindowPos(IntPtr all, IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] static extern bool EndDeferWindowPos(IntPtr all);
}
