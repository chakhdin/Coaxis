// Coaxis.ViewModels.Tests/RcPrimaryStepTests.cs
// Purpose:
//   Tests of the primary step of an RC: whole sessions on the simulated star, the comparison of the two sides of focus, and
//   the star that moves with the screws.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Coaxis.Core;
using Coaxis.ViewModels;
using Coaxis.ViewModels.Panels;
using static Coaxis.ViewModels.Tests.SessionUser;
using static Coaxis.ViewModels.Tests.UiThread;

namespace Coaxis.ViewModels.Tests;

/// <summary>Closed-loop tests of the primary step without mount and motor focuser.</summary>
public class RcPrimaryStepByHandTests
{
    /// <summary>Following the app removes the coma, whatever the secondary's place adds to the shadow's offset.</summary>
    /// <param name="x">The primary's tilt at the start, pixels of shadow movement for a ring with a radius of 60.</param>
    /// <param name="y">The vertical part.</param>
    /// <param name="offsetX">How far the secondary's place moves the shadow outside focus, pixels.</param>
    /// <param name="offsetY">The vertical part.</param>
    /// <param name="starShift">How far the screws move the star, compared with the shadow.</param>
    /// <param name="hasMount">Whether there is a mount.</param>
    /// <param name="hasFocuser">Whether there is a motor focuser.</param>
    [Theory]
    [InlineData(7, -5, 0, 0, 0, false, false)]
    [InlineData(-8, 4, 4, 3, 5, false, false)]
    public Task FollowingTheAppRemovesComa(double x, double y, double offsetX, double offsetY, double starShift, bool hasMount, bool hasFocuser) =>
        RemovesComa(new Point2(x, y), new Point2(offsetX, offsetY), starShift, hasMount, hasFocuser);
}

/// <summary>Closed-loop tests of the primary step with a mount or a motor focuser.</summary>
public class RcPrimaryStepWithOneDeviceTests
{
    /// <summary>Following the app removes the coma, whatever the secondary's place adds to the shadow's offset.</summary>
    /// <param name="x">The primary's tilt at the start, pixels of shadow movement for a ring with a radius of 60.</param>
    /// <param name="y">The vertical part.</param>
    /// <param name="offsetX">How far the secondary's place moves the shadow outside focus, pixels.</param>
    /// <param name="offsetY">The vertical part.</param>
    /// <param name="starShift">How far the screws move the star, compared with the shadow.</param>
    /// <param name="hasMount">Whether there is a mount.</param>
    /// <param name="hasFocuser">Whether there is a motor focuser.</param>
    [Theory]
    [InlineData(3, 9, -5, 2, 0, false, true)]
    [InlineData(0.72, -8.22, 0, -1, 0, false, true)] // this and the next took the user round the screws again and again
    [InlineData(-5.54, 3.86, 0, -2, 0, false, true)]
    [InlineData(2, -3, 0, 6, 5, true, false)] // no coma, because the secondary's tilt makes up for it: only the secondary's place shows
    public Task FollowingTheAppRemovesComa(double x, double y, double offsetX, double offsetY, double starShift, bool hasMount, bool hasFocuser) =>
        RemovesComa(new Point2(x, y), new Point2(offsetX, offsetY), starShift, hasMount, hasFocuser);
}

/// <summary>Closed-loop tests of the primary step with a mount and a motor focuser.</summary>
public class RcPrimaryStepWithDevicesTests
{
    /// <summary>Following the app removes the coma, whatever the secondary's place adds to the shadow's offset.</summary>
    /// <param name="x">The primary's tilt at the start, pixels of shadow movement for a ring with a radius of 60.</param>
    /// <param name="y">The vertical part.</param>
    /// <param name="offsetX">How far the secondary's place moves the shadow outside focus, pixels.</param>
    /// <param name="offsetY">The vertical part.</param>
    /// <param name="starShift">How far the screws move the star, compared with the shadow.</param>
    /// <param name="hasMount">Whether there is a mount.</param>
    /// <param name="hasFocuser">Whether there is a motor focuser.</param>
    [Theory]
    [InlineData(-5, -7, 3, -4, 5, true, true)]
    [InlineData(10, 2, -2, -5, 0, true, true)]
    public Task FollowingTheAppRemovesComa(double x, double y, double offsetX, double offsetY, double starShift, bool hasMount, bool hasFocuser) =>
        RemovesComa(new Point2(x, y), new Point2(offsetX, offsetY), starShift, hasMount, hasFocuser);
}

/// <summary>Tests of the primary step with a star that moves far.</summary>
public class RcPrimaryStepRoomTests
{
    /// <summary>
    /// Without a mount, a screw that moves the star far is turned in parts, with the star recentered in between; the star never
    /// leaves the picture.
    /// </summary>
    [Fact]
    public Task TheStarStaysInThePicture() => Run(async f =>
    {
        var rc = new RcTelescope();
        SyntheticFrameSource star = RcStar(rc with { Primary = rc.Primary with { Tilt = new Point2(3, 7) }, StarShift = 12 });
        using var user = new SessionUser(f, star) { IsPatient = true };
        await user.Open();
        user.Session.CreateProfile("RC10", new Telescope(TelescopeType.Rc, Answer.Yes, Answer.No));
        await WaitFor(() => user.Session.CameraCapabilities is not null, "the camera");
        bool wasLimited = false;
        await user.Follow(() =>
        {
            wasLimited |= user.Session.Guidance.StarRoom == StarRoom.Limited;
            if (user.Panel.Panel == GuidancePanel.Instructions) Assert.True(user.Session.LatestResult!.IsUsable, $"at {star.Scene.StarOffset}");
            return user.Panel.Panel == GuidancePanel.StepDone;
        });
        Assert.True(wasLimited);
        Assert.True(user.RoomMissed > 0, "the star never had to be recentered");
        user.Session.Stop();
    });
}

/// <summary>Tests of the comparison of the two sides of focus.</summary>
public class SideComparisonTests
{
    /// <summary>A screw calibration as <see cref="SessionGuidanceTests.CalibrateScrews"/> makes it, for the primary.</summary>
    private static ScrewCalibration Saved => new(AnalysisMode.Coarse, SessionGuidanceTests.Responses.ToDictionary(r => r.Key, r => r.Value / 60), Mirror.Primary, FocusSide.Outside);

    /// <summary>Starts a session with an RC whose screw calibration is saved and still fits.</summary>
    /// <param name="f">The fixture.</param>
    /// <param name="calibration">The calibration.</param>
    /// <returns>The session.</returns>
    private static async Task<ScopeSession> Start(SessionFixture f, ScrewCalibration calibration)
    {
        f.SkipPictures();
        f.Side = FocusSide.Outside;
        SessionMountTests.Prepare(f, p => p with { Telescope = new Telescope(TelescopeType.Rc, HasReducerOrFlattener: Answer.No), Calibrations = new[] { calibration } });
        ScopeSession s = await f.StartAsync();
        s.KeepScrewCalibration();
        await f.Feed(s, 1);
        return s;
    }

    /// <summary>
    /// A secondary off the axis gives neither instructions nor a wrong verdict: the app leads to the other side of focus, then says
    /// "collimated" on either side. The result is saved, and turns with the picture.
    /// </summary>
    [Fact]
    public Task AnOffsetSecondaryIsNotComa() => PanelTests.Run(async f =>
    {
        var offset = new Point2(6, -3);
        ScopeSession s = await Start(f, Saved);
        using var vm = new GuidanceViewModel(s);
        using var status = new StatusViewModel(s);
        await f.Feed(s, 10, offset);
        Assert.Equal((GuidancePanel.Comparison, "Comparing the two sides of focus"), (vm.Panel, vm.Title));
        Assert.False(vm.OtherSideCommand.CanExecute(null));
        await f.Feed(s, 60, offset);
        Assert.Equal((GuidancePanel.Comparison, "Go to the other side of focus", "It's on the Other Side"), (vm.Panel, vm.Title, vm.OtherSideLabel));
        Assert.Equal("Shadow offset", status.ReadingTitle);
        vm.OtherSideCommand.Execute(null);
        Assert.Equal(FocusSide.Inside, s.FocusSide);
        await f.Feed(s, 60, offset * -1);
        Assert.Equal((GuidancePanel.StepDone, "Coma", "No coma"), (vm.Panel, status.ReadingTitle, status.ReadingState));
        s.SetFocusSide(FocusSide.Outside);
        await f.Feed(s, 60, offset);
        Assert.Equal(GuidancePanel.StepDone, vm.Panel);

        await s.FlushAsync();
        Point2 Kept() => Assert.Single(ProfileLoader.Load(f.Store).Profiles.Active.Calibrations).SecondaryOffset!.Shift;
        Assert.True((Kept() - offset / 60).Length < 1e-6);
        s.SetFlipHorizontal(!s.ImageOrientation.FlipHorizontal);
        await s.FlushAsync();
        Assert.True((Kept() - new Point2(-6, -3) / 60).Length < 1e-6);
    });

    /// <summary>An even ring on one side is no proof: with coma that the secondary's place hides, the app gives instructions after the comparison.</summary>
    [Fact]
    public Task HiddenComaIsFound() => PanelTests.Run(async f =>
    {
        var coma = new Point2(6, 0);
        ScopeSession s = await Start(f, Saved);
        await f.Feed(s, 80);
        Assert.False(s.Guidance.IsStepDone || s.IsWithinUncertainty);
        await SessionGuidanceTests.CompareSides(f, s, coma, coma * -1);
        await f.Feed(s, 10, coma * 2);
        Assert.NotEmpty(s.Guidance.Instructions);
        Point2 left = s.Guidance.Instructions.Aggregate(coma, (at, turn) => at + SessionGuidanceTests.Responses[turn.Screw] * turn.Turns);
        Assert.True(left.Length < 0.1, $"left with {left}");
    });

    /// <summary>The star that goes through focus by hand leads to the question for the side, which says what was measured before.</summary>
    [Fact]
    public Task GoingThroughFocusByHand() => PanelTests.Run(async f =>
    {
        double radius = 60;
        f.Analyze = (image, _, mode) => (image, new AnalysisResult(mode, AnalysisQuality.None, 320, 240, 10, 200, new Point2(159.5, 119.5), radius, 0,
            new CoarseMeasurement(new Circle(new Point2(159.5, 119.5), radius), new Circle(new Point2(159.5, 119.5), radius / 3), default, 0, 0, 0.2, 0.2), null, null));
        SessionMountTests.Prepare(f, p => p with { Telescope = new Telescope(TelescopeType.Rc), Calibrations = new[] { Saved } });
        ScopeSession s = await f.StartAsync();
        s.KeepScrewCalibration();
        using var vm = new GuidanceViewModel(s);
        await f.Feed(s, 60);
        Assert.Equal("Go to the other side of focus", vm.Title);
        Assert.Contains("until the ring is about a fifth of the picture high again.", vm.Hint);
        radius = 10;
        await f.Feed(s, 5);
        Assert.Equal(("Too close to focus", "Keep turning the focuser the same way, through focus, until the ring is about a fifth of the picture high again."), (vm.Title, vm.Hint));
        radius = 50;
        await f.Feed(s, 5);
        Assert.Equal("Which side of focus is the star on?", vm.Title);
        Assert.StartsWith("The app has measured the star outside focus.", vm.Hint);
        vm.OutsideCommand.Execute(null); // not through focus after all
        await f.Feed(s, 5);
        Assert.Equal("Go to the other side of focus", vm.Title);
        vm.OtherSideCommand.Execute(null);
        await f.Feed(s, 60);
        Assert.True(s.IsComaMeasured);
    });

    /// <summary>A new or removed screw calibration, another zoom or a turned picture makes the first side useless.</summary>
    /// <param name="what">What changes.</param>
    [Theory]
    [InlineData("zoom")]
    [InlineData("picture")]
    [InlineData("calibration")]
    [InlineData("removal")]
    public Task TheFirstSideIsForgotten(string what) => PanelTests.Run(async f =>
    {
        ScopeSession s = await Start(f, Saved);
        await f.Feed(s, 60);
        Assert.Equal(FocusSide.Outside, s.MeasuredSide);
        if (what == "zoom") s.SetCameraSettings(s.CameraSettings with { Zoom = s.CameraSettings.Zoom + 1 });
        else if (what == "picture") s.RotateImage();
        else if (what == "removal") s.ClearScrewCalibration();
        else s.StartScrewCalibration();
        Assert.Null(s.MeasuredSide);
        await f.Feed(s, 1);
        Assert.NotEqual(SideComparison.GoToOtherSide, s.Guidance.Comparison);
    });

    /// <summary>In air that is too poor the comparison waits, and says so.</summary>
    [Fact]
    public Task PoorAirIsNotCompared() => PanelTests.Run(async f =>
    {
        ScopeSession s = await Start(f, Saved);
        using var vm = new GuidanceViewModel(s);
        var air = new SplitMix64(3);
        for (int i = 0; i < 80; i++) await f.Feed(s, 1, new Point2(air.NextGaussian(), air.NextGaussian()) * 3);
        Assert.Equal(SideComparison.Measuring, s.Guidance.Comparison);
        Assert.StartsWith("The air is too unsteady to compare", vm.Hint);
        await f.Feed(s, 80);
        Assert.Equal(SideComparison.GoToOtherSide, s.Guidance.Comparison);
    });

    /// <summary>What never to touch is said before the first turn and with every turn, but not for an SCT.</summary>
    [Fact]
    public Task TheWarningComesBeforeTheFirstTurn() => PanelTests.Run(async f =>
    {
        const string Warning = "Never touch the secondary's central screw or the spider: that changes the distance between the mirrors.";
        f.SkipPictures();
        ScopeSession s = await f.StartAsync();
        using var vm = new GuidanceViewModel(s);
        using var display = new LargeDisplayViewModel(s);
        await f.Feed(s, 1);
        Assert.Equal((GuidancePanel.Uncalibrated, null), (vm.Panel, vm.Caution));
        s.SetTelescope(new Telescope(TelescopeType.Rc, Answer.Yes, Answer.No));
        await f.Feed(s, 1);
        Assert.Equal(Warning + "\nIf the primary has locking screws, say so under Telescope in Settings. The app then says when to loosen and tighten them.", vm.Caution);
        s.SetTelescope(new Telescope(TelescopeType.Rc, Answer.Yes, Answer.No, Answer.No));
        Assert.Equal((GuidancePanel.Uncalibrated, Warning), (vm.Panel, vm.Caution));
        s.StartScrewCalibration();
        await f.Feed(s, 10);
        Assert.Equal((CalibrationPhaseKind.AwaitingTurn, Warning, Warning), (s.Guidance.CalibrationPhase!.Kind, vm.Caution, display.Notice));
        Assert.Equal("The focuser moves with these screws, so every turn moves the star. Recenter it, then tap Done.", vm.Hint);
        s.SetTelescope(new Telescope(TelescopeType.Rc));
        Assert.Equal(Warning + "\nIf a reducer or flattener is fitted, the results are less certain.", vm.Caution);
    });

    /// <summary>Loose locking screws stay loose when the way of measuring changes: the app still has them tightened before the primary step passes.</summary>
    [Fact]
    public Task LocksStayLooseInAnotherMode() => PanelTests.Run(async f =>
    {
        ScopeSession s = await Start(f, Saved with { SecondaryOffset = new SecondaryOffset(default, 0.001) });
        s.SetTelescope(s.Telescope with { PrimaryHasLocks = Answer.Yes });
        await f.Feed(s, 80, new Point2(8, 0));
        Assert.Equal(LockStep.Loosen, s.Guidance.Locks);
        s.ConfirmScrewTurned();
        s.SetAnalysisMode(AnalysisMode.Fine);
        s.SetAnalysisMode(AnalysisMode.Coarse);
        s.SetFocusSide(FocusSide.Outside);
        await f.Feed(s, 80);
        Assert.Equal((LockStep.Tighten, false), (s.Guidance.Locks, s.Guidance.IsStepDone));
        s.ConfirmScrewTurned();
        await f.Feed(s, 80);
        Assert.Equal((null, true), (s.Guidance.Locks, s.Guidance.IsStepDone));
    });

    /// <summary>What was asked about the locking screws is forgotten when the user says that there are none.</summary>
    [Fact]
    public Task AnotherAnswerEndsWhatWasAskedAboutTheLocks() => PanelTests.Run(async f =>
    {
        ScopeSession s = await Start(f, Saved with { SecondaryOffset = new SecondaryOffset(default, 0.001) });
        Telescope locked = s.Telescope with { PrimaryHasLocks = Answer.Yes };
        s.SetTelescope(locked);
        s.StartScrewCalibration();
        Assert.Equal((LockStep.Loosen, true), (s.Guidance.Locks, s.IsLooseningToCalibrate));
        s.SetTelescope(locked with { PrimaryHasLocks = Answer.No });
        s.SetTelescope(locked);
        Assert.Equal((null, false), (s.Guidance.Locks, s.IsLooseningToCalibrate));
    });

    /// <summary>A telescope that was calibrated before the app asked about locking screws is told about the question too.</summary>
    [Fact]
    public Task ACalibratedTelescopeIsToldAboutTheLocks() => PanelTests.Run(async f =>
    {
        f.SkipPictures();
        f.Side = FocusSide.Outside;
        SessionMountTests.Prepare(f, p => p with { Telescope = new Telescope(TelescopeType.Rc, HasReducerOrFlattener: Answer.No), Calibrations = new[] { Saved } });
        ScopeSession s = await f.StartAsync();
        using var vm = new GuidanceViewModel(s);
        await f.Feed(s, 1);
        Assert.Equal("Has the camera moved?", vm.Title);
        Assert.Contains("If the primary has locking screws, say so under Telescope in Settings.", vm.Caution);
        s.SetTelescope(s.Telescope with { PrimaryHasLocks = Answer.No });
        Assert.DoesNotContain("locking screws", vm.Caution);
    });

    /// <summary>The user is asked to recenter the star when the next turn would move it out of the picture, also on the large display.</summary>
    /// <param name="shift">How far a turn moves the star, in heights of the picture, 240 pixels; there are 64 to the left.</param>
    /// <param name="room">Whether there is room.</param>
    [Theory]
    [InlineData(2, StarRoom.Limited)]
    [InlineData(4, StarRoom.None)]
    public Task ATurnWithoutRoomWaits(double shift, StarRoom room) => PanelTests.Run(async f =>
    {
        var shifts = ScrewIDs.AllCases.ToDictionary(id => id, _ => new Point2(-shift, 0));
        ScopeSession s = await Start(f, Saved with { StarShifts = shifts, SecondaryOffset = new SecondaryOffset(default, 0.001) });
        using var vm = new GuidanceViewModel(s);
        using var display = new LargeDisplayViewModel(s);
        await f.Feed(s, 40, new Point2(-10, 0), new Point2(room == StarRoom.None ? -30 : 0, 0)); // tighten A by 1/4 turn
        Assert.Equal(room, s.Guidance.StarRoom);
        Assert.Equal(vm.Hint, display.Detail);
        if (room == StarRoom.Limited)
        {
            Assert.Equal(0.125, s.Guidance.Instructions[0].Turns);
            Assert.StartsWith("Only turn this far", vm.Hint);
            return;
        }
        Assert.Empty(s.Guidance.Instructions);
        Assert.Equal(("Recenter the star", "Recenter the star", LargeDisplayKind.Recenter), (vm.Title, display.Headline, display.Kind));
        Assert.StartsWith("The next turn would move the star out of the picture.", vm.Hint);
    });
}
