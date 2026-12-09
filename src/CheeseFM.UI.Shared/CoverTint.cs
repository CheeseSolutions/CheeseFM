using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using CheeseFM.App.Visuals;
using CheeseFM.Core;
using CheeseSolutions.Avalonia;
using CheeseSolutions.Theme;

namespace CheeseFM.UI;

/// <summary>
/// Tints the app with a colour from the playing album's cover (a documented dynamic accent, CheeseHub
/// docs/standards/theming.md): the colour replaces the rose accent through <see cref="CheeseTheme.SetAccentOverride"/>,
/// so every accent brush cross-fades to it. It is fitted to the shown variant (<see cref="Fit"/>), and fitted again
/// when the variant changes; a colour that cannot meet the accent's contrast leaves the suite accent.
/// The cover is read off the UI thread at thumbnail size.
/// </summary>
public sealed class CoverTint
{
    private readonly CheeseTheme _theme;
    private string? _coverPath;
    private Rgba? _picked, _applied;
    private PaletteVariant _fittedFor;
    private int _version;

    public CoverTint(CheeseTheme theme)
    {
        _theme = theme;
        _fittedFor = theme.Applied;
        // CheeseTheme switches on the user's choice and on the system's; either way its brushes tick. Re-tint after
        // the frame, not inside it: SetAccentOverride restarts the theme's animation.
        theme.Tick += () =>
        {
            if (theme.Applied != _fittedFor) Dispatcher.UIThread.Post(Apply);
        };
    }

    public bool Enabled { get; private set; } = true;

    public void SetEnabled(bool on)
    {
        Enabled = on;
        _ = UpdateAsync(_coverPath, force: true);
    }

    /// <summary>Call when the playing cover changes (null = no cover).</summary>
    public Task CoverChangedAsync(string? coverPath) => UpdateAsync(coverPath, force: false);

    private async Task UpdateAsync(string? coverPath, bool force)
    {
        if (!force && coverPath == _coverPath) return;
        _coverPath = coverPath;
        var version = ++_version;
        Rgba? picked = null;
        if (Enabled && coverPath is not null)
        {
            picked = await Task.Run(() => Pick(coverPath));
            if (version != _version) return; // a newer cover arrived meanwhile
        }
        _picked = picked;
        Apply();
    }

    private void Apply()
    {
        if (_theme.Applied == _fittedFor && _picked == _applied) return;
        _applied = _picked;
        _fittedFor = _theme.Applied;
        var tint = _picked is { } p ? Fit(p, _fittedFor) : null;
        if (tint != _theme.AccentOverride) _theme.SetAccentOverride(tint);
    }

    /// <summary>
    /// <paramref name="color"/> with its lightness moved (hue and saturation kept) until it reads as text on the
    /// variant's background and surface, and its foreground (dark or white, as CheeseTheme picks) reads on it: the
    /// contrast the suite accents meet (CheeseSolutions.Theme's tests). Null when no lightness does.
    /// </summary>
    public static Rgba? Fit(Rgba color, PaletteVariant variant)
    {
        var palette = Tokens.For(variant);
        var (h, s, l) = CoverPalette.Hsl(color.R / 255.0, color.G / 255.0, color.B / 255.0);
        // Away from the ground: lighter on dark grounds, darker on light ones.
        var step = Contrast.Luminance(palette.Background) < 0.5 ? 0.01 : -0.01;
        for (var light = l; light is >= 0 and <= 1; light += step)
        {
            var (r, g, b) = CoverPalette.FromHsl(h, s, light);
            var c = new Rgba((byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255));
            if (Reads(c, palette)) return c;
        }
        return null;
    }

    private static bool Reads(Rgba c, Palette palette)
    {
        var foreground = Math.Max(Contrast.Ratio(Tokens.Dark.AccentForeground, c), Contrast.Ratio(Tokens.Light.AccentForeground, c));
        return Contrast.Ratio(c, palette.Background) >= Contrast.Text
            && Contrast.Ratio(c, palette.Surface) >= Contrast.Text
            && foreground >= Contrast.Text;
    }

    private static Rgba? Pick(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var fs = File.OpenRead(path);
            using var bmp = Bitmap.DecodeToWidth(fs, 48, BitmapInterpolationMode.MediumQuality);
            var size = bmp.PixelSize;
            var buf = new byte[size.Width * size.Height * 4];
            var handle = GCHandle.Alloc(buf, GCHandleType.Pinned);
            try { bmp.CopyPixels(new PixelRect(size), handle.AddrOfPinnedObject(), buf.Length, size.Width * 4); }
            finally { handle.Free(); }
            if (bmp.Format is not { } f || f == PixelFormats.Bgra8888)
                for (var i = 0; i + 3 < buf.Length; i += 4) (buf[i], buf[i + 2]) = (buf[i + 2], buf[i]);
            return CoverPalette.Accent(buf) is { } p ? new Rgba(p.R, p.G, p.B) : null;
        }
        catch (Exception ex)
        {
            Log.Debug("Theme", $"No colour from {path}: {ex.Message}");
            return null;
        }
    }
}
