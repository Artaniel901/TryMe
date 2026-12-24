using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TryMe;

/// <summary>
/// A soft shadow as a finished picture: the exact blur of a rectangle, and nothing where the thing
/// that casts it lies, so see-through glass stays clean. Drawn once and reused.
/// </summary>
internal static class SoftShadow
{
    /// <summary>The room it needs on every side, in units that fall on whole pixels.</summary>
    public static double Room(double blur, double scale) => Math.Ceiling(blur * 1.1 * scale) / scale;

    /// <summary>The picture is <see cref="Room"/> larger on every side, and as much longer below as the shadow falls.</summary>
    /// <param name="blur">As CSS counts it: twice the standard deviation.</param>
    public static BitmapSource Picture(double width, double height, double radius, double blur, double down, double opacity, double scale)
    {
        double room = Room(blur, scale) * scale, sigma = blur / 2 * scale, w = width * scale, h = height * scale, r = radius * scale;
        int columns = (int)Math.Ceiling(w + 2 * room), rows = (int)Math.Ceiling(h + 2 * room + down * scale);
        double[] across = Profile(columns, room, room + w, sigma), along = Profile(rows, room + down * scale, room + down * scale + h, sigma);
        var pixels = new byte[columns * rows * 4];
        for (int y = 0; y < rows; y++)
            for (int x = 0; x < columns; x++)
            {
                double dx = Math.Abs(x + 0.5 - room - w / 2) - w / 2 + r, dy = Math.Abs(y + 0.5 - room - h / 2) - h / 2 + r;
                double outside = Math.Sqrt(Math.Max(dx, 0) * Math.Max(dx, 0) + Math.Max(dy, 0) * Math.Max(dy, 0)) + Math.Min(Math.Max(dx, dy), 0) - r;
                pixels[(y * columns + x) * 4 + 3] = (byte)(255 * opacity * across[x] * along[y] * Math.Clamp(outside + 0.5, 0, 1) + 0.5);
            }
        BitmapSource picture = BitmapSource.Create(columns, rows, 96 * scale, 96 * scale, PixelFormats.Pbgra32, null, pixels, columns * 4);
        picture.Freeze();
        return picture;
    }

    /// <summary>A bar from one place to another, blurred.</summary>
    static double[] Profile(int count, double from, double to, double sigma)
    {
        var part = new double[count];
        for (int i = 0; i < count; i++) part[i] = Below((i + 0.5 - from) / sigma) - Below((i + 0.5 - to) / sigma);
        return part;
    }

    /// <summary>The share of a bell curve below z (Zelen and Severo, good to 1e-7).</summary>
    static double Below(double z)
    {
        double t = 1 / (1 + 0.2316419 * Math.Abs(z));
        double tail = 0.3989422804 * Math.Exp(-z * z / 2) * t * (0.319381530 + t * (-0.356563782 + t * (1.781477937 + t * (-1.821255978 + t * 1.330274429))));
        return z > 0 ? 1 - tail : tail;
    }
}
