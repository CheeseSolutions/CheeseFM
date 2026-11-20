using LocalFM.Metadata;

namespace LocalFM.App.Kinetic;

[Flags]
public enum WordFlags
{
    None = 0,
    /// <summary>Sung much longer than its syllables need: a held note.</summary>
    Hold = 1 << 0,
    /// <summary>In parentheses: a backing vocal.</summary>
    Backing = 1 << 1,
    Caps = 1 << 2,
    Exclaim = 1 << 3,
    Question = 1 << 4,
    /// <summary>A small connecting word.</summary>
    Stop = 1 << 5,
    /// <summary>Also a word of the song's title.</summary>
    Hook = 1 << 6,
    LineEnd = 1 << 7,
    /// <summary>No start was heard for this word; its time is spread between its neighbours.</summary>
    Guessed = 1 << 8,
    /// <summary>Picked out in colour on stage. Set by the director, not the aligner.</summary>
    Accent = 1 << 9,
}

/// <summary>A word with the time it is sung (seconds) and how much it should stand out (0..1).</summary>
public readonly record struct AlignedWord(double Start, double End, int CharStart, int CharLength, float Emphasis, WordFlags Flags);

/// <summary>
/// A lyric line with timed words. <see cref="LineLevel"/> means the word times are not trustworthy: animate
/// the line as a whole and do not hit single words on their times.
/// </summary>
public sealed record AlignedLine(int Index, string Text, double Start, double End, float Confidence, bool LineLevel, AlignedWord[] Words);

/// <summary><see cref="Offset"/> is how far the whole lyric sheet was found to be off (seconds, added to its times).</summary>
public sealed record AlignedLyrics(double Offset, AlignedLine[] Lines);

public sealed record AlignOptions
{
    public static readonly AlignOptions Default = new();

    /// <summary>How far (seconds) a syllable may sit from where an even pace would put it, before that costs much.</summary>
    public double PriorSigma { get; init; } = 0.40;
    /// <summary>The same for a line's first word, which the line's own time stamp pins down.</summary>
    public double FirstSigma { get; init; } = 0.15;
    /// <summary>How far the gap between two syllables may differ from the expected gap.</summary>
    public double StepSigma { get; init; } = 0.30;
    public double StepWeight { get; init; } = 1.0;
    /// <summary>What landing a syllable on a strong start is worth.</summary>
    public double OnsetReward { get; init; } = 1.5;
    /// <summary>What it costs to leave a strong start without a syllable.</summary>
    public double SkipPenalty { get; init; } = 0.8;
    /// <summary>What it costs to give a syllable no start of its own.</summary>
    public double FreePenalty { get; init; } = 1.5;
    /// <summary>
    /// Whether lyrics timed by line only get their words timed from the audio. Off: measured on real rock
    /// tracks the result is not good enough to act on (see the note in <see cref="TrackAnalyzer"/>), so such
    /// lines keep their estimated word times and are animated as a whole. The tests and the evaluation tool
    /// switch it on.
    /// </summary>
    public bool UseAudioForLineTimed { get; init; }
    /// <summary>Lines scoring below this are animated as a whole.</summary>
    public double Gate { get; init; } = 0.45;
    /// <summary>The largest whole-sheet shift looked for, seconds.</summary>
    public double MaxOffset { get; init; } = 0.8;
    /// <summary>How far the best shift must stand out from the others (in spreads) to be believed. Moving a
    /// whole sheet by mistake is the worst error there is, so this is strict.</summary>
    public double OffsetClarity { get; init; } = 6;
    /// <summary>Word-timed lyrics are only nudged, by at most this.</summary>
    public double SnapWindow { get; init; } = 0.06;
    /// <summary>No word is sung faster than this per syllable.</summary>
    public double MinPerSyllable { get; init; } = 0.07;
}

/// <summary>
/// Works out when each word of a line is sung. Lyrics usually only say when a line starts; the audio analysis
/// knows where sung syllables probably begin. Each line's words are laid over those starts, in order, staying
/// close to where the syllable counts would put them. Lines where that does not work are marked, not guessed.
/// </summary>
public static class WordAligner
{
    private sealed class Line
    {
        public int Index;
        public string Text = "";
        public double Time, Limit;
        public bool Real;
        public IReadOnlyList<WordTiming> Given = [];
        public LyricToken[] Tokens = [];
        public int[] Syllables = [];
        public bool[] Stop = [], Hook = [];
        public int TotalSyllables;
    }

    public static AlignedLyrics Align(IReadOnlyList<LyricLine> lines, TrackFeatures? features, ILyricLanguage language,
        string? title = null, AlignOptions? options = null)
    {
        var o = options ?? AlignOptions.Default;
        var given = Karaoke.Timings(lines, estimate: true);
        var hook = HookWords(title, language);
        Span<char> buffer = stackalloc char[64];

        var work = new List<Line>();
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i].Time is not { } time || given[i].Count == 0) continue;
            double limit = time.TotalSeconds + 8;
            for (int j = i + 1; j < lines.Count; j++)
                if (lines[j].Time is { } t && t > time) { limit = t.TotalSeconds; break; }
            var line = new Line
            {
                Index = i, Text = lines[i].Text, Time = time.TotalSeconds, Limit = limit,
                Real = lines[i].Words.Count > 0, Given = given[i],
            };
            int n = given[i].Count;
            line.Tokens = new LyricToken[n];
            line.Syllables = new int[n];
            line.Stop = new bool[n];
            line.Hook = new bool[n];
            bool backing = false;
            for (int w = 0; w < n; w++)
            {
                var g = given[i][w];
                line.Tokens[w] = LyricText.Describe(line.Text, g.CharStart, g.CharLength, ref backing);
                var bare = LyricText.Bare(line.Text.AsSpan(g.CharStart, g.CharLength), buffer);
                line.Syllables[w] = bare.Length == 0 ? 1 : language.Syllables(bare);
                line.Stop[w] = bare.Length == 0 || language.IsStopWord(bare);
                line.Hook[w] = !line.Stop[w] && hook.Contains(bare.ToString());
                line.TotalSyllables += line.Syllables[w];
            }
            work.Add(line);
        }

        var audio = features is { OnsetVocal.Length: > 0, Vocal.Length: > 0 } ? new Audio(features, work, o) : null;
        var result = new AlignedLine[work.Count];
        for (int l = 0; l < work.Count; l++)
        {
            var line = work[l];
            int n = line.Tokens.Length;
            var start = new double[n];
            var end = new double[n];
            var strength = new float[n];
            var found = new bool[n];
            float confidence;
            for (int w = 0; w < n; w++) { start[w] = line.Given[w].Start.TotalSeconds; end[w] = line.Given[w].End.TotalSeconds; }

            bool timedFromAudio = audio is not null && !line.Real && o.UseAudioForLineTimed;
            if (audio is null) confidence = line.Real ? 1 : 0;
            else if (line.Real) { audio.Snap(start, end, strength, found); confidence = 1; }
            else confidence = timedFromAudio ? audio.AlignLine(line, start, end, strength, found) : 0;

            var words = new AlignedWord[n];
            for (int w = 0; w < n; w++)
            {
                var t = line.Tokens[w];
                var flags = WordFlags.None;
                if (t.Backing) flags |= WordFlags.Backing;
                if (t.Caps) flags |= WordFlags.Caps;
                if (t.Exclaim) flags |= WordFlags.Exclaim;
                if (t.Question) flags |= WordFlags.Question;
                if (line.Stop[w]) flags |= WordFlags.Stop;
                if (line.Hook[w]) flags |= WordFlags.Hook;
                if (w == n - 1) flags |= WordFlags.LineEnd;
                if (timedFromAudio && !found[w]) flags |= WordFlags.Guessed;
                double length = end[w] - start[w];
                // A long word is only a held note when its times were measured, not spread evenly over the line.
                if (audio is not null && (line.Real || timedFromAudio) && length >= 0.5 && length > 2.5 * line.Syllables[w] * audio.Pace) flags |= WordFlags.Hold;

                float e = 0.15f + 0.25f * strength[w];
                if (flags.HasFlag(WordFlags.Hold)) e += 0.2f;
                if (audio is not null) e += 0.15f * audio.Loudness(start[w]);
                e += line.Stop[w] ? -0.15f : 0.1f;
                if (w == n - 1) e += 0.05f;
                if (t.Caps) e += 0.15f;
                if (t.Exclaim) e += 0.1f;
                if (line.Hook[w]) e += 0.3f;
                if (t.Backing) e -= 0.2f;
                words[w] = new AlignedWord(start[w], end[w], t.CharStart, t.CharLength, Math.Clamp(e, 0, 1), flags);
            }
            bool lineLevel = !line.Real && confidence < o.Gate;
            result[l] = new AlignedLine(line.Index, line.Text, start[0], end[^1], confidence, lineLevel, words);
        }
        return new AlignedLyrics(audio?.Offset ?? 0, result);
    }

    private static HashSet<string> HookWords(string? title, ILyricLanguage language)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(title)) return set;
        Span<char> buffer = stackalloc char[64];
        foreach (var t in LyricText.Words(title))
        {
            var bare = LyricText.Bare(title.AsSpan(t.CharStart, t.CharLength), buffer);
            if (bare.Length >= 3 && !language.IsStopWord(bare)) set.Add(bare.ToString());
        }
        return set;
    }

    /// <summary>The audio side: thresholds that fit this track, and the per-line search.</summary>
    private sealed class Audio
    {
        private readonly TrackFeatures _f;
        private readonly AlignOptions _o;
        private readonly double _dt;
        private readonly ushort[] _onset, _vocal;
        private readonly float _typicalOnset, _peakFloor, _voiced;

        public double Offset { get; }
        /// <summary>Seconds a syllable usually takes in this song.</summary>
        public double Pace { get; }

        public Audio(TrackFeatures features, List<Line> lines, AlignOptions options)
        {
            _f = features;
            _o = options;
            _dt = features.FastStep;
            _onset = features.OnsetVocal;
            _vocal = features.Vocal;

            var plain = lines.Where(l => !l.Real).ToList();
            Offset = options.UseAudioForLineTimed && plain.Count >= 8 ? FindOffset(plain) : 0;

            // The moments right after a line's time stamp are known singing: they say how strong a sung start
            // and how loud the voice are in this particular mix.
            var onsets = new List<float>();
            var levels = new List<float>();
            foreach (var l in lines)
            {
                double t = l.Time + (l.Real ? 0 : Offset);
                onsets.Add(Max(_onset, t - 0.1, t + 0.25));
                levels.Add(Mean(_vocal, t + 0.05, t + 0.45));
            }
            _typicalOnset = Median(onsets);
            // Most of the curve is "nothing started here": a real start has to stand well clear of that.
            var sorted = (ushort[])_onset.Clone();
            Array.Sort(sorted);
            float noise = sorted[sorted.Length * 3 / 4] / 65535f;
            _peakFloor = Math.Max(Math.Max(0.02f, 0.25f * _typicalOnset), 5 * noise);
            _voiced = 0.5f * Median(levels);

            var paces = new List<float>();
            foreach (var l in plain)
            {
                double start = l.Time + Offset;
                double sung = SungEnd(start, l.Limit + Offset) - start;
                if (l.TotalSyllables > 0 && sung > 0.2) paces.Add((float)(sung / l.TotalSyllables));
            }
            Pace = paces.Count == 0 ? 0.25 : Math.Clamp(Median(paces), 0.12, 0.7);
        }

        public float Loudness(double seconds) => _f.Slow(_f.Rms, seconds);

        private int Index(double seconds) => Math.Clamp((int)Math.Round(seconds / _dt), 0, _onset.Length - 1);
        private static float Value(ushort[] curve, int k) => curve[k] / 65535f;

        private float Max(ushort[] curve, double from, double to)
        {
            int a = Index(from), b = Index(to);
            ushort m = 0;
            for (int k = a; k <= b; k++) if (curve[k] > m) m = curve[k];
            return m / 65535f;
        }

        private float Mean(ushort[] curve, double from, double to)
        {
            int a = Index(from), b = Index(to);
            long sum = 0;
            for (int k = a; k <= b; k++) sum += curve[k];
            return sum / 65535f / (b - a + 1);
        }

        private static float Median(List<float> values)
        {
            if (values.Count == 0) return 0;
            values.Sort();
            return values[values.Count / 2];
        }

        /// <summary>
        /// Lyric sheets are often a little early or late throughout (tapped by hand, or made for another
        /// release). Tries every shift and keeps the one where the most lines start on a sung start, but only
        /// when it clearly stands out from the other shifts.
        /// </summary>
        private double FindOffset(List<Line> lines)
        {
            int steps = (int)Math.Round(_o.MaxOffset / _dt);
            var scores = new float[steps * 2 + 1];
            for (int s = -steps; s <= steps; s++)
            {
                float sum = 0;
                foreach (var l in lines)
                {
                    double t = l.Time + s * _dt;
                    sum += Max(_onset, t - 3 * _dt, t + 3 * _dt);
                }
                scores[s + steps] = sum;
            }
            var sorted = (float[])scores.Clone();
            Array.Sort(sorted);
            float median = sorted[sorted.Length / 2];
            var deviations = sorted.Select(v => Math.Abs(v - median)).ToArray();
            Array.Sort(deviations);
            float spread = 1.4826f * deviations[deviations.Length / 2] + 1e-6f;

            int best = 0;
            float bestScore = float.MinValue;
            for (int s = -steps; s <= steps; s++)
            {
                // Prefer the smaller shift when two are about as good.
                float score = (scores[s + steps] - median) * (1 - 0.2f * Math.Abs(s) / steps);
                if (score > bestScore) { bestScore = score; best = s; }
            }
            double shift = best * _dt;
            bool clear = (scores[best + steps] - median) / spread >= _o.OffsetClarity && scores[best + steps] > scores[steps] * 1.1f;
            return clear && Math.Abs(shift) >= 0.04 ? shift : 0;
        }

        /// <summary>Where the singing that starts at <paramref name="start"/> stops: the last voiced moment
        /// before the voice stays away for a while, at most <paramref name="limit"/>.</summary>
        private double SungEnd(double start, double limit)
        {
            if (_voiced <= 0) return limit;
            int a = Index(start), b = Index(limit), last = a, quiet = 0;
            for (int k = a; k <= b; k++)
            {
                if (Value(_vocal, k) >= _voiced) { last = k; quiet = 0; }
                else if (++quiet * _dt >= 0.4 && (k - a) * _dt >= 0.3) break;
            }
            return Math.Min(limit, last * _dt + 0.1);
        }

        /// <summary>Sung starts between two times: local peaks that stand out, at least 60 ms apart.</summary>
        private void Peaks(double from, double to, List<(double Time, float Strength)> into)
        {
            into.Clear();
            int a = Math.Max(1, Index(from)), b = Math.Min(_onset.Length - 2, Index(to));
            for (int k = a; k <= b; k++)
            {
                float v = Value(_onset, k);
                if (v < _peakFloor || _onset[k] <= _onset[k - 1] || _onset[k] < _onset[k + 1]) continue;
                double time = (k + PeakShift(k)) * _dt + TrackAnalyzer.OnsetBias;
                float strength = Math.Min(1, v / Math.Max(_typicalOnset, 1e-3f));
                if (into.Count > 0 && time - into[^1].Time < 0.06)
                {
                    if (strength > into[^1].Strength) into[^1] = (time, strength);
                }
                else into.Add((time, strength));
            }
        }

        private double PeakShift(int k)
        {
            double a = _onset[k - 1], b = _onset[k], c = _onset[k + 1], d = a - 2 * b + c;
            return d >= -1e-9 ? 0 : Math.Clamp(0.5 * (a - c) / d, -0.5, 0.5);
        }

        /// <summary>Word-timed lyrics are trusted: each word only moves to a sung start right next to it.</summary>
        public void Snap(double[] start, double[] end, float[] strength, bool[] found)
        {
            var peaks = new List<(double Time, float Strength)>();
            for (int w = 0; w < start.Length; w++)
            {
                Peaks(start[w] - _o.SnapWindow, start[w] + _o.SnapWindow, peaks);
                if (peaks.Count == 0) continue;
                var best = peaks.MaxBy(p => p.Strength);
                double before = w > 0 ? start[w - 1] + 0.03 : double.MinValue;
                if (best.Time <= before || best.Time >= end[w] - 0.03) continue;
                if (w > 0 && Math.Abs(end[w - 1] - start[w]) < 1e-6) end[w - 1] = best.Time;
                start[w] = best.Time;
                strength[w] = best.Strength;
                found[w] = true;
            }
        }

        /// <summary>
        /// Times the words of a line that only has a start time. Works in syllables, because that is what the
        /// audio shows: each sung start should carry one syllable, in order, without straying far from an even
        /// pace. A word starts where its first syllable does. Returns how far to trust the result (0..1).
        /// </summary>
        public float AlignLine(Line line, double[] start, double[] end, float[] strength, bool[] found)
        {
            int n = start.Length;
            double begin = line.Time + Offset, limit = Math.Max(begin + 0.2, line.Limit + Offset);
            double sungEnd = SungEnd(begin, limit);
            double stop = Math.Clamp(Math.Min(sungEnd, begin + Math.Max(0.5, line.TotalSyllables * Pace * 1.8)), begin + 0.2, limit);

            int units = line.TotalSyllables;
            var firstUnit = new int[n];
            // weight[u]: how much singing comes before syllable u. The last word is usually drawn out.
            var weight = new double[units + 1];
            for (int w = 0, u = 0; w < n; w++)
            {
                firstUnit[w] = u;
                for (int k = 0; k < line.Syllables[w]; k++, u++) weight[u + 1] = weight[u] + (w == n - 1 && n > 1 ? 1.5 : 1);
            }
            var prior = new double[units];
            for (int u = 0; u < units; u++) prior[u] = begin + (stop - begin) * weight[u] / weight[units];

            var peaks = new List<(double Time, float Strength)>();
            Peaks(begin - 0.15, stop + 0.05, peaks);
            if (peaks.Count > 64) peaks = peaks.OrderByDescending(p => p.Strength).Take(64).OrderBy(p => p.Time).ToList();
            int c = peaks.Count;
            var at = new double[units];
            var heard = new bool[units];
            var power = new float[units];

            if (c > 0)
            {
                // skip[j]: what it costs to leave every start before j unused. Starts before the line's own
                // time belong to the previous line and cost nothing.
                var skip = new double[c + 1];
                for (int j = 0; j < c; j++)
                    skip[j + 1] = skip[j] + (peaks[j].Time >= begin - 0.05 ? _o.SkipPenalty * peaks[j].Strength : 0);

                var cost = new double[units, c];
                var fromUnit = new int[units, c];
                var fromPeak = new int[units, c];
                for (int i = 0; i < units; i++)
                {
                    double sigma = i == 0 ? _o.FirstSigma : _o.PriorSigma;
                    for (int j = 0; j < c; j++)
                    {
                        double z = (peaks[j].Time - prior[i]) / sigma;
                        double own = z * z - _o.OnsetReward * peaks[j].Strength;
                        double best = _o.FreePenalty * i + skip[j] + own;
                        int bi = -1, bj = -1;
                        for (int pi = Math.Max(0, i - 4); pi < i; pi++)
                        {
                            double minGap = _o.MinPerSyllable * (i - pi);
                            for (int pj = 0; pj < j; pj++)
                            {
                                double gap = peaks[j].Time - peaks[pj].Time;
                                if (gap < minGap) continue;
                                double dz = (gap - (prior[i] - prior[pi])) / _o.StepSigma;
                                double total = cost[pi, pj] + _o.FreePenalty * (i - pi - 1) + (skip[j] - skip[pj + 1])
                                    + _o.StepWeight * dz * dz + own;
                                if (total < best) { best = total; bi = pi; bj = pj; }
                            }
                        }
                        cost[i, j] = best;
                        fromUnit[i, j] = bi;
                        fromPeak[i, j] = bj;
                    }
                }
                double final = _o.FreePenalty * units + skip[c];
                int endUnit = -1, endPeak = -1;
                for (int i = 0; i < units; i++)
                {
                    for (int j = 0; j < c; j++)
                    {
                        double total = cost[i, j] + _o.FreePenalty * (units - 1 - i) + (skip[c] - skip[j + 1]);
                        if (total < final) { final = total; endUnit = i; endPeak = j; }
                    }
                }
                while (endUnit >= 0)
                {
                    at[endUnit] = peaks[endPeak].Time;
                    power[endUnit] = peaks[endPeak].Strength;
                    heard[endUnit] = true;
                    (endUnit, endPeak) = (fromUnit[endUnit, endPeak], fromPeak[endUnit, endPeak]);
                }
            }

            // Syllables without a start of their own share the time between their neighbours evenly. Before
            // the first heard one they run from the line's own time; after the last, up to where singing stops.
            int left = -1;
            for (int u = 0; u <= units; u++)
            {
                if (u < units && !heard[u]) continue;
                double leftTime = left >= 0 ? at[left] : Math.Min(begin, u < units ? at[u] - 0.05 : begin);
                double rightTime = u < units ? at[u] : Math.Max(stop, leftTime + 0.1);
                double origin = weight[Math.Max(left, 0)], span = weight[u] - origin;
                for (int k = left + 1; k < u; k++)
                    at[k] = leftTime + (rightTime - leftTime) * (span > 0 ? (weight[k] - origin) / span : 0);
                left = u;
            }

            int heardCount = 0;
            float powerSum = 0;
            for (int u = 0; u < units; u++) if (heard[u]) { heardCount++; powerSum += power[u]; }
            for (int w = 0; w < n; w++)
            {
                start[w] = at[firstUnit[w]];
                found[w] = heard[firstUnit[w]];
                strength[w] = power[firstUnit[w]];
                if (w > 0 && start[w] < start[w - 1] + 0.04) start[w] = start[w - 1] + 0.04;
            }
            for (int w = 0; w < n; w++)
            {
                double until = w + 1 < n ? start[w + 1] : Math.Max(start[w] + 0.15, stop);
                end[w] = Math.Max(start[w] + 0.04, QuietCut(start[w], until));
            }
            if (heardCount == 0) return 0;
            float voiced = Math.Min(1, Mean(_vocal, begin, stop) / Math.Max(_voiced * 2, 1e-4f));
            return (float)heardCount / units * (0.4f + 0.6f * powerSum / heardCount) * (0.5f + 0.5f * voiced);
        }

        /// <summary>A word ends early when the voice goes quiet inside it.</summary>
        private double QuietCut(double start, double end)
        {
            if (_voiced <= 0) return end;
            int a = Index(start + 0.08), b = Index(end), run = 0;
            for (int k = a; k <= b; k++)
            {
                if (Value(_vocal, k) >= _voiced) { run = 0; continue; }
                if (++run * _dt >= 0.08) return Math.Min(end, (k - run + 1) * _dt);
            }
            return end;
        }
    }
}
