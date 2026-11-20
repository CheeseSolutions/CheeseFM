using System.Runtime.InteropServices;
using LocalFM.App.Visuals;
using LocalFM.Native;

namespace LocalFM.App.Kinetic;

/// <summary>A source of interleaved stereo audio at <see cref="TrackAnalyzer.Rate"/>; returns frames read, 0 at the end.</summary>
internal interface IAudioFrames
{
    int Read(Span<float> interleavedStereo);
}

/// <summary>
/// Listens to a whole track once, faster than it plays, and writes down what kinetic lyrics need to know:
/// where the beats are, how intense the music is over time, and where sung syllables probably start.
/// No learned models: a spectrogram, a few filters and dynamic programming.
/// </summary>
public static class TrackAnalyzer
{
    /// <summary>Everything is analysed at this rate; the decoder resamples.</summary>
    public const int Rate = 22050;
    private const int N = 1024, Hop = 220, Bins = N / 2 + 1, MelBands = 80;
    /// <summary>Seconds between analysis frames (about 10 ms).</summary>
    public const double Step = Hop / (double)Rate;
    private const int OnsetLag = 2;
    /// <summary>A sound that starts loudly shows up in the spectrogram as soon as the analysis window touches
    /// it, a little before it is heard: onset times are moved later by this much to compensate.</summary>
    internal const double OnsetBias = 0.0;

    private const double VoiceLowHz = 200, VoiceHighHz = 4000;
    private const double VoiceLevelLowHz = 150, VoiceLevelHighHz = 5000;
    private const int VoiceBands = 24;

    public static TrackFeatures Analyze(string path, double? tagBpm, CancellationToken ct)
    {
        using var decoder = Decoder.Open(path, Rate);
        return Analyze(new DecoderFrames(decoder), tagBpm, ct);
    }

    private sealed class DecoderFrames(Decoder decoder) : IAudioFrames
    {
        public int Read(Span<float> interleavedStereo) => decoder.Read(interleavedStereo);
    }

    internal static TrackFeatures Analyze(IAudioFrames source, double? tagBpm, CancellationToken ct)
    {
        var spectra = new Spectra();
        long samples = spectra.Run(source, ct);
        int frames = spectra.Frames;
        if (frames < 8)
            return new TrackFeatures { Duration = samples / (double)Rate, FastStep = Step, SlowStep = Step * 2 };

        var full = CollectionsMarshal.AsSpan(spectra.Full);
        var centre = CollectionsMarshal.AsSpan(spectra.Centre);

        // New sound of any kind: how much each band grew, summed.
        var onsetFull = new float[frames];
        for (int k = OnsetLag; k < frames; k++)
        {
            float sum = 0;
            var now = full.Slice(k * MelBands, MelBands);
            var before = full.Slice((k - OnsetLag) * MelBands, MelBands);
            for (int b = 0; b < MelBands; b++) sum += MathF.Max(0, now[b] - before[b]);
            onsetFull[k] = sum;
        }
        RemoveLocalMean(onsetFull, 51);
        ct.ThrowIfCancellationRequested();

        double bpm = Tempo(onsetFull, Step, tagBpm, out float pulse);
        float[] beats = bpm > 0 ? Beats(onsetFull, Step, bpm) : [];
        float beatConfidence = beats.Length >= 8 ? Math.Clamp(pulse / 0.3f, 0, 1) : 0;
        ct.ThrowIfCancellationRequested();

        // NOTE, to be improved: these "where is the voice" curves are still too weak to time single words.
        // Measured on 18 line-timed rock tracks (KineticCli probe, November 2026, with each sheet moved by
        // the shift WordAligner finds): the sung-start curve is 1.75x as high at line starts as just before
        // them and 1.37x as high as inside the line. Guitars, bass and snare share the centre and the voice
        // range with the singer. There are no word-timed lyrics for real music to measure against yet, so
        // WordAligner does not use the curve for line-timed lyrics (AlignOptions.UseAudioForLineTimed).
        // Judge any change here with the probe first. Tried and not better on that measure: log or square
        // root compression, a harmonic/percussive split, removing what repeats bar after bar or what sounds
        // like other moments of the track (REPET), and shorter swells.
        //
        // The voice level: sound in the middle of the stereo image, in the voice range, that holds a pitch
        // and is not part of what the band repeats bar after bar.
        // Drums are short and wide in frequency, so a median along time keeps notes and drops hits.
        int lowBand = spectra.BandOf(VoiceLowHz), highBand = spectra.BandOf(VoiceHighHz);
        int voiceBands = highBand - lowBand;
        var fresh = NonRepeating(centre, frames, beats, lowBand, voiceBands, MelBands);
        var harmonic = new float[frames * voiceBands];
        Span<float> window = stackalloc float[17];
        for (int b = lowBand; b < highBand; b++)
        {
            for (int k = 0; k < frames; k++)
            {
                for (int i = 0; i < 17; i++) window[i] = centre[Math.Clamp(k + i - 8, 0, frames - 1) * MelBands + b];
                window.Sort();
                float along = window[8];
                var across = window[..9];
                for (int i = 0; i < 9; i++) across[i] = centre[k * MelBands + Math.Clamp(b + i - 4, 0, MelBands - 1)];
                across.Sort();
                float h = along * along, p = across[4] * across[4];
                harmonic[k * voiceBands + (b - lowBand)] = fresh[k * voiceBands + (b - lowBand)] * (h / (h + p + 1e-9f));
            }
            ct.ThrowIfCancellationRequested();
        }
        var vocal = new float[frames];
        for (int k = 0; k < frames; k++)
        {
            float level = 0;
            for (int b = 0; b < voiceBands; b++) level += harmonic[k * voiceBands + b];
            vocal[k] = level;
        }
        Smooth(vocal, 5);

        // A sung syllable is the centre swelling over about a tenth of a second, in whichever bands its pitch
        // and vowel put it: each band is smoothed and compared 100 ms apart. On a linear scale, so that the
        // loudest thing in the centre (usually the singer) counts most; compressing lets quiet picked strings
        // and reverb count as much as the voice.
        const int swell = 10;
        var linear = CollectionsMarshal.AsSpan(spectra.CentreLinear);
        var onsetVocal = new float[frames];
        var band = new float[frames];
        for (int b = 0; b < VoiceBands; b++)
        {
            for (int k = 0; k < frames; k++) band[k] = linear[k * VoiceBands + b];
            Smooth(band, 9);
            for (int k = swell; k < frames; k++) onsetVocal[k - swell / 2] += MathF.Max(0, band[k] - band[k - swell]);
        }
        RemoveLocalMean(onsetVocal, 51);

        var power = spectra.Power.ToArray();
        var kick = spectra.Kick.ToArray();
        var bright = spectra.Bright.ToArray();
        // Not compressed and not filtered: how much sound the middle of the stereo image carries in the voice
        // range. Too blunt to find syllables, but when a singer comes back in after a pause this rises more
        // reliably than anything finer, which is what finding a sheet's shift needs.
        var centreLevel = spectra.Voice.ToArray();
        float medianPower = Percentile(power, 0.5), loud = Percentile(power, 0.9), quiet = Percentile(power, 0.1);

        // Bar start: of every four beats, the one where the kick is usually strongest.
        int phase = 0;
        float phaseConfidence = 0;
        if (beats.Length >= 16)
        {
            Span<float> byPhase = stackalloc float[4];
            for (int i = 0; i < beats.Length; i++)
                byPhase[i & 3] += kick[Math.Clamp((int)Math.Round(beats[i] / Step), 0, frames - 1)];
            float best = 0, second = 0;
            for (int i = 0; i < 4; i++)
            {
                if (byPhase[i] > best) { second = best; best = byPhase[i]; phase = i; }
                else if (byPhase[i] > second) second = byPhase[i];
            }
            phaseConfidence = best > 0 ? (best - second) / best : 0;
        }

        var (key, major, keyConfidence) = KeyOf(spectra.Chroma);

        ToLevel(power, 10, 40);
        ToLevel(kick, 20, 30);
        Normalize(onsetFull, 0.995);
        Normalize(onsetVocal, 0.995);
        Normalize(vocal, 0.99);
        Normalize(centreLevel, 0.995);

        return new TrackFeatures
        {
            Duration = samples / (double)Rate,
            FastStep = Step,
            SlowStep = Step * 2,
            Bpm = bpm,
            BeatConfidence = beatConfidence,
            Beats = beats,
            DownbeatPhase = phase,
            DownbeatConfidence = phaseConfidence,
            Key = key,
            Major = major,
            KeyConfidence = keyConfidence,
            LoudnessDb = Db(medianPower),
            DynamicRangeDb = Math.Clamp(Db(loud) - Db(quiet), 0, 60),
            Rms = Coarse(power, peak: false),
            Kick = Coarse(kick, peak: false),
            Brightness = Coarse(bright, peak: false),
            OnsetFull = Coarse(onsetFull, peak: true),
            OnsetVocal = Fine(onsetVocal),
            Vocal = Fine(vocal),
            CentreLevel = Fine(centreLevel),
        };
    }

    private static float Db(float power) => 10 * MathF.Log10(power + 1e-10f);

    /// <summary>
    /// Takes away what repeats (Rafii and Pardo's REPET, following the beat). A band plays its riff and a
    /// drummer the same pattern bar after bar, while a singer rarely sings the same sound at the same place
    /// in several bars. So for every moment, look at the same place in the three bars before and after: what
    /// most of them share is backing, and only what rises above it is kept. Without a beat nothing is removed.
    /// </summary>
    private static float[] NonRepeating(ReadOnlySpan<float> centre, int frames, float[] beats, int lowBand, int voiceBands, int stride)
    {
        var result = new float[frames * voiceBands];
        bool repeats = beats.Length >= 16;
        Span<int> twins = stackalloc int[6];
        Span<float> values = stackalloc float[7];
        int beat = 0;
        for (int k = 0; k < frames; k++)
        {
            int count = 0;
            if (repeats)
            {
                double t = k * Step;
                while (beat < beats.Length - 2 && beats[beat + 1] <= t) beat++;
                double phase = (t - beats[beat]) / (beats[beat + 1] - beats[beat]);
                for (int bars = -3; bars <= 3; bars++)
                {
                    int other = beat + bars * 4;
                    if (bars == 0 || other < 0 || other + 1 >= beats.Length) continue;
                    int twin = (int)Math.Round((beats[other] + phase * (beats[other + 1] - beats[other])) / Step);
                    if (twin >= 0 && twin < frames) twins[count++] = twin;
                }
            }
            for (int b = 0; b < voiceBands; b++)
            {
                float own = centre[k * stride + lowBand + b];
                if (count < 2) { result[k * voiceBands + b] = own; continue; }
                values[0] = own;
                for (int i = 0; i < count; i++) values[i + 1] = centre[twins[i] * stride + lowBand + b];
                var all = values[..(count + 1)];
                all.Sort();
                result[k * voiceBands + b] = MathF.Max(0, own - all[count / 2]);
            }
        }
        return result;
    }

    /// <summary>The spectrogram pass: turns audio into per-frame band levels, one hop at a time.</summary>
    private sealed class Spectra
    {
        private readonly RealFft _fft = new(N);
        private readonly float[] _hann = new float[N];
        private readonly float[] _left = new float[N], _right = new float[N], _windowed = new float[N];
        private readonly float[] _reL = new float[N], _imL = new float[N], _reR = new float[N], _imR = new float[N];
        private readonly float[] _mid = new float[Bins], _mono = new float[Bins];
        private readonly (int Start, float[] Weights)[] _filters = new (int, float[])[MelBands];
        private readonly double[] _centreHz = new double[MelBands];
        private readonly int[] _pitchClass = new int[Bins];

        /// <summary>Band levels of the whole mix and of its stereo centre, MelBands per frame.</summary>
        public readonly List<float> Full = [], Centre = [];
        /// <summary>The stereo centre in the voice range, not compressed: VoiceBands per frame.</summary>
        public readonly List<float> CentreLinear = [];
        private readonly int[] _voiceBand = new int[Bins];
        public readonly List<float> Power = [], Kick = [], Bright = [], Voice = [];
        public readonly double[] Chroma = new double[12];
        public int Frames => Power.Count;

        public Spectra()
        {
            for (int i = 0; i < N; i++) _hann[i] = 0.5f - 0.5f * MathF.Cos(2 * MathF.PI * i / N);

            static double Mel(double hz) => 2595 * Math.Log10(1 + hz / 700);
            static double Hz(double mel) => 700 * (Math.Pow(10, mel / 2595) - 1);
            double lowMel = Mel(30), highMel = Mel(8000);
            var edges = new double[MelBands + 2];
            for (int i = 0; i < edges.Length; i++) edges[i] = Hz(lowMel + (highMel - lowMel) * i / (MelBands + 1)) * N / Rate;
            for (int b = 0; b < MelBands; b++)
            {
                double lo = edges[b], mid = edges[b + 1], hi = edges[b + 2];
                _centreHz[b] = mid * Rate / N;
                int from = (int)Math.Ceiling(lo), to = (int)Math.Floor(hi);
                var weights = new List<float>();
                for (int k = from; k <= to; k++)
                    weights.Add((float)Math.Max(0, k <= mid ? (k - lo) / (mid - lo) : (hi - k) / (hi - mid)));
                // At the bottom the bands are narrower than the FFT bins: give such a band its nearest bin.
                if (weights.Count == 0 || weights.Max() <= 0) { from = (int)Math.Round(mid); weights = [1f]; }
                _filters[b] = (from, weights.ToArray());
            }
            for (int k = 0; k < Bins; k++)
            {
                double hz = k * (double)Rate / N;
                // Bands of equal width in pitch.
                _voiceBand[k] = hz is >= VoiceLevelLowHz and < VoiceLevelHighHz
                    ? Math.Min(VoiceBands - 1, (int)(VoiceBands * Math.Log(hz / VoiceLevelLowHz) / Math.Log(VoiceLevelHighHz / VoiceLevelLowHz))) : -1;
                _pitchClass[k] = hz is < 65 or > 2000 ? -1 : ((int)Math.Round(12 * Math.Log2(hz / 440) + 69) % 12 + 12) % 12;
            }
        }

        /// <summary>The first band centred at or above <paramref name="hz"/>.</summary>
        public int BandOf(double hz)
        {
            for (int b = 0; b < MelBands; b++) if (_centreHz[b] >= hz) return b;
            return MelBands;
        }

        public long Run(IAudioFrames source, CancellationToken ct)
        {
            var chunk = new float[8192 * 2];
            // Frames are centred on their time: frame 0 has half a window of silence before the first sample.
            int fill = N / 2;
            long total = 0;
            int n;
            while ((n = source.Read(chunk)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                for (int i = 0; i < n; i++) Push(chunk[i * 2], chunk[i * 2 + 1], ref fill);
                total += n;
            }
            for (int i = 0; i < N / 2; i++) Push(0, 0, ref fill);
            return total;
        }

        private void Push(float l, float r, ref int fill)
        {
            _left[fill] = l;
            _right[fill] = r;
            if (++fill < N) return;
            Frame();
            Array.Copy(_left, Hop, _left, 0, N - Hop);
            Array.Copy(_right, Hop, _right, 0, N - Hop);
            fill = N - Hop;
        }

        private void Frame()
        {
            for (int i = 0; i < N; i++) _windowed[i] = _left[i] * _hann[i];
            _fft.Forward(_windowed, _reL, _imL);
            for (int i = 0; i < N; i++) _windowed[i] = _right[i] * _hann[i];
            _fft.Forward(_windowed, _reR, _imR);

            const float scale = 1f / (N / 4); // a full-scale sine reads 1
            float power = 0, kick = 0, weighted = 0, plain = 0, voice = 0;
            Span<float> bands = stackalloc float[VoiceBands];
            for (int k = 0; k < Bins; k++)
            {
                float lr = _reL[k], li = _imL[k], rr = _reR[k], ri = _imR[k];
                float mr = (lr + rr) * 0.5f, mi = (li + ri) * 0.5f;
                float mag = MathF.Sqrt(mr * mr + mi * mi) * scale;
                // 1 where left and right carry the same sound (the centre, where the lead voice sits), 0 where
                // they have nothing in common.
                float same = 2 * (lr * rr + li * ri) / (lr * lr + li * li + rr * rr + ri * ri + 1e-9f);
                same = Math.Clamp(same, 0, 1);
                _mono[k] = mag;
                _mid[k] = mag * same * same;

                double hz = k * (double)Rate / N;
                float sq = mag * mag;
                if (hz >= 60) power += sq;
                if (_voiceBand[k] >= 0) { voice += _mid[k]; bands[_voiceBand[k]] += _mid[k]; }
                if (hz is >= 40 and <= 120) kick += sq;
                if (hz >= 100) { weighted += (float)hz * mag; plain += mag; }
                if (_pitchClass[k] >= 0) Chroma[_pitchClass[k]] += mag;
            }
            for (int b = 0; b < MelBands; b++)
            {
                var (start, weights) = _filters[b];
                float all = 0, mid = 0;
                for (int i = 0; i < weights.Length && start + i < Bins; i++)
                {
                    all += weights[i] * _mono[start + i];
                    mid += weights[i] * _mid[start + i];
                }
                Full.Add(MathF.Log(1 + 1000 * all));
                Centre.Add(MathF.Log(1 + 1000 * mid));
            }
            Power.Add(power / 3); // mean square of the signal (Hann window, half spectrum)
            Kick.Add(MathF.Sqrt(kick));
            Voice.Add(voice);
            foreach (float v in bands) CentreLinear.Add(v);
            float centroid = plain > 1e-6f ? weighted / plain : 300;
            Bright.Add(Math.Clamp(MathF.Log2(centroid / 300) / MathF.Log2(6000f / 300), 0, 1));
        }
    }

    /// <summary>
    /// Tempo from how strongly the onset curve repeats: a candidate tempo scores by the repetition at one, two,
    /// three and four beats, less the repetition at the half-beats in between (which would mean the real beat
    /// is twice as fast). 0 when nothing repeats.
    /// </summary>
    internal static double Tempo(float[] onsets, double step, double? hint, out float strength)
    {
        strength = 0;
        int n = onsets.Length;
        int maxLag = Math.Min(n / 2, (int)(16 / step));
        if (maxLag < (int)(2 / step)) return 0;
        float mean = 0;
        foreach (float v in onsets) mean += v;
        mean /= n;
        var e = new float[n];
        double energy = 0;
        for (int i = 0; i < n; i++) { e[i] = onsets[i] - mean; energy += e[i] * e[i]; }
        if (energy < 1e-9) return 0;
        var acf = new float[maxLag + 1];
        for (int lag = 1; lag <= maxLag; lag++)
        {
            double sum = 0;
            for (int i = 0; i + lag < n; i++) sum += e[i] * e[i + lag];
            acf[lag] = (float)(sum / energy);
        }
        float At(double lag)
        {
            if (lag >= maxLag) return 0;
            int i = (int)lag;
            float f = (float)(lag - i);
            return acf[i] * (1 - f) + acf[i + 1] * f;
        }

        double centre = hint is > 30 and < 300 ? hint.Value : 120, width = hint is > 30 and < 300 ? 0.12 : 1.0;
        double best = 0, bestScore = double.MinValue;
        for (double bpm = 60; bpm <= 200; bpm += 0.25)
        {
            double p = 60 / bpm / step;
            double comb = At(p) + 0.8 * At(2 * p) + 0.6 * At(3 * p) + 0.5 * At(4 * p) - 0.5 * (At(0.5 * p) + At(1.5 * p));
            double octaves = Math.Log2(bpm / centre);
            double score = comb * Math.Exp(-0.5 * octaves * octaves / (width * width));
            if (score > bestScore) { bestScore = score; best = bpm; }
        }
        // Many periods apart, a small tempo error becomes a large miss: use that to settle the last decimals.
        double refined = best, refinedScore = double.MinValue;
        for (double bpm = best * 0.985; bpm <= best * 1.015; bpm += best * 0.0005)
        {
            double p = 60 / bpm / step, sum = 0;
            for (int m = 1; m * p < maxLag; m++) sum += At(m * p);
            if (sum > refinedScore) { refinedScore = sum; refined = bpm; }
        }
        double period = 60 / refined / step;
        strength = Math.Max(0, (At(period) + At(2 * period)) / 2);
        return strength > 0.01f ? refined : 0;
    }

    /// <summary>
    /// Beat times for a known tempo (Ellis, 2007): the chain of moments that are both loud in the onset curve
    /// and about one beat apart, found with dynamic programming.
    /// </summary>
    internal static float[] Beats(float[] onsets, double step, double bpm)
    {
        int n = onsets.Length;
        double period = 60 / bpm / step;
        if (n < period * 4) return [];

        double sumSq = 0;
        foreach (float v in onsets) sumSq += v * v;
        float norm = (float)Math.Sqrt(sumSq / n);
        if (norm < 1e-9f) return [];
        // Blur a little so a beat that lands between two frames still counts.
        double sigma = Math.Max(1, period / 32);
        int reach = (int)Math.Ceiling(sigma * 3);
        var local = new float[n];
        for (int i = 0; i < n; i++)
        {
            double sum = 0;
            for (int d = -reach; d <= reach; d++)
                if (i + d >= 0 && i + d < n) sum += onsets[i + d] * Math.Exp(-0.5 * d * d / (sigma * sigma));
            local[i] = (float)(sum / norm);
        }

        const double tightness = 100;
        int near = (int)Math.Round(period / 2), far = (int)Math.Round(period * 2);
        var penalty = new float[far + 1];
        for (int d = near; d <= far; d++) { double l = Math.Log(d / period); penalty[d] = (float)(tightness * l * l); }
        var total = new float[n];
        var back = new int[n];
        for (int i = 0; i < n; i++)
        {
            float best = 0;
            int from = -1;
            for (int d = near; d <= far && d <= i; d++)
            {
                float s = total[i - d] - penalty[d];
                if (s > best) { best = s; from = i - d; }
            }
            total[i] = local[i] + best;
            back[i] = from;
        }
        int last = n - 1;
        for (int i = Math.Max(0, n - (int)period - 1); i < n; i++) if (total[i] > total[last]) last = i;
        var chain = new List<int>();
        for (int i = last; i >= 0; i = back[i]) chain.Add(i);
        chain.Reverse();

        // Silence at either end still gets beats from the chain; drop those.
        float typical = 0;
        foreach (int i in chain) typical += local[i];
        typical /= chain.Count;
        int first = 0, end = chain.Count;
        while (first < end && local[chain[first]] < 0.1f * typical) first++;
        while (end > first && local[chain[end - 1]] < 0.1f * typical) end--;

        var beats = new float[end - first];
        for (int i = first; i < end; i++) beats[i - first] = (float)((chain[i] + Peak(local, chain[i])) * step + OnsetBias);
        return beats;
    }

    /// <summary>Where between its neighbours a peak really is, from a parabola through three points (-0.5..0.5).</summary>
    internal static double Peak(ReadOnlySpan<float> curve, int i)
    {
        if (i <= 0 || i >= curve.Length - 1) return 0;
        double a = curve[i - 1], b = curve[i], c = curve[i + 1], d = a - 2 * b + c;
        return d >= -1e-12 ? 0 : Math.Clamp(0.5 * (a - c) / d, -0.5, 0.5);
    }

    private static readonly double[] MajorProfile = [6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88];
    private static readonly double[] MinorProfile = [6.33, 2.68, 3.52, 5.38, 2.60, 3.53, 2.54, 4.75, 3.98, 2.69, 3.34, 3.17];

    /// <summary>Key by matching which notes sounded most against how often each note of a key is used
    /// (Krumhansl). A rough guess, good for a warm/cool colour hint and no more.</summary>
    private static (int Key, bool Major, float Confidence) KeyOf(double[] chroma)
    {
        if (chroma.Sum() < 1e-9) return (0, true, 0);
        double best = -2, second = -2;
        int key = 0;
        bool major = true;
        for (int tonic = 0; tonic < 12; tonic++)
        {
            foreach (bool isMajor in (ReadOnlySpan<bool>)[true, false])
            {
                double r = Correlation(chroma, isMajor ? MajorProfile : MinorProfile, tonic);
                if (r > best) { second = best; best = r; key = tonic; major = isMajor; }
                else if (r > second) second = r;
            }
        }
        return (key, major, (float)Math.Clamp((best - second) * 5, 0, 1));
    }

    private static double Correlation(double[] chroma, double[] profile, int tonic)
    {
        double meanA = chroma.Average(), meanB = profile.Average(), ab = 0, aa = 0, bb = 0;
        for (int i = 0; i < 12; i++)
        {
            double a = chroma[(i + tonic) % 12] - meanA, b = profile[i] - meanB;
            ab += a * b; aa += a * a; bb += b * b;
        }
        return aa < 1e-12 ? 0 : ab / Math.Sqrt(aa * bb);
    }

    /// <summary>Subtracts the average of the surrounding <paramref name="width"/> frames and keeps what
    /// stands out above it, so steady loudness does not count as "something started".</summary>
    private static void RemoveLocalMean(float[] x, int width)
    {
        int n = x.Length, half = width / 2;
        var prefix = new double[n + 1];
        for (int i = 0; i < n; i++) prefix[i + 1] = prefix[i] + x[i];
        for (int i = 0; i < n; i++)
        {
            int a = Math.Max(0, i - half), b = Math.Min(n, i + half + 1);
            x[i] = MathF.Max(0, x[i] - (float)((prefix[b] - prefix[a]) / (b - a)));
        }
    }

    private static void Smooth(float[] x, int width)
    {
        int n = x.Length, half = width / 2;
        var prefix = new double[n + 1];
        for (int i = 0; i < n; i++) prefix[i + 1] = prefix[i] + x[i];
        for (int i = 0; i < n; i++)
        {
            int a = Math.Max(0, i - half), b = Math.Min(n, i + half + 1);
            x[i] = (float)((prefix[b] - prefix[a]) / (b - a));
        }
    }

    private static float Percentile(float[] x, double fraction)
    {
        if (x.Length == 0) return 0;
        var sorted = (float[])x.Clone();
        Array.Sort(sorted);
        return sorted[Math.Clamp((int)(fraction * (sorted.Length - 1)), 0, sorted.Length - 1)];
    }

    /// <summary>Scales so the given percentile becomes 1, and clips above it.</summary>
    private static void Normalize(float[] x, double fraction)
    {
        float top = Percentile(x, fraction);
        if (top < 1e-9f) { Array.Clear(x); return; }
        for (int i = 0; i < x.Length; i++) x[i] = MathF.Min(1, x[i] / top);
    }

    /// <summary>Turns a linear measure into 0..1 over the top <paramref name="rangeDb"/> dB below the track's
    /// loudest moments: how the ear hears "quiet" and "loud".</summary>
    private static void ToLevel(float[] x, float dbPerDecade, float rangeDb)
    {
        float top = Percentile(x, 0.99);
        if (top < 1e-9f) { Array.Clear(x); return; }
        for (int i = 0; i < x.Length; i++)
            x[i] = Math.Clamp(1 + dbPerDecade * MathF.Log10(x[i] / top + 1e-9f) / rangeDb, 0, 1);
    }

    private static byte[] Coarse(float[] x, bool peak)
    {
        var result = new byte[(x.Length + 1) / 2];
        for (int i = 0; i < result.Length; i++)
        {
            float a = x[i * 2], b = i * 2 + 1 < x.Length ? x[i * 2 + 1] : a;
            result[i] = (byte)Math.Clamp((int)MathF.Round((peak ? MathF.Max(a, b) : (a + b) / 2) * 255), 0, 255);
        }
        return result;
    }

    private static ushort[] Fine(float[] x)
    {
        var result = new ushort[x.Length];
        for (int i = 0; i < x.Length; i++) result[i] = (ushort)Math.Clamp((int)MathF.Round(x[i] * 65535), 0, 65535);
        return result;
    }
}
