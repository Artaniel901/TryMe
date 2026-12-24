using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static TryMe.Native;

namespace TryMe;

/// <summary>High-resolution app icons from the Windows shell, in their original proportions.</summary>
internal static class Icons
{
    public static ImageSource? Get(string target, int pixels)
    {
        try { return Load(target, pixels, IconOnly); }
        catch (Exception e) when (e is COMException or ArgumentException or InvalidCastException)
        {
            Log.Write(e);
            return null;
        }
    }

    /// <summary>
    /// Icons kept as small PNG files in %LOCALAPPDATA%\TryMe\icons. Asking the shell for the 35
    /// icons of Launchpad costs about 12 MB of native memory each time it opens; reading a PNG does
    /// not. A file older than two weeks is fetched from the shell again, in case the app changed.
    /// </summary>
    public static ImageSource? GetStored(string target, int pixels) => Stored(target, pixels, TimeSpan.FromDays(14)) ?? Fetch(target, pixels);

    /// <summary>The icon of last time, however old: the Dock is there sooner, and asks again later.</summary>
    public static ImageSource? GetLast(string target, int pixels) => Stored(target, pixels, TimeSpan.MaxValue) ?? Fetch(target, pixels);

    static ImageSource? Stored(string target, int pixels, TimeSpan atMost)
    {
        string file = FileFor(target, pixels);
        try
        {
            DateTime kept = File.GetLastWriteTimeUtc(file); // long ago for a file that is not there
            if (DateTime.UtcNow - kept < atMost && (kept > Built || atMost == TimeSpan.MaxValue) && File.Exists(file))
            {
                var image = new BitmapImage();
                using (var stream = File.OpenRead(file))
                {
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.StreamSource = stream;
                    image.EndInit();
                }
                image.Freeze();
                return image;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException) { }
        return null;
    }

    /// <summary>Ask the shell and keep the answer as a file. Works off the UI thread.</summary>
    public static ImageSource? Fetch(string target, int pixels)
    {
        ImageSource? fresh = Get(target, pixels);
        if (fresh is BitmapSource bitmap)
        {
            try
            {
                string file = FileFor(target, pixels);
                Directory.CreateDirectory(StoreDir);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                string temp = file + ".tmp";
                using (var stream = File.Create(temp)) encoder.Save(stream);
                File.Move(temp, file, overwrite: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException) { }
        }
        return fresh;
    }

    /// <summary>An older TryMe may have cut its icons differently: they are fetched again.</summary>
    static readonly DateTime Built = File.GetLastWriteTimeUtc(typeof(Icons).Assembly.Location);

    static readonly string StoreDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TryMe", "icons");

    static string FileFor(string target, int pixels) =>
        Path.Combine(StoreDir, Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes((target + "|" + pixels).ToUpperInvariant()))) + ".png");

    const int IconOnly = 4, ThumbnailOnly = 8;

    /// <summary>What a file looks like inside, as Explorer shows it; null when Windows has no such picture. Works off the UI thread.</summary>
    public static ImageSource? Thumbnail(string path, int pixels)
    {
        try { return Load(path, pixels, ThumbnailOnly); }
        catch (Exception e) when (e is COMException or ArgumentException or InvalidCastException) { return null; }
    }

    static ImageSource? Load(string target, int pixels, int flags)
    {
        Guid iid = typeof(IShellItemImageFactory).GUID;
        if (SHCreateItemFromParsingName(target, IntPtr.Zero, ref iid, out object obj) != 0) return null;
        IntPtr bitmap = IntPtr.Zero;
        try
        {
            if (((IShellItemImageFactory)obj).GetImage(new SIZE { cx = pixels, cy = pixels }, flags, out bitmap) != 0) return null;
            return ToImage(bitmap);
        }
        finally
        {
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            Marshal.ReleaseComObject(obj);
        }
    }

    static ImageSource? ToImage(IntPtr bitmap)
    {
        if (GetObject(bitmap, Marshal.SizeOf<BITMAP>(), out BITMAP info) == 0 || info.bmWidth <= 0 || info.bmHeight <= 0) return null;
        int w = info.bmWidth, h = info.bmHeight, stride = w * 4;
        var header = new BITMAPINFOHEADER
        {
            biSize = Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32,
        };
        byte[] bits = new byte[stride * h];
        IntPtr dc = GetDC(IntPtr.Zero);
        try { if (GetDIBits(dc, bitmap, 0, (uint)h, bits, ref header, 0) == 0) return null; }
        finally { ReleaseDC(IntPtr.Zero, dc); }

        IconPixels.DropFrame(bits, w, h);

        // Find the drawn area. An icon without alpha comes back fully transparent: make it opaque.
        int left = w, top = h, right = -1, bottom = -1;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (bits[y * stride + x * 4 + 3] != 0)
                {
                    if (x < left) left = x;
                    if (x > right) right = x;
                    if (y < top) top = y;
                    if (y > bottom) bottom = y;
                }
        if (right < 0)
        {
            for (int i = 3; i < bits.Length; i += 4) bits[i] = 255;
            left = top = 0; right = w - 1; bottom = h - 1;
        }
        else if (IconPixels.EnsurePremultiplied(bits)) Log.Diag($"icon {w}x{h}: plain alpha converted"); // soft edges must blend, not glow

        // A small icon placed on a large empty canvas would look tiny in the Dock: keep only the icon.
        int bw = right - left + 1, bh = bottom - top + 1, side = Math.Max(bw, bh);
        if (side <= w * 0.6 && side <= h)
        {
            int cx = Math.Clamp(left + bw / 2 - side / 2, 0, w - side), cy = Math.Clamp(top + bh / 2 - side / 2, 0, h - side);
            byte[] cropped = new byte[side * side * 4];
            for (int y = 0; y < side; y++) Buffer.BlockCopy(bits, (cy + y) * stride + cx * 4, cropped, y * side * 4, side * 4);
            (bits, w, h, stride) = (cropped, side, side, side * 4);
        }
        BitmapSource source = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, bits, stride);
        source.Freeze();
        return source;
    }
}
