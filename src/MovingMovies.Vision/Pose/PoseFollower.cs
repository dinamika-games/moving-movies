using MovingMovies.Core.Pose;

namespace MovingMovies.Vision.Pose;

/// <summary>
/// Finds all persons with the slow RTMO about four times a second, in the background, and
/// follows each found person on every frame with the fast RTMPose-t.
/// </summary>
/// <remarks>
/// <para>
/// RTMO looks at the whole picture (~70 ms for RTMO-t on a laptop CPU), RTMPose-t only at the
/// box around one person (~13 ms). Running RTMO on every frame capped the app at ~10 fps; this
/// way the frame rate is set by the camera and the number of persons.
/// </para>
/// <para>
/// When a detection arrives it is matched to the followed persons by box overlap: a matched
/// person is re-centred on the detection (so a box cannot drift off), an unmatched detection
/// starts a new person, and a person no detection confirmed for <see cref="ConfirmSeconds"/>
/// is dropped (a box stuck on a cushion). The detection is a few frames old when it arrives,
/// which is fine for slow, seated exercises.
/// </para>
/// <para>Not thread-safe: call <see cref="Process"/> from one thread.</para>
/// </remarks>
public sealed class PoseFollower : IDisposable
{
    private sealed class Follow
    {
        public Box Box;      // where to look in the next frame
        public Box PoseBox;  // around the keypoints found last, to compare with detections
        public PoseDetection? Pose; // found last
        public double ConfirmedAt;
    }

    private readonly RtmoEstimator _finder;
    private readonly RtmPoseTracker _tracker;
    private readonly List<Follow> _follows = [];
    private Task<IReadOnlyList<PoseDetection>>? _detection;
    private double _detectedAt = double.NegativeInfinity;

    /// <summary>Run RTMO this often (seconds), if it is not still busy.</summary>
    public double DetectSeconds { get; set; } = 0.25;

    /// <summary>Drop a followed person that no detection confirmed for this long (seconds).</summary>
    public double ConfirmSeconds { get; set; } = 2.0;

    /// <summary>A detection and a followed person overlapping at least this much are the same person.</summary>
    public float MatchIoU { get; set; } = 0.3f;

    /// <summary>At most this many persons are followed.</summary>
    public int MaxPersons { get; set; } = 8;

    /// <summary>Milliseconds of the last RTMO run (background) and of the last tracking step.</summary>
    public (double DetectMs, double TrackMs) Timing => (_detectMs, _trackMs);

    private double _detectMs;
    private double _trackMs;

    public PoseFollower(RtmoEstimator finder, RtmPoseTracker tracker)
    {
        _finder = finder;
        _tracker = tracker;
    }

    /// <summary>Input width of the detector (for choosing the decode size).</summary>
    public int InputWidth => _finder.InputWidth;

    /// <summary>Score threshold of the detector's persons.</summary>
    public float ScoreThreshold
    {
        get => _finder.ScoreThreshold;
        set => _finder.ScoreThreshold = value;
    }

    /// <summary>Number of persons followed now.</summary>
    public int Count => _follows.Count;

    /// <summary>
    /// The poses in <paramref name="frame"/>. <paramref name="now"/> is in seconds, on any clock
    /// that only goes forward. The frame must not be changed afterwards (RTMO may still read it).
    /// </summary>
    public IReadOnlyList<PoseDetection> Process(BgrFrame frame, double now)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var poses = new List<PoseDetection>(_follows.Count);
        for (int i = _follows.Count - 1; i >= 0; i--)
        {
            var follow = _follows[i];
            var result = _tracker.Track(frame, follow.Box);
            if (result is null || now - follow.ConfirmedAt > ConfirmSeconds)
            {
                _follows.RemoveAt(i);
                continue;
            }

            follow.Box = result.Value.Next;
            follow.PoseBox = result.Value.Pose.Box;
            follow.Pose = result.Value.Pose;
            poses.Add(result.Value.Pose);
        }

        poses.Reverse();
        RemoveDuplicates(poses);
        _trackMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;

        if (_detection is { IsCompleted: true })
        {
            var found = _detection.IsCompletedSuccessfully ? _detection.Result : [];
            _detection = null;
            Merge(found, poses, now);
        }

        if (_detection is null && now - _detectedAt >= DetectSeconds)
        {
            _detectedAt = now;
            _detection = Task.Run(() =>
            {
                var t = System.Diagnostics.Stopwatch.GetTimestamp();
                var found = _finder.Estimate(frame);
                _detectMs = System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds;
                return found;
            });
        }

        return poses;
    }

    /// <summary>Re-centres matched persons on the detections and starts following new ones.</summary>
    private void Merge(IReadOnlyList<PoseDetection> found, List<PoseDetection> poses, double now)
    {
        var taken = new bool[_follows.Count];
        foreach (var detection in found.OrderByDescending(d => d.Score))
        {
            var seed = _tracker.SeedBox(detection);
            if (seed is null) continue;

            int best = -1;
            float bestIoU = MatchIoU;
            for (int i = 0; i < _follows.Count; i++)
            {
                if (i < taken.Length && taken[i]) continue;
                float iou = detection.Box.IoU(_follows[i].PoseBox);
                // A box around part of the body overlaps the detection little, but is the same person.
                if (_follows[i].Pose is { } last && PoseDetection.SamePerson(detection, last)) iou = Math.Max(iou, 0.99f);
                if (iou >= bestIoU)
                {
                    bestIoU = iou;
                    best = i;
                }
            }

            if (best >= 0)
            {
                taken[best] = true;
                _follows[best].Box = seed.Value;
                _follows[best].PoseBox = detection.Box;
                _follows[best].Pose = detection;
                _follows[best].ConfirmedAt = now;
            }
            else if (_follows.Count < MaxPersons)
            {
                _follows.Add(new Follow { Box = seed.Value, PoseBox = detection.Box, Pose = detection, ConfirmedAt = now });
                // Shown right away; tracked from the next frame on.
                if (!poses.Any(p => PoseDetection.SamePerson(p, detection))) poses.Add(detection);
            }
        }
    }

    /// <summary>Two boxes that slid onto the same person (or one onto part of them): keep the more confident one.</summary>
    private void RemoveDuplicates(List<PoseDetection> poses)
    {
        // poses[i] belongs to _follows[i] here.
        for (int i = poses.Count - 1; i >= 0; i--)
        {
            for (int j = 0; j < i; j++)
            {
                if (!PoseDetection.SamePerson(poses[i], poses[j])) continue;
                int drop = poses[i].Score <= poses[j].Score ? i : j;
                poses.RemoveAt(drop);
                _follows.RemoveAt(drop);
                i = poses.Count; // start over
                break;
            }
        }
    }

    public void Dispose()
    {
        try
        {
            _detection?.Wait();
        }
        catch (AggregateException)
        {
            // A failed detection is only a missed one.
        }

        _tracker.Dispose();
        _finder.Dispose();
    }
}
