using CheeseFM.Core;

namespace CheeseFM.UI.Tests;

/// <summary><see cref="Log"/>'s lines reach the suite log (CheeseSolutions.Platform AppLog) with the area as category.</summary>
public sealed class LogSinkTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cheesefm-logsink-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void Lines_and_exceptions_reach_the_file_above_the_level()
    {
        using (var factory = CheeseSolutions.Platform.AppLog.Create("CheeseFM", _dir,
                   new CheeseSolutions.Platform.AppLogOptions { MinimumLevel = LogSink.ToExtensions(LogLevel.Info) }))
        {
            var sink = new LogSink(factory);
            sink.Write(LogLevel.Info, "Player", "Pause by app, x.m4a at 1:20.0", null);
            sink.Write(LogLevel.Debug, "Player", "too detailed", null);
            sink.Write(LogLevel.Error, "Engine", "Engine loop error", new InvalidOperationException("boom"));
        } // disposing flushes the queue

        var text = string.Concat(Directory.GetFiles(_dir, "cheesefm-*.log").Select(File.ReadAllText));
        Assert.Contains("[INF] Player: Pause by app, x.m4a at 1:20.0", text, StringComparison.Ordinal);
        Assert.Contains("[ERR] Engine: Engine loop error", text, StringComparison.Ordinal);
        Assert.Contains("System.InvalidOperationException: boom", text, StringComparison.Ordinal);
        Assert.DoesNotContain("too detailed", text, StringComparison.Ordinal);
    }
}
