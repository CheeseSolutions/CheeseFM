namespace CheeseFM.UI.Updates;

/// <summary>How the desktop app updates: Velopack in the app, or a notice for distro packages (<c>-p:CheeseUpdater=false</c>).</summary>
public static class DesktopUpdates
{
    public static IUpdateService Create(bool? nightlyBuilds) => CheeseUpdates.Create(AppUpdates.Options, nightlyBuilds);
}
