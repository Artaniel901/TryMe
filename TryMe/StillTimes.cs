namespace TryMe;

/// <summary>When the picture in front of an Explorer window is made, shown and taken away again, in milliseconds. It only counts, so it can be tested.</summary>
internal sealed class StillTimes
{
    /// <summary>After so long it is made anew, if something was pressed or moved since.</summary>
    public const int Again = 250;
    /// <summary>So long after the last sign that a tab may be changed, nobody needs it any more.</summary>
    public const int Kept = 3000;
    /// <summary>Everything has been in its place for so long when it goes: two pictures on the screen.</summary>
    public const int Calm = 12;
    /// <summary>If no tab has changed so long after a first sign, it was none.</summary>
    public const int Nothing = 100;
    /// <summary>Explorer has always arranged everything within 230 ms after a tab has changed. After so long it is not waited for any more.</summary>
    public const int Late = 400;
    /// <summary>The same if everything stands in Explorer's own places already, so that nothing will move and tell of it.</summary>
    public const int Blind = 240;
    /// <summary>So long after the last change of a tab it goes, whatever is still missing.</summary>
    public const int Enough = 1000;
    /// <summary>And it never stands longer than this, however many tabs are gone through.</summary>
    public const int Longest = 2500;

    long _wanted, _taken, _shown, _asked, _right;
    uint _input;
    bool _own, _sure, _next, _blind;

    /// <summary>There is a picture that shows the window as it is.</summary>
    public bool Ready => _taken != 0;

    /// <summary>It stands in front of the window.</summary>
    public bool Covers => _shown != 0;

    /// <summary>A tab may be changed any moment; tells whether a picture has to be made now.</summary>
    public bool Take(long now, uint input)
    {
        _wanted = now;
        if (Covers || Ready && (input == _input || now - _taken < Again)) return false;
        (_taken, _input) = (now, input);
        return true;
    }

    public void Old() => _taken = 0;

    public bool GiveUp(long now)
    {
        if (!Ready || Covers || now - _wanted <= Kept) return false;
        Old();
        return true;
    }

    /// <param name="sure">It is a tab, and not only a sign that it may be one. Then Explorer will arrange everything.</param>
    /// <param name="blind">Nobody will be able to tell when it has done so.</param>
    public void Show(long now, bool sure, bool blind = false)
    {
        _next = Covers && !sure && _sure && !_own;
        if (_next) return; // Explorer only comes to this one when it is done with the tab before
        if (!Covers) _shown = now;
        (_sure, _asked, _right, _own, _blind) = (sure, now, 0, false, blind);
    }

    /// <summary>Explorer has arranged everything in its own way.</summary>
    public void Own(long now)
    {
        _own = true;
        if (_next) Show(now, false);
    }

    /// <summary>Explorer has not arranged anything yet. What is moved before would only be moved back, and keep it busy.</summary>
    public bool Waits(long now) => Covers && !_own && now - _asked < (!_sure ? Nothing : _blind ? Blind : Late);

    public bool Done(long now, bool right)
    {
        if (!right) _right = 0;
        else if (_right == 0) _right = now;
        return now - _shown >= Longest || now - _asked >= Enough || right && now - _right >= Calm && !Waits(now);
    }

    public void Hide() => (_shown, _taken, _next) = (0, 0, false);
}
