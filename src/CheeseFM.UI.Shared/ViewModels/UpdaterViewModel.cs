using CheeseFM.UI.Updates;
using CheeseSolutions.Avalonia.Updates;
using CheeseSolutions.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CheeseFM.UI.ViewModels;

/// <summary>
/// What the updater needs from CheeseFM (MainViewModel; a fake in tests): the suite's <see cref="IUpdateHost"/> plus the
/// library's settings, where the update state lives under CheeseFM's keys (CheeseSolutions.Updater <see cref="KeyValueUpdateState"/>).
/// </summary>
public interface IUpdaterHost : IUpdateHost
{
    string? GetSetting(string key);
    void SetSetting(string key, string value);
}

/// <summary>An AppImage without an applications-menu entry offers one (Sources → Updates).</summary>
public sealed partial class AppMenuViewModel(IUpdaterHost host) : ObservableObject
{
    internal string? AppImagePath { get; set; } = CheeseSolutions.Platform.DesktopEntry.AppImagePath;
    internal string DataHome { get; set; } = CheeseSolutions.Platform.DesktopEntry.DataHome;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAddToMenu), nameof(MenuText))]
    private DesktopEntryStatus _menuStatus = DesktopEntryStatus.NotApplicable;

    public bool CanAddToMenu => MenuStatus is DesktopEntryStatus.Missing or DesktopEntryStatus.Stale;
    public string MenuText => MenuStatus == DesktopEntryStatus.Stale
        ? "The applications menu starts CheeseFM from another place. Point it here?"
        : "This AppImage is not in your applications menu yet.";

    /// <summary>An AppImage without a menu entry says so once; the Updates section keeps the button.</summary>
    public void CheckMenuEntry()
    {
        MenuStatus = CheeseSolutions.Platform.DesktopEntry.Check(AppUpdates.DesktopEntry, AppImagePath, DataHome);
        // An entry an older CheeseFM wrote for this same file is brought up to date without asking.
        if (MenuStatus == DesktopEntryStatus.Outdated && AppImagePath is { } appImage)
        {
            try
            {
                CheeseSolutions.Platform.DesktopEntry.Register(AppUpdates.DesktopEntry, appImage, DataHome, IconPng());
                MenuStatus = CheeseSolutions.Platform.DesktopEntry.Check(AppUpdates.DesktopEntry, appImage, DataHome);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // It still starts this file; the next start tries again.
            }
        }
        if (CanAddToMenu && host.GetSetting("appimage.menuHint") != "1")
        {
            host.SetSetting("appimage.menuHint", "1");
            host.Notify("Add CheeseFM to your applications menu from Sources → Updates.");
        }
    }

    [RelayCommand]
    private void AddToMenu()
    {
        if (AppImagePath is not { } appImage) return;
        try
        {
            CheeseSolutions.Platform.DesktopEntry.Register(AppUpdates.DesktopEntry, appImage, DataHome, IconPng());
            MenuStatus = CheeseSolutions.Platform.DesktopEntry.Check(AppUpdates.DesktopEntry, appImage, DataHome);
            host.Notify("CheeseFM is in your applications menu.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            host.Notify($"Could not add CheeseFM to the menu: {e.Message}");
        }
    }

    private static byte[] IconPng()
    {
        using var icon = CheeseSolutions.Avalonia.AppIcon.Open(CheeseFM.Core.CheeseApp.Name);
        using var bytes = new MemoryStream();
        icon.CopyTo(bytes);
        return bytes.ToArray();
    }

}
