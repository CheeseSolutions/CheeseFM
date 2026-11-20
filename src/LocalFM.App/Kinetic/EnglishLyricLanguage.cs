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
