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
    readonly Func<bool> _there;

    /// <summary>Taskbar state from before our change; null when we hold no change.</summary>
    public int? Previous { get; private set; }

    public TaskbarAutoHide(Func<int> get, Action<int> set, int? savedPrevious, Func<bool>? there = null)
    {
        _get = get;
        _set = set;
        _there = there ?? (() => true);
        Previous = savedPrevious;
    }

    public void Enable()
    {
        Previous ??= _get();
        _set(Previous.Value | AutoHideBit);
    }

    /// <summary>While Explorer is gone nobody would hear it: then the value stays for the next time.</summary>
    public void Restore()
    {
        if (Previous is not int previous || !_there()) return;
        _set(previous);
        Previous = null;
    }
}
