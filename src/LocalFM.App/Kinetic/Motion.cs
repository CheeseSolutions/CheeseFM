namespace LocalFM.App.Kinetic;

/// <summary>
/// How a word looks at one moment, relative to where it rests: moved by (Dx, Dy) pixels, scaled and turned
/// about its centre. <see cref="Lit"/> runs from 0 (not sung yet) to 1 (sung). <see cref="Reveal"/> is how much
/// of the word is typed out so far (1 = all of it); <see cref="Fold"/> how many degrees it is still tipped
/// back about its top edge (0 = flat on the stage).
/// </summary>
public readonly record struct WordPose(float Dx, float Dy, float Scale, float Rotation, float Alpha, float Lit, float Reveal = 1, float Fold = 0);

/// <summary>What a scene's arriving or leaving does to the whole stage: turned (degrees), scaled, squashed
/// vertically (1 = not), moved sideways (a fraction of the stage's width) and faded.</summary>
public readonly record struct TransitionPose(float Rotation, float Scale, float Squash, float Dx, float Alpha);

/// <summary>Where the camera is: how far it has zoomed, and how far the stage is moved sideways as a fraction
/// of its width.</summary>
public readonly record struct CameraPose(float Scale, float Dx);

/// <summary>
/// The motion of every word as a function of time alone: nothing is remembered between frames, so seeking,
/// pausing and jumping around all just work.
/// </summary>
public static class Motion
{
    /// <summary>How long a scene takes to leave.</summary>
    public const double Exit = 0.2;
    /// <summary>The most the stage may shake, in pixels at a 1000-pixel-wide stage. Kept small on purpose.</summary>
    public const float MaxShake = 7;

    public static float OutCubic(double x) { x = 1 - Math.Clamp(x, 0, 1); return (float)(1 - x * x * x); }
    public static float OutExpo(double x) => x >= 1 ? 1 : x <= 0 ? 0 : (float)(1 - Math.Pow(2, -10 * x));
    /// <summary>Overshoots a little before settling.</summary>
    public static float OutBack(double x)
    {
        x = Math.Clamp(x, 0, 1) - 1;
        const double s = 1.70158;
        return (float)(1 + x * x * ((s + 1) * x + s));
    }
    public static float Smooth(double x) { x = Math.Clamp(x, 0, 1); return (float)(x * x * (3 - 2 * x)); }

    /// <summary>How far along an entrance is (0 = not begun, 1 = arrived; may overshoot), in the song's manner.</summary>
    private static float Ease(MotionStyle style, double x) => style switch
    {
        MotionStyle.Smooth => Smooth(x),
        MotionStyle.Bounce => OutBack(x),
        MotionStyle.Mechanical => x > 0 ? 1 : 0,
        _ => OutExpo(x),
    };

    /// <summary>How long an entrance takes. A word whose time is exact arrives fast so its peak lands on the
    /// time; one whose time is a guess takes longer and so never looks wrong.</summary>
    private static double Length(MotionStyle style, bool timed) => style switch
    {
        MotionStyle.Smooth => timed ? 0.26 : 0.46,
        MotionStyle.Bounce => timed ? 0.22 : 0.38,
        MotionStyle.Mechanical => 0.06,
        _ => timed ? 0.14 : 0.32,
    };

    /// <summary>
    /// The pose of word <paramref name="index"/> at <paramref name="t"/> seconds. <paramref name="pulse"/> is the
    /// beat (1 on it, fading to 0 before the next).
    /// </summary>
    public static WordPose Pose(Scene scene, int index, in Placement place, double t, float pulse)
    {
        var cue = scene.Words[index];
        if (place.Behind) return Echo(scene, cue, t);
        if (place.Aside) return Swim(scene, cue, index, place, t);
        var style = scene.Motion;
        // Calm: the beat moves nothing, and what would slam in from far arrives from nearby.
        if (scene.Calm) pulse = 0;
        float far = scene.Calm ? 0.3f : 1;
        double length = Length(style, cue.Timed);
        double begin = cue.Start - length * 0.6;
        double enter = (t - begin) / length;
        float leave = Smooth((scene.End - t) / Exit);
        float lit = Smooth((t - cue.Start) / 0.1 + 0.5);
        float dx = 0, dy = 0, scale = 1, rotation = 0, alpha, reveal = 1, fold = 0;
        // Things in the song's manner: position and size follow "eased", opacity never overshoots.
        float eased = Ease(style, enter), shown = style == MotionStyle.Mechanical ? eased : OutCubic(enter * 1.4);

        switch (scene.Template)
        {
            case Template.Punch:
            {
                // Only the word being sung is on stage.
                double until = index + 1 < scene.Words.Length ? scene.Words[index + 1].Start - length * 0.6 : scene.End;
                if (enter <= 0 || t >= until + 0.06) return default;
                alpha = Math.Min(1, (float)enter * 3) * Smooth((until + 0.06 - t) / 0.06);
                scale = 1 + 0.45f * far * (1 - eased);
                rotation = (Director.Unit(scene.Seed, index) - 0.5f) * 5 * far * (1 - OutCubic(enter * 0.5));
                break;
            }
            case Template.Cascade:
                alpha = shown;
                // A short slide: a longer one would cross the word before it.
                dx = -(1 - eased) * place.Size * 0.45f;
                break;
            case Template.Contrast:
                alpha = shown;
                if (place.Big) scale = 0.7f + 0.3f * (style == MotionStyle.Mechanical ? 1 : OutBack(enter));
                else dy = (1 - eased) * place.Size * 0.5f;
                break;
            case Template.Tilt:
                // Slams down from above the page.
                alpha = Math.Min(1, shown * 2);
                scale = 1 + 0.7f * far * (1 - eased);
                rotation = (Director.Unit(scene.Seed, 50 + index) - 0.5f) * 14 * far * (1 - eased);
                break;
            case Template.Typewriter:
            {
                // Typed across the time the word is sung, but never slower than a typist.
                double typing = Math.Clamp((cue.End - cue.Start) * 0.7, 0.05, 0.045 * cue.Text.Length + 0.05);
                reveal = (float)Math.Clamp((t - (cue.Start - typing * 0.5)) / typing, 0, 1);
                if (reveal <= 0) return default;
                // Whole letters at a time.
                reveal = MathF.Ceiling(reveal * cue.Text.Length) / cue.Text.Length;
                alpha = 1;
                break;
            }
            case Template.Split:
                alpha = shown;
                // The upper row comes down, the lower row comes up; both drift in from the right, where no
                // word is standing yet.
                dy = (place.Row == 0 ? -1 : 1) * (1 - eased) * place.Size * 0.9f * far;
                dx = (1 - eased) * place.Size * 0.3f;
                break;
            case Template.Fold:
                alpha = Math.Min(1, shown * 1.6f);
                fold = 88 * (1 - eased);
                break;
            case Template.Spine:
                alpha = shown;
                // The word on its side rises along its own length; the block settles as a poster does.
                dy = (1 - eased) * place.Size * (place.Rotation != 0 ? 0.6f * far : 0.38f);
                break;
            case Template.Pillars:
                alpha = shown;
                dy = (1 - eased) * place.Size * 0.5f * far;
                break;
            case Template.Title:
                alpha = Smooth((t - cue.Start) / 0.9);
                dy = (1 - OutCubic((t - cue.Start) / 1.2)) * place.Size * 0.12f;
                lit = 1;
                break;
            case Template.Ambient:
            {
                // Barely there: fades in and out slowly, drifts, swells with the beat.
                double along = t - scene.Start;
                alpha = 0.16f * Smooth(along / 1.5) * Smooth((scene.End - t) / 1.5);
                dy = (float)Math.Sin(along * 0.5 + index) * place.Size * 0.03f;
                dx = (float)(along - (scene.End - scene.Start) / 2) * place.Size * 0.008f * (place.Row % 2 == 0 ? 1 : -1);
                scale = 1 + 0.03f * pulse;
                return alpha <= 0 ? default : new WordPose(dx, dy, scale, 0, alpha, 1);
            }
            default:
                alpha = shown;
                dy = (1 - eased) * place.Size * 0.38f;
                if (cue.Timed) scale = 1 + 0.1f * (1 - eased);
                break;
        }
        if (enter <= 0 && scene.Template != Template.Title) return default;

        // What the word acts out. Calm keeps the colours of these and leaves the movement out.
        double since = t - cue.Start;
        if (!scene.Calm && cue.Effect != WordEffect.None)
        {
            float size = place.Size;
            switch (cue.Effect)
            {
                case WordEffect.Float:
                    // Keeps rising slowly, and bobs.
                    if (since > 0) dy -= size * (0.12f * OutCubic(since / 2.5) + 0.02f * (float)Math.Sin(since * 2.2));
                    break;
                case WordEffect.Fall:
                    dy = -size * 1.1f * (1 - Bounce(enter * 0.7));
                    alpha = Math.Min(1, (float)enter * 4);
                    break;
                case WordEffect.Heartbeat:
                    if (since > 0)
                    {
                        // Two beats close together, then a rest.
                        double phase = since % 0.86;
                        scale *= 1 + 0.07f * (float)Math.Exp(-phase / 0.07) + 0.05f * (phase > 0.2 ? (float)Math.Exp(-(phase - 0.2) / 0.07) : 0);
                    }
                    break;
                case WordEffect.Streak:
                    dx = -size * 1.6f * (1 - OutExpo(enter));
                    dy = 0;
                    break;
                case WordEffect.Shout:
                    scale *= 1.12f + 0.22f * (float)Math.Exp(-Math.Max(0, since) / 0.12);
                    break;
                case WordEffect.Whisper:
                    scale *= 0.84f;
                    alpha *= 0.75f;
                    break;
            }
        }
        // Leaving in the scene's own way: the words sink, or drift apart from the middle of the stage.
        if (scene.Exit is SceneExit.Sink or SceneExit.Scatter)
        {
            float gone = 1 - Smooth((scene.End - t) / ExitLength(scene.Exit));
            if (scene.Exit == SceneExit.Sink) dy += gone * place.Size * 0.6f;
            else
            {
                double angle = Director.Unit(scene.Seed, 300 + index) * Math.PI * 2;
                dx += (float)Math.Cos(angle) * gone * place.Size * 0.7f;
                dy += (float)Math.Sin(angle) * gone * place.Size * 0.5f;
                rotation += (Director.Unit(scene.Seed, 320 + index) - 0.5f) * 30 * gone;
            }
            leave = Math.Min(leave, 1 - gone);
        }

        // The beat nudges everything, more in loud passages and for the words that matter.
        scale *= 1 + 0.035f * pulse * (0.3f + scene.Intensity) * (0.5f + cue.Emphasis);
        // Leaving: fade and drift apart slightly.
        scale *= 1 + 0.05f * (1 - leave);
        return new WordPose(dx, dy, scale, rotation, alpha * leave, lit, reveal, fold);
    }

    /// <summary>Lands, then hops twice, each lower.</summary>
    private static float Bounce(double x)
    {
        if (x <= 0) return 0;
        if (x >= 1) return 1;
        const double n = 7.5625, d = 2.75;
        if (x < 1 / d) return (float)(n * x * x);
        if (x < 2 / d) { x -= 1.5 / d; return (float)(n * x * x + 0.75); }
        if (x < 2.5 / d) { x -= 2.25 / d; return (float)(n * x * x + 0.9375); }
        x -= 2.625 / d;
        return (float)(n * x * x + 0.984375);
    }

    /// <summary>A backing vocal behind the line: there quickly, then swelling and dying away.</summary>
    private static WordPose Echo(Scene scene, in WordCue cue, double t)
    {
        double since = t - cue.Start;
        if (since <= 0) return default;
        float alpha = Smooth(since / 0.25) * (1 - Smooth((since - 0.5) / 1.6)) * Smooth((scene.End - t) / Exit);
        return alpha <= 0 ? default : new WordPose(0, 0, 1 + (scene.Calm ? 0.03f : 0.1f) * OutCubic(since / 2), 0, alpha, 1);
    }

    /// <summary>A backing vocal with words of its own: swims up from below into its place under the line,
    /// swaying, and keeps drifting a little.</summary>
    private static WordPose Swim(Scene scene, in WordCue cue, int index, in Placement place, double t)
    {
        double since = t - cue.Start + 0.3;
        if (since <= 0) return default;
        float below = 1 - OutCubic(since / 1.2), size = place.Size;
        float dy = size * (scene.Calm ? 0.35f : 1.1f) * below, dx = 0;
        if (!scene.Calm)
        {
            dx = size * 0.1f * (float)Math.Sin(since * 2.6 + index * 0.8) * (0.25f + below);
            dy -= size * 0.05f * (float)Math.Min(since, 4);
        }
        float alpha = 0.85f * Smooth(since / 0.5) * Smooth((scene.End - t) / Exit);
        return alpha <= 0 ? default : new WordPose(dx, dy, 1, 0, alpha, 1);
    }

    /// <summary>How long a scene takes to leave in each way; the scene after it takes as long to arrive.</summary>
    public static double ExitLength(SceneExit exit) => exit switch
    {
        SceneExit.Fade => Exit,
        SceneExit.Flip => 0.22,
        SceneExit.ZoomThrough => 0.26,
        _ => 0.34,
    };

    /// <summary>
    /// What a scene's way of leaving (and its neighbour's way of arriving) does to the stage as a whole.
    /// Sink and Scatter move the words themselves and are part of <see cref="Pose"/>.
    /// </summary>
    public static TransitionPose Transition(Scene scene, double t)
    {
        float rotation = 0, scale = 1, squash = 1, dx = 0, alpha = 1;
        // 0 while the scene stands, 1 when it has gone.
        float gone = 1 - Smooth((scene.End - t) / ExitLength(scene.Exit));
        if (gone > 0)
            switch (scene.Exit)
            {
                case SceneExit.Twist: rotation = 9 * gone; scale = 1 - 0.08f * gone; alpha = 1 - gone; break;
                case SceneExit.Flip: squash = 1 - gone; break;
                case SceneExit.Slide: dx = -0.1f * gone; alpha = 1 - gone; break;
                case SceneExit.ZoomThrough: scale = 1 + 0.9f * gone * gone; alpha = 1 - gone; break;
            }
        // 1 as the scene opens, 0 once it stands.
        float coming = 1 - OutCubic((t - scene.Start) / ExitLength(scene.Enter));
        if (coming > 0)
            switch (scene.Enter)
            {
                case SceneExit.Twist: rotation -= 9 * coming; scale *= 1 - 0.08f * coming; break;
                case SceneExit.Flip: squash *= 1 - coming; break;
                case SceneExit.Slide: dx += 0.1f * coming; break;
                case SceneExit.ZoomThrough: scale *= 1 - 0.3f * coming; break;
            }
        return new TransitionPose(rotation, scale, squash, dx, alpha);
    }

    /// <summary>How long the camera takes over the move that opens a new part of the song.</summary>
    public const double MoveLength = 0.7;

    /// <summary>
    /// The whole stage breathes: a slow push in over each scene, and a little with the beat. A scene that
    /// opens a new part of the song also starts with one short move (<see cref="Scene.Move"/>), which has
    /// settled before the first words are read.
    /// </summary>
    public static CameraPose Camera(Scene scene, double t, float pulse)
    {
        double along = Math.Clamp((t - scene.Start) / Math.Max(0.5, scene.End - scene.Start), 0, 1);
        float scale = scene.Calm ? 1 + 0.02f * (float)along : 1 + 0.035f * (float)along + 0.012f * pulse * scene.Intensity;
        // The title is sung: the camera answers with one short push.
        if (!double.IsNaN(scene.Hit) && t >= scene.Hit) scale *= 1 + 0.05f * (float)Math.Exp(-(t - scene.Hit) / 0.3);
        if (scene.Move == CameraMove.None) return new CameraPose(scale, 0);
        // 1 as the scene opens, 0 once the camera has arrived. Calm: a third of the way, and no sideways travel.
        float still = 1 - OutCubic((t - scene.Start) / MoveLength), amount = scene.Calm ? 0.3f : 1;
        return scene.Move switch
        {
            CameraMove.PushIn => new CameraPose(scale * (1 - 0.1f * amount * still), 0),
            CameraMove.PullBack => new CameraPose(scale * (1 + 0.12f * amount * still), 0),
            CameraMove.PanLeft => scene.Calm ? new CameraPose(scale * (1 - 0.03f * still), 0) : new CameraPose(scale, 0.06f * still),
            _ => scene.Calm ? new CameraPose(scale * (1 - 0.03f * still), 0) : new CameraPose(scale, -0.06f * still),
        };
    }

    /// <summary>
    /// How far the stage is knocked aside right now, in pixels. Only the looks that ask for it shake, only on
    /// the beat, and never by more than <see cref="MaxShake"/> (scaled to the stage): a jolt, not a strobe.
    /// </summary>
    public static (float X, float Y) Shake(Scene scene, TrackFeatures? features, double t, float pulse, float stageWidth)
    {
        if (scene.Shake <= 0 || pulse <= 0.25f || features is null) return (0, 0);
        int beat = features.BeatIndexAt(t);
        if (beat < 0) return (0, 0);
        // A new direction on every beat, the same every time the song is played.
        double angle = Director.Unit(scene.Seed, 200 + beat) * Math.PI * 2;
        float reach = MaxShake * stageWidth / 1000 * Math.Min(1, scene.Shake) * (pulse - 0.25f) / 0.75f;
        return ((float)Math.Cos(angle) * reach, (float)Math.Sin(angle) * reach);
    }

    /// <summary>1 on a beat, fading towards 0. Without a trustworthy beat grid, the kick drum's level instead.</summary>
    public static float Pulse(TrackFeatures? features, double t)
    {
        if (features is null) return 0;
        if (features.BeatConfidence >= 0.3f)
        {
            int beat = features.BeatIndexAt(t);
            if (beat < 0) return 0;
            double since = t - features.Beats[beat];
            return since > 1 ? 0 : (float)Math.Exp(-since / 0.11);
        }
        return features.Slow(features.Kick, t) * 0.6f;
    }
}
