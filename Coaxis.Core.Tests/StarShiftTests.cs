// Coaxis.Core.Tests/StarShiftTests.cs
// Purpose:
//   Tests of how far a screw moves the star, and of the turns that keep it in the picture.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Coaxis.Core;

namespace Coaxis.Core.Tests;

/// <summary>Tests of <see cref="StarShift"/> and <see cref="StarShiftMeter"/>.</summary>
public class StarShiftTests
{
    /// <summary>A star in a picture of 400 by 300 that needs 50 pixels around its middle, so that may be 150 and 100 pixels off.</summary>
    /// <param name="offset">How far it is off the middle, pixels.</param>
    /// <returns>The analysis.</returns>
    private static AnalysisResult Star(Point2 offset)
    {
        var ring = new Circle(new Point2(199.5, 149.5) + offset, 50 / 1.6);
        return new(AnalysisMode.Coarse, AnalysisQuality.None, 400, 300, 10, 200, ring.Center, ring.Radius, 0, new CoarseMeasurement(ring, ring with { Radius = 15 }, default, 0, 0, 0.2, 0.2), null, null);
    }

    /// <summary>A screw calibration whose screw A moves the star right by 200 pixels a turn, and B up by 400.</summary>
    private static readonly ScrewCalibration Moves = new(AnalysisMode.Coarse, new Dictionary<ScrewID, Point2>(), Mirror.Primary)
    {
        StarShifts = new Dictionary<ScrewID, Point2> { [ScrewID.A] = new(2 / 3.0, 0), [ScrewID.B] = new(0, -4 / 3.0) },
    };

    /// <summary>A turn ends where the star reaches the border, and is left out when hardly any of it is possible.</summary>
    /// <param name="x">Where the star is, pixels off the middle.</param>
    /// <param name="y">The vertical part.</param>
    /// <param name="a">The turn of A.</param>
    /// <param name="b">The turn of B.</param>
    /// <param name="possibleA">What is possible of A; 0 when it is left out.</param>
    /// <param name="possibleB">The same for B.</param>
    /// <param name="room">Whether there is room.</param>
    [Theory]
    [InlineData(0, 0, 0.7, 0.2, 0.7, 0.2, StarRoom.Enough)]
    [InlineData(0, 0, 1, 0.5, 0.75, 0.25, StarRoom.Limited)]
    [InlineData(100, 0, -1, 0.1, -1, 0.1, StarRoom.Enough)]
    [InlineData(148, 0, 0.3, 0.1, 0, 0.1, StarRoom.Limited)]
    [InlineData(148, -99, 0.3, 0.1, 0, 0, StarRoom.None)]
    [InlineData(170, 0, -0.1, 0, -0.1, 0, StarRoom.Enough)] // back into the picture
    [InlineData(0, 0, 0.01, 0, 0.01, 0, StarRoom.Enough)] // a tiny amount
    [InlineData(148, 0, 0.05, 0, 0, 0, StarRoom.None)] // less than 1/16 turn, with room for it only from the middle
    public void TurnsKeepTheStarInThePicture(double x, double y, double a, double b, double possibleA, double possibleB, StarRoom room)
    {
        var turns = new[] { new ScrewInstruction(ScrewID.A, a), new ScrewInstruction(ScrewID.B, b) }.Where(t => t.Turns != 0).ToArray();
        var (possible, found) = StarShift.Limit(turns, Moves, Star(new Point2(x, y)));
        Assert.Equal(room, found);
        Assert.Equal(possibleA, possible.FirstOrDefault(t => t.Screw == ScrewID.A).Turns, 9);
        Assert.Equal(possibleB, possible.FirstOrDefault(t => t.Screw == ScrewID.B).Turns, 9);
    }

    /// <summary>When not even 1/16 turn from the middle has room, the app still goes on, instead of asking for the middle for ever.</summary>
    [Fact]
    public void AScrewThatMovesTheStarVeryFarCanBeTurned()
    {
        ScrewCalibration far = Moves with { StarShifts = new Dictionary<ScrewID, Point2> { [ScrewID.A] = new(20, 0) } }; // 6000 pixels a turn
        var (turns, room) = StarShift.Limit(new[] { new ScrewInstruction(ScrewID.A, -0.5) }, far, Star(default));
        Assert.Equal((new ScrewInstruction(ScrewID.A, -1.0 / 16), StarRoom.Limited), (Assert.Single(turns), room));
    }

    /// <summary>Without known movements, as for an SCT, or without a star, the turns stay as they are.</summary>
    [Fact]
    public void NothingKnownChangesNothing()
    {
        var turns = new[] { new ScrewInstruction(ScrewID.A, 9) };
        Assert.Same(turns, StarShift.Limit(turns, Moves with { StarShifts = null }, Star(default)).Turns);
        Assert.Equal((turns, StarRoom.Enough), StarShift.Limit(turns, Moves, Star(default) with { Coarse = null }));
    }

    /// <summary>The furthest place counts, also when the user brings the star back; what the mount does is left out.</summary>
    [Fact]
    public void TheMeterSeesTheTurnAlone()
    {
        var meter = new StarShiftMeter();
        Feed(10, new Point2(100, 100));
        Feed(10, new Point2(130, 100));
        Feed(10, new Point2(101, 100)); // recentered by hand
        Assert.Equal(new Point2(30, 0), meter.Furthest);

        meter.Restart();
        Feed(1, new Point2(101, 140)); // the turn; the mount moves at once
        meter.Add(null);
        Feed(10, new Point2(100, 100));
        Assert.Equal(new Point2(0, 40), meter.Furthest);
        Feed(10, new Point2(100, 110)); // the turn goes on
        Assert.Equal(new Point2(0, 50), meter.Furthest);

        // Sends frames. Param count: how many. Param place: where the star is.
        void Feed(int count, Point2 place)
        {
            for (int i = 0; i < count; i++) meter.Add(place);
        }
    }
}
