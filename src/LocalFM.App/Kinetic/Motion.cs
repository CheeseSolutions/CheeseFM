namespace LocalFM.App.Kinetic;

/// <summary>
/// How a word looks at one moment, relative to where it rests: moved by (Dx, Dy) pixels, scaled and turned
/// about its centre. <see cref="Lit"/> runs from 0 (not sung yet) to 1 (sung).
/// </summary>
public readonly record struct WordPose(float Dx, float Dy, float Scale, float Rotation, float Alpha, float Lit);

/// <summary>
/// The motion of every word as a function of time alone: nothing is remembered between frames, so seeking,
/// pausing and jumping around all just work.
/// </summary>
public static class Motion
{
    /// <summary>How long a scene takes to leave.</summary>
    public const double Exit = 0.2;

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

    /// <summary>
    /// The pose of word <paramref name="index"/> at <paramref name="t"/> seconds. <paramref name="pulse"/> is the
    /// beat (1 on it, fading to 0 before the next).
    /// </summary>
    public static WordPose Pose(Scene scene, int index, in Placement place, double t, float pulse)
    {
        var cue = scene.Words[index];
        // A word whose time is exact snaps in so its peak lands on the time; one whose time is a guess eases in.
        double length = cue.Timed ? 0.14 : 0.34;
        double enter = (t - (cue.Start - length * 0.6)) / length;
        float leave = Smooth((scene.End - t) / Exit);
        float lit = Smooth((t - cue.Start) / 0.1 + 0.5);
        float dx = 0, dy = 0, scale = 1, rotation = 0, alpha;

        switch (scene.Template)
        {
            case Template.Punch:
            {
                // Only the word being sung is on stage.
                double until = index + 1 < scene.Words.Length ? scene.Words[index + 1].Start - length * 0.6 : scene.End;
                if (enter <= 0 || t >= until + 0.06) return default;
                alpha = Math.Min(1, (float)enter * 3) * Smooth((until + 0.06 - t) / 0.06);
                scale = 1 + 0.45f * (1 - OutExpo(enter));
                rotation = (Director.Unit(scene.Seed, index) - 0.5f) * 5 * (1 - OutCubic(enter * 0.5));
                break;
            }
            case Template.Cascade:
                alpha = OutCubic(enter);
                dx = -(1 - OutCubic(enter)) * place.Size * 1.1f;
                break;
            case Template.Contrast:
                alpha = OutCubic(enter * 1.5);
                if (place.Font == SceneLayout.Display) scale = 0.7f + 0.3f * OutBack(enter);
                else dy = (1 - OutCubic(enter)) * place.Size * 0.5f;
                break;
            case Template.Title:
                alpha = Smooth((t - cue.Start) / 0.9);
                dy = (1 - OutCubic((t - cue.Start) / 1.2)) * place.Size * 0.12f;
                lit = 1;
                break;
            default:
                alpha = OutCubic(enter);
                dy = (1 - OutCubic(enter)) * place.Size * 0.38f;
                if (cue.Timed) scale = 1 + 0.1f * (1 - OutCubic(enter));
                break;
        }
        if (enter <= 0 && scene.Template != Template.Title) return default;

        // The beat nudges everything, more in loud passages and for the words that matter.
        scale *= 1 + 0.035f * pulse * (0.3f + scene.Intensity) * (0.5f + cue.Emphasis);
        // Leaving: fade and drift apart slightly.
        scale *= 1 + 0.05f * (1 - leave);
        return new WordPose(dx, dy, scale, rotation, alpha * leave, lit);
    }

    /// <summary>The whole stage breathes: a slow push in over each scene, and a little with the beat.</summary>
    public static float Camera(Scene scene, double t, float pulse)
    {
        double along = Math.Clamp((t - scene.Start) / Math.Max(0.5, scene.End - scene.Start), 0, 1);
        return 1 + 0.035f * (float)along + 0.012f * pulse * scene.Intensity;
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
