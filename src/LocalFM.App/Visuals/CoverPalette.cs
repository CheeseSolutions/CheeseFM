namespace LocalFM.App.Visuals;

/// <summary>Picks an accent colour from cover art that reads well on the app's dark background.</summary>
public static class CoverPalette
{
    /// <summary>
    /// <paramref name="rgba"/> is a small (e.g. 48×48) RGBA8888 image. Returns null for covers without a clear
    /// colour (greyscale, near-black), so the default accent stays.
    /// </summary>
    public static (byte R, byte G, byte B)? Accent(ReadOnlySpan<byte> rgba)
    {
        const int buckets = 24;
        Span<double> weight = stackalloc double[buckets];
        Span<double> sumR = stackalloc double[buckets], sumG = stackalloc double[buckets], sumB = stackalloc double[buckets];
        int pixels = 0;
        double chromatic = 0;
        for (int i = 0; i + 3 < rgba.Length; i += 4)
        {
            if (rgba[i + 3] < 128) continue;
            pixels++;
            double r = rgba[i] / 255.0, g = rgba[i + 1] / 255.0, b = rgba[i + 2] / 255.0;
            var (h, s, v) = Hsv(r, g, b);
            if (s < 0.25 || v < 0.2) continue;
            // Prefer vivid, mid-to-bright colours over dark or washed-out ones.
            double w = s * s * (1 - Math.Abs(v - 0.7));
            int k = (int)(h / 360 * buckets) % buckets;
            weight[k] += w;
            sumR[k] += r * w; sumG[k] += g * w; sumB[k] += b * w;
            chromatic += w;
        }
        if (pixels == 0 || chromatic / pixels < 0.02) return null;

        // The strongest hue, smoothed with its neighbours (hues near a bucket edge should not split).
        int best = 0;
        double bestW = -1;
        for (int k = 0; k < buckets; k++)
        {
            double w = weight[k] + 0.5 * (weight[(k + 1) % buckets] + weight[(k + buckets - 1) % buckets]);
            if (w > bestW) { bestW = w; best = k; }
        }
        if (weight[best] <= 0) return null;
        double cr = sumR[best] / weight[best], cg = sumG[best] / weight[best], cb = sumB[best] / weight[best];

        // Readable on #111114 with white text on top: keep saturation lively and lightness in a narrow band.
        var (hue, sat, light) = Hsl(cr, cg, cb);
        sat = Math.Clamp(sat, 0.45, 0.85);
        light = Math.Clamp(light, 0.52, 0.66);
        var (rr, gg, bb) = FromHsl(hue, sat, light);
        return ((byte)Math.Round(rr * 255), (byte)Math.Round(gg * 255), (byte)Math.Round(bb * 255));
    }

    /// <summary>
    /// The colours of a lyric video made from a cover: the cover's strongest colour, a second one that differs
    /// from it (the cover's own when it has one, otherwise a neighbour on the colour wheel), a near-white for
    /// plain words and a dark tone for the backdrop. All are kept readable on the dark stage.
    /// </summary>
    public static StagePalette Palette(ReadOnlySpan<byte> rgba)
    {
        if (Accent(rgba) is not { } accent) return StagePalette.Default;
        var (hue, sat, _) = Hsl(accent.R / 255.0, accent.G / 255.0, accent.B / 255.0);

        // The strongest colour at least 50 degrees away from the first.
        const int buckets = 24;
        Span<double> weight = stackalloc double[buckets];
        Span<double> sumR = stackalloc double[buckets], sumG = stackalloc double[buckets], sumB = stackalloc double[buckets];
        double near = 0;
        for (int i = 0; i + 3 < rgba.Length; i += 4)
        {
            if (rgba[i + 3] < 128) continue;
            double r = rgba[i] / 255.0, g = rgba[i + 1] / 255.0, b = rgba[i + 2] / 255.0;
            var (h, s, v) = Hsv(r, g, b);
            if (s < 0.25 || v < 0.2) continue;
            double w = s * s * (1 - Math.Abs(v - 0.7));
            double apart = Math.Abs(h - hue);
            if (apart > 180) apart = 360 - apart;
            if (apart < 50) { near += w; continue; }
            int k = (int)(h / 360 * buckets) % buckets;
            weight[k] += w;
            sumR[k] += r * w; sumG[k] += g * w; sumB[k] += b * w;
        }
        int best = 0;
        for (int k = 1; k < buckets; k++) if (weight[k] > weight[best]) best = k;

        double secondHue, secondSat;
        if (weight[best] > near * 0.12 && weight[best] > 0)
            (secondHue, secondSat, _) = Hsl(sumR[best] / weight[best], sumG[best] / weight[best], sumB[best] / weight[best]);
        else
            (secondHue, secondSat) = ((hue + 40) % 360, sat);
        return StagePalette.From(hue, sat, secondHue, secondSat);
    }

    private static (double H, double S, double V) Hsv(double r, double g, double b)
    {
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        double h = d == 0 ? 0 : max == r ? 60 * (((g - b) / d) % 6) : max == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
        if (h < 0) h += 360;
        return (h, max == 0 ? 0 : d / max, max);
    }

    public static (double H, double S, double L) Hsl(double r, double g, double b)
    {
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), l = (max + min) / 2, d = max - min;
        if (d == 0) return (0, 0, l);
        double s = d / (1 - Math.Abs(2 * l - 1));
        double h = max == r ? 60 * (((g - b) / d) % 6) : max == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
        if (h < 0) h += 360;
        return (h, s, l);
    }

    public static (double R, double G, double B) FromHsl(double h, double s, double l)
    {
        double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2;
        var (r, g, b) = h switch
        {
            < 60 => (c, x, 0.0), < 120 => (x, c, 0.0), < 180 => (0.0, c, x),
            < 240 => (0.0, x, c), < 300 => (x, 0.0, c), _ => (c, 0.0, x),
        };
        return (r + m, g + m, b + m);
    }
}

/// <summary>A colour, 8 bits per channel.</summary>
public readonly record struct Rgb(byte R, byte G, byte B);

/// <summary>
/// The colours of the kinetic lyrics stage. <see cref="Ink"/> is for plain words, <see cref="Primary"/> and
/// <see cref="Secondary"/> for the words that matter, <see cref="Wash"/> for the glow behind everything.
/// </summary>
public readonly record struct StagePalette(Rgb Ink, Rgb Primary, Rgb Secondary, Rgb Wash)
{
    /// <summary>For songs without a cover, or with a colourless one: the app's own accent.</summary>
    public static readonly StagePalette Default = From(344, 0.69, 24, 0.75);

    public static StagePalette From(double hue, double saturation, double secondHue, double secondSaturation)
    {
        static Rgb Make(double h, double s, double l)
        {
            var (r, g, b) = CoverPalette.FromHsl((h % 360 + 360) % 360, Math.Clamp(s, 0, 1), l);
            return new Rgb((byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255));
        }
        return new StagePalette(
            Ink: Make(hue, 0.3, 0.96),
            Primary: Make(hue, Math.Clamp(saturation, 0.5, 0.9), 0.68),
            Secondary: Make(secondHue, Math.Clamp(secondSaturation, 0.45, 0.85), 0.74),
            Wash: Make(hue, Math.Clamp(saturation, 0.35, 0.7), 0.3));
    }

    /// <summary>
    /// The stage in the colours the song itself names (most-named first), where it names any: its words
    /// that matter take the first, and with black among them the glow behind everything all but goes out.
    /// </summary>
    public StagePalette Named(ReadOnlySpan<Rgb> colours)
    {
        bool black = false;
        Rgb? first = null, second = null;
        foreach (var c in colours)
        {
            if (c.R + c.G + c.B < 60) black = true;
            else if (first is null) first = c;
            else second ??= c;
        }
        if (first is not { } main) return black ? this with { Wash = Scale(Wash, 0.3) } : this;
        var (h, s, _) = CoverPalette.Hsl(main.R / 255.0, main.G / 255.0, main.B / 255.0);
        // White, silver, grey: no hue to build on.
        if (s < 0.25) return this with { Primary = main, Secondary = second ?? Secondary, Wash = black ? new Rgb(14, 14, 16) : new Rgb(66, 70, 78) };
        var made = From(h, s, h, s * 0.7);
        return made with { Primary = main, Secondary = second ?? made.Secondary, Wash = black ? Scale(main, 0.3) : made.Wash };
    }

    private static Rgb Scale(Rgb c, double by) => new((byte)(c.R * by), (byte)(c.G * by), (byte)(c.B * by));
}
