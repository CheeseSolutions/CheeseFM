using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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
    private const string CalmKey = "kinetic.calm";
    private const double OffsetStep = 25, OffsetLimit = 1000;

    private readonly AppHost _host;
    private readonly LyricsViewModel _lyrics;
    private CancellationTokenSource? _cts;
    private (Ulid File, LyricsView? View, TrackFeatures? Features, bool Calm) _built;

    public KineticViewModel(AppHost host, LyricsViewModel lyrics)
    {
        _host = host;
        _lyrics = lyrics;
        _calm = host.History.Get(CalmKey) == "1";
        _offsetMs = double.TryParse(host.History.Get(OffsetKey), CultureInfo.InvariantCulture, out double ms) ? Math.Clamp(ms, -OffsetLimit, OffsetLimit) : 0;
        host.Player.Changed += () => Dispatcher.UIThread.Post(Rebuild);
        host.Kinetic.Ready += _ => Dispatcher.UIThread.Post(Rebuild);
        lyrics.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(LyricsViewModel.View) or nameof(LyricsViewModel.Status)) Rebuild();
        };
    }

    /// <summary>What the stage shows; null when there is no song.</summary>
    [ObservableProperty] private KineticSnapshot? _snapshot;
    /// <summary>The stage is on screen: lyrics are loaded and the track is analysed only while it is.</summary>
    [ObservableProperty] private bool _visible;
    /// <summary>Timing aids on the stage (the D key).</summary>
    [ObservableProperty] private bool _debug;
    /// <summary>Gentler motion: nothing shakes, slams or pulses with the beat.</summary>
    [ObservableProperty] private bool _calm;
    /// <summary>Why the stage shows only the title, when it does ("No timed lyrics for this song").</summary>
    [ObservableProperty] private string? _status;
    /// <summary>The listener's timing correction, in milliseconds: positive shows the lyrics later.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(OffsetText))] private double _offsetMs;

    public string OffsetText => OffsetMs == 0 ? "0 ms" : $"{(OffsetMs > 0 ? "+" : "−")}{Math.Abs(OffsetMs):0} ms";

    /// <summary>Lyrics earlier (they came late) or later (they came early), a small step at a time.</summary>
    [RelayCommand] private void Earlier() => Nudge(-1);
    [RelayCommand] private void Later() => Nudge(1);
    [RelayCommand] private void ResetOffset() => OffsetMs = 0;

    public void Nudge(int steps) => OffsetMs = Math.Clamp(OffsetMs + steps * OffsetStep, -OffsetLimit, OffsetLimit);

    partial void OnOffsetMsChanged(double value) => _ = _host.History.SetAsync(OffsetKey, value.ToString(CultureInfo.InvariantCulture));

    partial void OnCalmChanged(bool value)
    {
        _ = _host.History.SetAsync(CalmKey, value ? "1" : "0");
        Rebuild();
    }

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
            Status = null;
            return;
        }
        var view = _lyrics.View;
        // Timing that runs past the end of the song was made for another version: animating it would put
        // every line in the wrong place.
        bool timed = view is { Synced: true };
        bool otherVersion = timed && track.DurationMs is { } length && Lrclib.RunsPast(view!.Lines, TimeSpan.FromMilliseconds(length));
        // Without lyrics that carry usable times there is nothing to animate but the title: say why.
        Status = otherVersion ? "These lyrics are timed for another version"
            : timed ? null
            : view is not null ? "These lyrics have no timing"
            : _lyrics.Status is { Length: > 0 } ? "No lyrics for this song" : null;

        var features = _host.Kinetic.TryGet(track.FileId);
        bool calm = Calm;
        if (_built == (track.FileId, view, features, calm) && Snapshot is not null) return;

        _built = (track.FileId, view, features, calm);

        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        // The position the engine reports is where the device reads; the sound leaves the speakers a little later.
        double delay = _host.Player.OutputLatency.TotalSeconds;
        _ = Task.Run(() =>
        {
            try
            {
                IReadOnlyList<LyricLine> lines = view is { Synced: true } && !otherVersion ? view.Lines : [];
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

                // For looking at one arrangement: LOCALFM_KINETIC_TEMPLATE=Spine and so on.
                Template? only = Enum.TryParse(Environment.GetEnvironmentVariable("LOCALFM_KINETIC_TEMPLATE"), true, out Template arrangement) && Enum.IsDefined(arrangement) ? arrangement : null;
                // LOCALFM_KINETIC_TWISTS=1: every line gets all the twists it can have.
                bool everyTwist = Environment.GetEnvironmentVariable("LOCALFM_KINETIC_TWISTS") == "1";
                var timeline = Director.Direct(aligned, features, track.Title, track.Artist, seed, style, calm, only, language, everyTwist);
                // A song that keeps naming colours is shown in them rather than in its cover's.
                var snapshot = new KineticSnapshot(track.FileId, timeline, features, delay, palette.Named(timeline.Colours), calm);
                Dispatcher.UIThread.Post(() => { if (!cts.IsCancellationRequested) Snapshot = snapshot; });
            }
            catch (Exception e)
            {
                Log.Warn("Kinetic", $"Could not prepare the lyrics of \"{track.Title}\"", e);
            }
        });
    }
}
