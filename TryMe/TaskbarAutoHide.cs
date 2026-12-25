namespace TryMe;

/// <summary>
/// Turns Windows taskbar auto-hide on only while the user wants it, and puts back exactly
/// what was there before. The first saved value is never overwritten, so enabling twice or
/// restarting after a crash still restores the user's own setting.
/// </summary>
public sealed class TaskbarAutoHide
{
    public const int AutoHideBit = 1;
    readonly Func<int> _get;
    readonly Action<int> _set;
    readonly Func<nint> _taskbar;

    /// <summary>Taskbar state from before our change; null when we hold no change.</summary>
    public int? Previous { get; private set; }

    /// <param name="taskbar">The window that hears <paramref name="set"/>, zero while there is none.</param>
    public TaskbarAutoHide(Func<int> get, Action<int> set, int? savedPrevious, Func<nint>? taskbar = null)
    {
        _get = get;
        _set = set;
        _taskbar = taskbar ?? (() => 1);
        Previous = savedPrevious;
    }

    public void Enable()
    {
        Previous ??= _get();
        _set(Previous.Value | AutoHideBit);
    }

    /// <summary>Forgets the old state only when a taskbar has heard it. Explorer may be gone, or go before it answers; then the next one gets it.</summary>
    public void Restore()
    {
        if (Previous is not int previous) return;
        nint there = _taskbar();
        if (there == 0) return;
        _set(previous);
        if (_taskbar() == there) Previous = null;
    }
}
