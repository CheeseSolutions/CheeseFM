using System.IO.Compression;

namespace LocalFM.App.Kinetic;

/// <summary>
/// What one pass over a track's audio found: tempo and beats, and how loud, bright, bassy and "sung" the
/// music is over time. It depends only on the audio, so it is cached per file and shared by every lyrics
/// version. Curves are stored coarse (0..1 in a byte or a ushort) to keep a cached track small.
/// </summary>
public sealed class TrackFeatures
{
    /// <summary>Bump when the analysis changes, so older cache files are ignored.</summary>
    public const int Version = 2;
    private const uint Magic = 0x464B464C; // "LFKF"

    /// <summary>Length of the audio in seconds.</summary>
    public double Duration { get; init; }

    /// <summary>Seconds between samples of the fine curves (<see cref="OnsetVocal"/>, <see cref="Vocal"/>).</summary>
    public double FastStep { get; init; }
    /// <summary>Seconds between samples of the coarse curves.</summary>
    public double SlowStep { get; init; }

    /// <summary>Tempo in beats per minute, 0 when no pulse was found.</summary>
    public double Bpm { get; init; }
    /// <summary>0..1: how much stronger the music is on the beats than between them. Below about 0.3 the
    /// grid should not be trusted.</summary>
    public float BeatConfidence { get; init; }
    /// <summary>Beat times in seconds.</summary>
    public float[] Beats { get; init; } = [];
    /// <summary>Which of every four beats looks like the bar start (index into <see cref="Beats"/> mod 4). A hint.</summary>
    public int DownbeatPhase { get; init; }
    public float DownbeatConfidence { get; init; }

    /// <summary>Tonic as a pitch class (0 = C), a rough guess.</summary>
    public int Key { get; init; }
    public bool Major { get; init; }
    public float KeyConfidence { get; init; }

    /// <summary>Typical loudness in dB relative to full scale.</summary>
    public float LoudnessDb { get; init; }
    /// <summary>dB between the quiet and the loud parts of the track.</summary>
    public float DynamicRangeDb { get; init; }

    /// <summary>Loudness, 0 = 40 dB under the track's loudest, 1 = loudest. Coarse.</summary>
    public byte[] Rms { get; init; } = [];
    /// <summary>Kick-drum band (40-120 Hz) level, same scale. Coarse.</summary>
    public byte[] Kick { get; init; } = [];
    /// <summary>Spectral centre, 0 = dull, 1 = bright. Coarse.</summary>
    public byte[] Brightness { get; init; } = [];
    /// <summary>How much new sound starts here, any instrument. Coarse.</summary>
    public byte[] OnsetFull { get; init; } = [];
    /// <summary>How much new sustained sound starts in the middle of the stereo image in the voice range:
    /// the best guess at where sung syllables begin. Fine.</summary>
    public ushort[] OnsetVocal { get; init; } = [];
    /// <summary>Level of sustained centre sound in the voice range: high while someone sings. Fine.</summary>
    public ushort[] Vocal { get; init; } = [];
    /// <summary>How much sound of any kind the middle of the stereo image carries in the voice range, on a
    /// linear scale (1 = the track's loudest). Rises when the singer comes in. Fine.</summary>
    public ushort[] CentreLevel { get; init; } = [];

    public float Slow(byte[] curve, double seconds) => Sample(curve, seconds / SlowStep, 255f);
    public float Fast(ushort[] curve, double seconds) => Sample(curve, seconds / FastStep, 65535f);

    /// <summary>Index into the fine curves for a time.</summary>
    public int FastIndex(double seconds) => (int)Math.Round(seconds / FastStep);

    private static float Sample(byte[] c, double x, float scale)
    {
        if (c.Length == 0 || x <= 0) return c.Length == 0 ? 0 : c[0] / scale;
        int i = (int)x;
        if (i >= c.Length - 1) return c[^1] / scale;
        float f = (float)(x - i);
        return (c[i] * (1 - f) + c[i + 1] * f) / scale;
    }

    private static float Sample(ushort[] c, double x, float scale)
    {
        if (c.Length == 0 || x <= 0) return c.Length == 0 ? 0 : c[0] / scale;
        int i = (int)x;
        if (i >= c.Length - 1) return c[^1] / scale;
        float f = (float)(x - i);
        return (c[i] * (1 - f) + c[i + 1] * f) / scale;
    }

    /// <summary>The last beat at or before <paramref name="seconds"/>, or -1 before the first.</summary>
    public int BeatIndexAt(double seconds)
    {
        int lo = 0, hi = Beats.Length - 1, found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            if (Beats[mid] <= seconds) { found = mid; lo = mid + 1; } else hi = mid - 1;
        }
        return found;
    }

    public void Write(Stream stream)
    {
        using var raw = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        raw.Write(Magic);
        raw.Write(Version);
        raw.Flush();
        using var z = new DeflateStream(stream, CompressionLevel.Optimal, leaveOpen: true);
        using var w = new BinaryWriter(z);
        w.Write(Duration); w.Write(FastStep); w.Write(SlowStep);
        w.Write(Bpm); w.Write(BeatConfidence);
        w.Write(Beats.Length);
        foreach (float b in Beats) w.Write(b);
        w.Write(DownbeatPhase); w.Write(DownbeatConfidence);
        w.Write(Key); w.Write(Major); w.Write(KeyConfidence);
        w.Write(LoudnessDb); w.Write(DynamicRangeDb);
        foreach (var c in (ReadOnlySpan<byte[]>)[Rms, Kick, Brightness, OnsetFull]) { w.Write(c.Length); w.Write(c); }
        foreach (var c in (ReadOnlySpan<ushort[]>)[OnsetVocal, Vocal, CentreLevel])
        {
            w.Write(c.Length);
            w.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(c.AsSpan()));
        }
    }

    /// <summary>Reads what <see cref="Write"/> wrote; null when the data is from another version or damaged.</summary>
    public static TrackFeatures? Read(Stream stream)
    {
        try
        {
            using var raw = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
            if (raw.ReadUInt32() != Magic || raw.ReadInt32() != Version) return null;
            using var z = new DeflateStream(stream, CompressionMode.Decompress, leaveOpen: true);
            using var r = new BinaryReader(z);
            double duration = r.ReadDouble(), fast = r.ReadDouble(), slow = r.ReadDouble();
            double bpm = r.ReadDouble();
            float beatConfidence = r.ReadSingle();
            var beats = new float[Count(r)];
            for (int i = 0; i < beats.Length; i++) beats[i] = r.ReadSingle();
            int phase = r.ReadInt32();
            float phaseConfidence = r.ReadSingle();
            int key = r.ReadInt32();
            bool major = r.ReadBoolean();
            float keyConfidence = r.ReadSingle();
            float loudness = r.ReadSingle(), range = r.ReadSingle();
            byte[] Bytes() { var a = new byte[Count(r)]; r.BaseStream.ReadExactly(a); return a; }
            ushort[] Shorts()
            {
                var a = new ushort[Count(r)];
                r.BaseStream.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(a.AsSpan()));
                return a;
            }
            return new TrackFeatures
            {
                Duration = duration, FastStep = fast, SlowStep = slow, Bpm = bpm, BeatConfidence = beatConfidence,
                Beats = beats, DownbeatPhase = phase, DownbeatConfidence = phaseConfidence, Key = key, Major = major,
                KeyConfidence = keyConfidence, LoudnessDb = loudness, DynamicRangeDb = range,
                Rms = Bytes(), Kick = Bytes(), Brightness = Bytes(), OnsetFull = Bytes(),
                OnsetVocal = Shorts(), Vocal = Shorts(), CentreLevel = Shorts(),
            };
        }
        catch (Exception e) when (e is IOException or InvalidDataException or EndOfStreamException or OverflowException)
        {
            return null;
        }
    }

    // A length that cannot be right means a damaged file, not a reason to allocate gigabytes.
    private static int Count(BinaryReader r)
    {
        int n = r.ReadInt32();
        if (n is < 0 or > 50_000_000) throw new InvalidDataException();
        return n;
    }
}
