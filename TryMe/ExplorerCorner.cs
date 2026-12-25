namespace TryMe;

/// <summary>What the free corner at the top left of a File Explorer window shows now, in pixels from its own top left.</summary>
/// <param name="Scale">Pixels per device-independent unit.</param>
/// <param name="Middle">The height in which the buttons stand.</param>
/// <param name="BandTop">Beside Explorer's address row the glass has the tint of that row, down to <paramref name="BandBottom"/>. Below, beside the toolbar, it looks like the left column.</param>
/// <param name="Dots">Whether the three dots of the menu are at the right end.</param>
/// <param name="Active">The window is the one in front.</param>
/// <param name="Full">The window fills the screen.</param>
/// <param name="Over">What the pointer is on: 0 to 2 a round button, 3 the dots, -1 only glass.</param>
/// <param name="Pressed">What the mouse button went down on, the same way.</param>
internal readonly record struct CornerLook(int Width, int Height, double Scale, int Middle, int BandTop, int BandBottom, bool Dots, bool Active, bool Full, int Over, int Pressed)
{
    // ---- in the windows of other programs (ButtonCover) ----

    /// <summary>The buttons stand at the right end, where such a window has its own, as far from the edge as in Explorer from the left one.</summary>
    public bool AtRight { get; init; }

    /// <summary>Only the red one is there.</summary>
    public bool Single { get; init; }

    /// <summary>The ones that do nothing in this window, as bits. They stay grey.</summary>
    public int Dead { get; init; }

    /// <summary>The title row is a light one, so what is grey has to be darker than it.</summary>
    public bool Light { get; init; }
}

/// <summary>
/// Draws that corner: close, minimise and full screen as three round buttons. They are plain; only the one under the
/// pointer has its sign. Each shape is a distance to its edge, so it is sharp at every scaling and there is nothing to
/// load. Pure logic, so it can be tested.
/// </summary>
internal static class ExplorerCorner
{
    // In units of 1/96 inch. The buttons are as large and as far apart as in the reference picture.
    const double Size = 14, Step = 23, First = 20, High = 30, DotsFromRight = 22, DotsSide = 32;
    static readonly uint[] Colours = [0xFF5C5F, 0xFAC800, 0x34C759], Rings = [0xFD3438, 0xF7BA00, 0x04B930];
    const float Ink = 0.52f, Held = 0.74f, Grey = 0.29f; // of the signs, of a pressed button, of the buttons of a window behind others
    public const uint Glass = 0x01000000; // hardly there, but it takes the mouse
    const uint Band = 0x731A1A1A, Column = 0x1F1F1F1F; // the tint of Explorer's address row; the light of its left column

    /// <summary>The middle of a round button (0 to 2) or of the dots (3).</summary>
    public static (float X, float Y) Centre(CornerLook look, int button)
    {
        // Whole pixels for an even diameter and half ones for an odd one, or the three would not have the same edge.
        float half = (int)Math.Round(Size * look.Scale) % 2 / 2f;
        double x = button == 3 ? look.Width - Math.Round(DotsFromRight * look.Scale)
            : look.AtRight ? look.Width - Math.Floor(First * look.Scale) - (look.Single ? 0 : 2 - button) * Math.Floor(Step * look.Scale)
            : Math.Floor((First + button * Step) * look.Scale);
        return ((float)x + half, look.Middle + half);
    }

    /// <summary>How much place the buttons take at the right end of a window.</summary>
    public static int RightWidth(bool single, double scale) =>
        (int)Math.Floor(First * scale) + (single ? 0 : 2 * (int)Math.Floor(Step * scale)) + (int)Math.Ceiling(Step / 2 * scale);

    /// <summary>What is at this place. The gaps between the round buttons belong to them, so that one sign follows the other at once.</summary>
    public static int At(CornerLook look, int x, int y)
    {
        if (look.AtRight)
        {
            // As high as the program's own buttons were, and the last one reaches the edge of the window.
            if (x < 0 || y < 0 || x >= look.Width || y >= look.Height) return -1;
            double left = look.Width - RightWidth(look.Single, look.Scale), column = Math.Floor(Step * look.Scale);
            return x < left ? -1 : look.Single ? 0 : Math.Min(2, (int)((x - left) / column));
        }
        if (Math.Abs(y - look.Middle) > High / 2 * look.Scale) return -1;
        if (look.Dots && Math.Abs(x + 0.5 - Centre(look, 3).X) <= DotsSide / 2 * look.Scale) return 3;
        double place = (x + 0.5) / look.Scale - (First - Step / 2);
        return place >= 0 && place < 3 * Step ? (int)(place / Step) : -1;
    }

    /// <summary>The whole corner as premultiplied BGRA.</summary>
    public static uint[] Draw(CornerLook look)
    {
        var pixels = new uint[look.Width * look.Height];
        Array.Fill(pixels, Glass);
        int from = Math.Clamp(look.BandTop, 0, look.Height), to = Math.Clamp(look.BandBottom, from, look.Height);
        Array.Fill(pixels, Band, from * look.Width, (to - from) * look.Width);
        if (to > from) Array.Fill(pixels, Column, to * look.Width, (look.Height - to) * look.Width);

        bool near = look.Over is >= 0 and < 3 || look.Pressed is >= 0 and < 3; // then a window behind others has its colours, too
        int marked = look.Pressed is >= 0 and < 3 && look.Pressed != look.Over ? -1 : look.Over; // held and pulled off it, nothing would happen
        float scale = (float)look.Scale, radius = (int)Math.Round(Size * look.Scale) / 2f;
        for (int i = 0; i < (look.Single ? 1 : 3); i++)
        {
            int button = i;
            Around(Centre(look, i), radius + 1, (x, y) =>
            {
                float edge = MathF.Sqrt(x * x + y * y) - radius;
                if (!near && !look.Active || (look.Dead >> button & 1) != 0) return [(look.Light ? 0u : 0xFFFFFF, Grey * Cover(edge))];
                float light = look.Pressed == button && marked == button ? Held : 1;
                float sign = marked == button ? Cover(Sign(button, look.Full, x / scale, y / scale) * scale) : 0;
                return [(Darker(Rings[button], light), Cover(edge)), (Darker(Colours[button], light), Cover(edge + 1)), (0, Ink * sign)];
            });
        }
        if (look.Dots)
            Around(Centre(look, 3), (float)(DotsSide / 2 * look.Scale) + 1, (x, y) =>
            {
                float ground = look.Over != 3 ? 0 : look.Pressed == 3 ? 0.16f : 0.10f;
                float dot = Math.Min(Circle(x / scale, y / scale, 1.25f), Math.Min(Circle(x / scale - 5, y / scale, 1.25f), Circle(x / scale + 5, y / scale, 1.25f)));
                return [(0xFFFFFF, ground * Cover(Box(x / scale, y / scale, (float)DotsSide / 2, 4) * scale)), (0xFFFFFF, 0.92f * Cover(dot * scale))];
            });
        return pixels;

        // Lay these layers over every pixel around a place; the places the drawing gets are those of the pixels' middles.
        void Around((float X, float Y) middle, float reach, Func<float, float, (uint Colour, float Alpha)[]> layers)
        {
            for (int y = Math.Max(0, (int)(middle.Y - reach)); y < Math.Min(look.Height, middle.Y + reach); y++)
                for (int x = Math.Max(0, (int)(middle.X - reach)); x < Math.Min(look.Width, middle.X + reach); x++)
                    foreach (var (colour, alpha) in layers(x + 0.5f - middle.X, y + 0.5f - middle.Y))
                        if (alpha > 0) pixels[y * look.Width + x] = Over(pixels[y * look.Width + x], colour, alpha);
        }
    }

    // ---- the signs, in units from the middle of their button; negative inside -----------------------

    static float Sign(int button, bool full, float x, float y) => button switch
    {
        0 => Math.Min(Line(x, y, 2.5f, 2.5f), Line(x, y, 2.5f, -2.5f)),
        1 => Line(x, y, 2.85f, 0),
        _ when full => Math.Min(Inward(x, y), Inward(-x, -y)),
        _ => Math.Max(Box(x, y, 3.05f, 1.2f), 0.64f - MathF.Abs(x + y) / MathF.Sqrt(2)), // a square, cut from the lower left to the upper right
    };

    /// <summary>A stroke with round ends, through the middle, to (<paramref name="toX"/>, <paramref name="toY"/>) and as far to the other side.</summary>
    static float Line(float x, float y, float toX, float toY)
    {
        float along = Math.Clamp((x * toX + y * toY) / (toX * toX + toY * toY), -1, 1), dx = x - along * toX, dy = y - along * toY;
        return MathF.Sqrt(dx * dx + dy * dy) - 1.075f;
    }

    /// <summary>A triangle at the upper left whose right angle points to the middle, with sides of 4.6 and corners a little round.</summary>
    static float Inward(float x, float y)
    {
        const float Round = 0.4f, Near = -0.45f - Round, Far = -4.6f - 2 * 0.45f + Round * 1.41421f - Near;
        float edge = Math.Min(Side(x, y, Near, Near, Far, Near), Math.Min(Side(x, y, Near, Near, Near, Far), Side(x, y, Far, Near, Near, Far)));
        return (x < Near && y < Near && x + y > Far + Near ? -edge : edge) - Round;
    }

    /// <summary>How far it is to a straight line between two places.</summary>
    static float Side(float x, float y, float ax, float ay, float bx, float by)
    {
        float dx = bx - ax, dy = by - ay, along = Math.Clamp(((x - ax) * dx + (y - ay) * dy) / (dx * dx + dy * dy), 0, 1);
        return MathF.Sqrt(MathF.Pow(x - ax - along * dx, 2) + MathF.Pow(y - ay - along * dy, 2));
    }

    static float Circle(float x, float y, float radius) => MathF.Sqrt(x * x + y * y) - radius;

    static float Box(float x, float y, float half, float round)
    {
        float dx = MathF.Abs(x) - half + round, dy = MathF.Abs(y) - half + round, ox = Math.Max(dx, 0), oy = Math.Max(dy, 0);
        return MathF.Sqrt(ox * ox + oy * oy) + Math.Min(Math.Max(dx, dy), 0) - round;
    }

    // ---- pixels ---------------------------------------------------------------------------------------

    /// <summary>How much of a pixel lies inside an edge that is so many pixels away from its middle.</summary>
    static float Cover(float distance) => Math.Clamp(0.5f - distance, 0, 1);

    static uint Darker(uint rgb, float light) =>
        (uint)((rgb >> 16 & 255) * light) << 16 | (uint)((rgb >> 8 & 255) * light) << 8 | (uint)((rgb & 255) * light);

    static uint Over(uint below, uint rgb, float alpha)
    {
        uint Part(int shift, float colour) => (uint)Math.Clamp((below >> shift & 255) * (1 - alpha) + colour * alpha + 0.5f, 0, 255) << shift;
        return Part(24, 255) | Part(16, rgb >> 16 & 255) | Part(8, rgb >> 8 & 255) | Part(0, rgb & 255);
    }

    /// <summary>
    /// Take the ground out of a picture of Explorer's scroll bar, so that only its handle and its arrows are left. A shade between the
    /// ground and the handle becomes half see-through: the handle fades in and out on the glass as it does on its ground.
    /// </summary>
    public static void WithoutGround(Span<uint> pixels, uint ground)
    {
        const int Handle = 0x95;
        int dark = (int)(ground >> 8 & 255);
        foreach (ref uint pixel in pixels)
        {
            int light = (int)(pixel >> 8 & 255), part = Math.Clamp((light - dark) * 255 / Math.Max(1, Handle - dark), 0, 255), shade = part == 255 ? light : Handle * part / 255;
            pixel = (uint)(part << 24 | shade << 16 | shade << 8 | shade);
        }
    }
}
