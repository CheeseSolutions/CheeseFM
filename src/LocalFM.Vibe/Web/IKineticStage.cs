namespace LocalFM.Vibe.Web;

/// <summary>
/// The kinetic lyrics for TVs and browsers (experimental). The computer does the thinking (lyrics, analysis,
/// the director, the layout with the real fonts) and hands over the song as JSON; the device only draws it.
/// Implemented by the app, which has the fonts and the cover decoding.
/// </summary>
public interface IKineticStage
{
    /// <summary>
    /// The song's stage laid out for a <paramref name="width"/> × <paramref name="height"/> stage, as UTF-8 JSON;
    /// null when there is no such track. While the track is still being analysed the reply says
    /// <c>"pending": true</c> and the device asks again a little later.
    /// </summary>
    Task<byte[]?> StageAsync(string trackId, int width, int height, bool calm, CancellationToken ct);

    /// <summary>Font file <paramref name="index"/> of the stage's typefaces, or null.</summary>
    byte[]? Font(int index);
}
