namespace LocalFM.App.Kinetic;

/// <summary>Something a word does because of what it means. At most one word of a scene gets one.</summary>
public enum WordEffect
{
    None,
    /// <summary>Flickers warm and sheds rising embers.</summary>
    Fire,
    /// <summary>Turns pale; a glint runs across it once.</summary>
    Frost,
    /// <summary>Drops fall from its letters.</summary>
    Rain,
    /// <summary>The stage dims around it and it stands in a pool of light.</summary>
    Night,
    /// <summary>Lifts and floats instead of settling.</summary>
    Float,
    /// <summary>Drops in from above and bounces.</summary>
    Fall,
    /// <summary>Splits along a crack; the halves drift apart.</summary>
    Shatter,
    /// <summary>Beats like a heart.</summary>
    Heartbeat,
    /// <summary>Arrives fast from the left, trailing streaks.</summary>
    Streak,
    /// <summary>Shouted: swells past its place and settles larger.</summary>
    Shout,
    /// <summary>Small and soft.</summary>
    Whisper,
    /// <summary>A word said again in the same line: fading copies trail behind it.</summary>
    Echo,
}

/// <summary>A change of type for the one word of a scene that matters most.</summary>
public enum KeywordType
{
    None,
    /// <summary>Hollow until it is sung, then filled.</summary>
    Outline,
    /// <summary>Set in the look's other typeface.</summary>
    SecondFace,
    Slant,
    /// <summary>A line drawn under it as it is sung.</summary>
    Underline,
    /// <summary>A frame drawn around it as it is sung.</summary>
    Box,
}

/// <summary>The small pictures that can stand behind a word or fill the background of a refrain.</summary>
public enum Symbol
{
    None, Flame, Heart, Star, Moon, Sun, Drop, Bolt, Skull, Crown, Road, Wave, Eye, Bird, Flower, Key, Clock, Mountain, Cloud, Diamond, Note,
}

/// <summary>How a song draws its symbols. One way per song, so its pictures belong together.</summary>
public enum SymbolStyle { Solid, Line }

/// <summary>How a scene leaves the stage. The scene that follows straight after arrives the same way.</summary>
public enum SceneExit
{
    Fade,
    /// <summary>Turns a little as it fades; the next one untwists into place.</summary>
    Twist,
    /// <summary>Turns over like a card.</summary>
    Flip,
    /// <summary>The words sink.</summary>
    Sink,
    /// <summary>The words drift apart.</summary>
    Scatter,
    /// <summary>Leaves to the left; the next comes from the right.</summary>
    Slide,
    /// <summary>The camera pushes through the words into the next scene.</summary>
    ZoomThrough,
}

/// <summary>What lies over the backdrop of a look.</summary>
public enum Texture
{
    None,
    /// <summary>Fine horizontal lines, as on an old monitor.</summary>
    Scanlines,
    /// <summary>A grid of print dots.</summary>
    Halftone,
    /// <summary>Paper grain.</summary>
    Grain,
    /// <summary>Soft patches of light that drift slowly.</summary>
    Leaks,
}
