using System.Globalization;

namespace TryMe;

/// <summary>A rectangle in device-independent units.</summary>
public readonly record struct Area(double X, double Y, double W, double H)
{
    public double Right => X + W;
    public double Bottom => Y + H;
}

/// <summary>How well a name matches what was typed in Spotlight or Launchpad. 0 = no match.</summary>
public static class SearchMatch
{
    public static int Score(string query, string name)
    {
        query = query.Trim();
        if (query.Length == 0 || name.Length == 0) return 0;
        var c = CultureInfo.InvariantCulture.CompareInfo;
        const CompareOptions o = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        if (c.Compare(query, name, o) == 0) return 1000;
        if (c.IsPrefix(name, query, o)) return 800 - Math.Min(name.Length, 200);
        // The start of a later word: "code" finds "Visual Studio Code".
        for (int i = 1; i < name.Length; i++)
            if (!char.IsLetterOrDigit(name[i - 1]) && c.IsPrefix(name.AsSpan(i).ToString(), query, o)) return 600 - Math.Min(name.Length, 200);
        if (c.IndexOf(name, query, o) >= 0) return 400 - Math.Min(name.Length, 200);
        // Letters in order, e.g. "vsc" for "Visual Studio Code"; only for short queries without spaces.
        if (query.Length >= 2 && !query.Contains(' '))
        {
            int j = 0;
            foreach (char ch in name)
                if (j < query.Length && char.ToLowerInvariant(ch) == char.ToLowerInvariant(query[j])) j++;
            if (j == query.Length) return 100;
        }
        return 0;
    }
}

/// <summary>Spotlight's calculator: + - × / % ^ and brackets; a comma works as the decimal mark.</summary>
public static class Calc
{
    public static bool TryEvaluate(string text, out double value)
    {
        value = 0;
        string s = text.Replace(" ", "").Replace(',', '.').Replace('×', '*').Replace('x', '*').Replace('÷', '/').Replace(':', '/');
        if (s.Length == 0 || !s.Any(char.IsDigit) || !s.Any(ch => "+-*/%^(".Contains(ch))) return false; // a plain number is not a sum
        int pos = 0;
        try
        {
            value = Sum(s, ref pos);
            return pos == s.Length && double.IsFinite(value);
        }
        catch (FormatException) { return false; }
    }

    static double Sum(string s, ref int p)
    {
        double v = Product(s, ref p);
        while (p < s.Length && (s[p] == '+' || s[p] == '-'))
        {
            char op = s[p++];
            double r = Product(s, ref p);
            v = op == '+' ? v + r : v - r;
        }
        return v;
    }

    static double Product(string s, ref int p)
    {
        double v = Power(s, ref p);
        while (p < s.Length && (s[p] == '*' || s[p] == '/' || s[p] == '%'))
        {
            char op = s[p++];
            if (op == '%' && (p >= s.Length || "+-*/)".Contains(s[p]))) { v /= 100; continue; } // "50%" alone is a percentage
            double r = Power(s, ref p);
            v = op == '*' ? v * r : op == '/' ? v / r : v % r;
        }
        return v;
    }

    static double Power(string s, ref int p)
    {
        double v = Unary(s, ref p);
        if (p < s.Length && s[p] == '^')
        {
            p++;
            v = Math.Pow(v, Power(s, ref p)); // right-associative
        }
        return v;
    }

    static double Unary(string s, ref int p)
    {
        if (p < s.Length && s[p] == '-') { p++; return -Unary(s, ref p); }
        if (p < s.Length && s[p] == '+') { p++; return Unary(s, ref p); }
        if (p < s.Length && s[p] == '(')
        {
            p++;
            double v = Sum(s, ref p);
            if (p >= s.Length || s[p] != ')') throw new FormatException();
            p++;
            return v;
        }
        int start = p;
        while (p < s.Length && (char.IsDigit(s[p]) || s[p] == '.')) p++;
        if (start == p) throw new FormatException();
        return double.Parse(s.AsSpan(start, p - start), NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    /// <summary>A result as people write it: up to 10 decimals, no trailing zeros, the separators of their language.</summary>
    public static string Format(double v, CultureInfo culture) => Math.Round(v, 10).ToString("#,0.##########", culture);
}

/// <summary>
/// Spotlight unit conversion, offline: "10 km ke mil", "30 c to f", "2 GB dalam MB". Length,
/// mass, volume, speed, data size and temperature; answers in the number format of the language in use.
/// </summary>
public static class UnitConvert
{
    enum Kind { Length, Mass, Volume, Speed, Data, Temperature }
    /// <param name="Shown">How it is written; where Indonesian differs, that follows after a bar.</param>
    sealed record Unit(Kind Kind, double Factor, string Shown);

    static readonly Dictionary<string, Unit> Units = Build();

    static Dictionary<string, Unit> Build()
    {
        var map = new Dictionary<string, Unit>(StringComparer.OrdinalIgnoreCase);
        void Add(Kind kind, double factor, string shown, params string[] names)
        {
            var unit = new Unit(kind, factor, shown);
            foreach (string n in names) map[n] = unit;
        }
        // "in" is a connecting word here, so inches are inci/inch.
        Add(Kind.Length, 1000, "km", "km", "kilometer", "kilometre");
        Add(Kind.Length, 1, "m", "m", "meter", "metre");
        Add(Kind.Length, 0.01, "cm", "cm", "centimeter", "sentimeter");
        Add(Kind.Length, 0.001, "mm", "mm", "milimeter", "millimeter");
        Add(Kind.Length, 1609.344, "mi|mil", "mi", "mil", "mile", "miles");
        Add(Kind.Length, 0.3048, "ft|kaki", "ft", "kaki", "feet", "foot");
        Add(Kind.Length, 0.0254, "in|inci", "inci", "inch", "inches");
        Add(Kind.Length, 0.9144, "yd|yard", "yd", "yard", "yards");
        Add(Kind.Mass, 1000, "kg", "kg", "kilogram");
        Add(Kind.Mass, 1, "g", "g", "gram");
        Add(Kind.Mass, 0.001, "mg", "mg", "miligram", "milligram");
        Add(Kind.Mass, 453.59237, "lb", "lb", "lbs", "pon", "pound", "pounds");
        Add(Kind.Mass, 28.349523125, "oz", "oz", "ounce", "ounces");
        Add(Kind.Volume, 1, "l", "l", "liter", "litre");
        Add(Kind.Volume, 0.001, "ml", "ml", "mililiter", "milliliter");
        Add(Kind.Volume, 3.785411784, "gal", "gal", "galon", "gallon", "gallons");
        Add(Kind.Speed, 1 / 3.6, "km/h", "km/h", "kmh", "kph", "km/jam");
        Add(Kind.Speed, 0.44704, "mph", "mph");
        Add(Kind.Speed, 1, "m/s", "m/s");
        Add(Kind.Speed, 0.514444, "knot", "kn", "knot", "knots");
        Add(Kind.Data, 1, "B", "b", "byte", "bytes");
        Add(Kind.Data, 1024, "KB", "kb");
        Add(Kind.Data, 1024d * 1024, "MB", "mb");
        Add(Kind.Data, 1024d * 1024 * 1024, "GB", "gb");
        Add(Kind.Data, 1024d * 1024 * 1024 * 1024, "TB", "tb");
        Add(Kind.Temperature, 0, "°C", "c", "°c", "celsius");
        Add(Kind.Temperature, 1, "°F", "f", "°f", "fahrenheit");
        Add(Kind.Temperature, 2, "K", "k", "kelvin");
        return map;
    }

    static readonly System.Text.RegularExpressions.Regex Pattern = new(
        @"^\s*(?<n>-?\d+(?:[.,]\d+)?)\s*(?<from>\S+?)\s+(?:ke|to|in|dalam|=)\s+(?<to>\S+)\s*$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    public static bool TryConvert(string query, CultureInfo culture, out string result)
    {
        result = "";
        var m = Pattern.Match(query ?? "");
        if (!m.Success) return false;
        if (!double.TryParse(m.Groups["n"].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double n)) return false;
        if (!Units.TryGetValue(m.Groups["from"].Value, out Unit? from) || !Units.TryGetValue(m.Groups["to"].Value, out Unit? to) || from.Kind != to.Kind) return false;
        double v = from.Kind == Kind.Temperature ? Temperature(n, (int)from.Factor, (int)to.Factor) : n * from.Factor / to.Factor;
        result = Math.Round(v, 2).ToString("#,0.##", culture) + " " + to.Shown.Split('|')[culture.TwoLetterISOLanguageName == "id" ? ^1 : 0];
        return true;
    }

    /// <summary>0 = Celsius, 1 = Fahrenheit, 2 = Kelvin.</summary>
    static double Temperature(double v, int from, int to)
    {
        double c = from switch { 1 => (v - 32) * 5 / 9, 2 => v - 273.15, _ => v };
        return to switch { 1 => c * 9 / 5 + 32, 2 => c + 273.15, _ => c };
    }
}

/// <summary>One day in the month view of the calendar panel.</summary>
public readonly record struct MonthCell(DateOnly Date, bool InMonth);

/// <summary>The calendar panel's month: six full weeks starting on the culture's first weekday.</summary>
public static class MonthGrid
{
    public static List<MonthCell> Build(int year, int month, DayOfWeek firstDay)
    {
        var first = new DateOnly(year, month, 1);
        int offset = ((int)first.DayOfWeek - (int)firstDay + 7) % 7;
        DateOnly start = first.AddDays(-offset);
        return Enumerable.Range(0, 42).Select(i => start.AddDays(i)).Select(d => new MonthCell(d, d.Month == month && d.Year == year)).ToList();
    }

    public static (int Year, int Month) Shift(int year, int month, int delta)
    {
        int index = year * 12 + (month - 1) + delta;
        return (index / 12, index % 12 + 1);
    }
}

/// <summary>Mission Control: windows laid out in rows, each scaled down evenly and never enlarged.</summary>
public static class ExposeLayout
{
    public static List<Area> Arrange(IReadOnlyList<(double W, double H)> windows, Area space, double gap = 24)
    {
        var result = new List<Area>();
        int n = windows.Count;
        if (n == 0 || space.W <= 0 || space.H <= 0) return result;
        // Try every row count; keep the one that lets the windows be largest.
        double bestScale = -1;
        int bestRows = 1;
        for (int rows = 1; rows <= n; rows++)
        {
            int perRow = (int)Math.Ceiling(n / (double)rows);
            double cellW = (space.W - gap * (perRow - 1)) / perRow, cellH = (space.H - gap * (rows - 1)) / rows;
            if (cellW <= 0 || cellH <= 0) break;
            double scale = double.MaxValue;
            foreach (var (w, h) in windows) scale = Math.Min(scale, Math.Min(cellW / Math.Max(w, 1), cellH / Math.Max(h, 1)));
            if (scale > bestScale) { bestScale = scale; bestRows = rows; }
        }
        double s = Math.Min(bestScale, 1);
        int per = (int)Math.Ceiling(n / (double)bestRows);
        double rowH = (space.H - gap * (bestRows - 1)) / bestRows;
        double top = space.Y + Math.Max(0, (space.H - (Enumerable.Range(0, bestRows).Sum(r => RowHeight(r)) + gap * (bestRows - 1))) / 2);
        for (int r = 0, i = 0; r < bestRows; r++)
        {
            int count = Math.Min(per, n - i);
            double rowW = Enumerable.Range(i, count).Sum(k => windows[k].W * s) + gap * (count - 1);
            double x = space.X + (space.W - rowW) / 2, h = RowHeight(r);
            for (int k = 0; k < count; k++, i++)
            {
                double w = windows[i].W * s, wh = windows[i].H * s;
                result.Add(new Area(x, top + (h - wh) / 2, w, wh));
                x += w + gap;
            }
            top += h + gap;
        }
        return result;

        double RowHeight(int r)
        {
            int first = r * per, count = Math.Min(per, n - first);
            double h = 0;
            for (int k = first; k < first + count; k++) h = Math.Max(h, windows[k].H * s);
            return Math.Min(h, rowH);
        }
    }
}

/// <summary>Launchpad pages: a fixed grid per page.</summary>
public static class LaunchPages
{
    public static int PerPage(int columns, int rows) => Math.Max(1, columns * rows);
    public static int Count(int items, int perPage) => Math.Max(1, (items + perPage - 1) / perPage);
    public static int Clamp(int page, int items, int perPage) => Math.Clamp(page, 0, Count(items, perPage) - 1);
}

public enum Corner { None, TopLeft, TopRight, BottomLeft, BottomRight }

/// <summary>
/// Hot corners: the cursor has to rest in a screen corner for a moment, and leave it again
/// before the same corner can fire once more.
/// </summary>
public sealed class CornerTracker
{
    public const double Dwell = 0.25, Reach = 2;
    Corner _at = Corner.None;
    double _held;
    bool _fired;

    /// <summary>Forget any partial dwell (e.g. while the Secure Desktop hides the real cursor).</summary>
    public void Reset() => (_at, _held, _fired) = (Corner.None, 0, false);

    /// <summary>One sample of the cursor. Returns the corner that fires now, or None.</summary>
    public Corner Sample(double x, double y, Area screen, double dt)
    {
        bool left = x <= screen.X + Reach, right = x >= screen.Right - 1 - Reach;
        bool top = y <= screen.Y + Reach, bottom = y >= screen.Bottom - 1 - Reach;
        Corner now = top && left ? Corner.TopLeft : top && right ? Corner.TopRight
            : bottom && left ? Corner.BottomLeft : bottom && right ? Corner.BottomRight : Corner.None;
        if (now != _at)
        {
            (_at, _held, _fired) = (now, 0, false);
            return Corner.None;
        }
        if (now == Corner.None || _fired) return Corner.None;
        _held += dt;
        if (_held < Dwell) return Corner.None;
        _fired = true;
        return now;
    }
}

/// <summary>Most-recently-used order of apps for the app switcher.</summary>
public sealed class MruList<T> where T : notnull
{
    readonly List<T> _items = new();
    public IReadOnlyList<T> Items => _items;

    public void Touch(T item)
    {
        _items.Remove(item);
        _items.Insert(0, item);
    }

    /// <summary>Running items in recent order; ones never seen come last in the given order.</summary>
    public List<T> Order(IEnumerable<T> running)
    {
        var set = running.ToList();
        var result = _items.Where(set.Contains).ToList();
        result.AddRange(set.Where(x => !result.Contains(x)));
        _items.RemoveAll(x => !set.Contains(x));
        return result;
    }
}

/// <summary>Which Start-menu entries are real apps (not uninstallers, help files or web links).</summary>
public static class AppFilter
{
    static readonly string[] NotApps = { "uninstall", "deinstall", "readme", "read me", "help", "documentation", "release notes", "license", "website", "eula", "hapus instalasi", "copot" };

    public static bool IsApp(string name, string target)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        string n = name.ToLowerInvariant(), t = target.ToLowerInvariant();
        if (NotApps.Any(n.Contains)) return false;
        if (t.StartsWith("http:") || t.StartsWith("https:") || t.EndsWith(".url") || t.EndsWith(".txt") || t.EndsWith(".pdf")
            || t.EndsWith(".chm") || t.EndsWith(".htm") || t.EndsWith(".html")) return false;
        return true;
    }
}
