using CheeseSolutions.Theme;

namespace CheeseFM.UI.Tests;

/// <summary>The album tint keeps the suite accent's contrast in every variant (CheeseHub docs/standards/theming.md).</summary>
public sealed class CoverTintTests
{
    public static TheoryData<PaletteVariant> Variants => [PaletteVariant.Dark, PaletteVariant.Light, PaletteVariant.HighContrast];

    // Picked colours as CoverPalette returns them: lively, mid lightness. A yellow, a teal, a blue, a red, a green.
    private static readonly Rgba[] Picked = [Rgba.Parse("#e0c040"), Rgba.Parse("#3fc4b0"), Rgba.Parse("#4a7fe0"), Rgba.Parse("#e05050"), Rgba.Parse("#5cc95c")];

    [Theory]
    [MemberData(nameof(Variants))]
    public void Fitted_tints_read_like_the_suite_accent(PaletteVariant variant)
    {
        var p = Tokens.For(variant);
        foreach (var picked in Picked)
        {
            var tint = CoverTint.Fit(picked, variant);
            Assert.NotNull(tint);
            var c = tint.Value;
            Assert.True(Contrast.Ratio(c, p.Background) >= Contrast.Text, $"{variant} {picked} → {c} on background");
            Assert.True(Contrast.Ratio(c, p.Surface) >= Contrast.Text, $"{variant} {picked} → {c} on surface");
            var foreground = Math.Max(Contrast.Ratio(Tokens.Dark.AccentForeground, c), Contrast.Ratio(Tokens.Light.AccentForeground, c));
            Assert.True(foreground >= Contrast.Text, $"{variant} {picked} → {c} under its foreground");
        }
    }

    [Fact]
    public void A_tint_that_already_reads_is_kept()
    {
        var rose = Tokens.Accent(SuiteAccent.Rose, PaletteVariant.Dark);
        Assert.Equal(rose, CoverTint.Fit(rose, PaletteVariant.Dark));
    }

    [Fact]
    public void Light_grounds_darken_the_tint_and_dark_grounds_lighten_it()
    {
        var picked = Rgba.Parse("#e0c040");
        var light = CoverTint.Fit(picked, PaletteVariant.Light)!.Value;
        var dark = CoverTint.Fit(picked, PaletteVariant.Dark)!.Value;
        Assert.True(Contrast.Luminance(light) < Contrast.Luminance(picked));
        Assert.True(Contrast.Luminance(dark) >= Contrast.Luminance(picked));
    }
}
