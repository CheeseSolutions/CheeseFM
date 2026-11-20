using LocalFM.App.Kinetic;
using SkiaSharp;

namespace LocalFM.UI.Controls;

/// <summary>
/// The pictures of the kinetic lyrics: one outline each, drawn in a box of 100 by 100, that works both filled
/// (<see cref="SymbolStyle.Solid"/>) and as a line drawing. Shapes inside a shape are holes. An instance
/// belongs to the thread that draws.
/// </summary>
internal sealed class KineticSymbols : IDisposable
{
    /// <summary>The side of the box the outlines are drawn in.</summary>
    public const float Box = 100;

    /// <summary>In the order of <see cref="Symbol"/>, from the first after None.</summary>
    private static readonly string[] Outlines =
    [
        /* Flame */ "M50 5 C58 25 80 38 80 62 C80 82 66 95 50 95 C34 95 20 82 20 62 C20 48 28 40 34 30 C36 40 40 46 46 46 C44 32 44 18 50 5 Z",
        /* Heart */ "M50 90 C20 68 8 50 8 33 C8 19 19 10 31 10 C39 10 46 14 50 22 C54 14 61 10 69 10 C81 10 92 19 92 33 C92 50 80 68 50 90 Z",
        /* Star */ "M50.0 7.0 L61.2 37.6 L93.7 38.8 L68.1 58.9 L77.0 90.2 L50.0 72.0 L23.0 90.2 L31.9 58.9 L6.3 38.8 L38.8 37.6 Z",
        /* Moon */ "M60 8 A44 44 0 1 0 92 60 A36 36 0 1 1 60 8 Z",
        /* Sun */ "M29 50 A21 21 0 1 0 71 50 A21 21 0 1 0 29 50 Z M79.0 46.0 L96.0 47.8 L96.0 52.2 L79.0 54.0 Z M73.3 67.7 L84.1 81.0 L81.0 84.1 L67.7 73.3 Z M54.0 79.0 L52.2 96.0 L47.8 96.0 L46.0 79.0 Z M32.3 73.3 L19.0 84.1 L15.9 81.0 L26.7 67.7 Z M21.0 54.0 L4.0 52.2 L4.0 47.8 L21.0 46.0 Z M26.7 32.3 L15.9 19.0 L19.0 15.9 L32.3 26.7 Z M46.0 21.0 L47.8 4.0 L52.2 4.0 L54.0 21.0 Z M67.7 26.7 L81.0 15.9 L84.1 19.0 L73.3 32.3 Z",
        /* Drop */ "M50 6 C62 30 80 46 80 64 C80 82 66 94 50 94 C34 94 20 82 20 64 C20 46 38 30 50 6 Z",
        /* Bolt */ "M58 4 L22 54 L46 54 L38 96 L78 42 L54 42 Z",
        /* Skull */ "M50 8 C26 8 12 24 12 46 C12 60 18 68 28 74 L28 90 L72 90 L72 74 C82 68 88 60 88 46 C88 24 74 8 50 8 Z M26 46 A9 9 0 1 0 44 46 A9 9 0 1 0 26 46 Z M56 46 A9 9 0 1 0 74 46 A9 9 0 1 0 56 46 Z M50 58 L44 69 L56 69 Z",
        /* Crown */ "M10 80 L10 30 L30 52 L50 18 L70 52 L90 30 L90 80 Z",
        /* Road */ "M38 10 L62 10 L92 92 L8 92 Z M48.5 18 L51.5 18 L52.5 32 L47.5 32 Z M46.5 42 L53.5 42 L55 60 L45 60 Z M44 70 L56 70 L57.5 86 L42.5 86 Z",
        /* Wave */ "M4 62 C10 40 28 28 46 34 C60 39 64 54 54 60 C48 63 42 58 45 52 C36 54 34 66 44 72 C60 80 80 70 96 50 L96 84 L4 84 Z",
        /* Eye */ "M5 50 C25 22 75 22 95 50 C75 78 25 78 5 50 Z M36 50 A14 14 0 1 0 64 50 A14 14 0 1 0 36 50 Z",
        /* Bird */ "M5 40 C20 28 36 30 50 48 C64 30 80 28 95 40 C82 38 68 42 58 60 L50 70 L42 60 C32 42 18 38 5 40 Z",
        /* Flower */ "M35 24 A15 15 0 1 0 65 24 A15 15 0 1 0 35 24 Z M59.7275 41.9656 A15 15 0 1 0 89.7275 41.9656 A15 15 0 1 0 59.7275 41.9656 Z M50.2824 71.0344 A15 15 0 1 0 80.2824 71.0344 A15 15 0 1 0 50.2824 71.0344 Z M19.7176 71.0344 A15 15 0 1 0 49.7176 71.0344 A15 15 0 1 0 19.7176 71.0344 Z M10.2725 41.9656 A15 15 0 1 0 40.2725 41.9656 A15 15 0 1 0 10.2725 41.9656 Z M40 50 A10 10 0 1 0 60 50 A10 10 0 1 0 40 50 Z",
        /* Key */ "M10 50 A20 20 0 1 0 50 50 A20 20 0 1 0 10 50 Z M21 50 A9 9 0 1 0 39 50 A9 9 0 1 0 21 50 Z M49.4 45 L92 45 L92 66 L86 66 L86 55 L80 55 L80 68 L74 68 L74 55 L49.4 55 Z",
        /* Clock */ "M6 50 A44 44 0 1 0 94 50 A44 44 0 1 0 6 50 Z M14 50 A36 36 0 1 0 86 50 A36 36 0 1 0 14 50 Z M48 24 L52 24 L52 49 L48 52 Z M52 49 L70 59 L68 63 L52 54 Z",
        /* Mountain */ "M5 88 L36 28 L50 52 L64 34 L95 88 Z",
        /* Cloud */ "M26 78 C12 78 6 68 6 60 C6 50 14 42 25 42 C28 28 40 20 53 22 C64 23 72 31 74 40 C86 40 94 48 94 59 C94 70 86 78 74 78 Z",
        /* Diamond */ "M50 94 L6 38 L26 10 L74 10 L94 38 Z",
        /* Note */ "M40 20 L84 10 L84 26 L46 34 L46 76 A14 11 0 1 1 40 66 Z",
    ];

    private readonly SKPath?[] _paths = new SKPath?[Outlines.Length];

    public SKPath? Get(Symbol symbol)
    {
        int i = (int)symbol - 1;
        if (i < 0 || i >= Outlines.Length) return null;
        if (_paths[i] is { } ready) return ready;
        var path = SKPath.ParseSvgPathData(Outlines[i]);
        if (path is not null) path.FillType = SKPathFillType.EvenOdd;
        return _paths[i] = path;
    }

    public void Dispose()
    {
        for (int i = 0; i < _paths.Length; i++) { _paths[i]?.Dispose(); _paths[i] = null; }
    }
}
