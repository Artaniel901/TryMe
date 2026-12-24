using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace TryMe;

/// <summary>
/// The icons of the Menu Bar and the panels: outlines on a grid of 24 with one stroke for all, in
/// the colour of the text around them. Shapes from Lucide (ISC licence), the speaker
/// among them; the other solid ones are drawn for TryMe.
/// </summary>
internal sealed class Mark : FrameworkElement
{
    const string Speaker = "M11 4.7a.7.7 0 0 0-1.2-.5L6.4 7.6a1.4 1.4 0 0 1-1 .4H3a1 1 0 0 0-1 1v6a1 1 0 0 0 1 1h2.4a1.4 1.4 0 0 1 1 .4l3.4 3.4a.7.7 0 0 0 1.2-.5z";

    static readonly Dictionary<string, string> Lines = new()
    {
        ["wifi"] = "M12 20h.01M2 8.82a15 15 0 0 1 20 0M5 12.86a10 10 0 0 1 14 0M8.5 16.43a5 5 0 0 1 7 0",
        ["cable"] = "M15 20h3a1 1 0 0 0 1-1v-6a2 2 0 0 0-2-2H7a2 2 0 0 0-2 2v6a1 1 0 0 0 1 1h3M12 11V7M9 16v4h6v-4M9 3h6a1 1 0 0 1 1 1v2a1 1 0 0 1-1 1H9a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1",
        ["bluetooth"] = "m7 7 10 10-5 5V2l5 5L7 17",
        ["sun"] = "M12 8a4 4 0 1 0 0 8 4 4 0 0 0 0-8M12 2v2M12 20v2M4.93 4.93l1.41 1.41M17.66 17.66l1.41 1.41M2 12h2M20 12h2M6.34 17.66l-1.41 1.41M19.07 4.93l-1.41 1.41",
        ["quiet"] = "M12 3a6 6 0 0 0 9 9 9 9 0 1 1-9-9Z",
        ["dark"] = "M12 2a10 10 0 1 0 0 20 10 10 0 0 0 0-20M12 18a6 6 0 0 0 0-12z",
        ["awake"] = "M10 2v2M14 2v2M6 2v2M16 8a1 1 0 0 1 1 1v8a4 4 0 0 1-4 4H7a4 4 0 0 1-4-4V9a1 1 0 0 1 1-1h14a4 4 0 1 1 0 8h-1",
        ["plane"] = "M17.8 19.2 16 11l3.5-3.5C21 6 21.5 4 21 3c-1-.5-3 0-4.5 1.5L13 8 4.8 6.2c-.5-.1-.9.1-1.1.5l-.3.5c-.2.5-.1 1 .3 1.3L9 12l-2 3H4l-1 1 3 2 2 3 1-1v-3l3-2 3.5 5.3c.3.4.8.5 1.3.3l.5-.2c.4-.3.6-.7.5-1.2z",
        ["hotspot"] = "M16.25 7.76a6 6 0 0 1 0 8.48M19.08 4.93a10 10 0 0 1 0 14.14M4.93 19.07a10 10 0 0 1 0-14.14M7.75 16.24a6 6 0 0 1 0-8.48M12 10a2 2 0 1 0 0 4 2 2 0 0 0 0-4",
        ["night"] = "M12 5v4M4.93 10.93l1.41 1.41M2 18h2M20 18h2M19.07 10.93l-1.41 1.41M22 22H2M16 18a4 4 0 0 0-8 0",
        ["cast"] = "M2 8V6a2 2 0 0 1 2-2h16a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2h-6M2 12a9 9 0 0 1 8 8M2 16a5 5 0 0 1 4 4M2 20h.01",
        ["captions"] = "M5 5h14a2 2 0 0 1 2 2v10a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V7a2 2 0 0 1 2-2M7 15h4M15 15h2M7 11h2M13 11h4",
        ["dictate"] = "M12 19v3M19 10v2a7 7 0 0 1-14 0v-2M12 2a3 3 0 0 1 3 3v7a3 3 0 0 1-6 0V5a3 3 0 0 1 3-3",
        ["bell"] = "M10.27 21a2 2 0 0 0 3.46 0M3.26 15.33A1 1 0 0 0 4 17h16a1 1 0 0 0 .74-1.67C19.41 13.96 18 12.5 18 8A6 6 0 0 0 6 8c0 4.5-1.41 5.96-2.74 7.33",
        ["gear"] = "M9.67 4.14a2.34 2.34 0 0 1 4.66 0 2.34 2.34 0 0 0 3.32 1.91 2.34 2.34 0 0 1 2.33 4.03 2.34 2.34 0 0 0 0 3.84 2.34 2.34 0 0 1-2.33 4.03 2.34 2.34 0 0 0-3.32 1.91 2.34 2.34 0 0 1-4.66 0 2.34 2.34 0 0 0-3.32-1.91 2.34 2.34 0 0 1-2.33-4.03 2.34 2.34 0 0 0 0-3.84A2.34 2.34 0 0 1 6.35 6.05a2.34 2.34 0 0 0 3.32-1.91M12 9a3 3 0 1 0 0 6 3 3 0 0 0 0-6",
        ["sliders"] = "M14 17H5M19 7h-9M17 14a3 3 0 1 0 0 6 3 3 0 0 0 0-6M7 4a3 3 0 1 0 0 6 3 3 0 0 0 0-6",
        ["left"] = "m15 18-6-6 6-6",
        ["right"] = "m9 18 6-6-6-6",
        ["out"] = "M7 7h10v10M7 17 17 7",
        ["palette"] = "M12 22a1 1 0 0 1 0-20 10 9 0 0 1 10 9 5 5 0 0 1-5 5h-2.25a1.75 1.75 0 0 0-1.4 2.8l.3.4a1.75 1.75 0 0 1-1.4 2.8zM13.5 6.5h.01M17.5 10.5h.01M6.5 12.5h.01M8.5 7.5h.01",
        ["note"] = "M9 18V5l12-2v13M6 15a3 3 0 1 0 0 6 3 3 0 0 0 0-6M18 13a3 3 0 1 0 0 6 3 3 0 0 0 0-6",
        ["check"] = "M20 6 9 17l-5-5",
        ["mute"] = "M22 9l-6 6M16 9l6 6",
        ["soft"] = "M16 9a5 5 0 0 1 0 6",
        ["loud"] = "M16 9a5 5 0 0 1 0 6M19.36 18.36a9 9 0 0 0 0-12.72",
    };

    static readonly Dictionary<string, string> Solids = new()
    {
        ["play"] = "M7 4.6c0-1 1.1-1.6 2-1.1l11 7.2c.9.6.9 1.9 0 2.5L9 20.5c-.9.6-2 0-2-1.1z",
        ["pause"] = "M7 4h3a1 1 0 0 1 1 1v14a1 1 0 0 1-1 1H7a1 1 0 0 1-1-1V5a1 1 0 0 1 1-1M14 4h3a1 1 0 0 1 1 1v14a1 1 0 0 1-1 1h-3a1 1 0 0 1-1-1V5a1 1 0 0 1 1-1",
        ["previous"] = "M4 4.5h2.2v15H4zM20 5.2v13.6c0 .9-1 1.4-1.7.9L8.6 12.9a1.1 1.1 0 0 1 0-1.8l9.7-6.8c.7-.5 1.7 0 1.7.9",
        ["next"] = "M17.8 4.5H20v15h-2.2zM4 5.2v13.6c0 .9 1 1.4 1.7.9l9.7-6.8a1.1 1.1 0 0 0 0-1.8L5.7 4.3C5 3.8 4 4.3 4 5.2",
        ["windows"] = "M3 3h8.3v8.3H3zM12.7 3H21v8.3h-8.3zM3 12.7h8.3V21H3zM12.7 12.7H21V21h-8.3z",
        ["speaker"] = Speaker,
    };

    static readonly Dictionary<string, Geometry> Parsed = new();

    static Geometry Shape(string path)
    {
        if (Parsed.TryGetValue(path, out Geometry? known)) return known;
        Geometry shape = Geometry.Parse(path);
        shape.Freeze();
        return Parsed[path] = shape;
    }

    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(Mark),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    string _icon;

    /// <param name="icon">A name from the lists above, or "sound" for <see cref="Level"/>.</param>
    public Mark(string icon, double size = 18)
    {
        _icon = icon;
        Width = Height = size;
        VerticalAlignment = VerticalAlignment.Center;
        HorizontalAlignment = HorizontalAlignment.Center;
    }

    public string Icon
    {
        get => _icon;
        set
        {
            if (_icon == value) return;
            _icon = value;
            InvalidateVisual();
        }
    }

    double _level = 1;

    /// <summary>For the speaker: how loud it is; 0 = silent.</summary>
    public double Level
    {
        set
        {
            static int Waves(double v) => v < 0.005 ? 0 : v < 0.34 ? 1 : 2;
            bool same = Waves(value) == Waves(_level);
            _level = value;
            if (!same) InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        var ink = (Brush)GetValue(ForegroundProperty);
        double k = Width / 24;
        dc.PushTransform(new ScaleTransform(k, k));
        if (Solids.TryGetValue(_icon, out string? solid)) dc.DrawGeometry(ink, null, Shape(solid));
        else
        {
            var pen = new Pen(ink, 1.9) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            pen.Freeze();
            if (_icon == "sound") dc.DrawGeometry(ink, pen, Shape(Speaker));
            dc.DrawGeometry(null, pen, Shape(Lines[_icon == "sound" ? _level < 0.005 ? "mute" : _level < 0.34 ? "soft" : "loud" : _icon]));
        }
        dc.Pop();
    }
}

/// <summary>Battery outline with a fill that follows the charge; a bolt while it charges.</summary>
internal sealed class BatteryMark : FrameworkElement
{
    static readonly Brush Low = Ui.Brush(0xFF, 0xFF, 0x5A, 0x4E);
    static readonly Rect Case = new(1.5, 6.5, 21, 11);
    static readonly Geometry Bolt = Frozen(Geometry.Parse("M13.6 5.2 8.2 12.6h3.6l-1 6.2 5.4-7.4h-3.6z")), OpenCase = Frozen(Opened());
    public static readonly DependencyProperty ForegroundProperty = Mark.ForegroundProperty.AddOwner(typeof(BatteryMark),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));
    double _level;
    bool _charging;

    public BatteryMark()
    {
        (Width, Height) = (23, 23 * 24 / 28.0);
        VerticalAlignment = VerticalAlignment.Center;
    }

    static Geometry Frozen(Geometry shape)
    {
        shape.Freeze();
        return shape;
    }

    /// <summary>The outline with a gap where the bolt stands.</summary>
    static Geometry Opened()
    {
        Geometry line = new RectangleGeometry(Case, 3.2, 3.2).GetWidenedPathGeometry(new Pen(Brushes.Black, 1.6));
        Geometry gap = Geometry.Combine(Bolt, Bolt.GetWidenedPathGeometry(new Pen(Brushes.Black, 3)), GeometryCombineMode.Union, null);
        return Geometry.Combine(line, gap, GeometryCombineMode.Exclude, null);
    }

    public void Set(double level, bool charging)
    {
        if (Math.Abs(level - _level) < 0.005 && charging == _charging) return;
        (_level, _charging) = (level, charging);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var ink = (Brush)GetValue(ForegroundProperty);
        var pen = new Pen(ink, 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        double k = Width / 28;
        dc.PushTransform(new ScaleTransform(k, k));
        dc.DrawLine(pen, new Point(25.5, 10.5), new Point(25.5, 13.5));
        if (_charging)
        {
            // Without the level: this small, it melts with the bolt into "4Z", and the number beside it tells the level.
            dc.DrawGeometry(ink, null, OpenCase);
            dc.DrawGeometry(ink, null, Bolt);
        }
        else
        {
            dc.DrawRoundedRectangle(null, pen, Case, 3.2, 3.2);
            dc.DrawRoundedRectangle(_level <= 0.2 ? Low : ink, null, new Rect(4.25, 9.25, Math.Max(1.5, 15.5 * Math.Min(1, _level)), 5.5), 1.2, 1.2);
        }
        dc.Pop();
    }
}
