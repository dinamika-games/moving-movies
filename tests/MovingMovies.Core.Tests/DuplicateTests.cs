using MovingMovies.Core.Engine;
using MovingMovies.Core.Pose;
using MovingMovies.Core.Tracking;

namespace MovingMovies.Core.Tests;

/// <summary>One person must never count as two (two half screens, two skeletons on one body).</summary>
public class DuplicateTests
{
    private static PoseDetection Shifted(PoseDetection p, float dx, float dy, float scoreFactor = 1) => new(
        new Box(p.Box.X0 + dx, p.Box.Y0 + dy, p.Box.X1 + dx, p.Box.Y1 + dy),
        p.Score * scoreFactor,
        p.Keypoints.Select(k => new Keypoint(k.X + dx, k.Y + dy, k.Score)).ToArray());

    [Fact]
    public void SlightlyShiftedPoseIsTheSamePerson()
    {
        var a = PoseFactory.Rest(300);
        Assert.True(PoseDetection.SamePerson(a, Shifted(a, 8, 5)));
    }

    [Fact]
    public void BoxAroundTheUpperBodyOnlyIsTheSamePerson()
    {
        var a = PoseFactory.Rest(300);
        var upper = a with { Box = new Box(a.Box.X0, a.Box.Y0, a.Box.X1, a.Box.CenterY) };
        Assert.True(a.Box.IoU(upper.Box) < 0.6f);
        Assert.True(PoseDetection.SamePerson(a, upper));
    }

    [Fact]
    public void NeighboursAreDifferentPeople()
    {
        Assert.False(PoseDetection.SamePerson(PoseFactory.Rest(150), PoseFactory.Rest(450)));
    }

    [Fact]
    public void DuplicatesAreDroppedKeepingTheMostConfident()
    {
        var a = PoseFactory.Rest(300);
        var weaker = Shifted(a, 6, 0, 0.5f);
        var other = PoseFactory.Rest(600);
        var kept = MotionEngine.WithoutDuplicates([weaker, a, other]);
        Assert.Equal(2, kept.Count);
        Assert.Contains(a, kept);
        Assert.Contains(other, kept);
    }

    [Fact]
    public void AJumpingPoseKeepsItsTrackInsteadOfAddingAPerson()
    {
        var tracker = new PersonTracker { ConfirmFrames = 1 };
        tracker.Update([PoseFactory.Rest(300)], 0);
        // The box suddenly covers only the upper body, further right: no overlap with the old box.
        var jumped = Shifted(PoseFactory.Rest(300), 140, -30);
        jumped = jumped with { Box = new Box(jumped.Box.X0 + 40, jumped.Box.Y0, jumped.Box.X1, jumped.Box.CenterY) };
        tracker.Update([jumped], 0.1);
        var track = Assert.Single(tracker.Tracks);
        Assert.Equal(1, track.Id);
        Assert.True(track.SeenNow);
    }
}
