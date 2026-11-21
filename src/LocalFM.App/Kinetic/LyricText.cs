namespace LocalFM.App.Kinetic;

/// <summary>Where a word sits in its line, and what its spelling says about how to show it.</summary>
public readonly record struct LyricToken(int CharStart, int CharLength, bool Caps, bool Backing, bool Exclaim, bool Question);

/// <summary>Reading lyric text as words, the same way for every language.</summary>
public static class LyricText
{
    private const string Closers = ")\"'”’";

    /// <summary>Splits a line at whitespace. Text in parentheses is a backing vocal.</summary>
    public static List<LyricToken> Words(string text)
    {
        var list = new List<LyricToken>();
        bool backing = false;
        int i = 0;
        while (i < text.Length)
        {
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            int from = i;
            while (i < text.Length && !char.IsWhiteSpace(text[i])) i++;
            if (i > from) list.Add(Describe(text, from, i - from, ref backing));
        }
        return list;
    }

    /// <summary>The same description for a word whose place is already known (word-timed lyrics).
    /// <paramref name="backing"/> carries "inside parentheses" from one word of the line to the next.</summary>
    public static LyricToken Describe(string text, int start, int length, ref bool backing)
    {
        var raw = text.AsSpan(start, length);
        if (raw.Contains('(')) backing = true;
        bool isBacking = backing;
        if (raw.Contains(')')) backing = false;

        int letters = 0, upper = 0;
        foreach (char c in raw)
        {
            if (!char.IsLetter(c)) continue;
            letters++;
            if (char.IsUpper(c)) upper++;
        }
        var end = raw.TrimEnd(Closers);
        return new LyricToken(start, length, letters >= 2 && upper == letters, isBacking, end.EndsWith('!'), end.EndsWith('?'));
    }

    /// <summary>The word without the punctuation around it, lower case, written into <paramref name="buffer"/>.</summary>
    public static ReadOnlySpan<char> Bare(ReadOnlySpan<char> word, Span<char> buffer)
    {
        int from = 0, to = word.Length;
        while (from < to && !char.IsLetterOrDigit(word[from])) from++;
        while (to > from && !char.IsLetterOrDigit(word[to - 1])) to--;
        int n = Math.Min(to - from, buffer.Length);
        for (int i = 0; i < n; i++)
        {
            char c = word[from + i];
            buffer[i] = c is '’' or '‘' ? '\'' : char.ToLowerInvariant(c);
        }
        return buffer[..n];
    }

    /// <summary>A line reduced to its bare words, so "Hold on!" and "hold on" count as the same line.</summary>
    public static string Normalize(string text)
    {
        var sb = new System.Text.StringBuilder(text.Length);
        Span<char> buffer = stackalloc char[64];
        foreach (var t in Words(text))
        {
            var bare = Bare(text.AsSpan(t.CharStart, t.CharLength), buffer);
            if (bare.Length == 0) continue;
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(bare);
        }
        return sb.ToString();
    }
}
