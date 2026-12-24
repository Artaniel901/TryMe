using TryMe;

namespace TryMe.Tests;

public class NightLightStateTests
{
    // The value as this PC stores it while Night light is on (time stamps only, nothing personal).
    static readonly byte[] On = Convert.FromHexString("434201000A0201002A06D1CEC2D7062A2B0E15434201001000D00A02C614F9FAC6B78AF4DBEE0100000000");
    const long Stamp = 1_794_156_369;

    [Fact]
    public void Reads_the_switch()
    {
        Assert.True(NightLightState.IsOn(On));
        Assert.False(NightLightState.IsOn(NightLightState.With(On, false, Stamp)!));
    }

    [Fact]
    public void Off_drops_the_mark_and_shortens_the_record()
    {
        byte[] off = NightLightState.With(On, false, Stamp)!;
        Assert.Equal("434201000A0201002A06D1CEC2D7062A2B0E1343420100D00A02C614F9FAC6B78AF4DBEE0100000000", Convert.ToHexString(off));
    }

    [Fact]
    public void Off_and_on_again_gives_back_every_byte() =>
        Assert.Equal(On, NightLightState.With(NightLightState.With(On, false, Stamp)!, true, Stamp));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Asking_for_what_it_already_is_only_changes_the_time(bool on)
    {
        byte[] start = NightLightState.With(On, on, Stamp)!, again = NightLightState.With(start, on, Stamp + 60)!;
        Assert.Equal(on, NightLightState.IsOn(again));
        Assert.Equal(start.Length, again.Length);
        Assert.Equal(start[15..], again[15..]);
        Assert.NotEqual(start[10..15], again[10..15]);
    }

    [Fact]
    public void The_new_time_can_be_read_back() => Assert.Equal(Stamp + 86_400, NightLightState.Time(NightLightState.With(On, false, Stamp + 86_400)!));

    [Theory]
    [InlineData("")]
    [InlineData("4342")]
    [InlineData("00000000000000000000000000000000000000000000000000")]
    [InlineData("434201000A0201002A06D1CEC2D7062A2B0EFF434201001000D00A02")]    // the length runs past the end
    [InlineData("434201000A0201002A06FFFFFFFFFFFFFFFFFFFFFFFF2A2B0E15")]        // a time that never ends
    public void A_record_of_another_shape_is_left_alone(string hex)
    {
        byte[] data = Convert.FromHexString(hex);
        Assert.Null(NightLightState.IsOn(data));
        Assert.Null(NightLightState.With(data, true, Stamp));
    }
}

public class MeterTests
{
    [Theory]
    [InlineData(500, 800, 200, 50)]   // 1000 in all, 500 of them idle
    [InlineData(1000, 1000, 0, 0)]
    [InlineData(0, 700, 300, 100)]
    public void Processor_load_is_the_part_that_was_not_idle(long idle, long kernel, long user, double expected) =>
        Assert.Equal(expected, Meters.Load(idle, kernel, user), 6);

    [Theory]
    [InlineData(0, 0, 0)]       // the same instant twice
    [InlineData(-5, 10, 10)]    // a clock that went back
    [InlineData(50, 10, 10)]    // more idle than time
    public void Odd_samples_stay_inside_the_scale(long idle, long kernel, long user) => Assert.InRange(Meters.Load(idle, kernel, user), 0, 100);
}

public class DownloadsTests
{
    static DownloadEntry E(string name, int minute, bool hidden = false) => new(@"D:\x\" + name, new DateTime(2026, 12, 22, 10, minute, 0, DateTimeKind.Utc), hidden);

    [Fact]
    public void Newest_first_without_half_downloads_and_hidden_files()
    {
        DownloadEntry[] all = [E("tua.pdf", 1), E("film.mp4.crdownload", 9), E("baru.zip", 8), E("desktop.ini", 7, hidden: true), E("tengah.png", 5), E("x.part", 6), E("y.TMP", 6)];
        Assert.Equal(new[] { "baru.zip", "tengah.png" }, Downloads.Newest(all, 2).Select(e => Path.GetFileName(e.Path)));
        Assert.Equal(3, Downloads.Newest(all, 10).Count);
    }

    [Fact]
    public void The_badge_counts_what_arrived_since_the_stack_was_last_open()
    {
        DownloadEntry[] all = [E("a.pdf", 1), E("b.pdf", 5), E("c.pdf", 6), E("d.pdf.crdownload", 7)];
        Assert.Equal(2, Downloads.Fresh(all, new DateTime(2026, 12, 22, 10, 2, 0, DateTimeKind.Utc)));
        Assert.Equal(0, Downloads.Fresh(all, new DateTime(2026, 12, 22, 11, 0, 0, DateTimeKind.Utc)));
    }
}

public class VolumeStepTests
{
    [Theory]
    [InlineData(0.50, +1, 0.52)]
    [InlineData(0.50, -1, 0.48)]
    [InlineData(0.99, +1, 1.00)]
    [InlineData(0.01, -1, 0.00)]
    [InlineData(0.513, +1, 0.54)]   // an odd level lands on the even steps Windows uses
    [InlineData(1.00, +1, 1.00)]
    [InlineData(0.00, -1, 0.00)]
    public void Moves_in_the_two_percent_steps_of_Windows(double level, int direction, double expected) =>
        Assert.Equal(expected, VolumeStep.Next(level, direction), 6);
}

public class LivePaceTests
{
    static readonly Surroundings Desk = default;

    // A screen of 2560 x 1600 at 150 %: maximised windows end at 1486, the clock stands from 1360 to 1567.
    [Theory]
    [InlineData(-11, 41, 2571, 1497, true)] // maximised
    [InlineData(1269, 52, 2571, 1497, true)] // in the right half
    [InlineData(1269, 758, 2571, 1497, true)] // in the lower right quarter
    [InlineData(-11, 52, 1291, 1497, false)] // in the left half
    [InlineData(1500, 700, 2500, 1430, false)] // lies over the clock, but nobody has set it there
    [InlineData(1500, 700, 2500, 1530, false)] // reaches over the Dock
    [InlineData(1269, 52, 2571, 769, false)] // in the upper right quarter
    [InlineData(0, 0, 2560, 1600, false)] // the whole screen
    public void A_window_that_ends_above_the_Dock_cuts_the_clock(int left, int top, int right, int bottom, bool cuts) =>
        Assert.Equal(cuts, LivePace.CutsClock(new Box(left, top, right, bottom), new Box(2020, 1360, 2494, 1567), 1486, 18));

    [Fact]
    public void A_clock_down_to_which_windows_reach_is_never_cut() => // the Dock hides by itself: they end at the edge of the screen
        Assert.False(LivePace.CutsClock(new Box(-11, 41, 2571, 1611), new Box(2020, 1360, 2494, 1567), 1600, 18));

    [Fact]
    public void The_video_plays_on_an_open_desktop() => Assert.Equal(VideoPace.Play, LivePace.Video(Desk, coveredFor: 0));

    [Theory, InlineData(0.0, VideoPace.Hold), InlineData(19.9, VideoPace.Hold), InlineData(20.0, VideoPace.Off), InlineData(3600.0, VideoPace.Off)]
    public void Behind_a_window_it_waits_a_little_and_then_gives_its_memory_back(double seconds, VideoPace expected) =>
        Assert.Equal(expected, LivePace.Video(Desk with { Covered = true }, seconds));

    public static TheoryData<Surroundings> Off => new() { Desk with { FullScreen = true }, Desk with { Away = true }, Desk with { BatterySaver = true }, Desk with { OnBattery = true } };

    [Theory, MemberData(nameof(Off))]
    public void A_game_a_lock_and_the_battery_end_it_at_once(Surroundings s)
    {
        Assert.Equal(VideoPace.Off, LivePace.Video(s, 0));
        Assert.Equal(VideoPace.Off, LivePace.Video(s with { Covered = true }, 0));
    }

    [Fact]
    public void The_edge_light_follows_sound_above_a_maximised_window_but_never_a_game()
    {
        Assert.True(LivePace.Edge(Desk with { Covered = true }, sound: true) > 0);
        Assert.Equal(0, LivePace.Edge(Desk, sound: false));
        Assert.Equal(0, LivePace.Edge(Desk with { FullScreen = true }, sound: true));
        Assert.Equal(0, LivePace.Edge(Desk with { Away = true }, sound: true));
    }
}
