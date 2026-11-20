using LocalFM.Core;
using LocalFM.Library;

namespace LocalFM.App.Kinetic;

/// <summary>
/// Analyses the playing track, then the one after it, for kinetic lyrics. One low-priority thread, and only
/// while <see cref="Enabled"/>: the music always comes first, and people who never open the lyrics visualizer
/// pay nothing. Results are cached on disk per audio content.
/// </summary>
public sealed class KineticAnalysisService : IDisposable
{
    private readonly PlayerService _player;
    private readonly LibraryQueries _queries;
    private readonly FeatureCache _cache;
    private readonly Thread _thread;
    private readonly AutoResetEvent _wake = new(false);
    private readonly Lock _gate = new();
    private readonly List<(Ulid File, TrackFeatures Features)> _ready = [];
    private readonly HashSet<Ulid> _failed = [];
    private CancellationTokenSource? _work;
    private Ulid _working;
    private volatile bool _enabled, _disposed;

    public KineticAnalysisService(PlayerService player, LibraryQueries queries, FeatureCache cache)
    {
        _player = player;
        _queries = queries;
        _cache = cache;
        _player.Changed += OnPlayerChanged;
        _thread = new Thread(Run) { Name = "LocalFM kinetic", IsBackground = true, Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    /// <summary>Raised (on the analysis thread) when a file's features become available.</summary>
    public event Action<Ulid>? Ready;

    public bool Enabled
    {
        get => _enabled;
        set { _enabled = value; if (value) _wake.Set(); }
    }

    /// <summary>The features of a file, if they are in memory.</summary>
    public TrackFeatures? TryGet(Ulid fileId)
    {
        lock (_gate)
        {
            foreach (var (file, features) in _ready) if (file == fileId) return features;
            return null;
        }
    }

    private void OnPlayerChanged()
    {
        if (!_enabled) return;
        var current = _player.Current?.Track.FileId;
        var next = _player.Upcoming?.Track.FileId;
        lock (_gate)
        {
            // Work on a track nobody is about to hear is wasted: drop it.
            if (_work is not null && _working != current && _working != next) _work.Cancel();
        }
        _wake.Set();
    }

    private void Run()
    {
        bool trimmed = false;
        while (!_disposed)
        {
            _wake.WaitOne();
            if (_disposed || !_enabled) continue;
            if (!trimmed) { trimmed = true; _cache.Trim(); }
            while (!_disposed && _enabled && Wanted() is { } track) Analyze(track);
        }
    }

    private TrackInfo? Wanted()
    {
        // While following someone's vibe the files are still arriving over the network: leave them alone.
        if (_player.IsFollowing) return null;
        foreach (var track in (ReadOnlySpan<TrackInfo?>)[_player.Current?.Track, _player.Upcoming?.Track])
        {
            if (track is null) continue;
            lock (_gate) if (_failed.Contains(track.FileId)) continue;
            if (TryGet(track.FileId) is null) return track;
        }
        return null;
    }

    private void Analyze(TrackInfo track)
    {
        var cts = new CancellationTokenSource();
        lock (_gate) { _work = cts; _working = track.FileId; }
        try
        {
            string? hash = null;
            double? bpm = null;
            try { hash = _queries.AudioHash(track.FileId); bpm = _queries.Bpm(track.RecordingId); }
            catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidCastException or FormatException) { }

            var features = hash is null ? null : _cache.TryLoad(hash);
            if (features is null)
            {
                // Let the track get going first: opening and buffering it must not compete with this.
                if (cts.Token.WaitHandle.WaitOne(1000)) return;
                var watch = System.Diagnostics.Stopwatch.StartNew();
                features = TrackAnalyzer.Analyze(track.Path, bpm, cts.Token);
                Log.Info("Kinetic", $"Analysed \"{track.Title}\" in {watch.ElapsedMilliseconds} ms: {features.Bpm:0.0} bpm, beat confidence {features.BeatConfidence:0.00}");
                if (hash is not null) _cache.Save(hash, features);
            }
            lock (_gate)
            {
                _ready.Add((track.FileId, features));
                if (_ready.Count > 4) _ready.RemoveAt(0);
            }
            Ready?.Invoke(track.FileId);
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            // A file that cannot be analysed (gone, unreadable) still plays; the lyrics just stay simpler.
            lock (_gate) _failed.Add(track.FileId);
            Log.Warn("Kinetic", $"Could not analyse \"{track.Title}\"", e);
        }
        finally
        {
            lock (_gate) { if (_work == cts) _work = null; }
            cts.Dispose();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _player.Changed -= OnPlayerChanged;
        lock (_gate) _work?.Cancel();
        _wake.Set();
        _thread.Join(TimeSpan.FromSeconds(3));
    }
}
