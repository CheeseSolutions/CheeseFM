namespace LocalFM.App.Kinetic;

/// <summary>Measures text for layout. The UI implements it with the real fonts; tests with a fixed-width one.</summary>
public interface ITextMeasurer
{
    /// <summary>Width of <paramref name="text"/> set in font number <paramref name="font"/> at <paramref name="size"/> pixels.</summary>
    float Width(string text, int font, float size);
    /// <summary>Height of a capital letter as a fraction of the font size.</summary>
    float CapHeight(int font);
}

/// <summary>
/// Where a word rests on stage: left edge and baseline in pixels, and the size it is set in. <see cref="Row"/>
/// counts rows from the top; <see cref="Big"/> marks the headline word of a scene that has one.
/// </summary>
public readonly record struct Placement(float X, float Baseline, float Size, float Width, int Font, int Row = 0, bool Big = false);

/// <summary>
/// Turns a scene into positions for a stage of a given size. The director does not know the stage or the
/// fonts; this runs again whenever the window changes size.
/// </summary>
public static class SceneLayout
{
    public static Placement[] Layout(Scene scene, float width, float height, ITextMeasurer m)
    {
        var words = scene.Words;
        var result = new Placement[words.Length];
        if (words.Length == 0 || width < 50 || height < 50) return result;

        // Kept clear: the header with the mode picker above, the cover and title block below.
        float left = width * 0.08f, right = width * 0.92f;
        float top = Math.Max(height * 0.13f, 84), bottom = height - Math.Max(height * 0.17f, 112);
        if (bottom - top < 60) { top = height * 0.1f; bottom = height * 0.9f; }
        var area = new Area(left, top, right - left, bottom - top);

        // The loud face for headlines, the plainer one for running words.
        int display = (int)scene.DisplayFont, body = (int)scene.BodyFont;
        switch (scene.Template)
        {
            case Template.Punch: Punch(words, area, display, m, result); break;
            case Template.Cascade: Cascade(words, area, body, m, result); break;
            case Template.Contrast: Contrast(words, area, display, body, m, result); break;
            case Template.Title: Title(words, area, display, body, m, result); break;
            case Template.Typewriter: Typewriter(words, area, body, m, result); break;
            case Template.Split: Split(words, area, display, m, result); break;
            // Turned on stage: leave room for the corners.
            case Template.Tilt: Stack(words, 0, words.Length, Inset(area, 0.84f), display, m, result); break;
            case Template.Ambient: Stack(words, 0, words.Length, Inset(area, 0.9f), display, m, result); break;
            default: Stack(words, 0, words.Length, area, display, m, result); break;
        }
        return result;
    }

    private readonly record struct Area(float X, float Y, float Width, float Height)
    {
        public float CentreX => X + Width / 2;
        public float CentreY => Y + Height / 2;
    }

    private static Area Inset(Area a, float keep) =>
        new(a.X + a.Width * (1 - keep) / 2, a.Y + a.Height * (1 - keep) / 2, a.Width * keep, a.Height * keep);

    private static float Space(ITextMeasurer m, int font, float size) => Math.Max(m.Width(" ", font, size), size * 0.2f);

    /// <summary>Width of words [from, to) on one row.</summary>
    private static float RowWidth(WordCue[] words, int from, int to, int font, float size, ITextMeasurer m)
    {
        float w = 0;
        for (int i = from; i < to; i++) w += m.Width(words[i].Text, font, size);
        return w + Space(m, font, size) * Math.Max(0, to - from - 1);
    }

    /// <summary>Sets words [from, to) on one row starting at <paramref name="x"/>.</summary>
    private static void SetRow(WordCue[] words, int from, int to, float x, float baseline, int font, float size, ITextMeasurer m, Placement[] into, int row = 0)
    {
        float space = Space(m, font, size);
        for (int i = from; i < to; i++)
        {
            float w = m.Width(words[i].Text, font, size);
            into[i] = new Placement(x, baseline, size, w, font, row);
            x += w + space;
        }
    }

    /// <summary>Splits words [from, to) into rows of about the same number of letters. Returns each row's end.</summary>
    private static int[] Rows(WordCue[] words, int from, int to, int rows)
    {
        rows = Math.Clamp(rows, 1, to - from);
        int letters = 0;
        for (int i = from; i < to; i++) letters += words[i].Text.Length + 1;
        var ends = new int[rows];
        int at = from, used = 0;
        for (int r = 0; r < rows; r++)
        {
            int target = letters * (r + 1) / rows;
            // Leave at least one word for every row still to come.
            int lastAllowed = to - (rows - 1 - r);
            int end = at + 1;
            used += words[at].Text.Length + 1;
            while (end < lastAllowed && used + (words[end].Text.Length + 1) / 2 <= target)
            {
                used += words[end].Text.Length + 1;
                end++;
            }
            if (r == rows - 1) end = to;
            ends[r] = end;
            at = end;
        }
        return ends;
    }

    /// <summary>A poster block: every row stretched to the same width, so short rows come out large.</summary>
    private static void Stack(WordCue[] words, int from, int to, Area area, int font, ITextMeasurer m, Placement[] into)
    {
        int n = to - from;
        var ends = Rows(words, from, to, n <= 3 ? 1 : n <= 6 ? 2 : n <= 10 ? 3 : 4);
        float cap = m.CapHeight(font);
        float block = Math.Min(area.Width, area.Height * 1.9f);
        float maxSize = area.Height * 0.46f / cap;
        var sizes = new float[ends.Length];
        float total = 0;
        for (int r = 0, start = from; r < ends.Length; start = ends[r], r++)
        {
            sizes[r] = Math.Min(block / RowWidth(words, start, ends[r], font, 1, m), maxSize);
            total += sizes[r] * cap + (r > 0 ? Gap(sizes[r - 1], sizes[r]) : 0);
        }
        if (total > area.Height)
        {
            float shrink = area.Height / total;
            for (int r = 0; r < sizes.Length; r++) sizes[r] *= shrink;
            total = area.Height;
        }
        float y = area.CentreY - total / 2;
        for (int r = 0, start = from; r < ends.Length; start = ends[r], r++)
        {
            if (r > 0) y += Gap(sizes[r - 1], sizes[r]);
            y += sizes[r] * cap;
            float w = RowWidth(words, start, ends[r], font, sizes[r], m);
            SetRow(words, start, ends[r], area.CentreX - w / 2, y, font, sizes[r], m, into, r);
        }
    }

    private static float Gap(float above, float below) => Math.Min(above, below) * 0.2f;

    /// <summary>Every word alone in the middle, as large as fits.</summary>
    private static void Punch(WordCue[] words, Area area, int font, ITextMeasurer m, Placement[] into)
    {
        float cap = m.CapHeight(font);
        for (int i = 0; i < words.Length; i++)
        {
            float size = Math.Min(area.Width * 0.9f / m.Width(words[i].Text, font, 1), area.Height * 0.62f / cap);
            float w = m.Width(words[i].Text, font, size);
            into[i] = new Placement(area.CentreX - w / 2, area.CentreY + size * cap / 2, size, w, font, 0, true);
        }
    }

    /// <summary>Rows that step down and to the right.</summary>
    private static void Cascade(WordCue[] words, Area area, int font, ITextMeasurer m, Placement[] into)
    {
        int perRow = words.Length <= 5 ? 1 : 2;
        int rows = (words.Length + perRow - 1) / perRow;
        float cap = m.CapHeight(font), pitch = cap + 0.42f;
        float widest = 0;
        for (int r = 0; r < rows; r++) widest = Math.Max(widest, RowWidth(words, r * perRow, Math.Min(words.Length, (r + 1) * perRow), font, 1, m));
        float size = Math.Min(Math.Min(area.Height / (rows * pitch), area.Width * 0.7f / widest), area.Height * 0.2f / cap);
        float step = rows > 1 ? Math.Min((area.Width - widest * size) / (rows - 1), size * 0.7f) : 0;
        float x = area.CentreX - (widest * size + step * (rows - 1)) / 2;
        float y = area.CentreY - rows * pitch * size / 2 + (pitch - cap) * size / 2;
        for (int r = 0; r < rows; r++)
            SetRow(words, r * perRow, Math.Min(words.Length, (r + 1) * perRow), x + step * r, y + r * pitch * size + cap * size, font, size, m, into, r);
    }

    /// <summary>The most emphasised word large, the words before and after it small, lined up on its left edge.</summary>
    private static void Contrast(WordCue[] words, Area area, int display, int body, ITextMeasurer m, Placement[] into)
    {
        int hero = 0;
        // Between equally emphasised words the longer one makes the better headline.
        for (int i = 1; i < words.Length; i++)
            if (words[i].Emphasis > words[hero].Emphasis + 0.01f
                || (Math.Abs(words[i].Emphasis - words[hero].Emphasis) <= 0.01f && words[i].Text.Length > words[hero].Text.Length)) hero = i;
        float capBig = m.CapHeight(display), capSmall = m.CapHeight(body);
        float block = Math.Min(area.Width * 0.86f, area.Height * 1.8f);
        float big = Math.Min(block / m.Width(words[hero].Text, display, 1), area.Height * 0.5f / capBig);
        float heroWidth = m.Width(words[hero].Text, display, big);
        float SmallSize(int from, int to) => from >= to ? 0
            : Math.Min(Math.Min(Math.Max(heroWidth, block * 0.6f) / RowWidth(words, from, to, body, 1, m), big * 0.3f), area.Height * 0.11f / capSmall);
        float before = SmallSize(0, hero), after = SmallSize(hero + 1, words.Length);
        float gap = big * 0.14f;
        float total = big * capBig + (before > 0 ? before * capSmall + gap : 0) + (after > 0 ? after * capSmall + gap : 0);
        float x = area.CentreX - heroWidth / 2, y = area.CentreY - total / 2;
        if (before > 0)
        {
            y += before * capSmall;
            SetRow(words, 0, hero, x, y, body, before, m, into);
            y += gap;
        }
        y += big * capBig;
        into[hero] = new Placement(x, y, big, heroWidth, display, 1, true);
        if (after > 0)
        {
            y += gap + after * capSmall;
            SetRow(words, hero + 1, words.Length, x, y, body, after, m, into, 2);
        }
    }

    /// <summary>The title as a block, the artist (the last word, flagged as backing) small beneath it.</summary>
    private static void Title(WordCue[] words, Area area, int display, int body, ITextMeasurer m, Placement[] into)
    {
        int titleEnd = words.Length;
        if (words[^1].Flags.HasFlag(WordFlags.Backing) && words.Length > 1) titleEnd--;
        float small = titleEnd < words.Length ? Math.Min(area.Height * 0.07f, area.Width * 0.7f / m.Width(words[^1].Text, body, 1)) : 0;
        float below = small > 0 ? small * 2.2f : 0;
        Stack(words, 0, titleEnd, new Area(area.X + area.Width * 0.1f, area.Y + area.Height * 0.14f, area.Width * 0.8f, area.Height * 0.72f - below), display, m, into);
        if (small <= 0) return;
        float lowest = 0;
        for (int i = 0; i < titleEnd; i++) lowest = Math.Max(lowest, into[i].Baseline);
        float w = m.Width(words[^1].Text, body, small);
        into[^1] = new Placement(area.CentreX - w / 2, lowest + small * 1.2f + small * m.CapHeight(body), small, w, body, 9);
    }

    /// <summary>Rows of the same size, starting from the same left edge, like typed text.</summary>
    private static void Typewriter(WordCue[] words, Area area, int font, ITextMeasurer m, Placement[] into)
    {
        int n = words.Length;
        var ends = Rows(words, 0, n, n <= 3 ? 1 : n <= 7 ? 2 : n <= 11 ? 3 : 4);
        float cap = m.CapHeight(font), pitch = cap + 0.55f;
        float widest = 0;
        for (int r = 0, start = 0; r < ends.Length; start = ends[r], r++) widest = Math.Max(widest, RowWidth(words, start, ends[r], font, 1, m));
        float size = Math.Min(Math.Min(area.Width * 0.84f / widest, area.Height / (ends.Length * pitch)), area.Height * 0.17f / cap);
        float x = area.CentreX - widest * size / 2;
        float y = area.CentreY - ends.Length * pitch * size / 2 + (pitch - cap) * size / 2;
        for (int r = 0, start = 0; r < ends.Length; start = ends[r], r++)
            SetRow(words, start, ends[r], x, y + r * pitch * size + cap * size, font, size, m, into, r);
    }

    /// <summary>Two rows of the same size, the upper pushed to the left and the lower to the right.</summary>
    private static void Split(WordCue[] words, Area area, int font, ITextMeasurer m, Placement[] into)
    {
        var ends = Rows(words, 0, words.Length, 2);
        float cap = m.CapHeight(font);
        float upper = RowWidth(words, 0, ends[0], font, 1, m), lower = RowWidth(words, ends[0], words.Length, font, 1, m);
        float block = Math.Min(area.Width * 0.94f, area.Height * 2.2f);
        // The shorter row overlaps the longer by about two thirds of its own length.
        float span = Math.Max(upper, lower) + Math.Min(upper, lower) * 0.35f;
        float size = Math.Min(block / span, area.Height * 0.3f / cap);
        float gap = size * 0.24f, total = 2 * size * cap + gap;
        float left = area.CentreX - span * size / 2, top = area.CentreY - total / 2;
        SetRow(words, 0, ends[0], left, top + size * cap, font, size, m, into, 0);
        SetRow(words, ends[0], words.Length, left + (span - lower) * size, top + total, font, size, m, into, 1);
    }
}
