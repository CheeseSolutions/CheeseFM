using CheeseFM.UI.Updates;
using CheeseSolutions.Platform;

namespace CheeseFM.UI.Tests;

/// <summary>CheeseFM's AppImage menu entry (CheeseSolutions.Platform DesktopEntry tests the mechanics).</summary>
public sealed class DesktopEntryTests : IDisposable
{
    private const string FileName = "io.github.CheeseSolutions.CheeseFM.desktop";
    private readonly string _dataHome = Directory.CreateTempSubdirectory("cheesefm-xdg-").FullName;

    [Fact]
    public void Register_writes_the_entry_named_after_the_app_id()
    {
        var info = AppUpdates.DesktopEntry;
        Assert.Equal(DesktopEntryStatus.Missing, DesktopEntry.Check(info, "/opt/apps/CheeseFM.AppImage", _dataHome));
        DesktopEntry.Register(info, "/opt/apps/CheeseFM.AppImage", _dataHome, [1, 2, 3]);
        Assert.Equal(DesktopEntryStatus.Current, DesktopEntry.Check(info, "/opt/apps/CheeseFM.AppImage", _dataHome));
        Assert.Equal(DesktopEntryStatus.Stale, DesktopEntry.Check(info, "/home/me/CheeseFM.AppImage", _dataHome));

        var text = File.ReadAllText(Path.Combine(_dataHome, "applications", FileName));
        Assert.Contains("Name=CheeseFM\n", text, StringComparison.Ordinal);
        Assert.Contains("Exec=/opt/apps/CheeseFM.AppImage", text, StringComparison.Ordinal);
        Assert.Contains("StartupWMClass=io.github.CheeseSolutions.CheeseFM\n", text, StringComparison.Ordinal);
        Assert.Contains("Categories=AudioVideo;Audio;Player;\n", text, StringComparison.Ordinal);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(_dataHome, "icons", "hicolor", "512x512", "apps", "io.github.CheeseSolutions.CheeseFM.png")));
    }

    public void Dispose() => Directory.Delete(_dataHome, recursive: true);
}
