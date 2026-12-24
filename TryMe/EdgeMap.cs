namespace TryMe;

/// <summary>
/// Where the light on the edge of the screen falls and how strongly. One cell stands for 4 x 4
/// units of the screen; only cells near the edge are listed. A border of one cell repeats the
/// outermost ones, so enlarging the picture never fades it out at the screen edge itself.
/// </summary>
public sealed class EdgeMap
{
    /// <summary>How many cells the light reaches inwards.</summary>
    public const int Band = 20;
    /// <summary>Steps of one turn round the screen.</summary>
    public const int Turn = 1024;

    public int Columns { get; }
    public int Rows { get; }
    /// <summary>Per listed cell: its place in a picture of <see cref="Columns"/> x <see cref="Rows"/>, its direction, and how much light it takes.</summary>
    public int[] At { get; }
    public ushort[] Direction { get; }
    public float[] Strength { get; }

    /// <param name="width">Screen size in device-independent units.</param>
    public EdgeMap(double width, double height)
    {
        int w = (int)(width / 4), h = (int)(height / 4);
        (Columns, Rows) = (w + 2, h + 2);
        double hx = w / 2.0, hy = h / 2.0;
        const double corner = 4;
        var (at, direction, strength) = (new List<int>(), new List<ushort>(), new List<float>());
        for (int row = 0; row < Rows; row++)
            for (int column = 0; column < Columns; column++)
            {
                int x = Math.Clamp(column - 1, 0, w - 1), y = Math.Clamp(row - 1, 0, h - 1);
                double qx = Math.Abs(x + 0.5 - hx) - (hx - corner), qy = Math.Abs(y + 0.5 - hy) - (hy - corner);
                double d = Math.Max(0, corner - Math.Sqrt(Math.Pow(Math.Max(qx, 0), 2) + Math.Pow(Math.Max(qy, 0), 2)) - Math.Min(Math.Max(qx, qy), 0));
                if (d >= Band) continue;
                // The glow steps back where text sits: the Menu Bar, and the clock at the bottom right.
                double bar = Math.Max(y < hy ? Unit((qy - qx) / 8 + 0.5) : 0, Unit((13 - y) / 5.0));
                double clock = Unit((x - w + 92) / 14.0 + 0.5) * Unit((y - h + 50) / 12.0 + 0.5);
                double light = 0.95 * Math.Exp(-d / 0.42) + 0.34 * (1 - 0.84 * Math.Max(bar, clock)) * Math.Exp(-d / 4.6) - 0.005;
                if (light <= 0) continue;
                double turn = Math.Atan2((x + 0.5 - hx) / hx, -(y + 0.5 - hy) / hy) / (2 * Math.PI);
                at.Add(row * Columns + column);
                direction.Add((ushort)((int)((turn + 1) % 1 * Turn) % Turn));
                strength.Add((float)light);
            }
        (At, Direction, Strength) = (at.ToArray(), direction.ToArray(), strength.ToArray());
    }

    static double Unit(double v) => Math.Clamp(v, 0, 1);

    /// <summary>
    /// Brightness for every direction: a calm line with two brighter lobes opposite each other.
    /// Music makes all of it brighter, the beat most of all the lobes.
    /// </summary>
    /// <param name="phase">Where the lobes are, 0..1 round the screen.</param>
    /// <param name="music">0 = silence, 1 = music.</param>
    public static void Light(float[] ring, double phase, double music, double energy, double beat)
    {
        for (int i = 0; i < ring.Length; i++)
        {
            double k = Math.Abs(i / (double)ring.Length - phase);
            k = Math.Min(k, 1 - k);
            double other = Math.Abs(0.5 - k), lobes = Math.Exp(-Math.Pow(k / 0.085, 2)) + Math.Exp(-Math.Pow(other / 0.085, 2));
            double calm = 0.22 + lobes * 0.34, loud = 0.34 + 0.5 * energy + 0.6 * beat + lobes * (0.85 + 1.1 * beat);
            ring[i] = (float)(calm + (loud - calm) * music);
        }
    }
}
