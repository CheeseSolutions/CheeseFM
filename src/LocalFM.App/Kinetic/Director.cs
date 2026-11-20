namespace LocalFM.App.Kinetic;

/// <summary>
/// Decides what the lyric video does: which arrangement each line gets, when it is on stage, which words are
/// picked out in colour. Everything follows from the song (its lyrics, its audio analysis, its look and a seed
/// made from its name), so the same song always gets the same video, and a line that comes back (a chorus)
/// looks the same each time.
/// </summary>
public static class Director
{
    /// <summary>How long before its first word a scene appears.</summary>
    public const double LeadIn = 0.25;
    /// <summary>How long a finished line may stay when nothing follows it.</summary>
    private const double Linger = 1.6;
    /// <summary>A silence between lines longer than this starts a new passage, and gets an ambient scene.</summary>
    private const double PassageGap = 4, AmbientGap = 6;

    /// <summary>A seed that is the same on every run and machine (unlike string.GetHashCode).</summary>
    public static ulong Seed(string text)
    {
        ulong h = 14695981039346656037;
        foreach (char c in text) { h ^= c; h *= 1099511628211; }
        return h;
    }

    /// <param name="calm">Gentler motion: every look moves smoothly, nothing shakes, tilts are halved.</param>
    public static Timeline Direct(AlignedLyrics lyrics, TrackFeatures? features, string? title, string? artist, ulong seed, StylePack? style = null, bool calm = false)
    {
        var pack = style ?? StylePack.Poster;
        var scenes = new List<Scene>();
        var lines = lyrics.Lines;
        var chosen = new Dictionary<string, Template>(StringComparer.Ordinal);
        Template? previous = null;

        // Lines that come back are the chorus (or at least a refrain).
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var keys = new string[lines.Length];
        for (int i = 0; i < lines.Length; i++)
        {
            keys[i] = LyricText.Normalize(lines[i].Text);
            if (lines[i].Words.Length >= 2) seen[keys[i]] = seen.GetValueOrDefault(keys[i]) + 1;
        }

        double firstStart = lines.Length > 0 ? lines[0].Start : double.MaxValue;
        bool hasTitle = !string.IsNullOrWhiteSpace(title);
        if (hasTitle && lines.Length == 0)
        {
            // Nothing to sing along to: the title card, then the title drifting by for the rest of the song.
            double length = features?.Duration ?? 3600;
            scenes.Add(TitleScene(Template.Title, title!, artist, 0.4, Math.Min(9, length), seed, pack, calm));
            if (length > 16) scenes.Add(TitleScene(Template.Ambient, title!, null, 9.6, length - 0.5, seed, pack, calm));
        }
        else if (hasTitle && firstStart > 4)
            scenes.Add(TitleScene(Template.Title, title!, artist, 0.4, firstStart - LeadIn - 0.4, seed, pack, calm));

        int passage = 0;
        bool lastChorus = false;
        double lastEnd = double.MinValue;
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.Words.Length == 0) continue;
            bool chorus = seen.GetValueOrDefault(keys[i]) >= 2;
            if (lastEnd > double.MinValue && (line.Start - lastEnd > PassageGap || chorus != lastChorus)) passage++;
            lastChorus = chorus;
            lastEnd = Math.Max(line.End, line.Start);

            double start = Math.Max(0, line.Start - LeadIn);
            if (scenes.Count > 0 && start < scenes[^1].End) start = scenes[^1].End;
            // Nobody sings for a while: the title drifts by instead of an empty stage.
            if (hasTitle && scenes.Count > 0 && scenes[^1].Template != Template.Title && start - scenes[^1].End > AmbientGap)
                scenes.Add(TitleScene(Template.Ambient, title!, null, scenes[^1].End + 0.6, start - 0.4, seed, pack, calm));

            double next = i + 1 < lines.Length ? Math.Max(start + 0.3, lines[i + 1].Start - LeadIn) : double.MaxValue;
            double end = Math.Min(next, Math.Max(line.End, line.Start + 0.6) + Linger);

            float intensity = features is null ? 0.5f : Mean(features, line.Start, Math.Max(line.End, line.Start + 0.3));
            if (chorus) intensity = Math.Min(1, intensity + 0.1f);
            ulong lineSeed = Mix(seed ^ (ulong)(line.Index + 1) * 0x9E3779B97F4A7C15);
            if (!chosen.TryGetValue(keys[i], out var template))
            {
                template = Choose(line, intensity, previous, lineSeed, pack);
                chosen[keys[i]] = template;
            }
            previous = template;
            // A returning line also repeats its small random choices.
            ulong sceneSeed = Mix(seed ^ Seed(keys[i]));

            bool upper = pack.Uppercase && template is not (Template.Cascade or Template.Typewriter);
            var words = new WordCue[line.Words.Length];
            int top = 0;
            float sum = 0;
            for (int w = 0; w < words.Length; w++)
            {
                sum += line.Words[w].Emphasis;
                if (line.Words[w].Emphasis > line.Words[top].Emphasis) top = w;
            }
            for (int w = 0; w < words.Length; w++)
            {
                var word = line.Words[w];
                string text = Clean(line.Text.Substring(word.CharStart, word.CharLength));
                var flags = word.Flags;
                // In colour: title words, anything clearly stressed, the one word that stands out in its line,
                // and in a chorus every word that carries meaning.
                bool stop = flags.HasFlag(WordFlags.Stop), backing = flags.HasFlag(WordFlags.Backing);
                bool standsOut = w == top && words.Length >= 3 && word.Emphasis - sum / words.Length >= 0.08f;
                if (!backing && (flags.HasFlag(WordFlags.Hook) || word.Emphasis >= 0.6f || (!stop && (standsOut || chorus))))
                    flags |= WordFlags.Accent;
                words[w] = new WordCue(upper ? text.ToUpperInvariant() : text, word.Start, word.End, word.Emphasis, flags, !line.LineLevel);
            }
            scenes.Add(new Scene
            {
                Template = template, Start = start, End = end, Words = words, Intensity = intensity,
                Seed = sceneSeed, Line = line.Index,
                DisplayFont = pack.Display, BodyFont = pack.Body, Glow = pack.Glow,
                Motion = calm ? MotionStyle.Smooth : pack.Motion, Calm = calm,
                Chorus = chorus, Colour = chorus ? 0 : passage % 2,
                Angle = template == Template.Tilt ? (Unit(sceneSeed, 1) < 0.5f ? -1 : 1) * (3 + 3 * Unit(sceneSeed, 2)) * (calm ? 0.5f : 1) : 0,
                Shake = calm ? 0 : pack.Shake * intensity,
            });
        }

        // An outro without words.
        if (hasTitle && features is not null && scenes.Count > 0 && scenes[^1].Template != Template.Title
            && features.Duration - scenes[^1].End > AmbientGap)
            scenes.Add(TitleScene(Template.Ambient, title!, null, scenes[^1].End + 0.6, features.Duration - 0.5, seed, pack, calm));
        return new Timeline([.. scenes], pack);
    }

    private static Scene TitleScene(Template template, string title, string? artist, double start, double end, ulong seed, StylePack pack, bool calm)
    {
        var words = new List<WordCue>();
        foreach (var t in LyricText.Words(title))
        {
            string text = title.Substring(t.CharStart, t.CharLength);
            words.Add(new WordCue(pack.Uppercase ? text.ToUpperInvariant() : text, start + 0.2, end, 1, WordFlags.Hook | WordFlags.Accent, false));
        }
        // The artist goes on its own row, marked as "backing" so the layout sets it small.
        if (!string.IsNullOrWhiteSpace(artist))
            words.Add(new WordCue(artist, start + 0.7, end, 0.2f, WordFlags.Backing, false));
        return new Scene
        {
            Template = template, Start = start, End = Math.Max(end, start + 1), Words = [.. words], Intensity = 0.3f, Seed = Mix(seed),
            DisplayFont = pack.Display, BodyFont = pack.Body, Motion = calm ? MotionStyle.Smooth : pack.Motion, Calm = calm,
            Glow = pack.Glow && template == Template.Title,
        };
    }

    /// <summary>Picks an arrangement that suits the line and the song's look, never the same as the line before
    /// when another fits.</summary>
    private static Template Choose(AlignedLine line, float intensity, Template? previous, ulong seed, StylePack pack)
    {
        int n = line.Words.Length;
        double perWord = (line.End - line.Start) / n;
        float top = 0, sum = 0;
        foreach (var w in line.Words) { top = Math.Max(top, w.Emphasis); sum += w.Emphasis; }
        float standsOut = top - sum / n;

        Span<float> weights = stackalloc float[TemplateInfo.LineTemplates];
        // Big blocks suit loud passages; a few slow words can each take the whole stage; a quiet line steps
        // down gently; a line with one word that matters gets that word large.
        weights[(int)Template.Stack] = n >= 3 ? 1.0f + intensity : 0.2f;
        weights[(int)Template.Punch] = n <= 4 && perWord >= 0.3 ? (line.LineLevel ? 0.7f : 1.4f) * (0.5f + intensity) : 0;
        weights[(int)Template.Cascade] = n is >= 2 and <= 8 ? 1.6f - intensity : 0.1f;
        // (Not for long lines: the words around the large one would be a row of small print.)
        weights[(int)Template.Contrast] = n is >= 3 and <= 7 ? 0.4f + 3 * standsOut : 0;
        weights[(int)Template.Tilt] = n is >= 2 and <= 7 ? 0.5f + intensity : 0;
        weights[(int)Template.Typewriter] = n >= 3 ? 0.7f : 0.2f;
        weights[(int)Template.Split] = n is >= 4 and <= 10 ? 0.7f + 0.5f * intensity : 0;
        weights[(int)Template.Fold] = n is >= 2 and <= 9 ? 1.1f - 0.4f * intensity : 0;
        for (int i = 0; i < weights.Length; i++) weights[i] *= pack.Weight((Template)i);

        if (previous is { } p && (int)p < weights.Length)
        {
            float others = 0;
            for (int i = 0; i < weights.Length; i++) if (i != (int)p) others += weights[i];
            if (others > 0) weights[(int)p] = 0;
        }
        float total = 0;
        foreach (float w in weights) total += w;
        float pick = (float)(Mix(seed) >> 11) / (1UL << 53) * total;
        for (int i = 0; i < weights.Length; i++)
        {
            pick -= weights[i];
            if (pick <= 0 && weights[i] > 0) return (Template)i;
        }
        for (int i = 0; i < weights.Length; i++) if (weights[i] > 0) return (Template)i;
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

    /// <summary>A number from 0 up to 1 that depends only on the seed and what it is for.</summary>
    public static float Unit(ulong seed, int purpose) => (float)(Mix(seed + (ulong)purpose * 0xD1B54A32D192ED03) >> 11) / (1UL << 53);
}
