namespace MovingMovies.Vision.Pose;

/// <summary>
/// Brightens dark camera frames with a gamma curve so that their mean brightness approaches
/// <see cref="Target"/>. The pose model was trained on normally lit photos; a living room with
/// only a movie running gives much darker frames. Gamma (rather than a linear gain) lifts the
/// shadows without clipping bright parts such as a lamp or the screen glow. The curve follows
/// the light slowly, so the picture does not pump from frame to frame.
/// </summary>
public sealed class AutoBrightness
{
    /// <summary>Strongest brightening: a mean of 15/255 still reaches ~110; mid-grey 128 becomes ~208.</summary>
    public const double MinGamma = 0.3;

    private readonly byte[] _lut = new byte[256];
    private double _gamma = 1;

    public AutoBrightness(double target)
    {
        Target = target;
        Rebuild();
    }

    /// <summary>Wanted mean brightness 0–255; 0 or less switches the correction off.</summary>
    public double Target { get; set; }

    /// <summary>How fast the curve follows a change of light, per frame (0–1).</summary>
    public double Adaptation { get; set; } = 0.15;

    public double Gamma => _gamma;

    public byte this[byte value] => _lut[value];

    /// <summary>Mean luma (0–255) of a packed BGR image, from a sample of its pixels.</summary>
    public static double MeanLuma(byte[] bgr)
    {
        long sum = 0;
        int n = 0;
        const int step = 3 * 7; // every 7th pixel is plenty
        for (int i = 0; i + 2 < bgr.Length; i += step)
        {
            sum += (29 * bgr[i] + 150 * bgr[i + 1] + 77 * bgr[i + 2]) >> 8;
            n++;
        }

        return n == 0 ? 0 : (double)sum / n;
    }

    /// <summary>The gamma that maps <paramref name="mean"/> onto <paramref name="target"/> (only ever brightens).</summary>
    public static double GammaFor(double mean, double target)
    {
        if (target <= 0 || mean >= target) return 1;
        if (mean < 1) return MinGamma;
        double gamma = Math.Log(target / 255.0) / Math.Log(mean / 255.0);
        return Math.Clamp(gamma, MinGamma, 1);
    }

    /// <summary>Adapts to the frame's brightness and applies the curve to it in place.</summary>
    public void Process(byte[] bgr)
    {
        double wanted = GammaFor(MeanLuma(bgr), Target);
        double next = _gamma + (wanted - _gamma) * Math.Clamp(Adaptation, 0, 1);
        if (Math.Abs(next - _gamma) > 1e-3)
        {
            _gamma = next;
            Rebuild();
        }

        if (_gamma >= 0.999) return;
        for (int i = 0; i < bgr.Length; i++) bgr[i] = _lut[bgr[i]];
    }

    private void Rebuild()
    {
        for (int v = 0; v < 256; v++)
        {
            _lut[v] = (byte)Math.Clamp(Math.Round(255 * Math.Pow(v / 255.0, _gamma)), 0, 255);
        }
    }
}
