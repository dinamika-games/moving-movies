using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using MovingMovies.App.Processing;
using MovingMovies.Core.Engine;
using MovingMovies.Core.Exercises;
using MovingMovies.Core.Pose;

namespace MovingMovies.App.Views;

/// <summary>
/// The dark feedback picture: dimmed grayscale camera image, thin skeletons and a small
/// status badge per person. Everything is kept dim so it does not disturb in a dark room.
/// </summary>
public sealed class FeedbackView : Control
{
    private static readonly Typeface Face = new("Inter, Segoe UI, Helvetica, Arial");
    // Upper arms and thighs only (shoulder → elbow, hip → knee): the exercises are recognised
    // from elbows and knees, and forearms and shins, which jump around the most, would only distract.
    private static readonly int[,] Bones =
    {
        { 5, 7 }, { 6, 8 }, { 5, 6 }, { 5, 11 }, { 6, 12 }, { 11, 12 },
        { 11, 13 }, { 12, 14 }, { 0, 5 }, { 0, 6 },
    };

    // Barely visible, but visible: dark brown on black, so it does not distract from the movie.
    private static readonly IBrush Skeleton = new SolidColorBrush(Color.FromRgb(38, 24, 13));
    /// <summary>The seat number at the nose: a little brighter than the skeleton, still dark.</summary>
    private static readonly IBrush NumberBrush = new SolidColorBrush(Color.FromRgb(105, 70, 40));
    private static readonly IBrush Ghost = new SolidColorBrush(Color.FromRgb(19, 14, 9));

    // For recordings (--bright-feedback): the same drawing, bright enough to be seen in a GIF.
    private static readonly IBrush BrightSkeleton = new SolidColorBrush(Color.FromRgb(225, 160, 95));
    private static readonly IBrush BrightNumber = new SolidColorBrush(Color.FromRgb(255, 225, 180));

    /// <summary>
    /// Draw the skeleton, the ring and the number bright (command line: --bright-feedback), to
    /// record the feedback for the README. Normally they stay barely visible.
    /// </summary>
    public static bool Bright { get; set; }

    /// <summary>
    /// Time constant (s) with which a drawn skeleton glides towards the newest pose. Poses arrive
    /// ~10 times a second, the screen is redrawn 30 times: without gliding the skeleton jumps.
    /// Only the drawing is smoothed; exercise detection uses the poses as they are.
    /// </summary>
    private const double GlideSeconds = 0.25;

    private readonly Dictionary<int, Keypoint[]> _drawn = new();
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private double _lastRender;
    private static readonly IBrush TextBrush = new SolidColorBrush(Color.FromArgb(170, 170, 150, 120));
    private static readonly IBrush TextDim = new SolidColorBrush(Color.FromArgb(110, 140, 130, 110));

    private WriteableBitmap? _bitmap;
    private long _shownSequence = -1;

    public EngineSnapshot Snapshot { get; set; } = EngineSnapshot.Empty;
    public bool ShowCamera { get; set; } = true;
    public string Status { get; set; } = "";

    /// <summary>Show the technical status line (only while the settings dialog is open).</summary>
    public bool ShowStatus { get; set; }

    /// <summary>Brightness of the camera image (setting, 0..1); the movement ring follows it.</summary>
    public double ImageBrightness { get; set; } = 0.15;
    public float KeypointThreshold { get; set; } = 0.3f;

    public void SetFrame(DisplayFrame? frame)
    {
        if (frame is null || frame.Sequence == _shownSequence) return;
        _shownSequence = frame.Sequence;
        if (_bitmap is null || _bitmap.PixelSize.Width != frame.Width || _bitmap.PixelSize.Height != frame.Height)
        {
            _bitmap?.Dispose();
            _bitmap = new WriteableBitmap(new PixelSize(frame.Width, frame.Height), new Vector(96, 96),
                PixelFormat.Bgra8888, AlphaFormat.Opaque);
        }

        using var fb = _bitmap.Lock();
        int rowBytes = frame.Width * 4;
        for (int y = 0; y < frame.Height; y++)
        {
            System.Runtime.InteropServices.Marshal.Copy(frame.Bgra, y * rowBytes, fb.Address + y * fb.RowBytes, rowBytes);
        }
    }

    public override void Render(DrawingContext ctx)
    {
        var bounds = new Rect(Bounds.Size);
        ctx.FillRectangle(Brushes.Black, bounds);

        int fw = Snapshot.FrameWidth > 0 ? Snapshot.FrameWidth : _bitmap?.PixelSize.Width ?? 0;
        int fh = Snapshot.FrameHeight > 0 ? Snapshot.FrameHeight : _bitmap?.PixelSize.Height ?? 0;
        Rect image = default;
        double scale = 1;
        if (fw > 0 && fh > 0)
        {
            scale = Math.Min(bounds.Width / fw, (bounds.Height - 28) / fh);
            image = new Rect((bounds.Width - fw * scale) / 2, (bounds.Height - 28 - fh * scale) / 2, fw * scale, fh * scale);
            if (ShowCamera && _bitmap is not null)
            {
                ctx.DrawImage(_bitmap, new Rect(_bitmap.Size), image);
            }
        }

        Point Map(Keypoint k) => new(image.X + k.X * scale, image.Y + k.Y * scale);

        // Not (yet) taking part: new detections being confirmed, or too little of the person visible.
        foreach (var ghost in Snapshot.GhostPoses)
        {
            // A faint skeleton on top of a counted person is only a duplicate detection.
            if (Snapshot.People.Any(p => p.SeenNow && PoseDetection.SamePerson(p.Pose, ghost))) continue;
            DrawSkeleton(ctx, ghost, Map, new Pen(Ghost, 1.5));
        }

        double now = _clock.Elapsed.TotalSeconds;
        double k = 1 - Math.Exp(-Math.Clamp(now - _lastRender, 0, 0.5) / GlideSeconds);
        _lastRender = now;
        var alive = new HashSet<int>();
        foreach (var person in Snapshot.People)
        {
            // A person out of sight keeps their seat for a while, but is not drawn for long:
            // their last pose would stay on the screen like a trail. A frame or two without
            // them (a missed detection) must not make the skeleton blink, though.
            if (person.SeenNow) _lastSeen[person.TrackId] = now;
            if (!_lastSeen.TryGetValue(person.TrackId, out double seen) || now - seen > HoldSeconds) continue;
            alive.Add(person.TrackId);
            var pose = person.Pose with { Keypoints = Glide(person.TrackId, person.Pose.Keypoints, k) };
            var pen = new Pen(Bright ? BrightSkeleton : Skeleton, Bright ? 4 : 2.5,
                lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            DrawSkeleton(ctx, pose, Map, pen);
            if ((ChestOf(pose) ?? HeadOf(pose)) is { } anchor)
            {
                var centre = Map(anchor);
                double radius = RingRadius(person.TrackId, pose, scale, now);
                DrawMovementRing(ctx, centre, radius, RingFill(person.TrackId, person.CreditFraction, k));
                DrawText(ctx, person.SeatNumber.ToString(CultureInfo.InvariantCulture), centre - new Point(0, 11), 18,
                    Bright ? BrightNumber : NumberBrush, center: true);
            }
        }

        foreach (var id in _drawn.Keys.Where(id => !alive.Contains(id)).ToList()) _drawn.Remove(id);
        foreach (var id in _ringRadius.Keys.Where(id => !alive.Contains(id)).ToList()) _ringRadius.Remove(id);
        foreach (var id in _ringFill.Keys.Where(id => !alive.Contains(id)).ToList()) _ringFill.Remove(id);
        var tracked = Snapshot.People.Select(p => p.TrackId).ToHashSet();
        foreach (var id in _lastSeen.Keys.Where(id => !tracked.Contains(id)).ToList()) _lastSeen.Remove(id);

        if (fw == 0)
        {
            DrawText(ctx, "Waiting for camera…", new Point(bounds.Width / 2, bounds.Height / 2), 22, TextBrush, center: true);
        }

        if (ShowStatus) DrawText(ctx, Status, new Point(10, bounds.Height - 22), 12, TextDim);
    }

    /// <summary>How long a person who is momentarily not detected is still drawn.</summary>
    private const double HoldSeconds = 0.6;

    private readonly Dictionary<int, double> _lastSeen = new();

    private const int RingSegments = 36;

    /// <summary>Time constant (s) with which the drawn ring follows the credit: no sudden jumps.</summary>
    private const double RingGlideSeconds = 0.6;

    private readonly Dictionary<int, double> _ringFill = new();
    private readonly Dictionary<int, (double Radius, double Time)> _ringRadius = new();

    /// <summary>
    /// Ring size from the shoulder width (steady, unlike the box, which grows and shrinks as
    /// wrists or knees come and go), changed only slowly (time constant 2 s).
    /// </summary>
    private double RingRadius(int trackId, PoseDetection pose, double scale, double now)
    {
        var l = pose[Kp.LeftShoulder];
        var r = pose[Kp.RightShoulder];
        double? target = l.Score >= KeypointThreshold && r.Score >= KeypointThreshold
            ? Math.Clamp(Math.Abs(l.X - r.X) * scale * 0.45, 34, 160)
            : null;
        if (!_ringRadius.TryGetValue(trackId, out var last))
        {
            last = (target ?? 40, now);
        }
        else if (target is { } t)
        {
            double k = 1 - Math.Exp(-Math.Clamp(now - last.Time, 0, 0.5) / 2.0);
            last = (last.Radius + (t - last.Radius) * k, now);
        }
        else
        {
            last = (last.Radius, now);
        }

        _ringRadius[trackId] = last;
        return last.Radius;
    }
    /// <summary>
    /// Grey of a lit segment: clearly, but not much, brighter than the dimmed camera image (whose
    /// mean grey is about 110 × <see cref="ImageBrightness"/> after the auto brightness), never
    /// glaring. Unlit segments are about a third of that.
    /// </summary>
    private (IBrush Full, IBrush Empty) RingBrushes()
    {
        // At image brightness 0.6: lit 105 (120 was too bright, 81 vanished in the picture).
        byte full = Bright ? (byte)235 : (byte)Math.Clamp(100 * ImageBrightness + 45, 55, 125);
        byte empty = Bright ? (byte)70 : (byte)Math.Max(18, full * 0.35);
        return (new SolidColorBrush(Color.FromRgb(full, full, full)), new SolidColorBrush(Color.FromRgb(empty, empty, empty)));
    }

    /// <summary>
    /// A grey ring of solid segments around the nose, filled clockwise from the top: the more the
    /// person moved lately (their banked credit), the more segments are lit.
    /// </summary>
    /// <summary>The drawn fill of a person's ring, gliding towards the credit.</summary>
    private double RingFill(int trackId, double target, double frameK)
    {
        // frameK is the skeleton's glide step for this frame; derive the ring's own from it.
        double dt = -Math.Log(1 - Math.Min(frameK, 0.999999)) * GlideSeconds;
        bool has = _ringFill.TryGetValue(trackId, out var last);
        // Filling glides quicker than emptying: earning should feel faster than losing.
        double k = 1 - Math.Exp(-dt / (target > last ? RingGlideSeconds / 2 : RingGlideSeconds));
        double fill = has ? last + (target - last) * k : target;
        _ringFill[trackId] = fill;
        return fill;
    }

    private void DrawMovementRing(DrawingContext ctx, Point centre, double radius, double fraction)
    {
        var (ringFull, ringEmpty) = RingBrushes();
        var fullColor = ((ISolidColorBrush)ringFull).Color;
        var emptyColor = ((ISolidColorBrush)ringEmpty).Color;
        double lit = Math.Clamp(fraction, 0, 1) * RingSegments;
        double outer = radius, inner = radius * 0.6;
        double step = 2 * Math.PI / RingSegments;
        double gap = step * 0.2;
        Point At(double r, double a) => new(centre.X + r * Math.Cos(a), centre.Y + r * Math.Sin(a));
        for (int i = 0; i < RingSegments; i++)
        {
            double a0 = -Math.PI / 2 + i * step + gap / 2;
            double a1 = a0 + step - gap;
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(At(outer, a0), isFilled: true);
                g.ArcTo(At(outer, a1), new Size(outer, outer), 0, isLargeArc: false, SweepDirection.Clockwise);
                g.LineTo(At(inner, a1));
                g.ArcTo(At(inner, a0), new Size(inner, inner), 0, isLargeArc: false, SweepDirection.CounterClockwise);
                g.EndFigure(isClosed: true);
            }

            // The segment at the edge fades between unlit and lit, so the ring moves smoothly.
            double t = Math.Clamp(lit - i, 0, 1);
            IBrush brush = t >= 1 ? ringFull : t <= 0 ? ringEmpty : new SolidColorBrush(Color.FromRgb(
                (byte)(emptyColor.R + (fullColor.R - emptyColor.R) * t),
                (byte)(emptyColor.G + (fullColor.G - emptyColor.G) * t),
                (byte)(emptyColor.B + (fullColor.B - emptyColor.B) * t)));
            ctx.DrawGeometry(brush, null, geometry);
        }
    }

    /// <summary>
    /// The middle of the chest: between the shoulders, a bit below them (a quarter of the way to
    /// the hips, or 0.4 shoulder widths without hips); null without both shoulders.
    /// </summary>
    private Keypoint? ChestOf(PoseDetection pose)
    {
        var l = pose[Kp.LeftShoulder];
        var r = pose[Kp.RightShoulder];
        if (l.Score < KeypointThreshold || r.Score < KeypointThreshold) return null;
        float x = (l.X + r.X) / 2, y = (l.Y + r.Y) / 2;
        var hips = new[] { pose[Kp.LeftHip], pose[Kp.RightHip] }.Where(h => h.Score >= KeypointThreshold).ToList();
        float down = hips.Count > 0 && hips.Average(h => h.Y) > y
            ? 0.25f * (hips.Average(h => h.Y) - y)
            : 0.4f * Math.Abs(l.X - r.X);
        return new Keypoint(x, y + down, 1);
    }

    /// <summary>The nose, else the middle of the visible eyes and ears; null if none is visible.</summary>
    private Keypoint? HeadOf(PoseDetection pose)
    {
        if (pose[Kp.Nose].Score >= KeypointThreshold) return pose[Kp.Nose];
        var parts = new[] { Kp.LeftEye, Kp.RightEye, Kp.LeftEar, Kp.RightEar }
            .Select(kp => pose[kp]).Where(p => p.Score >= KeypointThreshold).ToList();
        return parts.Count == 0 ? null : new Keypoint(parts.Average(p => p.X), parts.Average(p => p.Y), 1);
    }

    /// <summary>Moves the drawn keypoints of a person a step <paramref name="k"/> towards the target.</summary>
    private Keypoint[] Glide(int trackId, Keypoint[] target, double k)
    {
        if (!_drawn.TryGetValue(trackId, out var drawn))
        {
            drawn = (Keypoint[])target.Clone();
            _drawn[trackId] = drawn;
            return drawn;
        }

        for (int i = 0; i < target.Length; i++)
        {
            var t = target[i];
            var d = drawn[i];
            // A keypoint that just (re)appeared starts where it is instead of flying in.
            drawn[i] = t.Score < KeypointThreshold || d.Score < KeypointThreshold
                ? t
                : new Keypoint((float)(d.X + (t.X - d.X) * k), (float)(d.Y + (t.Y - d.Y) * k), t.Score);
        }

        return drawn;
    }

    private void DrawSkeleton(DrawingContext ctx, PoseDetection pose, Func<Keypoint, Point> map, Pen pen)
    {
        var k = pose.Keypoints;
        for (int b = 0; b < Bones.GetLength(0); b++)
        {
            var a = k[Bones[b, 0]];
            var c = k[Bones[b, 1]];
            if (a.Score < KeypointThreshold || c.Score < KeypointThreshold) continue;
            ctx.DrawLine(pen, map(a), map(c));
        }

        var head = k[(int)Kp.Nose];
        if (head.Score >= KeypointThreshold) ctx.DrawEllipse(null, pen, map(head), 6, 6);
    }

    private static void DrawText(DrawingContext ctx, string text, Point at, double size, IBrush brush, bool center = false)
    {
        if (string.IsNullOrEmpty(text)) return;
        var ft = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, size, brush);
        ctx.DrawText(ft, center ? new Point(at.X - ft.Width / 2, at.Y) : at);
    }
}
