using System.Runtime.InteropServices;
using TryMe;

/// <summary>The free corner of an Explorer window: three round buttons that are plain until the pointer is on them.</summary>
public class ExplorerCornerTests
{
    static readonly double[] Scales = [1, 1.25, 1.5, 1.75, 2, 2.5, 3];
    public static TheoryData<double> AllScales => new(Scales);

    static CornerLook Look(double scale = 1.5, int over = -1, int pressed = -1, bool active = true, bool full = false, bool dots = true) =>
        new((int)Math.Round(160 * scale), (int)Math.Round(50 * scale), scale, (int)Math.Round(26 * scale), (int)Math.Round(2 * scale), (int)Math.Round(50 * scale), dots, active, full, over, pressed);

    /// <summary>The pixels in the middle of one button, where a sign would be.</summary>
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

    [Theory, MemberData(nameof(AllScales))]
    public void Without_the_pointer_all_three_are_plain(double scale)
    {
        foreach (int over in new[] { -1, 3 }) // beside them, or on the three dots
            for (int i = 0; i < 3; i++)
                Assert.True(Plain(Inside(Look(scale, over), i)), $"button {i} at {scale}");
    }

    [Theory, MemberData(nameof(AllScales))]
    public void The_pointer_on_one_of_them_brings_only_the_sign_of_that_one(double scale)
    {
        foreach (bool active in new[] { true, false })
            for (int over = 0; over < 3; over++)
                for (int i = 0; i < 3; i++)
                    Assert.True(Plain(Inside(Look(scale, over, active: active), i)) == (i != over), $"button {i} with the pointer on {over} at {scale}, in front {active}");
    }

    [Fact]
    public void Red_yellow_and_green_from_left_to_right()
    {
        uint[] found = [.. Enumerable.Range(0, 3).Select(i => Inside(Look(), i)[0])];
        Assert.Equal([0xFFFF5C5Fu, 0xFFFAC800u, 0xFF34C759u], found);
    }

    [Fact]
    public void A_window_that_is_not_in_front_has_grey_buttons_until_the_pointer_comes()
    {
        for (int i = 0; i < 3; i++)
        {
            uint rest = Inside(Look(active: false), i)[0];
            Assert.Equal(rest & 255, rest >> 8 & 255);
            Assert.Equal(rest & 255, rest >> 16 & 255);
            Assert.Equal(Inside(Look(over: 1), i), Inside(Look(over: 1, active: false), i));
        }
    }

    [Fact]
    public void Only_the_pressed_button_gets_darker()
    {
        uint[] before = ExplorerCorner.Draw(Look(over: 1)), now = ExplorerCorner.Draw(Look(over: 1, pressed: 1));
        Assert.Equal(Inside(Look(over: 1), 0), Inside(Look(over: 1, pressed: 1), 0));
        Assert.Equal(Inside(Look(over: 1), 2), Inside(Look(over: 1, pressed: 1), 2));
        Assert.True((Inside(Look(over: 1, pressed: 1), 1)[0] >> 16 & 255) < (Inside(Look(over: 1), 1)[0] >> 16 & 255));
        Assert.NotEqual(before, now);
    }

    [Fact]
    public void Pulled_off_the_button_again_it_is_plain()
    {
        // still held, but the pointer is on the glass or on another one: letting go does nothing now, and it looks like that
        foreach (int over in new[] { -1, 0, 2, 3 })
            for (int i = 0; i < 3; i++)
                Assert.Equal(Inside(Look(), i), Inside(Look(over: over, pressed: 1), i));
    }

    [Fact]
    public void In_the_whole_screen_the_green_sign_points_inward()
    {
        Assert.NotEqual(Inside(Look(over: 2), 2), Inside(Look(over: 2, full: true), 2));
        Assert.Equal(Inside(Look(over: 2), 0), Inside(Look(over: 2, full: true), 0));
        Assert.Equal(ExplorerCorner.Draw(Look()), ExplorerCorner.Draw(Look(full: true)));
    }

    [Theory, MemberData(nameof(AllScales))]
    public void The_signs_stand_in_the_middle(double scale)
    {
        // turned by half a circle around the middle of its button each sign is the same
        for (int i = 0; i < 3; i++)
        {
            CornerLook look = Look(scale, over: i);
            uint[] all = ExplorerCorner.Draw(look);
            var (cx, cy) = ExplorerCorner.Centre(look, i);
            int left = (int)Math.Round(cx - 7 * scale), right = (int)Math.Round(cx + 7 * scale) - 1, top = (int)Math.Round(cy - 7 * scale), bottom = (int)Math.Round(cy + 7 * scale) - 1;
            for (int y = top; y <= bottom; y++)
                for (int x = left; x <= right; x++)
                    Assert.Equal(all[y * look.Width + x], all[(top + bottom - y) * look.Width + left + right - x]);
        }
    }

    [Fact]
    public void The_whole_corner_takes_the_mouse()
    {
        foreach (CornerLook look in new[] { Look(), Look(over: 0), Look(dots: false), Look(active: false) })
            Assert.All(ExplorerCorner.Draw(look), p => Assert.NotEqual(0u, p >> 24));
    }

    [Fact]
    public void The_glass_beside_the_address_row_has_its_tint_and_the_rest_has_none()
    {
        CornerLook look = Look() with { BandTop = 60, BandBottom = 75, Middle = 30 };
        uint[] all = ExplorerCorner.Draw(look);
        Assert.Equal(1u, all[2] >> 24);
        Assert.Equal(1u, all[59 * look.Width + 2] >> 24);
        Assert.Equal(all[74 * look.Width + 2], all[60 * look.Width + 2]);
        Assert.True(all[60 * look.Width + 2] >> 24 > 90);
    }

    [Fact]
    public void Beside_the_toolbar_the_corner_looks_like_the_left_column()
    {
        CornerLook look = Look() with { Height = 147, BandTop = 0, BandBottom = 72, Middle = 36 };
        uint[] all = ExplorerCorner.Draw(look);
        Assert.Equal(0x731A1A1Au, all[71 * look.Width + 2]);
        Assert.Equal(0x1F1F1F1Fu, all[72 * look.Width + 2]); // white at 12 %
        Assert.Equal(0x1F1F1F1Fu, all[146 * look.Width + 2]);
    }

    [Fact]
    public void The_inward_sign_has_as_much_ink_as_the_outward_one()
    {
        double Ink(CornerLook look)
        {
            uint[] all = ExplorerCorner.Draw(look), plain = ExplorerCorner.Draw(look with { Over = -1 });
            return Enumerable.Range(0, all.Length).Sum(i => (double)(plain[i] >> 8 & 255) - (all[i] >> 8 & 255));
        }
        double Green(bool full) => Ink(Look(6, over: 2, full: full));
        Assert.InRange(Green(true) / Green(false), 0.7, 0.9);
    }

    [Fact]
    public void Each_button_has_its_ring_at_the_very_edge()
    {
        // as in the picture the user sent, measured where the ring is
        CornerLook look = Look();
        uint[] all = ExplorerCorner.Draw(look);
        (int, int, int)[] wanted = [(243, 53, 57), (237, 180, 2), (8, 179, 50)];
        for (int i = 0; i < 3; i++)
        {
            var (cx, cy) = ExplorerCorner.Centre(look, i);
            var ring = (from y in Enumerable.Range((int)cy - 11, 23) from x in Enumerable.Range((int)cx - 11, 23)
                        let away = Math.Sqrt(Math.Pow(x + 0.5 - cx, 2) + Math.Pow(y + 0.5 - cy, 2)) / look.Scale
                        where away is >= 6.5 and <= 6.8
                        select all[y * look.Width + x]).ToArray();
            double Mean(int shift) => ring.Average(p => (p >> shift & 255) + 60 * (1 - (p >> 24) / 255.0));
            Assert.InRange(Mean(16), wanted[i].Item1 - 12, wanted[i].Item1 + 12);
            Assert.InRange(Mean(8), wanted[i].Item2 - 12, wanted[i].Item2 + 12);
            Assert.InRange(Mean(0), wanted[i].Item3 - 12, wanted[i].Item3 + 12);
        }
    }

    [Theory, MemberData(nameof(AllScales))]
    public void Every_place_between_the_buttons_belongs_to_one_of_them(double scale)
    {
        CornerLook look = Look(scale);
        var (first, y) = ExplorerCorner.Centre(look, 0);
        var (last, _) = ExplorerCorner.Centre(look, 2);
        for (int i = 0; i < 3; i++) Assert.Equal(i, ExplorerCorner.At(look, (int)ExplorerCorner.Centre(look, i).X, (int)y));
        for (int x = (int)(first - 7 * scale); x <= last + 7 * scale; x++) Assert.InRange(ExplorerCorner.At(look, x, (int)y), 0, 2);
        Assert.Equal(-1, ExplorerCorner.At(look, 1, (int)y));
        Assert.Equal(-1, ExplorerCorner.At(look, (int)(last + 14 * scale), (int)y));
        Assert.Equal(-1, ExplorerCorner.At(look, (int)first, (int)(y + 17 * scale)));
    }

    [Fact]
    public void The_three_dots_are_at_the_right_end_when_there_is_room()
    {
        CornerLook look = Look();
        var (x, y) = ExplorerCorner.Centre(look, 3);
        Assert.Equal(3, ExplorerCorner.At(look, (int)x, (int)y));
        Assert.Equal(-1, ExplorerCorner.At(look with { Dots = false }, (int)x, (int)y));
        Assert.True(ExplorerCorner.Draw(look)[(int)y * look.Width + (int)x] >> 24 > 200);
        Assert.InRange(ExplorerCorner.Draw(look with { Dots = false })[(int)y * look.Width + (int)x] >> 24, 1u, 130u);
    }

    [Fact]
    public void The_dots_get_a_ground_under_the_pointer()
    {
        var (x, y) = ExplorerCorner.Centre(Look(), 3);
        int at = ((int)y - 12) * Look().Width + (int)x;
        uint rest = ExplorerCorner.Draw(Look())[at], over = ExplorerCorner.Draw(Look(over: 3))[at], held = ExplorerCorner.Draw(Look(over: 3, pressed: 3))[at];
        Assert.True((rest >> 24) < (over >> 24) && (over >> 24) < (held >> 24));
    }

    [Fact]
    public void A_corner_that_is_too_small_is_drawn_without_an_error()
    {
        foreach ((int w, int h) in new[] { (1, 1), (10, 200), (200, 5), (60, 40) })
            Assert.Equal(w * h, ExplorerCorner.Draw(Look() with { Width = w, Height = h, Middle = 39, BandTop = 3, BandBottom = 75 }).Length);
    }
}

/// <summary>Where the rows of an Explorer window go, measured at 150 % on the approved photos.</summary>
public class ExplorerPlanTests
{
    [Fact]
    public void One_folder_has_one_row_beside_the_left_column()
    {
        ExplorerPlan plan = ExplorerPlan.Folded(1.5, tabs: false, toolbar: false, column: 240);
        Assert.Equal((57, 129), (plan.CutFrom, plan.CutTo));
        Assert.Equal((240, -54), (plan.RowsLeft, plan.RowsTop));
        Assert.Equal(75, plan.PageTop);
        Assert.Equal((3, 75), (plan.BandTop, plan.BandBottom));
        Assert.Equal(39, plan.Middle);
        Assert.True(plan.Dots);
    }

    [Fact]
    public void Between_the_parts_of_the_page_are_the_strips_that_change_their_width()
    {
        // the files, the left column and the preview, as Explorer gives them
        List<Native.RECT> strips = ExplorerPlan.Strips([At(239, 0, 1159, 955), At(0, 0, 233, 955), At(1164, 40, 1575, 940)], 18);
        Assert.Equal([(233, 0, 239, 955), (1159, 40, 1164, 940)], strips.Select(s => (s.Left, s.Top, s.Right, s.Bottom)));
    }

    [Fact]
    public void Parts_that_touch_or_lie_over_each_other_or_far_apart_have_no_strip_between_them()
    {
        Assert.Empty(ExplorerPlan.Strips([At(0, 0, 233, 955), At(233, 0, 1159, 955)], 18));
        Assert.Empty(ExplorerPlan.Strips([At(0, 0, 233, 955), At(200, 0, 1159, 955)], 18));
        Assert.Empty(ExplorerPlan.Strips([At(0, 0, 233, 955), At(252, 0, 1159, 955)], 18));
        Assert.Empty(ExplorerPlan.Strips([At(0, 0, 233, 100), At(239, 100, 1159, 955)], 18)); // one below the other
        Assert.Empty(ExplorerPlan.Strips([At(0, 0, 233, 955)], 18));
        Assert.Empty(ExplorerPlan.Strips([], 18));
    }

    static Native.RECT At(int left, int top, int right, int bottom) => new() { Left = left, Top = top, Right = right, Bottom = bottom };

    [Fact]
    public void Two_folders_bring_the_tabs_back()
    {
        ExplorerPlan plan = ExplorerPlan.Folded(1.5, tabs: true, toolbar: false, column: 240);
        Assert.Equal((0, 129), (plan.CutFrom, plan.CutTo));
        Assert.Equal((240, 3), (plan.RowsLeft, plan.RowsTop));
        Assert.Equal(132, plan.PageTop);
        Assert.Equal((60, 132), (plan.BandTop, plan.BandBottom));
        Assert.Equal(36, plan.Middle); // the height of the text on the tabs
    }

    [Fact]
    public void The_toolbar_of_Windows_stands_below_the_address()
    {
        ExplorerPlan one = ExplorerPlan.Folded(1.5, tabs: false, toolbar: true, column: 240), two = ExplorerPlan.Folded(1.5, tabs: true, toolbar: true, column: 240);
        Assert.Equal((57, 201, 147), (one.CutFrom, one.CutTo, one.PageTop));
        Assert.Equal((0, 201, 204), (two.CutFrom, two.CutTo, two.PageTop));
        Assert.Equal((3, 75), (one.BandTop, one.BandBottom)); // the tint is that of the address row only
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(179)]
    public void Without_a_left_column_there_is_still_room_for_the_buttons_and_the_menu(int column)
    {
        ExplorerPlan plan = ExplorerPlan.Folded(1.5, tabs: false, toolbar: false, column);
        Assert.Equal(180, plan.RowsLeft);
        Assert.True(plan.Dots);
    }

    [Theory]
    [InlineData(false, 39)]
    [InlineData(true, 36)]
    public void While_it_is_resized_the_buttons_stay_and_Explorer_arranges_the_rest(bool tabs, int middle)
    {
        ExplorerPlan plan = ExplorerPlan.Resizing(1.5, tabs, toolbar: false);
        Assert.Equal((57, 129), (plan.CutFrom, plan.CutTo)); // the first tab would lie under the buttons
        Assert.Equal((0, 3), (plan.RowsLeft, plan.RowsTop)); // where Explorer puts them itself
        Assert.Equal(204, plan.PageTop);
        Assert.Equal(middle, plan.Middle);
        Assert.Equal(ExplorerPlan.Folded(1.5, tabs, toolbar: false, column: 240).Middle, plan.Middle);
        Assert.Equal((123, 60), (plan.CornerWidth, plan.CornerHeight)); // above the address, which has the whole width
        Assert.False(plan.Dots);
    }

    [Fact]
    public void The_toolbar_stays_while_it_is_resized() => Assert.Equal((57, 201), (ExplorerPlan.Resizing(1.5, tabs: false, toolbar: true).CutFrom, ExplorerPlan.Resizing(1.5, tabs: false, toolbar: true).CutTo));

    [Fact]
    public void In_the_whole_screen_the_rows_begin_below_the_Menu_Bar()
    {
        // the first 11 pixels of a maximised window lie outside the place Windows gives it
        ExplorerPlan one = ExplorerPlan.Folded(1.5, tabs: false, toolbar: false, column: 240, hidden: 11), two = ExplorerPlan.Folded(1.5, tabs: true, toolbar: false, column: 240, hidden: 11);
        Assert.Equal((11 - 57, 11 + 36, 11 + 72), (one.RowsTop, one.Middle, one.PageTop));
        Assert.Equal((11, 11 + 33, 11 + 129), (two.RowsTop, two.Middle, two.PageTop));
        Assert.Equal((11, 11 + 72), (one.BandTop, one.BandBottom));
        Assert.Equal(11, one.Gap);
    }

    [Theory]
    [InlineData(1.0, 38, 86, 50)]
    [InlineData(1.25, 48, 108, 62)]
    [InlineData(1.75, 66, 150, 88)]
    [InlineData(2.0, 76, 172, 100)]
    [InlineData(3.0, 114, 258, 150)]
    public void The_rows_follow_the_scaling(double scale, int from, int to, int page)
    {
        ExplorerPlan plan = ExplorerPlan.Folded(scale, tabs: false, toolbar: false, column: 1000);
        Assert.Equal((from, to), (plan.CutFrom, plan.CutTo));
        Assert.Equal(page, plan.PageTop);
        Assert.Equal((int)Math.Round(134 * scale), ExplorerPlan.RowsHeight(scale));
    }

    [Theory]
    [InlineData(1.0, 134, true)]
    [InlineData(1.25, 167, true)]
    [InlineData(1.25, 169, true)]
    [InlineData(1.5, 204, true)]
    [InlineData(1.25, 120, false)]
    [InlineData(1.5, 250, false)]
    public void Rows_height_tolerates_minor_dpi_rounding(double scale, int actual, bool expected) =>
        Assert.Equal(expected, ExplorerPlan.MatchesRowsHeight(actual, scale));

    [Theory]
    [InlineData(true, true, true, true, false, ExplorerStyle.DarkGlass)]
    [InlineData(true, false, true, true, false, ExplorerStyle.DarkGlass)]
    [InlineData(true, true, false, true, false, ExplorerStyle.LightTranslucent)]
    [InlineData(true, false, false, true, false, ExplorerStyle.None)]
    [InlineData(false, true, false, true, false, ExplorerStyle.None)]
    [InlineData(true, true, false, false, false, ExplorerStyle.None)]
    [InlineData(true, true, true, true, true, ExplorerStyle.None)]
    public void ChooseStyle_picks_dark_glass_or_light_translucency_cleanly(
        bool glass, bool lightOption, bool windowsDark, bool transparency, bool highContrast, ExplorerStyle expected)
    {
        Assert.Equal(expected, ExplorerPlan.ChooseStyle(glass, lightOption, windowsDark, transparency, highContrast));
        Assert.InRange(ExplorerPlan.LightOpacity, (byte)200, (byte)245);
    }

    // ---- the menu behind the three dots ----

    [Theory]
    [InlineData(1, 256, 0)]
    [InlineData(1, 96, 1)]
    [InlineData(1, 48, 2)]
    [InlineData(1, 16, 3)]
    [InlineData(2, 16, 3)]
    [InlineData(3, 16, 4)]
    [InlineData(4, 16, 5)]
    [InlineData(6, 48, 6)]
    [InlineData(8, 32, 7)]
    [InlineData(1, 120, 1)] // sized with Ctrl and the wheel
    [InlineData(1, 180, 0)]
    [InlineData(5, 96, -1)] // thumbnails of old: none of the eight
    public void The_view_of_the_folder_is_one_of_eight(int mode, int size, int expected) => Assert.Equal(expected, FolderLook.ViewOf(mode, size));

    [Fact]
    public void Each_of_the_eight_views_is_recognised_again()
    {
        Assert.Equal(8, FolderLook.Views.Count);
        for (int i = 0; i < 8; i++) Assert.Equal(i, FolderLook.ViewOf(FolderLook.Views[i].Mode, FolderLook.Views[i].Size));
    }

    [Theory]
    [InlineData("prop:System.ItemNameDisplay;", 0, false)]
    [InlineData("prop:+System.Size;", 3, false)]
    [InlineData("prop:-System.DateModified;", 1, true)]
    [InlineData("prop:System.ItemTypeText;System.ItemNameDisplay;", 2, false)]
    [InlineData("prop:-System.Size;", 3, true)]
    [InlineData("prop:System.Music.Artist;", -1, false)]
    [InlineData("", -1, false)]
    public void The_order_of_the_folder_is_read_from_its_first_column(string columns, int expected, bool down) => Assert.Equal((expected, down), FolderLook.OrderOf(columns));

    [Fact]
    public void An_order_is_written_the_way_it_is_read()
    {
        for (int i = 0; i < FolderLook.Orders.Count; i++)
            foreach (bool down in new[] { false, true }) Assert.Equal((i, down), FolderLook.OrderOf(FolderLook.Columns(i, down)));
    }

    // ---- a scroll bar without its ground -----------------------------------------------------------

    [Fact]
    public void Only_the_handle_of_a_scroll_bar_is_left()
    {
        uint[] row = [0x171717, 0xFF171717, 0x161616, 0x959595, 0xFFC0C0C0];
        ExplorerCorner.WithoutGround(row, 0x171717);
        Assert.Equal([0u, 0u, 0u, 0xFF959595, 0xFFC0C0C0], row);
    }

    [Fact]
    public void A_handle_that_fades_in_is_half_see_through()
    {
        uint[] row = [0x565656]; // as Windows shows it on its ground halfway
        ExplorerCorner.WithoutGround(row, 0x171717);
        uint alpha = row[0] >> 24, colour = row[0] & 255;
        Assert.InRange(alpha, 126u, 129u);
        Assert.InRange(colour + (255 - alpha) * 0x17 / 255.0, 0x55, 0x57); // laid on that ground it is the same again
    }

    [Fact]
    public void A_ground_as_bright_as_the_handle_is_no_reason_to_fail()
    {
        uint[] row = [0x959595, 0xFFFFFF];
        ExplorerCorner.WithoutGround(row, 0xFFFFFF);
        Assert.Equal([0u, 0u], row);
    }

    // ---- what a page allows ------------------------------------------------------------------------

    [Theory]
    [InlineData("::{F874310E-B6B7-47DC-BC84-B9E6B38F5903}", false, false, false)] // Home
    [InlineData("::{e88865ea-0e1c-4e20-9aa6-edcd0212c87c}", false, false, false)] // Gallery
    [InlineData("::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", false, true, false)] // This PC
    [InlineData("::{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}", false, true, false)] // Network
    [InlineData("::{645FF040-5081-101B-9F08-00AA002F954E}", false, true, true)] // Recycle Bin
    [InlineData("search-ms:displayname=Search%20Results&crumb=x", false, true, true)]
    [InlineData(@"\\NAS", false, true, true)]
    [InlineData(@"\\NAS\share", true, true, true)]
    [InlineData(@"D:\Foto", true, true, true)]
    [InlineData(@"D:\{F874310E-B6B7-47DC-BC84-B9E6B38F5903}", true, true, true)]
    [InlineData("", true, true, true)] // Explorer did not answer: nothing is kept from the user
    public void The_menu_offers_what_the_page_allows(string place, bool folder, bool view, bool order) => Assert.Equal((folder, view, order), FolderLook.Allows(place));
}

/// <summary>TryMe reads the places of Explorer's parts while Explorer moves its window on the screen.</summary>
public class PlaceInTests
{
    const int Popup = unchecked((int)0x80000000), Child = 0x40000000;
    const uint Quiet = 0x15; // SWP_NOSIZE | NOZORDER | NOACTIVATE

    /// <summary>A window that fills the screen jumps up at that moment. Read at two moments, the page seemed to be 156 pixels lower than it was, and so much of the files was painted black (23 Dec 2026).</summary>
    [Fact]
    public void A_part_keeps_its_place_while_its_window_jumps()
    {
        IntPtr window = 0, page = 0, files = 0;
        bool stop = false;
        using var ready = new ManualResetEventSlim();
        var owner = new Thread(() =>
        {
            window = CreateWindowExW(0, "Static", "", Popup, 480, 190, 1600, 1080, 0, 0, 0, 0); // never shown
            for (int i = 0; i < 80; i++) page = CreateWindowExW(0, "Static", "", Child, 0, 204, 1578, 865, window, 0, 0, 0);
            files = CreateWindowExW(0, "Static", "", Child, 242, 41, 1336, 780, page, 0, 0, 0);
            ready.Set();
            while (!Volatile.Read(ref stop))
            {
                SetWindowPos(window, 0, -11, 34, 0, 0, Quiet);
                SetWindowPos(window, 0, 480, 190, 0, 0, Quiet);
            }
            DestroyWindow(window);
        }) { IsBackground = true };
        owner.Start();
        ready.Wait();
        var seen = new HashSet<(int, int, int, int)>();
        long until = Environment.TickCount64 + 700;
        while (Environment.TickCount64 < until)
            foreach (IntPtr part in new[] { page, files })
            {
                Native.RECT r = Native.PlaceIn(part, window);
                seen.Add((r.Left, r.Top, r.Width, r.Height));
            }
        Volatile.Write(ref stop, true);
        owner.Join();
        Assert.Equal([(0, 204, 1578, 865), (242, 245, 1336, 780)], seen.Order());
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr CreateWindowExW(int ex, string cls, string title, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);
}

/// <summary>The picture that stands in front of an Explorer window while Explorer arranges a changed tab.</summary>
public class StillTimesTests
{
    const long T = 1_000_000;

    [Fact]
    public void It_is_made_at_the_first_sign_and_again_only_after_something_was_pressed_or_moved()
    {
        var times = new StillTimes();
        Assert.True(times.Take(T, 7));
        Assert.True(times.Ready);
        Assert.False(times.Take(T + StillTimes.Again + 1, 7)); // the pointer rests on the tabs
        Assert.False(times.Take(T + StillTimes.Again - 1, 8)); // that soon it is still good
        Assert.True(times.Take(T + StillTimes.Again, 8));
        Assert.False(times.Take(T + StillTimes.Again + 1, 9));
    }

    [Fact]
    public void One_that_no_longer_fits_is_made_again_at_once()
    {
        var times = new StillTimes();
        times.Take(T, 7);
        times.Old();
        Assert.False(times.Ready);
        Assert.True(times.Take(T + 1, 7));
    }

    [Fact]
    public void Nobody_needs_it_any_more_some_time_after_the_last_sign()
    {
        var times = new StillTimes();
        Assert.False(times.GiveUp(T)); // there is none
        times.Take(T, 7);
        times.Take(T + 2000, 7); // the pointer is still on the tabs
        Assert.False(times.GiveUp(T + 2000 + StillTimes.Kept));
        Assert.True(times.GiveUp(T + 2001 + StillTimes.Kept));
        Assert.False(times.Ready);
        Assert.False(times.GiveUp(T + 9000)); // only once
    }

    [Fact]
    public void It_stands_until_Explorer_has_arranged_everything_and_all_is_back_in_its_place()
    {
        var times = new StillTimes();
        Assert.False(times.Waits(T));
        times.Take(T, 7);
        times.Show(T, true);
        Assert.True(times.Covers);
        Assert.True(times.Waits(T + StillTimes.Late - 1)); // whatever is moved before Explorer has done so is moved for nothing
        Assert.False(times.Take(T + 300, 8)); // it would be a picture of itself
        Assert.False(times.GiveUp(T + 9000));
        Assert.False(times.Done(T + 10, true)); // still as it was: Explorer has only begun
        Assert.False(times.Done(T + StillTimes.Late - 1, true));
        times.Own(T + 200);
        Assert.False(times.Waits(T + 200));
        Assert.False(times.Done(T + 210, false));
        Assert.False(times.Done(T + 300, true)); // from now on
        Assert.False(times.Done(T + 300 + StillTimes.Calm - 1, true));
        Assert.True(times.Done(T + 300 + StillTimes.Calm, true));
        times.Hide();
        Assert.False(times.Covers || times.Ready);
    }

    [Fact]
    public void What_moves_once_more_starts_the_calm_anew()
    {
        var times = new StillTimes();
        times.Show(T, true);
        times.Own(T + 50);
        Assert.False(times.Done(T + 100, true));
        Assert.False(times.Done(T + 100 + StillTimes.Calm, false));
        Assert.False(times.Done(T + 101 + StillTimes.Calm, true));
        Assert.True(times.Done(T + 101 + 2 * StillTimes.Calm, true));
    }

    [Fact]
    public void Explorer_that_arranges_nothing_after_all_is_not_waited_for_for_ever()
    {
        var times = new StillTimes();
        times.Show(T, true);
        Assert.False(times.Done(T + 10, true));
        Assert.True(times.Waits(T + StillTimes.Late - 1));
        Assert.False(times.Waits(T + StillTimes.Late)); // now everything is moved without it
        Assert.False(times.Done(T + StillTimes.Late, false));
        Assert.False(times.Done(T + StillTimes.Late + 50, true));
        Assert.True(times.Done(T + StillTimes.Late + 50 + StillTimes.Calm, true));
    }

    [Fact]
    public void If_nothing_can_tell_when_Explorer_is_done_it_is_waited_for_as_long_as_it_has_ever_taken()
    {
        var times = new StillTimes();
        times.Show(T, true, blind: true);
        Assert.True(times.Waits(T + StillTimes.Blind - 1));
        Assert.False(times.Waits(T + StillTimes.Blind));
        times.Show(T + 300, true); // the next one can tell again
        Assert.True(times.Waits(T + 300 + StillTimes.Late - 1));
    }

    [Fact]
    public void After_a_first_sign_only_the_picture_goes_soon_if_Explorer_moves_nothing()
    {
        var times = new StillTimes();
        times.Show(T, false);
        Assert.True(times.Waits(T + StillTimes.Nothing - 1));
        Assert.False(times.Waits(T + StillTimes.Nothing));
        Assert.False(times.Done(T + StillTimes.Nothing / 2, true));
        Assert.False(times.Done(T + StillTimes.Nothing - 1, true));
        Assert.True(times.Done(T + StillTimes.Nothing, true));
    }

    [Fact]
    public void Once_it_is_sure_that_a_tab_has_changed_another_first_sign_does_not_shorten_it()
    {
        var times = new StillTimes();
        times.Show(T, false);
        times.Show(T + 10, true);
        times.Show(T + 20, false);
        Assert.True(times.Waits(T + 20 + StillTimes.Nothing));
        Assert.False(times.Done(T + 20 + StillTimes.Nothing, true));
        times.Hide();
        times.Show(T + 5000, false); // the next one starts from the beginning
        Assert.False(times.Waits(T + 5000 + StillTimes.Nothing));
    }

    [Fact]
    public void The_first_sign_of_the_next_tab_keeps_the_picture_that_was_about_to_go()
    {
        var times = new StillTimes();
        times.Show(T, true);
        times.Own(T + 190);
        Assert.False(times.Done(T + 190, true));
        times.Show(T + 195, false);
        Assert.False(times.Done(T + 195 + StillTimes.Calm, true));
        Assert.False(times.Done(T + 195 + StillTimes.Nothing - 1, true));
        Assert.True(times.Done(T + 195 + StillTimes.Nothing, true)); // it was none
    }

    [Fact]
    public void A_sign_that_comes_while_Explorer_is_busy_counts_from_when_it_is_done()
    {
        var times = new StillTimes();
        times.Show(T, true);
        times.Show(T + 115, false); // the next key; Explorer only comes to it when everything is arranged for the tab before
        times.Own(T + 130);
        Assert.True(times.Waits(T + 130 + StillTimes.Nothing - 1));
        Assert.False(times.Done(T + 130, true));
        Assert.False(times.Done(T + 130 + StillTimes.Calm, true));
        times.Show(T + 150, true); // here it is
        Assert.True(times.Waits(T + 150 + StillTimes.Late - 1));
        times.Own(T + 280);
        Assert.False(times.Waits(T + 281)); // no other key since
    }

    [Fact]
    public void And_if_that_sign_was_none_it_goes_a_little_later()
    {
        var times = new StillTimes();
        times.Show(T, true);
        times.Show(T + 115, false);
        times.Own(T + 130);
        Assert.False(times.Done(T + 131, true));
        Assert.False(times.Done(T + 130 + StillTimes.Nothing - 1, true));
        Assert.True(times.Done(T + 130 + StillTimes.Nothing, true));
    }

    [Fact]
    public void Another_tab_in_the_meantime_is_waited_for_too_but_never_for_longer_than_the_longest_time()
    {
        var times = new StillTimes();
        times.Show(T, true);
        times.Own(T + 90);
        Assert.False(times.Done(T + 100, true));
        times.Show(T + 120, true);
        Assert.False(times.Done(T + 150, true)); // Explorer's answer to the second one is still to come
        times.Own(T + 140);
        Assert.False(times.Done(T + 120 + StillTimes.Enough - 1, false));
        Assert.True(times.Done(T + 120 + StillTimes.Enough, false));
        long now = T;
        times.Hide();
        for (; now <= T + StillTimes.Longest; now += 100) times.Show(now, true); // gone through all of them
        Assert.False(times.Done(T + StillTimes.Longest - 1, true));
        Assert.True(times.Done(T + StillTimes.Longest, true));
    }
}
