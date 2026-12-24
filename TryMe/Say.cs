using System.Globalization;

namespace TryMe;

public enum Language { English, Indonesian }

/// <summary>Every word the program shows, in the language the user picked. English is the default.</summary>
public static class Say
{
    // American English for the names of days and months: "Sep" where British English writes "Sept".
    static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US"), Id = CultureInfo.GetCultureInfo("id-ID");

    public static Language Language { get; set; }

    /// <summary>Names of days and months, and how numbers are written.</summary>
    public static CultureInfo Culture => Language == Language.Indonesian ? Id : En;

    public static string It(string english, string indonesian) => Language == Language.Indonesian ? indonesian : english;

    /// <summary>"12:41" in both languages; Windows would write a point in Indonesian.</summary>
    public static string Time(DateTime t) => t.ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>"22 Dec".</summary>
    public static string Day(DateTime t) => t.ToString("d MMM", Culture);

    /// <summary>"Tue 22 Dec 12:41".</summary>
    public static string BarTime(DateTime t) => t.ToString("ddd ", Culture) + Day(t) + " " + Time(t);

    /// <summary>"Tuesday, 22 December".</summary>
    public static string LongDay(DateTime t) => t.ToString("dddd, d MMMM", Culture);

    /// <summary>"3 h 12 min".</summary>
    public static string Duration(TimeSpan t)
    {
        int minutes = (int)Math.Round(t.TotalMinutes);
        string h = It("h", "j"), min = It("min", "mnt");
        return minutes < 60 ? $"{minutes} {min}" : $"{minutes / 60} {h} {minutes % 60} {min}";
    }
}
