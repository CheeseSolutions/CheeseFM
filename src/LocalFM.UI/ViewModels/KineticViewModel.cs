using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using LocalFM.App.Kinetic;
using LocalFM.App.Visuals;
using LocalFM.Core;
using LocalFM.Metadata;
using LocalFM.UI.Controls;

namespace LocalFM.UI.ViewModels;

/// <summary>
/// Prepares the kinetic lyrics of the playing song: puts lyrics, audio analysis and the director together off
/// the UI thread and hands the stage a finished <see cref="KineticSnapshot"/>. Does nothing while the stage
/// is not on screen.
/// </summary>
public sealed partial class KineticViewModel : ObservableObject
{
    /// <summary>The listener's own timing correction in milliseconds (positive: lyrics later), for outputs
    /// that do not report their delay, such as Bluetooth.</summary>
    public const string OffsetKey = "kinetic.offsetMs";

    private readonly AppHost _host;
    private readonly LyricsViewModel _lyrics;
    private CancellationTokenSource? _cts;
    private (Ulid File, LyricsView? View, TrackFeatures? Features) _built;

    public KineticViewModel(AppHost host, LyricsViewModel lyrics)
    {
        _host = host;
        _lyrics = lyrics;
        host.Player.Changed += () => Dispatcher.UIThread.Post(Rebuild);
        host.Kinetic.Ready += _ => Dispatcher.UIThread.Post(Rebuild);
        lyrics.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(LyricsViewModel.View)) Rebuild(); };
    }

    /// <summary>What the stage shows; null when there is no song.</summary>
    [ObservableProperty] private KineticSnapshot? _snapshot;
    /// <summary>The stage is on screen: lyrics are loaded and the track is analysed only while it is.</summary>
    [ObservableProperty] private bool _visible;
    /// <summary>Timing aids on the stage (the D key).</summary>
    [ObservableProperty] private bool _debug;

    partial void OnVisibleChanged(bool value)
    {
        _host.Kinetic.Enabled = value;
        _lyrics.KineticVisible = value;
        if (value) Rebuild();
    }

    private void Rebuild()
    {
        if (!Visible) return;
        if (_host.Player.Current?.Track is not { } track)
        {
            _cts?.Cancel();
            _built = default;
            Snapshot = null;
            return;
        }
        var view = _lyrics.View;
        var features = _host.Kinetic.TryGet(track.FileId);
        if (_built == (track.FileId, view, features) && Snapshot is not null) return;
        _built = (track.FileId, view, features);

        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        double correction = double.TryParse(_host.History.Get(OffsetKey), CultureInfo.InvariantCulture, out double ms) ? ms / 1000 : 0;
        // The position the engine reports is where the device reads; the sound leaves the speakers a little later.
        double delay = _host.Player.OutputLatency.TotalSeconds + correction;
        _ = Task.Run(() =>
        {
            try
            {
                IReadOnlyList<LyricLine> lines = view is { Synced: true } ? view.Lines : [];
                var language = LyricLanguages.For(view?.Data.Language);
                var aligned = WordAligner.Align(lines, features, language, track.Title);
                ulong seed = Director.Seed($"{track.Artist}|{track.Title}");

                // The look: from the genre, the year, how the song sounds and what it is about.
                List<string> genres;
                try { genres = _host.Queries.Genres(track); }
                catch (Microsoft.Data.Sqlite.SqliteException) { genres = []; }
                int? year = track.Date is { Length: >= 4 } date && int.TryParse(date.AsSpan(0, 4), out int y) ? y : null;
                var style = StyleResolver.Resolve(new StyleInputs(genres, year, features, StyleResolver.Moods(aligned, language), seed));
                // For trying a look by hand: LOCALFM_KINETIC_STYLE=Terminal and so on.
                if (Environment.GetEnvironmentVariable("LOCALFM_KINETIC_STYLE") is { Length: > 0 } forced
                    && StylePack.All.FirstOrDefault(p => p.Name.Equals(forced, StringComparison.OrdinalIgnoreCase)) is { } wanted)
                    style = wanted;
                var palette = track.CoverPath is { } cover && AccentTheme.CoverPixels(cover) is { } pixels
                    ? CoverPalette.Palette(pixels) : StagePalette.Default;

                var timeline = Director.Direct(aligned, features, track.Title, track.Artist, seed, style);
                var snapshot = new KineticSnapshot(track.FileId, timeline, features, delay, palette);
                Dispatcher.UIThread.Post(() => { if (!cts.IsCancellationRequested) Snapshot = snapshot; });
            }
            catch (Exception e)
            {
                Log.Warn("Kinetic", $"Could not prepare the lyrics of \"{track.Title}\"", e);
            }
        });
    }
}
