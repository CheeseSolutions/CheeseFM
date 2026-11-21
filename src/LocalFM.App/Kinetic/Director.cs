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
    /// <param name="everyTwist">For looking at the twists: every line gets all it can have, not about half of them.</param>
    /// <param name="only">For looking at one arrangement: every line gets it, whether it suits the line or not.</param>
    public static Timeline Direct(AlignedLyrics lyrics, TrackFeatures? features, string? title, string? artist, ulong seed, StylePack? style = null, bool calm = false, Template? only = null, ILyricLanguage? language = null, bool everyTwist = false)
    {
        var pack = style ?? StylePack.Poster;
        language ??= LyricLanguages.For(null);
        Span<char> buffer = stackalloc char[64];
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

        // The refrain's picture: the first thing in it (or in the title) that there is a picture of. The same
        // one every time the refrain comes round.
        var backdrop = Symbol.None;
        int titleWords = 0;
        for (int i = 0; i < lines.Length && backdrop == Symbol.None; i++)
        {
            if (seen.GetValueOrDefault(keys[i]) < 2) continue;
            foreach (var w in lines[i].Words)
            {
                backdrop = language.Symbol(LyricText.Bare(lines[i].Text.AsSpan(w.CharStart, w.CharLength), buffer));
                if (backdrop != Symbol.None) break;
            }
        }
        if (!string.IsNullOrWhiteSpace(title))
            foreach (var t in LyricText.Words(title))
            {
                var bare = LyricText.Bare(title.AsSpan(t.CharStart, t.CharLength), buffer);
                if (bare.Length >= 3 && !language.IsStopWord(bare)) titleWords++;
                if (backdrop == Symbol.None) backdrop = language.Symbol(bare);
            }
        var floods = new List<(double Start, double End)>();

        // The colours the song is about: one named three times or more (a mention in the title counting for
        // three), and with it a second named at least twice.
        var named = new Dictionary<Visuals.Rgb, int>();
        foreach (var l in lines)
            foreach (var w in l.Words)
                if (!w.Flags.HasFlag(WordFlags.Backing) && language.Colour(LyricText.Bare(l.Text.AsSpan(w.CharStart, w.CharLength), buffer)) is { } c)
                    named[c] = named.GetValueOrDefault(c) + 1;
        if (!string.IsNullOrWhiteSpace(title))
            foreach (var t in LyricText.Words(title))
                if (language.Colour(LyricText.Bare(title.AsSpan(t.CharStart, t.CharLength), buffer)) is { } c)
                    named[c] = named.GetValueOrDefault(c) + 3;
        int most = named.Count > 0 ? named.Values.Max() : 0;
        Visuals.Rgb[] colours = [.. named.Where(p => most >= 3 && p.Value >= 2).OrderByDescending(p => p.Value).ThenBy(p => p.Key.R << 16 | p.Key.G << 8 | p.Key.B).Take(2).Select(p => p.Key)];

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

        int passage = 0, movedFor = -1;
        bool lastChorus = false;
        double lastEnd = double.MinValue;
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.Words.Length == 0) continue;
            bool chorus = seen.GetValueOrDefault(keys[i]) >= 2;
            // The refrain comes round: out of a verse, or after a long pause.
            bool entered = chorus && (!lastChorus || line.Start - lastEnd > PassageGap);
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
                template = only is { } forced && (int)forced < TemplateInfo.LineTemplates ? forced : Choose(line, intensity, previous, lineSeed, pack);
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
                words[w] = new WordCue(upper ? text.ToUpperInvariant() : text, word.Start, word.End, word.Emphasis, flags, !line.LineLevel)
                {
                    Tint = backing ? null : language.Colour(LyricText.Bare(line.Text.AsSpan(word.CharStart, word.CharLength), buffer)),
                };
            }
            Asides(words);

            // A refrain floods the backdrop with the song's colour; refrain lines close together are one flood.
            // The scene that opens it shows the refrain's picture, and so has none by a word: one picture on
            // stage at a time.
            bool opens = entered && backdrop != Symbol.None;
            if (chorus)
            {
                if (floods.Count > 0 && start - floods[^1].End <= PassageGap) floods[^1] = (floods[^1].Start, end);
                else floods.Add((start, end));
            }
            double hit = Dress(words, line, template, chorus, everyTwist, !opens, sceneSeed, pack, language, titleWords, calm);
            // Fading is the plain way to leave; a little under half of the scenes leave in one of the look's
            // own ways. Whatever follows straight after arrives the same way.
            var exit = calm || pack.Exits.Length == 0 || Unit(sceneSeed, 15) < 0.55f
                ? SceneExit.Fade : pack.Exits[Math.Min(pack.Exits.Length - 1, (int)(Unit(sceneSeed, 16) * pack.Exits.Length))];
            var enter = scenes.Count > 0 && scenes[^1].Line >= 0 && start - scenes[^1].End < 0.05 ? scenes[^1].Exit : SceneExit.Fade;
            scenes.Add(new Scene
            {
                Template = template, Start = start, End = end, Words = words, Intensity = intensity,
                Seed = sceneSeed, Line = line.Index,
                DisplayFont = pack.Display, BodyFont = pack.Body, Glow = pack.Glow,
                Motion = calm ? MotionStyle.Smooth : pack.Motion, Calm = calm,
                Chorus = chorus, Colour = chorus ? 0 : passage % 2,
                Angle = template == Template.Tilt ? (Unit(sceneSeed, 1) < 0.5f ? -1 : 1) * (3 + 3 * Unit(sceneSeed, 2)) * (calm ? 0.5f : 1) : 0,
                Shake = calm ? 0 : pack.Shake * intensity,
                Exit = exit, Enter = enter, Hit = hit, Backdrop = opens ? backdrop : Symbol.None,
                // A new part of the song opens with one camera move; a part that returns gets the same one.
                Move = passage != movedFor ? (CameraMove)(1 + Math.Min(3, (int)(Unit(sceneSeed, 7) * 4))) : CameraMove.None,
            });
            movedFor = passage;
        }

        // An outro without words.
        if (hasTitle && features is not null && scenes.Count > 0 && scenes[^1].Template != Template.Title
            && features.Duration - scenes[^1].End > AmbientGap)
            scenes.Add(TitleScene(Template.Ambient, title!, null, scenes[^1].End + 0.6, features.Duration - 0.5, seed, pack, calm));
        return new Timeline([.. scenes], pack) { Floods = [.. floods], Backdrop = floods.Count > 0 ? backdrop : Symbol.None, Colours = colours };
    }

    /// <summary>
    /// Backing vocals that sing the line's own words again (or the title) echo behind it. When they say
    /// something else, they are words to read: all of the line's backing vocals go beside it instead.
    /// </summary>
    private static void Asides(WordCue[] words)
    {
        bool own = false, front = false;
        foreach (var word in words)
        {
            if (!word.Flags.HasFlag(WordFlags.Backing)) { front = true; continue; }
            if (word.Flags.HasFlag(WordFlags.Hook)) continue;
            bool repeats = false;
            foreach (var other in words)
                if (!other.Flags.HasFlag(WordFlags.Backing) && Bare(other.Text).Equals(Bare(word.Text), StringComparison.OrdinalIgnoreCase)) { repeats = true; break; }
            if (!repeats) own = true;
        }
        if (!own || !front) return;
        for (int w = 0; w < words.Length; w++)
            if (words[w].Flags.HasFlag(WordFlags.Backing)) words[w] = words[w] with { Flags = words[w].Flags | WordFlags.Aside };
    }

    /// <summary>
    /// The twists of a scene: one word may act out what it means, the keyword may change its type, one word
    /// may get its picture. Refrains always get their effect; other lines about half the time, so that they
    /// stay twists. Pictures by a word are for verses and bridges mostly (the refrain has its own, behind
    /// everything), and never where <paramref name="picture"/> is false. Returns when the song's title is
    /// sung in this line (NaN when it is not).
    /// </summary>
    private static double Dress(WordCue[] words, AlignedLine line, Template template, bool refrain, bool everyTwist, bool picture, ulong seed, StylePack pack,
        ILyricLanguage language, int titleWords, bool calm)
    {
        bool chorus = refrain || everyTwist;
        Span<char> buffer = stackalloc char[64];
        // Typed text stays plain: its letters appear one by one, and nothing else should happen to them.
        bool plain = template == Template.Typewriter;
        int n = words.Length;

        int acting = -1, pictured = -1, keyword = -1, hooks = 0;
        var act = WordEffect.None;
        float actingWeight = 0;
        double firstHook = double.NaN;
        for (int w = 0; w < n; w++)
        {
            var flags = words[w].Flags;
            if (flags.HasFlag(WordFlags.Backing)) continue;
            var word = line.Words[w];
            var bare = LyricText.Bare(line.Text.AsSpan(word.CharStart, word.CharLength), buffer);
            if (flags.HasFlag(WordFlags.Hook)) { hooks++; if (double.IsNaN(firstHook)) firstHook = words[w].Start; }

            var effect = language.Effect(bare);
            // Shouted beats meant: "FIRE!" swells rather than burns.
            if (flags.HasFlag(WordFlags.Exclaim) && (flags.HasFlag(WordFlags.Caps) || n <= 2) && !flags.HasFlag(WordFlags.Stop)) effect = WordEffect.Shout;
            // "Love" and "heart" are in every other song: when a line has a rarer word too, that one acts.
            float weight = words[w].Emphasis - (effect == WordEffect.Heartbeat ? 0.5f : 0);
            if (effect != WordEffect.None && pack.Allows(effect) && (acting < 0 || weight > actingWeight)) { acting = w; act = effect; actingWeight = weight; }

            if (language.Symbol(bare) != Symbol.None && (pictured < 0 || words[w].Emphasis > words[pictured].Emphasis)) pictured = w;
            if (flags.HasFlag(WordFlags.Accent) && (keyword < 0 || words[w].Emphasis > words[keyword].Emphasis)) keyword = w;
        }

        if (plain) return double.NaN;
        if (acting >= 0 && (chorus || Unit(seed, 11) < 0.5f)) words[acting] = words[acting] with { Effect = act };
        else acting = -1;

        // A word said again in the line trails copies of itself.
        for (int w = 1; w < n; w++)
        {
            if (w == acting || words[w].Flags.HasFlag(WordFlags.Backing) || words[w].Flags.HasFlag(WordFlags.Stop)) continue;
            for (int v = 0; v < w; v++)
                if (!words[v].Flags.HasFlag(WordFlags.Backing) && Bare(words[v].Text).Equals(Bare(words[w].Text), StringComparison.OrdinalIgnoreCase))
                {
                    words[w] = words[w] with { Effect = WordEffect.Echo };
                    break;
                }
        }

        if (pictured >= 0 && picture && (everyTwist || Unit(seed, 14) < (refrain ? 0.3f : 0.75f)))
        {
            var word = line.Words[pictured];
            words[pictured] = words[pictured] with { Symbol = language.Symbol(LyricText.Bare(line.Text.AsSpan(word.CharStart, word.CharLength), buffer)) };
        }

        if (keyword >= 0 && keyword != acting && pack.Types.Length > 0 && Unit(seed, 12) < (chorus ? 0.6f : 0.3f))
        {
            var type = pack.Types[Math.Min(pack.Types.Length - 1, (int)(Unit(seed, 13) * pack.Types.Length))];
            // Another typeface changes how wide the word is: only where words sit in plain rows, and only
            // when the look has two faces.
            bool rows = template is Template.Stack or Template.Tilt or Template.Split or Template.Fold or Template.Cascade;
            if (type == KeywordType.SecondFace && (!rows || pack.Display == pack.Body)) type = KeywordType.Underline;
            words[keyword] = words[keyword] with { Type = type };
        }
        return !calm && titleWords > 0 && hooks >= titleWords ? firstHook : double.NaN;
    }

    private static ReadOnlySpan<char> Bare(string word) => word.AsSpan().Trim(",.!?;:'\"()[]");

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
        // Text on its side is slower to read: only for lines short enough to take in at a glance.
        int longest = 0;
        foreach (var w in line.Words) longest = Math.Max(longest, w.CharLength);
        weights[(int)Template.Spine] = n is >= 3 and <= 7 ? 0.45f + 0.5f * intensity : 0;
        weights[(int)Template.Pillars] = n is >= 2 and <= 4 && longest <= 8 ? 0.5f + 0.4f * intensity : 0;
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
