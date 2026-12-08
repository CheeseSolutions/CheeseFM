using Avalonia;

namespace CheeseFM.UI;

internal static class Program
{
    /// <summary>When set, the window renders itself to this PNG after loading and exits (UI checks without screen capture).</summary>
    public static string? SnapshotPath { get; } = Environment.GetEnvironmentVariable("CHEESEFM_SNAPSHOT") is { Length: > 0 } s ? s : null;

    /// <summary>In snapshot mode, which page to show (albums, artists, tracks, playlists, queue, sources, album).</summary>
    public static string? SnapshotPage { get; } = Environment.GetEnvironmentVariable("CHEESEFM_SNAPSHOT_PAGE");

    /// <summary>Folders given with --add-folder; added as sources at startup.</summary>
    public static IReadOnlyList<string> AddFolders { get; private set; } = [];

    /// <summary>--vibe-host, or --vibe-join CODE.</summary>
    public static VibeStart? Vibe { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        // Must run first: Velopack's install, update and uninstall hooks start the app with special arguments and exit here.
        // No apply on startup: the download folder is shared by every copy of the packId, stable and nightly alike, so a
        // pending package of the other channel would be installed over this copy (seen with CheeseGit, 2026-12-08). The
        // app applies its updates itself: Restart now, or When I quit.
        Velopack.VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
        var folders = new List<string>();
        for (var i = 0; i < args.Length - 1; i++)
            if (args[i] == "--add-folder") folders.Add(Path.GetFullPath(args[++i]));
        AddFolders = folders;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--vibe-host") Vibe = new VibeStart(null);
            else if (args[i] == "--vibe-join" && i + 1 < args.Length) Vibe = new VibeStart(args[++i]);
        }
        App.Platform = new DesktopPlatform();
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .With(new X11PlatformOptions { WmClass = CheeseFM.Core.AppInfo.AppId, OverlayPopups = SnapshotPath is not null })
            .LogToTrace();
}
