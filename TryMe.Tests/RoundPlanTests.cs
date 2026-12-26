using TryMe;

/// <summary>The round buttons over those of other programs: which windows, where, and what is covered. The numbers were measured on Windows 11 at 150 %.</summary>
public class RoundPlanTests
{
    const long Caption = 0xC00000, Usual = 0x14CF0000;

    static Native.RECT At(int left, int top, int right, int bottom) => new() { Left = left, Top = top, Right = right, Bottom = bottom };

    static (int, int, int, int) Of(Native.RECT r) => (r.Left, r.Top, r.Right, r.Bottom);

    // ---- which windows ---------------------------------------------------------------------------

    [Theory]
    [InlineData(Usual, 0, "Notepad++", true)]
    [InlineData(0x14CA0000, 0, "Chrome_WidgetWin_1", true)]
    [InlineData(0x94C800C4, 0x10101, "#32770", true)] // a dialog
    [InlineData(0x14CF0000, 0x40000000, "ApplicationFrameWindow", true)]
    [InlineData(0x96000000, 0, "Chrome_WidgetWin_1", false)] // a menu, or F11
    [InlineData(0x14800000, 0, "tooltips_class32", false)] // a border is not a title row
    [InlineData(Usual, 0x80, "Anything", false)] // the small windows of a program's tools
    [InlineData(Usual, 0x400000, "Anything", false)] // Arabic, with its buttons at the left
    [InlineData(0x54CF0000, 0, "Anything", false)] // a window inside another
    [InlineData(Usual, 0, "UnrealWindow", false)]
    [InlineData(Usual, 0, "UnityWndClass", false)]
    [InlineData(Usual, 0, "Ghost", false)] // Windows' stand-in for a program that hangs
    public void Windows_with_a_title_row(long style, long ex, string windowClass, bool may) => Assert.Equal(may, RoundPlan.Suits(style, ex, windowClass));

    [Theory]
    [InlineData(@"C:\Riot Games\VALORANT\live\ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe", true)]
    [InlineData(@"C:\Riot Games\Riot Client\RiotClientServices.exe", true)]
    [InlineData(@"C:\Program Files\Riot Vanguard\vgtray.exe", true)]
    [InlineData(@"D:\SteamLibrary\steamapps\common\Some Game\game.exe", true)]
    [InlineData(@"C:\Program Files\Epic Games\Some Game\game.exe", true)]
    [InlineData(@"C:\XboxGames\Some Game\Content\game.exe", true)]
    [InlineData(@"C:\Program Files\EA Games\Some Game\game.exe", true)]
    [InlineData(@"C:\Program Files\Rockstar Games\Some Game\game.exe", true)]
    [InlineData(@"C:\Program Files (x86)\GOG Galaxy\Games\Some Game\game.exe", true)]
    [InlineData(@"C:\Program Files (x86)\Ubisoft\Ubisoft Game Launcher\games\Some Game\game.exe", true)]
    [InlineData(@"d:\games\LITTLE.exe", true)] // Windows knows it
    [InlineData(@"C:\Program Files\Google\Chrome\Application\chrome.exe", false)]
    [InlineData(@"D:\blender.exe", false)]
    public void Games_are_left_alone(string program, bool game) =>
        Assert.Equal(game, RoundPlan.IsGame(program, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"D:\Games\Little.exe" }));

    [Fact]
    public void What_a_window_is_doing()
    {
        Native.RECT screen = At(0, 0, 2560, 1600), some = At(600, 300, 1400, 800);
        Assert.Equal(Stand.Normal, RoundPlan.StandOf(Usual, false, false, some, screen));
        Assert.Equal(Stand.Full, RoundPlan.StandOf(Usual, false, true, At(-11, 34, 2571, 1506), screen));
        Assert.Equal(Stand.Full, RoundPlan.StandOf(Usual, false, true, At(-11, -11, 2571, 1611), screen)); // on a screen without the Menu Bar
        Assert.Equal(Stand.Minimised, RoundPlan.StandOf(Usual, true, false, At(-32000, -32000, -31840, -31972), screen));
        Assert.Equal(Stand.Bare, RoundPlan.StandOf(Usual & ~Caption, false, false, some, screen)); // F11 takes the title row away
        Assert.Equal(Stand.Bare, RoundPlan.StandOf(Usual, false, false, screen, screen)); // or the window only covers everything
        Assert.Equal(Stand.Bare, RoundPlan.StandOf(Usual, false, true, screen, screen));
        Assert.Equal(Stand.Bare, RoundPlan.StandOf(Usual, false, false, At(-8, -31, 2568, 1608), screen));
    }

    [Fact]
    public void Windows_zooms_what_nobody_pulls()
    {
        Native.RECT before = At(600, 300, 1400, 800);
        bool Alone(Native.RECT now) => RoundPlan.Zooms(before, now, false, false, 1.5);
        Assert.True(Alone(At(0, 45, 1280, 1495))); // to a half with Win+Left
        Assert.True(Alone(At(600, 300, 1401, 800)));
        Assert.True(Alone(At(1400, 300, 2200, 800))); // from one half to the other
        Assert.True(Alone(At(600, 900, 1400, 1400)));
        Assert.False(Alone(At(640, 280, 1440, 780))); // a program that moves itself along with the mouse
        Assert.False(Alone(before));
        foreach (bool held in new[] { true, false }) // the last step can come when the mouse has let go already
            foreach (Native.RECT now in new[] { At(600, 300, 1900, 800), At(200, 300, 1400, 800), At(600, 100, 1400, 800), At(600, 300, 1430, 830), At(1900, 900, 2700, 1400), before })
                Assert.False(RoundPlan.Zooms(before, now, true, held, 1.5));
    }

    [Fact]
    public void Windows_zooms_what_is_let_go_at_an_edge_of_the_screen()
    {
        Native.RECT left = At(-9, 45, 1289, 1504);
        Assert.True(RoundPlan.Zooms(At(-300, 460, 600, 1020), left, true, false, 1.5)); // to the left half
        Assert.True(RoundPlan.Zooms(At(-300, 45, 600, 1504), left, true, false, 1.5)); // though it was as high before
        Assert.True(RoundPlan.Zooms(At(600, 300, 1500, 1590), At(600, 45, 1500, 1504), true, false, 1.5)); // its lower edge, pulled to the lower edge of the screen
        Assert.True(RoundPlan.Zooms(At(600, 60, 1500, 1590), At(600, 45, 1500, 1504), true, false, 1.5)); // however near it was
        Assert.False(RoundPlan.Zooms(left, At(60, 60, 960, 620), true, true, 1.5)); // pulled out of the half again it is small at once
    }

    // ---- the buttons Windows draws -----------------------------------------------------------------

    /// <summary>The signs as they are on the photos of 24 Dec 2026: from the right edge, and from the upper edge of what shows.</summary>
    static IEnumerable<Native.RECT> Signs(Native.RECT shown, int count, double middle)
    {
        foreach (double x in new[] { 36.5, 107.5, 176.5 }.Take(count))
            yield return At((int)(shown.Right - x - 7.5), (int)(shown.Top + middle - 7.5), (int)Math.Ceiling(shown.Right - x + 7.5), (int)Math.Ceiling(shown.Top + middle + 7.5));
    }

    /// <param name="spare">At least so far from any sign the ground is taken, in units, as the window's picture can be a step ahead or behind while an edge is pulled.</param>
    static void Covers(TitleButtons b, Native.RECT shown, IEnumerable<Native.RECT> signs, double scale = 1.5, int spare = 14)
    {
        Native.RECT patch = RoundPlan.Patch(b, scale), discs = RoundPlan.Discs(b, shown, scale);
        foreach (Native.RECT sign in signs)
            Assert.True(patch.Left <= sign.Left - 2 && patch.Top <= sign.Top - 2 && patch.Right >= sign.Right + 2 && patch.Bottom >= sign.Bottom + 2, $"{Of(patch)} over {Of(sign)}");
        foreach (bool moves in new[] { false, true })
        {
            Piece[] pieces = RoundPlan.Pieces(b, scale, moves), whole = [.. pieces.TakeWhile(p => p.Opacity == 255)];
            Assert.InRange(pieces.Length, 1, moves ? 3 : RoundPlan.Most);
            foreach (Native.RECT sign in signs) Assert.Single(whole, p => p.To.Left <= sign.Left - 2 && p.To.Right >= sign.Right + 2);
            foreach (Piece p in pieces)
            {
                Assert.Equal((patch.Top, patch.Bottom, patch.Top, patch.Bottom), (p.To.Top, p.To.Bottom, p.From.Top, p.From.Bottom)); // a title row may be lighter at its top
                int far = signs.Min(s => Math.Max(s.Left - p.From.Right, p.From.Left - s.Right));
                Assert.True(p.From.Width == 2 && far >= (moves ? spare * scale : 2), $"the ground {Of(p.From)} is only {far} from a sign, moves {moves}");
                Assert.True(p.To.Width > 1 && p.To.Left >= patch.Left && p.To.Right <= patch.Right);
            }
            Assert.Equal((patch.Left, patch.Right), (whole[0].To.Left, whole[^1].To.Right));
            foreach (var (one, next) in whole.Zip(whole.Skip(1)))
                if (moves) Assert.Equal(one.To.Right, next.To.Left); // nothing is free in between
                else Assert.True(one.To.Right <= next.To.Left);
            if (moves) Assert.Equal(whole, pieces);
        }
        Assert.True(patch.Left >= discs.Left && patch.Top >= discs.Top && patch.Right <= discs.Right && patch.Bottom <= discs.Bottom, "the mouse must not reach the patch");
        Assert.True(patch.Top >= shown.Top && patch.Right <= shown.Right);
        Assert.Equal(shown.Right, discs.Right); // the pointer can be thrown against the edge of the screen

        // whether the title row is a light one is looked at beside the patch and the green one
        int free = RoundPlan.Free(patch, shown);
        Assert.True(free >= patch.Right && free < shown.Right - 2 && shown.Right - free < 13 * scale);
    }

    [Fact]
    public void In_an_ordinary_window()
    {
        Native.RECT shown = At(609, 300, 1391, 791);
        TitleButtons b = RoundPlan.OfWindows(At(600, 300, 1400, 800), shown, At(570, 0, 790, 44), 1.5, 0)!.Value;
        Assert.Equal((1170, 300, 1390, 344, false, 0), (b.Left, b.Top, b.Right, b.Bottom, b.Single, b.Dead));
        Assert.Equal(322, b.Middle);
        Covers(b, shown, Signs(shown, 3, 22.5));
    }

    [Fact]
    public void In_the_whole_screen_only_what_is_below_the_Menu_Bar_counts()
    {
        Native.RECT shown = At(0, 45, 2560, 1495);
        TitleButtons b = RoundPlan.OfWindows(At(-11, 34, 2571, 1506), shown, At(2350, 0, 2570, 44), 1.5, 0)!.Value;
        Assert.Equal((2339, 45, 2559, 78, 61), (b.Left, b.Top, b.Right, b.Bottom, b.Middle));
        Covers(b, shown, Signs(shown, 3, 16.5));
    }

    [Fact]
    public void A_program_that_Windows_enlarges_has_them_in_the_same_place()
    {
        // Windows tells their left and right as if the window were small, but draws them as large as all others
        Native.RECT shown = At(611, 300, 1789, 1039), full = At(0, 45, 2561, 1496);
        Covers(RoundPlan.OfWindows(At(600, 300, 1800, 1050), shown, At(569, 0, 789, 45), 1.5, 0)!.Value, shown, Signs(shown, 3, 22.5));
        Covers(RoundPlan.OfWindows(At(-12, 33, 2573, 1508), full, At(1490, 0, 1710, 45), 1.5, 0)!.Value, full, Signs(full, 3, 16.5));
    }

    [Fact]
    public void A_dialog_has_only_the_one_that_closes()
    {
        Native.RECT window = At(600, 300, 1400, 800), shown = At(609, 300, 1391, 791);
        TitleButtons b = RoundPlan.OfWindows(window, shown, At(716, 0, 790, 44), 1.5, RoundPlan.Minimises | RoundPlan.Fills)!.Value;
        Assert.Equal((1316, 1390, true, 0), (b.Left, b.Right, b.Single, b.Dead));
        Covers(b, shown, [At(1391 - 34, 315, 1391 - 19, 330)], spare: 12); // nearer to the edge than among others, though Windows tells the same width
        Assert.Equal(1, RoundPlan.OfWindows(window, shown, At(716, 0, 790, 44), 1.5, 7)!.Value.Dead); // "Yes" and "No" have to be answered
    }

    [Fact]
    public void The_question_mark_of_a_dialog_stays()
    {
        Native.RECT shown = At(609, 300, 1391, 791), question = At(1391 - 115, 315, 1391 - 100, 331);
        TitleButtons b = RoundPlan.OfWindows(At(600, 300, 1400, 800), shown, At(642, 0, 790, 44), 1.5, 0)!.Value;
        Assert.True(b.Single);
        Covers(b, shown, Signs(shown, 1, 22.5));
        Assert.True(RoundPlan.Discs(b, shown, 1.5).Left > question.Right);
    }

    [Fact]
    public void The_grey_ones_stay_grey()
    {
        Native.RECT window = At(600, 300, 1400, 800), shown = At(609, 300, 1391, 791);
        Assert.Equal(RoundPlan.Fills, RoundPlan.OfWindows(window, shown, At(570, 0, 790, 44), 1.5, RoundPlan.Fills)!.Value.Dead);
    }

    [Fact]
    public void Without_a_place_for_buttons_there_are_none()
    {
        Native.RECT window = At(600, 300, 1400, 800), shown = At(609, 300, 1391, 791);
        Assert.Null(RoundPlan.OfWindows(window, shown, default, 1.5, 0));
        Assert.Null(RoundPlan.OfWindows(window, shown, At(100, 0, 790, 44), 1.5, 0));
        Assert.Null(RoundPlan.OfWindows(window, shown, At(570, 0, 790, 4), 1.5, 0));
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.25)]
    [InlineData(1.75)]
    [InlineData(2.0)]
    [InlineData(3.0)]
    public void At_every_scaling_the_signs_are_covered(double scale)
    {
        int S(double units) => (int)Math.Round(units * scale);
        Native.RECT window = At(600, 300, 600 + S(700), 300 + S(400)), shown = At(600 + S(7), 300, 600 + S(693), 300 + S(393));
        TitleButtons b = RoundPlan.OfWindows(window, shown, At(S(546), 0, S(693) - 1, S(29.5)), scale, 0)!.Value;
        IEnumerable<Native.RECT> signs = from x in new[] { 24.5, 71.7, 117.7 } select At((int)(shown.Right - (x + 5) * scale), (int)(300 + 10 * scale), (int)Math.Ceiling(shown.Right - (x - 5) * scale), (int)Math.Ceiling(300 + 20 * scale));
        Covers(b, shown, signs, scale);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void In_a_window_that_rests_a_picture_in_the_title_row_goes_on(double scale)
    {
        int S(double units) => (int)Math.Round(units * scale);
        Native.RECT window = At(600, 300, 600 + S(700), 300 + S(400)), shown = At(600 + S(7), 300, 600 + S(693), 300 + S(393));
        TitleButtons own = Asked(Says(shown, 0, S(40), (S(46), 20), (S(46), 9), (S(46), 8)), shown, scale)!.Value;
        foreach (TitleButtons b in new[] { own, RoundPlan.OfWindows(window, shown, At(S(546), 0, S(693) - 1, S(29.5)), scale, 0)!.Value, RoundPlan.OfWindows(window, shown, At(S(620), 0, S(693) - 1, S(29.5)), scale, 0)!.Value })
        {
            // a picture that gets lighter with every pixel to the right: its colour is the place itself
            Piece[] pieces = RoundPlan.Pieces(b, scale, false);
            double Seen(int x) => pieces.Where(p => p.To.Left <= x && x < p.To.Right).Aggregate(double.NaN, (below, p) => (p.Opacity == 255 ? 0 : below * (255 - p.Opacity) / 255) + (p.From.Left + 1) * p.Opacity / 255.0);
            foreach (Piece one in pieces.TakeWhile(p => p.Opacity == 255))
                for (int x = one.To.Left; x < one.To.Right; x++) Assert.InRange(Seen(x) - x, -one.To.Width / 6.0 - 1.5, one.To.Width / 6.0 + 1.5);
        }
    }

    /// <summary>There the icon of the window and the first sign stand on each other, and the sign can be cut by the left edge.</summary>
    [Theory]
    [InlineData(1.0, 120)]
    [InlineData(1.5, 120)]
    [InlineData(1.5, 141)]
    [InlineData(1.5, 161)]
    [InlineData(2.0, 130)]
    public void In_a_window_as_narrow_as_it_gets_nothing_is_drawn_beside_it_and_no_icon_drawn_out(double scale, double wide)
    {
        int S(double units) => (int)Math.Round(units * scale);
        Native.RECT window = At(600, 300, 600 + S(wide + 14), 300 + S(200)), shown = At(600 + S(7), 300, 600 + S(wide + 7), 300 + S(193));
        Func<int, int, int> says = Says(shown, 0, S(40), (S(46), 20), (S(46), 9), (S(46), 8));
        TitleButtons told = RoundPlan.OfWindows(window, shown, At(S(wide - 140), 0, S(wide + 7) - 1, S(29.5)), scale, 0)!.Value;
        TitleButtons own = Asked((x, y) => x < shown.Left + S(5) ? 10 : says(x, y), shown, scale)!.Value;
        foreach (var (b, first) in new[] { (told, 117.5), (own, 115.0) })
        {
            foreach (bool moves in new[] { false, true })
            {
                Piece[] pieces = RoundPlan.Pieces(b, scale, moves);
                Assert.InRange(pieces.Length, 1, RoundPlan.Most);
                Assert.All(pieces, p => Assert.InRange(p.To.Left, shown.Left + (int)Math.Ceiling(scale), shown.Right)); // the line around the window stays
                Assert.Single(Enumerable.Range(shown.Left + S(7), S(16)).Select(x => pieces.Any(p => p.Opacity == 255 && p.To.Left <= x && x < p.To.Right)).Distinct()); // the icon stays or goes, as a whole
                Assert.All(pieces, p => Assert.InRange(p.From.Left, shown.Left + S(23), shown.Right)); // the icon ends there
                for (int x = Math.Max(shown.Left + (int)Math.Ceiling(scale), shown.Right - S(first + 5)); x < shown.Right - S(first - 5); x++) Assert.Contains(pieces, p => p.Opacity == 255 && p.To.Left <= x && x < p.To.Right);
            }
            Assert.True(RoundPlan.Discs(b, shown, scale).Left >= shown.Left);
        }
    }

    [Fact]
    public void Nothing_is_taken_from_beside_one_that_is_alone()
    {
        // the question mark lights up under the pointer, and a program can have a button of its own there
        Native.RECT window = At(600, 300, 1400, 800), shown = At(609, 300, 1391, 791);
        TitleButtons own = Asked(Says(shown, 0, 48, (69, 20), (69, 1)), shown, 1.5)!.Value;
        foreach (TitleButtons b in new[] { own, RoundPlan.OfWindows(window, shown, At(642, 0, 790, 44), 1.5, 0)!.Value, RoundPlan.OfWindows(window, shown, At(716, 0, 790, 44), 1.5, 0)!.Value })
        {
            Assert.True(b.Single);
            Assert.All(RoundPlan.Pieces(b, 1.5, false), p => Assert.InRange(p.From.Left, 2 * b.Last - b.Right + 1, shown.Right - 9));
        }
    }

    // ---- the buttons a program draws -----------------------------------------------------------------

    /// <summary>A window that answers as measured: codes from the right edge to the left with the place each takes, in a row so many pixels high.</summary>
    static TitleButtons? Asked(Func<int, int, int> ask, Native.RECT shown, double scale, TitleButtons? known = null) => RoundPlan.OfProgram(ask, shown, scale, known, out _);

    static Func<int, int, int> Says(Native.RECT shown, int from, int to, params (int Width, int Code)[] row) => (x, y) =>
    {
        int away = shown.Right - 1 - x;
        if (away < 0) return 11;
        foreach (var (width, code) in row)
        {
            if (away < width) return y - shown.Top < from ? 12 : y - shown.Top < to ? code : 1;
            away -= width;
        }
        return y - shown.Top < to ? 2 : 1;
    };

    [Theory]
    [InlineData("Claude", 1, 68, 68, 68)]
    [InlineData("Terminal", 1, 70, 68, 70)]
    [InlineData("Settings", 3, 68, 70, 68)]
    [InlineData("Chrome", 0, 69, 69, 69)]
    [InlineData("a narrow one", 0, 54, 54, 54)]
    [InlineData("a wide one", 0, 87, 60, 60)]
    public void A_program_tells_where_its_own_are(string who, int edge, int close, int max, int min)
    {
        foreach (Native.RECT shown in new[] { At(0, 45, 2560, 1495), At(609, 300, 1391, 791) })
        {
            TitleButtons b = Asked(Says(shown, 0, 60, (edge, 2), (close, 20), (max, 9), (min, 8)), shown, 1.5)!.Value;
            Assert.Equal((shown.Right - edge - close - max - min, shown.Right - edge), (b.Left, b.Right));
            Assert.Equal((shown.Top, shown.Top + 60, false, 0), (b.Top, b.Bottom, b.Single, b.Dead));
            Assert.InRange(b.Last, shown.Right - edge - close / 2 - 1, shown.Right - edge - close / 2 + 1);
            Assert.InRange(b.First, b.Left + min / 2 - 1, b.Left + min / 2 + 1);
            Assert.InRange(b.Between, shown.Right - edge - close - max / 2 - 1, shown.Right - edge - close - max / 2 + 1);
            Native.RECT Sign(double middle) => At((int)(middle - 7.5), shown.Top + 23, (int)(middle + 7.5), shown.Top + 38);
            Covers(b, shown, [Sign(shown.Right - edge - close / 2.0), Sign(shown.Right - edge - close - max / 2.0), Sign(b.Left + min / 2.0)], spare: 11);
            Assert.NotEmpty(who);
        }
    }

    [Fact]
    public void The_edge_above_the_buttons_belongs_to_them()
    {
        // the first six rows of pixels say that they pull the edge
        Native.RECT shown = At(609, 300, 1391, 791);
        TitleButtons b = Asked(Says(shown, 6, 60, (69, 20), (69, 9), (69, 8)), shown, 1.5)!.Value;
        Assert.Equal((300, 360, 330), (b.Top, b.Bottom, b.Middle));
    }

    [Fact]
    public void Buttons_that_hang_lower_are_found_there()
    {
        Native.RECT shown = At(609, 300, 1391, 791);
        Func<int, int, int> low = (x, y) => y < 312 ? 2 : Says(shown, 0, 48, (69, 20), (69, 9), (69, 8))(x, y);
        TitleButtons b = Asked(low, shown, 1.5)!.Value;
        Assert.Equal((312, 348), (b.Top, b.Bottom));
    }

    [Fact]
    public void One_that_is_missing_is_grey()
    {
        Native.RECT shown = At(609, 300, 1391, 791);
        TitleButtons b = Asked(Says(shown, 0, 48, (69, 20), (69, 8)), shown, 1.5)!.Value;
        Assert.Equal((false, RoundPlan.Fills, shown.Right - 138, TitleButtons.None), (b.Single, b.Dead, b.Left, b.Between));
        Covers(b, shown, [At(shown.Right - 42, 316, shown.Right - 27, 331), At(shown.Right - 111, 316, shown.Right - 96, 331)]);
        b = Asked(Says(shown, 0, 48, (69, 20), (69, 9)), shown, 1.5)!.Value;
        Assert.Equal((false, RoundPlan.Minimises), (b.Single, b.Dead));
        b = Asked(Says(shown, 0, 48, (69, 20), (69, 1), (69, 8)), shown, 1.5)!.Value; // drawn, but it does not say so
        Assert.Equal((false, 0, TitleButtons.Unknown), (b.Single, b.Dead & RoundPlan.Minimises, b.Between));
        foreach (bool moves in new[] { false, true }) Assert.Equal(RoundPlan.Patch(b, 1.5), Assert.Single(RoundPlan.Pieces(b, 1.5, moves)).To); // so all of it is covered at once
        b = Asked(Says(shown, 0, 48, (69, 20), (3, 2), (69, 9), (3, 2), (69, 8)), shown, 1.5)!.Value; // lines between them are nothing unknown
        Assert.InRange(b.Between, shown.Right - 108, shown.Right - 106);
    }

    [Fact]
    public void Only_the_one_that_closes()
    {
        Native.RECT shown = At(609, 300, 1391, 791);
        TitleButtons b = Asked(Says(shown, 0, 48, (69, 20)), shown, 1.5)!.Value;
        Assert.Equal((true, 0, shown.Right - 69, shown.Right), (b.Single, b.Dead, b.Left, b.Right));
    }

    [Fact]
    public void What_is_far_from_the_one_that_closes_is_something_else()
    {
        Native.RECT shown = At(609, 300, 1391, 791);
        Assert.False(Asked(Says(shown, 0, 48, (69, 20), (80, 2), (69, 8)), shown, 1.5)!.Value.Single);
        TitleButtons b = Asked(Says(shown, 0, 48, (69, 20), (110, 2), (69, 8)), shown, 1.5)!.Value;
        Assert.Equal((true, shown.Right - 69), (b.Single, b.Left));
    }

    [Fact]
    public void A_program_that_does_not_tell_keeps_what_it_has()
    {
        Native.RECT shown = At(609, 300, 1391, 791);
        Assert.Null(Asked((_, _) => 1, shown, 1.5));
        Assert.Null(Asked((_, _) => 2, shown, 1.5));
        Assert.Null(Asked(Says(shown, 0, 48, (69, 1), (69, 9), (69, 1)), shown, 1.5)); // only for the choice of layouts
        Assert.Null(Asked((_, _) => 20, shown, 1.5)); // everything closes? no
        Assert.Null(Asked((_, _) => 0, shown, 1.5)); // it stopped answering
    }

    /// <summary>A window that is just being opened, closed or made full can answer one question like this and the next like that. Half of both is no title row.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(9)]
    public void Answers_that_change_in_the_middle_give_nothing(int later)
    {
        Native.RECT shown = At(600, 300, 1800, 1100);
        Func<int, int, int> says = Says(shown, 0, 48, (69, 20), (69, 9), (69, 8));
        int all = 0;
        Assert.NotNull(Asked((x, y) => { all++; return says(x, y); }, shown, 1.5));
        for (int until = 0; until < all; until++)
        {
            int asked = 0;
            Assert.Null(Asked((x, y) => asked++ < until ? says(x, y) : later, shown, 1.5));
        }
    }

    /// <summary>Nor a program that goes over to another title row meanwhile: it is the one or the other, or nothing, but none that never was.</summary>
    [Fact]
    public void Two_title_rows_are_not_mixed_up()
    {
        Native.RECT shown = At(600, 300, 1800, 1100);
        Func<int, int, int>[] rows =
        [
            Says(shown, 0, 48, (69, 20), (69, 9), (69, 8)), Says(shown, 0, 60, (69, 20), (69, 9), (69, 8)), Says(shown, 9, 48, (69, 20), (69, 9), (69, 8)),
            Says(shown, 0, 48, (60, 20), (60, 9), (60, 8)), Says(shown, 0, 48, (66, 20), (69, 9), (69, 8)), Says(shown, 0, 48, (69, 20), (69, 9)),
            Says(shown, 0, 48, (69, 20), (69, 1), (69, 8)), Says(shown, 0, 48, (69, 20)), Says(shown, 0, 48, (9, 2), (60, 20), (60, 9), (60, 8)),
        ];
        Func<int, int, int>[] later = [.. rows, (_, _) => 20, (_, _) => 8, (_, _) => 2];
        foreach (var before in rows)
            foreach (var after in later)
            {
                int all = 0;
                TitleButtons? one = Asked((x, y) => { all++; return before(x, y); }, shown, 1.5), other = Asked(after, shown, 1.5);
                Assert.NotNull(one);
                foreach (TitleButtons? known in new[] { null, one, other }) // when it was last asked
                    for (int until = 0; until <= all; until++)
                    {
                        int asked = 0;
                        TitleButtons? found = RoundPlan.OfProgram((x, y) => asked++ < until ? before(x, y) : after(x, y), shown, 1.5, known, out bool sure);
                        string when = $"{Array.IndexOf(rows, before)} to {Array.IndexOf(later, after)} after {until} of {all}: {found}";
                        Assert.True(found is null || found == one || found == other, when);
                        if (known is not null) Assert.True(sure ? found is not null || other is null : found is null, when); // that its buttons are gone only if that is so; one that had none is asked again anyway
                    }
            }
    }

    /// <summary>On a screen at the left of the first one every place is below 0.</summary>
    [Fact]
    public void A_screen_at_the_left_is_like_any_other()
    {
        Native.RECT right = At(600, 300, 1800, 1100), left = At(-1800, 300, -600, 1100);
        foreach (var row in new (int, int)[][] { [(69, 20), (69, 9), (69, 8)], [(69, 20), (69, 8)], [(69, 20), (69, 1), (69, 8)], [(69, 20)] })
        {
            TitleButtons a = Asked(Says(right, 0, 48, row), right, 1.5)!.Value, b = Asked(Says(left, 0, 48, row), left, 1.5)!.Value;
            Assert.Equal(b, RoundPlan.Moved(a, right, left, 1.5));
            Assert.Equal(a, RoundPlan.Moved(b, left, right, 1.5));
            foreach (bool moves in new[] { false, true })
            {
                Piece[] there = RoundPlan.Pieces(a, 1.5, moves), here = RoundPlan.Pieces(b, 1.5, moves);
                Assert.Equal(there.Length, here.Length);
                foreach (var (p, q) in there.Zip(here)) // half a pixel is rounded the other way
                    foreach (int by in new[] { p.To.Left - q.To.Left, p.To.Right - q.To.Right, p.From.Left - q.From.Left }) Assert.InRange(by, 2399, 2401);
            }
        }
    }

    /// <summary>In a window that has just been made full, or small again, the buttons are where they were before as seen from its upper right corner. The rest is looked at afterwards.</summary>
    [Fact]
    public void Buttons_go_along_with_the_corner_of_their_window()
    {
        Native.RECT was = At(600, 300, 1800, 1100), now = At(0, 44, 2560, 1504);
        foreach (var row in new (int, int)[][] { [(69, 20), (69, 9), (69, 8)], [(69, 20), (69, 8)], [(69, 20), (69, 1), (69, 8)], [(69, 20)] })
            Assert.Equal(Asked(Says(now, 0, 48, row), now, 1.5), RoundPlan.Moved(Asked(Says(was, 0, 48, row), was, 1.5)!.Value, was, now, 1.5));
    }

    /// <summary>A program from the Store begins its title row below the line around its window. When that fills the screen, its upper edge is outside of what is seen.</summary>
    [Fact]
    public void The_title_row_of_a_window_from_the_Store_begins_where_it_is_seen()
    {
        Native.RECT window = At(1400, 120, 2500, 892), shown = At(1409, 120, 2491, 883), full = At(-11, 34, 2571, 1506), fullShown = At(0, 34, 2560, 1495); // the calculator
        (int, int)[] row = [(69, 20), (69, 9), (69, 8)];
        Func<int, int, int> says = Says(fullShown, 0, 59, row);
        TitleButtons small = Asked(Says(shown, 0, 50, row), shown, 1.5)!.Value, large = Asked((x, y) => y < 34 + 11 ? 1 : says(x, y), fullShown, 1.5)!.Value;
        static (int, int, int, int) Signs(TitleButtons b) => (b.Middle, b.First, b.Between, b.Last);
        Assert.Equal((120 + 25, 34 + 35), (small.Middle, large.Middle));
        Native.RECT before = RoundPlan.Seen(window, shown, false), after = RoundPlan.Seen(full, fullShown, true);
        Assert.Equal(Signs(large), Signs(RoundPlan.Moved(small, before, after, 1.5)));
        Assert.Equal(Signs(small), Signs(RoundPlan.Moved(large, after, before, 1.5)));
    }

    [Fact]
    public void It_is_not_asked_more_often_than_needed()
    {
        int asked = 0;
        Native.RECT shown = At(609, 300, 1391, 791);
        Func<int, int, int> says = Says(shown, 0, 60, (69, 20), (69, 9), (69, 8));
        TitleButtons? once = Asked((x, y) => { asked++; return says(x, y); }, shown, 1.5);
        Assert.NotNull(once);
        Assert.InRange(asked, 20, 140);
        asked = 0;
        Assert.Equal(once, Asked((x, y) => { asked++; return says(x, y); }, shown, 1.5, once)); // nothing is new
        Assert.InRange(asked, 10, 70);
    }

    [Fact]
    public void Narrow_buttons_still_leave_room_for_three_round_ones()
    {
        Native.RECT shown = At(609, 300, 1391, 791);
        TitleButtons b = Asked(Says(shown, 0, 36, (33, 20), (33, 9), (33, 8)), shown, 1.5)!.Value;
        Assert.Equal(ExplorerCorner.RightWidth(false, 1.5), RoundPlan.Discs(b, shown, 1.5).Width);
        Covers(b, shown, from away in new[] { 16.5, 49.5, 82.5 } select At((int)(shown.Right - away - 7.5), 311, (int)Math.Ceiling(shown.Right - away + 7.5), 326), spare: 3);
        b = Asked(Says(shown, 0, 36, (26, 20), (26, 9), (26, 8)), shown, 1.5)!.Value; // too narrow for one piece each
        Assert.Equal(RoundPlan.Patch(b, 1.5), Assert.Single(RoundPlan.Pieces(b, 1.5, false)).To);
    }

    // ---- rendered surface offset & visual fallback for custom title bars -----------------------------

    [Fact]
    public void Shifted_moves_buttons_by_rendered_surface_offset_and_keeps_edge()
    {
        Native.RECT shown = At(0, 45, 2560, 1495);
        TitleButtons chrome = Asked(Says(shown, 0, 60, (68, 20), (68, 9), (68, 8)), shown, 1.5)!.Value;
        TitleButtons shifted = RoundPlan.Shifted(chrome, -11, 2);
        Assert.Equal((chrome.Left - 11, chrome.Right - 11, chrome.Top + 2, chrome.Bottom + 2), (shifted.Left, shifted.Right, shifted.Top, shifted.Bottom));
        Assert.Equal((chrome.First - 11, chrome.Between - 11, chrome.Last - 11, chrome.Edge), (shifted.First, shifted.Between, shifted.Last, shifted.Edge));

        // Sentinel values in Between stay sentinel values
        TitleButtons single = Asked(Says(shown, 0, 60, (68, 20)), shown, 1.5)!.Value;
        Assert.Equal(TitleButtons.None, RoundPlan.Shifted(single, -11, 0).Between);
        TitleButtons unknown = Asked(Says(shown, 0, 60, (68, 20), (68, 1), (68, 8)), shown, 1.5)!.Value;
        Assert.Equal(TitleButtons.Unknown, RoundPlan.Shifted(unknown, -11, 0).Between);
    }

    [Theory]
    [InlineData(1.5, 0xFF111114u, 0xFFA5A5A5u, 45, true)]   // dark Antigravity-like (restore icon)
    [InlineData(1.5, 0xFFF3F3F3u, 0xFF1E1E1Eu, 68, false)]  // light custom titlebar (hollow maximise square)
    [InlineData(1.0, 0xFF181818u, 0xFFD0D0D0u, 36, false)]  // 100% scale dark
    public void OfPicture_finds_custom_titlebar_buttons(double scale, uint bg, uint fg, int step, bool restore)
    {
        int w = (int)Math.Ceiling(240 * scale), h = (int)Math.Ceiling(76 * scale);
        Native.RECT shown = At(0, 45, 2560, 1495);
        int ox = shown.Right - w, oy = shown.Top;
        uint[] px = new uint[w * h];
        Array.Fill(px, bg);

        int closeX = w - (int)Math.Round(22 * scale), maxX = closeX - step, minX = maxX - step;
        int cy = (int)Math.Round(24 * scale);
        int half = Math.Max(4, (int)Math.Round(5 * scale));
        void Put(int x, int y) { if (x >= 0 && x < w && y >= 0 && y < h) px[y * w + x] = fg; }

        // Draw '-'
        for (int x = minX - half; x <= minX + half; x++) { Put(x, cy); if (scale > 1.2) Put(x, cy + 1); }
        // Draw square or overlapping restore squares
        if (!restore)
        {
            for (int i = -half; i <= half; i++) { Put(maxX + i, cy - half); Put(maxX + i, cy + half); Put(maxX - half, cy + i); Put(maxX + half, cy + i); }
        }
        else
        {
            int f = half - 1;
            for (int i = -f; i <= f; i++) { Put(maxX - 1 + i, cy + 1 - f); Put(maxX - 1 + i, cy + 1 + f); Put(maxX - 1 - f, cy + 1 + i); Put(maxX - 1 + f, cy + 1 + i); }
            for (int i = -f + 2; i <= f; i++) { Put(maxX + 2 + i, cy - 2 - f); Put(maxX + 2 + f, cy - 2 + i); }
        }
        // Draw 'X'
        for (int i = -half; i <= half; i++) { Put(closeX + i, cy + i); Put(closeX + i, cy - i); }

        TitleButtons? found = RoundPlan.OfPicture(px, w, h, ox, oy, shown, scale);
        Assert.NotNull(found);
        TitleButtons b = found!.Value;
        Assert.False(b.Single);
        Assert.Equal(0, b.Dead);
        Assert.InRange(b.First, ox + minX - 2, ox + minX + 2);
        Assert.InRange(b.Between, ox + maxX - 2, ox + maxX + 2);
        Assert.InRange(b.Last, ox + closeX - 2, ox + closeX + 2);
        Assert.InRange(b.Middle, oy + cy - 2, oy + cy + 2);
        Assert.True(b.Top >= shown.Top && b.Bottom <= shown.Top + h);
    }

    [Fact]
    public void OfPicture_ignores_blank_or_non_caption_toolbars()
    {
        double scale = 1.5;
        int w = (int)Math.Ceiling(240 * scale), h = (int)Math.Ceiling(76 * scale);
        Native.RECT shown = At(0, 45, 2560, 1495);
        int ox = shown.Right - w, oy = shown.Top;

        uint[] blank = new uint[w * h];
        Array.Fill(blank, 0xFF111114u);
        Assert.Null(RoundPlan.OfPicture(blank, w, h, ox, oy, shown, scale));

        uint[] boxes = (uint[])blank.Clone();
        foreach (int cx in new[] { w - 32, w - 78, w - 124 })
            for (int y = 28; y <= 44; y++)
                for (int x = cx - 8; x <= cx + 8; x++)
                    boxes[y * w + x] = 0xFFD0D0D0u;
        Assert.Null(RoundPlan.OfPicture(boxes, w, h, ox, oy, shown, scale));

        uint[] onlyX = (uint[])blank.Clone();
        for (int i = -7; i <= 7; i++)
        {
            onlyX[(36 + i) * w + (w - 32 + i)] = 0xFFD0D0D0u;
            onlyX[(36 + i) * w + (w - 32 - i)] = 0xFFD0D0D0u;
        }
        Assert.Null(RoundPlan.OfPicture(onlyX, w, h, ox, oy, shown, scale));
    }

    [Fact]
    public void Discs_reaches_window_top_so_no_close_strip_leaks_under_menu_bar()
    {
        Native.RECT shown = At(0, 45, 2560, 1495);
        // Simulate an Electron/Antigravity or custom title bar whose buttons begin 8 px below shown.Top.
        TitleButtons low = new(2412, 53, 2560, 113, 2438, 2484, 2530, false, 0, 2);
        Native.RECT discs = RoundPlan.Discs(low, shown, 1.5);
        Assert.Equal(shown.Top, discs.Top);
        Assert.Equal(shown.Right, discs.Right);
        Assert.Equal(low.Bottom, discs.Bottom);
    }
}

/// <summary>The same buttons at the right end of a title row.</summary>
public class ButtonsAtRightTests
{
    static readonly double[] Scales = [1, 1.25, 1.5, 1.75, 2, 2.5, 3];
    public static TheoryData<double> AllScales => new(Scales);

    static CornerLook Look(double scale = 1.5, int over = -1, int pressed = -1, bool active = true, bool full = false) =>
        new((int)Math.Round(149 * scale), (int)Math.Round(29.5 * scale), scale, (int)Math.Round(14.7 * scale), 0, 0, false, active, full, over, pressed) { AtRight = true };

    static uint[] Inside(CornerLook look, int button)
    {
        uint[] all = ExplorerCorner.Draw(look);
        var (cx, cy) = ExplorerCorner.Centre(look, button);
        int reach = (int)(3 * look.Scale);
        return (from y in Enumerable.Range(-reach, 2 * reach + 1)
                from x in Enumerable.Range(-reach, 2 * reach + 1)
                select all[((int)cy + y) * look.Width + (int)cx + x]).ToArray();
    }

    static bool Plain(uint[] pixels) => pixels.All(p => p == pixels[0]);

    [Fact]
    public void They_stand_where_the_approved_picture_has_them()
    {
        // 24 Dec 2026, picture A: red 97, yellow 63 and green 29 pixels from the right edge
        CornerLook look = Look();
        Assert.Equal([97, 63, 29], Enumerable.Range(0, 3).Select(i => look.Width - (int)ExplorerCorner.Centre(look, i).X - 1));
        Assert.Equal([0xFFFF5C5Fu, 0xFFFAC800u, 0xFF34C759u], Enumerable.Range(0, 3).Select(i => Inside(look, i)[0]));
        Assert.Equal(116, ExplorerCorner.RightWidth(false, 1.5));
    }

    [Theory, MemberData(nameof(AllScales))]
    public void Only_the_one_under_the_pointer_has_its_sign(double scale)
    {
        for (int over = -1; over < 3; over++)
            for (int i = 0; i < 3; i++)
                Assert.Equal(i != over, Plain(Inside(Look(scale, over), i)));
    }

    [Theory, MemberData(nameof(AllScales))]
    public void Their_columns_touch_and_reach_the_edge_of_the_window(double scale)
    {
        CornerLook look = Look(scale);
        int y = look.Middle, begins = look.Width - ExplorerCorner.RightWidth(false, scale);
        int[] row = [.. Enumerable.Range(0, look.Width).Select(x => ExplorerCorner.At(look, x, y))];
        Assert.All(row[..begins], b => Assert.Equal(-1, b));
        Assert.All(row[begins..], b => Assert.InRange(b, 0, 2));
        Assert.Equal(row[begins..].Order(), row[begins..]);
        Assert.Equal(2, row[^1]);
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(i, ExplorerCorner.At(look, (int)ExplorerCorner.Centre(look, i).X, y));
            // as much to the left of its middle as to the right; the last one goes on to the edge
            int first = Array.IndexOf(row, i), last = Array.LastIndexOf(row, i), middle = (int)ExplorerCorner.Centre(look, i).X;
            Assert.InRange(middle - first, (int)(11.5 * scale) - 2, (int)(11.5 * scale) + 2);
            if (i < 2) Assert.InRange(last - middle, (int)(11.5 * scale) - 2, (int)(11.5 * scale) + 2);
        }
        foreach (int high in new[] { 0, look.Height - 1 }) Assert.Equal(2, ExplorerCorner.At(look, look.Width - 1, high));
        foreach ((int x, int at) in new[] { (look.Width, y), (-1, y), (look.Width - 1, -1), (look.Width - 1, look.Height) }) Assert.Equal(-1, ExplorerCorner.At(look, x, at));
    }

    [Theory, MemberData(nameof(AllScales))]
    public void Alone_the_red_one_stands_next_to_the_edge(double scale)
    {
        CornerLook look = Look(scale) with { Single = true };
        Assert.Equal(ExplorerCorner.Centre(Look(scale), 2), ExplorerCorner.Centre(look, 0));
        Assert.Equal(0xFFFF5C5Fu, Inside(look, 0)[0]);
        Assert.Equal(0, ExplorerCorner.At(look, look.Width - 1, look.Middle));
        Assert.Equal(-1, ExplorerCorner.At(look, look.Width - ExplorerCorner.RightWidth(true, scale) - 1, look.Middle));
        uint[] all = ExplorerCorner.Draw(look);
        int free = look.Width - ExplorerCorner.RightWidth(true, scale);
        for (int y = 0; y < look.Height; y++) Assert.All(all[(y * look.Width)..(y * look.Width + free)], p => Assert.Equal(0x01000000u, p));
    }

    [Fact]
    public void All_of_it_takes_the_mouse()
    {
        foreach (CornerLook look in new[] { Look(), Look(over: 0), Look(active: false), Look() with { Dead = 7 }, Look() with { Single = true } })
            Assert.All(ExplorerCorner.Draw(look), p => Assert.NotEqual(0u, p >> 24));
    }

    [Fact]
    public void One_that_does_nothing_is_grey_and_has_no_sign()
    {
        CornerLook look = Look(over: 2) with { Dead = 4 };
        uint grey = Inside(look, 2)[0];
        Assert.True(Plain(Inside(look, 2)));
        Assert.Equal(Inside(Look(active: false), 2), Inside(look, 2));
        Assert.Equal((grey & 255, grey & 255), (grey >> 8 & 255, grey >> 16 & 255));
        Assert.Equal(Inside(Look(over: 2), 0), Inside(look, 0)); // the others have their colours
        for (int i = 0; i < 3; i++) Assert.Equal(Inside(Look(active: false), i), Inside(Look(over: i) with { Dead = 7 }, i));
    }

    [Fact]
    public void Held_down_it_has_three_quarters_of_its_light()
    {
        CornerLook look = Look(over: 1, pressed: 1);
        var (x, y) = ExplorerCorner.Centre(look, 1);
        Assert.Equal(0xFF000000u | 185 << 16 | 148 << 8, ExplorerCorner.Draw(look)[((int)y - 6) * look.Width + (int)x]); // 0.74 of 250, 200, 0, above the sign
    }

    [Fact]
    public void On_a_light_title_row_the_grey_ones_are_dark()
    {
        for (int i = 0; i < 3; i++)
        {
            uint dark = Inside(Look(active: false) with { Light = true }, i)[0], light = Inside(Look(active: false), i)[0];
            Assert.Equal(0u, dark & 0xFFFFFF);
            Assert.InRange(dark >> 24, 70u, 78u); // 29 %
            Assert.True((light & 255) > 60);
        }
        Assert.Equal(ExplorerCorner.Draw(Look()), ExplorerCorner.Draw(Look() with { Light = true }));
    }

    [Fact]
    public void In_the_whole_screen_the_title_row_is_lower_and_all_three_still_fit()
    {
        CornerLook look = new(222, 33, 1.5, 16, 0, 0, false, true, true, 2, -1) { AtRight = true };
        uint[] all = ExplorerCorner.Draw(look);
        for (int i = 0; i < 3; i++)
        {
            var (x, y) = ExplorerCorner.Centre(look, i);
            Assert.True(y - 11.5 >= 0 && y + 11.5 <= look.Height);
            Assert.Equal(255u, all[(int)(y - 10) * look.Width + (int)x] >> 24);
            Assert.Equal(255u, all[(int)(y + 10) * look.Width + (int)x] >> 24);
        }
    }

    [Fact]
    public void Too_small_a_place_is_drawn_without_an_error()
    {
        foreach ((int w, int h) in new[] { (1, 1), (10, 200), (200, 5) })
            Assert.Equal(w * h, ExplorerCorner.Draw(Look() with { Width = w, Height = h }).Length);
    }
}
