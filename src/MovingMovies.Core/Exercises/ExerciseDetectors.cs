using MovingMovies.Core.Config;
using MovingMovies.Core.Pose;

namespace MovingMovies.Core.Exercises;

public enum Exercise
{
    ArmStretch,
    ArmRaise,
    KneeRaise,
    LegStretch,
    HeadTurn,
    Crunch,
}

public interface IExerciseDetector
{
    Exercise Exercise { get; }

    /// <summary>True if the last pose had the keypoints this exercise needs.</summary>
    bool Measurable { get; }

    /// <summary>Feeds one pose; returns the repetitions completed with it (0, 0.5 or 1 …).</summary>
    double Update(Body body, double time);
}

/// <summary>
/// Arms move from in front of the chest outwards: wrist distance / shoulder width.
/// Needs both wrists; the shoulder width is learned, so the shoulders may be hidden.
/// </summary>
public sealed class ArmStretchDetector(DetectionSettings s) : IExerciseDetector
{
    private readonly RepCounter _counter = new(s.ArmStretchOpen, s.ArmStretchClosed);

    public Exercise Exercise => Exercise.ArmStretch;

    public bool Measurable { get; private set; }

    public double Update(Body body, double time)
    {
        double? value = null;
        if (body.ShoulderWidth is { } width && body.Has(Kp.LeftWrist) && body.Has(Kp.RightWrist))
        {
            value = Math.Abs(body[Kp.LeftWrist].X - body[Kp.RightWrist].X) / width;
        }

        Measurable = value is not null;
        return _counter.Update(value, time) ? 1 : 0;
    }
}

/// <summary>
/// Arm raises, pull-ups and wing flaps, per arm; each arm earns half a repetition, so both
/// arms together (or alternating) make one, and a single visible arm still counts. The elbow
/// is found more reliably than the wrist, so every movement is recognised from the elbow; the
/// wrist counts as well when it is visible.
/// <list type="bullet">
/// <item>Wing flap and lateral raise: the elbow rises from hanging (or the arm resting on the
/// lap) to about shoulder height: 1 − (elbow.y − shoulder.y) / upper-arm length. Vertical
/// distances only, so it works from the front, from 45° and from the side.</item>
/// <item>Any fair lift of the arm (pull-up, raise, flap): the elbow rises a quarter torso
/// length above its resting height and comes back. The resting height is learned as the
/// lowest the elbow was lately (rolling 90th percentile of y), so in a series of pull-ups the
/// pulled-down position is the rest. The elbow does not have to reach the shoulder.</item>
/// <item>With the wrist: (shoulder.y − wrist.y) / torso goes overhead and back to about
/// shoulder height or lower.</item>
/// </list>
/// A movement that several of these see (a full raise from the lap) counts once.
/// The other shoulder stands in if the own one is hidden.
/// </summary>
public sealed class ArmRaiseDetector(DetectionSettings s) : IExerciseDetector
{
    private readonly Arm _left = new(Kp.LeftWrist, Kp.LeftElbow, Kp.LeftShoulder, Kp.RightShoulder, s);
    private readonly Arm _right = new(Kp.RightWrist, Kp.RightElbow, Kp.RightShoulder, Kp.LeftShoulder, s);

    public Exercise Exercise => Exercise.ArmRaise;

    public bool Measurable { get; private set; }

    public double Update(Body body, double time)
    {
        double reps = (_left.Update(body, time) ? 0.5 : 0) + (_right.Update(body, time) ? 0.5 : 0);
        Measurable = _left.Measurable || _right.Measurable;
        return reps;
    }

    private sealed class Arm(Kp wrist, Kp elbow, Kp shoulder, Kp otherShoulder, DetectionSettings s)
    {
        private readonly LiftMovement _flap = new(s.WingFlapUp, s.WingFlapDown);
        private readonly LiftMovement _elbowLift = new(s.ElbowLiftUp, s.ElbowLiftDown);
        private readonly RollingPercentile _elbowRest = new(30, 0.9);
        private readonly LiftMovement _wristOverhead = new(s.ArmRaiseUp, s.ArmRaiseDown);
        private readonly RollingPercentile _upperArm = new(60, 0.9);
        private double _lastCounted = double.NegativeInfinity;

        public bool Measurable { get; private set; }

        public bool Update(Body body, double time)
        {
            double? flap = null, elbowLift = null, wristLift = null;
            var reference = body.First(shoulder, otherShoulder);
            if (body.TorsoLength is { } torso && reference is { } r)
            {
                if (body.Has(elbow))
                {
                    // Upper-arm length, learned (longest when the arm is seen side-on), else from the torso.
                    if (body.Has(shoulder)) _upperArm.Add(Distance(body[shoulder], body[elbow]), time);
                    double upper = _upperArm.Count >= Baseline.MinSamples ? Math.Max(_upperArm.Value, 0.3 * torso) : 0.6 * torso;
                    flap = 1 - (body[elbow].Y - r.Y) / upper;
                    double ey = body[elbow].Y;
                    _elbowRest.Add(ey, time);
                    if (_elbowRest.Count >= Baseline.MinSamples) elbowLift = (_elbowRest.Value - ey) / torso;
                }

                if (body.Has(wrist)) wristLift = (r.Y - body[wrist].Y) / torso;
            }

            Measurable = flap is not null || wristLift is not null;
            bool counted = false;
            foreach (var (movement, value) in new[] { (_flap, flap), (_elbowLift, elbowLift), (_wristOverhead, wristLift) })
            {
                // One movement, one count: a completion counts only if nothing was counted since
                // its own counter went up.
                if (movement.Update(value, time) && _lastCounted < movement.ActiveSince) counted = true;
            }

            if (counted) _lastCounted = time;
            return counted;
        }

        private static double Distance(Keypoint a, Keypoint b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
    }

}

/// <summary>
/// Seated knee raises, per leg; each leg counts. Two ways, a lift counts once:
/// <list type="bullet">
/// <item>The knee rises a fifth of a torso length above its own resting height (learned as the
/// lowest it was lately, the rolling 90th percentile of y) and comes back. Needs only the knee.</item>
/// <item>The knee height relative to the hips (or, if both hips are hidden, the shoulders),
/// against its learned resting value, so leaning back and forth does not count.</item>
/// </list>
/// Works when the arms or the whole upper body are out of view.
/// </summary>
public sealed class KneeRaiseDetector(DetectionSettings s) : IExerciseDetector
{
    private readonly Leg _left = new(Kp.LeftKnee, s);
    private readonly Leg _right = new(Kp.RightKnee, s);

    public Exercise Exercise => Exercise.KneeRaise;

    public bool Measurable { get; private set; }

    public double Update(Body body, double time)
    {
        double reps = (_left.Update(body, time) ? 1 : 0) + (_right.Update(body, time) ? 1 : 0);
        Measurable = _left.Measurable || _right.Measurable;
        return reps;
    }

    private sealed class Leg(Kp knee, DetectionSettings s)
    {
        // Separate resting values per anchor, so switching anchors does not look like movement.
        private readonly RollingPercentile _restFromHips = new(30, 0.7);
        private readonly RollingPercentile _restFromShoulders = new(30, 0.7);
        private readonly RollingPercentile _restHeight = new(30, 0.9);
        private readonly LiftMovement _anchored = new(s.KneeRaiseUp, s.KneeRaiseDown);
        private readonly LiftMovement _own = new(s.KneeLiftUp, s.KneeLiftDown);
        private double _lastCounted = double.NegativeInfinity;

        public bool Measurable { get; private set; }

        public bool Update(Body body, double time)
        {
            double? anchoredLift = null, ownLift = null;
            Measurable = false;
            if (body.TorsoLength is { } torso && body.Has(knee))
            {
                Measurable = true;
                double ky = body[knee].Y;
                _restHeight.Add(ky, time);
                if (_restHeight.Count >= Baseline.MinSamples) ownLift = (_restHeight.Value - ky) / torso;

                var hips = body.MeanY(Kp.LeftHip, Kp.RightHip);
                var anchor = hips ?? body.MeanY(Kp.LeftShoulder, Kp.RightShoulder);
                if (anchor is { } y)
                {
                    var rest = hips is not null ? _restFromHips : _restFromShoulders;
                    double rel = ky - y; // pixels; larger = knee lower
                    rest.Add(rel, time);
                    if (rest.Count >= Baseline.MinSamples) anchoredLift = (rest.Value - rel) / torso;
                }
            }

            bool counted = false;
            foreach (var (movement, value) in new[] { (_anchored, anchoredLift), (_own, ownLift) })
            {
                if (movement.Update(value, time) && _lastCounted < movement.ActiveSince) counted = true;
            }

            if (counted) _lastCounted = time;
            return counted;
        }
    }
}

/// <summary>A repetition counter that remembers when it last went up (to count a movement once).</summary>
internal sealed class LiftMovement(double up, double down)
{
    private readonly RepCounter _counter = new(up, down);

    public double ActiveSince { get; private set; } = double.NegativeInfinity;

    public bool Update(double? value, double time)
    {
        bool wasActive = _counter.IsActive;
        bool done = _counter.Update(value, time);
        if (!wasActive && _counter.IsActive) ActiveSince = time;
        return done;
    }
}

/// <summary>
/// Leg stretches with a theraband: the lower legs extend forwards, so the ankles rise towards
/// knee height while the knees stay put. Needs a knee and its ankle (one leg is enough; with
/// both, the mean is used as both legs move together), relative to the learned resting value.
/// </summary>
public sealed class LegStretchDetector(DetectionSettings s) : IExerciseDetector
{
    private readonly RollingPercentile _rest = new(30, 0.7);
    private readonly RepCounter _counter = new(s.LegStretchUp, s.LegStretchDown);

    public Exercise Exercise => Exercise.LegStretch;

    public bool Measurable { get; private set; }

    public double Update(Body body, double time)
    {
        double? lift = null;
        Measurable = false;
        if (body.TorsoLength is { } torso)
        {
            double sum = 0;
            int n = 0;
            foreach (var (knee, ankle) in new[] { (Kp.LeftKnee, Kp.LeftAnkle), (Kp.RightKnee, Kp.RightAnkle) })
            {
                if (body.Has(knee) && body.Has(ankle))
                {
                    sum += body[ankle].Y - body[knee].Y;
                    n++;
                }
            }

            if (n > 0)
            {
                Measurable = true;
                double drop = sum / n; // pixels; larger = ankle lower
                _rest.Add(drop, time);
                if (_rest.Count >= Baseline.MinSamples) lift = (_rest.Value - drop) / torso;
            }
        }

        return _counter.Update(lift, time) ? 1 : 0;
    }
}

/// <summary>
/// Head and neck to the left and right: turning the head, shifting it sideways or tilting an
/// ear towards a shoulder. Turning and shifting move the nose sideways relative to the middle
/// of the shoulders (in shoulder widths); tilting slants the line between the eyes (its
/// slope, halved). The larger of the two counts, against its learned resting value (the
/// median), so a head that is always a little turned earns nothing. To one side and back is
/// half a repetition, so left and right make one. Needs the nose and both shoulders, or both eyes.
/// </summary>
public sealed class HeadTurnDetector(DetectionSettings s) : IExerciseDetector
{
    private readonly RollingPercentile _restShift = new(30, 0.5);
    private readonly RollingPercentile _restTilt = new(30, 0.5);
    private readonly RepCounter _left = new(s.HeadTurnOut, s.HeadTurnBack);
    private readonly RepCounter _right = new(s.HeadTurnOut, s.HeadTurnBack);

    public Exercise Exercise => Exercise.HeadTurn;

    public bool Measurable { get; private set; }

    public double Update(Body body, double time)
    {
        double? turn = null;
        Measurable = false;
        double? shift = null, tilt = null;
        if (body.ShoulderWidth is { } width && body.Has(Kp.Nose) && body.Has(Kp.LeftShoulder) && body.Has(Kp.RightShoulder))
        {
            shift = (body[Kp.Nose].X - (body[Kp.LeftShoulder].X + body[Kp.RightShoulder].X) / 2) / width;
        }

        if (body.Has(Kp.LeftEye) && body.Has(Kp.RightEye))
        {
            var l = body[Kp.LeftEye];
            var r = body[Kp.RightEye];
            double dx = r.X - l.X;
            // Eyes only a few pixels apart give a noisy slope: then the nose alone decides.
            double minApart = body.ShoulderWidth is { } sw ? Math.Max(6, 0.15 * sw) : 6;
            if (Math.Abs(dx) >= minApart) tilt = 0.5 * (r.Y - l.Y) / Math.Abs(dx);
        }

        if (shift is not null || tilt is not null)
        {
            Measurable = true;
            if (shift is { } sv) _restShift.Add(sv, time);
            if (tilt is { } tv) _restTilt.Add(tv, time);
            double? fromShift = shift is { } a && _restShift.Count >= Baseline.MinSamples ? a - _restShift.Value : null;
            double? fromTilt = tilt is { } b && _restTilt.Count >= Baseline.MinSamples ? b - _restTilt.Value : null;
            if (fromShift is not null || fromTilt is not null)
            {
                double x = fromShift ?? 0, y = fromTilt ?? 0;
                turn = Math.Abs(x) >= Math.Abs(y) ? x : y;
            }
        }

        double reps = 0;
        if (_left.Update(-turn, time)) reps += 0.5;
        if (_right.Update(turn, time)) reps += 0.5;
        return reps;
    }
}

/// <summary>
/// Crunches and sit-ups: the upper body curls forward and comes back up. Seen from the front,
/// from 45° or from the side, the shoulders then drop in the picture: their height is compared
/// with the learned upright height (the rolling 20th percentile of y, i.e. "high"), in torso
/// lengths. The nose stands in when the shoulders are hidden. If the hips are visible, the
/// shrinking shoulder–hip distance counts too (against its upright value); the larger signal
/// wins. Hips are often hidden behind a table or the legs, so they are not required.
/// </summary>
public sealed class CrunchDetector(DetectionSettings s) : IExerciseDetector
{
    private readonly RollingPercentile _shoulderUpright = new(30, 0.2);
    private readonly RollingPercentile _noseUpright = new(30, 0.2);
    private readonly RollingPercentile _torsoUpright = new(30, 0.8);
    private readonly RepCounter _counter = new(s.CrunchCurled, s.CrunchUpright);

    public Exercise Exercise => Exercise.Crunch;

    public bool Measurable { get; private set; }

    public double Update(Body body, double time)
    {
        double? curl = null;
        Measurable = false;
        if (body.TorsoLength is not { } torso) return _counter.Update(null, time) ? 1 : 0;

        var shoulders = body.MeanY(Kp.LeftShoulder, Kp.RightShoulder);
        var hips = body.MeanY(Kp.LeftHip, Kp.RightHip);

        // Drop of the upper body (separate baselines per anchor, so switching is no movement).
        double? drop = null;
        if (shoulders is { } sy)
        {
            _shoulderUpright.Add(sy, time);
            if (_shoulderUpright.Count >= Baseline.MinSamples) drop = (sy - _shoulderUpright.Value) / torso;
        }
        else if (body.Has(Kp.Nose))
        {
            double ny = body[Kp.Nose].Y;
            _noseUpright.Add(ny, time);
            if (_noseUpright.Count >= Baseline.MinSamples) drop = (ny - _noseUpright.Value) / torso;
        }

        // Shoulders coming down towards the hips.
        double? fold = null;
        if (shoulders is { } s2 && hips is { } hy && hy - s2 > 1)
        {
            _torsoUpright.Add(hy - s2, time);
            if (_torsoUpright.Count >= Baseline.MinSamples && _torsoUpright.Value > 1) fold = 1 - (hy - s2) / _torsoUpright.Value;
        }

        Measurable = shoulders is not null || body.Has(Kp.Nose);
        if (drop is not null || fold is not null) curl = Math.Max(drop ?? double.MinValue, fold ?? double.MinValue);
        return _counter.Update(curl, time) ? 1 : 0;
    }
}

internal static class Baseline
{
    /// <summary>Samples needed before a learned resting pose is trusted (~1–2 s of video).</summary>
    public const int MinSamples = 15;
}

/// <summary>All detectors for one person, the learned body size and per-exercise totals.</summary>
public sealed class ExerciseSet
{
    /// <summary>An exercise counts as trackable if it was measurable this recently.</summary>
    public const double TrackableHoldSeconds = 2.0;

    private readonly IExerciseDetector[] _detectors;
    private readonly float _minScore;
    private readonly BodyModel _model = new();
    private readonly Dictionary<Exercise, double> _totals = new();
    private readonly Dictionary<Exercise, double> _lastMeasurable = new();
    private double _lastTime;

    public ExerciseSet(DetectionSettings s)
    {
        _minScore = s.KeypointScoreThreshold;
        _detectors =
        [
            new ArmStretchDetector(s),
            new ArmRaiseDetector(s),
            new KneeRaiseDetector(s),
            new LegStretchDetector(s),
            new HeadTurnDetector(s),
            new CrunchDetector(s),
        ];
        foreach (var d in _detectors)
        {
            _totals[d.Exercise] = 0;
            _lastMeasurable[d.Exercise] = double.NegativeInfinity;
        }
    }

    public IReadOnlyDictionary<Exercise, double> Totals => _totals;

    /// <summary>Exercises that can currently be recognised, given which body parts are visible.</summary>
    public IReadOnlyList<Exercise> Trackable =>
        _detectors.Where(d => _lastTime - _lastMeasurable[d.Exercise] <= TrackableHoldSeconds)
            .Select(d => d.Exercise).ToList();

    /// <summary>Returns the repetitions completed with this pose, over all exercises.</summary>
    public double Update(PoseDetection pose, double time)
    {
        _model.Observe(pose, _minScore, time);
        var body = new Body(pose, _minScore, _model);
        _lastTime = time;

        double reps = 0;
        foreach (var d in _detectors)
        {
            double r = d.Update(body, time);
            if (d.Measurable) _lastMeasurable[d.Exercise] = time;
            if (r > 0)
            {
                _totals[d.Exercise] += r;
                reps += r;
            }
        }

        return reps;
    }
}
