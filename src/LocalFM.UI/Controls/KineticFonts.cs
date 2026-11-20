using System.Runtime.InteropServices;
using Avalonia.Platform;
using LocalFM.App.Kinetic;
using SkiaSharp;

namespace LocalFM.UI.Controls;

/// <summary>
/// The typefaces of the kinetic lyrics, shaped with HarfBuzz so letters are kerned as the font intends (which
/// shows at headline sizes). An instance belongs to the thread that draws; only <see cref="LoadData"/> may be
/// called from elsewhere.
/// </summary>
internal sealed class KineticFonts : ITextMeasurer, IDisposable
{
    /// <summary>The size text is shaped and cached at; drawing scales from it.</summary>
    public const float Reference = 100;

    private static readonly string[] Files = ["Anton-Regular.ttf", "ArchivoBlack-Regular.ttf"];
    private static byte[][]? _data;

    /// <summary>The font files, read once from the app's resources.</summary>
    public static byte[][] LoadData()
    {
        if (_data is { } loaded) return loaded;
        var data = new byte[Files.Length][];
        for (int i = 0; i < Files.Length; i++)
        {
            using var stream = AssetLoader.Open(new Uri($"avares://LocalFM/Assets/Fonts/{Files[i]}"));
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

    private readonly Face[] _faces;

    public KineticFonts(byte[][] data)
    {
        _faces = new Face[data.Length];
        for (int i = 0; i < data.Length; i++)
        {
            using var skData = SKData.CreateCopy(data[i]);
            var typeface = SKTypeface.FromData(skData) ?? SKTypeface.Default;
            var font = new SKFont(typeface, Reference) { Subpixel = true, Edging = SKFontEdging.Antialias, Hinting = SKFontHinting.None };
            // HarfBuzz reads the bytes in place: keep them pinned for as long as the face lives.
            var pin = GCHandle.Alloc(data[i], GCHandleType.Pinned);
            var blob = new HarfBuzzSharp.Blob(pin.AddrOfPinnedObject(), data[i].Length, HarfBuzzSharp.MemoryMode.ReadOnly, () => pin.Free());
            var hbFace = new HarfBuzzSharp.Face(blob, 0);
            var hbFont = new HarfBuzzSharp.Font(hbFace);
            float cap = font.Metrics.CapHeight;
            _faces[i] = new Face
            {
                Typeface = typeface, Font = font, Blob = blob, HbFace = hbFace, HbFont = hbFont,
                UnitsPerEm = Math.Max(1, hbFace.UnitsPerEm),
                CapHeight = cap > 0 ? cap / Reference : 0.7f,
            };
        }
    }

    public float CapHeight(int font) => _faces[Pick(font)].CapHeight;

    public float Width(string text, int font, float size) => Shape(text, font).Width * size / Reference;

    private int Pick(int font) => Math.Clamp(font, 0, _faces.Length - 1);

    public Shaped Shape(string text, int font)
    {
        var face = _faces[Pick(font)];
        if (face.Cache.TryGetValue(text, out var done)) return done;

        using var buffer = new HarfBuzzSharp.Buffer();
        buffer.AddUtf16(text);
        buffer.GuessSegmentProperties();
        face.HbFont.Shape(buffer);
        var infos = buffer.GlyphInfos;
        var positions = buffer.GlyphPositions;
        float scale = Reference / face.UnitsPerEm, x = 0;
        SKTextBlob? blob = null;
        if (infos.Length > 0)
        {
            using var builder = new SKTextBlobBuilder();
            var run = builder.AllocatePositionedRun(face.Font, infos.Length);
            var glyphs = run.Glyphs;
            var points = run.Positions;
            for (int i = 0; i < infos.Length; i++)
            {
                glyphs[i] = (ushort)infos[i].Codepoint;
                points[i] = new SKPoint(x + positions[i].XOffset * scale, -positions[i].YOffset * scale);
                x += positions[i].XAdvance * scale;
            }
            blob = builder.Build();
        }
        return face.Cache[text] = new Shaped(blob, x);
    }

    /// <summary>Forgets the shaped words (a new song has other words).</summary>
    public void Clear()
    {
        foreach (var face in _faces)
        {
            foreach (var s in face.Cache.Values) s.Blob?.Dispose();
            face.Cache.Clear();
        }
    }

    public void Dispose()
    {
        foreach (var face in _faces) face.Dispose();
    }
}
