using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;

namespace TryMe;

/// <summary>An amount typed in Spotlight, its currency and, when one was given, the wanted currency.</summary>
public readonly record struct MoneyQuery(double Amount, string From, string? To);

/// <summary>
/// Spotlight's currency conversion: "34 usd to idr", "Rp 500rb ke won", "$34". English and
/// Indonesian are both understood, whatever language the program shows. Only reads and writes
/// text; the rates come from <see cref="RateTable"/>.
/// </summary>
public static class Money
{
    /// <summary>The currencies that answer when no target was typed.</summary>
    static readonly string[] Everyday = { "IDR", "KRW", "USD" };

    static readonly HashSet<string> NoCents = new() { "IDR", "KRW", "JPY", "HUF", "ISK" };

    static readonly Dictionary<string, string> Names = Build();

    static Dictionary<string, string> Build()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // Everything the European Central Bank lists, by its code.
        foreach (string code in "EUR USD JPY BGN CZK DKK GBP HUF PLN RON SEK CHF ISK NOK TRY AUD BRL CAD CNY HKD IDR ILS INR KRW MXN MYR NZD PHP SGD THB ZAR".Split(' ')) map[code] = code;
        void Add(string code, params string[] names)
        {
            foreach (string n in names) map[n] = code;
        }
        Add("USD", "$", "us$", "dolar", "dollar", "dollars", "us dollar", "us dollars", "dolar as", "dolar us", "dolar amerika");
        Add("IDR", "rp", "rupiah");
        Add("KRW", "₩", "won");
        Add("EUR", "€", "euro", "euros");
        Add("JPY", "¥", "yen");
        Add("GBP", "£", "pound", "pounds", "poundsterling", "pound sterling", "pounds sterling");
        Add("SGD", "s$", "dolar singapura", "singapore dollar", "singapore dollars");
        Add("AUD", "a$", "dolar australia", "australian dollar", "australian dollars");
        Add("HKD", "hk$", "dolar hongkong", "hong kong dollar", "hong kong dollars");
        Add("MYR", "rm", "ringgit");
        Add("CNY", "yuan", "rmb");
        Add("THB", "฿", "baht");
        return map;
    }

    // "won", "$", "singapore dollars" or "dolar singapura"; the amount may stand before or after it.
    const string Word = @"(?:[\p{L}]{0,2}[$€£¥₩฿]|(?:(?:us|singapore|australian|hong\skong)\s)?[\p{L}]+(?:\s(?:as|us|amerika|singapura|australia|hongkong|sterling))?)";
    static readonly Regex Pattern = new(
        @"^\s*(?<kurs>(?:kurs|rate)\s+)?(?<front>" + Word + @"?)\s*?(?:(?<n>\d[\d.,]*)\s*(?<times>(?:rb|ribu|k|thousand|jt|juta|million|miliar|milyar|billion|triliun|trillion)(?!\p{L}))?)?\s*(?<back>" + Word + @"?)(?:\s*(?:\s(?:ke|to|in|dalam)|=)\s*(?<to>" + Word + @"))?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool TryRead(string text, out MoneyQuery query)
    {
        query = default;
        if (text is null || text.Length > 60) return false; // pasted text, not a question
        Match m = Pattern.Match(text);
        if (!m.Success) return false;
        string front = m.Groups["front"].Value, back = m.Groups["back"].Value;
        if (front.Length > 0 == back.Length > 0) return false; // exactly one currency belongs to the amount
        if (!Names.TryGetValue(front + back, out string? from)) return false;
        string? to = null;
        if (m.Groups["to"].Success && (!Names.TryGetValue(m.Groups["to"].Value, out to) || to == from)) return false;
        double amount = 1;
        if (m.Groups["n"].Success)
        {
            if (front.Length > 0 && to is null && from is "PHP" or "TRY") return false; // "php 8" is a program
            amount = Amount(m.Groups["n"].Value) * Times(m.Groups["times"].Value);
        }
        else if (to is null && !m.Groups["kurs"].Success) return false; // a word alone is the start of some name
        if (!double.IsFinite(amount)) return false;
        query = new MoneyQuery(amount, from, to);
        return true;
    }

    static double Times(string word) => word.ToLowerInvariant() switch
    {
        "rb" or "ribu" or "k" or "thousand" => 1e3, "jt" or "juta" or "million" => 1e6,
        "miliar" or "milyar" or "billion" => 1e9, "triliun" or "trillion" => 1e12, _ => 1,
    };

    /// <summary>
    /// "50.000" and "1,234,567.89" as people write money: with both marks the last one is the decimal
    /// mark; a single mark splits thousands when exactly three digits follow one to three others.
    /// NaN when it is no number.
    /// </summary>
    public static double Amount(string text)
    {
        int dot = text.LastIndexOf('.'), comma = text.LastIndexOf(',');
        char? point = null;
        if (dot >= 0 && comma >= 0) point = dot > comma ? '.' : ',';
        else if (Math.Max(dot, comma) is var at and >= 0)
        {
            bool once = text.IndexOf(text[at]) == at, thousands = text.Length - at - 1 == 3 && at <= 3 && text[0] != '0';
            if (once && !thousands) point = text[at];
        }
        string plain = string.Concat(text.Where(c => char.IsAsciiDigit(c) || c == point)).Replace(',', '.');
        return double.TryParse(plain, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double v) ? v : double.NaN;
    }

    public static IReadOnlyList<string> Targets(MoneyQuery query) =>
        query.To is not null ? new[] { query.To } : Everyday.Where(c => c != query.From).Take(2).ToArray();

    /// <summary>"624,928 IDR", "27.20 USD"; amounts below a cent keep three significant digits.</summary>
    public static string Format(double value, string code, CultureInfo culture)
    {
        double size = Math.Abs(value);
        string format = size >= 100 && NoCents.Contains(code) ? "#,0" : size >= 0.01 || size == 0 ? "#,0.00" : "0." + new string('#', Math.Min(12, 2 - (int)Math.Floor(Math.Log10(size))));
        return value.ToString(format, culture) + " " + code;
    }
}

/// <summary>The reference rates of one day: what one euro costs in each currency (European Central Bank).</summary>
public sealed record RateTable(DateOnly Day, IReadOnlyDictionary<string, double> PerEuro)
{
    /// <summary>Reads the bank's daily file; null for anything else (an error page, half a download).</summary>
    public static RateTable? Parse(string xml)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            DateOnly? day = null;
            var rates = new Dictionary<string, double> { ["EUR"] = 1 };
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "Cube") continue;
                if (reader.GetAttribute("time") is { } time) day = DateOnly.ParseExact(time, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (reader.GetAttribute("currency") is not { Length: 3 } code) continue;
                double rate = double.Parse(reader.GetAttribute("rate") ?? "", NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
                if (!(rate > 0) || !double.IsFinite(rate)) return null;
                rates[code] = rate;
            }
            return day is { } d && rates.Count > 1 ? new RateTable(d, rates) : null;
        }
        catch (Exception e) when (e is XmlException or FormatException or OverflowException) { return null; }
    }

    public bool TryConvert(double amount, string from, string to, out double result)
    {
        result = 0;
        if (!PerEuro.TryGetValue(from, out double a) || !PerEuro.TryGetValue(to, out double b)) return false;
        result = amount / a * b;
        return true;
    }
}
