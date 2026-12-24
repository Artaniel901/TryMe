namespace TryMe;

/// <summary>Pixel fixes for shell icons (32-bit BGRA rows), kept apart from WPF so they can be tested.</summary>
public static class IconPixels
{
    /// <summary>
    /// WPF draws icons as premultiplied BGRA (colour already scaled by alpha). The shell sometimes
    /// hands back plain BGRA instead; drawn as if premultiplied, the soft edge pixels come out too
    /// bright and the icon gets a light, jagged rim. A premultiplied pixel can never have a colour
    /// above its alpha, so one such pixel proves the image is plain: then scale every pixel.
    /// Returns true when the pixels were converted.
    /// </summary>
    public static bool EnsurePremultiplied(byte[] bgra)
    {
        bool plain = false;
        for (int i = 0; i + 3 < bgra.Length && !plain; i += 4)
        {
            byte a = bgra[i + 3];
            plain = bgra[i] > a || bgra[i + 1] > a || bgra[i + 2] > a;
        }
        if (!plain) return false;
        for (int i = 0; i + 3 < bgra.Length; i += 4)
        {
            int a = bgra[i + 3];
            if (a == 255) continue;
            bgra[i] = (byte)((bgra[i] * a + 127) / 255);
            bgra[i + 1] = (byte)((bgra[i + 1] * a + 127) / 255);
            bgra[i + 2] = (byte)((bgra[i + 2] * a + 127) / 255);
        }
        return true;
    }

    /// <summary>
    /// Windows puts an icon that is smaller than the size asked for in the middle of a thin, faint
    /// frame. It is not the app's, so it goes. No icon has a faint line of its own along its whole edge
    /// with nothing behind it. Returns true when there was a frame.
    /// </summary>
    public static bool DropFrame(byte[] bgra, int width, int height)
    {
        bool Ring(int at, int least, int most)
        {
            for (int y = at; y < height - at; y++)
                for (int x = at; x < width - at; x += y == at || y == height - 1 - at ? 1 : Math.Max(1, width - 1 - 2 * at))
                    if (bgra[(y * width + x) * 4 + 3] is var alpha && (alpha < least || alpha > most)) return false;
            return true;
        }

        int inside = 0, thickest = Math.Min(width, height) / 16;
        while (inside <= thickest && Ring(inside, 1, 80)) inside++;
        if (inside == 0 || inside > thickest || !Ring(inside, 0, 0)) return false;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                if (x < inside || y < inside || x >= width - inside || y >= height - inside) Array.Clear(bgra, (y * width + x) * 4, 4);
        return true;
    }
}
