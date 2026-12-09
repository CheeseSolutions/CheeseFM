using System.Diagnostics.CodeAnalysis;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using CheeseFM.Core;
using CheeseFM.UI.Updates;
using CheeseFM.UI.ViewModels;
using CheeseFM.UI.Views;

namespace CheeseFM.UI;

/// <summary>Linux, Windows and macOS: our own window, tray, miniplayer, MPRIS and Velopack.</summary>
[SuppressMessage("Design", "CA1001", Justification = "Shutdown disposes both when the desktop lifetime exits.")]
public sealed class DesktopPlatform : IAppPlatform
{
    private AppHost? _host;
    private DesktopShell? _shell;

    public PlatformCapabilities Capabilities => PlatformCapabilities.Desktop;

    public IUpdateService CreateUpdateService(bool? nightlyBuilds) => DesktopUpdates.Create(nightlyBuilds);

    public Task<string?> LocalPathAsync(IStorageItem item) => Task.FromResult(item.TryGetLocalPath());

    public void Launch(App app, IApplicationLifetime? lifetime)
    {
        if (lifetime is not IClassicDesktopStyleApplicationLifetime desktop) return;
        _host = new AppHost(Capabilities);
        var vm = new MainViewModel(_host);
        var main = new MainWindow { DataContext = vm };
        desktop.MainWindow = main;
        _shell = new DesktopShell(desktop, _host, vm, main);
        desktop.ShutdownRequested += (_, _) => Shutdown();
        desktop.Exit += (_, _) => Shutdown();
        _host.Start(Program.AddFolders, Program.Vibe);
        vm.Start();
    }

    private void Shutdown()
    {
        Interlocked.Exchange(ref _shell, null)?.Dispose();
        Interlocked.Exchange(ref _host, null)?.Dispose();
    }
}
