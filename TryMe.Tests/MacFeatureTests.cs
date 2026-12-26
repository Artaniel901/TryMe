using System.Globalization;
using TryMe;

namespace TryMe.Tests;

public class SearchMatchTests
{
    [Fact]
    public void Exact_beats_prefix_beats_word_start_beats_contains_beats_letters()
    {
        int exact = SearchMatch.Score("chrome", "Chrome");
        int prefix = SearchMatch.Score("chr", "Chrome");
        int word = SearchMatch.Score("code", "Visual Studio Code");
        int inside = SearchMatch.Score("ode", "Visual Studio Code");
        int letters = SearchMatch.Score("vsc", "Visual Studio Code");
        Assert.True(exact > prefix && prefix > word && word > inside && inside > letters && letters > 0);
    }

    [Fact]
    public void Shorter_name_wins_among_equal_matches() =>
        Assert.True(SearchMatch.Score("note", "Notepad") > SearchMatch.Score("note", "Notepad++ Portable Edition"));

    [Theory]
    [InlineData("", "Chrome")]
    [InlineData("xyz", "Chrome")]
    [InlineData("eomrhc", "Chrome")]
    public void Unrelated_text_does_not_match(string q, string name) => Assert.Equal(0, SearchMatch.Score(q, name));

    [Fact]
    public void Case_and_accents_are_ignored() => Assert.True(SearchMatch.Score("cafe", "Café Menu") >= 600);
}

public class CalcTests
{
    [Theory]
    [InlineData("2+3*4", 14)]
    [InlineData("(2+3)*4", 20)]
    [InlineData("2^3^2", 512)]
    [InlineData("-5+2", -3)]
    [InlineData("10/4", 2.5)]
    [InlineData("1,5 × 2", 3)]
    [InlineData("200*15%", 30)]
    [InlineData("17 % 5", 2)]
    public void Evaluates_sums(string text, double expected)
    {
        Assert.True(Calc.TryEvaluate(text, out double v));
        Assert.Equal(expected, v, 9);
    }

    [Theory]
    [InlineData("chrome")]
    [InlineData("42")]
    [InlineData("2+")]
    [InlineData("(2+3")]
    [InlineData("1/0")]
    public void Rejects_what_is_not_a_finished_sum(string text) => Assert.False(Calc.TryEvaluate(text, out _));

    [Fact]
    public void Formats_with_the_separators_of_the_language()
    {
        Assert.Equal("1,234.5", Calc.Format(1234.5, CultureInfo.GetCultureInfo("en-US")));
        Assert.Equal("1.234,5", Calc.Format(1234.5, CultureInfo.GetCultureInfo("id-ID")));
    }
}

public class ExposeLayoutTests
{
    static readonly Area Space = new(0, 0, 1600, 900);

    [Fact]
    public void Windows_do_not_overlap_and_stay_inside()
    {
        var sizes = Enumerable.Range(0, 7).Select(i => (1200.0 + i * 40, 800.0 - i * 30)).ToList();
        var rects = ExposeLayout.Arrange(sizes, Space);
        Assert.Equal(7, rects.Count);
        foreach (var r in rects) Assert.True(r.X >= -0.01 && r.Y >= -0.01 && r.Right <= 1600.01 && r.Bottom <= 900.01);
        for (int i = 0; i < rects.Count; i++)
            for (int j = i + 1; j < rects.Count; j++)
                Assert.False(rects[i].X < rects[j].Right && rects[j].X < rects[i].Right && rects[i].Y < rects[j].Bottom && rects[j].Y < rects[i].Bottom);
    }

    [Fact]
    public void Proportions_are_kept_and_small_windows_are_not_enlarged()
    {
        var rects = ExposeLayout.Arrange(new[] { (400.0, 300.0) }, Space);
        Assert.Equal(400, rects[0].W, 6);
        Assert.Equal(300, rects[0].H, 6);
        var two = ExposeLayout.Arrange(new[] { (2560.0, 1440.0), (800.0, 600.0) }, Space);
        Assert.Equal(2560 / 1440.0, two[0].W / two[0].H, 6);
    }

    [Fact]
    public void Nothing_to_show_gives_nothing() => Assert.Empty(ExposeLayout.Arrange(Array.Empty<(double, double)>(), Space));
}

public class CornerTrackerTests
{
    static readonly Area Screen = new(0, 0, 2560, 1600);

    [Fact]
    public void Fires_once_after_resting_then_needs_to_leave()
    {
        var t = new CornerTracker();
        Assert.Equal(Corner.None, t.Sample(0, 0, Screen, 0.1)); // just arrived
        Assert.Equal(Corner.None, t.Sample(0, 0, Screen, 0.1));
        Assert.Equal(Corner.None, t.Sample(1, 1, Screen, 0.1));
        Assert.Equal(Corner.TopLeft, t.Sample(0, 0, Screen, 0.1)); // 0.3 s resting
        Assert.Equal(Corner.None, t.Sample(0, 0, Screen, 1));      // still there: no repeat
        t.Sample(500, 500, Screen, 0.1);                            // leaves
        t.Sample(2559, 1599, Screen, 0.1);
        Assert.Equal(Corner.BottomRight, t.Sample(2559, 1599, Screen, 0.3));
    }

    [Fact]
    public void Passing_through_quickly_does_not_fire()
    {
        var t = new CornerTracker();
        t.Sample(0, 0, Screen, 0.1);
        Assert.Equal(Corner.None, t.Sample(0, 0, Screen, 0.1));
        Assert.Equal(Corner.None, t.Sample(300, 0, Screen, 0.1));  // along the top edge, not a corner
    }

    [Fact]
    public void Reset_clears_partial_dwell_when_cursor_cannot_be_read()
    {
        var t = new CornerTracker();
        t.Sample(0, 0, Screen, 0.1);
        Assert.Equal(Corner.None, t.Sample(0, 0, Screen, 0.2)); // 0.2 s held, just under 0.25 s dwell
        t.Reset(); // e.g. Secure Desktop (Ctrl+Alt+Del / UAC) where GetCursorPos fails
        Assert.Equal(Corner.None, t.Sample(0, 0, Screen, 0.1)); // restarts cleanly instead of firing
        Assert.Equal(Corner.None, t.Sample(0, 0, Screen, 0.1));
        Assert.Equal(Corner.TopLeft, t.Sample(0, 0, Screen, 0.2));
    }
}

public class MruAndPagesAndFilterTests
{
    [Fact]
    public void Recent_first_unknown_last_closed_dropped()
    {
        var mru = new MruList<string>();
        mru.Touch("a"); mru.Touch("b"); mru.Touch("c");
        Assert.Equal(new[] { "c", "a", "d" }, mru.Order(new[] { "a", "c", "d" }));
        Assert.DoesNotContain("b", mru.Items);
    }

    [Fact]
    public void Pages_cover_all_items()
    {
        int per = LaunchPages.PerPage(7, 5);
        Assert.Equal(35, per);
        Assert.Equal(3, LaunchPages.Count(71, per));
        Assert.Equal(1, LaunchPages.Count(0, per));
        Assert.Equal(2, LaunchPages.Clamp(9, 71, per));
        Assert.Equal(0, LaunchPages.Clamp(-1, 71, per));
    }

    [Theory]
    [InlineData("Uninstall Zoom", @"C:\Zoom\uninstall.exe", false)]
    [InlineData("Python 3.13 Documentation", "x", false)]
    [InlineData("Discord Website", "https://discord.com", false)]
    [InlineData("Google Chrome", @"C:\Program Files\Google\Chrome\Application\chrome.exe", true)]
    [InlineData("Calculator", "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", true)]
    public void Keeps_only_apps(string name, string target, bool expected) => Assert.Equal(expected, AppFilter.IsApp(name, target));
}

public class ChangeJournalTests
{
    sealed class FakeSetting : ISystemSetting
    {
        public string Name => "theme";
        public Dictionary<string, string?> Value = new() { ["light"] = "1", ["extra"] = null };
        public Dictionary<string, string?> Read() => new(Value);
        public void Write(Dictionary<string, string?> values) => Value = new(values);
    }

    static string TempFile() => Path.Combine(Path.GetTempPath(), "tryme-journal-" + Guid.NewGuid() + ".json");

    [Fact]
    public void Restores_the_users_original_even_after_two_changes()
    {
        string path = TempFile();
        var s = new FakeSetting();
        var j = new ChangeJournal(path, new[] { s });
        j.Change("theme", () => s.Value["light"] = "0");
        j.Change("theme", () => s.Value["light"] = "2");
        j.Restore("theme");
        Assert.Equal("1", s.Value["light"]);
        Assert.False(j.Holds("theme"));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void A_crash_is_recovered_by_the_next_start()
    {
        string path = TempFile();
        var s = new FakeSetting();
        new ChangeJournal(path, new[] { s }).Change("theme", () => s.Value["light"] = "0");
        // the process dies here; a new start reads the journal
        var again = new ChangeJournal(path, new[] { s });
        Assert.True(again.Holds("theme"));
        again.RestoreAll();
        Assert.Equal("1", s.Value["light"]);
        Assert.Null(s.Value["extra"]);
    }
}

public class CursorFileTests
{
    [Fact]
    public void Writes_a_cursor_directory_with_hotspots_and_offsets()
    {
        var img = new CursorImage(32, 3, 4, new byte[32 * 32 * 4]);
        var big = new CursorImage(48, 5, 6, new byte[48 * 48 * 4]);
        byte[] f = CursorFile.Build(new[] { img, big });
        Assert.Equal(2, BitConverter.ToInt16(f, 2));            // cursor
        Assert.Equal(2, BitConverter.ToInt16(f, 4));            // two images
        Assert.Equal(32, f[6]);
        Assert.Equal(3, BitConverter.ToInt16(f, 10));           // hot spot x
        Assert.Equal(4, BitConverter.ToInt16(f, 12));
        int size0 = BitConverter.ToInt32(f, 14), off0 = BitConverter.ToInt32(f, 18), off1 = BitConverter.ToInt32(f, 34);
        Assert.Equal(6 + 32, off0);
        Assert.Equal(off0 + size0, off1);
        Assert.Equal(40, BitConverter.ToInt32(f, off0));        // BITMAPINFOHEADER
        Assert.Equal(64, BitConverter.ToInt32(f, off0 + 8));    // height doubled (colour + mask)
        Assert.Equal(f.Length, off1 + BitConverter.ToInt32(f, 30));
    }
}
