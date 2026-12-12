using CheeseSolutions.Avalonia.Updates;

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
