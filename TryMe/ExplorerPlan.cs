namespace TryMe;

/// <summary>Which glass style File Explorer should use right now.</summary>
public enum ExplorerStyle { None, DarkGlass, LightTranslucent }

/// <summary>
/// Where the parts of a File Explorer window go, in pixels of its client area. Explorer has three rows at
/// the top (tabs, address and search, commands) in one child window; they stay Explorer's own and are only
/// cut and moved. Pure arithmetic, so it can be tested.
/// </summary>
/// <param name="Gap">What Explorer leaves free above its rows; there the window can be made higher.</param>
/// <param name="CutFrom">The part of the rows that stays, from its first pixel row...</param>
/// <param name="CutTo">...to the one after its last.</param>
/// <param name="RowsLeft">Where the window with the rows stands; the free corner beside it is as wide.</param>
/// <param name="PageTop">Where the page (left column, files, status bar) begins; the free corner is as high.</param>
/// <param name="Middle">The height in the corner in which the round buttons stand.</param>
/// <param name="BandTop">The address row beside the corner, whose tint goes on into it.</param>
/// <param name="Dots">Whether the three dots are there.</param>
internal readonly record struct ExplorerPlan(int Gap, int CutFrom, int CutTo, int RowsLeft, int RowsTop, int PageTop, int CornerWidth, int CornerHeight, int Middle, int BandTop, int BandBottom, bool Dots)
{
    // In units of 1/96 inch: a gap, then Explorer's rows.
    const double Above = 2, Tabs = 38, Address = 48, Commands = 48;
    const double TabText = 22, Narrowest = 120, ButtonsOnly = 82;

    static int Px(double units, double scale) => (int)Math.Round(units * scale);

    /// <summary>How high the window with all three rows is. With a vastly different height this is not the Explorer we know.</summary>
    public static int RowsHeight(double scale) => Px(Tabs + Address + Commands, scale);

    /// <summary>Allows minor DPI or Windows 11 XAML rounding differences (±1–8 px) in Explorer's header height.</summary>
    public static bool MatchesRowsHeight(int actual, double scale) =>
        actual > 0 && Math.Abs(actual - RowsHeight(scale)) <= Math.Max(4, Px(8, scale));

    /// <summary>Whole-window alpha (~88%) for Light-mode File Explorer translucency without DLL injection.</summary>
    public const byte LightOpacity = 224;

    /// <summary>Selects Dark glass, Light translucency, or native Explorer based on preferences and Windows state.</summary>
    public static ExplorerStyle ChooseStyle(bool glassExplorer, bool lightTranslucent, bool windowsIsDark, bool transparencyOn, bool highContrast)
    {
        if (!glassExplorer || !transparencyOn || highContrast) return ExplorerStyle.None;
        if (windowsIsDark) return ExplorerStyle.DarkGlass;
        return lightTranslucent ? ExplorerStyle.LightTranslucent : ExplorerStyle.None;
    }

    /// <summary>The rows beside the left column, and the page right below them.</summary>
    /// <param name="tabs">The row with the tabs shows: there is more than one.</param>
    /// <param name="toolbar">The user wants the row New, Sort, View.</param>
    /// <param name="column">Where the files begin, right of the left column.</param>
    /// <param name="hidden">So many pixels at the top of a window in the whole screen lie outside its place; there the rows begin without a gap.</param>
    public static ExplorerPlan Folded(double scale, bool tabs, bool toolbar, int column, int? hidden = null, int? rowsHeight = null)
    {
        int gap = hidden ?? Px(Above, scale), row = Px(Address, scale), above = Px(Tabs, scale);
        int from = tabs ? 0 : above, to = toolbar ? (rowsHeight ?? RowsHeight(scale)) : above + row;
        int left = Math.Max(column, Px(Narrowest, scale)), page = gap + to - from, band = gap + (tabs ? above : 0);
        return new ExplorerPlan(gap, from, to, left, gap - from, page, left, page, Buttons(scale, tabs, gap), band, band + row, true);
    }

    /// <summary>
    /// While the window is pulled by its edge, Explorer puts everything back at every step. Moving it again each time
    /// flickers, so its own arrangement shows until the mouse lets go: the address across the whole width, below an
    /// empty strip in which the buttons stay where they were. The tabs would begin under the buttons, so they are left out.
    /// </summary>
    public static ExplorerPlan Resizing(double scale, bool tabs, bool toolbar)
    {
        int gap = Px(Above, scale), above = Px(Tabs, scale), all = RowsHeight(scale);
        return new ExplorerPlan(gap, above, toolbar ? all : above + Px(Address, scale), 0, gap, gap + all, Px(ButtonsOnly, scale), gap + above, Buttons(scale, tabs, gap), 0, 0, false);
    }

    /// <summary>The strips between parts that stand side by side; by them their width is changed.</summary>
    /// <param name="widest">What is wider is no such strip but free room.</param>
    public static List<Native.RECT> Strips(IEnumerable<Native.RECT> parts, int widest)
    {
        var strips = new List<Native.RECT>();
        Native.RECT? before = null;
        foreach (Native.RECT part in parts.OrderBy(p => p.Left))
        {
            if (before is { } left && part.Left - left.Right is var wide && wide > 0 && wide <= widest)
            {
                var strip = new Native.RECT { Left = left.Right, Top = Math.Max(left.Top, part.Top), Right = part.Left, Bottom = Math.Min(left.Bottom, part.Bottom) };
                if (strip.Height > 0) strips.Add(strip);
            }
            before = part;
        }
        return strips;
    }

    /// <summary>The height of the writing in the first row.</summary>
    static int Buttons(double scale, bool tabs, int gap) => gap + (tabs ? Px(TabText, scale) : Px(Address, scale) / 2);
}

/// <summary>The views and orders of a folder that the menu behind the three dots offers, and how Explorer writes them down.</summary>
internal static class FolderLook
{
    /// <summary>Explorer's eight views, as its own menu has them: the kind of view and the size of the icons.</summary>
    public static readonly IReadOnlyList<(int Mode, int Size)> Views = [(1, 256), (1, 96), (1, 48), (1, 16), (3, 16), (4, 16), (6, 48), (8, 32)];

    /// <summary>The columns to sort by: name, date modified, type, size.</summary>
    public static readonly IReadOnlyList<string> Orders = ["System.ItemNameDisplay", "System.DateModified", "System.ItemTypeText", "System.Size"];

    /// <summary>Which of the eight it is; -1 for none. Icons can have any size, set with Ctrl and the mouse wheel; Explorer calls the smallest a kind of their own.</summary>
    public static int ViewOf(int mode, int size) => mode switch
    {
        1 => size > 176 ? 0 : size > 72 ? 1 : size > 32 ? 2 : 3,
        2 => 3, 3 => 4, 4 => 5, 6 => 6, 8 => 7,
        _ => -1,
    };

    /// <summary>Read "prop:-System.Size;System.ItemNameDisplay;": the first column counts, a minus means from the largest down.</summary>
    public static (int Order, bool Down) OrderOf(string columns)
    {
        string first = columns.Split(';')[0];
        if (first.StartsWith("prop:", StringComparison.Ordinal)) first = first[5..];
        bool down = first.StartsWith('-');
        return (Orders.ToList().IndexOf(first.TrimStart('-', '+')), down);
    }

    /// <summary>What can be done in the page at this place, as Explorer names it. Its own pages have no folder to write in, and some have no views or columns.</summary>
    public static (bool NewFolder, bool View, bool Order) Allows(string place)
    {
        string page = place.TrimStart(':', '{').Split('}')[0].ToUpperInvariant();
        return page switch
        {
            "F874310E-B6B7-47DC-BC84-B9E6B38F5903" or "679F85CB-0220-4080-B29B-5540CC05AAB6" or "E88865EA-0E1C-4E20-9AA6-EDCD0212C87C" => (false, false, false), // Home, its older name, Gallery
            "20D04FE0-3AEA-1069-A2D8-08002B30309D" or "F02C1A0D-BE21-4350-88B0-7367FC96EF3C" => (false, true, false), // This PC, Network
            "645FF040-5081-101B-9F08-00AA002F954E" => (false, true, true), // Recycle Bin
            _ when page.StartsWith("SEARCH-MS:", StringComparison.Ordinal) => (false, true, true),
            _ => (!(page.StartsWith(@"\\", StringComparison.Ordinal) && !page[2..].Contains('\\')), true, true), // a computer in the network has only what it shares
        };
    }

    /// <summary>Without a sign Explorer would choose the direction itself: dates and sizes from the largest down.</summary>
    public static string Columns(int order, bool down) => $"prop:{(down ? '-' : '+')}{Orders[order]};";
}
