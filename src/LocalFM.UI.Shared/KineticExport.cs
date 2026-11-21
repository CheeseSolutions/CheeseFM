using System.Text.Json;
using LocalFM.App.Kinetic;
using LocalFM.App.Visuals;
using LocalFM.Core;
using LocalFM.Library;
using LocalFM.Metadata;
using LocalFM.UI.Controls;
using LocalFM.Vibe.Web;

namespace LocalFM.UI;

/// <summary>
/// The kinetic lyrics for TVs and browsers (experimental): the same song as the stage here
/// (<see cref="KineticPrep"/>), laid out with the real fonts for the device's stage size and written as JSON
/// the web client draws (Web/client/kinetic.js). The device does no layout or analysis, only motion and drawing.
/// </summary>
internal sealed class KineticExport(AppHost host) : IKineticStage
{
    /// <summary>Bumped when the JSON changes shape; the client checks it.</summary>
    private const int Version = 1;

    // The measurer shapes with HarfBuzz and belongs to one thread at a time.
    private readonly Lock _measure = new();
    private KineticFonts? _fonts;

    public byte[]? Font(int index)
    {
        var data = KineticFonts.LoadData();
        return index >= 0 && index < data.Length ? data[index] : null;
    }

    public async Task<byte[]?> StageAsync(string trackId, int width, int height, bool calm, CancellationToken ct)
    {
        if (!Ulid.TryParse(trackId, out var id)) return null;
        var track = await Task.Run(() => host.Queries.ByTrack(id), ct).ConfigureAwait(false);
        if (track is null) return null;

        LyricsView? view;
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            try { view = await host.Metadata.GetLyricsAsync(track, allowFetch: true, timeout.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { view = null; }
        }

        // Not analysed yet: send what there is (line timing, no beat) and have it analysed; the device asks
        // again and swaps the better version in between two lines.
        var features = host.Kinetic.TryGet(track.FileId);
        bool pending = features is null && host.Kinetic.Want(track);

        return await Task.Run(() =>
        {
            var (timeline, palette) = KineticPrep.Build(host, track, view, features, calm);
            string? status = KineticPrep.Status(track, view, looked: true);
            lock (_measure)
            {
                _fonts ??= new KineticFonts(KineticFonts.LoadData());
                try { return Write(track, timeline, palette, features, status, pending, calm, width, height, _fonts); }
                finally { _fonts.Clear(); }
            }
        }, ct).ConfigureAwait(false);
    }

    private static byte[] Write(TrackInfo track, Timeline timeline, StagePalette palette, TrackFeatures? features, string? status,
        bool pending, bool calm, int width, int height, KineticFonts fonts)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteNumber("v", Version);
            w.WriteBoolean("pending", pending);
            w.WriteBoolean("calm", calm);
            if (status is not null) w.WriteString("status", status);
            w.WriteString("title", track.Title);
            if (track.Artist is not null) w.WriteString("artist", track.Artist);
            w.WriteNumber("w", width);
            w.WriteNumber("h", height);

            var style = timeline.Style;
            w.WriteStartObject("style");
            w.WriteString("name", style.Name);
            w.WriteNumber("symbols", (int)style.Symbols);
            w.WriteNumber("texture", (int)style.Texture);
            w.WriteBoolean("rings", style.Rings);
            w.WriteEndObject();

            w.WriteStartObject("palette");
            w.WriteString("ink", Hex(palette.Ink));
            w.WriteString("primary", Hex(palette.Primary));
            w.WriteString("secondary", Hex(palette.Secondary));
            w.WriteString("wash", Hex(palette.Wash));
            w.WriteEndObject();

            // Capital heights, in the order of the font files: the device positions words by them.
            w.WriteStartArray("caps");
            for (int f = 0; f < KineticFonts.LoadData().Length; f++) w.WriteNumberValue(Round(fonts.CapHeight(f), 4));
            w.WriteEndArray();

            w.WriteNumber("backdrop", (int)timeline.Backdrop);
            w.WriteStartArray("floods");
            foreach (var (start, end) in timeline.Floods) { w.WriteStartArray(); w.WriteNumberValue(Round(start)); w.WriteNumberValue(Round(end)); w.WriteEndArray(); }
            w.WriteEndArray();

            if (features is not null)
            {
                w.WriteStartObject("features");
                w.WriteNumber("bpm", Round(features.Bpm, 1));
                w.WriteNumber("confidence", Round(features.BeatConfidence, 3));
                w.WriteNumber("downbeat", features.DownbeatPhase);
                w.WriteNumber("step", features.SlowStep);
                w.WriteStartArray("beats");
                foreach (float b in features.Beats) w.WriteNumberValue(Round(b));
                w.WriteEndArray();
                // The two curves the stage reads, one byte a step, as base64.
                w.WriteBase64String("rms", features.Rms);
                w.WriteBase64String("kick", features.Kick);
                w.WriteEndObject();
            }

            var used = new SortedSet<int> { (int)KineticFont.Barlow };
            w.WriteStartArray("scenes");
            foreach (var scene in timeline.Scenes)
            {
                var places = SceneLayout.Layout(scene, width, height, fonts);
                var spot = SceneLayout.PlaceSymbol(scene, places, width, height, fonts);
                w.WriteStartObject();
                w.WriteNumber("t", (int)scene.Template);
                w.WriteNumber("s", Round(scene.Start));
                w.WriteNumber("e", Round(scene.End));
                w.WriteNumber("i", Round(scene.Intensity, 3));
                // 32 bits of the scene's seed are plenty for the device's own small random choices.
                w.WriteNumber("seed", (uint)(scene.Seed >> 8));
                w.WriteNumber("mo", (int)scene.Motion);
                if (scene.Chorus) w.WriteBoolean("ch", true);
                if (scene.Colour != 0) w.WriteNumber("c", scene.Colour);
                if (scene.Angle != 0) w.WriteNumber("a", Round(scene.Angle, 2));
                if (scene.Move != CameraMove.None) w.WriteNumber("mv", (int)scene.Move);
                if (scene.Exit != SceneExit.Fade) w.WriteNumber("ex", (int)scene.Exit);
                if (scene.Enter != SceneExit.Fade) w.WriteNumber("en", (int)scene.Enter);
                if (scene.Backdrop != Symbol.None) w.WriteNumber("bd", (int)scene.Backdrop);
                if (!double.IsNaN(scene.Hit)) w.WriteNumber("hit", Round(scene.Hit));
                if (scene.Shake > 0) w.WriteNumber("sh", Round(scene.Shake, 3));
                if (!scene.Glow) w.WriteBoolean("g", false);
                if (scene.Calm) w.WriteBoolean("calm", true);
                if (spot.Word >= 0)
                {
                    w.WriteStartArray("sym");
                    w.WriteNumberValue(spot.Word);
                    w.WriteNumberValue(spot.Beside ? 1 : 0);
                    w.WriteNumberValue(Round(spot.Dx, 1));
                    w.WriteNumberValue(Round(spot.Dy, 1));
                    w.WriteNumberValue(Round(spot.Size, 1));
                    w.WriteEndArray();
                }
                w.WriteStartArray("w");
                for (int i = 0; i < scene.Words.Length; i++)
                {
                    var cue = scene.Words[i];
                    var p = places[i];
                    used.Add(p.Font);
                    w.WriteStartObject();
                    w.WriteString("x", cue.Text);
                    w.WriteNumber("s", Round(cue.Start));
                    w.WriteNumber("e", Round(cue.End));
                    w.WriteNumber("em", Round(cue.Emphasis, 3));
                    w.WriteNumber("f", (int)cue.Flags);
                    if (cue.Timed) w.WriteBoolean("tm", true);
                    if (cue.Effect != WordEffect.None) w.WriteNumber("fx", (int)cue.Effect);
                    if (cue.Type != KeywordType.None) w.WriteNumber("ty", (int)cue.Type);
                    if (cue.Symbol != Symbol.None) w.WriteNumber("sy", (int)cue.Symbol);
                    if (cue.Tint is { } tint) w.WriteString("tint", Hex(tint));
                    // Where it rests: left, baseline, size, width, font, row, big, rotation, behind, aside.
                    w.WriteStartArray("p");
                    w.WriteNumberValue(Round(p.X, 1));
                    w.WriteNumberValue(Round(p.Baseline, 1));
                    w.WriteNumberValue(Round(p.Size, 2));
                    w.WriteNumberValue(Round(p.Width, 2));
                    w.WriteNumberValue(p.Font);
                    w.WriteNumberValue(p.Row);
                    w.WriteNumberValue(p.Big ? 1 : 0);
                    w.WriteNumberValue(Round(p.Rotation, 2));
                    w.WriteNumberValue(p.Behind ? 1 : 0);
                    w.WriteNumberValue(p.Aside ? 1 : 0);
                    w.WriteEndArray();
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteStartArray("fonts");
            foreach (int f in used) w.WriteNumberValue(f);
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return ms.ToArray();
    }

    private static string Hex(Rgb c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";
    private static double Round(double v, int digits = 3) => double.IsFinite(v) ? Math.Round(v, digits) : 0;
}
