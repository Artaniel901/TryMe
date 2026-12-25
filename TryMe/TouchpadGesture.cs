namespace TryMe;

/// <summary>MacBook-style 3-finger swipe directions detected from a Precision Touchpad.</summary>
public enum SwipeKind { None, Next, Prev, Up, Down }

/// <summary>
/// Recognizes intentional 3-finger swipes from normalized [0..1] touchpad contact centroids while
/// ignoring 2-finger scrolling, 3-finger taps, diagonal noise, and 4-finger desktop swipes.
/// </summary>
public sealed class TouchpadGesture
{
    const long IdleResetMs = 180;
    const long MinHoldMs = 30;
    const double HorizontalThreshold = 0.085;
    const double VerticalThreshold = 0.13;
    const double AxisRatio = 1.4;
    const double TwoFingerScrollLimit = 0.04;

    long _lastMs = -1, _threeStartMs = -1;
    bool _trackingTwo, _trackingThree, _locked, _fired;
    double _twoX, _twoY, _threeX, _threeY;

    public void Reset()
    {
        _trackingTwo = _trackingThree = _locked = _fired = false;
        _threeStartMs = -1;
    }

    public SwipeKind Update(int contacts, double x, double y, long timeMs)
    {
        if (_lastMs >= 0 && timeMs - _lastMs > IdleResetMs) Reset();
        _lastMs = timeMs;

        if (contacts <= 0)
        {
            Reset();
            return SwipeKind.None;
        }
        if (contacts >= 4)
        {
            _locked = true;
            _trackingThree = false;
            return SwipeKind.None;
        }
        if (_locked || _fired) return SwipeKind.None;

        if (contacts == 2)
        {
            if (_trackingThree)
            {
                _trackingThree = false;
                return SwipeKind.None;
            }
            if (!_trackingTwo) (_trackingTwo, _twoX, _twoY) = (true, x, y);
            else if (Math.Abs(x - _twoX) > TwoFingerScrollLimit || Math.Abs(y - _twoY) > TwoFingerScrollLimit) _locked = true;
            return SwipeKind.None;
        }

        if (contacts == 3)
        {
            _trackingTwo = false;
            if (!_trackingThree)
            {
                (_trackingThree, _threeStartMs, _threeX, _threeY) = (true, timeMs, x, y);
                return SwipeKind.None;
            }
            if (timeMs - _threeStartMs < MinHoldMs) return SwipeKind.None;

            double dx = x - _threeX, dy = y - _threeY;
            double adx = Math.Abs(dx), ady = Math.Abs(dy);
            if (adx >= HorizontalThreshold && adx >= ady * AxisRatio)
            {
                _fired = true;
                return dx < 0 ? SwipeKind.Next : SwipeKind.Prev;
            }
            if (ady >= VerticalThreshold && ady >= adx * AxisRatio)
            {
                _fired = true;
                return dy < 0 ? SwipeKind.Up : SwipeKind.Down;
            }
            return SwipeKind.None;
        }

        _trackingTwo = false;
        _trackingThree = false;
        return SwipeKind.None;
    }
}
