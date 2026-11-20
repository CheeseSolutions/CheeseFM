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
/// How much the stage draws. It starts at <see cref="Full"/> for every song and steps down, one tier at a
/// time, when the machine cannot keep up; it does not step back up within a song.
/// </summary>
public enum KineticQuality
{
    /// <summary>Everything, with a glow behind the words in colour.</summary>
    Full,
    /// <summary>No glow.</summary>
    Plain,
    /// <summary>No glow, and a new picture only every other frame.</summary>
    Light,
}

/// <summary>
/// Draws the kinetic lyrics. Lives on the compositor's render thread: the UI thread only posts messages, and
/// each frame reads nothing but the playback position and the latest audio (both lock-free), so drawing can
/// neither stall the UI nor the music. What is drawn depends on the position alone (except, until a song has
/// been analysed, the beat, which is then taken from the audio being heard).
/// </summary>
internal sealed class KineticRenderer(PlayerService player, byte[][] fontData, KineticQuality? forced = null) : CompositionCustomVisualHandler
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
    // The glow of a word is a blurred copy of it. Blurring is the costly part, so it is done once per scene
    // into a small picture per word (a blur has no detail: a third of the size is plenty) and each frame only
    // draws that picture, tinted.
    private const float GlowBlur = 9, GlowMargin = GlowBlur * 3;
    private readonly SKPaint _glowMaker = new() { IsAntialias = true, Style = SKPaintStyle.Fill, Color = SKColors.White, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, GlowBlur) };
    private readonly SKPaint _glow = new() { IsAntialias = true };
    private static readonly SKSamplingOptions GlowSampling = new(SKFilterMode.Linear);
    private (SKImage Image, SKRect Where)?[] _glows = [];
    private readonly SKPaint _wash = new() { IsAntialias = true };
    private readonly SKPaint _line = new() { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeJoin = SKStrokeJoin.Round, StrokeCap = SKStrokeCap.Round };
    private readonly SKPaint _layer = new() { IsAntialias = true };
    private KineticSymbols? _symbols;
    // What lies over the backdrop of the look: a small tile repeated, made once per look.
    private Texture _textureKind;
    private SKBitmap? _tile;
    private SKShader? _tileShader;
    // A round patch of light, one unit across: stretched to whatever needs one.
    private SKShader? _pool;
    // The word of the scene on stage that dims everything else, or -1.
    private int _night = -1;
    // How far that dimming has come this frame, 0..1; and the shorter side of the stage.
    private float _nightLevel, _stageSide;
    // The scene's pictured word, and where its picture goes when it stands beside the word (from the word's centre).
    private int _pictured = -1;
    private bool _beside;
    private (float Dx, float Dy, float Size) _spot;
    private (float Width, float Height, Rgb Colour) _washFor;
    private SKFont? _debugFont;
    private TimeSpan _lastFrame;
    private double _frameMs;
    private KineticQuality _quality = forced ?? KineticQuality.Full;
    private int _slowFrames;
    private bool _skip;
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
                ClearGlows();
                _symbols?.Dispose();
                _symbols = null;
                _tileShader?.Dispose();
                _tileShader = null;
                _tile?.Dispose();
                _tile = null;
                _textureKind = Texture.None;
                _pool?.Dispose();
                _pool = null;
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
        if (snapshot?.FileId != _snapshot?.FileId) { _quality = forced ?? KineticQuality.Full; _slowFrames = 0; }
        _snapshot = snapshot;
        _pending = null;
        _laidOut = null;
        // (The glow pictures are made from the shaped words: they go first.)
        ClearGlows();
        _fonts?.Clear();
    }

    public override void OnAnimationFrameUpdate()
    {
        if (!_look.Active) { _looping = false; return; }
        _skip = _quality == KineticQuality.Light && !_skip;
        if (!_skip) Invalidate();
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
            // Well under 30 frames a second for a while: one tier down, then see whether that was enough.
            _slowFrames = took > 40 && took < 500 ? _slowFrames + 1 : Math.Max(0, _slowFrames - 1);
            if (_slowFrames > 20 && forced is null && _quality < KineticQuality.Light)
            {
                _quality++;
                _slowFrames = 0;
                ClearGlows();
            }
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
        DrawBackdrop(canvas, snapshot, index >= 0 ? snapshot.Timeline.Scenes[index] : null, t, width, height, opacity);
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

    /// <summary>How long the refrain's picture stays, in seconds.</summary>
    private const double BackdropStay = 2.4;

    /// <summary>
    /// Where the picture of the scene's pictured word goes: beside the word (right, left, above or below)
    /// when there is room that no other word takes, otherwise behind it.
    /// </summary>
    private void PlaceSymbol(Scene scene, float width, float height)
    {
        _pictured = -1;
        _beside = false;
        for (int i = 0; i < scene.Words.Length; i++)
            if (scene.Words[i].Symbol != Symbol.None && _places[i] is { Size: > 0, Behind: false, Aside: false }) _pictured = i;
        // About a third stay behind their word even with room beside it.
        if (_pictured < 0 || Director.Unit(scene.Seed, 18) < 0.35f) return;

        var place = _places[_pictured];
        var box = place.Bounds(_fonts!.CapHeight(place.Font));
        float side = Math.Min(width, height);
        float size = Math.Clamp(place.Size * _fonts.CapHeight(place.Font) * 1.3f, side * 0.08f, side * 0.2f), gap = size * 0.3f;
        float left = width * 0.05f, right = width * 0.95f, top = Math.Max(height * 0.13f, 84), bottom = height - Math.Max(height * 0.17f, 112);
        float centreX = (box.Left + box.Right) / 2, centreY = (box.Top + box.Bottom) / 2;
        // Where only one word is on stage at a time, the others are not in the way.
        bool alone = scene.Template == Template.Punch;
        int first = (int)(Director.Unit(scene.Seed, 17) * 4);
        for (int k = 0; k < 4 && !_beside; k++)
        {
            var (x, y) = ((first + k) % 4) switch
            {
                0 => (box.Right + gap + size / 2, centreY),
                1 => (box.Left - gap - size / 2, centreY),
                2 => (centreX, box.Top - gap - size / 2),
                _ => (centreX, box.Bottom + gap + size / 2),
            };
            float reach = size / 2 + gap * 0.4f;
            if (x - size / 2 < left || x + size / 2 > right || y - size / 2 < top || y + size / 2 > bottom) continue;
            bool free = true;
            for (int j = 0; j < _places.Length && free && !alone; j++)
            {
                if (j == _pictured || _places[j].Size <= 0 || _places[j].Behind) continue;
                var other = _places[j].Bounds(_fonts.CapHeight(_places[j].Font));
                free = other.Right < x - reach || other.Left > x + reach || other.Bottom < y - reach || other.Top > y + reach;
            }
            if (!free) continue;
            _beside = true;
            _spot = (x - centreX, y - centreY, size);
        }
    }

    private void LayOut(Scene scene, float width, float height)
    {
        _laidOut = scene;
        _laidOutWidth = width;
        _laidOutHeight = height;
        _places = SceneLayout.Layout(scene, width, height, _fonts!);
        _shaped = new KineticFonts.Shaped[scene.Words.Length];
        _night = -1;
        for (int i = 0; i < _shaped.Length; i++)
        {
            _shaped[i] = _fonts!.Shape(scene.Words[i].Text, _places[i].Font);
            if (scene.Words[i].Effect == WordEffect.Night) _night = i;
        }

        PlaceSymbol(scene, width, height);

        ClearGlows();
        if (!scene.Glow || _quality != KineticQuality.Full) return;
        _glows = new (SKImage, SKRect)?[scene.Words.Length];
        for (int i = 0; i < _glows.Length; i++)
            if (scene.Words[i].Flags.HasFlag(WordFlags.Accent) && _places[i].Size > 0 && _shaped[i].Blob is { } blob)
                _glows[i] = MakeGlow(blob, _places[i].Size / KineticFonts.Reference);
    }

    /// <summary>The blurred copy of a word, as a picture of its coverage only (it takes its colour when drawn).
    /// <paramref name="scale"/> is how large the word is on stage against the size it is shaped at.</summary>
    private (SKImage, SKRect)? MakeGlow(SKTextBlob blob, float scale)
    {
        var bounds = blob.Bounds;
        bounds.Inflate(GlowMargin, GlowMargin);
        float detail = Math.Min(scale, 1f / 3);
        int width = (int)MathF.Ceiling(bounds.Width * detail), height = (int)MathF.Ceiling(bounds.Height * detail);
        if (width < 1 || height < 1 || width > 4096 || height > 4096) return null;
        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Alpha8, SKAlphaType.Premul));
        if (surface is null) return null;
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        canvas.Scale(detail);
        canvas.Translate(-bounds.Left, -bounds.Top);
        canvas.DrawText(blob, 0, 0, _glowMaker);
        return (surface.Snapshot(), new SKRect(bounds.Left, bounds.Top, bounds.Left + width / detail, bounds.Top + height / detail));
    }

    private void ClearGlows()
    {
        foreach (var glow in _glows) glow?.Image.Dispose();
        _glows = [];
    }

    private static SKColor Colour(Rgb c) => new(c.R, c.G, c.B);

    /// <summary>
    /// What lies between the wash and the words: the refrain's flood of colour and its picture, the look's
    /// texture, and rings in time with the bars. All of it follows the position alone.
    /// </summary>
    private void DrawBackdrop(SKCanvas canvas, KineticSnapshot snapshot, Scene? scene, double t, float width, float height, float opacity)
    {
        var timeline = snapshot.Timeline;
        var style = timeline.Style;
        var accent = Colour(snapshot.Palette.Primary);
        float flood = timeline.Flood(t);
        if (flood > 0)
        {
            _layer.Shader = null;
            _layer.Color = accent.WithAlpha((byte)(255 * (snapshot.Calm ? 0.05f : 0.09f) * flood * opacity));
            canvas.DrawRect(0, 0, width, height, _layer);
            // The refrain's picture: there as the refrain opens, growing a little, and gone again soon after.
            if (scene is { Backdrop: not Symbol.None })
            {
                double along = t - scene.Start, leaves = Math.Min(scene.End, scene.Start + BackdropStay);
                float shown = Motion.Smooth(along / 0.35) * Motion.Smooth((leaves - t) / 0.9);
                float grown = snapshot.Calm ? 0.76f : 0.7f + 0.08f * (float)Math.Min(1, along / BackdropStay);
                DrawSymbol(canvas, scene.Backdrop, style.Symbols, width / 2, height * 0.47f, Math.Min(width, height) * grown, accent, 0.12f * shown * opacity);
            }

            // One ring a bar, widening from the middle and thinning out.
            if (style.Rings && !snapshot.Calm && _quality != KineticQuality.Light && snapshot.Features is { BeatConfidence: >= 0.3f, Beats.Length: > 8 } f)
            {
                int beat = f.BeatIndexAt(t);
                if (beat >= 0)
                {
                    int bar = beat - ((beat - f.DownbeatPhase) % 4 + 4) % 4;
                    if (bar >= 0 && bar + 4 < f.Beats.Length)
                    {
                        float along = (float)((t - f.Beats[bar]) / (f.Beats[bar + 4] - f.Beats[bar]));
                        _line.Color = accent.WithAlpha((byte)(255 * 0.12f * (1 - along) * flood * opacity));
                        _line.StrokeWidth = 2 + 4 * (1 - along);
                        canvas.DrawCircle(width / 2, height * 0.47f, Motion.OutCubic(along) * Math.Max(width, height) * 0.55f, _line);
                    }
                }
            }
        }

        if (style.Texture == Texture.Leaks)
        {
            // Two soft patches of the song's second colour, wandering slowly.
            var second = Colour(snapshot.Palette.Secondary);
            _pool ??= SKShader.CreateRadialGradient(new SKPoint(0, 0), 0.5f, [SKColors.White, SKColors.White.WithAlpha(0)], [0, 1], SKShaderTileMode.Clamp);
            _layer.Shader = _pool;
            _layer.ColorFilter = null;
            for (int i = 0; i < 2; i++)
            {
                double drift = snapshot.Calm ? 0 : t * (0.05 + 0.02 * i);
                float x = width * (0.25f + 0.5f * i + 0.12f * (float)Math.Sin(drift + i * 2)), y = height * (0.3f + 0.4f * i + 0.1f * (float)Math.Cos(drift * 1.3 + i));
                float size = Math.Max(width, height) * 0.9f;
                _layer.Color = second.WithAlpha((byte)(255 * 0.13f * opacity));
                canvas.Save();
                canvas.Translate(x, y);
                canvas.Scale(size);
                canvas.DrawRect(-0.5f, -0.5f, 1, 1, _layer);
                canvas.Restore();
            }
            _layer.Shader = null;
        }
        else if (style.Texture != Texture.None)
        {
            if (_textureKind != style.Texture) MakeTile(style.Texture);
            if (_tileShader is not null)
            {
                _layer.Shader = _tileShader;
                _layer.Color = Colour(snapshot.Palette.Ink).WithAlpha((byte)(255 * opacity * style.Texture switch { Texture.Scanlines => 0.07f, Texture.Halftone => 0.06f, _ => 0.09f }));
                canvas.DrawRect(0, 0, width, height, _layer);
                _layer.Shader = null;
            }
        }
    }

    /// <summary>The small picture a texture repeats: only how much it covers, the colour comes when it is drawn.</summary>
    private void MakeTile(Texture kind)
    {
        _tileShader?.Dispose();
        _tile?.Dispose();
        _textureKind = kind;
        int size = kind switch { Texture.Scanlines => 4, Texture.Halftone => 9, _ => 128 };
        _tile = new SKBitmap(new SKImageInfo(kind == Texture.Scanlines ? 1 : size, size, SKColorType.Alpha8, SKAlphaType.Premul));
        var pixels = _tile.GetPixelSpan();
        pixels.Clear();
        int stride = _tile.RowBytes;
        switch (kind)
        {
            case Texture.Scanlines:
                pixels[0] = 255;
                break;
            case Texture.Halftone:
                // One soft dot in the middle of the tile.
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        double d = Math.Sqrt((x - 4) * (x - 4) + (y - 4) * (y - 4));
                        pixels[y * stride + x] = (byte)(255 * Math.Clamp(2.1 - d, 0, 1));
                    }
                break;
            default:
                // Grain: the same specks every time.
                ulong seed = 0x5EED;
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        seed = Director.Mix(seed);
                        pixels[y * stride + x] = (byte)((seed >> 20) & 0xFF);
                    }
                break;
        }
        _tileShader = SKShader.CreateBitmap(_tile, SKShaderTileMode.Repeat, SKShaderTileMode.Repeat);
    }

    /// <summary>A picture centred on a point, <paramref name="size"/> pixels across: filled or as a line drawing.</summary>
    private void DrawSymbol(SKCanvas canvas, Symbol symbol, SymbolStyle style, float x, float y, float size, SKColor colour, float alpha)
    {
        if (alpha <= 0.004f || (_symbols ??= new KineticSymbols()).Get(symbol) is not { } path) return;
        byte a = (byte)Math.Clamp(255 * alpha, 0, 255);
        canvas.Save();
        canvas.Translate(x - size / 2, y - size / 2);
        canvas.Scale(size / KineticSymbols.Box);
        if (style == SymbolStyle.Solid)
        {
            _fill.Color = colour.WithAlpha(a);
            canvas.DrawPath(path, _fill);
        }
        else
        {
            _line.Color = colour.WithAlpha(a);
            _line.StrokeWidth = 3.2f;
            canvas.DrawPath(path, _line);
        }
        canvas.Restore();
    }

    private void Draw(SKCanvas canvas, KineticSnapshot snapshot, Scene scene, double t, float pulse, float width, float height, float opacity)
    {
        var ink = Colour(snapshot.Palette.Ink);
        var accent = Colour(scene.Colour == 0 ? snapshot.Palette.Primary : snapshot.Palette.Secondary);
        var camera = Motion.Camera(scene, t, pulse);
        var move = Motion.Transition(scene, t);
        var (shakeX, shakeY) = Motion.Shake(scene, snapshot.Features, t, pulse, width);
        opacity *= move.Alpha;
        if (opacity <= 0.004f || move.Squash <= 0.01f) return;
        // The moving extras (embers, drops, streaks, copies) are left out when calm and on the lightest tier.
        bool rich = !scene.Calm && _quality != KineticQuality.Light;
        var symbols = snapshot.Timeline.Style.Symbols;

        canvas.Save();
        canvas.Translate(width / 2 + shakeX + (camera.Dx + move.Dx) * width, height / 2 + shakeY);
        if (move.Rotation != 0) canvas.RotateDegrees(move.Rotation);
        canvas.Scale(camera.Scale * move.Scale, camera.Scale * move.Scale * move.Squash);
        if (scene.Angle != 0) canvas.RotateDegrees(scene.Angle);
        canvas.Translate(-width / 2, -height / 2);

        _stageSide = Math.Min(width, height);
        _nightLevel = 0;
        if (_night >= 0 && _night < _places.Length) DrawNight(canvas, scene, t, width, height, opacity);
        // Backing vocals first: they lie behind the line.
        for (int i = 0; i < scene.Words.Length; i++)
            if (_places[i].Behind) DrawWord(canvas, scene, i, t, pulse, ink, accent, opacity, rich, symbols);
        for (int i = 0; i < scene.Words.Length; i++)
            if (!_places[i].Behind) DrawWord(canvas, scene, i, t, pulse, ink, accent, opacity, rich, symbols);
        canvas.Restore();
    }

    /// <summary>"Night", "dark": the other words go dim and the word stands in a pool of light.</summary>
    private void DrawNight(SKCanvas canvas, Scene scene, double t, float width, float height, float opacity)
    {
        var cue = scene.Words[_night];
        var place = _places[_night];
        double since = t - cue.Start;
        if (since <= 0 || place.Size <= 0) return;
        _nightLevel = (float)Math.Clamp(since / 0.5, 0, 1) * (float)Math.Clamp((scene.End - t) / 0.3, 0, 1);

        _pool ??= SKShader.CreateRadialGradient(new SKPoint(0, 0), 0.5f, [SKColors.White, SKColors.White.WithAlpha(0)], [0, 1], SKShaderTileMode.Clamp);
        _layer.Shader = _pool;
        _layer.Color = SKColors.White.WithAlpha((byte)(255 * 0.26f * _nightLevel * opacity));
        var box = place.Bounds(_fonts!.CapHeight(place.Font));
        canvas.Save();
        canvas.Translate((box.Left + box.Right) / 2, (box.Top + box.Bottom) / 2);
        canvas.Scale(Math.Max(box.Right - box.Left, box.Bottom - box.Top) * 2.4f);
        canvas.DrawRect(-0.5f, -0.5f, 1, 1, _layer);
        canvas.Restore();
        _layer.Shader = null;
    }

    private static SKColor Mix(SKColor from, SKColor to, float amount) => new(
        (byte)(from.Red + (to.Red - from.Red) * amount), (byte)(from.Green + (to.Green - from.Green) * amount),
        (byte)(from.Blue + (to.Blue - from.Blue) * amount));

    private void DrawWord(SKCanvas canvas, Scene scene, int i, double t, float pulse, SKColor ink, SKColor accent, float opacity, bool rich, SymbolStyle symbols)
    {
        const float reference = KineticFonts.Reference;
        var place = _places[i];
        if (place.Size <= 0 || _shaped[i].Blob is not { } blob) return;
        var pose = Motion.Pose(scene, i, place, t, pulse);
        float alpha = pose.Alpha * opacity;
        if (alpha <= 0.004f) return;
        var cue = scene.Words[i];
        bool accented = cue.Flags.HasFlag(WordFlags.Accent);
        bool quiet = cue.Flags.HasFlag(WordFlags.Backing);
        float lit = pose.Lit;
        double since = t - cue.Start;
        // Frames do not come evenly; what flickers follows the song's own time.
        uint seed = (uint)(scene.Seed >> 8) + (uint)i * 977;

        float cap = _fonts!.CapHeight(place.Font), capHeight = reference * cap, wordWidth = _shaped[i].Width;
        float centreX = place.X + place.Width / 2 + pose.Dx, centreY = place.Baseline - place.Size * cap / 2 + pose.Dy;

        // Its picture, there once the word is sung: beside it, popping up, or large and faint behind it.
        if (i == _pictured && lit > 0.02f)
        {
            if (_beside)
                DrawSymbol(canvas, cue.Symbol, symbols, centreX + _spot.Dx, centreY + _spot.Dy,
                    _spot.Size * (scene.Calm ? 1 : 0.6f + 0.4f * Motion.OutBack(Math.Max(0, since) / 0.35)), accent, 0.85f * alpha * lit);
            else
                DrawSymbol(canvas, cue.Symbol, symbols, centreX, centreY, Math.Min(place.Size * cap * 2.6f, _stageSide * 0.42f) * (0.9f + 0.1f * lit), accent, 0.2f * alpha * lit);
        }

        canvas.Save();
        canvas.Translate(centreX, centreY);
        if (place.Rotation + pose.Rotation != 0) canvas.RotateDegrees(place.Rotation + pose.Rotation);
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
        // From here the origin is the left end of the word's baseline, and a capital is capHeight tall.
        canvas.Translate(-wordWidth / 2, capHeight / 2);

        if (place.Behind)
        {
            // A backing vocal: an outline only, with copies spreading outwards as it dies away.
            _line.StrokeWidth = reference * 0.016f;
            for (int k = 0; k <= (rich ? 2 : 0); k++)
            {
                float spread = 1 + 0.05f * k * (float)Math.Min(1, Math.Max(0, since) / 1.2);
                canvas.Save();
                canvas.Scale(spread, spread, wordWidth / 2, -capHeight / 2);
                _line.Color = ink.WithAlpha((byte)Math.Clamp(255 * alpha * 0.34f / (k * 1.5f + 1), 0, 255));
                canvas.DrawText(blob, 0, 0, _line);
                canvas.Restore();
            }
            canvas.Restore();
            return;
        }

        // Not sung yet: dim. Sung: the stage's near-white, or the song's colour for the words that matter;
        // a word that names a colour, or acts something out, has its own.
        var sung = accented ? accent : ink;
        if (cue.Tint is { } tint) sung = Colour(tint);
        // "Black" on a dark stage: black letters with a light edge.
        bool black = cue.Tint is { } named && named.R + named.G + named.B < 60;
        switch (cue.Effect)
        {
            case WordEffect.Fire:
            {
                float flicker = scene.Calm ? 0.5f : 0.5f + 0.5f * (float)Math.Sin(t * 13 + 2 * Math.Sin(t * 7.3));
                sung = Mix(new SKColor(255, 96, 32), new SKColor(255, 196, 80), flicker);
                break;
            }
            case WordEffect.Frost: sung = new SKColor(196, 232, 255); break;
            case WordEffect.Rain: sung = Mix(sung, new SKColor(150, 200, 255), 0.5f); break;
        }
        float level = (quiet ? 0.55f : 1f) * (0.4f + 0.6f * lit);
        if (i != _night) level *= 1 - 0.6f * _nightLevel;
        var colour = Mix(ink, sung, lit);
        _fill.Color = colour.WithAlpha((byte)Math.Clamp(255 * alpha * level, 0, 255));

        if (cue.Type == KeywordType.Slant || place.Aside) canvas.Skew(-0.2f, 0);
        if (black && lit > 0.02f && pose.Reveal >= 1)
        {
            _line.Color = ink.WithAlpha((byte)Math.Clamp(255 * alpha * lit, 0, 255));
            _line.StrokeWidth = reference * 0.03f;
            canvas.DrawText(blob, 0, 0, _line);
        }
        if (cue.Type == KeywordType.Underline && lit > 0.02f)
        {
            _layer.Shader = null;
            _layer.Color = accent.WithAlpha((byte)Math.Clamp(255 * alpha, 0, 255));
            canvas.DrawRect(0, reference * 0.065f, wordWidth * Motion.OutCubic(lit), reference * 0.05f, _layer);
        }
        else if (cue.Type == KeywordType.Box && lit > 0.02f)
        {
            float pad = reference * 0.085f;
            _line.Color = accent.WithAlpha((byte)Math.Clamp(255 * alpha * lit, 0, 255));
            _line.StrokeWidth = reference * 0.026f;
            canvas.DrawRect(-pad, -capHeight - pad, wordWidth + 2 * pad, capHeight + 2 * pad, _line);
        }

        if (rich && since > 0)
            switch (cue.Effect)
            {
                case WordEffect.Streak when since < 0.55:
                {
                    // A line above and one below, shooting past from right to left.
                    float gone = (float)(since / 0.55), length = wordWidth * 0.7f, head = wordWidth * (1.2f - 1.9f * gone);
                    _line.Color = colour.WithAlpha((byte)Math.Clamp(255 * alpha * 0.7f * (float)Math.Sin(gone * Math.PI), 0, 255));
                    _line.StrokeWidth = reference * 0.028f;
                    canvas.DrawLine(head, -capHeight - reference * 0.09f, head + length, -capHeight - reference * 0.09f, _line);
                    canvas.DrawLine(head + wordWidth * 0.15f, reference * 0.09f, head + wordWidth * 0.15f + length, reference * 0.09f, _line);
                    break;
                }
                case WordEffect.Echo when since < 0.8:
                {
                    // Two copies left behind, up and to the left.
                    float gone = (float)(since / 0.8);
                    byte own = _fill.Color.Alpha;
                    for (int k = 2; k >= 1; k--)
                    {
                        _fill.Color = _fill.Color.WithAlpha((byte)(own * 0.4f * (1 - gone) / k));
                        canvas.DrawText(blob, -reference * 0.16f * k * (0.4f + 0.6f * gone), -reference * 0.09f * k * (0.4f + 0.6f * gone), _fill);
                    }
                    _fill.Color = _fill.Color.WithAlpha(own);
                    break;
                }
            }

        if (pose.Reveal < 1)
        {
            // Typed so far, and the cursor after it.
            float typed = wordWidth * pose.Reveal;
            canvas.DrawRect(typed + reference * 0.06f, -capHeight, reference * 0.09f, capHeight, _fill);
            canvas.ClipRect(new SKRect(-reference, -reference * 1.5f, typed, reference));
        }
        else if (lit > 0.05f && pose.Fold == 0 && i < _glows.Length && _glows[i] is var (picture, where))
        {
            _glow.Color = (black ? ink : cue.Effect == WordEffect.Fire || cue.Tint is not null ? sung : accent).WithAlpha((byte)Math.Clamp(110 * alpha * lit, 0, 255));
            canvas.DrawImage(picture, where, GlowSampling, _glow);
        }

        if (cue.Effect == WordEffect.Shatter && since > 0.12 && !scene.Calm)
        {
            // Cut along a slanting line; the two halves slide apart and tip.
            float apart = Motion.OutCubic((since - 0.12) / 0.6) * reference * 0.05f;
            for (int half = -1; half <= 1; half += 2)
            {
                canvas.Save();
                canvas.RotateDegrees(-14, wordWidth / 2, -capHeight / 2);
                canvas.ClipRect(half < 0 ? new SKRect(-reference, -reference * 3, wordWidth + reference, -capHeight / 2) : new SKRect(-reference, -capHeight / 2, wordWidth + reference, reference * 3));
                canvas.RotateDegrees(14 + half * apart * 0.2f, wordWidth / 2, -capHeight / 2);
                canvas.DrawText(blob, half * apart * 0.6f, half * apart, _fill);
                canvas.Restore();
            }
        }
        else if (cue.Type == KeywordType.Outline && lit < 0.98f)
        {
            // Hollow until it is sung.
            _line.Color = ink.WithAlpha((byte)Math.Clamp(255 * alpha * 0.85f * (1 - lit), 0, 255));
            _line.StrokeWidth = reference * 0.028f;
            canvas.DrawText(blob, 0, 0, _line);
            _fill.Color = _fill.Color.WithAlpha((byte)(_fill.Color.Alpha * lit));
            canvas.DrawText(blob, 0, 0, _fill);
        }
        else canvas.DrawText(blob, 0, 0, _fill);

        if (cue.Effect == WordEffect.Frost && since is > 0.15 and < 0.95 && !scene.Calm)
        {
            // A glint: a slanting band of white passing over the letters once.
            float along = (float)((since - 0.15) / 0.8), x = -reference * 0.4f + (wordWidth + reference * 0.8f) * along;
            canvas.Save();
            canvas.Skew(-0.5f, 0);
            canvas.ClipRect(new SKRect(x, -reference * 2, x + reference * 0.22f, reference));
            canvas.Skew(0.5f, 0);
            _fill.Color = SKColors.White.WithAlpha((byte)Math.Clamp(255 * alpha * (float)Math.Sin(along * Math.PI), 0, 255));
            canvas.DrawText(blob, 0, 0, _fill);
            canvas.Restore();
        }

        if (rich && since > 0 && lit > 0.05f && cue.Effect is WordEffect.Fire or WordEffect.Rain && pose.Reveal >= 1)
        {
            // Embers rise and drops fall on the stage, whichever way the word itself is turned: the turn is
            // undone, and the word's box taken as it stands.
            bool fire = cue.Effect == WordEffect.Fire, onSide = Math.Abs(place.Rotation) > 45;
            float boxWidth = onSide ? capHeight : wordWidth, boxHeight = onSide ? wordWidth : capHeight;
            canvas.Translate(wordWidth / 2, -capHeight / 2);
            if (place.Rotation + pose.Rotation != 0) canvas.RotateDegrees(-(place.Rotation + pose.Rotation));
            _layer.Shader = null;
            for (int k = 0; k < (fire ? 12 : 8); k++)
            {
                // Each speck lives a little over a second, again and again, each on its own clock.
                double life = (since * (fire ? 0.8 : 1.1) + Unit(seed, 16 + k)) % 1.0;
                float x = boxWidth * (Unit(seed, 40 + k) - 0.5f), fade = (float)(1 - life) * Math.Min(1, (float)since * 3);
                if (fire)
                {
                    x += (float)Math.Sin(life * 6 + k) * reference * 0.07f;
                    float y = boxHeight * (0.5f - Unit(seed, 60 + k)) - reference * 0.9f * (float)life;
                    _layer.Color = Mix(new SKColor(255, 210, 110), new SKColor(255, 80, 30), (float)life).WithAlpha((byte)Math.Clamp(255 * alpha * 0.85f * fade, 0, 255));
                    canvas.DrawCircle(x, y, reference * (0.018f + 0.03f * (float)(1 - life)), _layer);
                }
                else
                {
                    float y = boxHeight / 2 + reference * (0.08f + 0.9f * (float)(life * life));
                    _layer.Color = new SKColor(150, 200, 255).WithAlpha((byte)Math.Clamp(255 * alpha * 0.7f * fade, 0, 255));
                    canvas.DrawRect(x, y, reference * 0.025f, reference * 0.11f, _layer);
                }
            }
        }
        canvas.Restore();
    }

    /// <summary>A number from 0 up to 1 for a speck of a word: the same on every frame and every run.</summary>
    private static float Unit(uint seed, int purpose) => Director.Unit(seed, purpose);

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
        canvas.DrawText($"{t,7:0.00} s   {snapshot.Timeline.Style.Name}: {what}   {analysed}   frame {_frameMs:0.0} ms, {_quality}   delay {snapshot.DelaySeconds * 1000:0} ms{(_look.OffsetSeconds != 0 ? $" {_look.OffsetSeconds * 1000:+0;-0} ms" : "")}{(snapshot.Calm ? "   calm" : "")}",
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
