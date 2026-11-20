using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.Composition;
using Avalonia.Skia;
using LocalFM.App;
using LocalFM.App.Kinetic;
using LocalFM.App.Visuals;
using LocalFM.Core;
using SkiaSharp;

namespace LocalFM.UI.Controls;

/// <summary>Everything the stage needs for one song, built off the UI thread and never changed afterwards.</summary>
public sealed record KineticSnapshot(Ulid FileId, Timeline Timeline, TrackFeatures? Features, double DelaySeconds, StagePalette Palette, bool Calm = false);

/// <summary>
/// Draws the kinetic lyrics. Lives on the compositor's render thread: the UI thread only posts messages, and
/// each frame reads nothing but the playback position and the latest audio (both lock-free), so drawing can
/// neither stall the UI nor the music. What is drawn depends on the position alone (except, until a song has
/// been analysed, the beat, which is then taken from the audio being heard).
/// </summary>
internal sealed class KineticRenderer(PlayerService player, byte[][] fontData) : CompositionCustomVisualHandler
{
    /// <param name="OffsetSeconds">The listener's own timing correction: positive shows everything later.</param>
    public sealed record Look(bool Active, bool Debug, double OffsetSeconds);
    public sealed record Song(KineticSnapshot? Snapshot);
    public sealed record Release;

    private KineticFonts? _fonts;
    private KineticSnapshot? _snapshot, _pending;
    private Look _look = new(false, false, 0);
    private bool _looping;
    private Scene? _laidOut;
    private float _laidOutWidth, _laidOutHeight;
    private Placement[] _places = [];
    private KineticFonts.Shaped[] _shaped = [];
    private readonly SKPaint _fill = new() { IsAntialias = true, Style = SKPaintStyle.Fill };
    private readonly SKPaint _glow = new() { IsAntialias = true, Style = SKPaintStyle.Fill, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 9) };
    private readonly SKPaint _wash = new() { IsAntialias = true };
    private (float Width, float Height, Rgb Colour) _washFor;
    private SKFont? _debugFont;
    private TimeSpan _lastFrame;
    private double _frameMs;
    // Glow is the costly part. On a machine that cannot keep up it is dropped for the rest of the song.
    private bool _glowOn = true;
    private int _slowFrames;
    // The beat from the audio being heard, for songs not analysed yet.
    private readonly float[] _tap = new float[2048];
    private float _liveAverage, _livePulse, _liveLevel;

    public override void OnMessage(object message)
    {
        switch (message)
        {
            case Look look:
                _look = look;
                if (look.Active && !_looping) { _looping = true; RegisterForNextAnimationFrameUpdate(); }
                Invalidate();
                break;
            case Song song:
                // New timing for the song already on stage (its analysis finished): let the scene play out
                // first, so words never jump mid-line.
                if (song.Snapshot is { } next && _snapshot is { } current && next.FileId == current.FileId
                    && current.Timeline.SceneAt(Now(current)) >= 0)
                    _pending = next;
                else Show(song.Snapshot);
                Invalidate();
                break;
            case Release:
                _looping = false;
                _snapshot = _pending = null;
                _laidOut = null;
                _fonts?.Dispose();
                _fonts = null;
                _debugFont?.Dispose();
                _debugFont = null;
                _wash.Shader?.Dispose();
                _wash.Shader = null;
                _washFor = default;
                break;
        }
    }

    private void Show(KineticSnapshot? snapshot)
    {
        if (snapshot?.FileId != _snapshot?.FileId) { _glowOn = true; _slowFrames = 0; }
        _snapshot = snapshot;
        _pending = null;
        _laidOut = null;
        _fonts?.Clear();
    }

    public override void OnAnimationFrameUpdate()
    {
        if (!_look.Active) { _looping = false; return; }
        Invalidate();
        RegisterForNextAnimationFrameUpdate();
    }

    /// <summary>What is being heard right now: the position the device reads, less what is still on its way to
    /// the speakers, plus the listener's own correction.</summary>
    private double Now(KineticSnapshot snapshot) => player.Position.TotalSeconds - snapshot.DelaySeconds - _look.OffsetSeconds;

    public override void OnRender(ImmediateDrawingContext context)
    {
        if (!_look.Active || _snapshot is not { } snapshot) return;
        if (context.TryGetFeature(typeof(ISkiaSharpApiLeaseFeature)) is not ISkiaSharpApiLeaseFeature feature) return;
        using var lease = feature.Lease();
        var canvas = lease.SkCanvas;
        float width = (float)EffectiveSize.X, height = (float)EffectiveSize.Y;
        if (width < 50 || height < 50) return;

        var now = CompositionNow;
        if (_lastFrame != default)
        {
            double took = (now - _lastFrame).TotalMilliseconds;
            _frameMs += (took - _frameMs) * 0.1;
            // Well under 30 frames a second for a while: stop glowing.
            _slowFrames = took > 40 && took < 500 ? _slowFrames + 1 : Math.Max(0, _slowFrames - 1);
            if (_slowFrames > 20) _glowOn = false;
        }
        _lastFrame = now;

        double t = Now(snapshot);
        int index = snapshot.Timeline.SceneAt(t);
        if (_pending is { } pending && (index < 0 || snapshot.Timeline.Scenes[index] != _laidOut))
        {
            Show(pending);
            snapshot = pending;
            index = snapshot.Timeline.SceneAt(t);
        }

        float pulse, level;
        if (snapshot.Features is { } features)
        {
            pulse = Motion.Pulse(features, t);
            level = features.Slow(features.Rms, t);
        }
        else (pulse, level) = Live();

        float opacity = (float)lease.CurrentOpacity;
        // (Calm: the backdrop follows the loudness but does not flicker with the beat.)
        DrawWash(canvas, snapshot.Palette.Wash, width, height, (0.10f + 0.30f * level + (snapshot.Calm ? 0 : 0.07f * pulse)) * opacity);
        if (index >= 0)
        {
            var scene = snapshot.Timeline.Scenes[index];
            _fonts ??= new KineticFonts(fontData);
            if (scene != _laidOut || width != _laidOutWidth || height != _laidOutHeight) LayOut(scene, width, height);
            Draw(canvas, snapshot, scene, t, pulse, width, height, opacity);
        }
        if (_look.Debug) DrawDebug(canvas, snapshot, index, t, width, height);
    }

    /// <summary>A beat and a loudness from the last few hundredths of a second of sound.</summary>
    private (float Pulse, float Level) Live()
    {
        if (player.ReadVisualization(_tap) <= 0) return (0, 0);
        double sum = 0;
        foreach (float s in _tap) sum += s * s;
        float rms = (float)Math.Sqrt(sum / _tap.Length);
        _liveAverage += (rms - _liveAverage) * 0.04f;
        float jump = _liveAverage > 1e-4f ? Math.Clamp((rms / _liveAverage - 1.2f) * 2.5f, 0, 1) : 0;
        _livePulse = Math.Max(jump, _livePulse * 0.86f);
        _liveLevel += (Math.Clamp(rms * 4, 0, 1) - _liveLevel) * 0.1f;
        return (_livePulse, _liveLevel);
    }

    /// <summary>A soft glow of the cover's colour behind everything, brighter when the music is louder.</summary>
    private void DrawWash(SKCanvas canvas, Rgb colour, float width, float height, float strength)
    {
        if (_washFor != (width, height, colour))
        {
            _washFor = (width, height, colour);
            _wash.Shader?.Dispose();
            var inner = new SKColor(colour.R, colour.G, colour.B, 255);
            _wash.Shader = SKShader.CreateRadialGradient(new SKPoint(width / 2, height * 0.48f), Math.Max(width, height) * 0.62f,
                [inner, inner.WithAlpha(0)], [0, 1], SKShaderTileMode.Clamp);
        }
        _wash.Color = SKColors.White.WithAlpha((byte)Math.Clamp(255 * strength, 0, 255));
        canvas.DrawRect(0, 0, width, height, _wash);
    }

    private void LayOut(Scene scene, float width, float height)
    {
        _laidOut = scene;
        _laidOutWidth = width;
        _laidOutHeight = height;
        _places = SceneLayout.Layout(scene, width, height, _fonts!);
        _shaped = new KineticFonts.Shaped[scene.Words.Length];
        for (int i = 0; i < _shaped.Length; i++) _shaped[i] = _fonts!.Shape(scene.Words[i].Text, _places[i].Font);
    }

    private static SKColor Colour(Rgb c) => new(c.R, c.G, c.B);

    private void Draw(SKCanvas canvas, KineticSnapshot snapshot, Scene scene, double t, float pulse, float width, float height, float opacity)
    {
        var ink = Colour(snapshot.Palette.Ink);
        var accent = Colour(scene.Colour == 0 ? snapshot.Palette.Primary : snapshot.Palette.Secondary);
        float camera = Motion.Camera(scene, t, pulse);
        var (shakeX, shakeY) = Motion.Shake(scene, snapshot.Features, t, pulse, width);
        canvas.Save();
        canvas.Translate(width / 2 + shakeX, height / 2 + shakeY);
        canvas.Scale(camera);
        if (scene.Angle != 0) canvas.RotateDegrees(scene.Angle);
        canvas.Translate(-width / 2, -height / 2);

        const float reference = KineticFonts.Reference;
        for (int i = 0; i < scene.Words.Length; i++)
        {
            var place = _places[i];
            if (place.Size <= 0 || _shaped[i].Blob is not { } blob) continue;
            var pose = Motion.Pose(scene, i, place, t, pulse);
            float alpha = pose.Alpha * opacity;
            if (alpha <= 0.004f) continue;
            var cue = scene.Words[i];
            bool accented = cue.Flags.HasFlag(WordFlags.Accent);
            bool quiet = cue.Flags.HasFlag(WordFlags.Backing);

            float cap = _fonts!.CapHeight(place.Font), capHeight = reference * cap, wordWidth = _shaped[i].Width;
            canvas.Save();
            canvas.Translate(place.X + place.Width / 2 + pose.Dx, place.Baseline - place.Size * cap / 2 + pose.Dy);
            if (pose.Rotation != 0) canvas.RotateDegrees(pose.Rotation);
            canvas.Scale(pose.Scale * place.Size / reference);
            if (pose.Fold != 0)
            {
                // Tipped back about its top edge, with the far (lower) edge drawn smaller, as on a hinge.
                double angle = pose.Fold * Math.PI / 180;
                var hinge = new SKMatrix(1, 0, 0, 0, (float)Math.Cos(angle), 0, 0, (float)Math.Sin(angle) / (reference * 5), 1);
                canvas.Translate(0, -capHeight / 2);
                canvas.Concat(in hinge);
                canvas.Translate(0, capHeight / 2);
            }
            // From here the origin is the left end of the word's baseline.
            canvas.Translate(-wordWidth / 2, capHeight / 2);

            // Not sung yet: dim. Sung: the stage's near-white, or the song's colour for the words that matter.
            var sung = accented ? accent : ink;
            float lit = pose.Lit;
            float level = (quiet ? 0.55f : 1f) * (0.4f + 0.6f * lit);
            _fill.Color = new SKColor(
                (byte)(ink.Red + (sung.Red - ink.Red) * lit), (byte)(ink.Green + (sung.Green - ink.Green) * lit), (byte)(ink.Blue + (sung.Blue - ink.Blue) * lit),
                (byte)Math.Clamp(255 * alpha * level, 0, 255));

            if (pose.Reveal < 1)
            {
                // Typed so far, and the cursor after it.
                float typed = wordWidth * pose.Reveal;
                canvas.DrawRect(typed + reference * 0.06f, -capHeight, reference * 0.09f, capHeight, _fill);
                canvas.ClipRect(new SKRect(-reference, -reference * 1.5f, typed, reference));
            }
            else if (accented && lit > 0.05f && scene.Glow && _glowOn && pose.Fold == 0)
            {
                _glow.Color = accent.WithAlpha((byte)Math.Clamp(110 * alpha * lit, 0, 255));
                canvas.DrawText(blob, 0, 0, _glow);
            }
            canvas.DrawText(blob, 0, 0, _fill);
            canvas.Restore();
        }
        canvas.Restore();
    }

    /// <summary>The timing aids: where the beats, the loudness and the scenes are around this moment.</summary>
    private void DrawDebug(SKCanvas canvas, KineticSnapshot snapshot, int sceneIndex, double t, float width, float height)
    {
        _debugFont ??= new SKFont(SKTypeface.Default, 13);
        const double span = 2.5;
        // Above the corner block with the cover and title.
        float bottom = height - 100, stripHeight = 60, top = bottom - stripHeight;
        float X(double time) => (float)((time - (t - span)) / (span * 2) * width);
        using var paint = new SKPaint { IsAntialias = true };
        paint.Color = new SKColor(0, 0, 0, 150);
        canvas.DrawRect(0, top - 22, width, stripHeight + 30, paint);

        if (snapshot.Features is { } f)
        {
            paint.Color = new SKColor(255, 255, 255, 90);
            for (int b = Math.Max(0, f.BeatIndexAt(t - span)); b < f.Beats.Length && f.Beats[b] < t + span; b++)
                canvas.DrawRect(X(f.Beats[b]), top, 1, stripHeight, paint);
            using var loud = new SKPath();
            using var onset = new SKPath();
            for (int i = 0; i <= 250; i++)
            {
                double time = t - span + span * 2 * i / 250;
                float x = X(time), l = bottom - f.Slow(f.Rms, time) * stripHeight, o = bottom - f.Fast(f.OnsetVocal, time) * stripHeight;
                if (i == 0) { loud.MoveTo(x, l); onset.MoveTo(x, o); } else { loud.LineTo(x, l); onset.LineTo(x, o); }
            }
            paint.Style = SKPaintStyle.Stroke;
            paint.StrokeWidth = 1.5f;
            paint.Color = new SKColor(120, 200, 255, 220);
            canvas.DrawPath(loud, paint);
            paint.Color = new SKColor(255, 170, 90, 200);
            canvas.DrawPath(onset, paint);
            paint.Style = SKPaintStyle.Fill;
        }
        // Word starts of the scenes in view (a chorus in yellow), and "now".
        foreach (var scene in snapshot.Timeline.Scenes)
        {
            if (scene.End < t - span || scene.Start > t + span) continue;
            paint.Color = scene.Chorus ? new SKColor(255, 220, 120, 110) : new SKColor(120, 255, 150, 60);
            canvas.DrawRect(X(scene.Start), top - 6, X(scene.End) - X(scene.Start) - 2, 4, paint);
            paint.Color = new SKColor(120, 255, 150, 230);
            foreach (var w in scene.Words) canvas.DrawRect(X(w.Start), top, 2, 12, paint);
        }
        paint.Color = SKColors.White;
        canvas.DrawRect(width / 2, top - 8, 1.5f, stripHeight + 8, paint);

        string what = sceneIndex >= 0 ? $"{snapshot.Timeline.Scenes[sceneIndex].Template}{(snapshot.Timeline.Scenes[sceneIndex].Chorus ? " (chorus)" : "")}, intensity {snapshot.Timeline.Scenes[sceneIndex].Intensity:0.00}" : "no scene";
        string analysed = snapshot.Features is { } g ? $"{g.Bpm:0.0} bpm (confidence {g.BeatConfidence:0.00})" : "not analysed yet";
        canvas.DrawText($"{t,7:0.00} s   {snapshot.Timeline.Style.Name}: {what}   {analysed}   frame {_frameMs:0.0} ms{(_glowOn ? "" : ", no glow")}   delay {snapshot.DelaySeconds * 1000:0} ms{(_look.OffsetSeconds != 0 ? $" {_look.OffsetSeconds * 1000:+0;-0} ms" : "")}{(snapshot.Calm ? "   calm" : "")}",
            10, top - 28, SKTextAlign.Left, _debugFont, paint);
        // The song's colours.
        float sx = width - 100;
        foreach (var c in (ReadOnlySpan<Rgb>)[snapshot.Palette.Ink, snapshot.Palette.Primary, snapshot.Palette.Secondary, snapshot.Palette.Wash])
        {
            paint.Color = Colour(c);
            canvas.DrawRect(sx, top - 40, 18, 14, paint);
            sx += 22;
        }
    }
}
