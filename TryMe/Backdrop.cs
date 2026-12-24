using System.Numerics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using WinRT;
using static TryMe.Native;

namespace TryMe;

/// <summary>
/// The frosted glass behind the Dock and the panels: a window that shows only a blurred copy of
/// whatever is behind it, cut to a rounded rectangle, and the soft shadow it casts. It takes no
/// clicks and no focus, and the window that draws on top of it is made its owned window so the two
/// always stay together.
/// Where Windows cannot provide the blur (transparency effects switched off, Windows 10)
/// <see cref="Works"/> is false and nothing is shown; the caller then paints a solid surface.
/// </summary>
internal sealed class Backdrop : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct DispatcherQueueOptions { public int Size, ThreadType, ApartmentType; }

    [DllImport("CoreMessaging.dll")] static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, out IntPtr controller);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr CreateWindowEx(int exStyle, string className, string title, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [ComImport, Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICompositorDesktopInterop { void CreateDesktopWindowTarget(IntPtr hwnd, bool topmost, out IntPtr target); }

    static Compositor? _compositor; // one for the whole app, on the UI thread

    readonly DesktopWindowTarget? _target;
    readonly SpriteVisual? _glass, _cast;
    readonly ShapeVisual? _caster;
    readonly CompositionVisualSurface? _casterPicture;
    readonly CompositionRoundedRectangleGeometry? _shape, _casterShape;
    readonly DropShadow? _shadow;
    readonly ContainerVisual? _root;

    public IntPtr Handle { get; }
    public bool Works { get; }

    public Backdrop(string title)
    {
        const int NoRedirectionBitmap = 0x00200000, Layered = 0x80000, UseHostBackdropBrush = 17;
        Handle = CreateWindowEx((int)(WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_TRANSPARENT) | NoRedirectionBitmap | Layered,
            "Static", title, WS_POPUP, 0, -200, 100, 100, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        try
        {
            int on = 1;
            if (!TransparencyEffectsOn() || DwmSetWindowAttribute(Handle, UseHostBackdropBrush, ref on, sizeof(int)) != 0) return;
            if (_compositor is null)
            {
                // Composition needs a dispatcher queue on its thread; this one lives as long as the app.
                var options = new DispatcherQueueOptions { Size = Marshal.SizeOf<DispatcherQueueOptions>(), ThreadType = 2, ApartmentType = 2 };
                CreateDispatcherQueueController(options, out _);
                _compositor = new Compositor();
            }
            _compositor.As<ICompositorDesktopInterop>().CreateDesktopWindowTarget(Handle, false, out IntPtr raw);
            _target = DesktopWindowTarget.FromAbi(raw);
            Marshal.Release(raw);
            _glass = _compositor.CreateSpriteVisual();
            _glass.Brush = _compositor.CreateHostBackdropBrush();
            _shape = _compositor.CreateRoundedRectangleGeometry();
            _glass.Clip = _compositor.CreateGeometricClip(_shape);
            // The shadow is that of a picture of the same shape, and the glass covers its middle. (A
            // LayerVisual would need no picture, but Windows ignores the opacity of its shadow.)
            _casterShape = _compositor.CreateRoundedRectangleGeometry();
            CompositionSpriteShape shape = _compositor.CreateSpriteShape(_casterShape);
            shape.FillBrush = _compositor.CreateColorBrush(Windows.UI.Color.FromArgb(255, 0, 0, 0));
            _caster = _compositor.CreateShapeVisual();
            _caster.Shapes.Add(shape);
            _casterPicture = _compositor.CreateVisualSurface();
            _casterPicture.SourceVisual = _caster;
            _shadow = _compositor.CreateDropShadow();
            _shadow.Opacity = 0; // until somebody asks for it
            _shadow.Mask = _compositor.CreateSurfaceBrush(_casterPicture);
            _cast = _compositor.CreateSpriteVisual();
            _cast.Shadow = _shadow;
            _root = _compositor.CreateContainerVisual();
            _root.RelativeSizeAdjustment = Vector2.One;
            _root.Children.InsertAtTop(_cast);
            _root.Children.InsertAtTop(_glass);
            _target.Root = _root;
            Works = true;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or DllNotFoundException or EntryPointNotFoundException or TypeLoadException)
        {
            Log.Write(e);
        }
    }

    public static bool TransparencyEffectsOn() =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 1) is not 0;

    /// <summary>Screen position of the window, in pixels.</summary>
    public void Place(int x, int y, int width, int height) =>
        SetWindowPos(Handle, IntPtr.Zero, x, y, width, height, SWP_NOACTIVATE | SWP_NOZORDER);

    /// <summary>The glass itself, in pixels inside the window.</summary>
    public void Shape(double x, double y, double width, double height, double radius)
    {
        if (_glass is null || _shape is null || _cast is null) return;
        _glass.Offset = new Vector3((float)x, (float)y, 0);
        _glass.Size = _shape.Size = new Vector2((float)width, (float)height);
        _shape.CornerRadius = new Vector2((float)radius);
        // One pixel smaller all round, so nothing of it shows at the soft edge of the glass.
        _cast.Offset = new Vector3((float)x + 1, (float)y + 1, 0);
        _cast.Size = _caster!.Size = _casterPicture!.SourceSize = _casterShape!.Size = new Vector2((float)width - 2, (float)height - 2);
        _casterShape.CornerRadius = new Vector2(Math.Max(0, (float)radius - 1)); // the menu bar has square corners
    }

    /// <summary>The shadow every sheet of glass casts; the window needs room for it round the glass.</summary>
    /// <param name="scale">Pixels per device-independent unit.</param>
    public void CastShadow(double scale)
    {
        if (_shadow is null) return;
        var (blur, down, opacity, colour) = Shadow(scale);
        _shadow.BlurRadius = blur;
        _shadow.Offset = new Vector3(0, down, 0);
        _shadow.Opacity = opacity;
        _shadow.Color = Windows.UI.Color.FromArgb(255, (byte)(colour >> 16), (byte)(colour >> 8), (byte)colour);
    }

    static (float Blur, float Down, float Opacity, int Colour) Shadow(double scale)
    {
        const double reach = 1.5; // Windows counts three standard deviations, a design program two (measured 22 Dec 2026)
        return ((float)((Theme.Dark ? 50 : 46) * reach * scale), (float)(20 * scale), Theme.Dark ? 0.34f : 0.26f, Theme.Dark ? 0 : 0x242028);
    }

    /// <summary>The numbers of this glass for the picture of the next sign-in: whether there is any, its place, its shadow.</summary>
    public void Rest(StartSheet to, System.Windows.Rect glass, double radius, double scale)
    {
        to.Add(Works ? 1 : 0);
        foreach (double number in new[] { glass.X, glass.Y, glass.Width, glass.Height, radius }) to.AddReal(number * scale);
        var (blur, down, opacity, colour) = Shadow(scale);
        to.AddReal(blur);
        to.AddReal(down);
        to.AddReal(opacity);
        to.Add(colour);
    }

    public double Opacity { set { if (_root is not null) _root.Opacity = (float)value; } }

    public void Show(bool visible) => ShowWindow(Handle, visible && Works ? SW_SHOWNOACTIVATE : SW_HIDE);

    public void Dispose()
    {
        _target?.Dispose();
        DestroyWindow(Handle);
    }
}
