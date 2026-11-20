namespace LocalFM.App.Kinetic;

/// <summary>
/// Decides what the lyric video does: which arrangement each line gets and when it is on stage. Everything
/// follows from the song (its lyrics, its audio analysis and a seed made from them), so the same song always
/// gets the same video, and a line that comes back (a chorus) looks the same each time.
/// </summary>
public static class Director
{
    /// <summary>How long before its first word a scene appears.</summary>
    public const double LeadIn = 0.25;
    /// <summary>How long a finished line may stay when nothing follows it.</summary>
    private const double Linger = 1.6;

    /// <summary>A seed that is the same on every run and machine (unlike string.GetHashCode).</summary>
    public static ulong Seed(string text)
    {
        ulong h = 14695981039346656037;
        foreach (char c in text) { h ^= c; h *= 1099511628211; }
        return h;
    }

    public static Timeline Direct(AlignedLyrics lyrics, TrackFeatures? features, string? title, string? artist, ulong seed)
    {
        var scenes = new List<Scene>();
        var lines = lyrics.Lines;
        var chosen = new Dictionary<string, Template>(StringComparer.Ordinal);
        Template? previous = null;

        double firstStart = lines.Length > 0 ? lines[0].Start : double.MaxValue;
        if (!string.IsNullOrWhiteSpace(title) && firstStart > 4)
        {
            double until = lines.Length > 0 ? firstStart - LeadIn - 0.4 : features?.Duration ?? 3600;
            scenes.Add(TitleScene(title, artist, 0.4, until, seed));
        }

        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.Words.Length == 0) continue;
            double start = Math.Max(0, line.Start - LeadIn);
            if (scenes.Count > 0 && start < scenes[^1].End) start = scenes[^1].End;
            double next = i + 1 < lines.Length ? Math.Max(start + 0.3, lines[i + 1].Start - LeadIn) : double.MaxValue;
            double end = Math.Min(next, Math.Max(line.End, line.Start + 0.6) + Linger);

            float intensity = features is null ? 0.5f : Mean(features, line.Start, Math.Max(line.End, line.Start + 0.3));
            ulong lineSeed = Mix(seed ^ (ulong)(line.Index + 1) * 0x9E3779B97F4A7C15);
            string key = LyricText.Normalize(line.Text);
            if (!chosen.TryGetValue(key, out var template))
            {
                template = Choose(line, intensity, previous, lineSeed);
                chosen[key] = template;
            }
            previous = template;

            bool upper = template is not Template.Cascade;
            var words = new WordCue[line.Words.Length];
            for (int w = 0; w < words.Length; w++)
            {
                var word = line.Words[w];
                string text = Clean(line.Text.Substring(word.CharStart, word.CharLength));
                words[w] = new WordCue(upper ? text.ToUpperInvariant() : text, word.Start, word.End, word.Emphasis, word.Flags, !line.LineLevel);
            }
            scenes.Add(new Scene
            {
                Template = template, Start = start, End = end, Words = words, Intensity = intensity,
                // A returning line also repeats its small random choices.
                Seed = Mix(seed ^ Seed(key)), Line = line.Index,
            });
        }
        return new Timeline([.. scenes]);
    }

    private static Scene TitleScene(string title, string? artist, double start, double end, ulong seed)
    {
        var words = new List<WordCue>();
        foreach (var t in LyricText.Words(title))
            words.Add(new WordCue(title.Substring(t.CharStart, t.CharLength).ToUpperInvariant(), start + 0.2, end, 1, WordFlags.Hook, false));
        // The artist goes on its own row, marked as "backing" so the layout sets it small.
        if (!string.IsNullOrWhiteSpace(artist))
            words.Add(new WordCue(artist, start + 0.7, end, 0.2f, WordFlags.Backing, false));
        return new Scene { Template = Template.Title, Start = start, End = Math.Max(end, start + 1), Words = [.. words], Intensity = 0.3f, Seed = Mix(seed) };
    }

    /// <summary>Picks an arrangement that suits the line, never the same as the line before when another fits.</summary>
    private static Template Choose(AlignedLine line, float intensity, Template? previous, ulong seed)
    {
        int n = line.Words.Length;
        double perWord = (line.End - line.Start) / n;
        float top = 0, sum = 0;
        foreach (var w in line.Words) { top = Math.Max(top, w.Emphasis); sum += w.Emphasis; }
        float standsOut = top - sum / n;

        Span<float> weights = stackalloc float[4];
        // Big blocks suit loud passages; a few slow words can each take the whole stage; a quiet line steps
        // down gently; a line with one word that matters gets that word large.
        weights[(int)Template.Stack] = n >= 3 ? 1.0f + intensity : 0.2f;
        weights[(int)Template.Punch] = n <= 4 && perWord >= 0.3 ? (line.LineLevel ? 0.7f : 1.4f) * (0.5f + intensity) : 0;
        weights[(int)Template.Cascade] = n is >= 2 and <= 8 ? 1.6f - intensity : 0.1f;
        // (Not for long lines: the words around the large one would be a row of small print.)
        weights[(int)Template.Contrast] = n is >= 3 and <= 7 ? 0.4f + 3 * standsOut : 0;
        if (previous is { } p && (int)p < 4)
        {
            float others = 0;
            for (int i = 0; i < 4; i++) if (i != (int)p) others += weights[i];
            if (others > 0) weights[(int)p] = 0;
        }
        float total = 0;
        foreach (float w in weights) total += w;
        float pick = (float)(Mix(seed) >> 11) / (1UL << 53) * total;
        for (int i = 0; i < 4; i++)
        {
            pick -= weights[i];
            if (pick <= 0 && weights[i] > 0) return (Template)i;
        }
        return Template.Stack;
    }

    private static float Mean(TrackFeatures f, double from, double to)
    {
        float sum = 0;
        int n = 0;
        for (double t = from; t <= to; t += 0.05, n++) sum += f.Slow(f.Rms, t);
        return n == 0 ? 0.5f : sum / n;
    }

    /// <summary>Drops the brackets and quotes that only make sense in running text.</summary>
    private static string Clean(string word)
    {
        var trimmed = word.AsSpan().Trim("()[]\"“”");
        return trimmed.Length == 0 ? word : trimmed.ToString();
    }

    /// <summary>SplitMix64: a well-spread number from any seed.</summary>
    public static ulong Mix(ulong x)
    {
        x += 0x9E3779B97F4A7C15;
        x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9;
        x = (x ^ (x >> 27)) * 0x94D049BB133111EB;
        return x ^ (x >> 31);
    }

    /// <summary>A number in 0..1 that is fixed for a seed and a purpose.</summary>
    public static float Unit(ulong seed, int purpose) => (float)(Mix(seed + (ulong)purpose * 0xD1B54A32D192ED03) >> 11) / (1UL << 53);
}
