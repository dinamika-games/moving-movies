using MovingMovies.Core.Brightness;
using MovingMovies.Core.Config;
using MovingMovies.Core.Exercises;
using MovingMovies.Core.Pose;
using MovingMovies.Core.Tracking;

namespace MovingMovies.Core.Engine;

public sealed record PersonState(
    int TrackId,
    int SeatNumber,
    PoseDetection Pose,
    bool SeenNow,
    double Brightness,
    double Credit,
    IReadOnlyDictionary<Exercise, double> Reps,
    IReadOnlyList<Exercise> Trackable,
    Slice Slice)
{
    /// <summary>Credit as a fraction of the most a person can bank (0..1): how much they moved lately.</summary>
    public double CreditFraction { get; init; }
}

public sealed record EngineSnapshot(
    IReadOnlyList<PersonState> People,
    IReadOnlyList<(Slice Slice, double Brightness)> Slices,
    IReadOnlyList<PoseDetection> GhostPoses,
    int FrameWidth,
    int FrameHeight,
    bool Paused)
{
    public static EngineSnapshot Empty { get; } = new([], [(new Slice(0, 0, 1), 1.0)], [], 0, 0, false);
}

/// <summary>
/// Ties tracking, exercise detection, brightness and seat layout together.
/// Thread-safe: poses arrive from the inference thread, ticks from the UI timer.
/// </summary>
public sealed class MotionEngine
{
    private sealed class PersonData(ExerciseSet exercises, BrightnessController brightness, KeypointSmoother smoother)
    {
        public ExerciseSet Exercises { get; } = exercises;
        public BrightnessController Brightness { get; } = brightness;
        public KeypointSmoother Smoother { get; } = smoother;
        public PoseDetection? SmoothedPose { get; set; }
    }

    private readonly object _lock = new();
    private readonly Settings _settings;
    private readonly PersonTracker _tracker;
    private readonly SeatLayout _layout = new();
    private readonly Dictionary<int, PersonData> _people = new();
    private BrightnessController? _emptyRoom;
    private int _frameW;
    private int _frameH;
    private bool _paused;
    private IReadOnlyList<PoseDetection> _ignored = [];
    private EngineSnapshot _snapshot = EngineSnapshot.Empty;

    public MotionEngine(Settings settings)
    {
        _settings = settings;
        _tracker = new PersonTracker
        {
            ConfirmFrames = settings.Detection.ConfirmFrames,
            LostTimeoutSeconds = settings.Brightness.LostPersonTimeoutSeconds,
        };
    }

    public bool Paused
    {
        get { lock (_lock) return _paused; }
        set { lock (_lock) _paused = value; }
    }

    public EngineSnapshot Snapshot
    {
        get { lock (_lock) return _snapshot; }
    }

    /// <summary>Feeds detections of one frame taken at <paramref name="time"/> (seconds, monotonic).</summary>
    public void OnPoses(IReadOnlyList<PoseDetection> poses, int frameWidth, int frameHeight, double time)
    {
        lock (_lock)
        {
            _frameW = frameWidth;
            _frameH = frameHeight;

            // People of whom too little is visible do not take part at all.
            var usable = new List<PoseDetection>(poses.Count);
            var ignored = new List<PoseDetection>();
            foreach (var p in poses) (Visibility.IsSufficient(p, _settings.Detection) ? usable : ignored).Add(p);
            _ignored = ignored;
            _tracker.Update(WithoutDuplicates(usable), time);

            foreach (var track in _tracker.Tracks)
            {
                if (!_people.TryGetValue(track.Id, out var data))
                {
                    var d = _settings.Detection;
                    data = new PersonData(
                        new ExerciseSet(d),
                        new BrightnessController(_settings.Brightness),
                        new KeypointSmoother(d.SmoothingMinCutoff, d.SmoothingBeta, d.SmoothingDerivativeCutoff, d.KeypointScoreThreshold));
                    _people[track.Id] = data;
                }

                if (!track.SeenNow) continue;
                data.SmoothedPose = data.Smoother.Smooth(track.Pose, time, frameHeight);
                double reps = data.Exercises.Update(data.SmoothedPose, time);
                if (track.Confirmed && reps > 0 && !_paused) data.Brightness.AddReps(reps);
            }

            var alive = _tracker.Tracks.Select(t => t.Id).ToHashSet();
            foreach (var id in _people.Keys.Where(id => !alive.Contains(id)).ToList()) _people.Remove(id);
        }
    }

    /// <summary>Advances brightness and slice animation by <paramref name="dt"/> seconds.</summary>
    public EngineSnapshot Tick(double dt)
    {
        lock (_lock)
        {
            var confirmed = _tracker.ConfirmedTracks.ToList();
            if (!_paused)
            {
                foreach (var t in confirmed) _people[t.Id].Brightness.Update(dt);
            }

            if (confirmed.Count == 0)
            {
                _emptyRoom ??= new BrightnessController(_settings.Brightness);
                if (!_paused) _emptyRoom.Update(dt);
            }
            else
            {
                _emptyRoom = null;
            }

            var slices = _layout.Update(confirmed.Select(t => (t.Id, (double)t.SmoothedBox.CenterX)), dt);
            var sliceById = slices.ToDictionary(s => s.TrackId);

            var people = new List<PersonState>();
            foreach (var t in confirmed.OrderBy(t => sliceById[t.Id].X0))
            {
                var d = _people[t.Id];
                people.Add(new PersonState(
                    t.Id,
                    people.Count + 1,
                    d.SmoothedPose ?? t.Pose,
                    t.SeenNow,
                    _paused ? 1 : d.Brightness.Brightness,
                    d.Brightness.Credit,
                    new Dictionary<Exercise, double>(d.Exercises.Totals),
                    d.Exercises.Trackable,
                    sliceById[t.Id])
                {
                    CreditFraction = Math.Clamp(d.Brightness.Credit / Math.Max(1, _settings.Brightness.MaxCreditSeconds), 0, 1),
                });
            }

            IReadOnlyList<(Slice, double)> sliceStates = confirmed.Count == 0
                ? [(new Slice(0, 0, 1), _paused ? 1 : _emptyRoom!.Brightness)]
                : people.Select(p => (p.Slice, p.Brightness)).ToList();

            var ghosts = _tracker.Tracks.Where(t => !t.Confirmed && t.SeenNow).Select(t => t.Pose).Concat(_ignored).ToList();
            _snapshot = new EngineSnapshot(people, sliceStates, ghosts, _frameW, _frameH, _paused);
            return _snapshot;
        }
    }

    /// <summary>Keeps one pose per person: of poses that are the same person, the most confident.</summary>
    internal static List<PoseDetection> WithoutDuplicates(IReadOnlyList<PoseDetection> poses)
    {
        var kept = new List<PoseDetection>(poses.Count);
        foreach (var pose in poses.OrderByDescending(p => p.Score))
        {
            if (!kept.Any(k => PoseDetection.SamePerson(k, pose))) kept.Add(pose);
        }

        return kept;
    }
}
