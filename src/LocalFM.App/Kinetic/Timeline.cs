namespace LocalFM.App.Kinetic;

/// <summary>How a scene arranges and moves its words. The first <see cref="TemplateInfo.LineTemplates"/> are
/// the ones a lyric line can get.</summary>
public enum Template
{
    /// <summary>A poster block: rows of words, each row stretched to the same width.</summary>
    Stack,
    /// <summary>One word at a time, huge, each replacing the last.</summary>
    Punch,
    /// <summary>Words stepping down and to the right, sliding in.</summary>
    Cascade,
    /// <summary>The word that matters most very large, the rest small around it.</summary>
    Contrast,
    /// <summary>A poster block set at an angle, words slamming in.</summary>
    Tilt,
    /// <summary>Typed out letter by letter, with a cursor.</summary>
    Typewriter,
    /// <summary>Two rows pushed apart sideways, one arriving from above and one from below.</summary>
    Split,
    /// <summary>Rows that fold down into place, hinged at their top edge.</summary>
    Fold,
    /// <summary>One word turned on its side as a tall column, the rest a poster block beside it.</summary>
    Spine,
    /// <summary>A few short words, each turned on its side, standing next to each other.</summary>
    Pillars,
    /// <summary>Song title and artist, shown while nobody sings.</summary>
    Title,
    /// <summary>The title, large and faint, breathing with the music through an instrumental passage.</summary>
    Ambient,
}

public static class TemplateInfo
{
    /// <summary>How many templates, counted from the first, a lyric line can get.</summary>
    public const int LineTemplates = 10;
}

/// <summary>How the camera arrives at a scene that opens a new part of the song.</summary>
public enum CameraMove
{
    None,
    /// <summary>Starts a little wide and moves in.</summary>
    PushIn,
    /// <summary>Starts close and pulls back.</summary>
    PullBack,
    /// <summary>Travels in from the right, or from the left.</summary>
    PanLeft,
    PanRight,
}

/// <summary>
/// One word on stage. <see cref="Timed"/> says its time can be trusted to the tenth of a second, so it may
/// hit hard exactly then; otherwise it arrives softly, in order, at about the right moment.
/// </summary>
public readonly record struct WordCue(string Text, double Start, double End, float Emphasis, WordFlags Flags, bool Timed)
{
    /// <summary>What the word acts out, if it is the one word of its scene that does.</summary>
    public WordEffect Effect { get; init; }
    /// <summary>A change of type, if it is the scene's keyword.</summary>
    public KeywordType Type { get; init; }
    /// <summary>The picture drawn behind it.</summary>
    public Symbol Symbol { get; init; }
    /// <summary>The colour the word itself names.</summary>
    public Visuals.Rgb? Tint { get; init; }
}

/// <summary>What is on stage between two moments: usually one lyric line.</summary>
public sealed class Scene
{
    public required Template Template { get; init; }
    /// <summary>When the scene takes the stage (a little before its first word) and when it has left.</summary>
    public required double Start { get; init; }
    public required double End { get; init; }
    public required WordCue[] Words { get; init; }
    /// <summary>How intense the music is here, 0..1.</summary>
    public float Intensity { get; init; }
    /// <summary>Fixed per scene, for the small random choices of layout and motion.</summary>
    public ulong Seed { get; init; }
    /// <summary>The lyric line this came from, -1 for none.</summary>
    public int Line { get; init; } = -1;
    /// <summary>The typefaces for headline words and for running words.</summary>
    public KineticFont DisplayFont { get; init; } = KineticFont.Anton;
    public KineticFont BodyFont { get; init; } = KineticFont.ArchivoBlack;
    public MotionStyle Motion { get; init; }
    /// <summary>Part of a passage that comes back in the song.</summary>
    public bool Chorus { get; init; }
    /// <summary>Which of the palette's two colours marks the words that matter here: 0 or 1.</summary>
    public int Colour { get; init; }
    /// <summary>Degrees the whole scene is turned by.</summary>
    public float Angle { get; init; }
    /// <summary>Set on the first scene of a new part of the song (after a long pause, into or out of a
    /// chorus): the camera makes one short move as the scene opens.</summary>
    public CameraMove Move { get; init; }
    /// <summary>How the scene leaves, and how it arrives (the way the scene straight before it left).</summary>
    public SceneExit Exit { get; init; }
    public SceneExit Enter { get; init; }
    /// <summary>The refrain's picture, on the scene that opens a refrain: large and faint behind the words
    /// for a moment. A scene that has it has no picture by a word.</summary>
    public Symbol Backdrop { get; init; }
    /// <summary>When the song's title is sung in this scene (seconds), or NaN: the camera answers it.</summary>
    public double Hit { get; init; } = double.NaN;
    /// <summary>How much the stage shakes on the beat here, 0..1.</summary>
    public float Shake { get; init; }
    public bool Glow { get; init; } = true;
    /// <summary>The listener asked for gentler motion: nothing here reacts to the beat or arrives hard.</summary>
    public bool Calm { get; init; }
}

/// <summary>A whole song as scenes in time order. Scenes do not overlap; between them the stage is empty.</summary>
public sealed class Timeline(Scene[] scenes, StylePack? style = null)
{
    public static readonly Timeline Empty = new([]);

    public Scene[] Scenes { get; } = scenes;
    /// <summary>The look the song was given.</summary>
    public StylePack Style { get; } = style ?? StylePack.Poster;
    /// <summary>The refrain's picture: shown for a moment each time a refrain opens (<see cref="Scene.Backdrop"/>).</summary>
    public Symbol Backdrop { get; init; }
    /// <summary>The colours the song keeps naming ("Paint It Black": black and red), most-named first, two
    /// at most. The stage takes them over from the cover's.</summary>
    public Visuals.Rgb[] Colours { get; init; } = [];
    /// <summary>The stretches of refrain, during which the backdrop takes on the song's colour.</summary>
    public (double Start, double End)[] Floods { get; init; } = [];

    /// <summary>How far into a refrain <paramref name="seconds"/> is: 0 outside, 1 inside, easing over
    /// 0.6 s at either end.</summary>
    public float Flood(double seconds)
    {
        foreach (var (start, end) in Floods)
        {
            if (seconds <= start || seconds >= end) continue;
            double edge = Math.Min(seconds - start, end - seconds) / 0.6;
            return edge >= 1 ? 1 : (float)(edge * edge * (3 - 2 * edge));
        }
        return 0;
    }

    /// <summary>The scene on stage at <paramref name="seconds"/>, or -1.</summary>
    public int SceneAt(double seconds)
    {
        int lo = 0, hi = Scenes.Length - 1, found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            if (Scenes[mid].Start <= seconds) { found = mid; lo = mid + 1; } else hi = mid - 1;
        }
        return found >= 0 && seconds < Scenes[found].End ? found : -1;
    }
}
