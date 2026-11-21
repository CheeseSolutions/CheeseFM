using Avalonia;
using Avalonia.Controls;
using Avalonia.Rendering.Composition;
using LocalFM.App;

namespace LocalFM.UI.Controls;

/// <summary>
/// The kinetic lyrics stage (experimental): the song's lyrics as moving type. The drawing itself happens on
/// the render thread (<see cref="KineticRenderer"/>); this control only hands it the song and whether it is
/// on screen. It draws nothing and costs nothing while not <see cref="Active"/>.
/// </summary>
public sealed class KineticLyrics : Control
{
    public static readonly StyledProperty<PlayerService?> SourceProperty = AvaloniaProperty.Register<KineticLyrics, PlayerService?>(nameof(Source));
    public static readonly StyledProperty<bool> ActiveProperty = AvaloniaProperty.Register<KineticLyrics, bool>(nameof(Active));
    public static readonly StyledProperty<KineticSnapshot?> SceneProperty = AvaloniaProperty.Register<KineticLyrics, KineticSnapshot?>(nameof(Scene));
    public static readonly StyledProperty<bool> DebugProperty = AvaloniaProperty.Register<KineticLyrics, bool>(nameof(Debug));
    public static readonly StyledProperty<double> OffsetMsProperty = AvaloniaProperty.Register<KineticLyrics, double>(nameof(OffsetMs));

    private CompositionCustomVisual? _visual;

    public PlayerService? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public bool Active { get => GetValue(ActiveProperty); set => SetValue(ActiveProperty, value); }
    public KineticSnapshot? Scene { get => GetValue(SceneProperty); set => SetValue(SceneProperty, value); }
    /// <summary>Shows the timing aids (beats, loudness, word starts) along the bottom.</summary>
    public bool Debug { get => GetValue(DebugProperty); set => SetValue(DebugProperty, value); }
    /// <summary>The listener's timing correction: positive shows everything later. Takes effect at once.</summary>
    public double OffsetMs { get => GetValue(OffsetMsProperty); set => SetValue(OffsetMsProperty, value); }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Create();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _visual?.SendHandlerMessage(new KineticRenderer.Release());
        ElementComposition.SetElementChildVisual(this, null);
        _visual = null;
    }

    private void Create()
    {
        if (_visual is not null || Source is not { } player) return;
        if (ElementComposition.GetElementVisual(this)?.Compositor is not { } compositor) return;
        // For trying a tier by hand: LOCALFM_KINETIC_QUALITY=Full, Plain or Light. Otherwise the stage decides.
        KineticQuality? forced = Enum.TryParse(Environment.GetEnvironmentVariable("LOCALFM_KINETIC_QUALITY"), true, out KineticQuality tier)
            && Enum.IsDefined(tier) ? tier : null;
        _visual = compositor.CreateCustomVisual(new KineticRenderer(player, KineticFonts.LoadData(), forced));
        ElementComposition.SetElementChildVisual(this, _visual);
        _visual.Size = new Vector(Bounds.Width, Bounds.Height);
        _visual.SendHandlerMessage(new KineticRenderer.Song(Scene));
        SendLook();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty) Create();
        else if (change.Property == BoundsProperty) { if (_visual is not null) _visual.Size = new Vector(Bounds.Width, Bounds.Height); }
        else if (change.Property == SceneProperty) _visual?.SendHandlerMessage(new KineticRenderer.Song(Scene));
        else if (change.Property == ActiveProperty || change.Property == DebugProperty || change.Property == OffsetMsProperty) SendLook();
    }

    private void SendLook() => _visual?.SendHandlerMessage(new KineticRenderer.Look(Active, Debug, OffsetMs / 1000));
}
