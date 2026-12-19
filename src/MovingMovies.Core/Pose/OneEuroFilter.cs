namespace MovingMovies.Core.Pose;

/// <summary>
/// The 1€ filter (Casiez, Roussel, Vogel, CHI 2012): an adaptive low-pass filter whose cutoff
/// rises with speed. Slow movements are smoothed strongly (no jitter while sitting still),
/// fast movements pass with little lag. Works with irregular timestamps.
/// </summary>
public sealed class OneEuroFilter(double minCutoff, double beta, double derivativeCutoff = 1.0)
{
    private bool _initialised;
    private double _x;
    private double _dx;
    private double _t;

    public double MinCutoff { get; set; } = minCutoff;
    public double Beta { get; set; } = beta;
    public double DerivativeCutoff { get; set; } = derivativeCutoff;

    public bool IsInitialised => _initialised;

    public double Filter(double x, double time)
    {
        if (!_initialised)
        {
            _initialised = true;
            _x = x;
            _dx = 0;
            _t = time;
            return x;
        }

        double dt = time - _t;
        if (dt <= 0) return _x;
        _t = time;

        double dx = (x - _x) / dt;
        _dx += Alpha(DerivativeCutoff, dt) * (dx - _dx);
        double cutoff = MinCutoff + Beta * Math.Abs(_dx);
        _x += Alpha(cutoff, dt) * (x - _x);
        return _x;
    }

    public void Reset() => _initialised = false;

    private static double Alpha(double cutoff, double dt)
    {
        double r = 2 * Math.PI * cutoff * dt;
        return r / (r + 1);
    }
}

/// <summary>
/// 1€ filters for all keypoints of one tracked person. Coordinates are filtered in units of
/// the frame height, so the parameters do not depend on the camera resolution. Keypoints that
/// are not visible are passed through untouched, and a keypoint that was gone for longer
/// than <see cref="ResetAfterSeconds"/> starts afresh instead of gliding in from its old place.
/// </summary>
public sealed class KeypointSmoother
{
    private readonly OneEuroFilter[] _x = new OneEuroFilter[PoseDetection.KeypointCount];
    private readonly OneEuroFilter[] _y = new OneEuroFilter[PoseDetection.KeypointCount];
    private readonly double[] _lastSeen = new double[PoseDetection.KeypointCount];
    private readonly float _minScore;

    public KeypointSmoother(double minCutoff, double beta, double derivativeCutoff, float minScore)
    {
        _minScore = minScore;
        for (int i = 0; i < _x.Length; i++)
        {
            _x[i] = new OneEuroFilter(minCutoff, beta, derivativeCutoff);
            _y[i] = new OneEuroFilter(minCutoff, beta, derivativeCutoff);
            _lastSeen[i] = double.NegativeInfinity;
        }
    }

    public double ResetAfterSeconds { get; set; } = 0.5;

    public PoseDetection Smooth(PoseDetection pose, double time, double frameHeight)
    {
        double scale = frameHeight > 0 ? frameHeight : 1;
        var result = new Keypoint[pose.Keypoints.Length];
        for (int i = 0; i < result.Length; i++)
        {
            var k = pose.Keypoints[i];
            if (i >= _x.Length || k.Score < _minScore)
            {
                result[i] = k;
                continue;
            }

            if (time - _lastSeen[i] > ResetAfterSeconds)
            {
                _x[i].Reset();
                _y[i].Reset();
            }

            _lastSeen[i] = time;
            result[i] = k with
            {
                X = (float)(_x[i].Filter(k.X / scale, time) * scale),
                Y = (float)(_y[i].Filter(k.Y / scale, time) * scale),
            };
        }

        return pose with { Keypoints = result };
    }
}
