using System.Runtime.InteropServices;
using Avalonia.Platform;
using LocalFM.App.Kinetic;
using SkiaSharp;

namespace LocalFM.UI.Controls;

/// <summary>
/// The typefaces of the kinetic lyrics, shaped with HarfBuzz so letters are kerned as the font intends (which
/// shows at headline sizes). Fonts are numbered as in <see cref="KineticFont"/>. An instance belongs to the
/// thread that draws; only <see cref="LoadData"/> may be called from elsewhere.
/// </summary>
internal sealed class KineticFonts : ITextMeasurer, IDisposable
{
    /// <summary>The size text is shaped and cached at; drawing scales from it.</summary>
    public const float Reference = 100;
    /// <summary>The face with the widest alphabet: it steps in for a word another face cannot spell.</summary>
    private const int Fallback = (int)KineticFont.Barlow;

    /// <summary>In the order of <see cref="KineticFont"/>.</summary>
    private static readonly string[] Files =
    [
        "Anton-Regular.ttf", "ArchivoBlack-Regular.ttf", "BebasNeue-Regular.ttf", "DMSerifDisplay-Regular.ttf",
        "CaveatBrush-Regular.ttf", "SpaceMono-Bold.ttf", "Barlow-SemiBold.ttf",
    ];
    private static byte[][]? _data;

    /// <summary>The font files, read once from the app's resources.</summary>
    public static byte[][] LoadData()
    {
        if (_data is { } loaded) return loaded;
        var data = new byte[Files.Length][];
        for (int i = 0; i < Files.Length; i++)
        {
            using var stream = AssetLoader.Open(new Uri($"avares://LocalFM.UI.Shared/Assets/Fonts/{Files[i]}"));
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            data[i] = copy.ToArray();
        }
        return _data = data;
    }

    /// <summary>A word laid out at <see cref="Reference"/> size, ready to draw.</summary>
    public sealed record Shaped(SKTextBlob? Blob, float Width);

    private sealed class Face : IDisposable
    {
        public required SKTypeface Typeface;
        public required SKFont Font;
        public required HarfBuzzSharp.Blob Blob;
        public required HarfBuzzSharp.Face HbFace;
        public required HarfBuzzSharp.Font HbFont;
        public float UnitsPerEm, CapHeight;
        public readonly Dictionary<string, Shaped> Cache = new(StringComparer.Ordinal);

        public void Dispose()
        {
            foreach (var s in Cache.Values) s.Blob?.Dispose();
            Cache.Clear();
            HbFont.Dispose(); HbFace.Dispose(); Blob.Dispose(); Font.Dispose(); Typeface.Dispose();
        }
    }

    private readonly byte[][] _fontData;
    private readonly Face?[] _faces;

    public KineticFonts(byte[][] data)
    {
        _fontData = data;
        _faces = new Face?[data.Length];
    }

    /// <summary>A face is set up the first time a song uses it: most songs need two of the seven.</summary>
    private Face Get(int font)
    {
        int i = Math.Clamp(font, 0, _faces.Length - 1);
        if (_faces[i] is { } ready) return ready;
        var bytes = _fontData[i];
        using var skData = SKData.CreateCopy(bytes);
        var typeface = SKTypeface.FromData(skData) ?? SKTypeface.Default;
        var skFont = new SKFont(typeface, Reference) { Subpixel = true, Edging = SKFontEdging.Antialias, Hinting = SKFontHinting.None };
        // HarfBuzz reads the bytes in place: keep them pinned for as long as the face lives.
        var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        var blob = new HarfBuzzSharp.Blob(pin.AddrOfPinnedObject(), bytes.Length, HarfBuzzSharp.MemoryMode.ReadOnly, () => pin.Free());
        var hbFace = new HarfBuzzSharp.Face(blob, 0);
        var hbFont = new HarfBuzzSharp.Font(hbFace);
        float cap = skFont.Metrics.CapHeight;
        return _faces[i] = new Face
        {
            Typeface = typeface, Font = skFont, Blob = blob, HbFace = hbFace, HbFont = hbFont,
            UnitsPerEm = Math.Max(1, hbFace.UnitsPerEm),
            CapHeight = cap > 0 ? cap / Reference : 0.7f,
        };
    }

    public float CapHeight(int font) => Get(font).CapHeight;

    public float Width(string text, int font, float size) => Shape(text, font).Width * size / Reference;

    public Shaped Shape(string text, int font)
    {
        var face = Get(font);
        if (face.Cache.TryGetValue(text, out var done)) return done;
        var shaped = Shape(text, face, out bool complete);
        // A letter this face does not have (another alphabet, a rare accent): set the whole word in the face
        // that has the most, rather than show an empty box.
        if (!complete && font != Fallback)
        {
            var other = Shape(text, Fallback);
            if (other.Blob is not null) { shaped.Blob?.Dispose(); return face.Cache[text] = other; }
        }
        return face.Cache[text] = shaped;
    }

    private static Shaped Shape(string text, Face face, out bool complete)
    {
        using var buffer = new HarfBuzzSharp.Buffer();
        buffer.AddUtf16(text);
        buffer.GuessSegmentProperties();
        face.HbFont.Shape(buffer);
        var infos = buffer.GlyphInfos;
        var positions = buffer.GlyphPositions;
        float scale = Reference / face.UnitsPerEm, x = 0;
        complete = true;
        if (infos.Length == 0) return new Shaped(null, 0);

        using var builder = new SKTextBlobBuilder();
        var run = builder.AllocatePositionedRun(face.Font, infos.Length);
        var glyphs = run.Glyphs;
        var points = run.Positions;
        for (int i = 0; i < infos.Length; i++)
        {
            if (infos[i].Codepoint == 0) complete = false;
            glyphs[i] = (ushort)infos[i].Codepoint;
            points[i] = new SKPoint(x + positions[i].XOffset * scale, -positions[i].YOffset * scale);
            x += positions[i].XAdvance * scale;
        }
        return new Shaped(builder.Build(), x);
    }

    /// <summary>Forgets the shaped words (a new song has other words).</summary>
    public void Clear()
    {
        // A word borrowed from the fallback face sits in two caches: free it once.
        var freed = new HashSet<SKTextBlob>(ReferenceEqualityComparer.Instance);
        foreach (var face in _faces)
        {
            if (face is null) continue;
            foreach (var s in face.Cache.Values) if (s.Blob is { } blob && freed.Add(blob)) blob.Dispose();
            face.Cache.Clear();
        }
    }

    public void Dispose()
    {
        Clear();
        foreach (var face in _faces) face?.Dispose();
    }
}
