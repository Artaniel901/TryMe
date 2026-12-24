namespace TryMe;

/// <summary>
/// The light on the edge of the screen: a thin line with a soft glow inwards. Two brighter lobes
/// glide round the screen with the music, one turn in about nine seconds; in silence it stands
/// still. Drawn small (<see cref="EdgeMap"/>) and enlarged by Windows, so a frame costs next to nothing.
/// </summary>
internal sealed unsafe class EdgeLight : IDisposable
{
    readonly EdgeMap _map;
    readonly LiveSurface _surface;
    readonly float[] _ring = new float[EdgeMap.Turn], _tint = new float[3];
    const double ComesUp = 0.8; // seconds
    double _phase = 0.12, _music, _there;
    uint _colour;

    /// <param name="width">Screen size in device-independent units.</param>
    /// <param name="comesUp">It grows bright softly instead of standing there at once.</param>
    public EdgeLight(double width, double height, uint colour, bool comesUp)
    {
        _there = comesUp ? 0 : 1;
        _map = new EdgeMap(width, height);
        _surface = new LiveSurface(_map.Columns, _map.Rows);
        _colour = colour;
        for (int i = 0; i < 3; i++) _tint[i] = Part(colour, i);
    }

    static float Part(uint rgb, int i) => rgb >> 16 - 8 * i & 255;

    /// <summary>0xRRGGBB; a new colour melts into the old one.</summary>
    public uint Colour { set => _colour = value; }

    /// <summary>False while there is still something to show: it comes up, the last music dies away or the colour changes.</summary>
    public bool Settled => _there == 1 && _music == 0 && Math.Abs(_tint[0] - Part(_colour, 0)) + Math.Abs(_tint[1] - Part(_colour, 1)) + Math.Abs(_tint[2] - Part(_colour, 2)) < 1.5f;

    /// <summary>Only the band near the edge is shown, in four pieces that fit together.</summary>
    public void PutOn(Stage stage, int width, int height)
    {
        const int band = EdgeMap.Band + 1;
        int columns = _map.Columns - 2, rows = _map.Rows - 2;
        double kx = width / (double)columns, ky = height / (double)rows;
        void Piece(int x, int y, int w, int h) => stage.Add(_surface, x + 1, y + 1, w, h, x * kx, y * ky, w * kx, h * ky);
        Piece(0, 0, columns, band);
        Piece(0, rows - band, columns, band);
        Piece(0, band, band, rows - 2 * band);
        Piece(columns - band, band, band, rows - 2 * band);
    }

    /// <param name="levels">Loudness per band (0..1), bass first.</param>
    public void Draw(float seconds, ReadOnlySpan<float> levels, bool sound)
    {
        double energy = 0, beat = Math.Max(levels[0], levels[1]);
        foreach (float l in levels) energy += l / levels.Length;
        _music = sound ? Math.Min(1, _music + seconds * 4) : Math.Max(0, _music - seconds * 2);
        _phase = (_phase + seconds * 0.11 * _music) % 1;
        _there = Math.Min(1, _there + Math.Min(seconds, 0.05) / ComesUp); // a late frame is no jump
        float there = (float)(_there * (2 - _there));
        for (int i = 0; i < 3; i++) _tint[i] += (Part(_colour, i) - _tint[i]) * Math.Min(1, seconds * 6);
        if (Settled) for (int i = 0; i < 3; i++) _tint[i] = Part(_colour, i);
        EdgeMap.Light(_ring, _phase, _music, energy, beat);
        uint* p = _surface.Pixels;
        for (int n = 0; n < _map.At.Length; n++)
        {
            float a = Math.Min(1, _ring[_map.Direction[n]] * _map.Strength[n]) * there;
            p[_map.At[n]] = (uint)(a * 255 + 0.5f) << 24 | (uint)(_tint[0] * a) << 16 | (uint)(_tint[1] * a) << 8 | (uint)(_tint[2] * a);
        }
        _surface.Present();
    }

    public void Dispose() => _surface.Dispose();
}
