namespace LocalFM.App.Kinetic;

/// <summary>What a lyric word is about, as far as a word list can tell. Several may apply.</summary>
[Flags]
public enum LyricMood
{
    None = 0,
    Fire = 1 << 0,
    Water = 1 << 1,
    Night = 1 << 2,
    Light = 1 << 3,
    Love = 1 << 4,
    Dark = 1 << 5,
    Joy = 1 << 6,
    Sad = 1 << 7,
    Anger = 1 << 8,
    Motion = 1 << 9,
    Sky = 1 << 10,
    Cold = 1 << 11,
    Party = 1 << 12,
}

/// <summary>
/// The language-specific knowledge kinetic lyrics need. Words arrive bare: lower case, no punctuation around
/// them. To support another language, implement this and return it from <see cref="LyricLanguages.For"/>.
/// </summary>
public interface ILyricLanguage
{
    /// <summary>How many syllables the word is sung on, at least 1. An estimate is fine: it only spreads a
    /// line's time over its words.</summary>
    int Syllables(ReadOnlySpan<char> word);

    /// <summary>Small connecting words ("the", "and") that should not be emphasised.</summary>
    bool IsStopWord(ReadOnlySpan<char> word);

    /// <summary>Themes the word suggests, for picking colours and motion.</summary>
    LyricMood Mood(ReadOnlySpan<char> word);

    /// <summary>What the word could act out on stage ("fire" burns), or None.</summary>
    WordEffect Effect(ReadOnlySpan<char> word) => WordEffect.None;

    /// <summary>The picture that goes with the word ("heart"), or None.</summary>
    Symbol Symbol(ReadOnlySpan<char> word) => Kinetic.Symbol.None;

    /// <summary>The colour the word names ("gold"), in a shade that reads on a dark stage.</summary>
    Visuals.Rgb? Colour(ReadOnlySpan<char> word) => null;
}

public static class LyricLanguages
{
    /// <summary>The language to use for a track. English is the only one so far.</summary>
    public static ILyricLanguage For(string? languageCode) => EnglishLyricLanguage.Instance;
}
