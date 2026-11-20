using LocalFM.App.Kinetic;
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

    private static Timeline Direct(ulong seed = 7)
    {
        var lines = Lrc.Parse(Sheet, LyricsFormat.Lrc);
        var aligned = WordAligner.Align(lines, null, EnglishLyricLanguage.Instance, "Endless Highway");
        return Director.Direct(aligned, null, "Endless Highway", "Test Band", seed);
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
        for (ulong seed = 1; seed <= 12; seed++)
        {
            foreach (var scene in Direct(seed).Scenes)
            {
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
