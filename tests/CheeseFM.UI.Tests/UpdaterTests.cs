using CheeseFM.UI.Updates;
using CheeseFM.UI.ViewModels;
using CheeseSolutions.Avalonia.Updates;
using CheeseSolutions.Updater;

namespace CheeseFM.UI.Tests;

/// <summary>
/// The suite's update banner (CheeseSolutions.Avalonia) on CheeseFM's settings and hooks, against a fake release source
/// and a fake app: the storage keys, the music around "Restart now", and no restart in a vibe.
/// </summary>
public sealed class UpdaterTests
{
    private sealed class FakeUpdates(UpdateMode mode = UpdateMode.InApp) : IUpdateService
    {
        public UpdateMode Mode => mode;
        public AvailableUpdate? Latest { get; set; } = new("1.2.0", "- New things", "https://example.invalid/1.2.0");
        public Exception? CheckFails { get; set; }
        public Exception? DownloadFails { get; set; }
        public List<string> Calls { get; } = [];

        public Task<AvailableUpdate?> CheckAsync(CancellationToken ct = default)
        {
            Calls.Add("check");
            return CheckFails is { } e ? Task.FromException<AvailableUpdate?>(e) : Task.FromResult(Latest);
        }

        public Task DownloadAsync(AvailableUpdate update, Action<int> progress, CancellationToken ct = default)
        {
            Calls.Add("download " + update.Version);
            return DownloadFails is { } e ? Task.FromException(e) : Task.CompletedTask;
        }

        public Exception? ApplyFails { get; set; }

        public void ApplyAndRestart(AvailableUpdate update)
        {
            if (ApplyFails is { } e) throw e;
            Calls.Add("restart " + update.Version);
        }
        public void ApplyOnExit(AvailableUpdate update) => Calls.Add("on-quit " + update.Version);
    }

    private sealed class FakeHost : IUpdaterHost
    {
        public Dictionary<string, string> Store { get; } = new();
        public List<string> Notices { get; } = [];
        public List<string> Calls { get; } = [];
        public bool IsPlaying { get; set; }
        public bool InVibe { get; set; }

        public string? GetSetting(string key) => Store.GetValueOrDefault(key);
        public void SetSetting(string key, string value) => Store[key] = value;
        public void Notify(string message) => Notices.Add(message);

        public bool CanRestartNow => !InVibe;

        public Task<bool> PrepareRestartAsync()
        {
            Calls.Add("prepare");
            Store[AppUpdates.ResumeKey] = IsPlaying ? "1" : "";
            return Task.FromResult(true);
        }

        public void RestartFailed() => Store[AppUpdates.ResumeKey] = "";

        public Task OpenUrlAsync(string url)
        {
            Calls.Add("open " + url);
            return Task.CompletedTask;
        }
    }

    private static UpdateBannerViewModel Create(FakeHost host, FakeUpdates updates, string version = "1.1.0") =>
        AppUpdates.CreateBanner(host, updates, version);

    [Fact]
    public async Task Startup_check_offers_a_newer_version()
    {
        var vm = Create(new FakeHost(), new FakeUpdates());
        await vm.CheckOnStartAsync();
        Assert.True(vm.ShowBanner);
        Assert.Equal("CheeseFM 1.2.0 is available", vm.BannerText);
        Assert.True(vm.CanRestart);
    }

    [Fact]
    public async Task Startup_check_respects_the_setting_and_the_skipped_version()
    {
        var off = new FakeUpdates();
        var host = new FakeHost();
        host.Store[HostUpdateState.CheckKey] = "0";
        await Create(host, off).CheckOnStartAsync();
        Assert.Empty(off.Calls);

        var skipped = new FakeUpdates();
        var host2 = new FakeHost();
        host2.Store[HostUpdateState.SkippedKey] = "1.2.0";
        var vm = Create(host2, skipped);
        await vm.CheckOnStartAsync();
        Assert.False(vm.ShowBanner);
        await vm.CheckNowCommand.ExecuteAsync(); // asked for: offered anyway
        Assert.True(vm.ShowBanner);
    }

    [Fact]
    public async Task A_failed_startup_check_is_silent_but_a_manual_one_says_why()
    {
        var updates = new FakeUpdates { CheckFails = new HttpRequestException("offline") };
        var host = new FakeHost();
        var vm = Create(host, updates);
        await vm.CheckOnStartAsync();
        Assert.Empty(host.Notices);
        Assert.Null(vm.StatusText);
        await vm.CheckNowCommand.ExecuteAsync();
        Assert.Equal("Could not check for updates: offline", vm.StatusText);

        updates.CheckFails = null;
        updates.Latest = null;
        await vm.CheckNowCommand.ExecuteAsync();
        Assert.Equal("CheeseFM 1.1.0 is up to date.", vm.StatusText);
    }

    [Fact]
    public async Task When_I_quit_downloads_keeps_the_notes_and_hands_over_to_velopack()
    {
        var updates = new FakeUpdates();
        var host = new FakeHost();
        var vm = Create(host, updates);
        await vm.CheckOnStartAsync();
        await vm.WhenIQuitCommand.ExecuteAsync();
        Assert.Equal(["check", "download 1.2.0", "on-quit 1.2.0"], updates.Calls);
        Assert.False(vm.ShowBanner);
        Assert.True(vm.ReadyOnExit);
        Assert.Equal("- New things", host.Store[HostUpdateState.NotesKey]);
        Assert.Equal("1.2.0", host.Store[HostUpdateState.NotesVersionKey]);
        Assert.Empty(host.Calls); // the music plays on
        await vm.CheckNowCommand.ExecuteAsync();
        Assert.False(vm.ShowBanner); // not offered twice
    }

    [Fact]
    public async Task Restart_now_saves_the_music_first_and_asks_to_resume()
    {
        var updates = new FakeUpdates();
        var host = new FakeHost { IsPlaying = true };
        var vm = Create(host, updates);
        await vm.CheckOnStartAsync();
        await vm.RestartNowCommand.ExecuteAsync();
        Assert.Equal(["prepare"], host.Calls);
        Assert.Equal("1", host.Store[AppUpdates.ResumeKey]);
        Assert.Equal("restart 1.2.0", updates.Calls[^1]);
    }

    [Fact]
    public async Task Restart_is_not_offered_in_a_vibe()
    {
        var updates = new FakeUpdates();
        var host = new FakeHost { InVibe = true };
        var vm = Create(host, updates);
        await vm.CheckOnStartAsync();
        Assert.True(vm.ShowBanner);
        Assert.False(vm.CanRestart);
        await vm.RestartNowCommand.ExecuteAsync();
        Assert.DoesNotContain(updates.Calls, c => c.StartsWith("restart", StringComparison.Ordinal));

        host.InVibe = false;
        vm.RestartConditionsChanged();
        Assert.True(vm.CanRestart);
    }

    [Fact]
    public async Task A_failed_download_keeps_the_banner_and_says_why()
    {
        var updates = new FakeUpdates { DownloadFails = new IOException("disk full") };
        var host = new FakeHost();
        var vm = Create(host, updates);
        await vm.CheckOnStartAsync();
        await vm.WhenIQuitCommand.ExecuteAsync();
        Assert.True(vm.ShowBanner);
        Assert.False(vm.IsDownloading);
        Assert.Equal("Could not download the update: disk full", Assert.Single(host.Notices));
        Assert.DoesNotContain(HostUpdateState.NotesVersionKey, host.Store.Keys);
    }

    [Fact]
    public async Task Skip_remembers_the_version_and_dismiss_does_not()
    {
        var host = new FakeHost();
        var vm = Create(host, new FakeUpdates());
        await vm.CheckOnStartAsync();
        vm.DismissCommand.Execute(null);
        Assert.False(vm.ShowBanner);
        Assert.DoesNotContain(HostUpdateState.SkippedKey, host.Store.Keys);
        await vm.CheckOnStartAsync();
        vm.SkipCommand.Execute(null);
        Assert.Equal("1.2.0", host.Store[HostUpdateState.SkippedKey]);
    }

    [Fact]
    public async Task Notice_only_builds_never_download()
    {
        var updates = new FakeUpdates(UpdateMode.NoticeOnly);
        var host = new FakeHost();
        var vm = Create(host, updates);
        await vm.CheckOnStartAsync();
        Assert.True(vm.IsNoticeOnly);
        Assert.False(vm.CanRestart);
        await vm.WhenIQuitCommand.ExecuteAsync();
        await vm.OpenReleasePageCommand.ExecuteAsync();
        Assert.Equal(["check"], updates.Calls);
        Assert.Equal(["open https://example.invalid/1.2.0"], host.Calls);
    }

    [Fact]
    public async Task Uninstalled_copies_never_check()
    {
        var updates = new FakeUpdates(UpdateMode.None);
        var vm = Create(new FakeHost(), updates);
        await vm.CheckOnStartAsync();
        Assert.False(vm.CanCheck);
        Assert.False(vm.CheckNowCommand.CanExecute(null));
        Assert.Empty(updates.Calls);
    }

    [Fact]
    public void Whats_new_shows_once_for_the_installed_version()
    {
        var host = new FakeHost();
        host.Store[HostUpdateState.NotesKey] = "- New things";
        host.Store[HostUpdateState.NotesVersionKey] = "1.2.0";
        var vm = Create(host, new FakeUpdates(), "1.2.0");
        vm.ShowWhatsNewIfUpdated();
        Assert.True(vm.WhatsNewOpen);
        Assert.Equal("- New things", vm.WhatsNew);
        Assert.Equal("What's new in 1.2.0", vm.WhatsNewTitle);

        var again = Create(host, new FakeUpdates(), "1.2.0");
        again.ShowWhatsNewIfUpdated();
        Assert.False(again.WhatsNewOpen);
    }

    [Fact]
    public void Whats_new_waits_for_the_install_and_drops_stale_notes()
    {
        var host = new FakeHost();
        host.Store[HostUpdateState.NotesKey] = "- New things";
        host.Store[HostUpdateState.NotesVersionKey] = "1.2.0";
        Create(host, new FakeUpdates(), "1.1.0").ShowWhatsNewIfUpdated(); // not installed yet (still waiting for the quit)
        Assert.Equal("1.2.0", host.Store[HostUpdateState.NotesVersionKey]);

        var later = Create(host, new FakeUpdates(), "1.3.0"); // 1.2.0 never installed; a later version did
        later.ShowWhatsNewIfUpdated();
        Assert.False(later.WhatsNewOpen);
        Assert.Equal("", host.Store[HostUpdateState.NotesVersionKey]);
    }

    [Fact]
    public async Task A_failed_restart_does_not_resume_the_music_next_time()
    {
        var updates = new FakeUpdates { ApplyFails = new IOException("locked") };
        var host = new FakeHost { IsPlaying = true };
        var vm = Create(host, updates);
        await vm.CheckOnStartAsync();
        await vm.RestartNowCommand.ExecuteAsync();
        Assert.Equal("", host.Store[AppUpdates.ResumeKey]);
        Assert.Equal("Could not install the update: locked", Assert.Single(host.Notices));
    }

    [Theory]
    [InlineData("1280,820,100,60,0", 1280, 820, 100, 60, false)]
    [InlineData("1024.5,700,,,1", 1024.5, 700, null, null, true)]
    public void Window_placement_round_trips(string text, double width, double height, int? x, int? y, bool maximized)
    {
        var p = DesktopShell.ParsePlacement(text)!;
        Assert.Equal((width, height, x, y, maximized), (p.Width, p.Height, p.X, p.Y, p.Maximized));
        Assert.Equal(text, DesktopShell.FormatPlacement(p));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1280,820")]
    [InlineData("wide,820,0,0,0")]
    public void A_broken_window_placement_is_ignored(string? text) => Assert.Null(DesktopShell.ParsePlacement(text));
}
