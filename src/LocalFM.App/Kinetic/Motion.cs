namespace LocalFM.App.Kinetic;

/// <summary>
/// How a word looks at one moment, relative to where it rests: moved by (Dx, Dy) pixels, scaled and turned
/// about its centre. <see cref="Lit"/> runs from 0 (not sung yet) to 1 (sung). <see cref="Reveal"/> is how much
/// of the word is typed out so far (1 = all of it); <see cref="Fold"/> how many degrees it is still tipped
/// back about its top edge (0 = flat on the stage).
/// </summary>
public readonly record struct WordPose(float Dx, float Dy, float Scale, float Rotation, float Alpha, float Lit, float Reveal = 1, float Fold = 0);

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
    private static float Smooth(double x) { x = Math.Clamp(x, 0, 1); return (float)(x * x * (3 - 2 * x)); }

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

        // The beat nudges everything, more in loud passages and for the words that matter.
        scale *= 1 + 0.035f * pulse * (0.3f + scene.Intensity) * (0.5f + cue.Emphasis);
        // Leaving: fade and drift apart slightly.
        scale *= 1 + 0.05f * (1 - leave);
        return new WordPose(dx, dy, scale, rotation, alpha * leave, lit, reveal, fold);
    }

    /// <summary>The whole stage breathes: a slow push in over each scene, and a little with the beat.</summary>
    public static float Camera(Scene scene, double t, float pulse)
    {
        double along = Math.Clamp((t - scene.Start) / Math.Max(0.5, scene.End - scene.Start), 0, 1);
        return scene.Calm ? 1 + 0.02f * (float)along : 1 + 0.035f * (float)along + 0.012f * pulse * scene.Intensity;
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
