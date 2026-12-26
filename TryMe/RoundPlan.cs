using static TryMe.Native;

namespace TryMe;

/// <summary>The buttons in the title row of some program's window, in pixels on the screen.</summary>
/// <param name="Left">Where the first one begins.</param>
/// <param name="Right">Where the last one ends, the one that closes.</param>
/// <param name="First">The middle of the first sign, from the left.</param>
/// <param name="Last">The middle of the sign that closes.</param>
/// <param name="Between">The middle of the sign between these two, or <see cref="None"/>, or <see cref="Unknown"/> if something is there that does not say what it is.</param>
/// <param name="Single">There is only the one that closes.</param>
/// <param name="Dead">Those that do nothing in this window: <see cref="RoundPlan.Closes"/>, <see cref="RoundPlan.Minimises"/>, <see cref="RoundPlan.Fills"/>.</param>
/// <param name="Edge">Where the window itself begins, on the left.</param>
internal readonly record struct TitleButtons(int Left, int Top, int Right, int Bottom, int First, int Between, int Last, bool Single, int Dead, int Edge)
{
    public const int None = int.MinValue, Unknown = None + 1; // no places on any screen; at the left of the first one all are below 0
    public int Middle => (Top + Bottom) / 2;
}

/// <summary>A piece of the title row that is covered, and the ground whose picture is drawn out over it.</summary>
/// <param name="Opacity">255: nothing shines through.</param>
internal readonly record struct Piece(RECT To, RECT From, byte Opacity = 255);

/// <summary>What a window is doing, as far as its buttons are concerned.</summary>
internal enum Stand { Normal, Full, Minimised, Bare }

/// <summary>
/// Which windows of other programs get the round buttons, where their own ones are, and what has to be covered. Pure logic, so
/// it can be tested.
/// </summary>
internal static class RoundPlan
{
    public const int Closes = 1, Minimises = 2, Fills = 4;
    const long WS_CAPTION = 0xC00000, WS_CHILD = 0x40000000, WS_EX_LAYOUTRTL = 0x400000;
    const int HTMINBUTTON = 8, HTMAXBUTTON = 9, HTTOP = 12, HTTOPRIGHT = 14, HTCLOSE = 20;
    // In units of 1/96 inch: one button of Windows as it is told, as it is drawn, and one that is alone; so far from its middle a sign is covered (it is 5 itself);
    // the end of the icon at the left; a jump that nobody makes by hand.
    const double Wide = 49, Drawn = 47, Alone = 34, Reach = 8, Icon = 24, Jump = 130;
    const int Steps = 3; // from the ground at one side of a sign to that at the other
    /// <summary>So many <see cref="Pieces"/> there are at the most.</summary>
    public const int Most = 3 * (1 + Steps);

    /// <summary>Where games are installed. A guard against cheating could take a strange window on one for an attack.</summary>
    static readonly string[] Games =
        [@"\steamapps\common\", @"\Riot Games\", @"\Riot Vanguard\", @"\Epic Games\", @"\XboxGames\", @"\EA Games\", @"\Rockstar Games\", @"\GOG Galaxy\Games\", @"\Ubisoft Game Launcher\games\"];

    /// <summary>Whether a window has a title row with buttons at its right end, as far as Windows knows.</summary>
    public static bool Suits(long style, long ex, string windowClass) =>
        (style & WS_CAPTION) == WS_CAPTION && (style & WS_CHILD) == 0 && (ex & (WS_EX_TOOLWINDOW | WS_EX_LAYOUTRTL)) == 0 && !WindowFit.IsGame(windowClass)
        && windowClass != "Ghost"; // the stand-in of a program that hangs has to be usable whatever happens

    /// <param name="known">The programs that Windows itself takes for games.</param>
    public static bool IsGame(string program, IReadOnlySet<string> known) =>
        known.Contains(program) || Games.Any(place => program.Contains(place, StringComparison.OrdinalIgnoreCase));

    /// <summary>With F11, or as a film in the whole screen, a window has nothing at the top.</summary>
    public static Stand StandOf(long style, bool minimised, bool full, RECT window, RECT monitor)
    {
        if (minimised) return Stand.Minimised;
        bool over = window.Left <= monitor.Left && window.Top <= monitor.Top && window.Right >= monitor.Right && window.Bottom >= monitor.Bottom;
        if ((style & WS_CAPTION) != WS_CAPTION || Same(window, monitor) || over && !full) return Stand.Bare;
        return full ? Stand.Full : Stand.Normal;
    }

    public static bool Same(RECT a, RECT b) => (a.Left, a.Top, a.Right, a.Bottom) == (b.Left, b.Top, b.Right, b.Bottom);

    /// <summary>
    /// Whether Windows shows the way from one place to the next as a zoom. While somebody pulls the window it is where it is. Let go
    /// at an edge of the screen, it goes to a half or a corner of that. Then both its sides move and its width changes, or its top,
    /// its bottom and its height, which no pull does. A program that moves its window itself does so in small steps.
    /// </summary>
    /// <param name="held">The mouse still holds the window.</param>
    public static bool Zooms(RECT before, RECT now, bool pulled, bool held, double scale)
    {
        bool wide = before.Width != now.Width, high = before.Height != now.Height;
        if (pulled) return !held && (wide && before.Left != now.Left && before.Right != now.Right || high && before.Top != now.Top && before.Bottom != now.Bottom);
        return wide || high || Math.Abs(before.Left - now.Left) > Jump * scale || Math.Abs(before.Top - now.Top) > Jump * scale;
    }

    // ---- the buttons of the program ----------------------------------------------------------------

    /// <summary>The buttons that Windows draws. They are at the right end of what shows; Windows tells how much place they take and how high they are.</summary>
    /// <param name="window">The whole window, with the edges that do not show.</param>
    /// <param name="shown">The part of it that shows.</param>
    /// <param name="told">DWMWA_CAPTION_BUTTON_BOUNDS. For a program that Windows enlarges, its left and right are not those on the screen.</param>
    public static TitleButtons? OfWindows(RECT window, RECT shown, RECT told, double scale, int dead)
    {
        int count = (int)Math.Round(told.Width / (Wide * scale)), top = Math.Max(shown.Top, window.Top + told.Top), bottom = window.Top + told.Bottom;
        if (count is < 1 or > 3 || bottom - top < 8) return null;
        // Two are a question mark and the one that closes. The question mark stays. All are drawn narrower than Windows tells, one alone most of all.
        int right = shown.Right - 1, last = right - (int)((count == 1 ? Alone : Drawn) * scale / 2), edge = Edge(shown, scale);
        return count < 3
            ? new TitleButtons(right - told.Width / count, top, right, bottom, last, TitleButtons.None, last, true, dead & Closes, edge)
            : new TitleButtons(right - told.Width, top, right, bottom, right - (int)(2.5 * Drawn * scale), right - (int)(1.5 * Drawn * scale), last, false, dead, edge);
    }

    /// <summary>The buttons that a program draws itself. It says where they are when it is asked, as Windows asks whenever the mouse moves.</summary>
    /// <param name="ask">What is at this place of the screen, as an answer to WM_NCHITTEST.</param>
    /// <param name="known">Where they were when it was last asked.</param>
    /// <param name="sure">False while a program that had buttons is just going over to another title row. Then nothing is known of it.</param>
    public static TitleButtons? OfProgram(Func<int, int, int> ask, RECT shown, double scale, TitleButtons? known, out bool sure)
    {
        // While a window is being opened or changed, its program can go over to other answers in the middle of the questions, and half
        // of one title row with half of another is none. So it is asked all of it once more, unless everything is as it was.
        TitleButtons? found = Asked(ask, shown, scale);
        sure = found == known || found == Asked(ask, shown, scale);
        return sure ? found : null;
    }

    static TitleButtons? Asked(Func<int, int, int> ask, RECT shown, double scale)
    {
        int step = (int)(8 * scale), row = shown.Top + (int)(12 * scale), end = (int)(260 * scale);
        int Told(int away) => ask(shown.Right - 1 - away, row);

        // From the right edge to the left. Every button is wider than a step; its ends are searched for afterwards.
        int close = 0;
        while (Told(close) != HTCLOSE)
            if ((close += step) > 60 * scale) return null;
        int near = close == 0 ? 0 : Border(close - step, close, d => Told(d) == HTCLOSE);
        int next = close;
        while (Told(next) == HTCLOSE)
            if ((next += step) > end) return null;
        int far = Border(next, next - step, d => Told(d) == HTCLOSE);

        var others = new List<(int Near, int Far)>();
        int found = 0, last = far;
        bool strange = false;
        for (int away = far + 1; away < end && away - last < 64 * scale; away += step) // one in between may not say what it is
        {
            int told = Told(away);
            if (told is not (HTMINBUTTON or HTMAXBUTTON)) continue;
            int begins = Border(Math.Max(last, away - step), away, d => Told(d) == told);
            while (away < end && Told(away + step) == told) away += step;
            strange |= begins - last > step;
            last = away = Border(away + step, away, d => Told(d) == told);
            others.Add((begins, last));
            found |= told == HTMINBUTTON ? Minimises : Fills;
        }

        int column = shown.Right - 1 - (near + far) / 2, low = row;
        while (ask(column, low) == HTCLOSE)
            if ((low += step) > shown.Top + 90 * scale) return null;
        int bottom = Border(low, low - step, y => ask(column, y) == HTCLOSE) + 1, high = row;
        bool Above(int y) => ask(column, y) is HTCLOSE or HTTOP or HTTOPRIGHT; // the uppermost part is for pulling the edge
        while (high > shown.Top && Above(Math.Max(shown.Top, high - step))) high = Math.Max(shown.Top, high - step);
        if (high > shown.Top) high = Border(Math.Max(shown.Top, high - step), high, Above);
        if (bottom - high < 8) return null;

        int right = shown.Right - near;
        int Middle((int Near, int Far) one) => shown.Right - 1 - (one.Near + one.Far) / 2;
        if (others.Count == 0) return new TitleButtons(shown.Right - 1 - far, high, right, bottom, column, TitleButtons.None, column, true, 0, Edge(shown, scale));
        int between = strange || others.Count > 2 ? TitleButtons.Unknown : others.Count == 2 ? Middle(others[0]) : TitleButtons.None;
        return new TitleButtons(shown.Right - 1 - last, high, right, bottom, Middle(others[^1]), between, column, false, (Minimises | Fills) & ~found, Edge(shown, scale));
    }

    /// <summary>Where the buttons are when the window has just got another place or size, as long as it has not been asked there: as far from its upper right corner as before.</summary>
    /// <param name="was">The part of the window that showed when they were found, and <paramref name="shown"/> the one that shows now.</param>
    public static TitleButtons Moved(TitleButtons b, RECT was, RECT shown, double scale)
    {
        int x = shown.Right - was.Right, y = shown.Top - was.Top;
        return b with { Left = b.Left + x, Top = b.Top + y, Right = b.Right + x, Bottom = b.Bottom + y, First = b.First + x, Between = b.Between > TitleButtons.Unknown ? b.Between + x : b.Between, Last = b.Last + x, Edge = Edge(shown, scale) };
    }

    /// <summary>Where the buttons are drawn when a program renders into a child surface shifted by (<paramref name="dx"/>, <paramref name="dy"/>) from its client area.</summary>
    public static TitleButtons Shifted(TitleButtons b, int dx, int dy) =>
        b with { Left = b.Left + dx, Top = b.Top + dy, Right = b.Right + dx, Bottom = b.Bottom + dy, First = b.First + dx, Between = b.Between > TitleButtons.Unknown ? b.Between + dx : b.Between, Last = b.Last + dx };

    /// <summary>
    /// Finds a standard minimise, maximise/restore and close triple drawn by a program that does not report them to WM_NCHITTEST
    /// (such as Electron/VS Code custom title bars). Operates on a BGRA top-right strip whose top-left is (<paramref name="originX"/>, <paramref name="originY"/>).
    /// </summary>
    public static TitleButtons? OfPicture(ReadOnlySpan<uint> pixels, int width, int height, int originX, int originY, RECT shown, double scale)
    {
        if (width < 40 || height < 16 || pixels.Length < width * height) return null;

        // Estimate uniform title-bar background colour via exact per-channel median over the title band.
        int yStart = Math.Min(height - 1, (int)(4 * scale)), yEnd = Math.Min(height, Math.Max(yStart + 1, (int)(50 * scale)));
        Span<int> histB = stackalloc int[256], histG = stackalloc int[256], histR = stackalloc int[256];
        int total = (yEnd - yStart) * width;
        for (int y = yStart; y < yEnd; y++)
        {
            int row = y * width;
            for (int x = 0; x < width; x++)
            {
                uint p = pixels[row + x];
                histB[(int)(p & 255)]++;
                histG[(int)(p >> 8 & 255)]++;
                histR[(int)(p >> 16 & 255)]++;
            }
        }
        static int Median(ReadOnlySpan<int> hist, int half)
        {
            int acc = 0;
            for (int i = 0; i < 256; i++) if ((acc += hist[i]) >= half) return i;
            return 0;
        }
        int bgB = Median(histB, total / 2), bgG = Median(histG, total / 2), bgR = Median(histR, total / 2);

        bool[] ink = new bool[width * height];
        for (int i = 0; i < ink.Length; i++)
        {
            uint p = pixels[i];
            int db = Math.Abs((int)(p & 255) - bgB), dg = Math.Abs((int)(p >> 8 & 255) - bgG), dr = Math.Abs((int)(p >> 16 & 255) - bgR);
            ink[i] = Math.Max(dr, Math.Max(dg, db)) >= 35;
        }

        // 8-connected components on ink pixels.
        bool[] seen = new bool[width * height];
        int[] queue = new int[width * height];
        var blobs = new List<(int X0, int Y0, int X1, int Y1, int Count)>();
        int maxGlyph = (int)Math.Ceiling(20 * scale);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int start = y * width + x;
                if (!ink[start] || seen[start]) continue;
                int head = 0, tail = 0;
                queue[tail++] = start;
                seen[start] = true;
                int x0 = x, x1 = x, y0 = y, y1 = y;
                while (head < tail)
                {
                    int idx = queue[head++], cx = idx % width, cy = idx / width;
                    if (cx < x0) x0 = cx;
                    if (cx > x1) x1 = cx;
                    if (cy < y0) y0 = cy;
                    if (cy > y1) y1 = cy;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int ny = cy + dy;
                        if ((uint)ny >= (uint)height) continue;
                        int nrow = ny * width;
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = cx + dx;
                            if ((uint)nx >= (uint)width) continue;
                            int nidx = nrow + nx;
                            if (ink[nidx] && !seen[nidx]) { seen[nidx] = true; queue[tail++] = nidx; }
                        }
                    }
                }
                if (x1 - x0 + 1 <= maxGlyph && y1 - y0 + 1 <= maxGlyph) blobs.Add((x0, y0, x1, y1, tail));
            }

        // Merge tiny neighbouring pieces of a split glyph (such as a two-piece restore icon) without joining separate buttons.
        int mergeGap = Math.Max(2, (int)Math.Ceiling(2 * scale)), maxMerged = (int)Math.Ceiling(16 * scale);
        bool merged = true;
        while (merged)
        {
            merged = false;
            for (int i = 0; i < blobs.Count && !merged; i++)
                for (int j = i + 1; j < blobs.Count; j++)
                {
                    var a = blobs[i]; var b = blobs[j];
                    int gx = Math.Max(0, Math.Max(a.X0 - b.X1 - 1, b.X0 - a.X1 - 1));
                    int gy = Math.Max(0, Math.Max(a.Y0 - b.Y1 - 1, b.Y0 - a.Y1 - 1));
                    if (gx > mergeGap || gy > mergeGap) continue;
                    int nx0 = Math.Min(a.X0, b.X0), ny0 = Math.Min(a.Y0, b.Y0), nx1 = Math.Max(a.X1, b.X1), ny1 = Math.Max(a.Y1, b.Y1);
                    if (nx1 - nx0 + 1 <= maxMerged && ny1 - ny0 + 1 <= maxMerged)
                    {
                        blobs[i] = (nx0, ny0, nx1, ny1, a.Count + b.Count);
                        blobs.RemoveAt(j);
                        merged = true;
                        break;
                    }
                }
        }

        bool HasInk(double fx, double fy, int rad = 1)
        {
            int cx = (int)Math.Round(fx), cy = (int)Math.Round(fy);
            int xa = Math.Max(0, cx - rad), xb = Math.Min(width - 1, cx + rad);
            int ya = Math.Max(0, cy - rad), yb = Math.Min(height - 1, cy + rad);
            for (int y = ya; y <= yb; y++)
                for (int x = xa; x <= xb; x++)
                    if (ink[y * width + x]) return true;
            return false;
        }

        bool CleanRing(int x0, int y0, int x1, int y1)
        {
            int pad = Math.Max(2, (int)Math.Round(2.5 * scale));
            int rx0 = x0 - pad, ry0 = y0 - pad, rx1 = x1 + pad, ry1 = y1 + pad;
            if (rx0 < 0 || ry0 < 0 || rx1 >= width || ry1 >= height) return false;
            int tot = 0, clean = 0;
            for (int x = rx0; x <= rx1; x++)
            {
                tot += 2;
                if (!ink[ry0 * width + x]) clean++;
                if (!ink[ry1 * width + x]) clean++;
            }
            for (int y = ry0 + 1; y < ry1; y++)
            {
                tot += 2;
                if (!ink[y * width + rx0]) clean++;
                if (!ink[y * width + rx1]) clean++;
            }
            return tot > 0 && clean * 20 >= tot * 17; // >= 85% clean background around the glyph
        }

        bool IsCloseX((int X0, int Y0, int X1, int Y1, int Count) b)
        {
            int bw = b.X1 - b.X0 + 1, bh = b.Y1 - b.Y0 + 1;
            double cx = (b.X0 + b.X1) / 2.0, cy = (b.Y0 + b.Y1) / 2.0;
            if (bw < 6 * scale || bw > 15 * scale || bh < 6 * scale || bh > 15 * scale) return false;
            if (Math.Abs(bw - bh) > Math.Max(2, 2.5 * scale)) return false;
            if (cx < width - 58 * scale || cx > width - 6 * scale || cy < 6 * scale || cy > 50 * scale) return false;
            if (!HasInk(cx, cy, 1)) return false;
            double rx = (bw - 1) / 2.0, ry = (bh - 1) / 2.0;
            int d1 = 0, d2 = 0;
            for (int k = 0; k < 9; k++)
            {
                double t = -0.9 + 1.8 * k / 8.0;
                if (HasInk(cx + t * rx, cy + t * ry, 1)) d1++;
                if (HasInk(cx + t * rx, cy - t * ry, 1)) d2++;
            }
            if (d1 < 7 || d2 < 7) return false;
            int edges = (HasInk(cx, b.Y0, 1) ? 1 : 0) + (HasInk(cx, b.Y1, 1) ? 1 : 0) + (HasInk(b.X0, cy, 1) ? 1 : 0) + (HasInk(b.X1, cy, 1) ? 1 : 0);
            return edges <= 1 && CleanRing(b.X0, b.Y0, b.X1, b.Y1);
        }

        bool IsMaxBox((int X0, int Y0, int X1, int Y1, int Count) b)
        {
            int bw = b.X1 - b.X0 + 1, bh = b.Y1 - b.Y0 + 1;
            if (bw < 6 * scale || bw > 16 * scale || bh < 6 * scale || bh > 16 * scale) return false;
            if (Math.Abs(bw - bh) > Math.Max(3, 3 * scale)) return false;
            if (b.Count * 10 > bw * bh * 7) return false; // hollow or restore icon, not a solid square
            int top = 0, bot = 0, lft = 0, rgt = 0;
            int band = Math.Min(3, bh), side = Math.Min(3, bw);
            for (int x = b.X0; x <= b.X1; x++)
            {
                bool t = false, bo = false;
                for (int d = 0; d < band; d++) { t |= ink[(b.Y0 + d) * width + x]; bo |= ink[(b.Y1 - d) * width + x]; }
                if (t) top++;
                if (bo) bot++;
            }
            for (int y = b.Y0; y <= b.Y1; y++)
            {
                bool l = false, r = false;
                for (int d = 0; d < side; d++) { l |= ink[y * width + (b.X0 + d)]; r |= ink[y * width + (b.X1 - d)]; }
                if (l) lft++;
                if (r) rgt++;
            }
            int sides = (top * 20 >= bw * 11 ? 1 : 0) + (bot * 20 >= bw * 11 ? 1 : 0) + (lft * 20 >= bh * 11 ? 1 : 0) + (rgt * 20 >= bh * 11 ? 1 : 0);
            return sides >= 3 && CleanRing(b.X0, b.Y0, b.X1, b.Y1);
        }

        bool IsMinDash((int X0, int Y0, int X1, int Y1, int Count) b, int closeW, double cyClose)
        {
            int bw = b.X1 - b.X0 + 1, bh = b.Y1 - b.Y0 + 1;
            double cy = (b.Y0 + b.Y1) / 2.0;
            if (bw < 6 * scale || bw > 16 * scale || bh < 1 || bh > Math.Max(3, (int)Math.Ceiling(3 * scale))) return false;
            if (bw < 2.5 * bh || Math.Abs(bw - closeW) > 4 * scale) return false;
            if (cy < cyClose - 3 * scale || cy > cyClose + 8 * scale) return false;
            int covered = 0;
            for (int x = b.X0; x <= b.X1; x++)
                for (int y = b.Y0; y <= b.Y1; y++)
                    if (ink[y * width + x]) { covered++; break; }
            return covered * 4 >= bw * 3 && CleanRing(b.X0, b.Y0, b.X1, b.Y1);
        }

        // Prefer the rightmost valid (—, ☐/❐, ✕) triple.
        var closes = blobs.Where(IsCloseX).OrderByDescending(b => b.X0 + b.X1);
        foreach (var cb in closes)
        {
            double cx = (cb.X0 + cb.X1) / 2.0, cy = (cb.Y0 + cb.Y1) / 2.0;
            int cw = cb.X1 - cb.X0 + 1;
            foreach (var mb in blobs)
            {
                if (mb == cb) continue;
                double mx = (mb.X0 + mb.X1) / 2.0, my = (mb.Y0 + mb.Y1) / 2.0, step = cx - mx;
                if (step < 22 * scale || step > 60 * scale || Math.Abs(my - cy) > 3 * scale || !IsMaxBox(mb)) continue;
                foreach (var nb in blobs)
                {
                    if (nb == cb || nb == mb) continue;
                    double nx = (nb.X0 + nb.X1) / 2.0;
                    if (Math.Abs((mx - nx) - step) > Math.Max(3, 3 * scale) || !IsMinDash(nb, cw, cy)) continue;
                    int first = originX + (int)Math.Round(nx), between = originX + (int)Math.Round(mx), last = originX + (int)Math.Round(cx), midY = originY + (int)Math.Round(cy);
                    int s = Math.Max(1, (int)Math.Round(step));
                    int halfH = Math.Min(midY - shown.Top, (int)Math.Round(20 * scale));
                    int top = Math.Max(shown.Top, midY - halfH), bottom = Math.Min(shown.Bottom, midY + halfH);
                    if (bottom - top < 8) continue;
                    int left = Math.Max(shown.Left, first - s / 2);
                    int right = shown.Right - last <= s ? shown.Right : Math.Min(shown.Right, last + s / 2);
                    return new TitleButtons(left, top, right, bottom, first, between, last, false, 0, Edge(shown, scale));
                }
            }
        }
        return null;
    }

    /// <summary>
    /// What is seen of a window from the Store. Its title row begins below the line around it, and when it fills the screen, below the
    /// edge that is outside of the screen then, which Windows counts as shown at the top only.
    /// </summary>
    public static RECT Seen(RECT window, RECT shown, bool full) => shown with { Top = shown.Top + (full ? window.Right - shown.Right : 1) };

    /// <summary>The outermost place that is still inside, between one that is not and one that is.</summary>
    static int Border(int outside, int inside, Func<int, bool> within)
    {
        while (Math.Abs(outside - inside) > 1)
        {
            int middle = (outside + inside) / 2;
            if (within(middle)) inside = middle;
            else outside = middle;
        }
        return inside;
    }

    /// <summary>Behind the line that Windows draws around it.</summary>
    static int Edge(RECT shown, double scale) => shown.Left + (int)Math.Ceiling(scale);

    // ---- what goes over them -------------------------------------------------------------------------

    /// <summary>So much of the title row is covered with its own ground that none of the signs shows.</summary>
    public static RECT Patch(TitleButtons b, double scale)
    {
        int reach = (int)(Reach * scale);
        return new RECT { Left = Narrow(b, scale) ? b.Edge : Math.Max(b.Left, b.First - reach), Top = Math.Max(b.Top, b.Middle - reach), Right = Math.Min(b.Right, b.Last + reach + 1), Bottom = Math.Min(b.Bottom, b.Middle + reach + 1) };
    }

    /// <summary>In a window that is hardly wider than its buttons the first sign stands on the icon, or is cut by the edge. Then everything up to there is covered.</summary>
    static bool Narrow(TitleButtons b, double scale) => b.First - (Reach + Icon) * scale < b.Edge;

    /// <summary>
    /// How the signs are covered with live pictures of the ground beside them, two pixels wide and drawn out. In a window that rests
    /// each sign gets the ground at its left, and in steps more and more of that at its right on top of it. So nothing is to be seen
    /// even where the title row has a picture. While the window moves, its picture can be a step ahead of ours or behind it. Then
    /// nothing is left free between the signs, and the ground comes from half way between two of them, where it hits neither even so.
    /// </summary>
    /// <returns>First one for each sign, the same in both cases, so that at no moment one is free; then what goes on top of them.</returns>
    public static Piece[] Pieces(TitleButtons b, double scale, bool moves)
    {
        RECT all = Patch(b, scale);
        RECT Part(int left, int right) => new() { Left = left, Top = all.Top, Right = right, Bottom = all.Bottom };
        Piece Strip(int left, int right, int ground, int opacity = 255) => new(Part(left, right), Part(ground, ground + 2), (byte)opacity);
        int[] signs = b.Single ? [b.Last] : b.Between > TitleButtons.Unknown ? [b.First, b.Between, b.Last] : [b.First, b.Last];
        int reach = (int)(Reach * scale), end = signs.Length - 1, begins = 2 * b.Last - b.Right; // the button that closes begins there
        int Half(int i) => i == end - 1 ? begins - 3 : (signs[i] + signs[i + 1]) / 2;
        if (b.Between == TitleButtons.Unknown || moves && b.Single || signs.Zip(signs.Skip(1)).Any(two => two.Second - two.First < 2 * reach + 6)) return [Strip(all.Left, all.Right, begins - 3)];
        if (moves) return [.. signs.Select((_, i) => Strip(i == 0 ? all.Left : Half(i - 1), i == end ? all.Right : Half(i), Half(Math.Min(i, end - 1))))];
        int plain = !b.Single && Narrow(b, scale) ? 1 : 0; // the first one has no ground at its left
        var pieces = signs.Select((sign, i) => i < plain ? Strip(all.Left, Math.Max(sign + reach + 1, b.Edge + (int)(Icon * scale)), Half(i)) : Strip(sign - reach, sign + reach + 1, sign - reach - 2)).ToList();
        foreach (Piece one in pieces.Skip(plain).ToArray())
            for (int i = 0; i < Steps; i++)
                pieces.Add(Strip(one.To.Left + one.To.Width * i / Steps, one.To.Left + one.To.Width * (i + 1) / Steps, one.To.Right, 255 * (2 * i + 1) / (2 * Steps)));
        return [.. pieces];
    }

    /// <summary>In the title row beside the last sign, where neither the program has anything nor we.</summary>
    public static int Free(RECT patch, RECT shown) => (patch.Right + shown.Right) / 2 - 1;

    /// <summary>All the place of the program's buttons up to the edge of the window. The round ones stand in it, and it takes the mouse.</summary>
    public static RECT Discs(TitleButtons b, RECT shown, double scale)
    {
        // Flush with the top edge of the window when the buttons sit in the top title bar so moving off the Menu Bar never hits an uncovered sliver of native Close.
        int top = b.Top > shown.Top && b.Top - shown.Top <= (int)Math.Ceiling(28 * scale) ? shown.Top : b.Top;
        return new() { Left = Math.Max(shown.Left, Math.Min(b.Left - 2, shown.Right - ExplorerCorner.RightWidth(b.Single, scale))), Top = top, Right = shown.Right, Bottom = b.Bottom };
    }
}
