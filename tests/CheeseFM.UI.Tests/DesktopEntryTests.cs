using CheeseFM.UI.Updates;

namespace CheeseFM.UI.Tests;

/// <summary>The AppImage's applications-menu entry (ported from CheeseGit).</summary>
public sealed class DesktopEntryTests : IDisposable
{
    private const string FileName = "io.github.CheeseSolutions.CheeseFM.desktop";
    private readonly string _dataHome = Directory.CreateTempSubdirectory("cheesefm-xdg-").FullName;

    [Fact]
    public void Not_an_AppImage_is_not_applicable() =>
        Assert.Equal(DesktopEntryStatus.NotApplicable, DesktopEntry.Check(null, _dataHome));

    [Fact]
    public void Register_makes_it_current_and_a_move_makes_it_stale()
    {
        Assert.Equal(DesktopEntryStatus.Missing, DesktopEntry.Check("/opt/apps/CheeseFM.AppImage", _dataHome));
        DesktopEntry.Register("/opt/apps/CheeseFM.AppImage", _dataHome, [1, 2, 3]);
        Assert.Equal(DesktopEntryStatus.Current, DesktopEntry.Check("/opt/apps/CheeseFM.AppImage", _dataHome));
        Assert.Equal(DesktopEntryStatus.Stale, DesktopEntry.Check("/home/me/CheeseFM.AppImage", _dataHome));

        var text = File.ReadAllText(Path.Combine(_dataHome, "applications", FileName));
        Assert.Contains("Exec=/opt/apps/CheeseFM.AppImage\n", text);
        Assert.Contains("StartupWMClass=io.github.CheeseSolutions.CheeseFM\n", text);
        var icon = Path.Combine(_dataHome, "icons", "hicolor", "512x512", "apps", "io.github.CheeseSolutions.CheeseFM.png");
        Assert.Contains($"Icon={icon}\n", text);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(icon));
    }

    [Theory]
    [InlineData("/opt/CheeseFM.AppImage", "/opt/CheeseFM.AppImage")]
    [InlineData("/home/me/My Apps/CheeseFM.AppImage", "\"/home/me/My Apps/CheeseFM.AppImage\"")]
    [InlineData("/home/me/a$b `c`/x", "\"/home/me/a\\\\$b \\\\`c\\\\`/x\"")]
    [InlineData("/home/me/100%/x", "/home/me/100%%/x")]
    public void Exec_quoting(string program, string expected) => Assert.Equal(expected, DesktopEntry.ExecLine(program));

    [Fact]
    public void A_desktop_file_validator_accepts_the_entry()
    {
        // desktop-file-validate is part of desktop-file-utils; skipped where it is not installed.
        var validator = Environment.GetEnvironmentVariable("PATH")?.Split(':').Select(d => Path.Combine(d, "desktop-file-validate")).FirstOrDefault(File.Exists);
        if (validator is null) return;
        DesktopEntry.Register("/home/me/My Apps/a$b.AppImage", _dataHome, [1]);
        var psi = new System.Diagnostics.ProcessStartInfo(validator, Path.Combine(_dataHome, "applications", FileName)) { RedirectStandardOutput = true, RedirectStandardError = true };
        using var p = System.Diagnostics.Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0 && !output.Contains("error", StringComparison.OrdinalIgnoreCase), output);
    }

    public void Dispose() => Directory.Delete(_dataHome, recursive: true);
}
