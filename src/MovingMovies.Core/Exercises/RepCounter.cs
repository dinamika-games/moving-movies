namespace MovingMovies.Core.Exercises;

/// <summary>
/// Counts repetitions of a scalar signal with hysteresis: a repetition is
/// rest (≤ <see cref="Down"/>) → active (≥ <see cref="Up"/>) → rest.
/// The counter has to see the resting state first, so a person who simply sits in the
/// "active" pose does not earn anything. Samples are median-filtered over the last three, so
/// a single glitchy frame (a keypoint that flickers in and out of view) cannot flip the state.
/// Missing data for longer than <see cref="MaxGapSeconds"/> resets everything.
/// </summary>
public sealed class RepCounter(double up, double down, double maxGapSeconds = 3.0)
{
    private enum State { Unknown, Rest, Active }

    private readonly double[] _recent = new double[3];
    private int _recentCount;
    private State _state = State.Unknown;
    private double _lastSeen = double.NegativeInfinity;

    public double Up { get; set; } = up;
    public double Down { get; set; } = down;
    public double MaxGapSeconds { get; } = maxGapSeconds;

    public bool IsActive => _state == State.Active;

    /// <summary>Feeds a sample (null = not measurable in this frame); true when a repetition completed.</summary>
    public bool Update(double? value, double time)
    {
        if (time - _lastSeen > MaxGapSeconds)
        {
            _state = State.Unknown;
            _recentCount = 0;
        }

        if (value is null) return false;
        _lastSeen = time;

        // Shift in the new sample; act only once three samples give a meaningful median.
        if (_recentCount < _recent.Length) _recentCount++;
        for (int i = _recentCount - 1; i > 0; i--) _recent[i] = _recent[i - 1];
        _recent[0] = value.Value;
        if (_recentCount < _recent.Length) return false;
        double a = _recent[0], b = _recent[1], c = _recent[2];
        double v = Math.Max(Math.Min(a, b), Math.Min(Math.Max(a, b), c));

        switch (_state)
        {
            case State.Unknown:
                if (v <= Down) _state = State.Rest;
                return false;
            case State.Rest:
                if (v >= Up) _state = State.Active;
                return false;
            case State.Active:
                if (v <= Down)
                {
                    _state = State.Rest;
                    return true;
                }

                return false;
            default:
                return false;
        }
    }
}

/// <summary>
/// Rolling percentile over a time window, used to learn a person's resting pose without
/// a calibration step.
/// </summary>
public sealed class RollingPercentile(double windowSeconds, double percentile)
{
    private readonly Queue<(double Time, double Value)> _samples = new();
    private double _cached = double.NaN;
    private int _sinceCompute;

    public int Count => _samples.Count;

    public void Add(double value, double time)
    {
        _samples.Enqueue((time, value));
        while (_samples.Count > 0 && time - _samples.Peek().Time > windowSeconds) _samples.Dequeue();
        _sinceCompute++;
    }

    public double Value
    {
        get
        {
            if (_samples.Count == 0) return double.NaN;
            if (_sinceCompute > 0 && (double.IsNaN(_cached) || _sinceCompute >= 5))
            {
                var sorted = _samples.Select(s => s.Value).Order().ToArray();
                _cached = sorted[(int)Math.Round((sorted.Length - 1) * percentile)];
                _sinceCompute = 0;
            }

            return _cached;
        }
    }
}
