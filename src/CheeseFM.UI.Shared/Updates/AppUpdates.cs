using CheeseFM.Core;
using CheeseSolutions.Avalonia.Updates;
using CheeseSolutions.Platform;

namespace CheeseFM.UI.Updates;

/// <summary>CheeseFM's names for the suite updater (CheeseSolutions.Updater; docs/release.md).</summary>
public static class AppUpdates
{
    public static UpdaterOptions Options { get; } = new(CheeseApp.Name, CheeseApp.Repository, CheeseApp.Version);

    /// <summary>Set by "Restart now": the next start resumes playback (AppHost.Start).</summary>
    public const string ResumeKey = "update.resume";

    /// <summary>
    /// The update banner, Sources → Updates and What's new: the suite's <see cref="UpdateBannerViewModel"/>
    /// (CheeseSolutions.Avalonia, ADR 0018) on CheeseFM's settings. "Restart now" is withheld while a vibe runs, and
    /// restarting pauses, saves the queue and resumes after the update (MainViewModel's host).
    /// </summary>
    public static UpdateBannerViewModel CreateBanner(ViewModels.IUpdaterHost host, IUpdateService service, string currentVersion) =>
        new(Options with { CurrentVersion = currentVersion }, new UpdateFlow(service, new KeyValueUpdateState(host.GetSetting, host.SetSetting), currentVersion), host);

    /// <summary>
    /// The AppImage's launcher entry, named after the app id (which MPRIS' DesktopEntry and the window class also use).
    /// The entry and icon LocalFM registered under its old app id are removed when it is written.
    /// </summary>
    public static DesktopEntryInfo DesktopEntry { get; } = new(
        CheeseApp.Id,
        CheeseApp.Id + ".desktop",
        CheeseApp.Name,
        "Music player",
        "Play your own music, with everything there is to know about it",
        "AudioVideo;Audio;Player;",
        "music;player;library;lyrics;")
    {
        FormerAppIds = [AppInfo.Legacy.AppId],
        ExecArguments = "", // CheeseFM opens no files from the menu
    };
}

/// <summary>Snapshot runs (<c>CHEESEFM_SNAPSHOT_UPDATE</c>): a canned update, no network (CheeseSolutions.Updater).</summary>
internal static class SnapshotUpdateService
{
    public const string SnapshotNotes = "## Highlights\n\n- **Vibe together**: listen with friends, in sync, each with their own volume.\n"
        + "- CheeseFM now **updates itself**: *When I quit* or *Restart now*.\n\n### Fixes\n\n- Leaving a vibe no longer freezes the app.\n\n"
        + "See [the release page](https://github.com/CheeseSolutions/CheeseFM/releases) for details.";

    /// <param name="stallDownload">The "downloading" snapshot: the download stops at 42 %.</param>
    public static CannedUpdateService Create(UpdateMode mode, bool stallDownload) =>
        new(mode, new AvailableUpdate("0.2.0", SnapshotNotes, AppUpdates.Options.ReleasesPage)) { StallDownloadAt = stallDownload ? 42 : null };
}
