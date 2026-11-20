namespace LocalFM.App.Kinetic;

/// <summary>
/// Analysed tracks on disk, one small file per audio content hash, so a song is only listened through once.
/// Safe to use from any thread; a damaged or outdated file simply counts as missing.
/// </summary>
public sealed class FeatureCache(string directory)
{
    private string PathOf(string audioHash) => Path.Combine(directory, $"{audioHash}.v{TrackFeatures.Version}.lfk");

    public TrackFeatures? TryLoad(string audioHash)
    {
        string path = PathOf(audioHash);
        try
        {
            if (!File.Exists(path)) return null;
            using var file = File.OpenRead(path);
            var features = TrackFeatures.Read(file);
            if (features is not null) File.SetLastAccessTimeUtc(path, DateTime.UtcNow);
            return features;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void Save(string audioHash, TrackFeatures features)
    {
        try
        {
            Directory.CreateDirectory(directory);
            string path = PathOf(audioHash), temp = path + "." + Environment.ProcessId + ".tmp";
            using (var file = File.Create(temp)) features.Write(file);
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A cache that cannot be written only means analysing again next time.
        }
    }

    /// <summary>Deletes files from older versions, then the least recently used ones until the cache fits.</summary>
    public void Trim(long maxBytes = 300L << 20)
    {
        try
        {
            if (!Directory.Exists(directory)) return;
            string current = $".v{TrackFeatures.Version}.lfk";
            var keep = new List<FileInfo>();
            foreach (var f in new DirectoryInfo(directory).EnumerateFiles())
            {
                if (f.Name.EndsWith(current, StringComparison.Ordinal)) keep.Add(f);
                else if (f.Extension == ".lfk" || (f.Extension == ".tmp" && f.LastWriteTimeUtc < DateTime.UtcNow.AddHours(-1))) f.Delete();
            }
            long total = keep.Sum(f => f.Length);
            foreach (var f in keep.OrderBy(f => f.LastAccessTimeUtc))
            {
                if (total <= maxBytes) break;
                total -= f.Length;
                f.Delete();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
