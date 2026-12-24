namespace TryMe;

/// <summary>
/// Dock magnification. Every point of the resting Dock is moved by a displacement that
/// depends only on its distance from the cursor. The local stretch of that mapping is the
/// icon scale, so icons grow and shift together: neighbours can never overlap and the point
/// under the cursor never moves.
/// </summary>
public static class DockMath
{
    /// <summary>Icon scale at distance d from the cursor. gain = peak scale - 1, R = reach.</summary>
    public static double Scale(double d, double gain, double reach)
    {
        double a = Math.Abs(d);
        return a >= reach ? 1 : 1 + gain * (1 + Math.Cos(Math.PI * a / reach)) / 2;
    }

    /// <summary>How far a point at distance d is pushed away from the cursor (the integral of Scale - 1).</summary>
    public static double Displace(double d, double gain, double reach)
    {
        double a = Math.Min(Math.Abs(d), reach);
        return Math.Sign(d) * gain / 2 * (a + reach / Math.PI * Math.Sin(Math.PI * a / reach));
    }

    /// <summary>Position of resting point u while the cursor is at <paramref name="cursor"/>.</summary>
    public static double Map(double u, double cursor, double gain, double reach) =>
        gain <= 0 ? u : u + Displace(u - cursor, gain, reach);

    /// <summary>Index of the cell holding u, or -1. edges has one more entry than there are cells.</summary>
    public static int CellAt(double[] edges, double u)
    {
        for (int i = 0; i + 1 < edges.Length; i++)
            if (u >= edges[i] && u < edges[i + 1]) return i;
        return -1;
    }

    /// <summary>
    /// Height of a launching app's icon, 0 (on the Dock) to 1 (top of the hop), a seconds after
    /// the click: repeated parabolic hops, each taking one period, as on the Mac.
    /// </summary>
    public static double BounceLift(double seconds, double period)
    {
        double p = seconds % period / period;
        return 4 * p * (1 - p);
    }

    /// <summary>When a bounce asked to stop at this moment really stops: on the next landing.</summary>
    public static double BounceEnd(double seconds, double period) => Math.Ceiling(seconds / period - 1e-9) * period;

    /// <summary>One step of exponential easing towards target; snaps when close.</summary>
    public static double Ease(double value, double target, double dt, double tau)
    {
        double next = value + (target - value) * (1 - Math.Exp(-dt / tau));
        return Math.Abs(target - next) < 0.002 ? target : next;
    }
}
