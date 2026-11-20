using System.Collections.Frozen;

namespace LocalFM.App.Kinetic;

public sealed class EnglishLyricLanguage : ILyricLanguage
{
    public static readonly EnglishLyricLanguage Instance = new();

    private static readonly FrozenSet<string> Stop = new[]
    {
        "a", "an", "the", "and", "or", "but", "so", "if", "of", "to", "in", "on", "at", "by", "for", "from", "with",
        "as", "is", "it", "its", "it's", "be", "am", "are", "was", "were", "been", "do", "does", "did", "have", "has",
        "had", "i", "i'm", "i'll", "i've", "i'd", "me", "my", "you", "your", "you're", "we", "our", "us", "he", "him",
        "his", "she", "her", "they", "them", "their", "that", "this", "these", "those", "there", "then", "than",
        "when", "what", "who", "how", "will", "would", "can", "could", "just", "not", "no", "oh", "ooh", "ah", "yeah",
        "la", "na", "uh", "mm", "hey", "into", "up", "out", "about", "all", "some", "too", "'cause", "cause", "gonna",
        "wanna", "gotta", "ain't", "don't", "can't", "won't", "that's", "there's", "let", "got", "get",
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, LyricMood> Moods = Build(
        (LyricMood.Fire, "fire flame flames burn burning burned burns blaze ember embers ash ashes smoke heat hot inferno spark sparks ignite torch lava hell"),
        (LyricMood.Water, "water rain raining rains river ocean sea wave waves tide flood drown drowning tears cry crying storm drip pour pouring swim deep shore"),
        (LyricMood.Night, "night nights midnight moon moonlight dark darkness stars star dream dreams dreaming sleep asleep shadow shadows dusk twilight"),
        (LyricMood.Light, "light lights sun sunshine sunlight shine shining bright glow glowing dawn morning gold golden day daylight heaven halo"),
        (LyricMood.Love, "love loved loving lover lovers heart hearts kiss kissed kisses baby darling honey hold touch desire forever together yours mine sweet"),
        (LyricMood.Dark, "dead death die dying kill grave blood bleeding bleed ghost ghosts demon demons devil evil pain fear afraid curse sin bones black"),
        (LyricMood.Joy, "happy joy smile smiling laugh laughing alive free freedom shine wonderful beautiful good sweet paradise celebrate"),
        (LyricMood.Sad, "sad lonely alone cry crying tears goodbye gone lost lose losing broken break breaking hurt hurts sorry miss missing empty blue"),
        (LyricMood.Anger, "hate rage angry fight fighting war scream screaming break destroy riot kill fury mad wreck smash enemy"),
        (LyricMood.Motion, "run running ride riding drive driving fly flying fall falling jump dance dancing move moving roll rolling spin spinning race rush fast road highway"),
        (LyricMood.Sky, "sky skies cloud clouds wind fly flying wings high higher air space heaven stars thunder lightning"),
        (LyricMood.Cold, "cold ice frozen freeze freezing snow winter frost chill shiver numb"),
        (LyricMood.Party, "party dance dancing club tonight drink drinking bass beat floor dj rock roll loud music sing singing"));

    private static readonly FrozenDictionary<string, WordEffect> Effects = Build(
        (WordEffect.Fire, "fire flame flames burn burning burned burns blaze ember embers inferno ignite torch hell"),
        (WordEffect.Frost, "cold ice icy frozen freeze freezing snow winter frost chill shiver numb"),
        (WordEffect.Rain, "rain raining rains tears cry crying drown drowning storm pour pouring flood"),
        (WordEffect.Night, "night midnight dark darkness shadow shadows blind"),
        (WordEffect.Float, "fly flying sky skies high higher wings heaven float floating rise rising"),
        (WordEffect.Fall, "fall falling fell drop dropped sink sinking crash"),
        (WordEffect.Shatter, "break breaking broken shatter shattered torn crack cracked destroy smash wreck"),
        (WordEffect.Heartbeat, "heart hearts heartbeat love loved lover alive"),
        (WordEffect.Streak, "run running ride riding drive driving fast race rush speed highway"),
        (WordEffect.Whisper, "whisper whispers quiet silence silent hush softly"));

    private static readonly FrozenDictionary<string, Symbol> Symbols = Build(
        (Kinetic.Symbol.Flame, "fire flame flames burn burning"),
        (Kinetic.Symbol.Heart, "heart hearts love lover"),
        (Kinetic.Symbol.Star, "star stars"),
        (Kinetic.Symbol.Moon, "moon moonlight midnight night"),
        (Kinetic.Symbol.Sun, "sun sunshine sunlight morning dawn"),
        (Kinetic.Symbol.Drop, "rain tears cry water"),
        (Kinetic.Symbol.Bolt, "thunder lightning electric shock power"),
        (Kinetic.Symbol.Skull, "dead death die devil poison grave"),
        (Kinetic.Symbol.Crown, "king queen crown throne"),
        (Kinetic.Symbol.Road, "road highway street ride"),
        (Kinetic.Symbol.Wave, "sea ocean wave waves river"),
        (Kinetic.Symbol.Eye, "eye eyes see watching"),
        (Kinetic.Symbol.Bird, "bird birds fly wings free freedom"),
        (Kinetic.Symbol.Flower, "rose roses flower flowers garden"),
        (Kinetic.Symbol.Key, "key door lock"),
        (Kinetic.Symbol.Clock, "time clock hour hours forever"),
        (Kinetic.Symbol.Mountain, "mountain mountains hill hills"),
        (Kinetic.Symbol.Cloud, "cloud clouds sky heaven"),
        (Kinetic.Symbol.Diamond, "diamond diamonds gold money rich"),
        (Kinetic.Symbol.Note, "song songs music sing singing melody"));

    private static readonly FrozenDictionary<string, Visuals.Rgb> Colours = new Dictionary<string, Visuals.Rgb>(StringComparer.Ordinal)
    {
        ["red"] = new(239, 68, 68), ["blue"] = new(96, 165, 250), ["green"] = new(74, 222, 128), ["gold"] = new(250, 204, 21),
        ["golden"] = new(250, 204, 21), ["yellow"] = new(253, 224, 71), ["purple"] = new(192, 132, 252), ["pink"] = new(244, 114, 182),
        ["silver"] = new(203, 213, 225), ["orange"] = new(251, 146, 60), ["white"] = new(255, 255, 255),
        ["black"] = new(0, 0, 0), ["crimson"] = new(239, 68, 68), ["scarlet"] = new(239, 68, 68), ["violet"] = new(192, 132, 252),
        ["grey"] = new(148, 163, 184), ["gray"] = new(148, 163, 184),
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>The first list a word is in wins.</summary>
    private static FrozenDictionary<string, T> Build<T>(params (T Value, string Words)[] lists) where T : struct
    {
        var map = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (var (value, words) in lists)
            foreach (var w in words.Split(' '))
                map.TryAdd(w, value);
        return map.ToFrozenDictionary(StringComparer.Ordinal);
    }

    public WordEffect Effect(ReadOnlySpan<char> word) =>
        Effects.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(word, out var effect) ? effect : WordEffect.None;

    public Symbol Symbol(ReadOnlySpan<char> word) =>
        Symbols.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(word, out var symbol) ? symbol : Kinetic.Symbol.None;

    public Visuals.Rgb? Colour(ReadOnlySpan<char> word) =>
        Colours.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(word, out var colour) ? colour : null;

    private static FrozenDictionary<string, LyricMood> Build(params (LyricMood Mood, string Words)[] lists)
    {
        var map = new Dictionary<string, LyricMood>(StringComparer.Ordinal);
        foreach (var (mood, words) in lists)
            foreach (var w in words.Split(' '))
                map[w] = map.GetValueOrDefault(w) | mood;
        return map.ToFrozenDictionary(StringComparer.Ordinal);
    }

    public bool IsStopWord(ReadOnlySpan<char> word) => Stop.GetAlternateLookup<ReadOnlySpan<char>>().Contains(word);

    public LyricMood Mood(ReadOnlySpan<char> word) =>
        Moods.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(word, out var mood) ? mood : LyricMood.None;

    /// <summary>Counts groups of vowels, then corrects for the commonest silent ones ("made", "walked").</summary>
    public int Syllables(ReadOnlySpan<char> word)
    {
        Span<char> w = stackalloc char[Math.Min(word.Length, 48)];
        int n = 0, digits = 0;
        foreach (char raw in word)
        {
            if (char.IsDigit(raw)) digits++;
            else if (char.IsLetter(raw) && n < w.Length) w[n++] = char.ToLowerInvariant(raw);
        }
        w = w[..n];
        if (n == 0) return Math.Max(1, digits);

        int count = 0;
        bool inVowels = false;
        foreach (char c in w)
        {
            bool vowel = IsVowel(c);
            if (vowel && !inVowels) count++;
            inVowels = vowel;
        }

        if (n > 2 && w[^1] == 'e' && !IsVowel(w[^2]))
        {
            // "made", "love": silent. "table", "little": the "le" is its own syllable.
            bool le = w[^2] == 'l' && n > 3 && !IsVowel(w[^3]);
            if (!le && count > 1) count--;
        }
        else if (n > 3 && w.EndsWith("ed") && !IsVowel(w[^3]) && w[^3] is not ('t' or 'd') && count > 1)
            count--; // "walked", but not "wanted"
        else if (n > 3 && w.EndsWith("es") && !IsVowel(w[^3]) && w[^3] is not ('s' or 'z' or 'x' or 'c' or 'g')
                 && !w.EndsWith("shes") && !w.EndsWith("ches") && count > 1)
            count--; // "makes", but not "kisses" or "changes"
        return Math.Max(1, count + digits);
    }

    private static bool IsVowel(char c) => c is 'a' or 'e' or 'i' or 'o' or 'u' or 'y';
}
