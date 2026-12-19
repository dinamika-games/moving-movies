namespace MovingMovies.Core.Pose;

/// <summary>COCO-17 keypoint indices as produced by RTMO.</summary>
public enum Kp
{
    Nose = 0,
    LeftEye = 1,
    RightEye = 2,
    LeftEar = 3,
    RightEar = 4,
    LeftShoulder = 5,
    RightShoulder = 6,
    LeftElbow = 7,
    RightElbow = 8,
    LeftWrist = 9,
    RightWrist = 10,
    LeftHip = 11,
    RightHip = 12,
    LeftKnee = 13,
    RightKnee = 14,
    LeftAnkle = 15,
    RightAnkle = 16,
}

/// <summary>A keypoint in image pixel coordinates (y grows downwards).</summary>
public readonly record struct Keypoint(float X, float Y, float Score);

/// <summary>Axis-aligned box in image pixel coordinates.</summary>
public readonly record struct Box(float X0, float Y0, float X1, float Y1)
{
    public float Width => X1 - X0;
    public float Height => Y1 - Y0;
    public float CenterX => (X0 + X1) / 2;
    public float CenterY => (Y0 + Y1) / 2;
    public float Area => Math.Max(0, Width) * Math.Max(0, Height);

    public float IoU(Box other)
    {
        float ix = Math.Max(0, Math.Min(X1, other.X1) - Math.Max(X0, other.X0));
        float iy = Math.Max(0, Math.Min(Y1, other.Y1) - Math.Max(Y0, other.Y0));
        float inter = ix * iy;
        float union = Area + other.Area - inter;
        return union <= 0 ? 0 : inter / union;
    }
}

/// <summary>One detected person: a box, its score and the 17 COCO keypoints.</summary>
public sealed record PoseDetection(Box Box, float Score, Keypoint[] Keypoints)
{
    public const int KeypointCount = 17;

    public Keypoint this[Kp kp] => Keypoints[(int)kp];

    /// <summary>
    /// Whether two poses are the same person: their boxes mostly overlap (the smaller one lies
    /// largely inside the other, e.g. a box around the upper body only), or the keypoints both
    /// are sure about lie on top of each other.
    /// </summary>
    public static bool SamePerson(PoseDetection a, PoseDetection b, float threshold = 0.3f)
    {
        float ix = Math.Min(a.Box.X1, b.Box.X1) - Math.Max(a.Box.X0, b.Box.X0);
        float iy = Math.Min(a.Box.Y1, b.Box.Y1) - Math.Max(a.Box.Y0, b.Box.Y0);
        float smaller = Math.Min(a.Box.Area, b.Box.Area);
        if (ix > 0 && iy > 0 && smaller > 0 && ix * iy / smaller >= 0.6f) return true;

        float size = Math.Max(1, Math.Max(Math.Max(a.Box.Width, a.Box.Height), Math.Max(b.Box.Width, b.Box.Height)));
        int shared = 0, close = 0;
        for (int k = 0; k < KeypointCount; k++)
        {
            var p = a.Keypoints[k];
            var q = b.Keypoints[k];
            if (p.Score < threshold || q.Score < threshold) continue;
            shared++;
            float dx = p.X - q.X, dy = p.Y - q.Y;
            if (dx * dx + dy * dy < 0.1f * 0.1f * size * size) close++;
        }

        return shared >= 3 && close * 2 > shared;
    }
}

/// <summary>A packed 8-bit BGR image (stride = Width * 3).</summary>
public sealed record BgrFrame(int Width, int Height, byte[] Data)
{
    public static BgrFrame Create(int width, int height) => new(width, height, new byte[width * height * 3]);
}
