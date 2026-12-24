using System.Globalization;

namespace TryMe;

public enum RamDisplay { Percent, Gb, Hidden }

/// <summary>One memory reading. Used = total usable physical memory - available physical memory.</summary>
public readonly record struct RamReading(ulong Total, ulong Available)
{
    public ulong Used => Total > Available ? Total - Available : 0;
    public int Percent => Total == 0 ? 0 : (int)Math.Round(Used * 100.0 / Total, MidpointRounding.AwayFromZero);
}

public static class RamFormat
{
    const double GiB = 1024.0 * 1024 * 1024, MiB = 1024.0 * 1024;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string Percent(RamReading r) => "RAM " + r.Percent.ToString(Inv) + "%";

    public static string UsedOfTotal(RamReading r) =>
        (r.Used / GiB).ToString("0.0", Inv) + " / " + (r.Total / GiB).ToString("0.0", Inv) + " GB";

    public static string Gb(ulong bytes) => (bytes / GiB).ToString("0.0", Inv) + " GB";

    public static string Mb(ulong bytes) => (bytes / MiB).ToString("0.0", Inv) + " MB";

    public static string Indicator(RamReading r, RamDisplay mode) =>
        mode == RamDisplay.Gb ? UsedOfTotal(r) : Percent(r);

    /// <summary>Widest text the indicator can show for this machine, used to fix its width.</summary>
    public static string WidestIndicator(ulong total, RamDisplay mode)
    {
        if (mode != RamDisplay.Gb) return "RAM 100%";
        string t = (total / GiB).ToString("0.0", Inv);
        return new string('8', t.Length - 2) + ".8 / " + t + " GB";
    }
}
