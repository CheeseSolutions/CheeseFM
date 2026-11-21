using LocalFM.App.Kinetic;
using LocalFM.App.Visuals;
using LocalFM.Core;
using LocalFM.Library;
using LocalFM.Metadata;

namespace LocalFM.UI;

/// <summary>
/// Puts a song's kinetic lyrics together: lyrics, audio features, the look and the cover's colours. Shared by
/// the stage on this computer and the one sent to TVs (<see cref="KineticExport"/>), so both play the same video.
/// </summary>
internal static class KineticPrep
{
    /// <summary>Timing that runs past the end of the song was made for another version: animating it would put
    /// every line in the wrong place.</summary>
    public static bool OtherVersion(TrackInfo track, LyricsView? view) =>
        view is { Synced: true } && track.DurationMs is { } length && Lrclib.RunsPast(view.Lines, TimeSpan.FromMilliseconds(length));

    /// <summary>Why the stage shows only the title, when it does. <paramref name="looked"/>: the lyrics lookup
    /// has finished (so no lyrics means there are none).</summary>
    public static string? Status(TrackInfo track, LyricsView? view, bool looked) =>
        OtherVersion(track, view) ? "These lyrics are timed for another version"
        : view is { Synced: true } ? null
        : view is not null ? "These lyrics have no timing"
        : looked ? "No lyrics for this song" : null;

    /// <summary>The scenes and the stage's colours. Takes milliseconds; call it off the UI thread.</summary>
    public static (Timeline Timeline, StagePalette Palette) Build(AppHost host, TrackInfo track, LyricsView? view, TrackFeatures? features, bool calm)
    {
        IReadOnlyList<LyricLine> lines = view is { Synced: true } && !OtherVersion(track, view) ? view.Lines : [];
        var language = LyricLanguages.For(view?.Data.Language);
        var aligned = WordAligner.Align(lines, features, language, track.Title);
        ulong seed = Director.Seed($"{track.Artist}|{track.Title}");

        // The look: from the genre, the year, how the song sounds and what it is about.
        List<string> genres;
        try { genres = host.Queries.Genres(track); }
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
        return (timeline, palette.Named(timeline.Colours));
    }
}
