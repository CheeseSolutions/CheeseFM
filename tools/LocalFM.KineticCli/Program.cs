using System.Diagnostics;
using System.Globalization;
using LocalFM.App.Kinetic;
using LocalFM.Library;
using LocalFM.Library.Enrich;
using LocalFM.Metadata;
using Microsoft.Data.Sqlite;

// Kinetic lyrics workbench: runs the audio analysis and the word aligner outside the app, and measures them.
//   LocalFM.KineticCli analyze <file> [--bpm N]          tempo, confidences and how long the analysis took
//   LocalFM.KineticCli eval <file> <lyrics.lrc>          word timing error against word-timed (enhanced) LRC
//   LocalFM.KineticCli eval --library <library.db> [--limit N]
//                                                        the same for every track of a library that has
//                                                        word-timed lyrics (the library is opened read-only)
//   LocalFM.KineticCli eval --library <library.db> --held-out [--limit N]
//                                                        for lyrics timed by line only: joins each two lines
//                                                        into one, hides when the second starts, and checks
//                                                        where the aligner puts its first word
//   LocalFM.KineticCli dump <file> [--csv]               the analysed curves, one row per 10 ms
//   LocalFM.KineticCli timeline <file> <lyrics.lrc> [title] [--genre G]   the look and the scenes the director makes of a song
// "eval" hides the word times, lets the aligner work from the line times alone, and compares.
// Add --verbose to see every measured word.
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

var plain = args.Where((a, i) => !a.StartsWith("--") && (i == 0 || args[i - 1] is not ("--bpm" or "--limit" or "--library" or "--genre" or "--line-window" or "--line-span" or "--line-clarity"))).ToList();
string? Option(string name) => args.SkipWhile(a => a != name).Skip(1).FirstOrDefault();

switch (plain.FirstOrDefault())
{
    case "analyze" when plain.Count == 2:
    {
        double? bpm = double.TryParse(Option("--bpm"), CultureInfo.InvariantCulture, out double b) ? b : null;
        var (f, ms) = Analyze(plain[1], bpm);
        Console.WriteLine($"duration        {f.Duration:0.0} s");
        Console.WriteLine($"analysis        {ms} ms ({f.Duration * 1000 / Math.Max(1, ms):0}x realtime)");
        Console.WriteLine($"tempo           {f.Bpm:0.0} bpm, confidence {f.BeatConfidence:0.00}, {f.Beats.Length} beats");
        Console.WriteLine($"bar start       beat {f.DownbeatPhase} of 4, confidence {f.DownbeatConfidence:0.00}");
        Console.WriteLine($"key             {"C C# D D# E F F# G G# A A# B".Split(' ')[f.Key]} {(f.Major ? "major" : "minor")}, confidence {f.KeyConfidence:0.00}");
        Console.WriteLine($"loudness        {f.LoudnessDb:0.0} dB, range {f.DynamicRangeDb:0.0} dB");
        using var packed = new MemoryStream();
        f.Write(packed);
        Console.WriteLine($"cache size      {packed.Length / 1024} KB");
        return 0;
    }
    case "dump" when plain.Count == 2:
    {
        var (f, _) = Analyze(plain[1], null);
        Console.WriteLine("time,onset_vocal,vocal,onset_full,rms,kick,brightness,beat");
        int beat = 0;
        for (int k = 0; k < f.OnsetVocal.Length; k++)
        {
            double t = k * f.FastStep;
            bool onBeat = false;
            while (beat < f.Beats.Length && f.Beats[beat] < t + f.FastStep / 2) { onBeat = true; beat++; }
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{t:0.000},{f.OnsetVocal[k] / 65535f:0.000},{f.Vocal[k] / 65535f:0.000},{f.Slow(f.OnsetFull, t):0.000},{f.Slow(f.Rms, t):0.000},{f.Slow(f.Kick, t):0.000},{f.Slow(f.Brightness, t):0.000},{(onBeat ? 1 : 0)}"));
        }
        return 0;
    }
    case "probe" when Option("--library") is { } library:
    {
        // What the analysed curves do around the moments singing is known to start (the sheet's line times,
        // moved by the shift the aligner finds for the sheet), averaged over every line of every track: a
        // detector that hears sung starts shows a bump at 0. --no-shift leaves the sheets where they are;
        // --lines also tries the correction of single lines (--line-window, --line-span, --line-clarity).
        int limit = int.TryParse(Option("--limit"), out int l) ? l : 50;
        bool noShift = args.Contains("--no-shift");
        const int bins = 41; // -1 s .. +1 s in 50 ms steps
        var vocalOnset = new double[bins];
        var fullOnset = new double[bins];
        var level = new double[bins];
        int lines = 0, shifted = 0, tracks = 0, corrected = 0, correctable = 0, decoys = 0, decoyHits = 0;
        var nudges = new List<double>();
        bool correctLines = args.Contains("--lines");
        foreach (var (path, content, title, bpm) in Tracks(library, "lrc", limit))
        {
            if (!File.Exists(path)) continue;
            var (f, _) = Analyze(path, bpm);
            var sheet = Lrc.Parse(content, LyricsFormat.Lrc);
            var probeOptions = new AlignOptions { FindSheetShift = !noShift, CorrectLines = correctLines };
            if (double.TryParse(Option("--line-window"), CultureInfo.InvariantCulture, out double lw)) probeOptions = probeOptions with { LineWindow = lw };
            if (double.TryParse(Option("--line-span"), CultureInfo.InvariantCulture, out double ls)) probeOptions = probeOptions with { LineSpan = ls };
            if (double.TryParse(Option("--line-clarity"), CultureInfo.InvariantCulture, out double lc)) probeOptions = probeOptions with { LineClarity = lc };
            var aligned = WordAligner.Align(sheet, f, LyricLanguages.For(null), title, probeOptions);
            double shift = aligned.Offset;
            var starts = aligned.Lines.ToDictionary(a => a.Index, a => a.Start);
            tracks++;
            if (shift != 0) shifted++;
            // The same rule at moments that are not line starts (the sheet moved by 1.7 s) says how often it
            // moves a line onto something that only happens to be there.
            int ownCorrected = 0;
            foreach (var a in aligned.Lines)
            {
                double nudge = a.Start - (sheet[a.Index].Time!.Value.TotalSeconds + shift);
                if (Math.Abs(nudge) > 1e-6) { corrected++; ownCorrected++; nudges.Add(Math.Abs(nudge)); }
            }
            if (ownCorrected > 0)
            {
                correctable += aligned.Lines.Length;
                var decoy = sheet.Select(x => x with { Time = x.Time is { } time ? time + TimeSpan.FromSeconds(1.7) : null }).ToList();
                foreach (var a in WordAligner.Align(decoy, f, LyricLanguages.For(null), title, probeOptions with { SheetShift = shift }).Lines)
                {
                    decoys++;
                    if (Math.Abs(a.Start - (decoy[a.Index].Time!.Value.TotalSeconds + shift)) > 1e-6) decoyHits++;
                }
            }
            var own = new double[bins];
            int ownLines = 0;
            for (int index = 0; index < sheet.Count; index++)
            {
                var line = sheet[index];
                if (line.Text.Length == 0) continue;
                double t = starts.TryGetValue(index, out double moved) ? moved : line.Time!.Value.TotalSeconds + shift;
                for (int b = 0; b < bins; b++)
                {
                    double from = t + (b - bins / 2) * 0.05 - 0.025;
                    float v = 0, o = 0;
                    for (int k = f.FastIndex(from); k < f.FastIndex(from + 0.05) && k < f.OnsetVocal.Length; k++)
                        if (k >= 0) v = Math.Max(v, f.OnsetVocal[k] / 65535f);
                    o = Math.Max(f.Slow(f.OnsetFull, from), f.Slow(f.OnsetFull, from + 0.025));
                    vocalOnset[b] += v; own[b] += v; fullOnset[b] += o; level[b] += f.Fast(f.Vocal, from + 0.025);
                }
                lines++; ownLines++;
            }
            int best = Array.IndexOf(own, own.Max());
            Console.WriteLine($"{(title.Length > 28 ? title[..28] : title),-28} sheet moved {shift * 1000,5:+0;-0;0} ms, {ownCorrected,2} lines corrected, peak at {(best - bins / 2) * 50,5} ms, {own.Max() / Math.Max(1e-9, own.Average()):0.00}x the average, {ownLines} lines");
        }
        // Before a line the singer usually breathes; after it come the line's other syllables.
        double At(double[] c) => (c[bins / 2 - 1] + c[bins / 2] + c[bins / 2 + 1]) / 3;
        double Before(double[] c) => At(c) / (c[10..18].Sum() / 8);
        double After(double[] c) => At(c) / (c[23..41].Sum() / 18);
        Console.WriteLine();
        Console.WriteLine($"{shifted} of {tracks} sheets moved.");
        nudges.Sort();
        if (correctLines) Console.WriteLine($"Lines corrected: {100.0 * corrected / Math.Max(1, correctable):0}% (median {(nudges.Count > 0 ? nudges[nudges.Count / 2] * 1000 : 0):0} ms); the same rule at moments 1.7 s off: {100.0 * decoyHits / Math.Max(1, decoys):0}%");
        Console.WriteLine($"Sung starts at the line start: {Before(vocalOnset):0.00}x the 0.5-0.15 s before, {After(vocalOnset):0.00}x the 0.15-1 s after");
        Console.WriteLine($"Any starts at the line start:  {Before(fullOnset):0.00}x the 0.5-0.15 s before, {After(fullOnset):0.00}x the 0.15-1 s after");
        Console.WriteLine($"Voice level 0.5 s after against 0.5 s before: {level[bins / 2 + 10] / level[bins / 2 - 10]:0.00}x");
        if (!args.Contains("--verbose")) return 0;
        Console.WriteLine("  lag ms | sung starts | any starts | voice level");
        for (int b = 0; b < bins; b++)
            Console.WriteLine($"  {(b - bins / 2) * 50,6} | {vocalOnset[b] / lines,11:0.000} | {fullOnset[b] / lines,10:0.000} | {level[b] / lines,11:0.000}");
        return 0;
    }
    case "shift" when Option("--library") is { } library:
    {
        // How well each sheet fits its audio at shifts far beyond what the aligner looks for (+-30 s): a
        // sheet made for another version of the song (a video with an intro, another edit) shows up here.
        int limit = int.TryParse(Option("--limit"), out int l) ? l : 50;
        foreach (var (path, content, title, bpm) in Tracks(library, "lrc", limit))
        {
            if (!File.Exists(path)) continue;
            var (f, _) = Analyze(path, bpm);
            var sheet = Lrc.Parse(content, LyricsFormat.Lrc).Where(x => x.Text.Length > 0 && x.Time is not null).Select(x => x.Time!.Value.TotalSeconds).ToList();
            var level = f.CentreLevel;
            int span = (int)Math.Round(0.4 / f.FastStep), reach = (int)Math.Round(30 / f.FastStep);
            var prefix = new long[level.Length + 1];
            for (int i = 0; i < level.Length; i++) prefix[i + 1] = prefix[i] + level[i];
            float Rise(int k) => k - span < 0 || k + span > level.Length ? 0 : Math.Max(0, (prefix[k + span] - prefix[k]) - (prefix[k] - prefix[k - span])) / (65535f * span);
            var score = new double[2 * reach + 1];
            for (int s = -reach; s <= reach; s++)
                foreach (double t in sheet) score[s + reach] += Rise((int)Math.Round(t / f.FastStep) + s);
            var smooth = new double[score.Length];
            for (int i = 2; i < score.Length - 2; i++) smooth[i] = (score[i - 2] + score[i - 1] + score[i] + score[i + 1] + score[i + 2]) / 5;
            var sorted = smooth.Order().ToArray();
            double median = sorted[sorted.Length / 2], spread = sorted[sorted.Length * 3 / 4] - sorted[sorted.Length / 4] + 1e-9;
            int best = Array.IndexOf(smooth, smooth.Max());
            // The best shift outside a second around the first, for comparison.
            double second = 0; int secondAt = 0;
            for (int i = 0; i < smooth.Length; i++) if (Math.Abs(i - best) > 100 && smooth[i] > second) { second = smooth[i]; secondAt = i; }
            double last = sheet.Count > 0 ? sheet[^1] : 0;
            Console.WriteLine($"{(title.Length > 28 ? title[..28] : title),-28} best {(best - reach) * f.FastStep,7:+0.00;-0.00} s ({(smooth[best] - median) / spread,4:0.0} spreads), next {(secondAt - reach) * f.FastStep,7:+0.00;-0.00} s ({(second - median) / spread,4:0.0}), at 0: {(smooth[reach] - median) / spread,4:0.0}   audio {f.Duration,5:0} s, last line {last,5:0} s");
        }
        return 0;
    }
    case "eval" when Option("--library") is { } library:
    {
        int limit = int.TryParse(Option("--limit"), out int l) ? l : 50;
        bool heldOut = args.Contains("--held-out");
        var tracks = Tracks(library, heldOut ? "lrc" : "elrc", limit);
        if (tracks.Count == 0)
        {
            Console.Error.WriteLine(heldOut ? "No tracks with line-timed lyrics in that library."
                : "No tracks with word-timed lyrics in that library. Try --held-out, which works with line-timed lyrics.");
            return 1;
        }
        var all = new Tally();
        Console.WriteLine(Tally.Header);
        foreach (var (path, content, title, bpm) in tracks)
        {
            if (!File.Exists(path)) continue;
            try { all.Add(heldOut ? EvaluateHeldOut(path, content, title, bpm, args.Contains("--verbose")) : Evaluate(path, content, title, bpm)); }
            catch (IOException e) { Console.Error.WriteLine($"{title}: {e.Message}"); }
        }
        Console.WriteLine(new string('-', Tally.Header.Length));
        Console.WriteLine(all.Row("ALL"));
        return 0;
    }
    case "timeline" when plain.Count is 3 or 4:
    {
        // What the director makes of a song: each scene, its arrangement, and how much each word matters.
        var features = TrackAnalyzer.Analyze(plain[1], null, CancellationToken.None);
        string text = File.ReadAllText(plain[2]);
        var sheet = Lrc.Parse(text, text.Contains('<') ? LyricsFormat.EnhancedLrc : LyricsFormat.Lrc);
        string title = plain.Count == 4 ? plain[3] : Path.GetFileNameWithoutExtension(plain[1]);
        var aligned = WordAligner.Align(sheet, features, LyricLanguages.For(null), title);
        var language = LyricLanguages.For(null);
        string[] genres = Option("--genre") is { } genre ? [genre] : [];
        var style = StyleResolver.Resolve(new StyleInputs(genres, null, features, StyleResolver.Moods(aligned, language), Director.Seed(title)));
        Console.WriteLine($"look: {style.Name} ({style.Display} / {style.Body}, {style.Motion})");
        // A * marks the words picked out in colour.
        foreach (var scene in Director.Direct(aligned, features, title, null, Director.Seed(title), style).Scenes)
            Console.WriteLine($"{scene.Start,7:0.00}-{scene.End,7:0.00} {scene.Template,-10} {(scene.Chorus ? "chorus" : "      ")} {scene.Intensity:0.00}  "
                + string.Join(" ", scene.Words.Select(w => $"{w.Text}{(w.Flags.HasFlag(WordFlags.Accent) ? "*" : "")}({w.Emphasis:0.00})")));
        return 0;
    }
    case "eval" when plain.Count == 3:
    {
        Console.WriteLine(Tally.Header);
        Evaluate(plain[1], File.ReadAllText(plain[2]), Path.GetFileNameWithoutExtension(plain[1]), null);
        return 0;
    }
    default:
        Console.Error.WriteLine("usage: LocalFM.KineticCli analyze <file> [--bpm N] | eval <file> <lyrics.lrc> | eval --library <library.db> [--held-out] [--limit N] | dump <file>");
        return 1;
}

static (TrackFeatures Features, long Ms) Analyze(string path, double? bpm)
{
    var watch = Stopwatch.StartNew();
    var features = TrackAnalyzer.Analyze(Path.GetFullPath(path), bpm, CancellationToken.None);
    return (features, watch.ElapsedMilliseconds);
}

static Tally Evaluate(string path, string lrc, string title, double? bpm)
{
    var tally = new Tally();
    var truth = Lrc.Parse(lrc, LyricsFormat.EnhancedLrc);
    if (!truth.Any(l => l.Words.Count > 1)) { Console.Error.WriteLine($"{title}: no word-timed lines"); return tally; }
    var stripped = truth.Select(l => l with { Words = [] }).ToList();

    var (features, ms) = Analyze(path, bpm);
    var baseline = Karaoke.Timings(stripped, estimate: true);
    var aligned = WordAligner.Align(stripped, features, LyricLanguages.For(null), title, new AlignOptions { UseAudioForLineTimed = true });
    var byIndex = aligned.Lines.ToDictionary(l => l.Index);

    for (int i = 0; i < truth.Count; i++)
    {
        if (truth[i].Words.Count < 2 || !byIndex.TryGetValue(i, out var line)) continue;
        tally.Lines++;
        if (line.LineLevel) tally.GatedOut++;
        // The first word's time is the line's own time, which every method is given: only the others count.
        foreach (var word in truth[i].Words.OrderBy(w => w.CharStart).Skip(1))
        {
            int b = baseline[i].ToList().FindIndex(w => w.CharStart == word.CharStart);
            int a = Array.FindIndex(line.Words, w => w.CharStart == word.CharStart);
            if (a < 0 || b < 0) continue;
            double want = word.Start.TotalSeconds;
            tally.Baseline.Add(Math.Abs(baseline[i][b].Start.TotalSeconds - want));
            tally.Aligned.Add(Math.Abs(line.Words[a].Start - want));
            if (!line.LineLevel) tally.Trusted.Add(Math.Abs(line.Words[a].Start - want));
            else tally.BaselineOnGatedOut.Add(Math.Abs(baseline[i][b].Start.TotalSeconds - want));
            tally.Signed.Add(line.Words[a].Start - want);
        }
    }
    string name = title.Length > 28 ? title[..28] : title;
    Console.WriteLine(tally.Row(name) + $"  offset {aligned.Offset * 1000,5:0} ms  {features.Bpm,5:0.0} bpm ({features.BeatConfidence:0.00})  {ms} ms");
    return tally;
}

// Line-timed lyrics have one known time per line and nothing in between. Joining two lines into one hides the
// second line's time from the aligner, so where it puts that line's first word can be checked against the
// sheet. Those words follow a breath, so they are easier than the average word: read the result as an upper
// bound on how well mid-line words do.
static Tally EvaluateHeldOut(string path, string lrc, string title, double? bpm, bool verbose)
{
    var tally = new Tally();
    var sheet = Lrc.Parse(lrc, LyricsFormat.Lrc);
    var joined = new List<LyricLine>();
    var targets = new List<(int Line, int CharStart, double Time)>();
    for (int i = 0; i < sheet.Count; i++)
    {
        var a = sheet[i];
        var b = i + 1 < sheet.Count ? sheet[i + 1] : null;
        double gap = b is null ? 0 : (b.Time!.Value - a.Time!.Value).TotalSeconds;
        if (b is not null && a.Text.Length > 0 && b.Text.Length > 0 && gap is > 0.8 and < 7)
        {
            targets.Add((joined.Count, a.Text.Length + 1, b.Time!.Value.TotalSeconds));
            joined.Add(new LyricLine(a.Time, a.Text + " " + b.Text, []));
            i++;
        }
        else joined.Add(a);
    }
    if (targets.Count == 0) { Console.Error.WriteLine($"{title}: no line pairs to join"); return tally; }

    var (features, ms) = Analyze(path, bpm);
    var baseline = Karaoke.Timings(joined, estimate: true);
    var aligned = WordAligner.Align(joined, features, LyricLanguages.For(null), title, new AlignOptions { UseAudioForLineTimed = true });
    var byIndex = aligned.Lines.ToDictionary(l => l.Index);
    foreach (var (index, charStart, time) in targets)
    {
        if (!byIndex.TryGetValue(index, out var line)) continue;
        int b = baseline[index].ToList().FindIndex(w => w.CharStart == charStart);
        int a = Array.FindIndex(line.Words, w => w.CharStart == charStart);
        if (a < 0 || b < 0) continue;
        tally.Lines++;
        if (line.LineLevel) tally.GatedOut++;
        // The aligner answers in audio time; the sheet's times move with the shift it found.
        double want = time + aligned.Offset;
        double estimateError = baseline[index][b].Start.TotalSeconds - time, error = line.Words[a].Start - want;
        tally.Baseline.Add(Math.Abs(estimateError));
        tally.Aligned.Add(Math.Abs(error));
        if (!line.LineLevel) tally.Trusted.Add(Math.Abs(error));
        tally.Signed.Add(error);
        if (verbose)
            Console.WriteLine($"    {time,7:0.00}  estimate {estimateError * 1000,6:+0;-0}  aligned {error * 1000,6:+0;-0}  conf {line.Confidence:0.00}{(line.LineLevel ? " (line)" : "")}{(line.Words[a].Flags.HasFlag(WordFlags.Guessed) ? " guessed" : "")}  {line.Text}");
    }
    string name = title.Length > 28 ? title[..28] : title;
    Console.WriteLine(tally.Row(name) + $"  offset {aligned.Offset * 1000,5:0} ms  {features.Bpm,5:0.0} bpm ({features.BeatConfidence:0.00})  {ms} ms");
    return tally;
}

static List<(string Path, string Content, string Title, double? Bpm)> Tracks(string library, string format, int limit)
{
    if (Directory.Exists(library)) library = Path.Combine(library, "library.db");
    var cs = new SqliteConnectionStringBuilder { DataSource = library, Mode = SqliteOpenMode.ReadOnly }.ToString();
    using var c = new SqliteConnection(cs);
    c.Open();
    return c.Query("""
        SELECT f.path, l.content, t.title,
               (SELECT a.value FROM attribute a WHERE a.entity_type = 'recording' AND a.entity_id = l.recording_id AND a.key = 'bpm' LIMIT 1)
        FROM lyrics l
        JOIN track t ON t.recording_id = l.recording_id
        JOIN audio_file f ON f.track_id = t.id AND f.missing = 0
        WHERE l.format = $2
        GROUP BY l.recording_id
        ORDER BY t.title
        LIMIT $1
        """,
        r => (r.GetString(0), r.GetString(1), r.GetString(2),
              double.TryParse(r.Str(3), CultureInfo.InvariantCulture, out double bpm) && bpm > 0 ? bpm : (double?)null),
        limit, format);
}

/// <summary>Word-start errors (seconds) of the plain per-character estimate and of the aligner.</summary>
sealed class Tally
{
    public readonly List<double> Baseline = [], Aligned = [], Trusted = [], BaselineOnGatedOut = [], Signed = [];
    public int Lines, GatedOut;

    public const string Header =
        "track                         words | estimate: med  p90 <100ms | aligned: med  p90 <100ms | trusted lines: med  p90 <100ms | lines kept | bias";

    public void Add(Tally other)
    {
        Baseline.AddRange(other.Baseline); Aligned.AddRange(other.Aligned); Trusted.AddRange(other.Trusted);
        BaselineOnGatedOut.AddRange(other.BaselineOnGatedOut); Signed.AddRange(other.Signed);
        Lines += other.Lines; GatedOut += other.GatedOut;
    }

    public string Row(string name) =>
        $"{name,-28} {Aligned.Count,6} |      {Stats(Baseline)} |     {Stats(Aligned)} |           {Stats(Trusted)} | {(Lines == 0 ? 0 : 100.0 * (Lines - GatedOut) / Lines),8:0}%  | {Percentile(Signed, 0.5) * 1000,4:0}";

    private static string Stats(List<double> errors) => errors.Count == 0
        ? "   -    -     - "
        : $"{Percentile(errors, 0.5) * 1000,4:0} {Percentile(errors, 0.9) * 1000,4:0}  {100.0 * errors.Count(e => e <= 0.1) / errors.Count,4:0}%";

    private static double Percentile(List<double> values, double fraction)
    {
        if (values.Count == 0) return 0;
        var sorted = values.Order().ToList();
        return sorted[Math.Clamp((int)(fraction * (sorted.Count - 1)), 0, sorted.Count - 1)];
    }
}
