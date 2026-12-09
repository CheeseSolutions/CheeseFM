using CheeseFM.Core;
using CheeseFM.Library;
using CheeseFM.Library.Tests;
using CheeseFM.Native;
using CheeseFM.Playback;

namespace CheeseFM.App.Tests;

public class LogTests
{
    /// <summary>A skip or pause in the log must say who asked for it.</summary>
    [Fact]
    public async Task Player_logs_who_paused_and_seeked()
    {
        Assert.SkipUnless(TempLibrary.HaveFfmpeg, "needs the ffmpeg CLI");
        using var lib = new TempLibrary();
        lib.MakeTrack("a.flac", new() { ["title"] = "A", ["artist"] = "X", ["album"] = "Y" }, seconds: 3);
        await lib.ScanAsync();

        var lines = new List<string>();
        var previous = Log.Sink;
        Log.Sink = (level, area, msg, ex) => { lock (lines) lines.Add($"{area}: {msg}"); previous(level, area, msg, ex); };
        try
        {
            using var engine = new PlaybackEngine(OutputMode.Null);
            using var player = new PlayerService(engine, new History(lib.Db), lib.Queries);
            player.PlayTracks(lib.Queries.Tracks(), source: "test-play");
            for (var i = 0; i < 100 && engine.State != PlaybackState.Playing; i++) await Task.Delay(20, TestContext.Current.CancellationToken);
            player.Seek(TimeSpan.FromSeconds(1), "test-seek");
            player.Pause("MPRIS :1.99");
            await Task.Delay(200, TestContext.Current.CancellationToken);

            List<string> mine;
            lock (lines) mine = lines.Where(l => l.StartsWith("Player:", StringComparison.Ordinal)).ToList();
            Assert.Contains(mine, l => l.Contains("Play 1 track(s) from #1 by test-play"));
            Assert.Contains(mine, l => l.Contains("Started ") && l.Contains("a.flac"));
            Assert.Contains(mine, l => l.Contains("Seek to 0:01.0 by test-seek, a.flac at"));
            Assert.Contains(mine, l => l.Contains("Pause by MPRIS :1.99, a.flac at"));
        }
        finally { Log.Sink = previous; }
    }
}
