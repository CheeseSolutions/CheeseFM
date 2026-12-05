using CheeseFM.Core;

namespace CheeseFM.App.Tests;

/// <summary>The one-time move of LocalFM's data folder (before the rename) into CheeseHub/CheeseFM.</summary>
public class AppPathsTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "cheesefm-pathtest-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_base)) Directory.Delete(_base, recursive: true);
    }

    private string Legacy => Path.Combine(_base, AppInfo.Legacy.Name);
    private string Root => Path.Combine(_base, "CheeseHub", "CheeseFM");

    [Fact]
    public void Data_moves_and_the_empty_old_folder_goes()
    {
        Directory.CreateDirectory(Path.Combine(Legacy, "images"));
        File.WriteAllText(Path.Combine(Legacy, "library.db"), "db");
        File.WriteAllText(Path.Combine(Legacy, "images", "a.jpg"), "img");

        string used = AppPaths.MoveLegacyData(Legacy, Root, out var note);

        Assert.Equal(Root, used);
        Assert.Equal("db", File.ReadAllText(Path.Combine(Root, "library.db")));
        Assert.Equal("img", File.ReadAllText(Path.Combine(Root, "images", "a.jpg")));
        Assert.False(Directory.Exists(Legacy));
        Assert.False(Directory.Exists(Root + ".moving"));
        Assert.StartsWith("Moved", note);
    }

    [Fact]
    public void Velopack_install_files_stay_in_the_old_folder()
    {
        Directory.CreateDirectory(Path.Combine(Legacy, "current"));
        File.WriteAllText(Path.Combine(Legacy, "Update.exe"), "");
        File.WriteAllText(Path.Combine(Legacy, "library.db"), "db");

        AppPaths.MoveLegacyData(Legacy, Root, out _);

        Assert.True(File.Exists(Path.Combine(Root, "library.db")));
        Assert.True(File.Exists(Path.Combine(Legacy, "Update.exe")));
        Assert.True(Directory.Exists(Path.Combine(Legacy, "current")));
        Assert.False(Directory.Exists(Path.Combine(Root, "current")));
    }

    [Fact]
    public void Nothing_to_move_uses_the_new_folder()
    {
        string used = AppPaths.MoveLegacyData(Legacy, Root, out var note);

        Assert.Equal(Root, used);
        Assert.Null(note);
    }

    [Fact]
    public void A_failed_move_puts_everything_back_and_keeps_the_old_folder()
    {
        Directory.CreateDirectory(Path.Combine(Legacy, "images"));
        File.WriteAllText(Path.Combine(Legacy, "library.db"), "db");
        // A file where the staging folder must go makes the move fail before anything changes for good.
        Directory.CreateDirectory(Path.GetDirectoryName(Root)!);
        File.WriteAllText(Root + ".moving", "in the way");

        string used = AppPaths.MoveLegacyData(Legacy, Root, out var note);

        Assert.Equal(Legacy, used);
        Assert.True(File.Exists(Path.Combine(Legacy, "library.db")));
        Assert.True(Directory.Exists(Path.Combine(Legacy, "images")));
        Assert.False(Directory.Exists(Root));
        Assert.StartsWith("Could not move", note);
    }
}
