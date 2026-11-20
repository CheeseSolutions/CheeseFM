namespace LocalFM.App.Kinetic;

/// <summary>The typefaces the kinetic lyrics come with. The UI loads the files in this order.</summary>
public enum KineticFont
{
    /// <summary>Tall, tight, loud: posters and rock.</summary>
    Anton,
    /// <summary>Wide and heavy.</summary>
    ArchivoBlack,
    /// <summary>Tall capitals only, lighter than Anton: marquees.</summary>
    BebasNeue,
    /// <summary>A serif with strong thick and thin strokes: quiet, older or elegant songs.</summary>
    DmSerifDisplay,
    /// <summary>Brush handwriting.</summary>
    CaveatBrush,
    /// <summary>Every letter the same width: machines and electronics.</summary>
    SpaceMono,
    /// <summary>A plain sans for running words. Covers the most alphabets, so it also stands in when another
    /// face lacks a letter.</summary>
    Barlow,
}

/// <summary>How things move: the family of easing and timing a song's video keeps to.</summary>
public enum MotionStyle
{
    /// <summary>Fast in, hard stop.</summary>
    Snap,
    /// <summary>Slow and even.</summary>
    Smooth,
    /// <summary>Overshoots and settles.</summary>
    Bounce,
    /// <summary>No easing at all: things are simply there.</summary>
    Mechanical,
}

/// <summary>
/// A look for a whole song: its typefaces, how it moves and which arrangements it favours. Limiting each song
/// to one pack is what keeps a video from looking random.
/// </summary>
public sealed record StylePack(
    string Name, KineticFont Display, KineticFont Body, MotionStyle Motion, bool Uppercase, bool Glow, float Shake,
    float Stack, float Punch, float Cascade, float Contrast, float Tilt, float Typewriter, float Split, float Fold,
    float Spine, float Pillars)
{
    /// <summary>Solid shapes or line drawings: one way for the whole song.</summary>
    public SymbolStyle Symbols { get; init; }
    public Texture Texture { get; init; }
    /// <summary>Slow rings widen from the middle in time with the bars of a refrain.</summary>
    public bool Rings { get; init; }
    /// <summary>A quiet look: no word shatters, streaks or shouts.</summary>
    public bool Gentle { get; init; }
    /// <summary>The changes of type a keyword may get, and the ways a scene may leave other than fading.</summary>
    public KeywordType[] Types { get; init; } = [];
    public SceneExit[] Exits { get; init; } = [];

    public bool Allows(WordEffect effect) => !Gentle || effect is not (WordEffect.Shatter or WordEffect.Streak or WordEffect.Shout);

    /// <summary>How much this pack likes an arrangement (1 = neutral, 0 = never).</summary>
    public float Weight(Template template) => template switch
    {
        Template.Stack => Stack, Template.Punch => Punch, Template.Cascade => Cascade, Template.Contrast => Contrast,
        Template.Tilt => Tilt, Template.Typewriter => Typewriter, Template.Split => Split, Template.Fold => Fold, Template.Spine => Spine, Template.Pillars => Pillars,
        _ => 1,
    };

    public static readonly StylePack Poster = new("Poster", KineticFont.Anton, KineticFont.ArchivoBlack, MotionStyle.Snap, true, true, 0.25f,
        Stack: 1.3f, Punch: 1.2f, Cascade: 0.6f, Contrast: 1.2f, Tilt: 1.0f, Typewriter: 0.15f, Split: 1.0f, Fold: 0.8f, Spine: 1.0f, Pillars: 0.8f)
    { Symbols = SymbolStyle.Solid, Texture = Texture.Halftone, Types = [KeywordType.Outline, KeywordType.Box, KeywordType.Underline], Exits = [SceneExit.Slide, SceneExit.ZoomThrough, SceneExit.Scatter] };
    public static readonly StylePack Heavy = new("Heavy", KineticFont.Anton, KineticFont.Anton, MotionStyle.Snap, true, true, 1f,
        Stack: 1.2f, Punch: 1.6f, Cascade: 0.15f, Contrast: 1.2f, Tilt: 1.5f, Typewriter: 0, Split: 1.1f, Fold: 0.5f, Spine: 1.0f, Pillars: 1.0f)
    { Symbols = SymbolStyle.Solid, Texture = Texture.Grain, Types = [KeywordType.Outline, KeywordType.Slant], Exits = [SceneExit.ZoomThrough, SceneExit.Scatter, SceneExit.Sink] };
    public static readonly StylePack Grotesk = new("Grotesk", KineticFont.ArchivoBlack, KineticFont.Barlow, MotionStyle.Bounce, false, true, 0.1f,
        Stack: 1.1f, Punch: 1.0f, Cascade: 1.0f, Contrast: 1.3f, Tilt: 0.7f, Typewriter: 0.3f, Split: 1.1f, Fold: 1.0f, Spine: 0.9f, Pillars: 0.6f)
    { Symbols = SymbolStyle.Solid, Rings = true, Types = [KeywordType.SecondFace, KeywordType.Underline, KeywordType.Outline], Exits = [SceneExit.Twist, SceneExit.Slide, SceneExit.Flip] };
    public static readonly StylePack Marquee = new("Marquee", KineticFont.BebasNeue, KineticFont.Barlow, MotionStyle.Bounce, true, true, 0.3f,
        Stack: 1.2f, Punch: 1.4f, Cascade: 0.6f, Contrast: 1.1f, Tilt: 0.9f, Typewriter: 0.2f, Split: 1.4f, Fold: 0.9f, Spine: 1.1f, Pillars: 0.9f)
    { Symbols = SymbolStyle.Line, Rings = true, Types = [KeywordType.Outline, KeywordType.SecondFace, KeywordType.Box], Exits = [SceneExit.Flip, SceneExit.Twist, SceneExit.Slide] };
    public static readonly StylePack Editorial = new("Editorial", KineticFont.DmSerifDisplay, KineticFont.Barlow, MotionStyle.Smooth, false, false, 0,
        Stack: 0.6f, Punch: 0.4f, Cascade: 1.5f, Contrast: 1.4f, Tilt: 0.15f, Typewriter: 0.5f, Split: 0.8f, Fold: 1.3f, Spine: 0.8f, Pillars: 0.3f)
    { Symbols = SymbolStyle.Line, Gentle = true, Types = [KeywordType.SecondFace, KeywordType.Slant, KeywordType.Underline], Exits = [SceneExit.Sink, SceneExit.Twist] };
    public static readonly StylePack Marker = new("Marker", KineticFont.CaveatBrush, KineticFont.CaveatBrush, MotionStyle.Bounce, false, false, 0.2f,
        Stack: 1.0f, Punch: 0.9f, Cascade: 1.3f, Contrast: 0.9f, Tilt: 1.5f, Typewriter: 0.4f, Split: 0.8f, Fold: 0.5f, Spine: 0.6f, Pillars: 0.4f)
    { Symbols = SymbolStyle.Line, Texture = Texture.Grain, Types = [KeywordType.Underline, KeywordType.Box], Exits = [SceneExit.Twist, SceneExit.Scatter] };
    public static readonly StylePack Terminal = new("Terminal", KineticFont.SpaceMono, KineticFont.SpaceMono, MotionStyle.Mechanical, false, true, 0,
        Stack: 0.9f, Punch: 0.8f, Cascade: 0.8f, Contrast: 0.5f, Tilt: 0.05f, Typewriter: 2.2f, Split: 1.0f, Fold: 0.5f, Spine: 0.3f, Pillars: 0.2f)
    { Symbols = SymbolStyle.Line, Texture = Texture.Scanlines, Gentle = true, Types = [KeywordType.Box, KeywordType.Underline], Exits = [SceneExit.Flip] };
    public static readonly StylePack Soft = new("Soft", KineticFont.Barlow, KineticFont.Barlow, MotionStyle.Smooth, false, false, 0,
        Stack: 0.7f, Punch: 0.3f, Cascade: 1.5f, Contrast: 1.0f, Tilt: 0.1f, Typewriter: 0.6f, Split: 0.8f, Fold: 1.1f, Spine: 0.4f, Pillars: 0.2f)
    { Symbols = SymbolStyle.Line, Texture = Texture.Leaks, Gentle = true, Types = [KeywordType.Slant, KeywordType.Underline], Exits = [SceneExit.Sink, SceneExit.Twist] };

    public static readonly IReadOnlyList<StylePack> All = [Poster, Heavy, Grotesk, Marquee, Editorial, Marker, Terminal, Soft];
}

/// <summary>What is known about a song when its look is chosen. Anything may be missing.</summary>
public sealed record StyleInputs(
    IReadOnlyList<string> Genres, int? Year, TrackFeatures? Features, LyricMood Moods, ulong Seed);

/// <summary>
/// Picks the look of a song from what is known about it: genre first, then the decade, how the audio sounds
/// and what the words are about. With nothing to go on, the song's own seed decides, so songs still differ.
/// </summary>
public static class StyleResolver
{
    private static readonly (string Word, StylePack Pack, float Points)[] GenreHints =
    [
        ("metal", StylePack.Heavy, 4), ("hardcore", StylePack.Heavy, 4), ("thrash", StylePack.Heavy, 4), ("grunge", StylePack.Heavy, 2.5f),
        ("hard rock", StylePack.Heavy, 3), ("industrial", StylePack.Heavy, 2), ("industrial", StylePack.Terminal, 2.5f),
        ("punk", StylePack.Marker, 3), ("punk", StylePack.Heavy, 2), ("garage", StylePack.Marker, 3), ("indie", StylePack.Marker, 2.5f),
        ("folk", StylePack.Marker, 2.5f), ("lo-fi", StylePack.Marker, 3), ("country", StylePack.Marker, 2), ("blues", StylePack.Marker, 2),
        ("singer-songwriter", StylePack.Soft, 3), ("acoustic", StylePack.Soft, 3.5f), ("ambient", StylePack.Soft, 2.5f), ("new age", StylePack.Soft, 3),
        ("dream pop", StylePack.Soft, 3), ("shoegaze", StylePack.Soft, 2.5f),
        ("jazz", StylePack.Editorial, 4), ("soul", StylePack.Editorial, 3), ("classical", StylePack.Editorial, 4), ("swing", StylePack.Editorial, 3),
        ("chanson", StylePack.Editorial, 3), ("ballad", StylePack.Editorial, 3), ("opera", StylePack.Editorial, 4), ("r&b", StylePack.Editorial, 2),
        ("electro", StylePack.Terminal, 3), ("techno", StylePack.Terminal, 4), ("synth", StylePack.Terminal, 3.5f), ("idm", StylePack.Terminal, 4),
        ("trance", StylePack.Terminal, 3), ("house", StylePack.Terminal, 2), ("house", StylePack.Marquee, 2.5f), ("drum and bass", StylePack.Terminal, 3),
        ("new wave", StylePack.Terminal, 2.5f), ("krautrock", StylePack.Terminal, 3),
        ("hip hop", StylePack.Marquee, 4), ("hip-hop", StylePack.Marquee, 4), ("rap", StylePack.Marquee, 4), ("funk", StylePack.Marquee, 3),
        ("disco", StylePack.Marquee, 3.5f), ("dance", StylePack.Marquee, 3), ("reggae", StylePack.Marquee, 2), ("latin", StylePack.Marquee, 2),
        ("pop", StylePack.Grotesk, 2.5f), ("alternative", StylePack.Grotesk, 1.5f), ("alternative", StylePack.Poster, 1.5f),
        ("rock", StylePack.Poster, 2.5f), ("britpop", StylePack.Poster, 2.5f), ("stadium", StylePack.Poster, 3),
    ];

    public static StylePack Resolve(StyleInputs inputs)
    {
        var packs = StylePack.All;
        Span<float> score = stackalloc float[packs.Count];

        foreach (string genre in inputs.Genres)
        {
            string g = genre.ToLowerInvariant();
            foreach (var (word, pack, points) in GenreHints)
                if (g.Contains(word, StringComparison.Ordinal)) Add(score, pack, points);
        }

        if (inputs.Year is { } year)
        {
            if (year < 1972) { Add(score, StylePack.Editorial, 0.8f); Add(score, StylePack.Marker, 0.5f); }
            else if (year is >= 1978 and <= 1991) { Add(score, StylePack.Terminal, 0.6f); Add(score, StylePack.Marquee, 0.5f); }
            else if (year is >= 1992 and <= 2002) { Add(score, StylePack.Marker, 0.4f); Add(score, StylePack.Heavy, 0.3f); }
            else if (year >= 2012) Add(score, StylePack.Grotesk, 0.5f);
        }

        if (inputs.Features is { } f)
        {
            // Loud, steady and bright reads as heavy; quiet with wide swings as gentle.
            bool loud = f.LoudnessDb >= -12, quiet = f.LoudnessDb <= -18, wide = f.DynamicRangeDb >= 14, flat = f.DynamicRangeDb <= 7;
            float bright = Mean(f.Brightness);
            bool fast = f.BeatConfidence >= 0.3f && f.Bpm >= 135, slow = f.BeatConfidence < 0.3f || f.Bpm <= 92;
            if (loud && flat) { Add(score, StylePack.Heavy, bright > 0.5f ? 1.2f : 0.7f); Add(score, StylePack.Poster, 0.8f); }
            if (loud && fast) { Add(score, StylePack.Heavy, 0.6f); Add(score, StylePack.Marquee, 0.4f); }
            if (quiet || wide) { Add(score, StylePack.Soft, quiet && wide ? 1.4f : 0.7f); Add(score, StylePack.Editorial, 0.8f); }
            if (slow) { Add(score, StylePack.Editorial, 0.5f); Add(score, StylePack.Soft, 0.4f); }
            if (f.BeatConfidence >= 0.8f && flat && !slow) { Add(score, StylePack.Terminal, 0.4f); Add(score, StylePack.Marquee, 0.5f); }
            if (bright < 0.3f) Add(score, StylePack.Soft, 0.3f);
        }

        var moods = inputs.Moods;
        if ((moods & (LyricMood.Anger | LyricMood.Fire | LyricMood.Dark)) != 0) { Add(score, StylePack.Heavy, 0.6f); Add(score, StylePack.Poster, 0.3f); }
        if ((moods & (LyricMood.Love | LyricMood.Sad)) != 0) { Add(score, StylePack.Editorial, 0.5f); Add(score, StylePack.Soft, 0.4f); }
        if ((moods & (LyricMood.Party | LyricMood.Joy)) != 0) { Add(score, StylePack.Marquee, 0.5f); Add(score, StylePack.Grotesk, 0.4f); }
        if ((moods & (LyricMood.Night | LyricMood.Cold | LyricMood.Sky)) != 0) Add(score, StylePack.Terminal, 0.3f);

        // A little of the song's own seed: breaks ties, and gives songs nothing is known about different looks.
        int best = 0;
        for (int i = 0; i < packs.Count; i++)
        {
            score[i] += Director.Unit(inputs.Seed, 1000 + i) * 0.9f;
            if (score[i] > score[best]) best = i;
        }
        return packs[best];
    }

    private static void Add(Span<float> score, StylePack pack, float points)
    {
        var packs = StylePack.All;
        for (int i = 0; i < packs.Count; i++) if (ReferenceEquals(packs[i], pack)) score[i] += points;
    }

    /// <summary>The themes that come up more than once in the lyrics.</summary>
    public static LyricMood Moods(AlignedLyrics lyrics, ILyricLanguage language)
    {
        Span<int> counts = stackalloc int[32];
        Span<char> buffer = stackalloc char[64];
        foreach (var line in lyrics.Lines)
            foreach (var word in line.Words)
            {
                uint mood = (uint)language.Mood(LyricText.Bare(line.Text.AsSpan(word.CharStart, word.CharLength), buffer));
                for (int bit = 0; mood != 0; bit++, mood >>= 1) if ((mood & 1) != 0) counts[bit]++;
            }
        uint result = 0;
        for (int bit = 0; bit < 32; bit++) if (counts[bit] >= 2) result |= 1u << bit;
        return (LyricMood)result;
    }

    private static float Mean(byte[] curve)
    {
        if (curve.Length == 0) return 0.5f;
        long sum = 0;
        foreach (byte b in curve) sum += b;
        return sum / (255f * curve.Length);
    }
}
