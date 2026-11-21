using LocalFM.App.Kinetic;
using LocalFM.App.Visuals;
using LocalFM.Metadata;

namespace LocalFM.App.Tests;

public class KineticTests
{
    private const int Rate = TrackAnalyzer.Rate;

    /// <summary>Audio built in memory: clicks, sung-like tones in the middle, noise at the sides.</summary>
    private sealed class Synth(double seconds) : IAudioFrames
    {
        public readonly float[] Left = new float[(int)(seconds * Rate)], Right = new float[(int)(seconds * Rate)];
        private readonly Random _random = new(7);
        private int _read;

        public int Read(Span<float> interleavedStereo)
        {
            int n = Math.Min(interleavedStereo.Length / 2, Left.Length - _read);
            for (int i = 0; i < n; i++) { interleavedStereo[i * 2] = Left[_read + i]; interleavedStereo[i * 2 + 1] = Right[_read + i]; }
            _read += n;
            return n;
        }

        /// <summary>A short drum-like hit in the middle.</summary>
        public void Click(double at, float level = 0.6f)
        {
            int from = (int)(at * Rate), length = Rate / 100;
            for (int i = 0; i < length && from + i < Left.Length; i++)
            {
                float v = level * MathF.Exp(-i / (length / 5f)) * ((float)_random.NextDouble() * 2 - 1);
                Left[from + i] += v;
                Right[from + i] += v;
            }
        }

        /// <summary>A held note with overtones in the middle, like a sung syllable.</summary>
        public void Note(double at, double length, double hz, float level = 0.25f)
        {
            int from = (int)(at * Rate), count = (int)(length * Rate);
            for (int i = 0; i < count && from + i < Left.Length; i++)
            {
                double t = i / (double)Rate;
                float envelope = MathF.Min(1, i / (Rate * 0.01f)) * MathF.Min(1, (count - i) / (Rate * 0.03f));
                double v = 0;
                for (int h = 1; h <= 8; h++) v += Math.Sin(2 * Math.PI * hz * h * t) / h;
                Left[from + i] += (float)(v * level * envelope);
                Right[from + i] += (float)(v * level * envelope);
            }
        }

        /// <summary>Different noise left and right: the sides of the mix, where the voice is not.</summary>
        public void SideNoise(float level)
        {
            for (int i = 0; i < Left.Length; i++)
            {
                Left[i] += level * ((float)_random.NextDouble() * 2 - 1);
                Right[i] += level * ((float)_random.NextDouble() * 2 - 1);
            }
        }
    }

    [Fact]
    public void Fft_matches_the_definition()
    {
        const int n = 64;
        var random = new Random(1);
        var input = new float[n];
        for (int i = 0; i < n; i++) input[i] = (float)random.NextDouble() - 0.5f;
        var re = new float[n];
        var im = new float[n];
        new RealFft(n).Forward(input, re, im);
        for (int k = 0; k <= n / 2; k++)
        {
            double wantRe = 0, wantIm = 0;
            for (int i = 0; i < n; i++)
            {
                wantRe += input[i] * Math.Cos(-2 * Math.PI * k * i / n);
                wantIm += input[i] * Math.Sin(-2 * Math.PI * k * i / n);
            }
            Assert.Equal(wantRe, re[k], 3);
            Assert.Equal(wantIm, im[k], 3);
        }
    }

    [Theory]
    [InlineData(90)]
    [InlineData(120)]
    [InlineData(174)]
    public void Finds_tempo_and_beats_of_a_click_track(double bpm)
    {
        var synth = new Synth(24);
        double period = 60 / bpm;
        for (double t = 0.5; t < 23.5; t += period) synth.Click(t);
        synth.SideNoise(0.01f);
        var f = TrackAnalyzer.Analyze(synth, null, CancellationToken.None);

        Assert.InRange(f.Bpm, bpm * 0.99, bpm * 1.01);
        Assert.True(f.BeatConfidence > 0.6f, $"confidence {f.BeatConfidence}");
        Assert.True(f.Beats.Length > 20 * bpm / 60 * 0.9, $"{f.Beats.Length} beats");
        int onTime = f.Beats.Count(b => Math.Abs(Math.IEEERemainder(b - 0.5, period)) < 0.02);
        Assert.True(onTime >= f.Beats.Length * 0.95, $"{onTime} of {f.Beats.Length} beats on a click; first beats {string.Join(" ", f.Beats.Take(6).Select(b => b.ToString("0.000")))}");
    }

    [Fact]
    public void Tag_tempo_settles_which_of_two_plausible_tempos_it_is()
    {
        var synth = new Synth(24);
        for (double t = 0.5; t < 23.5; t += 0.5) synth.Click(t);
        var f = TrackAnalyzer.Analyze(synth, 60, CancellationToken.None);
        Assert.InRange(f.Bpm, 59.4, 60.6);
    }

    [Fact]
    public void Silence_and_noise_have_no_beat()
    {
        var silence = TrackAnalyzer.Analyze(new Synth(12), null, CancellationToken.None);
        Assert.Equal(0, silence.Bpm);
        Assert.Empty(silence.Beats);
        Assert.Equal(0f, silence.BeatConfidence);

        var noise = new Synth(20);
        noise.SideNoise(0.3f);
        var f = TrackAnalyzer.Analyze(noise, null, CancellationToken.None);
        Assert.True(f.BeatConfidence < 0.3f, $"confidence {f.BeatConfidence}");

        var nothing = TrackAnalyzer.Analyze(new Synth(0.01), null, CancellationToken.None);
        Assert.Empty(nothing.OnsetVocal);
    }

    [Fact]
    public void Loudness_curve_follows_the_music()
    {
        var synth = new Synth(12);
        synth.Note(1, 4, 220, 0.02f);
        synth.Note(6, 4, 220, 0.4f);
        var f = TrackAnalyzer.Analyze(synth, null, CancellationToken.None);
        Assert.True(f.Slow(f.Rms, 8) > f.Slow(f.Rms, 3) + 0.3f);
        Assert.True(f.Slow(f.Rms, 11.5) < 0.05f);
        Assert.True(f.Fast(f.Vocal, 8) > 0.5f);
        Assert.Equal(12, f.Duration, 1);
    }

    [Fact]
    public void Features_survive_being_saved()
    {
        var synth = new Synth(10);
        for (double t = 0.5; t < 9.5; t += 0.5) synth.Click(t);
        synth.Note(2, 1, 300);
        var f = TrackAnalyzer.Analyze(synth, null, CancellationToken.None);

        var stream = new MemoryStream();
        f.Write(stream);
        stream.Position = 0;
        var back = TrackFeatures.Read(stream)!;
        Assert.Equal(f.Bpm, back.Bpm);
        Assert.Equal(f.Beats, back.Beats);
        Assert.Equal(f.OnsetVocal, back.OnsetVocal);
        Assert.Equal(f.Vocal, back.Vocal);
        Assert.Equal(f.Rms, back.Rms);
        Assert.Equal(f.OnsetFull, back.OnsetFull);
        Assert.Equal(f.Duration, back.Duration);
        Assert.Equal(f.FastStep, back.FastStep);

        // Another version, or a cut-off file, reads as "not there".
        var bytes = stream.ToArray();
        bytes[4] ^= 0x7F;
        Assert.Null(TrackFeatures.Read(new MemoryStream(bytes)));
        Assert.Null(TrackFeatures.Read(new MemoryStream(stream.ToArray(), 0, 40)));
        Assert.Null(TrackFeatures.Read(new MemoryStream()));
    }

    [Fact]
    public void Cache_keeps_tracks_by_audio_hash()
    {
        string dir = Path.Combine(Path.GetTempPath(), "localfm-kinetic-" + Guid.NewGuid().ToString("N"));
        try
        {
            var cache = new FeatureCache(dir);
            Assert.Null(cache.TryLoad("abc"));
            var synth = new Synth(4);
            synth.Click(1);
            var f = TrackAnalyzer.Analyze(synth, null, CancellationToken.None);
            cache.Save("abc", f);
            Assert.Equal(f.OnsetVocal, cache.TryLoad("abc")!.OnsetVocal);
            Assert.Null(cache.TryLoad("other"));

            File.WriteAllText(Path.Combine(dir, "old.v0.lfk"), "x");
            cache.Trim();
            Assert.False(File.Exists(Path.Combine(dir, "old.v0.lfk")));
            Assert.NotNull(cache.TryLoad("abc"));
            cache.Trim(maxBytes: 0);
            Assert.Null(cache.TryLoad("abc"));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Theory]
    [InlineData("love", 1)]
    [InlineData("made", 1)]
    [InlineData("fire", 1)]
    [InlineData("little", 2)]
    [InlineData("walked", 1)]
    [InlineData("wanted", 2)]
    [InlineData("makes", 1)]
    [InlineData("kisses", 2)]
    [InlineData("beautiful", 3)]
    [InlineData("tonight", 2)]
    [InlineData("oh", 1)]
    [InlineData("yeah", 1)]
    [InlineData("the", 1)]
    [InlineData("remember", 3)]
    [InlineData("don't", 1)]
    [InlineData("hmm", 1)]
    public void Counts_english_syllables(string word, int syllables) =>
        Assert.Equal(syllables, EnglishLyricLanguage.Instance.Syllables(word));

    [Fact]
    public void Reads_words_and_their_spelling()
    {
        var words = LyricText.Words("Hold ON (hold on) now!");
        Assert.Equal(5, words.Count);
        Assert.Equal((5, 2), (words[1].CharStart, words[1].CharLength));
        Assert.True(words[1].Caps);
        Assert.False(words[0].Caps);
        Assert.True(words[2].Backing && words[3].Backing);
        Assert.False(words[4].Backing);
        Assert.True(words[4].Exclaim);
        Assert.Equal("hold on hold on now", LyricText.Normalize("Hold ON (hold on) now!"));
        Assert.True(EnglishLyricLanguage.Instance.IsStopWord("the"));
        Assert.False(EnglishLyricLanguage.Instance.IsStopWord("fire"));
        Assert.True(EnglishLyricLanguage.Instance.Mood("burning").HasFlag(LyricMood.Fire));
    }

    /// <summary>A song of sung notes over a beat, with the lyric sheet that goes with it (line times only).</summary>
    private static (Synth Audio, List<LyricLine> Lines, List<double[]> Truth) Song(double sheetShift = 0, int lines = 10)
    {
        // Uneven on purpose: nothing a "same time per syllable" guess would get right.
        double[][] patterns = [[0, 0.30, 0.95, 1.30], [0, 0.55, 0.80, 1.45], [0, 0.25, 0.50, 1.20], [0, 0.70, 1.00, 1.25]];
        string[] texts = ["one two three four", "we sing it loud", "down by the sea", "hold me right now"];
        double[] pitches = [220, 262, 196, 294, 247];
        var audio = new Synth(4 + lines * 3.0);
        var sheet = new List<LyricLine>();
        var truth = new List<double[]>();
        for (int l = 0; l < lines; l++)
        {
            double start = 2 + l * 3.0 + (l % 3) * 0.11;
            var times = patterns[l % patterns.Length].Select(p => start + p).ToArray();
            for (int w = 0; w < times.Length; w++)
            {
                double until = w + 1 < times.Length ? times[w + 1] - 0.06 : times[w] + 0.5;
                audio.Note(times[w], until - times[w], pitches[(l + w) % pitches.Length]);
            }
            sheet.Add(new LyricLine(TimeSpan.FromSeconds(start + sheetShift), texts[l % texts.Length], []));
            truth.Add(times);
        }
        for (double t = 0.25; t < audio.Left.Length / (double)Rate - 0.5; t += 0.5) audio.Click(t, 0.3f);
        audio.SideNoise(0.03f);
        return (audio, sheet, truth);
    }

    /// <summary>Timing words from the audio is off by default (not good enough on real music yet).</summary>
    private static readonly AlignOptions FromAudio = new() { UseAudioForLineTimed = true };

    [Fact]
    public void By_default_line_timed_lyrics_are_not_timed_from_the_audio()
    {
        var (audio, sheet, _) = Song();
        var features = TrackAnalyzer.Analyze(audio, null, CancellationToken.None);
        var aligned = WordAligner.Align(sheet, features, EnglishLyricLanguage.Instance);
        var estimate = Karaoke.Timings(sheet, estimate: true);
        Assert.Equal(0, aligned.Offset);
        Assert.All(aligned.Lines, l => Assert.True(l.LineLevel));
        Assert.Equal(estimate[2][1].Start.TotalSeconds, aligned.Lines[2].Words[1].Start, 6);
    }

    private static string Report(AlignedLyrics aligned, List<double[]> truth) => string.Join("\n", aligned.Lines.Select((l, i) =>
        $"{l.Confidence:0.00}{(l.LineLevel ? " (line)" : "")}: " + string.Join(" ", l.Words.Select((w, k) => $"{(w.Start - truth[i][k]) * 1000:+0;-0}"))));

    [Fact]
    public void Words_land_on_the_sung_notes()
    {
        var (audio, sheet, truth) = Song();
        var features = TrackAnalyzer.Analyze(audio, null, CancellationToken.None);
        var aligned = WordAligner.Align(sheet, features, EnglishLyricLanguage.Instance, options: FromAudio);

        Assert.Equal(sheet.Count, aligned.Lines.Length);
        Assert.Equal(0, aligned.Offset);
        int close = 0, total = 0;
        for (int l = 0; l < truth.Count; l++)
            for (int w = 0; w < truth[l].Length; w++, total++)
                if (Math.Abs(aligned.Lines[l].Words[w].Start - truth[l][w]) < 0.05) close++;
        Assert.True(close >= total * 0.9, $"{close} of {total} words within 50 ms\n{Report(aligned, truth)}");
        Assert.True(aligned.Lines.Count(l => !l.LineLevel) >= truth.Count * 0.8, Report(aligned, truth));

        // The plain per-character estimate, for comparison, is far off on this song.
        var estimate = Karaoke.Timings(sheet, estimate: true);
        int estimateClose = 0;
        for (int l = 0; l < truth.Count; l++)
            for (int w = 0; w < truth[l].Length; w++)
                if (Math.Abs(estimate[l][w].Start.TotalSeconds - truth[l][w]) < 0.05) estimateClose++;
        Assert.True(estimateClose < close);

        foreach (var line in aligned.Lines)
        {
            Assert.True(line.Words[^1].Flags.HasFlag(WordFlags.LineEnd));
            for (int w = 0; w < line.Words.Length; w++)
            {
                Assert.True(line.Words[w].End > line.Words[w].Start);
                if (w > 0) Assert.True(line.Words[w].Start >= line.Words[w - 1].End - 1e-6);
            }
        }
    }

    [Theory]
    [InlineData(0.30)]
    [InlineData(-0.25)]
    public void A_sheet_that_is_off_throughout_is_shifted_back(double shift)
    {
        var (audio, sheet, truth) = Song(shift, lines: 12);
        var features = TrackAnalyzer.Analyze(audio, null, CancellationToken.None);
        var aligned = WordAligner.Align(sheet, features, EnglishLyricLanguage.Instance, options: FromAudio);

        Assert.InRange(aligned.Offset, -shift - 0.04, -shift + 0.04);
        int close = 0, total = 0;
        for (int l = 0; l < truth.Count; l++)
            for (int w = 0; w < truth[l].Length; w++, total++)
                if (Math.Abs(aligned.Lines[l].Words[w].Start - truth[l][w]) < 0.06) close++;
        Assert.True(close >= total * 0.85, $"{close} of {total}\n{Report(aligned, truth)}");
    }

    [Fact]
    public void A_shifted_sheet_moves_as_a_whole_when_its_words_are_not_timed_from_the_audio()
    {
        var (audio, sheet, truth) = Song(0.45, lines: 12);
        var features = TrackAnalyzer.Analyze(audio, null, CancellationToken.None);
        var aligned = WordAligner.Align(sheet, features, EnglishLyricLanguage.Instance);

        Assert.InRange(aligned.Offset, -0.49, -0.41);
        Assert.All(aligned.Lines, l => Assert.True(l.LineLevel));
        for (int l = 0; l < truth.Count; l++) Assert.InRange(aligned.Lines[l].Start, truth[l][0] - 0.05, truth[l][0] + 0.05);

        var left = WordAligner.Align(sheet, features, EnglishLyricLanguage.Instance, options: new AlignOptions { FindSheetShift = false });
        Assert.Equal(0, left.Offset);
        Assert.Equal(sheet[3].Time!.Value.TotalSeconds, left.Lines[3].Start, 6);
    }

    [Fact]
    public void Single_lines_can_be_moved_onto_the_voice_coming_in()
    {
        // A sheet tapped unevenly: every line a little early or late in turn.
        var (audio, sheet, truth) = Song(lines: 12);
        for (int l = 0; l < sheet.Count; l++)
            sheet[l] = sheet[l] with { Time = sheet[l].Time!.Value + TimeSpan.FromSeconds(l % 2 == 0 ? -0.12 : 0.1) };
        var features = TrackAnalyzer.Analyze(audio, null, CancellationToken.None);

        var asTapped = WordAligner.Align(sheet, features, EnglishLyricLanguage.Instance);
        Assert.Contains(asTapped.Lines, l => Math.Abs(l.Start - truth[l.Index][0]) > 0.09);

        var corrected = WordAligner.Align(sheet, features, EnglishLyricLanguage.Instance, options: new AlignOptions { CorrectLines = true });
        Assert.All(corrected.Lines, l => Assert.InRange(l.Start, truth[l.Index][0] - 0.05, truth[l.Index][0] + 0.05));
    }

    [Fact]
    public void Lyrics_that_do_not_fit_the_audio_are_not_trusted()
    {
        // Steady noise: nothing is sung anywhere.
        var audio = new Synth(34);
        audio.SideNoise(0.2f);
        var (_, sheet, _) = Song();
        var features = TrackAnalyzer.Analyze(audio, null, CancellationToken.None);
        var aligned = WordAligner.Align(sheet, features, EnglishLyricLanguage.Instance, options: FromAudio);
        Assert.Equal(0, aligned.Offset);
        Assert.All(aligned.Lines, l => Assert.True(l.LineLevel, $"confidence {l.Confidence}"));
        Assert.All(aligned.Lines, l => Assert.True(l.Words.Zip(l.Words.Skip(1)).All(p => p.Second.Start > p.First.Start)));
    }

    [Fact]
    public void Without_analysis_lines_keep_their_estimated_words()
    {
        var (_, sheet, _) = Song();
        var aligned = WordAligner.Align(sheet, null, EnglishLyricLanguage.Instance, title: "Sing It Loud");
        var estimate = Karaoke.Timings(sheet, estimate: true);
        Assert.All(aligned.Lines, l => Assert.True(l.LineLevel));
        Assert.Equal(estimate[1][2].Start.TotalSeconds, aligned.Lines[1].Words[2].Start, 6);

        // Title words stand out; small words do not.
        var line = aligned.Lines[1]; // "we sing it loud"
        Assert.True(line.Words[1].Flags.HasFlag(WordFlags.Hook));
        Assert.True(line.Words[0].Flags.HasFlag(WordFlags.Stop));
        Assert.True(line.Words[1].Emphasis > line.Words[0].Emphasis + 0.3f);
    }

    [Fact]
    public void Word_timed_lyrics_are_only_nudged()
    {
        var (audio, sheet, truth) = Song();
        // The sheet has every word, each 40 ms late.
        var timed = sheet.Select((l, i) =>
        {
            var tokens = LyricText.Words(l.Text);
            var words = tokens.Select((t, w) => new LyricWord(TimeSpan.FromSeconds(truth[i][w] + 0.04),
                w + 1 < tokens.Count ? TimeSpan.FromSeconds(truth[i][w + 1] + 0.04) : null, t.CharStart, t.CharLength)).ToList();
            return l with { Words = words };
        }).ToList();
        var features = TrackAnalyzer.Analyze(audio, null, CancellationToken.None);
        var aligned = WordAligner.Align(timed, features, EnglishLyricLanguage.Instance);

        Assert.All(aligned.Lines, l => Assert.False(l.LineLevel));
        double worst = 0, sum = 0;
        int n = 0;
        for (int l = 0; l < truth.Count; l++)
            for (int w = 0; w < truth[l].Length; w++, n++)
            {
                double error = Math.Abs(aligned.Lines[l].Words[w].Start - truth[l][w]);
                worst = Math.Max(worst, error);
                sum += error;
            }
        Assert.True(worst <= 0.1 + 1e-6, $"worst {worst}");
        Assert.True(sum / n < 0.03, $"mean {sum / n}\n{Report(aligned, truth)}");
    }
}
