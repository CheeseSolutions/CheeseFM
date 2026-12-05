namespace CheeseFM.Core;

/// <summary>Per-user data locations. Everything CheeseFM owns lives under one root so it can be backed up or moved.</summary>
public sealed class AppPaths
{
    public AppPaths(string root)
    {
        Root = root;
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(ImagesDir);
    }

    public string Root { get; }
    public string Database => Path.Combine(Root, "library.db");
    public string ImagesDir => Path.Combine(Root, "images");
    public string ThumbnailsDir => Path.Combine(Root, "thumbs");
    /// <summary>Session logs, one file per run (see <see cref="LogFile"/>).</summary>
    public string LogsDir => Path.Combine(Root, "logs");
    /// <summary>Files streamed from someone else's vibe while listening; wiped on leave and at startup.</summary>
    public string VibeCacheDir => Path.Combine(Root, "cache", "vibe");

    /// <summary>What <see cref="Default"/> did about a data folder from before the rename, for the session log;
    /// null when there was nothing to do.</summary>
    public string? MigrationNote { get; private init; }

    /// <summary>
    /// <c>CHEESEFM_HOME</c>, else the suite's data folder: <c>$XDG_DATA_HOME/CheeseHub/CheeseFM</c>,
    /// <c>%LOCALAPPDATA%\CheeseHub\CheeseFM</c>, <c>~/Library/Application Support/CheeseHub/CheeseFM/Data</c>.
    /// Data left by LocalFM (before the rename) is moved there once, if the new folder does not exist yet.
    /// </summary>
    public static AppPaths Default()
    {
        string? env = Environment.GetEnvironmentVariable("CHEESEFM_HOME");
        if (!string.IsNullOrEmpty(env)) return new AppPaths(env);
        string baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create);
        string root = OperatingSystem.IsMacOS()
            ? Path.Combine(baseDir, "CheeseHub", "CheeseFM", "Data")
            : Path.Combine(baseDir, "CheeseHub", "CheeseFM");
        string? note = null;
        if (!Directory.Exists(root)) root = MoveLegacyData(Path.Combine(baseDir, AppInfo.Legacy.Name), root, out note);
        return new AppPaths(root) { MigrationNote = note };
    }

    // Everything the app keeps in its data folder. On Windows LocalFM's folder is also Velopack's install folder
    // (%LOCALAPPDATA%\<packId>), so only these entries move, never the folder itself.
    private static readonly string[] DataEntries =
        ["library.db", "library.db-wal", "library.db-shm", "library.db-journal", "images", "thumbs", "logs", "cache", "import-staging"];

    /// <summary>Moves LocalFM's data into <paramref name="root"/> through a staging folder, so a failure leaves
    /// everything where it was; then the old folder is used for this run. Returns the folder to use.</summary>
    public static string MoveLegacyData(string legacy, string root, out string? note)
    {
        note = null;
        var entries = DataEntries.Select(e => Path.Combine(legacy, e)).Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
        if (entries.Count == 0) return root;
        string staging = root + ".moving";
        var moved = new List<(string From, string To)>();
        try
        {
            Directory.CreateDirectory(staging);
            foreach (var from in entries)
            {
                string to = Path.Combine(staging, Path.GetFileName(from));
                if (Directory.Exists(from)) Directory.Move(from, to);
                else File.Move(from, to);
                moved.Add((from, to));
            }
            Directory.Move(staging, root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            foreach (var (from, to) in moved)
            {
                if (Directory.Exists(to)) Directory.Move(to, from);
                else File.Move(to, from);
            }
            try { Directory.Delete(staging); } catch (IOException) { }
            note = $"Could not move the {AppInfo.Legacy.Name} data in {legacy} to {root} ({ex.Message}); using it where it is";
            return legacy;
        }
        // An empty LocalFM folder is removed; one that still holds anything (Velopack's install) stays.
        try { if (!Directory.EnumerateFileSystemEntries(legacy).Any()) Directory.Delete(legacy); } catch (IOException) { }
        note = $"Moved the {AppInfo.Legacy.Name} data in {legacy} to {root}";
        return root;
    }
}
