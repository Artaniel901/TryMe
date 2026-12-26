namespace TryMe;

/// <summary>MacBook-style multi-finger touchpad gestures detected from a Precision Touchpad.</summary>
public enum SwipeKind { None, Next, Prev, Up, Down, Pinch, Spread }

/// <summary>
/// Recognizes intentional 3-finger swipes and 4/5-finger pinch/spread gestures from normalized [0..1]
/// touchpad contact centroids and mean finger spread, while ignoring 2-finger scrolling, 3-finger taps,
/// diagonal noise, and 4-finger horizontal desktop swipes.
/// </summary>
public sealed class TouchpadGesture
{
    const long IdleResetMs = 180;
    const long MinHoldMs = 30;
    const long MinPinchHoldMs = 45;
    const double HorizontalThreshold = 0.085;
    const double VerticalThreshold = 0.13;
    const double AxisRatio = 1.4;
    const double TwoFingerScrollLimit = 0.04;
    const double MinStartSpread = 0.06;
    const double MaxPinchCentroidDrift = 0.06;
    const double PinchRatio = 0.72, SpreadRatio = 1.32, MinSpreadDelta = 0.035;

    long _lastMs = -1, _threeStartMs = -1, _fourStartMs = -1;
    bool _trackingTwo, _trackingThree, _trackingFour, _locked, _fired, _pinchFired;
    double _twoX, _twoY, _threeX, _threeY, _fourX, _fourY, _fourSpread;

    public void Reset()
    {
        _trackingTwo = _trackingThree = _trackingFour = _locked = _fired = _pinchFired = false;
        _threeStartMs = _fourStartMs = -1;
    }

    public SwipeKind Update(int contacts, double x, double y, long timeMs) => Update(contacts, x, y, 0, timeMs);

    public SwipeKind Update(int contacts, double x, double y, double spread, long timeMs)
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
            // Lock 3-finger swipes for the rest of this touch so 4->3 lift-off never misfires.
            _locked = true;
            _trackingThree = false;
            if (_pinchFired || spread <= 0) return SwipeKind.None;

            if (!_trackingFour)
            {
                (_trackingFour, _fourStartMs, _fourX, _fourY, _fourSpread) = (true, timeMs, x, y, spread);
                return SwipeKind.None;
            }
            if (timeMs - _fourStartMs < MinPinchHoldMs || _fourSpread < MinStartSpread) return SwipeKind.None;
            // Centroid moved too far: this is a 4-finger desktop swipe, not an in-place pinch/spread.
            if (double.Hypot(x - _fourX, y - _fourY) > MaxPinchCentroidDrift)
            {
                _pinchFired = true;
                return SwipeKind.None;
            }

            double delta = spread - _fourSpread;
            double ratio = spread / _fourSpread;
            if (ratio <= PinchRatio && delta <= -MinSpreadDelta)
            {
                _pinchFired = true;
                return SwipeKind.Pinch;
            }
            if (ratio >= SpreadRatio && delta >= MinSpreadDelta)
            {
                _pinchFired = true;
                return SwipeKind.Spread;
            }
            return SwipeKind.None;
        }

        _trackingFour = false;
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
