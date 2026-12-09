using System.Collections.Concurrent;
using CheeseFM.Core;
using MelLogLevel = Microsoft.Extensions.Logging.LogLevel;

namespace CheeseFM.UI;

/// <summary>
/// Carries <see cref="Log"/>'s lines into the suite log (Microsoft.Extensions.Logging, Serilog's rolling files): the area
/// becomes the category. Writing only queues the line; the file I/O happens on a background thread.
/// </summary>
internal sealed class LogSink(Microsoft.Extensions.Logging.ILoggerFactory factory)
{
    private readonly ConcurrentDictionary<string, Microsoft.Extensions.Logging.ILogger> _loggers = new(StringComparer.Ordinal);

    public void Write(LogLevel level, string area, string message, Exception? ex)
    {
        var log = _loggers.GetOrAdd(area, factory.CreateLogger);
        var mel = ToExtensions(level);
        if (log.IsEnabled(mel)) log.Log(mel, default, message, ex, static (text, _) => text);
    }

    public static MelLogLevel ToExtensions(LogLevel level) => level switch
    {
        LogLevel.Debug => MelLogLevel.Debug,
        LogLevel.Warning => MelLogLevel.Warning,
        LogLevel.Error => MelLogLevel.Error,
        _ => MelLogLevel.Information,
    };

    /// <summary>The line on stderr, for runs from a terminal.</summary>
    public static void Echo(LogLevel level, string area, string message, Exception? ex) =>
        Console.Error.WriteLine($"{DateTime.Now:HH:mm:ss.fff} [{level}] {area}: {message}{(ex is null ? "" : " — " + ex)}");
}
