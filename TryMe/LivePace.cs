namespace TryMe;

/// <summary>What goes on around the moving layers.</summary>
/// <param name="FullScreen">A game, video or slide show has the whole screen.</param>
/// <param name="Covered">A maximised window hides the desktop.</param>
/// <param name="Away">The PC is locked or its screen is off.</param>
/// <param name="Still">The user switched "Motion" off.</param>
/// <param name="ClockCut">A window hides the upper part of the clock; see <see cref="LivePace.CutsClock"/>.</param>
public readonly record struct Surroundings(bool FullScreen, bool Covered, bool Away, bool OnBattery, bool BatterySaver, bool Still = false, bool ClockCut = false);

/// <summary>What the video wallpaper does now. Off = its process ends; its first picture stays on the desktop.</summary>
public enum VideoPace { Play, Hold, Off }

/// <summary>When the moving layers move.</summary>
public static class LivePace
{
    const double Patience = 20; // seconds behind a window before the video gives its memory back

    /// <summary>
    /// A maximised window, or one that Windows has put into a half or a quarter of the screen, ends above the Dock. Of a clock behind it
    /// only the lower part would show there. A window that just lies over the clock hides what it hides.
    /// </summary>
    /// <param name="clock">The writing of the clock.</param>
    /// <param name="floor">The lower edge of maximised windows; with their unseen border they reach a little further.</param>
    public static bool CutsClock(Box window, Box clock, int floor, int border) =>
        window.Left < clock.Right && window.Right > clock.Left && window.Top < clock.Top && window.Bottom >= floor && window.Bottom <= floor + border && floor < clock.Bottom;

    static bool Rest(Surroundings s) => s.Still || s.FullScreen || s.Away || s.BatterySaver || s.OnBattery;

    public static VideoPace Video(Surroundings s, double coveredFor) =>
        Rest(s) || s.Covered && coveredFor >= Patience ? VideoPace.Off : s.Covered ? VideoPace.Hold : VideoPace.Play;

    /// <summary>
    /// Pictures per second of the edge light; 0 = it stands still. It lies above the windows, so a
    /// maximised window does not stop it; silence does.
    /// </summary>
    public static int Edge(Surroundings s, bool sound) => Rest(s) || !sound ? 0 : 30;
}
