using MovingMovies.Core.Pose;
using MovingMovies.Vision.Pose;
using SkiaSharp;

namespace MovingMovies.Vision.Tests;

public class PoseFollowerTests
{
    private static BgrFrame LoadAstronaut()
    {
        using var bitmap = SKBitmap.Decode(Path.Combine(AppContext.BaseDirectory, "data", "astronaut_640x480.png"));
        using var rgba = bitmap.Copy(SKColorType.Rgba8888);
        var frame = BgrFrame.Create(rgba.Width, rgba.Height);
        var px = rgba.GetPixelSpan();
        for (int i = 0, j = 0; i < px.Length; i += 4, j += 3)
        {
            frame.Data[j] = px[i + 2];
            frame.Data[j + 1] = px[i + 1];
            frame.Data[j + 2] = px[i];
        }

        return frame;
    }

    private static PoseFollower NewFollower() => new(
        new RtmoEstimator(ModelCatalog.Resolve(ModelCatalog.RtmoT), 2),
        new RtmPoseTracker(ModelCatalog.Resolve(ModelCatalog.RtmPoseT)));

    [Fact]
    public void FollowsThePersonRtmoFound()
    {
        var frame = LoadAstronaut();
        using var reference = new RtmoEstimator(ModelCatalog.Resolve(ModelCatalog.RtmoT));
        var found = Assert.Single(reference.Estimate(frame));

        using var follower = NewFollower();
        IReadOnlyList<PoseDetection> poses = [];
        for (int i = 0; i < 40; i++)
        {
            poses = follower.Process(frame, i / 15.0);
            Thread.Sleep(20); // let the background detection finish now and then
        }

        var pose = Assert.Single(poses);
        // The two models disagree by a few percent of the body, as much as RTMO-t and RTMO-s do.
        int compared = 0;
        float sum = 0;
        for (int k = 0; k < PoseDetection.KeypointCount; k++)
        {
            // Keypoints both are sure about (the wrists holding the helmet are a guess for either).
            if (found.Keypoints[k].Score < 0.5f || pose.Keypoints[k].Score < 0.5f) continue;
            compared++;
            float dx = pose.Keypoints[k].X - found.Keypoints[k].X;
            float dy = pose.Keypoints[k].Y - found.Keypoints[k].Y;
            float d = MathF.Sqrt(dx * dx + dy * dy);
            sum += d;
            Assert.True(d < 0.12f * found.Box.Height, $"{(Kp)k} is {d:F1} px off");
        }

        Assert.True(compared >= 5);
        Assert.True(sum / compared < 0.04f * found.Box.Height, $"keypoints are {sum / compared:F1} px off on average");
    }

    [Fact]
    public void AnEmptyPictureHasNobody()
    {
        var frame = BgrFrame.Create(640, 480);
        Array.Fill(frame.Data, (byte)90);
        using var follower = NewFollower();
        for (int i = 0; i < 20; i++)
        {
            Assert.Empty(follower.Process(frame, i / 15.0));
            Thread.Sleep(10);
        }
    }

    [Fact]
    public void FollowBoxHasTheInputAspectAndNeedsEnoughKeypoints()
    {
        var keypoints = new Keypoint[PoseDetection.KeypointCount];
        for (int k = 0; k < keypoints.Length; k++) keypoints[k] = new Keypoint(100 + k * 10, 200, k < 6 ? 0.9f : 0.1f);
        var box = RtmPoseTracker.FollowBox(keypoints, 0.5f, 5);
        Assert.NotNull(box);
        Assert.Equal(RtmPoseTracker.InputHeight / (float)RtmPoseTracker.InputWidth, box.Value.Height / box.Value.Width, 3);
        Assert.Equal(125, box.Value.CenterX, 1); // keypoints 0..5 at x 100..150
        Assert.Null(RtmPoseTracker.FollowBox(keypoints, 0.5f, 7));
    }
}
