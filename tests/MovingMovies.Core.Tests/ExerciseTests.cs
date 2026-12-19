using MovingMovies.Core.Config;
using MovingMovies.Core.Exercises;
using MovingMovies.Core.Pose;

namespace MovingMovies.Core.Tests;

public class ExerciseTests
{
    private const double Fps = 15;

    private static (double Total, ExerciseSet Set) Run(params (PoseDetection Pose, int Frames)[] script)
    {
        var set = new ExerciseSet(new DetectionSettings());
        double t = 0, total = 0;
        foreach (var (pose, frames) in script)
        {
            for (int i = 0; i < frames; i++)
            {
                total += set.Update(pose, t);
                t += 1 / Fps;
            }
        }

        return (total, set);
    }

    private static (PoseDetection, int)[] Repeat(int times, PoseDetection rest, PoseDetection active, int warmup = 30)
    {
        var list = new List<(PoseDetection, int)> { (rest, warmup) };
        for (int i = 0; i < times; i++)
        {
            list.Add((active, 15));
            list.Add((rest, 15));
        }

        return list.ToArray();
    }

    [Fact]
    public void SittingStillEarnsNothing()
    {
        var (total, _) = Run((PoseFactory.Rest(), 600));
        Assert.Equal(0, total);
    }

    [Fact]
    public void ArmStretchCountsEachOpenClose()
    {
        var (_, set) = Run(Repeat(5, PoseFactory.ArmsClosed(), PoseFactory.ArmsOpen()));
        Assert.Equal(5, set.Totals[Exercise.ArmStretch]);
        Assert.Equal(0, set.Totals[Exercise.ArmRaise]);
        Assert.Equal(0, set.Totals[Exercise.KneeRaise]);
        Assert.Equal(0, set.Totals[Exercise.LegStretch]);
    }

    [Fact]
    public void ArmRaiseBothArmsIsOneRep()
    {
        var (_, set) = Run(Repeat(4, PoseFactory.Rest(), PoseFactory.ArmsUp()));
        Assert.Equal(4, set.Totals[Exercise.ArmRaise]);
        Assert.Equal(0, set.Totals[Exercise.ArmStretch]);
    }

    [Fact]
    public void ArmRaiseOneArmIsHalfRep()
    {
        var (_, set) = Run(Repeat(3, PoseFactory.Rest(), PoseFactory.LeftArmUp()));
        Assert.Equal(1.5, set.Totals[Exercise.ArmRaise]);
    }

    [Fact]
    public void KneeRaiseCountsPerLeg()
    {
        var (_, set) = Run(Repeat(6, PoseFactory.Rest(), PoseFactory.LeftKneeUp()));
        Assert.Equal(6, set.Totals[Exercise.KneeRaise]);
        Assert.Equal(0, set.Totals[Exercise.LegStretch]);
    }

    [Fact]
    public void LegStretchCountsBothLegsTogether()
    {
        var (_, set) = Run(Repeat(5, PoseFactory.Rest(), PoseFactory.LegsStretched()));
        Assert.Equal(5, set.Totals[Exercise.LegStretch]);
        Assert.Equal(0, set.Totals[Exercise.KneeRaise]);
    }

    [Fact]
    public void HoldingTheActivePoseFromTheStartEarnsNothing()
    {
        // Sitting with arms up the whole time: the counter never saw the resting state.
        var (total, _) = Run((PoseFactory.ArmsUp(), 300));
        Assert.Equal(0, total);
    }

    [Fact]
    public void SmallJitterIsNotARep()
    {
        var jitter = PoseFactory.Seated().Move(Kp.LeftWrist, 0, -40).Move(Kp.RightWrist, 0, -40).Build();
        var (total, _) = Run(Repeat(10, PoseFactory.Rest(), jitter));
        Assert.Equal(0, total);
    }

    [Fact]
    public void RepsWorkWithoutVisibleHips()
    {
        PoseDetection NoHips(PoseDetection p)
        {
            var kps = (Keypoint[])p.Keypoints.Clone();
            kps[(int)Kp.LeftHip] = kps[(int)Kp.LeftHip] with { Score = 0 };
            kps[(int)Kp.RightHip] = kps[(int)Kp.RightHip] with { Score = 0 };
            return p with { Keypoints = kps };
        }

        var (_, set) = Run(Repeat(3, NoHips(PoseFactory.Rest()), NoHips(PoseFactory.ArmsUp())));
        Assert.Equal(3, set.Totals[Exercise.ArmRaise]);
    }

    // ---- Missing body parts ---------------------------------------------------------------

    private static readonly Kp[] Legs = [Kp.LeftKnee, Kp.RightKnee, Kp.LeftAnkle, Kp.RightAnkle];
    private static readonly Kp[] Arms = [Kp.LeftElbow, Kp.RightElbow, Kp.LeftWrist, Kp.RightWrist];
    private static readonly Kp[] UpperBody =
    [
        Kp.Nose, Kp.LeftEye, Kp.RightEye, Kp.LeftEar, Kp.RightEar,
        Kp.LeftShoulder, Kp.RightShoulder, Kp.LeftElbow, Kp.RightElbow, Kp.LeftWrist, Kp.RightWrist,
    ];

    private static PoseDetection Without(PoseDetection pose, params Kp[] hidden)
    {
        var kps = (Keypoint[])pose.Keypoints.Clone();
        foreach (var kp in hidden) kps[(int)kp] = kps[(int)kp] with { Score = 0.05f };
        return pose with { Keypoints = kps };
    }

    [Fact]
    public void ArmRepsCountWhileLegsAreHidden()
    {
        var (_, set) = Run(Repeat(4, Without(PoseFactory.Rest(), Legs), Without(PoseFactory.ArmsUp(), Legs)));
        Assert.Equal(4, set.Totals[Exercise.ArmRaise]);
        Assert.Equal([Exercise.ArmStretch, Exercise.ArmRaise, Exercise.HeadTurn, Exercise.Crunch], set.Trackable);
    }

    [Fact]
    public void LegRepsCountWhileArmsAreHidden()
    {
        var knees = Run(Repeat(4, Without(PoseFactory.Rest(), Arms), Without(PoseFactory.LeftKneeUp(), Arms)));
        Assert.Equal(4, knees.Set.Totals[Exercise.KneeRaise]);
        Assert.Equal([Exercise.KneeRaise, Exercise.LegStretch, Exercise.HeadTurn, Exercise.Crunch], knees.Set.Trackable);

        var stretch = Run(Repeat(4, Without(PoseFactory.Rest(), Arms), Without(PoseFactory.LegsStretched(), Arms)));
        Assert.Equal(4, stretch.Set.Totals[Exercise.LegStretch]);
    }

    [Fact]
    public void LegRepsCountWithTheWholeUpperBodyHidden()
    {
        // Only hips, knees and ankles: the body size comes from the hips and shins.
        var knees = Run(Repeat(4, Without(PoseFactory.Rest(), UpperBody), Without(PoseFactory.LeftKneeUp(), UpperBody)));
        Assert.Equal(4, knees.Set.Totals[Exercise.KneeRaise]);

        var stretch = Run(Repeat(4, Without(PoseFactory.Rest(), UpperBody), Without(PoseFactory.LegsStretched(), UpperBody)));
        Assert.Equal(4, stretch.Set.Totals[Exercise.LegStretch]);
        Assert.Equal(0, stretch.Set.Totals[Exercise.ArmRaise] + stretch.Set.Totals[Exercise.ArmStretch]);
    }

    [Fact]
    public void LegRepsCountWithOnlyOneLegVisible()
    {
        Kp[] rightLeg = [Kp.RightKnee, Kp.RightAnkle];
        var (_, set) = Run(Repeat(3, Without(PoseFactory.Rest(), rightLeg), Without(PoseFactory.LegsStretched(), rightLeg)));
        Assert.Equal(3, set.Totals[Exercise.LegStretch]);
    }

    [Fact]
    public void ArmRaiseUsesTheOtherShoulderIfOneIsHidden()
    {
        var (_, set) = Run(Repeat(3,
            Without(PoseFactory.Rest(), Kp.LeftShoulder),
            Without(PoseFactory.LeftArmUp(), Kp.LeftShoulder)));
        Assert.Equal(1.5, set.Totals[Exercise.ArmRaise]);
    }

    [Fact]
    public void ArmStretchWorksWithHiddenShouldersOnceTheBodySizeIsKnown()
    {
        var script = new List<(PoseDetection, int)> { (PoseFactory.ArmsClosed(), 30) };
        script.AddRange(Repeat(3,
            Without(PoseFactory.ArmsClosed(), Kp.LeftShoulder, Kp.RightShoulder),
            Without(PoseFactory.ArmsOpen(), Kp.LeftShoulder, Kp.RightShoulder), warmup: 5));
        var (_, set) = Run(script.ToArray());
        Assert.Equal(3, set.Totals[Exercise.ArmStretch]);
    }

    [Fact]
    public void LegsFlickeringInAndOutOfViewCreateNoRepsAndDoNotDisturbArms()
    {
        // Every third frame the legs vanish, during an arm-raise session.
        var set = new ExerciseSet(new DetectionSettings());
        double t = 0;
        int frame = 0;
        void Feed(PoseDetection pose, int frames)
        {
            for (int i = 0; i < frames; i++, frame++, t += 1 / Fps)
            {
                set.Update(frame % 3 == 0 ? Without(pose, Legs) : pose, t);
            }
        }

        Feed(PoseFactory.Rest(), 30);
        for (int i = 0; i < 5; i++)
        {
            Feed(PoseFactory.ArmsUp(), 15);
            Feed(PoseFactory.Rest(), 15);
        }

        Assert.Equal(5, set.Totals[Exercise.ArmRaise]);
        Assert.Equal(0, set.Totals[Exercise.KneeRaise]);
        Assert.Equal(0, set.Totals[Exercise.LegStretch]);
        Assert.Equal(6, set.Trackable.Count);
    }

    [Fact]
    public void LegsAppearingLaterStartCountingAfterTheyAreLearned()
    {
        var script = new List<(PoseDetection, int)> { (Without(PoseFactory.Rest(), Legs), 60) };
        script.AddRange(Repeat(3, PoseFactory.Rest(), PoseFactory.LeftKneeUp(), warmup: 30));
        var (_, set) = Run(script.ToArray());
        Assert.Equal(3, set.Totals[Exercise.KneeRaise]);
    }

    [Fact]
    public void NothingVisibleMeansNothingTrackable()
    {
        var (total, set) = Run((Without(PoseFactory.Rest(), Enum.GetValues<Kp>()), 60));
        Assert.Equal(0, total);
        Assert.Empty(set.Trackable);
    }

    // ---- Rep counter --------------------------------------------------------------------

    [Fact]
    public void SingleGlitchFrameIsNotARep()
    {
        var counter = new RepCounter(up: 1, down: 0);
        double t = 0;
        bool any = false;
        foreach (var v in new double[] { 0, 0, 0, 0, 2, 0, 0, 0, 0 })
        {
            any |= counter.Update(v, t);
            t += 0.1;
        }

        Assert.False(any);
    }

    [Fact]
    public void LongGapResetsTheCounter()
    {
        var counter = new RepCounter(up: 1, down: 0, maxGapSeconds: 3);
        double t = 0;
        for (int i = 0; i < 5; i++, t += 0.1) counter.Update(0, t);
        for (int i = 0; i < 5; i++, t += 0.1) counter.Update(1, t);
        Assert.True(counter.IsActive);

        // Five seconds later we only see "rest" again: the half-finished rep must not count.
        t += 5;
        bool any = false;
        for (int i = 0; i < 5; i++, t += 0.1) any |= counter.Update(0, t);
        Assert.False(any);
    }

    [Fact]
    public void PullUpsCount()
    {
        // Hands overhead, pulled down to the head, overhead again: never down to the lap.
        var script = new List<(PoseDetection, int)> { (PoseFactory.Rest(), 30) };
        for (int i = 0; i < 4; i++)
        {
            script.Add((PoseFactory.ArmsUp(), 12));
            script.Add((PoseFactory.PulledDown(), 12));
        }

        var (_, set) = Run(script.ToArray());
        Assert.Equal(4, set.Totals[Exercise.ArmRaise]);
    }

    [Fact]
    public void HeadTurnsLeftAndRightCount()
    {
        var script = new List<(PoseDetection, int)> { (PoseFactory.Rest(), 30) };
        for (int i = 0; i < 3; i++)
        {
            script.Add((PoseFactory.HeadTurned(-20), 10));
            script.Add((PoseFactory.Rest(), 10));
            script.Add((PoseFactory.HeadTurned(20), 10));
            script.Add((PoseFactory.Rest(), 10));
        }

        var (_, set) = Run(script.ToArray());
        Assert.Equal(3, set.Totals[Exercise.HeadTurn]);
    }

    [Fact]
    public void HeadTiltsLeftAndRightCount()
    {
        // Eyes 16 px apart; 9 px difference ≈ a 30° tilt.
        var script = new List<(PoseDetection, int)> { (PoseFactory.Rest(), 30) };
        for (int i = 0; i < 3; i++)
        {
            script.Add((PoseFactory.HeadTilted(-9), 10));
            script.Add((PoseFactory.Rest(), 10));
            script.Add((PoseFactory.HeadTilted(9), 10));
            script.Add((PoseFactory.Rest(), 10));
        }

        var (_, set) = Run(script.ToArray());
        Assert.Equal(3, set.Totals[Exercise.HeadTurn]);
    }

    [Fact]
    public void NeckExercisesWorkWithOnlyNoseAndShoulders()
    {
        static PoseDetection NoseAndShoulders(PoseDetection p) => p with
        {
            Keypoints = p.Keypoints.Select((k, i) =>
                i is (int)Kp.Nose or (int)Kp.LeftShoulder or (int)Kp.RightShoulder ? k : k with { Score = 0.05f }).ToArray(),
        };

        var script = new List<(PoseDetection, int)> { (NoseAndShoulders(PoseFactory.Rest()), 30) };
        for (int i = 0; i < 2; i++)
        {
            script.Add((NoseAndShoulders(PoseFactory.HeadTurned(-20)), 10));
            script.Add((NoseAndShoulders(PoseFactory.Rest()), 10));
            script.Add((NoseAndShoulders(PoseFactory.HeadTurned(20)), 10));
            script.Add((NoseAndShoulders(PoseFactory.Rest()), 10));
        }

        var (_, set) = Run(script.ToArray());
        Assert.Equal(2, set.Totals[Exercise.HeadTurn]);
    }

    [Fact]
    public void SittingStillWithASwayingHeadEarnsNothing()
    {
        // The nose sways up to 0.1 shoulder widths and the eyes jitter by 2 px, as in the
        // camera while sitting still: no head turns.
        var random = new Random(7);
        var script = new List<(PoseDetection, int)>();
        for (int i = 0; i < 400; i++)
        {
            float sway = (float)(8 * Math.Sin(i / 9.0) + random.NextDouble() * 2 - 1);
            float jitter = (float)(random.NextDouble() * 4 - 2);
            script.Add((PoseFactory.Seated().Move(Kp.Nose, sway, 0).Move(Kp.LeftEye, sway, jitter / 2)
                .Move(Kp.RightEye, sway, -jitter / 2).Build(), 1));
        }

        var (_, set) = Run(script.ToArray());
        Assert.Equal(0, set.Totals.GetValueOrDefault(Exercise.HeadTurn));
    }

    [Fact]
    public void AHeadThatIsAlwaysTurnedEarnsNothing()
    {
        var (_, set) = Run((PoseFactory.HeadTurned(25), 300));
        Assert.Equal(0, set.Totals[Exercise.HeadTurn]);
    }

    [Fact]
    public void SeatedCrunchesCount()
    {
        var (_, set) = Run(Repeat(4, PoseFactory.Rest(), PoseFactory.Curled()));
        Assert.Equal(4, set.Totals[Exercise.Crunch]);
    }

    [Fact]
    public void SlouchingALittleIsNoCrunch()
    {
        var (_, set) = Run(Repeat(4, PoseFactory.Rest(), PoseFactory.Curled(dy: 12)));
        Assert.Equal(0, set.Totals[Exercise.Crunch]);
    }

    [Fact]
    public void CrunchesCountWithoutHips()
    {
        static PoseDetection NoHips(PoseDetection p) => p with
        {
            Keypoints = p.Keypoints.Select((k, i) => i is (int)Kp.LeftHip or (int)Kp.RightHip ? k with { Score = 0.05f } : k).ToArray(),
        };

        var (_, set) = Run(Repeat(4, NoHips(PoseFactory.Rest()), NoHips(PoseFactory.Curled())));
        Assert.Equal(4, set.Totals[Exercise.Crunch]);
        Assert.Contains(Exercise.Crunch, set.Trackable);
    }

    [Fact]
    public void SitUpsSeenFromTheSideCount()
    {
        // From the side the shoulders move forward as well as down; only one of each pair shows.
        static PoseDetection Side(PoseDetection p) => p with
        {
            Keypoints = p.Keypoints.Select((k, i) => i is (int)Kp.RightShoulder or (int)Kp.RightHip or (int)Kp.RightEye or (int)Kp.RightEar
                ? k with { Score = 0.05f } : k).ToArray(),
        };

        var (_, set) = Run(Repeat(4, Side(PoseFactory.Rest()), Side(PoseFactory.Curled(dy: 40, dx: 45))));
        Assert.Equal(4, set.Totals[Exercise.Crunch]);
    }

    [Theory]
    [InlineData(1.0f)]  // from the front
    [InlineData(0.7f)]  // from 45°
    public void WingFlapsCount(float foreshortening)
    {
        var (_, set) = Run(Repeat(4, PoseFactory.WingsDown(foreshortening), PoseFactory.WingsOut(foreshortening)));
        Assert.Equal(4, set.Totals[Exercise.ArmRaise]);
    }

    [Fact]
    public void AFullRaiseFromTheLapCountsOnce()
    {
        var (_, set) = Run(Repeat(4, PoseFactory.Rest(), PoseFactory.ArmsUp()));
        Assert.Equal(4, set.Totals[Exercise.ArmRaise]);
    }

    [Theory]
    [InlineData(1.0f)]
    [InlineData(0.7f)]
    public void WingFlapsCountWithoutWrists(float foreshortening)
    {
        static PoseDetection NoWrists(PoseDetection p) => p with
        {
            Keypoints = p.Keypoints.Select((k, i) => i is (int)Kp.LeftWrist or (int)Kp.RightWrist ? k with { Score = 0.05f } : k).ToArray(),
        };

        var (_, set) = Run(Repeat(4, NoWrists(PoseFactory.WingsDown(foreshortening)), NoWrists(PoseFactory.WingsOut(foreshortening))));
        Assert.Equal(4, set.Totals[Exercise.ArmRaise]);
    }

    [Fact]
    public void AFairElbowLiftCountsWithoutReachingTheShoulders()
    {
        static PoseDetection ElbowsOnly(PoseDetection p) => p with
        {
            Keypoints = p.Keypoints.Select((k, i) => i is (int)Kp.LeftWrist or (int)Kp.RightWrist ? k with { Score = 0.05f } : k).ToArray(),
        };

        // Elbows rise 30 px (0.3 torso) from 210 to 180: still well below the shoulders (150).
        var up = PoseFactory.Seated().Set(Kp.LeftElbow, 275, 180).Set(Kp.RightElbow, 365, 180).Build();
        var (_, set) = Run(Repeat(4, ElbowsOnly(PoseFactory.Rest()), ElbowsOnly(up)));
        Assert.Equal(4, set.Totals[Exercise.ArmRaise]);
    }

    [Fact]
    public void ASmallElbowWiggleIsNoLift()
    {
        static PoseDetection ElbowsOnly(PoseDetection p) => p with
        {
            Keypoints = p.Keypoints.Select((k, i) => i is (int)Kp.LeftWrist or (int)Kp.RightWrist ? k with { Score = 0.05f } : k).ToArray(),
        };

        var wiggle = PoseFactory.Seated().Set(Kp.LeftElbow, 275, 198).Set(Kp.RightElbow, 365, 198).Build();
        var (_, set) = Run(Repeat(4, ElbowsOnly(PoseFactory.Rest()), ElbowsOnly(wiggle)));
        Assert.Equal(0, set.Totals[Exercise.ArmRaise]);
    }

    [Fact]
    public void PullUpsCountFromTheElbows()
    {
        // Elbows overhead, pulled down to the shoulders, never back to rest on the lap.
        static PoseDetection ElbowsOnly(PoseDetection p) => p with
        {
            Keypoints = p.Keypoints.Select((k, i) => i is (int)Kp.LeftWrist or (int)Kp.RightWrist ? k with { Score = 0.05f } : k).ToArray(),
        };

        var overhead = PoseFactory.Seated().Set(Kp.LeftElbow, 270, 90).Set(Kp.RightElbow, 370, 90).Build();
        var pulled = PoseFactory.Seated().Set(Kp.LeftElbow, 255, 160).Set(Kp.RightElbow, 385, 160).Build();
        var script = new List<(PoseDetection, int)> { (ElbowsOnly(pulled), 30) };
        for (int i = 0; i < 4; i++)
        {
            script.Add((ElbowsOnly(overhead), 15));
            script.Add((ElbowsOnly(pulled), 15));
        }

        var (_, set) = Run(script.ToArray());
        Assert.Equal(4, set.Totals[Exercise.ArmRaise]);
    }

    [Fact]
    public void KneeLiftsCountWithOnlyTheKneesVisible()
    {
        static PoseDetection KneesAndShoulders(PoseDetection p) => p with
        {
            Keypoints = p.Keypoints.Select((k, i) =>
                i is (int)Kp.LeftKnee or (int)Kp.RightKnee or (int)Kp.LeftShoulder or (int)Kp.RightShoulder or (int)Kp.Nose
                    ? k : k with { Score = 0.05f }).ToArray(),
        };

        // Whole body leans back a little while the knee comes up 25 px.
        var lift = PoseFactory.Seated().Move(Kp.LeftKnee, 0, -25).Move(Kp.LeftShoulder, 0, -8).Move(Kp.RightShoulder, 0, -8).Move(Kp.Nose, 0, -8).Build();
        var (_, set) = Run(Repeat(4, KneesAndShoulders(PoseFactory.Rest()), KneesAndShoulders(lift)));
        Assert.Equal(4, set.Totals[Exercise.KneeRaise]);
    }
}
