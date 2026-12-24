namespace TryMe;

/// <summary>
/// A press on a Dock icon and the drag that may follow, kept apart from WPF so it can be tested.
/// Positions are screen positions in device-independent units, so the Dock window moving or
/// resizing under a held button (an app opening or closing) never counts as the user dragging.
/// A press whose release never reached the Dock ends by itself once the physical button is up.
/// </summary>
public sealed class DockPress<T> where T : class
{
    public const double DragDistance = 6, ReleaseGrace = 0.3;
    double _x, _y, _releasedFor;

    /// <summary>The icon being pressed, or null.</summary>
    public T? Item { get; private set; }
    public bool Dragging { get; private set; }

    public void Down(T item, double x, double y)
    {
        Item = item;
        Dragging = false;
        (_x, _y, _releasedFor) = (x, y, 0);
    }

    /// <summary>The cursor moved with the button held. True while the icon is being dragged.</summary>
    public bool Move(double x, double y, bool canDrag)
    {
        if (Item is null) return false;
        if (!Dragging)
        {
            if (!canDrag || Math.Sqrt((x - _x) * (x - _x) + (y - _y) * (y - _y)) <= DragDistance) return false;
            Dragging = true;
        }
        return true;
    }

    /// <summary>The button came up: the pressed icon and whether it was dragged. Clears the press.</summary>
    public (T? Item, bool Dragged) Up()
    {
        var result = (Item, Dragging);
        Clear();
        return result;
    }

    /// <summary>
    /// Once per animation frame. True when a press has outlived its button (released for longer
    /// than a queued release could take to arrive): the caller drops it.
    /// </summary>
    public bool Stale(bool buttonDown, double dt)
    {
        if (Item is null || buttonDown)
        {
            _releasedFor = 0;
            return false;
        }
        _releasedFor += dt;
        return _releasedFor > ReleaseGrace;
    }

    public void Clear()
    {
        Item = null;
        Dragging = false;
        _releasedFor = 0;
    }
}
