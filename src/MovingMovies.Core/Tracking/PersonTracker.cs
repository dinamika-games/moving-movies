using MovingMovies.Core.Pose;

namespace MovingMovies.Core.Tracking;

public sealed class Track
{
    internal Track(int id, PoseDetection pose, double time)
    {
        Id = id;
        Pose = pose;
        SmoothedBox = pose.Box;
        FirstSeen = time;
        LastSeen = time;
        Hits = 1;
    }

    public int Id { get; }
    public PoseDetection Pose { get; internal set; }
    public Box SmoothedBox { get; internal set; }
    public double FirstSeen { get; }
    public double LastSeen { get; internal set; }
    public int Hits { get; internal set; }
    public bool Confirmed { get; internal set; }

    /// <summary>True when the track got a detection in the most recent frame.</summary>
    public bool SeenNow { get; internal set; }
}

/// <summary>
/// Minimal tracker for people sitting on a sofa: greedy matching on IoU, falling back to
/// centre distance (relative to box size) so short occlusions and small shifts keep the id.
/// </summary>
public sealed class PersonTracker
{
    private readonly List<Track> _tracks = [];
    private int _nextId = 1;

    public int ConfirmFrames { get; set; } = 5;
    public double LostTimeoutSeconds { get; set; } = 30;

    /// <summary>Unconfirmed tracks are dropped much faster than confirmed ones.</summary>
    public double TentativeTimeoutSeconds { get; set; } = 1.0;

    /// <summary>
    /// An unclaimed detection whose centre is within this many box sizes of a lost confirmed
    /// track continues that track.
    /// </summary>
    public double ReconnectDistance { get; set; } = 1.5;

    public IReadOnlyList<Track> Tracks => _tracks;

    public IEnumerable<Track> ConfirmedTracks => _tracks.Where(t => t.Confirmed);

    public void Update(IReadOnlyList<PoseDetection> detections, double time)
    {
        foreach (var t in _tracks) t.SeenNow = false;

        var pairs = new List<(double Cost, Track Track, int Det)>();
        for (int d = 0; d < detections.Count; d++)
        {
            var box = detections[d].Box;
            foreach (var t in _tracks)
            {
                double iou = t.SmoothedBox.IoU(box);
                double scale = Math.Max(1, Math.Max(t.SmoothedBox.Width, t.SmoothedBox.Height));
                double dist = Math.Sqrt(Sq(t.SmoothedBox.CenterX - box.CenterX) + Sq(t.SmoothedBox.CenterY - box.CenterY)) / scale;
                if (iou < 0.1 && dist > 0.6) continue;
                pairs.Add((dist - iou, t, d));
            }
        }

        var usedTracks = new HashSet<Track>();
        var usedDets = new HashSet<int>();
        foreach (var (_, track, d) in pairs.OrderBy(p => p.Cost))
        {
            if (usedTracks.Contains(track) || usedDets.Contains(d)) continue;
            usedTracks.Add(track);
            usedDets.Add(d);
            var det = detections[d];
            track.Pose = det;
            track.SmoothedBox = Lerp(track.SmoothedBox, det.Box, 0.3f);
            track.LastSeen = time;
            track.Hits++;
            track.SeenNow = true;
            if (track.Hits >= ConfirmFrames) track.Confirmed = true;
        }

        // People on a sofa do not teleport: a detection nobody claimed belongs to the nearest
        // confirmed track that lost its person (e.g. the pose jumped), rather than to a new
        // person, who would take a seat of their own while the old one is kept for a while.
        foreach (int d in Enumerable.Range(0, detections.Count).Where(d => !usedDets.Contains(d)).ToList())
        {
            var box = detections[d].Box;
            var lost = _tracks
                .Where(t => t.Confirmed && !usedTracks.Contains(t))
                .Select(t => (Track: t, Dist: Math.Sqrt(Sq(t.SmoothedBox.CenterX - box.CenterX) + Sq(t.SmoothedBox.CenterY - box.CenterY)) /
                                             Math.Max(1, Math.Max(t.SmoothedBox.Width, t.SmoothedBox.Height))))
                .Where(x => x.Dist < ReconnectDistance)
                .OrderBy(x => x.Dist)
                .FirstOrDefault();
            if (lost.Track is null) continue;
            usedTracks.Add(lost.Track);
            usedDets.Add(d);
            lost.Track.Pose = detections[d];
            lost.Track.SmoothedBox = detections[d].Box;
            lost.Track.LastSeen = time;
            lost.Track.Hits++;
            lost.Track.SeenNow = true;
        }

        for (int d = 0; d < detections.Count; d++)
        {
            if (usedDets.Contains(d)) continue;
            var track = new Track(_nextId++, detections[d], time) { SeenNow = true };
            if (ConfirmFrames <= 1) track.Confirmed = true;
            _tracks.Add(track);
        }

        _tracks.RemoveAll(t => time - t.LastSeen > (t.Confirmed ? LostTimeoutSeconds : TentativeTimeoutSeconds));
    }

    private static double Sq(double v) => v * v;

    private static Box Lerp(Box a, Box b, float k) => new(
        a.X0 + (b.X0 - a.X0) * k,
        a.Y0 + (b.Y0 - a.Y0) * k,
        a.X1 + (b.X1 - a.X1) * k,
        a.Y1 + (b.Y1 - a.Y1) * k);
}
