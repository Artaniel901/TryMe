using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TryMe;

/// <summary>
/// TryMe's own desktop picture and mouse pointers, drawn in code (no Apple artwork is copied).
/// Files are written to %AppData%\TryMe\art and reused while they exist.
/// </summary>
internal static class Art
{
    public static readonly string Dir = Path.Combine(Settings.Dir, "art");

    // ---- desktop picture ----------------------------------------------------

    /// <summary>Layered soft dunes under a dusk sky, at the screen's pixel size; a darker set for dark mode.</summary>
    public static string Wallpaper(int width, int height, bool dark) => ThemeWallpaper(dark ? "dusk" : "dawn", width, height);

    /// <summary>Small preview thumbnail for one of the built-in procedural themes in ThemesPanel.</summary>
    public static string ThemeThumb(string id) => RenderTheme(id, 480, 270, Path.Combine(Dir, $"theme-{id}-thumb.png"));

    /// <summary>Full-resolution procedural wallpaper for a built-in theme (dusk, fjord, dawn).</summary>
    public static string ThemeWallpaper(string id, int width, int height)
    {
        width = Math.Clamp(width, 640, 7680);
        height = Math.Clamp(height, 480, 4320);
        return RenderTheme(id, width, height, Path.Combine(Dir, $"theme-{id}-{width}x{height}.png"));
    }

    static string RenderTheme(string id, int width, int height, string path)
    {
        if (File.Exists(path)) return path;
        Directory.CreateDirectory(Dir);

        (Color[] sky, Color glowRgb, byte glowAlpha, Point glowPos, Color[][] dunes, double phaseShift) = id switch
        {
            "fjord" => (
                new[] { Rgb(0x04, 0x10, 0x1C), Rgb(0x0B, 0x26, 0x38), Rgb(0x16, 0x45, 0x56) },
                Rgb(0x70, 0xF0, 0xEC), (byte)0x5C, new Point(0.36, 0.34),
                new[]
                {
                    new[] { Rgb(0x18, 0x5C, 0x6E), Rgb(0x0E, 0x38, 0x49) },
                    new[] { Rgb(0x12, 0x44, 0x58), Rgb(0x0A, 0x28, 0x3B) },
                    new[] { Rgb(0x0C, 0x30, 0x44), Rgb(0x06, 0x1A, 0x29) },
                    new[] { Rgb(0x06, 0x1A, 0x28), Rgb(0x03, 0x0C, 0x14) },
                }, 0.8),
            "dawn" => (
                new[] { Rgb(0x4E, 0x82, 0xE0), Rgb(0xA6, 0xB8, 0xF0), Rgb(0xF5, 0xD2, 0xC4) },
                Rgb(0xFF, 0xE6, 0xCE), (byte)0x98, new Point(0.66, 0.56),
                new[]
                {
                    new[] { Rgb(0xE8, 0xAC, 0xA8), Rgb(0xC6, 0x8B, 0xB8) },
                    new[] { Rgb(0x9C, 0x8D, 0xD6), Rgb(0x6D, 0x72, 0xC8) },
                    new[] { Rgb(0x4D, 0x6E, 0xC4), Rgb(0x32, 0x4E, 0xA2) },
                    new[] { Rgb(0x24, 0x3A, 0x7E), Rgb(0x16, 0x24, 0x54) },
                }, 2.0),
            _ => (
                new[] { Rgb(0x0E, 0x14, 0x2E), Rgb(0x24, 0x22, 0x55), Rgb(0x4A, 0x2F, 0x6B) },
                Rgb(0xFF, 0xD9, 0xB8), (byte)0x55, new Point(0.68, 0.62),
                new[]
                {
                    new[] { Rgb(0x5B, 0x3B, 0x8C), Rgb(0x30, 0x2A, 0x6A) },
                    new[] { Rgb(0x2E, 0x4C, 0x8E), Rgb(0x1A, 0x27, 0x55) },
                    new[] { Rgb(0x1B, 0x5E, 0x78), Rgb(0x0F, 0x2B, 0x45) },
                    new[] { Rgb(0x10, 0x1C, 0x3A), Rgb(0x08, 0x0D, 0x1E) },
                }, 0.0),
        };

        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            var bg = new LinearGradientBrush(new GradientStopCollection
            {
                new(sky[0], 0), new(sky[1], 0.55), new(sky[2], 1),
            }, new Point(0, 0), new Point(0, 1));
            dc.DrawRectangle(bg, null, new Rect(0, 0, width, height));
            var glow = new RadialGradientBrush(Color.FromArgb(glowAlpha, glowRgb.R, glowRgb.G, glowRgb.B), Color.FromArgb(0, glowRgb.R, glowRgb.G, glowRgb.B))
            {
                Center = glowPos, GradientOrigin = glowPos, RadiusX = 0.44, RadiusY = 0.52,
            };
            dc.DrawRectangle(glow, null, new Rect(0, 0, width, height));
            for (int i = 0; i < dunes.Length; i++)
            {
                double baseY = height * (0.50 + i * 0.12);
                double amp = height * (0.07 - i * 0.008);
                double phase = 1.3 + phaseShift + i * 2.1;
                var fill = new LinearGradientBrush(dunes[i][0], dunes[i][1], new Point(0, 0), new Point(0.3, 1));
                dc.DrawGeometry(fill, null, Dune(width, height, baseY, amp, phase, 1.1 + i * 0.35));
            }
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        string tmp = path + ".tmp";
        using (FileStream file = File.Create(tmp)) encoder.Save(file);
        File.Move(tmp, path, true);
        return path;
    }

    /// <summary>A smooth ridge: two sine waves summed, closed down to the bottom edge.</summary>
    static Geometry Dune(double w, double h, double baseY, double amp, double phase, double waves)
    {
        var geometry = new StreamGeometry();
        using (StreamGeometryContext g = geometry.Open())
        {
            g.BeginFigure(new Point(0, h), true, true);
            const int Steps = 96;
            var points = new List<Point>();
            for (int s = 0; s <= Steps; s++)
            {
                double x = w * s / Steps, t = s / (double)Steps * Math.PI * 2;
                double y = baseY - amp * (Math.Sin(t * waves + phase) * 0.7 + Math.Sin(t * waves * 2.3 + phase * 1.7) * 0.3);
                points.Add(new Point(x, y));
            }
            g.LineTo(points[0], false, false);
            g.PolyBezierTo(Smooth(points), true, true);
            g.LineTo(new Point(w, h), false, false);
        }
        geometry.Freeze();
        return geometry;
    }

    /// <summary>Catmull-Rom points as Bézier control points, so the ridge has no corners.</summary>
    static List<Point> Smooth(List<Point> p)
    {
        var result = new List<Point>();
        for (int i = 0; i < p.Count - 1; i++)
        {
            Point p0 = p[Math.Max(0, i - 1)], p1 = p[i], p2 = p[i + 1], p3 = p[Math.Min(p.Count - 1, i + 2)];
            result.Add(new Point(p1.X + (p2.X - p0.X) / 6, p1.Y + (p2.Y - p0.Y) / 6));
            result.Add(new Point(p2.X - (p3.X - p1.X) / 6, p2.Y - (p3.Y - p1.Y) / 6));
            result.Add(p2);
        }
        return result;
    }

    static Color Rgb(byte r, byte g, byte b) => Color.FromRgb(r, g, b);

    // ---- Launchpad icon ------------------------------------------------------

    static readonly Dictionary<int, ImageSource> LaunchpadCache = new();

    /// <summary>A dark rounded tile holding a 3×3 grid of coloured squares.</summary>
    public static ImageSource LaunchpadIcon(int px)
    {
        if (LaunchpadCache.TryGetValue(px, out var hit)) return hit;
        LaunchpadCache.Clear(); // only the current size is kept
        Color[] colours =
        {
            Rgb(0xFF, 0x5F, 0x57), Rgb(0xFF, 0xA9, 0x3A), Rgb(0xFF, 0xD6, 0x3C),
            Rgb(0x4C, 0xD9, 0x64), Rgb(0x2F, 0xC6, 0xD9), Rgb(0x3D, 0x8B, 0xFF),
            Rgb(0x7B, 0x61, 0xFF), Rgb(0xD1, 0x5C, 0xF2), Rgb(0xF2, 0x5C, 0x9E),
        };
        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            double s = px, m = s * 0.06, side = s - 2 * m;
            var tile = new LinearGradientBrush(Rgb(0x4A, 0x4E, 0x5A), Rgb(0x1E, 0x20, 0x27), 90);
            dc.DrawRoundedRectangle(tile, new Pen(Ui.Brush(0x40, 255, 255, 255), Math.Max(1, s / 96)), new Rect(m, m, side, side), side * 0.225, side * 0.225);
            double cell = side * 0.2, gap = side * 0.07, start = m + (side - 3 * cell - 2 * gap) / 2;
            for (int i = 0; i < 9; i++)
            {
                double x = start + (i % 3) * (cell + gap), y = start + (i / 3) * (cell + gap);
                var fill = new LinearGradientBrush(colours[i], Color.Multiply(colours[i], 0.82f) with { A = 255 }, 90);
                dc.DrawRoundedRectangle(fill, null, new Rect(x, y, cell, cell), cell * 0.28, cell * 0.28);
            }
        }
        var bitmap = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        LaunchpadCache[px] = bitmap;
        return bitmap;
    }

    // ---- Calendar and Downloads ----------------------------------------------

    static ImageSource Icon(int px, double grid, Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual { Transform = new ScaleTransform(px / grid, px / grid) };
        using (DrawingContext dc = visual.RenderOpen()) draw(dc);
        var bitmap = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>A sheet of paper with the day on it, drawn on a grid of 48.</summary>
    public static ImageSource CalendarIcon(int px, string day, string number) => Icon(px, 48, dc =>
    {
        const double side = 48 * 0.92, edge = (48 - side) / 2;
        dc.DrawRoundedRectangle(Ui.Brush(0xFF, 0xFB, 0xFB, 0xFA), null, new Rect(edge, edge, side, side), side * 0.23, side * 0.23);
        void Line(string text, double size, FontFamily font, FontWeight weight, Brush ink, double top)
        {
            var line = new FormattedText(text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(font, FontStyles.Normal, weight, FontStretches.Normal), size, ink, 1);
            // A line exactly as high as its letters are large, as browsers set it.
            double middle = (font.LineSpacing - font.Baseline) * size, box = font.LineSpacing * size;
            dc.DrawText(line, new Point(24 - line.Width / 2, top - (box - size) / 2 + (box - middle - line.Baseline)));
        }
        Line(day, 10, Ui.Font, FontWeights.SemiBold, Ui.Brush(0xFF, 0xC2, 0x2F, 0x2A), 7.5);
        Line(number, 23, Kit.Display, FontWeights.Light, Ui.Brush(0xFF, 0x1C, 0x1C, 0x1E), 18.5);
    });

    /// <summary>A folder with an arrow into it, drawn on a grid of 96.</summary>
    public static ImageSource DownloadsIcon(int px) => Icon(px, 96, dc =>
    {
        dc.DrawGeometry(Ui.Brush(0xFF, 0x1F, 0x9D, 0x8F), null, Geometry.Parse("M7 24c0-5 3-8 8-8h19c3 0 5 1 7 3l5 6h35c5 0 8 3 8 8v41c0 5-3 8-8 8H15c-5 0-8-3-8-8z"));
        dc.DrawGeometry(Ui.Brush(0xFF, 0x43, 0xCD, 0xBB), null, Geometry.Parse("M7 38c0-3 2.5-5.5 5.5-5.5h71c3 0 5.5 2.5 5.5 5.5v36c0 5-3 8-8 8H15c-5 0-8-3-8-8z"));
        var arrow = new Pen(Brushes.White, 6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        dc.DrawGeometry(null, arrow, Geometry.Parse("M48 42v24M37.5 56.5 48 67l10.5-10.5"));
    });

    // ---- pointers ------------------------------------------------------------

    static readonly int[] CursorSizes = { 32, 48, 64, 96, 128 };

    /// <summary>Write the pointer files (once) and return them by registry role.</summary>
    public static Dictionary<string, string> Cursors()
    {
        Directory.CreateDirectory(Dir);
        var files = new Dictionary<string, string>
        {
            ["Arrow"] = Cursor("tryme-arrow.cur", 0.125, 0.0625, DrawArrow),
            ["IBeam"] = Cursor("tryme-ibeam.cur", 0.5, 0.5, DrawBeam),
            ["Wait"] = Cursor("tryme-busy.cur", 0.5, 0.5, DrawBusy),
            ["AppStarting"] = Cursor("tryme-working.cur", 0.125, 0.0625, (dc, s) => { DrawArrow(dc, s); DrawSmallBusy(dc, s); }),
        };
        return files;
    }

    static string Cursor(string name, double hotX, double hotY, Action<DrawingContext, double> draw)
    {
        string path = Path.Combine(Dir, name);
        if (File.Exists(path)) return path;
        var images = new List<CursorImage>();
        foreach (int size in CursorSizes)
        {
            var visual = new DrawingVisual();
            using (DrawingContext dc = visual.RenderOpen()) draw(dc, size / 32.0);
            var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            byte[] px = new byte[size * size * 4];
            bitmap.CopyPixels(px, size * 4, 0);
            Unpremultiply(px);
            images.Add(new CursorImage(size, (int)Math.Round(hotX * size), (int)Math.Round(hotY * size), px));
        }
        string tmp = path + ".tmp";
        File.WriteAllBytes(tmp, CursorFile.Build(images));
        File.Move(tmp, path, true);
        return path;
    }

    /// <summary>Windows reads cursor colour as straight (not premultiplied) alpha.</summary>
    static void Unpremultiply(byte[] px)
    {
        for (int i = 0; i < px.Length; i += 4)
        {
            int a = px[i + 3];
            if (a is 0 or 255) continue;
            for (int c = 0; c < 3; c++) px[i + c] = (byte)Math.Min(255, px[i + c] * 255 / a);
        }
    }

    static readonly Brush Black = Ui.Brush(0xFF, 0x10, 0x10, 0x12), White = Brushes.White, Shadow = Ui.Brush(0x40, 0, 0, 0);

    /// <summary>A black arrow with a white outline and a faint drop shadow; designed on a 32 px grid.</summary>
    static void DrawArrow(DrawingContext dc, double s)
    {
        Geometry arrow = Geometry.Parse("M4,2 L4,24.5 L9.4,19.4 L13,27.6 L16.6,26 L13.1,17.9 L20.4,17.9 Z");
        dc.PushTransform(new ScaleTransform(s, s));
        dc.PushTransform(new TranslateTransform(0.6, 1));
        dc.DrawGeometry(Shadow, new Pen(Shadow, 2.4) { LineJoin = PenLineJoin.Round }, arrow);
        dc.Pop();
        dc.DrawGeometry(Black, new Pen(White, 1.6) { LineJoin = PenLineJoin.Round }, arrow);
        dc.Pop();
    }

    static void DrawBeam(DrawingContext dc, double s)
    {
        Geometry beam = Geometry.Parse("M12,7 C14,7 15.2,7.6 16,8.6 C16.8,7.6 18,7 20,7 M16,8.6 L16,23.4 M12,25 C14,25 15.2,24.4 16,23.4 C16.8,24.4 18,25 20,25 M13.5,16 L18.5,16");
        dc.PushTransform(new ScaleTransform(s, s));
        dc.DrawGeometry(null, new Pen(White, 3.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, beam);
        dc.DrawGeometry(null, new Pen(Black, 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, beam);
        dc.Pop();
    }

    /// <summary>A ring with a bright segment, TryMe's own "please wait" sign.</summary>
    static void DrawBusy(DrawingContext dc, double s)
    {
        dc.PushTransform(new ScaleTransform(s, s));
        Ring(dc, new Point(16, 16), 9.5, 3.4);
        dc.Pop();
    }

    static void DrawSmallBusy(DrawingContext dc, double s)
    {
        dc.PushTransform(new ScaleTransform(s, s));
        Ring(dc, new Point(24, 24), 5, 2.2);
        dc.Pop();
    }

    static void Ring(DrawingContext dc, Point c, double r, double thick)
    {
        dc.DrawEllipse(null, new Pen(White, thick + 1.8), c, r, r);
        dc.DrawEllipse(null, new Pen(Ui.Brush(0xFF, 0x3A, 0x3A, 0x40), thick), c, r, r);
        var arc = new StreamGeometry();
        using (StreamGeometryContext g = arc.Open())
        {
            g.BeginFigure(new Point(c.X, c.Y - r), false, false);
            g.ArcTo(new Point(c.X + r, c.Y), new Size(r, r), 0, false, SweepDirection.Clockwise, true, true);
        }
        var brush = new LinearGradientBrush(Color.FromRgb(0x3D, 0xA5, 0xFF), Color.FromRgb(0x7B, 0x61, 0xFF), 0);
        dc.DrawGeometry(null, new Pen(brush, thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, arc);
    }
}
