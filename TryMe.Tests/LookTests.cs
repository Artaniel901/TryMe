using System.Text;
using TryMe;

namespace TryMe.Tests;

public class SayTests
{
    static readonly DateTime When = new(2026, 12, 22, 9, 5, 0);

    // One test for both languages: the language is one setting for the whole program.
    [Fact]
    public void Days_and_times_follow_the_language()
    {
        Say.Language = Language.English;
        Assert.Equal("Tue 22 Dec 09:05", Say.BarTime(When));
        Assert.Equal("Tuesday, 22 December", Say.LongDay(When));
        Assert.Equal("3 h 12 min", Say.Duration(TimeSpan.FromMinutes(192)));
        Assert.Equal("Quit", Say.It("Quit", "Keluar"));

        Say.Language = Language.Indonesian;
        Assert.Equal("Sel 22 Des 09:05", Say.BarTime(When));
        Assert.Equal("Selasa, 22 Desember", Say.LongDay(When));
        Assert.Equal("48 mnt", Say.Duration(TimeSpan.FromMinutes(48)));
        Assert.Equal("Keluar", Say.It("Quit", "Keluar"));

        Say.Language = Language.English;
    }
}

public class SceneTests
{
    public static TheoryData<Scene> All => new(Scene.Videos.Concat(Scene.BuiltIn).Append(Scene.OwnLight).Append(Scene.OwnDark));

    static double Light(double c) => (c /= 255) <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);

    static double Light(double r, double g, double b) => 0.2126 * Light(r) + 0.7152 * Light(g) + 0.0722 * Light(b);

    /// <summary>WCAG contrast of a text colour on a colour that lies, as strongly as alpha says, over a grey.</summary>
    static double Contrast(uint text, uint fill, double alpha, double behind, double ink = 1)
    {
        double Over(int shift) => alpha * (fill >> shift & 255) + (1 - alpha) * behind;
        double Drawn(int shift) => ink * (text >> shift & 255) + (1 - ink) * Over(shift);
        double a = Light(Drawn(16), Drawn(8), Drawn(0)), b = Light(Over(16), Over(8), Over(0));
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    [Theory]
    [MemberData(nameof(All))]
    public void Text_on_the_glass_is_readable_whatever_lies_behind_it(Scene scene)
    {
        foreach (Glass glass in new[] { scene.Dark, scene.Light })
            foreach (double behind in new[] { 0.0, 255.0 })
                foreach (double ink in new[] { 1, Glass.Soft })
                    Assert.True(Contrast(glass.Ink, glass.Fill, glass.Alpha, behind, ink) >= 4.5, $"{scene.English}: {Contrast(glass.Ink, glass.Fill, glass.Alpha, behind, ink):0.00} over {behind}, ink {ink}");
    }

    [Theory]
    [MemberData(nameof(All))]
    public void Text_on_what_is_switched_on_is_readable(Scene scene)
    {
        foreach (Glass glass in new[] { scene.Dark, scene.Light }) Assert.True(Contrast(glass.OnLit, glass.Lit, 1, 0) >= 4.5);
    }

    [Fact]
    public void A_picture_of_his_own_has_the_text_that_suits_it()
    {
        Assert.Same(Scene.OwnLight, Scene.For(null, ownIsDark: false));
        Assert.Same(Scene.OwnDark, Scene.For(null, ownIsDark: true));
        Assert.Equal("train", Scene.For("train", ownIsDark: true).Id);
        Assert.Equal(3, Scene.BuiltIn.Count);
        Assert.True(Scene.IsBuiltIn("dusk"));
        Assert.True(Scene.IsBuiltIn("fjord"));
        Assert.True(Scene.IsBuiltIn("dawn"));
        Assert.False(Scene.IsBuiltIn("train"));
        Assert.Equal("dusk", Scene.For("dusk", ownIsDark: false).Id);
    }
}

public class EdgeMapTests
{
    static readonly EdgeMap Map = new(1707, 1067);

    static double Strength(double x, double y)
    {
        int cell = ((int)(y / 4) + 1) * Map.Columns + (int)(x / 4) + 1, at = Array.IndexOf(Map.At, cell);
        return at < 0 ? 0 : Map.Strength[at];
    }

    [Fact]
    public void The_light_lies_on_the_edge_and_fades_inwards()
    {
        Assert.True(Strength(2, 500) > Strength(20, 500));
        Assert.True(Strength(20, 500) > Strength(60, 500));
        Assert.Equal(0, Strength(100, 500));
        Assert.Equal(0, Strength(850, 500));
    }

    [Fact]
    public void It_steps_back_where_text_sits()
    {
        Assert.True(Strength(850, 14) < Strength(850, 1050) / 2); // the Menu Bar
        Assert.True(Strength(1500, 1050) < Strength(300, 1050) / 2); // the clock
    }

    [Fact]
    public void Directions_run_clockwise_from_the_middle_of_the_top()
    {
        double Turn(double x, double y) => Map.Direction[Array.IndexOf(Map.At, ((int)(y / 4) + 1) * Map.Columns + (int)(x / 4) + 1)] / (double)EdgeMap.Turn;
        Assert.Equal(0.25, Turn(1704, 533), 2);
        Assert.Equal(0.50, Turn(853, 1064), 2);
        Assert.Equal(0.75, Turn(2, 533), 2);
    }

    [Fact]
    public void Silence_is_calm_and_music_is_brighter_everywhere()
    {
        float[] quiet = new float[EdgeMap.Turn], loud = new float[EdgeMap.Turn];
        EdgeMap.Light(quiet, 0.25, music: 0, energy: 1, beat: 1);
        EdgeMap.Light(loud, 0.25, music: 1, energy: 0.5, beat: 0.5);
        Assert.Equal(0.56, quiet[EdgeMap.Turn / 4], 2);
        Assert.Equal(0.56, quiet[EdgeMap.Turn * 3 / 4], 2); // the lobe opposite
        Assert.Equal(0.22, quiet[0], 2);
        Assert.All(quiet.Zip(loud), pair => Assert.True(pair.Second > pair.First));
    }
}

public class NoticeTextTests
{
    const string Toast = """
        <toast launch="x"><visual><binding template="ToastGeneric">
        <text>Budi</text><text>Sampai   nanti
        ya</text><text placement="attribution">via Browser</text>
        </binding></visual><actions><input id="1" type="text"/></actions></toast>
        """;

    [Fact]
    public void Reads_the_first_line_and_the_rest() => Assert.Equal(("Budi", "Sampai nanti ya"), NoticeText.Parse(Encoding.UTF8.GetBytes(Toast)));

    [Fact]
    public void Reads_both_ways_of_storing_it() =>
        Assert.Equal(NoticeText.Parse(Encoding.UTF8.GetBytes(Toast)), NoticeText.Parse(Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(Toast)).ToArray()));

    [Theory]
    [InlineData("")]
    [InlineData("<toast>")]
    [InlineData("<tile><visual/></tile>")]
    [InlineData("<toast><visual><binding><text>  </text><image src=\"a.png\"/></binding></visual></toast>")]
    public void Without_words_there_is_nothing_to_show(string xml) => Assert.Null(NoticeText.Parse(Encoding.UTF8.GetBytes(xml)));
}
