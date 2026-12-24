using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TryMe;

/// <summary>
/// A name on a small plate with its shadow, as a finished picture: over an icon in the Dock and
/// under a window in Mission Control.
/// </summary>
internal static class NameLabel
{
    public const double Height = 29.5, Blur = 24, Down = 8, Strength = 0.30;
    static readonly Typeface Face = new(Ui.Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    /// <summary>The picture is this much larger than the plate on every side.</summary>
    public static double Room(double scale) => SoftShadow.Room(Blur, scale);

    /// <param name="most">The widest the text may get.</param>
    /// <returns>The picture, and how wide the plate in it is.</returns>
    public static (BitmapSource Picture, double Width) Draw(string name, double most, double scale)
    {
        var text = new FormattedText(name, Say.Culture, FlowDirection.LeftToRight, Face, Ui.FontSize, Theme.Ink, scale)
        {
            MaxTextWidth = most, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis,
        };
        double width = Math.Ceiling((text.Width + 22) * scale) / scale, height = Math.Round(Height * scale) / scale, room = Room(scale);
        BitmapSource shadow = SoftShadow.Picture(width, height, 9, Blur, Down, Strength, scale);
        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            dc.DrawImage(shadow, new Rect(0, 0, shadow.Width, shadow.Height));
            Plate(dc, new Rect(room, room, width, height), 9);
            dc.DrawText(text, new Point(room + (width - text.Width) / 2, room + (height - text.Height) / 2));
        }
        var picture = new RenderTargetBitmap(shadow.PixelWidth, shadow.PixelHeight, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        picture.Render(visual);
        picture.Freeze();
        return (picture, width);
    }

    public static void Plate(DrawingContext dc, Rect plate, double radius)
    {
        var edge = new Pen(Theme.Of(0xFFFFFF, 0.34), 1);
        edge.Freeze();
        dc.DrawRoundedRectangle(Theme.Label, null, plate, radius, radius);
        dc.DrawRoundedRectangle(null, edge, Rect.Inflate(plate, -0.5, -0.5), radius - 0.5, radius - 0.5);
    }
}
