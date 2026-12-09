using CheeseFM.Core;
using CheeseSolutions.Platform;

namespace CheeseFM.UI.Updates;

/// <summary>CheeseFM's names for the suite updater (CheeseSolutions.Updater; docs/release.md).</summary>
public static class AppUpdates
{
    public static UpdaterOptions Options { get; } = new("CheeseFM", "CheeseSolutions/CheeseFM", AppInfo.Version);

    /// <summary>
    /// The AppImage's launcher entry, named after the app id (which MPRIS' DesktopEntry and the window class also use).
    /// The entry and icon LocalFM registered under its old app id are removed when it is written.
    /// </summary>
    public static DesktopEntryInfo DesktopEntry { get; } = new(
        AppInfo.AppId,
        AppInfo.AppId + ".desktop",
        "CheeseFM",
        "Music player",
        "Play your own music, with everything there is to know about it",
        "AudioVideo;Audio;Player;",
        "music;player;library;lyrics;")
    {
        FormerAppIds = [AppInfo.Legacy.AppId],
        ExecArguments = "", // CheeseFM opens no files from the menu
    };
}

/// <summary>Snapshot runs (<c>CHEESEFM_SNAPSHOT_UPDATE</c>): a canned update, no network.</summary>
internal sealed class SnapshotUpdateService(UpdateMode mode) : IUpdateService
{
    public const string SnapshotNotes = "## Highlights\n\n- **Vibe together**: listen with friends, in sync, each with their own volume.\n"
        + "- CheeseFM now **updates itself**: *When I quit* or *Restart now*.\n\n### Fixes\n\n- Leaving a vibe no longer freezes the app.\n\n"
        + "See [the release page](https://github.com/CheeseSolutions/CheeseFM/releases) for details.";

    public UpdateMode Mode => mode;

    public Task<AvailableUpdate?> CheckAsync(CancellationToken ct = default) =>
        Task.FromResult<AvailableUpdate?>(new AvailableUpdate("0.2.0", SnapshotNotes, AppUpdates.Options.ReleasesPage));

    public Task DownloadAsync(AvailableUpdate update, Action<int> progress, CancellationToken ct = default) => Task.CompletedTask;

    public void ApplyAndRestart(AvailableUpdate update) { }

    public void ApplyOnExit(AvailableUpdate update) { }
}

/// <summary>The updater's state in the library's settings (<see cref="ViewModels.IUpdaterHost"/>), under the keys it always had.</summary>
internal sealed class HostUpdateState(ViewModels.IUpdaterHost host) : IUpdateState
{
    public const string CheckKey = "update.check";
    public const string SkippedKey = "update.skipped";
    public const string NotesKey = "update.notes";
    public const string NotesVersionKey = "update.notesVersion";
    public const string NightlyKey = "update.nightly";

    public bool CheckForUpdates
    {
        get => host.GetSetting(CheckKey) != "0";
        set => host.SetSetting(CheckKey, value ? "1" : "0");
    }

    public string? SkippedVersion
    {
        get => Value(SkippedKey);
        set => host.SetSetting(SkippedKey, value ?? "");
    }

    public string? PendingNotes
    {
        get => Value(NotesKey);
        set => host.SetSetting(NotesKey, value ?? "");
    }

    public string? PendingNotesVersion
    {
        get => Value(NotesVersionKey);
        set => host.SetSetting(NotesVersionKey, value ?? "");
    }

    public bool? NightlyBuilds
    {
        get => ParseNightly(host.GetSetting(NightlyKey));
        set => host.SetSetting(NightlyKey, value switch { true => "1", false => "0", null => "" });
    }

    public static bool? ParseNightly(string? value) => value switch { "1" => true, "0" => false, _ => null };

    /// <summary>The settings writer runs in order and on its own; an update restart waits for it (PrepareRestartAsync).</summary>
    public void Save() { }

    private string? Value(string key) => host.GetSetting(key) is { Length: > 0 } v ? v : null;
}
