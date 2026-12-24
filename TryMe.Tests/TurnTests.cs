using TryMe;
using Xunit;

public class TurnTests
{
    static readonly string[] Three = ["ae86.mp4", "train.mp4", "ocean.mp4"];
    static bool All(string _) => true;

    [Fact]
    public void The_first_start_shows_the_first_video()
    {
        var turn = WallpaperTurn.New.Started("boot 1", Three, change: true, All);
        Assert.Equal("ae86.mp4", turn.Video);
        Assert.Equal("boot 1", turn.Session);
    }

    [Fact]
    public void Every_new_start_of_the_PC_brings_the_next_one_and_after_the_last_the_first()
    {
        var turn = WallpaperTurn.New;
        var seen = new List<string?>();
        for (int boot = 1; boot <= 5; boot++) seen.Add((turn = turn.Started($"boot {boot}", Three, true, All)).Video);
        Assert.Equal(["ae86.mp4", "train.mp4", "ocean.mp4", "ae86.mp4", "train.mp4"], seen);
    }

    [Fact]
    public void Starting_the_program_again_without_a_new_start_of_the_PC_keeps_the_video()
    {
        var turn = new WallpaperTurn("train.mp4", "boot 1");
        Assert.Same(turn, turn.Started("boot 1", Three, true, All));
    }

    [Fact]
    public void Sleep_brings_the_next_one()
    {
        var turn = new WallpaperTurn("train.mp4", "boot 1").Slept(Three, true, All);
        Assert.Equal(new WallpaperTurn("ocean.mp4", "boot 1"), turn);
        Assert.Equal("ae86.mp4", turn.Slept(Three, true, All).Video);
    }

    [Fact]
    public void Switched_off_the_same_video_goes_on_for_ever()
    {
        var turn = new WallpaperTurn("train.mp4", "boot 1");
        Assert.Equal("train.mp4", turn.Slept(Three, false, All).Video);
        Assert.Equal(new WallpaperTurn("train.mp4", "boot 2"), turn.Started("boot 2", Three, false, All));
    }

    [Fact]
    public void His_own_wallpaper_is_never_replaced()
    {
        var own = new WallpaperTurn(null, "boot 1");
        Assert.Null(own.Slept(Three, true, All).Video);
        Assert.Null(own.Started("boot 2", Three, true, All).Video);
    }

    [Fact]
    public void A_missing_file_is_passed_over()
    {
        static bool NoTrain(string v) => v != "train.mp4";
        Assert.Equal("ocean.mp4", new WallpaperTurn("ae86.mp4", "b").Slept(Three, true, NoTrain).Video);
        // The video that is on has gone: the next one that exists, even when changing is off.
        Assert.Equal("ocean.mp4", new WallpaperTurn("train.mp4", "b").Started("b", Three, false, NoTrain).Video);
    }

    [Fact]
    public void Without_any_file_there_is_no_video_and_the_choice_is_kept_for_later()
    {
        var turn = new WallpaperTurn("train.mp4", "b").Started("c", Three, true, _ => false);
        Assert.Equal("train.mp4", turn.Video);
    }

    [Fact]
    public void A_video_that_left_the_list_counts_as_before_the_first()
    {
        Assert.Equal("ae86.mp4", new WallpaperTurn("old.mp4", "b").Slept(Three, true, All).Video);
        Assert.Equal("ae86.mp4", new WallpaperTurn("old.mp4", "b").Started("b", Three, true, All).Video);
    }

    [Fact]
    public void One_sleep_counts_once_even_if_Windows_reports_only_half_of_it()
    {
        var sleep = new SleepWatch();
        Assert.True(sleep.Hear(4));        // going to sleep
        Assert.False(sleep.Hear(0x12));    // awake again
        Assert.False(sleep.Hear(7));       // awake because of the user
        Assert.True(sleep.Hear(4));        // the next night
        Assert.False(sleep.Hear(0x12));
        Assert.True(sleep.Hear(0x12));     // a sleep in an emergency has no first message
        Assert.False(sleep.Hear(0xA));     // plugged in or out is no sleep
    }
}
