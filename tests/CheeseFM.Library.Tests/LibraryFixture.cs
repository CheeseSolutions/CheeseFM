using System.Diagnostics;
using CheeseFM.Library;
using CheeseFM.Library.Import;

namespace CheeseFM.Library.Tests;

/// <summary>A throwaway library (database + image store + music folder) per test.</summary>
public sealed class TempLibrary : IDisposable
{
    public TempLibrary()
    {
        Root = Path.Combine(Path.GetTempPath(), "cheesefm-tests", "lib-" + Guid.NewGuid().ToString("N")[..8]);
        Music = Path.Combine(Root, "music");
        Directory.CreateDirectory(Music);
        Db = new Database(Path.Combine(Root, "library.db"));
        Images = new ImageStore(Path.Combine(Root, "images"));
        Scanner = new Scanner(Db, Images);
        Queries = new LibraryQueries(Db, Images);
    }

    public string Root { get; }
    public string Music { get; }
    public Database Db { get; }
    public ImageStore Images { get; }
    public Scanner Scanner { get; }
    public LibraryQueries Queries { get; }

    public async Task ScanAsync()
    {
        var src = await Sources.AddFolderAsync(Db, Music);
        await Scanner.ScanAsync(src);
    }

    public static bool HaveFfmpeg { get; } = Probe();
    private static bool Probe() { try { Ffmpeg("-version"); return true; } catch { return false; } }

    public static void Ffmpeg(string args)
    {
        var psi = new ProcessStartInfo("ffmpeg", "-hide_banner -loglevel error -y " + args) { RedirectStandardError = true, UseShellExecute = false };
        using var p = Process.Start(psi)!;
        string err = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new InvalidOperationException($"ffmpeg {args}: {err}");
    }

    // One tone per relative path for the whole test run. Different paths never share audio: the importer makes
    // identical audio one recording, so a shared tone merged two tracks (string.GetHashCode changes per process,
    // and two paths sometimes landed on the same frequency). The same path keeps its tone, so rewriting a file's
    // tags keeps its audio.
    private static readonly Dictionary<string, int> Tones = new();

    private static int Tone(string relPath)
    {
        lock (Tones)
        {
            if (!Tones.TryGetValue(relPath, out int freq))
            {
                if (Tones.Count >= 2000) throw new InvalidOperationException("Out of distinct test tones.");
                Tones[relPath] = freq = 200 + 10 * Tones.Count; // up to 20 190 Hz, under Nyquist at 44.1 kHz
            }
            return freq;
        }
    }

    /// <summary>Creates a short tagged audio file. Each path gets its own tone, so content hashes differ.</summary>
    public string MakeTrack(string relPath, Dictionary<string, string> tags, double seconds = 1.0, string? coverPng = null)
    {
        string path = Path.Combine(Music, relPath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        int freq = Tone(relPath);
        string meta = string.Join(" ", tags.Select(kv => $"-metadata \"{kv.Key}={kv.Value}\""));
        string input = $"-f lavfi -i \"sine=frequency={freq}:duration={seconds}\"";
        if (coverPng is not null)
            Ffmpeg($"{input} -i \"{coverPng}\" -map 0:a -map 1:v -c:v copy -disposition:v attached_pic -ac 2 {meta} \"{path}\"");
        else
            Ffmpeg($"{input} -ac 2 {meta} \"{path}\"");
        return path;
    }

    public string MakePng()
    {
        string png = Path.Combine(Root, "cover.png");
        if (!File.Exists(png)) Ffmpeg($"-f lavfi -i \"color=c=red:s=64x64:d=1\" -frames:v 1 \"{png}\"");
        return png;
    }

    public void Dispose()
    {
        Db.Dispose();
        try { Directory.Delete(Root, true); } catch { }
    }
}
