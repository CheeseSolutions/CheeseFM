using SuitePaths = CheeseSolutions.Platform.AppPaths;

namespace CheeseFM.Core;

/// <summary>Per-user data locations. Everything CheeseFM owns lives under one root so it can be backed up or moved.</summary>
public sealed class AppPaths
{
    /// <param name="root">The data folder.</param>
    /// <param name="logsDir">The session logs; default <c>&lt;root&gt;/logs</c>.</param>
    public AppPaths(string root, string? logsDir = null)
    {
        Root = root;
        LogsDir = logsDir ?? Path.Combine(root, "logs");
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(ImagesDir);
    }

    public string Root { get; }
    public string Database => Path.Combine(Root, "library.db");
    public string ImagesDir => Path.Combine(Root, "images");
    public string ThumbnailsDir => Path.Combine(Root, "thumbs");
    /// <summary>Session logs (CheeseSolutions.Platform <c>AppLog</c>).</summary>
    public string LogsDir { get; }
    /// <summary>Files streamed from someone else's vibe while listening; wiped on leave and at startup.</summary>
    public string VibeCacheDir => Path.Combine(Root, "cache", "vibe");

    /// <summary>What <see cref="Default"/> did about a data folder from before the rename, for the session log;
    /// null when there was nothing to do.</summary>
    public string? MigrationNote { get; private init; }

    /// <summary>
    /// The suite's folders (CheeseSolutions.Platform): data in <c>$XDG_DATA_HOME/CheeseHub/CheeseFM</c>,
    /// <c>%LOCALAPPDATA%\CheeseHub\CheeseFM</c>, <c>~/Library/Application Support/CheeseHub/CheeseFM/Data</c>;
    /// <c>CHEESEFM_HOME</c> (or <c>CHEESEHUB_HOME</c>) moves them (data in <c>$CHEESEFM_HOME/data</c>).
    /// Data left by LocalFM (before the rename) is moved there once, if the new folder does not exist yet; never while
    /// <c>CHEESEFM_HOME</c> or <c>CHEESEHUB_HOME</c> points elsewhere (a test run must not take the user's real data).
    /// </summary>
    public static AppPaths Default()
    {
        var suite = SuitePaths.For("CheeseFM");
        var root = suite.Data;
        string? note = null;
        if (!Directory.Exists(root) && !SuitePaths.IsRedirected("CheeseFM"))
        {
            var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create);
            root = MoveLegacyData(Path.Combine(baseDir, AppInfo.Legacy.Name), root, out note);
        }
        return new AppPaths(root, suite.Logs) { MigrationNote = note };
    }

    // Everything the app keeps in its data folder. On Windows LocalFM's folder is also Velopack's install folder
    // (%LOCALAPPDATA%\<packId>), so only these entries move, never the folder itself.
    private static readonly string[] DataEntries =
        ["library.db", "library.db-wal", "library.db-shm", "library.db-journal", "images", "thumbs", "logs", "cache", "import-staging"];

    /// <summary>Moves LocalFM's data into <paramref name="root"/> (CheeseSolutions.Platform <c>FolderMove</c>: a failure
    /// leaves everything where it was, and the old folder is used for this run). Returns the folder to use.</summary>
    public static string MoveLegacyData(string legacy, string root, out string? note)
    {
        var result = CheeseSolutions.Platform.FolderMove.MoveOnce(legacy, root, DataEntries);
        note = result.Note;
        return result.Folder;
    }
}
