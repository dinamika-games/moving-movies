using MovingMovies.Core.Config;
using MovingMovies.Core.Engine;
using MovingMovies.Core.Exercises;
using MovingMovies.Core.Pose;

namespace MovingMovies.Core.Tests;

public class SmoothingAndVisibilityTests
{
    private static readonly DetectionSettings D = new();

    // ---- 1€ filter ----------------------------------------------------------------------

    [Fact]
    public void FilterReducesJitterWhileStill()
    {
        var f = new OneEuroFilter(D.SmoothingMinCutoff, D.SmoothingBeta);
        var rng = new Random(1);
        double rawVar = 0, filteredVar = 0;
        int n = 0;
        for (int i = 0; i < 200; i++)
        {
            double noise = (rng.NextDouble() - 0.5) * 0.02; // ±1% of the frame height
            double y = f.Filter(0.5 + noise, i / 8.0);
            if (i < 20) continue;
            rawVar += noise * noise;
            filteredVar += (y - 0.5) * (y - 0.5);
            n++;
        }

        Assert.True(filteredVar / n < rawVar / n * 0.4, $"filtered {filteredVar / n} vs raw {rawVar / n}");
    }

    [Fact]
    public void FilterFollowsAFastMoveQuickly()
    {
        // An arm raise: 40 % of the frame height within a quarter second, at 8 fps.
        var f = new OneEuroFilter(D.SmoothingMinCutoff, D.SmoothingBeta);
        double t = 0, y = 0;
        for (int i = 0; i < 16; i++, t += 0.125) y = f.Filter(0.8, t);
        for (int i = 0; i < 2; i++, t += 0.125) y = f.Filter(0.6 - 0.2 * i, t);
        for (int i = 0; i < 3; i++, t += 0.125) y = f.Filter(0.4, t);
        Assert.InRange(y, 0.4, 0.47); // within 0.375 s of reaching the top, less than 7 % left
    }

    [Fact]
    public void SmootherRestartsAKeypointAfterAGap()
    {
        var smoother = new KeypointSmoother(1, 0, 1, 0.3f);
        var at100 = PoseFactory.Seated().Set(Kp.Nose, 100, 100).Build();
        var at300 = PoseFactory.Seated().Set(Kp.Nose, 300, 100).Build();
        var hidden = PoseFactory.Seated().Set(Kp.Nose, 100, 100, score: 0).Build();

        for (int i = 0; i < 10; i++) smoother.Smooth(at100, i * 0.1, 480);
        // Two seconds without the nose, then it reappears elsewhere: no gliding from 100.
        for (int i = 0; i < 20; i++) smoother.Smooth(hidden, 1 + i * 0.1, 480);
        var p = smoother.Smooth(at300, 3.1, 480);
        Assert.Equal(300, p[Kp.Nose].X, 1);
    }

    [Fact]
    public void SmootherLeavesInvisibleKeypointsAlone()
    {
        var smoother = new KeypointSmoother(1, 0, 1, 0.3f);
        var pose = PoseFactory.Seated().Set(Kp.LeftAnkle, 123, 456, score: 0.1f).Build();
        var p = smoother.Smooth(pose, 0, 480);
        Assert.Equal(pose[Kp.LeftAnkle], p[Kp.LeftAnkle]);
    }

    [Fact]
    public void RepsStillCountThroughTheEngineWithSmoothing()
    {
        var settings = new Settings();
        settings.Detection.ConfirmFrames = 1;
        var engine = new MotionEngine(settings);
        double t = 0;
        const double dt = 1 / 8.0; // a dim-room webcam
        for (int i = 0; i < 16; i++, t += dt) engine.OnPoses([PoseFactory.Rest()], 640, 480, t);
        for (int rep = 0; rep < 5; rep++)
        {
            for (int i = 0; i < 8; i++, t += dt) engine.OnPoses([PoseFactory.ArmsUp()], 640, 480, t);
            for (int i = 0; i < 8; i++, t += dt) engine.OnPoses([PoseFactory.Rest()], 640, 480, t);
        }

        var person = Assert.Single(engine.Tick(dt).People);
        Assert.Equal(5, person.Reps[Exercise.ArmRaise]);
    }

    // ---- Too little visible -----------------------------------------------------------------

    private static PoseDetection Only(params Kp[] visible)
    {
        var pose = PoseFactory.Rest();
        var kps = pose.Keypoints.Select((k, i) => visible.Contains((Kp)i) ? k : k with { Score = 0.05f }).ToArray();
        return pose with { Keypoints = kps };
    }

    [Fact]
    public void AHeadAloneIsNotAPerson()
    {
        Assert.False(Visibility.IsSufficient(Only(Kp.Nose, Kp.LeftEye, Kp.RightEye, Kp.LeftEar, Kp.RightEar), D));
    }

    [Fact]
    public void FewKeypointsAreNotAPerson()
    {
        Assert.False(Visibility.IsSufficient(Only(Kp.LeftShoulder, Kp.LeftWrist, Kp.RightWrist), D));
    }

    [Fact]
    public void NoseAndShouldersAreAPersonForNeckExercises()
    {
        Assert.True(Visibility.IsSufficient(Only(Kp.Nose, Kp.LeftShoulder, Kp.RightShoulder), D));
    }

    [Fact]
    public void ManyKeypointsWithoutAnyExerciseAreNotAPerson()
    {
        // Head and one shoulder: no wrists, knees or ankles, and no neck exercise either.
        Assert.False(Visibility.IsSufficient(
            Only(Kp.Nose, Kp.LeftEye, Kp.RightEye, Kp.LeftEar, Kp.RightEar, Kp.LeftShoulder), D));
    }

    [Fact]
    public void UpperBodyWithWristsIsAPerson()
    {
        Assert.True(Visibility.IsSufficient(
            Only(Kp.Nose, Kp.LeftShoulder, Kp.RightShoulder, Kp.LeftWrist, Kp.RightWrist), D));
    }

    [Fact]
    public void LegsAndHipsAreAPerson()
    {
        Assert.True(Visibility.IsSufficient(
            Only(Kp.LeftHip, Kp.RightHip, Kp.LeftKnee, Kp.RightKnee, Kp.LeftAnkle, Kp.RightAnkle), D));
    }

    [Fact]
    public void FullyVisiblePersonIsAPerson()
    {
        Assert.True(Visibility.IsSufficient(PoseFactory.Rest(), D));
    }

    [Fact]
    public void EngineTreatsBarelyVisiblePeopleAsNobody()
    {
        var settings = new Settings();
        settings.Detection.ConfirmFrames = 1;
        settings.Brightness.StartCreditSeconds = 0;
        settings.Brightness.FadeOutSeconds = 5;
        var engine = new MotionEngine(settings);

        var head = Only(Kp.Nose, Kp.LeftEye, Kp.RightEye, Kp.LeftEar, Kp.RightEar);
        EngineSnapshot snap = EngineSnapshot.Empty;
        for (int i = 0; i < 100; i++)
        {
            engine.OnPoses([head, PoseFactory.Rest(450)], 640, 480, i * 0.1);
            snap = engine.Tick(0.1);
        }

        // Only the fully visible person takes part and gets the whole screen.
        var person = Assert.Single(snap.People);
        Assert.Equal(0, person.Slice.X0);
        Assert.Equal(1, person.Slice.X1);
        Assert.Contains(head, snap.GhostPoses);

        // With nobody sufficiently visible it behaves like an empty room.
        var engine2 = new MotionEngine(settings);
        for (int i = 0; i < 100; i++)
        {
            engine2.OnPoses([head], 640, 480, i * 0.1);
            snap = engine2.Tick(0.1);
        }

        Assert.Empty(snap.People);
        Assert.Equal(0.05, Assert.Single(snap.Slices).Brightness, 3);
    }
}
