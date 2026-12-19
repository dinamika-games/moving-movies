namespace MovingMovies.Core.Tracking;

/// <summary>A horizontal part of the movie screen, in normalised coordinates [0, 1].</summary>
public readonly record struct Slice(int TrackId, double X0, double X1)
{
    public double Width => X1 - X0;
}

/// <summary>
/// Splits the screen into equal slices in seating order (left to right in the — possibly
/// mirrored — camera image) and animates the edges so slices glide when people come or go.
/// </summary>
public sealed class SeatLayout
{
    private readonly Dictionary<int, (double X0, double X1)> _current = new();

    /// <summary>Time constant of the edge animation in seconds.</summary>
    public double SmoothingSeconds { get; set; } = 0.6;

    public static IReadOnlyList<Slice> Targets(IEnumerable<(int TrackId, double CenterX)> people)
    {
        var ordered = people.OrderBy(p => p.CenterX).ThenBy(p => p.TrackId).ToList();
        var result = new List<Slice>(ordered.Count);
        for (int i = 0; i < ordered.Count; i++)
        {
            result.Add(new Slice(ordered[i].TrackId, (double)i / ordered.Count, (double)(i + 1) / ordered.Count));
        }

        return result;
    }

    public IReadOnlyList<Slice> Update(IEnumerable<(int TrackId, double CenterX)> people, double dt)
    {
        var targets = Targets(people);
        double k = SmoothingSeconds <= 0 ? 1 : 1 - Math.Exp(-dt / SmoothingSeconds);

        var alive = new HashSet<int>();
        var result = new List<Slice>(targets.Count);
        foreach (var t in targets)
        {
            alive.Add(t.TrackId);
            if (!_current.TryGetValue(t.TrackId, out var cur))
            {
                // New person: grow out of the middle of its target slice.
                double mid = (t.X0 + t.X1) / 2;
                cur = (mid, mid);
            }

            cur = (cur.X0 + (t.X0 - cur.X0) * k, cur.X1 + (t.X1 - cur.X1) * k);
            _current[t.TrackId] = cur;
            result.Add(new Slice(t.TrackId, cur.X0, cur.X1));
        }

        foreach (var id in _current.Keys.Where(id => !alive.Contains(id)).ToList()) _current.Remove(id);

        // Close the gaps the animation leaves: neighbours share an edge, outer edges stick to 0 and 1.
        var edges = new double[result.Count + 1];
        edges[0] = 0;
        edges[result.Count] = 1;
        for (int i = 1; i < result.Count; i++) edges[i] = (result[i - 1].X1 + result[i].X0) / 2;
        for (int i = 0; i < result.Count; i++) result[i] = result[i] with { X0 = edges[i], X1 = edges[i + 1] };

        return result;
    }
}
