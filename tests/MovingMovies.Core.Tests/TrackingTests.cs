using MovingMovies.Core.Config;
using MovingMovies.Core.Engine;
using MovingMovies.Core.Pose;
using MovingMovies.Core.Tracking;

namespace MovingMovies.Core.Tests;

public class TrackingTests
{
    [Fact]
    public void KeepsIdsWhilePeopleMoveSlightly()
    {
        var tracker = new PersonTracker { ConfirmFrames = 3 };
        for (int f = 0; f < 30; f++)
        {
            float wobble = (f % 5) * 3;
            tracker.Update([PoseFactory.Rest(150 + wobble), PoseFactory.Rest(450 - wobble)], f / 15.0);
        }

        Assert.Equal(2, tracker.Tracks.Count);
        Assert.All(tracker.Tracks, t => Assert.True(t.Confirmed));
        Assert.Equal([1, 2], tracker.Tracks.Select(t => t.Id).Order());
    }

    [Fact]
    public void KeepsLostPersonUntilTimeout()
    {
        var tracker = new PersonTracker { ConfirmFrames = 1, LostTimeoutSeconds = 30 };
        tracker.Update([PoseFactory.Rest(150), PoseFactory.Rest(450)], 0);
        tracker.Update([PoseFactory.Rest(150)], 10);
        Assert.Equal(2, tracker.Tracks.Count);
        tracker.Update([PoseFactory.Rest(150)], 31);
        Assert.Single(tracker.Tracks);
    }

    [Fact]
    public void ReturningPersonGetsTheSameId()
    {
        var tracker = new PersonTracker { ConfirmFrames = 1 };
        tracker.Update([PoseFactory.Rest(150), PoseFactory.Rest(450)], 0);
        int id = tracker.Tracks.Single(t => t.Pose.Box.CenterX > 300).Id;
        tracker.Update([PoseFactory.Rest(150)], 5);
        tracker.Update([PoseFactory.Rest(150), PoseFactory.Rest(455)], 10);
        Assert.Equal(id, tracker.Tracks.Single(t => t.Pose.Box.CenterX > 300).Id);
    }

    [Fact]
    public void KeepsIdWhenLegsAppearAndTheBoxGrows()
    {
        var tracker = new PersonTracker { ConfirmFrames = 1 };
        var noLegs = PoseFactory.Seated(320)
            .Hide(Kp.LeftKnee).Hide(Kp.RightKnee).Hide(Kp.LeftAnkle).Hide(Kp.RightAnkle).Build();
        // A real detector's box only covers what it sees: cut the box at the hips.
        noLegs = noLegs with { Box = noLegs.Box with { Y1 = 260 } };
        for (int f = 0; f < 10; f++) tracker.Update([noLegs], f / 15.0);
        int id = tracker.Tracks.Single().Id;

        for (int f = 10; f < 20; f++) tracker.Update([PoseFactory.Rest(320)], f / 15.0);
        Assert.Equal(id, tracker.Tracks.Single().Id);
    }

    [Fact]
    public void GhostDetectionsDoNotBecomePeople()
    {
        var tracker = new PersonTracker { ConfirmFrames = 5 };
        tracker.Update([PoseFactory.Rest(150)], 0);
        tracker.Update([], 0.1);
        Assert.Empty(tracker.ConfirmedTracks);
        tracker.Update([], 2);
        Assert.Empty(tracker.Tracks);
    }

    [Fact]
    public void SlicesAreEqualAndInSeatingOrder()
    {
        var slices = SeatLayout.Targets([(7, 500.0), (3, 100.0), (5, 300.0)]);
        Assert.Equal([3, 5, 7], slices.Select(s => s.TrackId));
        Assert.All(slices, s => Assert.Equal(1.0 / 3, s.Width, 6));
        Assert.Equal(0, slices[0].X0);
        Assert.Equal(1, slices[^1].X1, 6);
    }

    [Fact]
    public void AnimatedSlicesConvergeAndTileTheScreen()
    {
        var layout = new SeatLayout();
        IReadOnlyList<Slice> slices = [];
        for (int i = 0; i < 100; i++) slices = layout.Update([(1, 100.0), (2, 300.0)], 0.05);
        Assert.Equal(0.5, slices[0].X1, 3);

        slices = layout.Update([(1, 100.0), (2, 300.0), (3, 500.0)], 0.05);
        Assert.Equal(0, slices[0].X0);
        Assert.Equal(1, slices[^1].X1);
        for (int i = 0; i + 1 < slices.Count; i++) Assert.Equal(slices[i].X1, slices[i + 1].X0);

        for (int i = 0; i < 100; i++) slices = layout.Update([(1, 100.0), (2, 300.0), (3, 500.0)], 0.05);
        Assert.All(slices, s => Assert.Equal(1.0 / 3, s.Width, 3));
    }

    [Fact]
    public void EngineDimsOnlyTheLazyPersonsSlice()
    {
        var settings = new Settings();
        settings.Detection.ConfirmFrames = 1;
        settings.Brightness.StartCreditSeconds = 0;
        settings.Brightness.FadeOutSeconds = 10;
        var engine = new MotionEngine(settings);

        double t = 0;
        const double dt = 1 / 15.0;
        PoseDetection lazy = PoseFactory.Rest(150);
        EngineSnapshot snap = EngineSnapshot.Empty;
        for (int cycle = 0; cycle < 20; cycle++)
        {
            for (int f = 0; f < 15; f++)
            {
                var active = cycle % 2 == 0 ? PoseFactory.Rest(450) : PoseFactory.ArmsUp(450);
                engine.OnPoses([lazy, active], 640, 480, t);
                snap = engine.Tick(dt);
                t += dt;
            }
        }

        Assert.Equal(2, snap.People.Count);
        var left = snap.People.Single(p => p.SeatNumber == 1);
        var right = snap.People.Single(p => p.SeatNumber == 2);
        Assert.Equal(0.05, left.Brightness, 3);
        Assert.Equal(1, right.Brightness, 3);
        Assert.True(left.Slice.X1 <= right.Slice.X0 + 1e-9);
    }

    [Fact]
    public void EmptyRoomDimsTheWholeScreen()
    {
        var settings = new Settings();
        settings.Brightness.StartCreditSeconds = 0;
        settings.Brightness.FadeOutSeconds = 5;
        var engine = new MotionEngine(settings);
        EngineSnapshot snap = EngineSnapshot.Empty;
        for (int i = 0; i < 100; i++)
        {
            engine.OnPoses([], 640, 480, i * 0.1);
            snap = engine.Tick(0.1);
        }

        var (slice, brightness) = Assert.Single(snap.Slices);
        Assert.Equal(1, slice.Width);
        Assert.Equal(0.05, brightness, 3);
    }

    [Fact]
    public void PauseKeepsEverythingBright()
    {
        var settings = new Settings();
        settings.Brightness.StartCreditSeconds = 0;
        var engine = new MotionEngine(settings) { Paused = true };
        EngineSnapshot snap = EngineSnapshot.Empty;
        for (int i = 0; i < 100; i++) snap = engine.Tick(1);
        Assert.Equal(1, snap.Slices.Single().Brightness);
    }
}
