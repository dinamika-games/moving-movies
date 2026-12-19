using MovingMovies.Core.Pose;

namespace MovingMovies.Core.Exercises;

/// <summary>
/// A person's body size, learned over time from whatever is visible. Each frame contributes
/// the best measurement it allows; the estimate is a rolling median, so it neither jumps when
/// keypoints come and go nor collapses when the person turns a little.
/// </summary>
/// <remarks>
/// Everything is expressed in "torso lengths" (shoulder midpoint to hip midpoint). Fallback
/// ratios for a seated person facing the camera: torso ≈ 1.2 × shoulder width
/// ≈ 2 × hip width ≈ 1.1 × resting shin length (knee to ankle).
/// </remarks>
public sealed class BodyModel
{
    private const double Window = 60;
    private const int MinSamples = 3;

    private readonly RollingPercentile _torso = new(Window, 0.5);
    private readonly RollingPercentile _shoulders = new(Window, 0.5);
    private readonly RollingPercentile _hips = new(Window, 0.5);

    // The shin is longest at rest (stretching the leg foreshortens it), hence a high percentile.
    private readonly RollingPercentile _shin = new(Window, 0.8);

    public void Observe(PoseDetection pose, float minScore, double time)
    {
        bool Has(Kp kp) => pose[kp].Score >= minScore;

        bool shoulders = Has(Kp.LeftShoulder) && Has(Kp.RightShoulder);
        bool hips = Has(Kp.LeftHip) && Has(Kp.RightHip);

        if (shoulders)
        {
            _shoulders.Add(Math.Abs(pose[Kp.LeftShoulder].X - pose[Kp.RightShoulder].X), time);
        }

        if (hips)
        {
            _hips.Add(Math.Abs(pose[Kp.LeftHip].X - pose[Kp.RightHip].X), time);
        }

        if (shoulders && hips)
        {
            double sx = (pose[Kp.LeftShoulder].X + pose[Kp.RightShoulder].X) / 2;
            double sy = (pose[Kp.LeftShoulder].Y + pose[Kp.RightShoulder].Y) / 2;
            double hx = (pose[Kp.LeftHip].X + pose[Kp.RightHip].X) / 2;
            double hy = (pose[Kp.LeftHip].Y + pose[Kp.RightHip].Y) / 2;
            _torso.Add(Math.Sqrt((hx - sx) * (hx - sx) + (hy - sy) * (hy - sy)), time);
        }

        foreach (var (knee, ankle) in new[] { (Kp.LeftKnee, Kp.LeftAnkle), (Kp.RightKnee, Kp.RightAnkle) })
        {
            if (Has(knee) && Has(ankle))
            {
                var k = pose[knee];
                var a = pose[ankle];
                _shin.Add(Math.Sqrt((a.X - k.X) * (a.X - k.X) + (a.Y - k.Y) * (a.Y - k.Y)), time);
            }
        }
    }

    /// <summary>Torso length in pixels from the most reliable measurement available, or null.</summary>
    public double? TorsoLength
    {
        get
        {
            double? v = Pick(_torso, 1.0) ?? Pick(_shoulders, 1.2) ?? Pick(_hips, 2.0) ?? Pick(_shin, 1.1);
            return v > 4 ? v : null;
        }
    }

    /// <summary>Shoulder width in pixels (measured, or derived from the torso), or null.</summary>
    public double? ShoulderWidth
    {
        get
        {
            var torso = TorsoLength;
            var measured = Pick(_shoulders, 1.0);
            // A side-on pose makes the measured width tiny; never go below a quarter torso.
            if (measured is not null && torso is not null) return Math.Max(measured.Value, torso.Value * 0.25);
            return measured ?? torso / 1.2;
        }
    }

    private static double? Pick(RollingPercentile p, double factor) =>
        p.Count >= MinSamples && p.Value > 0 ? p.Value * factor : null;
}

/// <summary>One frame of a person: keypoints with confidence, plus the learned body size.</summary>
public sealed class Body
{
    private readonly PoseDetection _pose;
    private readonly float _minScore;

    public Body(PoseDetection pose, float minScore, BodyModel model)
    {
        _pose = pose;
        _minScore = minScore;
        TorsoLength = model.TorsoLength;
        ShoulderWidth = model.ShoulderWidth;
    }

    /// <summary>Learned torso length in pixels; null until anything usable was seen.</summary>
    public double? TorsoLength { get; }

    /// <summary>Learned shoulder width in pixels; null until anything usable was seen.</summary>
    public double? ShoulderWidth { get; }

    public bool Has(Kp kp) => _pose[kp].Score >= _minScore;

    public Keypoint this[Kp kp] => _pose[kp];

    /// <summary>Mean y of the visible keypoints among <paramref name="kps"/>, or null if none is visible.</summary>
    public double? MeanY(params Kp[] kps)
    {
        double sum = 0;
        int n = 0;
        foreach (var kp in kps)
        {
            if (!Has(kp)) continue;
            sum += _pose[kp].Y;
            n++;
        }

        return n == 0 ? null : sum / n;
    }

    /// <summary>The first visible keypoint of <paramref name="kps"/>, in order of preference.</summary>
    public Keypoint? First(params Kp[] kps)
    {
        foreach (var kp in kps)
        {
            if (Has(kp)) return _pose[kp];
        }

        return null;
    }
}
