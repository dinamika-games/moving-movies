using MovingMovies.Core.Pose;

namespace MovingMovies.Core.Tests;

/// <summary>
/// Builds synthetic seated poses (image coordinates, y down). Torso length is 100 px,
/// shoulder width 80 px, so thresholds expressed in torso lengths map to 100 px.
/// </summary>
internal sealed class PoseFactory
{
    public float CenterX { get; init; } = 320;
    public float ShoulderY { get; init; } = 150;

    public Dictionary<Kp, (float X, float Y, float Score)> Points { get; } = new();

    public PoseFactory()
    {
    }

    public static PoseFactory Seated(float centerX = 320) => new PoseFactory { CenterX = centerX }.Reset();

    public PoseFactory Reset()
    {
        float cx = CenterX, sy = ShoulderY;
        Set(Kp.Nose, cx, sy - 50);
        Set(Kp.LeftEye, cx - 8, sy - 58);
        Set(Kp.RightEye, cx + 8, sy - 58);
        Set(Kp.LeftEar, cx - 16, sy - 55);
        Set(Kp.RightEar, cx + 16, sy - 55);
        Set(Kp.LeftShoulder, cx - 40, sy);
        Set(Kp.RightShoulder, cx + 40, sy);
        Set(Kp.LeftElbow, cx - 45, sy + 60);
        Set(Kp.RightElbow, cx + 45, sy + 60);
        Set(Kp.LeftWrist, cx - 30, sy + 100);  // hands on the lap
        Set(Kp.RightWrist, cx + 30, sy + 100);
        Set(Kp.LeftHip, cx - 30, sy + 100);
        Set(Kp.RightHip, cx + 30, sy + 100);
        Set(Kp.LeftKnee, cx - 35, sy + 140);    // thighs towards the camera
        Set(Kp.RightKnee, cx + 35, sy + 140);
        Set(Kp.LeftAnkle, cx - 35, sy + 230);   // shins hanging down
        Set(Kp.RightAnkle, cx + 35, sy + 230);
        return this;
    }

    public PoseFactory Set(Kp kp, float x, float y, float score = 0.9f)
    {
        Points[kp] = (x, y, score);
        return this;
    }

    public PoseFactory Move(Kp kp, float dx, float dy)
    {
        var p = Points[kp];
        Points[kp] = (p.X + dx, p.Y + dy, p.Score);
        return this;
    }

    public PoseFactory Hide(Kp kp)
    {
        var p = Points[kp];
        Points[kp] = (p.X, p.Y, 0.05f);
        return this;
    }

    public PoseDetection Build()
    {
        var kps = new Keypoint[17];
        foreach (var (kp, p) in Points) kps[(int)kp] = new Keypoint(p.X, p.Y, p.Score);
        float minX = kps.Min(k => k.X) - 10, maxX = kps.Max(k => k.X) + 10;
        float minY = kps.Min(k => k.Y) - 10, maxY = kps.Max(k => k.Y) + 10;
        return new PoseDetection(new Box(minX, minY, maxX, maxY), 0.95f, kps);
    }

    // ---- Exercise poses -------------------------------------------------------------------

    public static PoseDetection Rest(float cx = 320) => Seated(cx).Build();

    public static PoseDetection ArmsClosed(float cx = 320) => Seated(cx)
        .Set(Kp.LeftWrist, cx - 15, 200).Set(Kp.RightWrist, cx + 15, 200).Build();

    public static PoseDetection ArmsOpen(float cx = 320) => Seated(cx)
        .Set(Kp.LeftWrist, cx - 120, 180).Set(Kp.RightWrist, cx + 120, 180).Build();

    public static PoseDetection ArmsUp(float cx = 320) => Seated(cx)
        .Set(Kp.LeftWrist, cx - 45, 50).Set(Kp.RightWrist, cx + 45, 50).Build();

    public static PoseDetection LeftArmUp(float cx = 320) => Seated(cx)
        .Set(Kp.LeftWrist, cx - 45, 50).Build();

    /// <summary>Pulled down: hands next to the head, wrists just above shoulder height.</summary>
    public static PoseDetection PulledDown(float cx = 320) => Seated(cx)
        .Set(Kp.LeftElbow, cx - 70, 170).Set(Kp.RightElbow, cx + 70, 170)
        .Set(Kp.LeftWrist, cx - 60, 140).Set(Kp.RightWrist, cx + 60, 140).Build();

    /// <summary>Head turned: the face (nose, eyes, ears) shifted sideways by <paramref name="dx"/> px.</summary>
    public static PoseDetection HeadTurned(float dx, float cx = 320) => Seated(cx)
        .Move(Kp.Nose, dx, 0).Move(Kp.LeftEye, dx, 0).Move(Kp.RightEye, dx, 0).Build();

    /// <summary>Head tilted: one eye <paramref name="dy"/> px lower than the other, the nose in place.</summary>
    public static PoseDetection HeadTilted(float dy, float cx = 320) => Seated(cx)
        .Move(Kp.LeftEye, 0, -dy / 2).Move(Kp.RightEye, 0, dy / 2).Build();

    /// <summary>
    /// Wings out: arms stretched sideways at shoulder height. <paramref name="foreshortening"/>
    /// below 1 squeezes them horizontally, as seen from 45° (0.7).
    /// </summary>
    public static PoseDetection WingsOut(float foreshortening = 1, float cx = 320) => Seated(cx)
        .Set(Kp.LeftElbow, cx - 40 - 50 * foreshortening, 152).Set(Kp.RightElbow, cx + 40 + 50 * foreshortening, 152)
        .Set(Kp.LeftWrist, cx - 40 - 95 * foreshortening, 155).Set(Kp.RightWrist, cx + 40 + 95 * foreshortening, 155).Build();

    /// <summary>Wings down: arms hanging at the sides (not on the lap).</summary>
    public static PoseDetection WingsDown(float foreshortening = 1, float cx = 320) => Seated(cx)
        .Set(Kp.LeftElbow, cx - 40 - 8 * foreshortening, 205).Set(Kp.RightElbow, cx + 40 + 8 * foreshortening, 205)
        .Set(Kp.LeftWrist, cx - 40 - 12 * foreshortening, 245).Set(Kp.RightWrist, cx + 40 + 12 * foreshortening, 245).Build();

    /// <summary>
    /// Curled forward: the head and shoulders come down <paramref name="dy"/> px towards the hips
    /// (and <paramref name="dx"/> px sideways, as seen from the side).
    /// </summary>
    public static PoseDetection Curled(float dy = 35, float cx = 320, float dx = 0)
    {
        var f = Seated(cx);
        foreach (var kp in new[] { Kp.Nose, Kp.LeftEye, Kp.RightEye, Kp.LeftEar, Kp.RightEar, Kp.LeftShoulder, Kp.RightShoulder, Kp.LeftElbow, Kp.RightElbow })
        {
            f.Move(kp, dx, dy);
        }

        return f.Build();
    }

    public static PoseDetection LeftKneeUp(float cx = 320) => Seated(cx)
        .Move(Kp.LeftKnee, 0, -40).Move(Kp.LeftAnkle, 0, -40).Build();

    public static PoseDetection LegsStretched(float cx = 320) => Seated(cx)
        .Move(Kp.LeftAnkle, 0, -75).Move(Kp.RightAnkle, 0, -75).Build();
}
