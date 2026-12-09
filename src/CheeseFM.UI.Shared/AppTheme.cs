using Avalonia;
using Avalonia.Media;
using CheeseSolutions.Avalonia;
using CheeseSolutions.Theme;

namespace CheeseFM.UI;

/// <summary>
/// CheeseFM's colours: the suite palette (CheeseSolutions.Avalonia, rose accent; CheeseHub ADR 0017) and two app
/// colours for things drawn over cover art. Every colour in the app comes from here; brushes are the theme's live
/// ones, so they follow a switch. Controls that draw themselves call <see cref="Follow"/> to redraw on one.
/// The album tint (<see cref="CoverTint"/>) replaces the accent through <see cref="CheeseTheme.SetAccentOverride"/>.
/// </summary>
public static class AppTheme
{
    /// <summary>The saved choice (System, Light, Dark, High contrast) in the history store.</summary>
    public const string ChoiceKey = "ui.theme";

    /// <summary>Text and icons over cover art: light in every variant, as the art is the same in every variant.</summary>
    public const string OnCover = "OnCover";

    /// <summary>The dark pill behind <see cref="OnCover"/> text on a cover.</summary>
    public const string CoverBadge = "CoverBadge";

    /// <summary>
    /// Filled controls and tags (pill buttons, text boxes, drop-downs, chips): one step up from the page in dark
    /// themes; in Light, where raised is white like the page, the surface grey. Outlined with Border where they sit on
    /// cards.
    /// </summary>
    public const string Fill = "Fill";

    private static readonly IReadOnlyDictionary<string, VariantColor> AppColors = new Dictionary<string, VariantColor>
    {
        [Fill] = new(Tokens.Dark.Raised, Tokens.Light.Surface, Tokens.HighContrast.Raised),
        [OnCover] = new(Tokens.Dark.Text),
        [CoverBadge] = new(Tokens.Dark.Background.WithAlpha(0.72)),
    };

    private static CheeseTheme? _current;

    /// <summary>The theme; created by <see cref="Start"/> before any view.</summary>
    public static CheeseTheme Current => _current ?? throw new InvalidOperationException("AppTheme.Start has not run");

    /// <summary>Creates the theme once per process (the Android head can launch again with the same application).</summary>
    public static CheeseTheme Start(Application app, string? choice)
    {
        if (_current is not null) return _current;
        var theme = _current = new CheeseTheme(app, SuiteAccent.Rose, choice, AppColors);
        // Fluent's accent shades (slider hover, focus) follow the accent through a switch or a tint.
        theme.Tick += () => ApplyFluentAccent(theme.Color(ThemeKeys.Accent));
        ApplyFluentAccent(theme.Color(ThemeKeys.Accent));
        return theme;
    }

    /// <summary>The live brush for a <see cref="ThemeKeys"/> key or a CheeseFM colour.</summary>
    public static IBrush Brush(string key) => Current.Brush(key);

    /// <summary>The current colour of a key.</summary>
    public static Color Color(string key) => Current.Color(key);

    /// <summary>Calls <paramref name="redraw"/> (default: InvalidateVisual) on every theme change frame while <paramref name="visual"/> is shown.</summary>
    public static void Follow(Visual visual, Action? redraw = null)
    {
        redraw ??= visual.InvalidateVisual;
        void OnTick() => redraw();
        visual.AttachedToVisualTree += (_, _) => Current.Tick += OnTick;
        visual.DetachedFromVisualTree += (_, _) => Current.Tick -= OnTick;
    }

    private static Color? _fluentAccent;

    /// <summary>Fluent controls (sliders, toggles, focus rings) use these keys; CheeseTheme sets only SystemAccentColor.</summary>
    private static void ApplyFluentAccent(Color c)
    {
        if (_fluentAccent == c) return;
        _fluentAccent = c;
        var res = Application.Current!.Resources;
        var (h, s, l) = CheeseFM.App.Visuals.CoverPalette.Hsl(c.R / 255.0, c.G / 255.0, c.B / 255.0);
        Color Shade(double dl)
        {
            var (r, g, b) = CheeseFM.App.Visuals.CoverPalette.FromHsl(h, s, Math.Clamp(l + dl, 0, 1));
            return Avalonia.Media.Color.FromRgb((byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255));
        }
        res["SystemAccentColorLight1"] = Shade(0.06);
        res["SystemAccentColorLight2"] = Shade(0.12);
        res["SystemAccentColorLight3"] = Shade(0.18);
        res["SystemAccentColorDark1"] = Shade(-0.06);
        res["SystemAccentColorDark2"] = Shade(-0.12);
        res["SystemAccentColorDark3"] = Shade(-0.18);
    }
}
