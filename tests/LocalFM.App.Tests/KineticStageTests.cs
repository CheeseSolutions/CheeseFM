using LocalFM.App.Kinetic;
using LocalFM.App.Visuals;
using LocalFM.Metadata;
using LocalFM.Library.Enrich;

namespace LocalFM.App.Tests;

/// <summary>The choreography of the kinetic lyrics: what the director decides and where the layout puts it.</summary>
public class KineticStageTests
{
    private const string Sheet = """
        [00:06.00]Under the neon lights tonight
        [00:09.00]We ride
        [00:11.00]The endless highway home
        [00:14.00]Burning like fire in the rain
        [00:17.00]Hold on
        [00:19.00]Under the neon lights tonight
        [00:22.00]And I remember everything you said to me that summer by the sea
        [00:27.00]RUN!
        """;

    private static Timeline Direct(ulong seed = 7, StylePack? style = null, string sheet = Sheet, TrackFeatures? features = null)
    {
        var lines = Lrc.Parse(sheet, LyricsFormat.Lrc);
        var aligned = WordAligner.Align(lines, null, EnglishLyricLanguage.Instance, "Endless Highway");
        return Director.Direct(aligned, features, "Endless Highway", "Test Band", seed, style);
    }

    /// <summary>Every letter the same width: enough to check that things fit.</summary>
    private sealed class FixedWidth : ITextMeasurer
    {
        public float Width(string text, int font, float size) => text.Length * size * 0.6f;
        public float CapHeight(int font) => 0.7f;
    }

    [Fact]
    public void The_same_song_always_gets_the_same_video()
    {
        var a = Direct();
        var b = Direct();
        Assert.Equal(a.Scenes.Length, b.Scenes.Length);
        for (int i = 0; i < a.Scenes.Length; i++)
        {
            Assert.Equal(a.Scenes[i].Template, b.Scenes[i].Template);
            Assert.Equal(a.Scenes[i].Seed, b.Scenes[i].Seed);
            Assert.Equal(a.Scenes[i].Start, b.Scenes[i].Start);
        }
    }

    [Fact]
    public void Scenes_cover_every_line_in_order_without_overlap()
    {
        var timeline = Direct();
        // A title card first (the singing starts six seconds in), then one scene per line.
        Assert.Equal(Template.Title, timeline.Scenes[0].Template);
        Assert.Equal(9, timeline.Scenes.Length);
        for (int i = 0; i < timeline.Scenes.Length; i++)
        {
            var scene = timeline.Scenes[i];
            Assert.True(scene.End > scene.Start, $"scene {i} has no length");
            if (i > 0) Assert.True(scene.Start >= timeline.Scenes[i - 1].End, $"scene {i} starts before the last one ended");
            if (i > 0) Assert.True(scene.Words[0].Start >= scene.Start, $"scene {i} begins after its first word");
        }
        Assert.Equal(1, timeline.SceneAt(6.5));
        Assert.Equal(-1, timeline.SceneAt(-1));
    }

    [Fact]
    public void A_line_that_comes_back_looks_the_same()
    {
        var timeline = Direct();
        var first = timeline.Scenes.First(s => s.Line == 0);
        var again = timeline.Scenes.First(s => s.Line == 5);
        Assert.Equal(first.Template, again.Template);
        Assert.Equal(first.Seed, again.Seed);
    }

    [Fact]
    public void Neighbouring_lines_do_not_share_an_arrangement_unless_they_repeat()
    {
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var scenes = Direct(seed).Scenes;
            for (int i = 2; i < scenes.Length; i++)
            {
                if (scenes[i].Line == 5) continue; // the repeated line keeps what it had
                Assert.True(scenes[i].Template != scenes[i - 1].Template, $"seed {seed}, scene {i}: {scenes[i].Template} twice in a row");
            }
        }
    }

    [Theory]
    [InlineData(550, 400)]   // the stage at the smallest window
    [InlineData(1330, 840)]
    [InlineData(2560, 1440)]
    public void Every_word_stays_on_stage(float width, float height)
    {
        var measurer = new FixedWidth();
        var used = new HashSet<Template>();
        foreach (var style in StylePack.All)
        for (ulong seed = 1; seed <= 12; seed++)
        {
            foreach (var scene in Direct(seed, style).Scenes)
            {
                used.Add(scene.Template);
                var places = SceneLayout.Layout(scene, width, height, measurer);
                Assert.Equal(scene.Words.Length, places.Length);
                for (int i = 0; i < places.Length; i++)
                {
                    var p = places[i];
                    string what = $"{scene.Template} \"{scene.Words[i].Text}\" at {width}x{height}: {p}";
                    Assert.True(p.Size > 4, what);
                    Assert.True(p.X >= 0 && p.X + p.Width <= width + 0.5f, what);
                    Assert.True(p.Baseline - p.Size * 0.7f >= 0 && p.Baseline <= height, what);
                }
            }
        }
        // Between them the looks use every arrangement a line can get.
        for (int i = 0; i < TemplateInfo.LineTemplates; i++) Assert.Contains((Template)i, used);
    }

    [Fact]
    public void A_look_keeps_to_its_typefaces_and_never_uses_an_arrangement_it_rules_out()
    {
        for (ulong seed = 1; seed <= 30; seed++)
            foreach (var scene in Direct(seed, StylePack.Heavy).Scenes)
            {
                Assert.NotEqual(Template.Typewriter, scene.Template);
                Assert.Equal(KineticFont.Anton, scene.DisplayFont);
                Assert.Equal(MotionStyle.Snap, scene.Motion);
            }
        Assert.Equal("Heavy", Direct(1, StylePack.Heavy).Style.Name);
    }

    [Fact]
    public void A_returning_line_is_a_chorus_and_its_words_are_in_colour()
    {
        var timeline = Direct();
        var chorus = timeline.Scenes.Where(s => s.Chorus).ToList();
        Assert.Equal([0, 5], chorus.Select(s => s.Line));
        foreach (var scene in chorus)
        {
            Assert.Equal(0, scene.Colour);
            foreach (var word in scene.Words)
                Assert.Equal(!word.Flags.HasFlag(WordFlags.Stop), word.Flags.HasFlag(WordFlags.Accent));
        }
        // Title words are in colour wherever they come up; small words never.
        var highway = timeline.Scenes.First(s => s.Line == 2);
        Assert.True(highway.Words.Single(w => w.Text.Equals("highway", StringComparison.OrdinalIgnoreCase)).Flags.HasFlag(WordFlags.Accent));
        Assert.False(highway.Words[0].Flags.HasFlag(WordFlags.Accent));
    }

    [Fact]
    public void A_long_stretch_without_singing_gets_the_title_drifting_by()
    {
        const string sheet = """
            [00:01.00]Under the neon lights tonight
            [00:04.00]We ride
            [00:20.00]The endless highway home
            """;
        var timeline = Direct(sheet: sheet);
        Assert.Equal([Template.Ambient], timeline.Scenes.Where(s => s.Line < 0).Select(s => s.Template));
        var ambient = timeline.Scenes.Single(s => s.Template == Template.Ambient);
        Assert.True(ambient.Start > 5 && ambient.End < 20);
        for (int i = 1; i < timeline.Scenes.Length; i++) Assert.True(timeline.Scenes[i].Start >= timeline.Scenes[i - 1].End);
        // Faint, never in the way.
        var places = SceneLayout.Layout(ambient, 1330, 840, new FixedWidth());
        double middle = (ambient.Start + ambient.End) / 2;
        Assert.InRange(Motion.Pose(ambient, 0, places[0], middle, 1).Alpha, 0.05f, 0.2f);
    }

    [Fact]
    public void Typing_reveals_whole_letters_and_folding_ends_flat()
    {
        var measurer = new FixedWidth();
        var typed = Enumerable.Range(1, 40).SelectMany(s => Direct((ulong)s, StylePack.Terminal).Scenes).First(s => s.Template == Template.Typewriter);
        var places = SceneLayout.Layout(typed, 1330, 840, measurer);
        var word = typed.Words[1];
        float last = 0;
        for (double t = word.Start - 0.5; t < word.Start + 1; t += 0.01)
        {
            float reveal = Motion.Pose(typed, 1, places[1], t, 0).Alpha > 0 ? Motion.Pose(typed, 1, places[1], t, 0).Reveal : 0;
            Assert.True(reveal >= last, "letters are never untyped");
            Assert.Equal(Math.Round(reveal * word.Text.Length), reveal * word.Text.Length, 3);
            last = reveal;
        }
        Assert.Equal(1, last);

        var folded = Enumerable.Range(1, 40).SelectMany(s => Direct((ulong)s, StylePack.Editorial).Scenes).First(s => s.Template == Template.Fold);
        places = SceneLayout.Layout(folded, 1330, 840, measurer);
        Assert.True(Motion.Pose(folded, 0, places[0], folded.Words[0].Start - 0.1, 0).Fold > 20);
        Assert.Equal(0, Motion.Pose(folded, 0, places[0], folded.Words[0].Start + 1, 0).Fold, 2);
    }

    [Fact]
    public void The_stage_never_shakes_far_and_only_for_looks_that_ask()
    {
        var beats = Enumerable.Range(0, 200).Select(i => i * 0.5f).ToArray();
        var features = new TrackFeatures { Duration = 100, Bpm = 120, BeatConfidence = 1, Beats = beats };
        foreach (var scene in Direct(3, StylePack.Heavy, features: features).Scenes)
            for (double t = scene.Start; t < scene.End; t += 0.013)
            {
                var (x, y) = Motion.Shake(scene, features, t, Motion.Pulse(features, t), 1000);
                Assert.True(Math.Sqrt(x * x + y * y) <= Motion.MaxShake + 0.001);
            }
        foreach (var scene in Direct(3, StylePack.Editorial, features: features).Scenes)
            Assert.Equal((0f, 0f), Motion.Shake(scene, features, scene.Start + 0.5, 1, 1000));
    }

    [Fact]
    public void Calmer_motion_ignores_the_beat_and_never_shakes_or_slams()
    {
        var beats = Enumerable.Range(0, 200).Select(i => i * 0.5f).ToArray();
        var features = new TrackFeatures { Duration = 100, Bpm = 120, BeatConfidence = 1, Beats = beats };
        var measurer = new FixedWidth();
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var lines = Lrc.Parse(Sheet, LyricsFormat.Lrc);
            var aligned = WordAligner.Align(lines, null, EnglishLyricLanguage.Instance, "Endless Highway");
            var loud = Director.Direct(aligned, features, "Endless Highway", "Test Band", seed, StylePack.Heavy);
            var calm = Director.Direct(aligned, features, "Endless Highway", "Test Band", seed, StylePack.Heavy, calm: true);
            // The same video, only gentler.
            Assert.Equal(loud.Scenes.Select(s => s.Template), calm.Scenes.Select(s => s.Template));
            foreach (var scene in calm.Scenes)
            {
                Assert.Equal(MotionStyle.Smooth, scene.Motion);
                Assert.Equal(0, scene.Shake);
                Assert.True(Math.Abs(scene.Angle) <= 3.01f);
                var places = SceneLayout.Layout(scene, 1330, 840, measurer);
                for (int i = 0; i < scene.Words.Length; i++)
                    for (double t = scene.Start; t < scene.End; t += 0.021)
                    {
                        var onBeat = Motion.Pose(scene, i, places[i], t, 1);
                        Assert.Equal(Motion.Pose(scene, i, places[i], t, 0), onBeat);
                        Assert.True(onBeat.Alpha == 0 || onBeat.Scale <= 1.25f, $"{scene.Template} word {i} arrives at {onBeat.Scale}x");
                    }
                Assert.Equal(Motion.Camera(scene, scene.Start + 0.3, 0), Motion.Camera(scene, scene.Start + 0.3, 1));
                Assert.Equal((0f, 0f), Motion.Shake(scene, features, scene.Start + 0.5, 1, 1000));
            }
        }
    }

    [Fact]
    public void A_song_without_timed_lyrics_shows_its_title_then_lets_it_drift()
    {
        var none = new AlignedLyrics(0, []);
        var features = new TrackFeatures { Duration = 200 };
        var timeline = Director.Direct(none, features, "Quiet Hours", "Test Band", 5);
        Assert.Equal([Template.Title, Template.Ambient], timeline.Scenes.Select(s => s.Template));
        Assert.True(timeline.Scenes[0].End <= timeline.Scenes[1].Start);
        Assert.Equal(199.5, timeline.Scenes[1].End, 3);
        Assert.Contains(timeline.Scenes[0].Words, w => w.Text == "Test Band");
        // A very short track has room for the title card only; no title, no scenes at all.
        Assert.Single(Director.Direct(none, new TrackFeatures { Duration = 12 }, "Quiet Hours", null, 5).Scenes);
        Assert.Empty(Director.Direct(none, features, null, null, 5).Scenes);
    }

    [Theory]
    [InlineData("Thrash Metal", "Heavy")]
    [InlineData("Vocal Jazz", "Editorial")]
    [InlineData("Detroit Techno", "Terminal")]
    [InlineData("Hip Hop", "Marquee")]
    [InlineData("Indie Folk", "Marker")]
    [InlineData("Acoustic", "Soft")]
    [InlineData("Classic Rock", "Poster")]
    public void The_genre_decides_the_look(string genre, string expected)
    {
        for (ulong seed = 1; seed <= 25; seed++)
            Assert.Equal(expected, StyleResolver.Resolve(new StyleInputs([genre], null, null, LyricMood.None, seed)).Name);
    }

    [Fact]
    public void Songs_nothing_is_known_about_still_get_a_look_of_their_own()
    {
        var names = new HashSet<string>();
        for (ulong seed = 1; seed <= 60; seed++)
        {
            var inputs = new StyleInputs([], null, null, LyricMood.None, Director.Seed($"song {seed}"));
            names.Add(StyleResolver.Resolve(inputs).Name);
            Assert.Same(StyleResolver.Resolve(inputs), StyleResolver.Resolve(inputs));
        }
        Assert.True(names.Count >= 5, $"only {string.Join(", ", names)}");
    }

    [Fact]
    public void The_themes_of_the_words_are_found()
    {
        var lines = Lrc.Parse("[00:01.00]Fire in the night\n[00:03.00]Burning through the night", LyricsFormat.Lrc);
        var aligned = WordAligner.Align(lines, null, EnglishLyricLanguage.Instance);
        var moods = StyleResolver.Moods(aligned, EnglishLyricLanguage.Instance);
        Assert.True(moods.HasFlag(LyricMood.Night));
    }

    [Fact]
    public void A_cover_gives_two_different_colours_that_read_on_the_dark_stage()
    {
        // Left half orange, right half blue, with more orange.
        var rgba = new byte[48 * 48 * 4];
        for (int y = 0; y < 48; y++)
            for (int x = 0; x < 48; x++)
            {
                int i = (y * 48 + x) * 4;
                (rgba[i], rgba[i + 1], rgba[i + 2]) = x < 30 ? ((byte)230, (byte)120, (byte)20) : ((byte)30, (byte)90, (byte)220);
                rgba[i + 3] = 255;
            }
        var palette = CoverPalette.Palette(rgba);
        Assert.True(palette.Primary.R > palette.Primary.B, "the cover's main colour leads");
        Assert.True(palette.Secondary.B > palette.Secondary.R, "its other colour follows");
        foreach (var c in new[] { palette.Ink, palette.Primary, palette.Secondary })
            Assert.True(0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B > 110, $"{c} is too dark to read");
        Assert.True(palette.Wash.R + palette.Wash.G + palette.Wash.B < palette.Primary.R + palette.Primary.G + palette.Primary.B);

        // A grey cover has no colour to give: the app's own.
        Array.Fill(rgba, (byte)128);
        Assert.Equal(StagePalette.Default, CoverPalette.Palette(rgba));
        // One colour only: the second is a neighbour, not the same again.
        for (int i = 0; i < rgba.Length; i += 4) (rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]) = (200, 40, 40, 255);
        var single = CoverPalette.Palette(rgba);
        Assert.NotEqual(single.Primary, single.Secondary);
    }

    [Fact]
    public void Motion_depends_on_time_alone_and_words_rest_where_they_were_placed()
    {
        var measurer = new FixedWidth();
        foreach (var scene in Direct().Scenes)
        {
            var places = SceneLayout.Layout(scene, 1330, 840, measurer);
            for (int i = 0; i < scene.Words.Length; i++)
            {
                Assert.Equal(0, Motion.Pose(scene, i, places[i], scene.Start - 1, 0).Alpha);
                Assert.Equal(0, Motion.Pose(scene, i, places[i], scene.End + 0.01, 0).Alpha, 3);
                double t = scene.Words[i].Start + 0.05;
                Assert.Equal(Motion.Pose(scene, i, places[i], t, 0.5f), Motion.Pose(scene, i, places[i], t, 0.5f));
                // Never jumps: a frame later the word has barely moved.
                var a = Motion.Pose(scene, i, places[i], t, 0);
                var b = Motion.Pose(scene, i, places[i], t + 1 / 120.0, 0);
                Assert.True(Math.Abs(a.Dy - b.Dy) < places[i].Size * 0.2f && Math.Abs(a.Scale - b.Scale) < 0.2f, $"{scene.Template} word {i} jumps");
            }
        }
    }
}
