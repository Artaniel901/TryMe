namespace TryMe;

/// <summary>One sheet of glass: its colour, how strongly it tints, the text on it, and whatever is switched on. Colours are 0xRRGGBB.</summary>
/// <param name="Thinner">How much weaker the Dock's plate tints; it carries no text.</param>
public readonly record struct Glass(uint Fill, double Alpha, uint Ink, uint Lit, uint OnLit, double Thinner = 0.18)
{
    /// <summary>Small and secondary text takes this much of <see cref="Ink"/>.</summary>
    public const double Soft = 0.82;
}

/// <summary>
/// What a wallpaper brings along. The glass takes its colour from the picture behind it, and the
/// numbers are chosen so that the text stays readable (4.5:1, large text 3:1) over the whole video.
/// </summary>
/// <param name="Shade">Colour of the soft shade under the Menu Bar and the clock.</param>
/// <param name="Top">Strength of that shade behind the Menu Bar.</param>
/// <param name="Corner">Strength of that shade behind the clock.</param>
/// <param name="WallInk">Text straight on the wallpaper: the Menu Bar and the clock.</param>
/// <param name="Rim">Colour of the light on the edge of the screen.</param>
/// <param name="Focus">The part of the picture a narrow swatch shows: 0 left, 1 right.</param>
/// <param name="PrefersDark">Dark glass suits this picture, unless the user chose light or dark himself.</param>
public sealed record Scene(string Id, string English, string Indonesian, uint Shade, double Top, double Corner, uint WallInk, uint Rim, double Focus, bool PrefersDark, Glass Dark, Glass Light)
{
    /// <summary>The videos, in the order in which they follow each other.</summary>
    public static readonly IReadOnlyList<Scene> Videos = new Scene[]
    {
        new("ae86", "AE86", "AE86", 0x090B13, 0.66, 0.50, 0xFCFAF5, 0xFFE0AC, 0.49, true,
            new(0x0D1019, 0.68, 0xFCFAF5, 0xFFE2AE, 0x1A150C), new(0xF7F5F1, 0.76, 0x17161C, 0x23212B, 0xFBF9F5)),
        new("train", "Summer train", "Kereta musim panas", 0x091622, 0.75, 0.64, 0xFBFDFF, 0xC4EAFF, 0.66, true,
            new(0x091C2A, 0.76, 0xFBFDFF, 0xC4EAFF, 0x0A1B26), new(0xF3F9FC, 0.76, 0x0F202B, 0x12384C, 0xF5FBFF)),
        new("ocean", "Glowing ocean", "Laut menyala", 0x020810, 0.34, 0.60, 0xF8FDFD, 0x70ECEC, 0.36, true,
            new(0x040E18, 0.66, 0xF8FDFD, 0x86EFEC, 0x04191C, Thinner: 0.26), new(0xF1F8F9, 0.78, 0x0B1C22, 0x0D3A42, 0xF3FCFC)),
    };

    /// <summary>The user's own Windows wallpaper, when it is a light picture.</summary>
    public static readonly Scene OwnLight = new("", "My wallpaper", "Wallpaper saya", 0xFFFFFF, 0, 0.70, 0x1E1A1B, 0xEC968C, 0.47, false,
        new(0x1C181A, 0.78, 0xFDFBFB, 0xFFD9D3, 0x231A1A), new(0xFFFDFC, 0.72, 0x1E1A1B, 0x3A2C2C, 0xFFFAFA));

    /// <summary>The same for a dark picture: white text over a dark shade.</summary>
    public static readonly Scene OwnDark = OwnLight with { Shade = 0x0A0A0C, Top = 0.55, Corner = 0.50, WallInk = 0xFFFFFF, PrefersDark = true };

    /// <param name="video">Name of the video; null = the user's own wallpaper.</param>
    /// <param name="ownIsDark">Whether that wallpaper is dark behind the Menu Bar.</param>
    public static Scene For(string? video, bool ownIsDark) => Videos.FirstOrDefault(s => s.Id == video) ?? (ownIsDark ? OwnDark : OwnLight);

    public string Name => Say.It(English, Indonesian);

    /// <summary>The names of the videos, in their order.</summary>
    public static readonly IReadOnlyList<string> VideoNames = Videos.Select(s => s.Id).ToArray();
}
