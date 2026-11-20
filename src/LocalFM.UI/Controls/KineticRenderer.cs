using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.Composition;
using Avalonia.Skia;
using LocalFM.App;
using LocalFM.App.Kinetic;
using LocalFM.Core;
using SkiaSharp;

namespace LocalFM.UI.Controls;

/// <summary>Everything the stage needs for one song, built off the UI thread and never changed afterwards.</summary>
public sealed record KineticSnapshot(Ulid FileId, Timeline Timeline, TrackFeatures? Features, double DelaySeconds);

/// <summary>
/// Draws the kinetic lyrics. Lives on the compositor's render thread: the UI thread only posts messages, and
/// each frame reads nothing but the playback position (lock-free), so drawing can neither stall the UI nor
/// the music. What is drawn depends on the position alone.
/// </summary>
internal sealed class KineticRenderer(PlayerService player, byte[][] fontData) : CompositionCustomVisualHandler
{
    public sealed record Look(bool Active, Color Accent, bool Debug);
    public sealed record Song(KineticSnapshot? Snapshot);
    public sealed record Release;

    private KineticFonts? _fonts;
    private KineticSnapshot? _snapshot, _pending;
    private Look _look = new(false, Colors.White, false);
    private bool _looping;
    private Scene? _laidOut;
    private float _laidOutWidth, _laidOutHeight;
    private Placement[] _places = [];
    private KineticFonts.Shaped[] _shaped = [];
    private readonly SKPaint _fill = new() { IsAntialias = true, Style = SKPaintStyle.Fill };
    private readonly SKPaint _glow = new() { IsAntialias = true, Style = SKPaintStyle.Fill, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 9) };
    private SKFont? _debugFont;
    private TimeSpan _lastFrame;
    private double _frameMs;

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
                break;
        }
    }

    private void Show(KineticSnapshot? snapshot)
    {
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
    private double Now(KineticSnapshot snapshot) => player.Position.TotalSeconds - snapshot.DelaySeconds;

    public override void OnRender(ImmediateDrawingContext context)
    {
        if (!_look.Active || _snapshot is not { } snapshot) return;
        if (context.TryGetFeature(typeof(ISkiaSharpApiLeaseFeature)) is not ISkiaSharpApiLeaseFeature feature) return;
        using var lease = feature.Lease();
        var canvas = lease.SkCanvas;
        float width = (float)EffectiveSize.X, height = (float)EffectiveSize.Y;
        if (width < 50 || height < 50) return;

        var now = CompositionNow;
        if (_lastFrame != default) _frameMs += ((now - _lastFrame).TotalMilliseconds - _frameMs) * 0.1;
        _lastFrame = now;

        double t = Now(snapshot);
        int index = snapshot.Timeline.SceneAt(t);
        if (_pending is { } pending && (index < 0 || snapshot.Timeline.Scenes[index] != _laidOut))
        {
            Show(pending);
            snapshot = pending;
            index = snapshot.Timeline.SceneAt(t);
        }
        float pulse = Motion.Pulse(snapshot.Features, t);
        if (index >= 0)
        {
            var scene = snapshot.Timeline.Scenes[index];
            _fonts ??= new KineticFonts(fontData);
            if (scene != _laidOut || width != _laidOutWidth || height != _laidOutHeight) LayOut(scene, width, height);
            Draw(canvas, scene, t, pulse, width, height, (float)lease.CurrentOpacity);
        }
        if (_look.Debug) DrawDebug(canvas, snapshot, index, t, width, height);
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

    private void Draw(SKCanvas canvas, Scene scene, double t, float pulse, float width, float height, float opacity)
    {
        var accent = _look.Accent;
        // Lightened so it reads as text on the dark stage.
        var hot = new SKColor(Lift(accent.R), Lift(accent.G), Lift(accent.B));
        float camera = Motion.Camera(scene, t, pulse);
        canvas.Save();
        canvas.Translate(width / 2, height / 2);
        canvas.Scale(camera);
        canvas.Translate(-width / 2, -height / 2);

        for (int i = 0; i < scene.Words.Length; i++)
        {
            var place = _places[i];
            if (place.Size <= 0 || _shaped[i].Blob is not { } blob) continue;
            var pose = Motion.Pose(scene, i, place, t, pulse);
            float alpha = pose.Alpha * opacity;
            if (alpha <= 0.004f) continue;
            var cue = scene.Words[i];
            bool matters = cue.Emphasis >= 0.6f || cue.Flags.HasFlag(WordFlags.Hook);
            bool quiet = cue.Flags.HasFlag(WordFlags.Backing);

            float cap = _fonts!.CapHeight(place.Font);
            canvas.Save();
            canvas.Translate(place.X + place.Width / 2 + pose.Dx, place.Baseline - place.Size * cap / 2 + pose.Dy);
            if (pose.Rotation != 0) canvas.RotateDegrees(pose.Rotation);
            canvas.Scale(pose.Scale * place.Size / KineticFonts.Reference);
            canvas.Translate(-_shaped[i].Width / 2, KineticFonts.Reference * cap / 2);

            // Not sung yet: dim. Sung: white, or the cover's colour for the words that matter.
            var sung = matters ? hot : SKColors.White;
            float lit = pose.Lit;
            float level = (quiet ? 0.55f : 1f) * (0.4f + 0.6f * lit);
            var colour = new SKColor(
                (byte)(255 + (sung.Red - 255) * lit), (byte)(255 + (sung.Green - 255) * lit), (byte)(255 + (sung.Blue - 255) * lit),
                (byte)Math.Clamp(255 * alpha * level, 0, 255));
            if (matters && lit > 0.05f)
            {
                _glow.Color = hot.WithAlpha((byte)Math.Clamp(110 * alpha * lit, 0, 255));
                canvas.DrawText(blob, 0, 0, _glow);
            }
            _fill.Color = colour;
            canvas.DrawText(blob, 0, 0, _fill);
            canvas.Restore();
        }
        canvas.Restore();
    }

    private static byte Lift(byte channel) => (byte)(channel + (255 - channel) * 0.35f);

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
        // Word starts of the scenes in view, and "now".
        foreach (var scene in snapshot.Timeline.Scenes)
        {
            if (scene.End < t - span || scene.Start > t + span) continue;
            paint.Color = new SKColor(120, 255, 150, 60);
            canvas.DrawRect(X(scene.Start), top - 6, X(scene.End) - X(scene.Start) - 2, 4, paint);
            paint.Color = new SKColor(120, 255, 150, 230);
            foreach (var w in scene.Words) canvas.DrawRect(X(w.Start), top, 2, 12, paint);
        }
        paint.Color = SKColors.White;
        canvas.DrawRect(width / 2, top - 8, 1.5f, stripHeight + 8, paint);

        string what = sceneIndex >= 0 ? $"{snapshot.Timeline.Scenes[sceneIndex].Template}, intensity {snapshot.Timeline.Scenes[sceneIndex].Intensity:0.00}" : "no scene";
        string analysed = snapshot.Features is { } g ? $"{g.Bpm:0.0} bpm (confidence {g.BeatConfidence:0.00})" : "not analysed yet";
        canvas.DrawText($"{t,7:0.00} s   {what}   {analysed}   frame {_frameMs:0.0} ms   delay {snapshot.DelaySeconds * 1000:0} ms",
            10, top - 28, SKTextAlign.Left, _debugFont, paint);
    }
}
