using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using LocalFM.App;

namespace LocalFM.UI.Controls;

/// <summary>
/// The kinetic lyrics stage (experimental): the song's lyrics as moving type. The drawing itself happens on
/// the render thread (<see cref="KineticRenderer"/>); this control only hands it the song, the colours and
/// whether it is on screen. It draws nothing and costs nothing while not <see cref="Active"/>.
/// </summary>
public sealed class KineticLyrics : Control
{
    public static readonly StyledProperty<PlayerService?> SourceProperty = AvaloniaProperty.Register<KineticLyrics, PlayerService?>(nameof(Source));
    public static readonly StyledProperty<bool> ActiveProperty = AvaloniaProperty.Register<KineticLyrics, bool>(nameof(Active));
    public static readonly StyledProperty<KineticSnapshot?> SceneProperty = AvaloniaProperty.Register<KineticLyrics, KineticSnapshot?>(nameof(Scene));
    public static readonly StyledProperty<IBrush?> AccentBrushProperty = AvaloniaProperty.Register<KineticLyrics, IBrush?>(nameof(AccentBrush));
    public static readonly StyledProperty<bool> DebugProperty = AvaloniaProperty.Register<KineticLyrics, bool>(nameof(Debug));

    private CompositionCustomVisual? _visual;
    private readonly DispatcherTimer _colourTimer;
    private Color _sentAccent;

    public KineticLyrics()
    {
        // The accent brush changes colour in place (it follows the album cover), which raises no property
        // change here: look at it now and then while on stage.
        _colourTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Background, (_, _) =>
        {
            if (Accent() != _sentAccent) SendLook();
        });
    }

    public PlayerService? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public bool Active { get => GetValue(ActiveProperty); set => SetValue(ActiveProperty, value); }
    public KineticSnapshot? Scene { get => GetValue(SceneProperty); set => SetValue(SceneProperty, value); }
    public IBrush? AccentBrush { get => GetValue(AccentBrushProperty); set => SetValue(AccentBrushProperty, value); }
    /// <summary>Shows the timing aids (beats, loudness, word starts) along the bottom.</summary>
    public bool Debug { get => GetValue(DebugProperty); set => SetValue(DebugProperty, value); }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Create();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _colourTimer.Stop();
        _visual?.SendHandlerMessage(new KineticRenderer.Release());
        ElementComposition.SetElementChildVisual(this, null);
        _visual = null;
    }

    private void Create()
    {
        if (_visual is not null || Source is not { } player) return;
        if (ElementComposition.GetElementVisual(this)?.Compositor is not { } compositor) return;
        _visual = compositor.CreateCustomVisual(new KineticRenderer(player, KineticFonts.LoadData()));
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
        else if (change.Property == ActiveProperty || change.Property == DebugProperty || change.Property == AccentBrushProperty) SendLook();
    }

    private Color Accent() => (AccentBrush as ISolidColorBrush)?.Color ?? Color.Parse("#E0567A");

    private void SendLook()
    {
        if (_visual is null) return;
        _sentAccent = Accent();
        _visual.SendHandlerMessage(new KineticRenderer.Look(Active, _sentAccent, Debug));
        if (Active) _colourTimer.Start(); else _colourTimer.Stop();
    }
}
