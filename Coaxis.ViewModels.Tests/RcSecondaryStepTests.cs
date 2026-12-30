// Coaxis.ViewModels.Tests/RcSecondaryStepTests.cs
// Purpose:
//   Tests of the secondary step of an RC: whole sessions on the simulated field, which pictures count, and what the user reads.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Coaxis.Core;
using Coaxis.ViewModels;
using Coaxis.ViewModels.Panels;
using static Coaxis.ViewModels.Tests.SessionUser;
using static Coaxis.ViewModels.Tests.UiThread;

namespace Coaxis.ViewModels.Tests;

/// <summary>Closed-loop tests of the secondary step.</summary>
public class RcSecondaryStepByHandTests
{
    /// <summary>Following the app balances the astigmatism of the field stars.</summary>
    /// <param name="x">The secondary's tilt at the start, pixels of shadow movement for a ring with a radius of 30.</param>
    /// <param name="y">The vertical part.</param>
    [Theory]
    [InlineData(2, 1)]
    [InlineData(-1.5, 2)]
    public Task FollowingTheAppBalancesTheField(double x, double y) => BalancesTheField(new Point2(x, y), default, 8);
}

/// <summary>Closed-loop tests of the secondary step with a mount.</summary>
public class RcSecondaryStepWithMountTests
{
    /// <summary>Following the app balances the astigmatism of the field stars.</summary>
    /// <param name="x">The secondary's tilt at the start, pixels of shadow movement for a ring with a radius of 30.</param>
    /// <param name="y">The vertical part.</param>
    [Theory]
    [InlineData(0.3, -2.5)]
    [InlineData(-0.5, -0.4)]
    public Task FollowingTheAppBalancesTheField(double x, double y) => BalancesTheField(new Point2(x, y), default, 8, hasMount: true);
}

/// <summary>Closed-loop tests of the secondary step with a pinched mirror.</summary>
public class RcSecondaryStepPinchedTests
{
    /// <summary>The same astigmatism over the whole field, which no screw changes, does not lead to endless instructions.</summary>
    /// <param name="x">The secondary's tilt at the start, pixels of shadow movement for a ring with a radius of 30.</param>
    /// <param name="y">The vertical part.</param>
    [Theory]
    [InlineData(1.5, -1)]
    [InlineData(0, 0)]
    public Task TheSameAstigmatismEverywhereIsNoError(double x, double y) => BalancesTheField(new Point2(x, y), new Point2(2, 1.5), 8);
}

/// <summary>Tests of what counts and what is shown in the secondary step.</summary>
public class RcSecondaryStepTests
{
    /// <summary>What the screws of the simulated secondary do to the imbalance, as the wizard would find it.</summary>
    private static ScrewCalibration Saved
    {
        get
        {
            var rc = new RcTelescope();
            Point2 before = rc.AstigmatismCenter;
            return new ScrewCalibration(AnalysisMode.Field, ScrewIDs.AllCases.ToDictionary(id => id,
                id => (rc.Turned(Mirror.Secondary, id, 1).AstigmatismCenter - before) * (-2 * rc.DesignAstigmatism / 30)), Mirror.Secondary, FocusSide.Inside);
        }
    }

    /// <summary>Opens the secondary step with the saved screw calibration, made on the other side of focus.</summary>
    /// <param name="f">The fixture.</param>
    /// <param name="tilt">The secondary's tilt.</param>
    /// <returns>The user, who has said that the camera has not moved.</returns>
    private static async Task<SessionUser> Start(SessionFixture f, Point2 tilt)
    {
        var user = new SessionUser(f, FieldStar(Balanceable(tilt)));
        SessionMountTests.Prepare(f, p => p with { Telescope = new Telescope(TelescopeType.Rc, Answer.No, Answer.No), Calibrations = new[] { Saved } });
        await user.OpenSecondaryStep();
        await Until(user, () => user.Panel.Panel == GuidancePanel.Doubtful);
        Assert.Equal("Has the camera moved?", user.Panel.Title);
        user.Panel.KeepCommand.Execute(null);
        return user;
    }

    /// <summary>Lets frames pass, while the user does nothing.</summary>
    /// <param name="user">The user.</param>
    /// <param name="condition">When to stop.</param>
    /// <returns>A task that fails when it takes more than a minute.</returns>
    private static async Task Until(SessionUser user, Func<bool> condition)
    {
        for (int i = 0; i < 120 && !condition(); i++) await user.Frame();
        Assert.True(condition(), $"still at: {user.Panel.Title}, {user.Panel.Hint}");
    }

    /// <summary>
    /// A picture that was begun before the user tapped Done is dropped, and no instruction comes before two that were begun after it.
    /// The app says when to wait and when the measurement is ready, on the panel and on the large display.
    /// </summary>
    [Fact]
    public Task OldPicturesGiveNoInstruction() => SessionUser.Run(async f =>
    {
        using SessionUser user = await Start(f, new Point2(2, 1));
        await Until(user, () => user.Panel.Steps.Count > 0);
        Assert.StartsWith("The measurement is ready.", user.Panel.Hint);
        Assert.Equal((LargeDisplayKind.Turn, user.Panel.Hint), (user.Display.Kind, user.Display.Detail));
        Assert.StartsWith("Off balance: ", user.Display.Reading);

        // From here on the pictures come when the test says so.
        var pictures = new List<(LumaImage Image, TaskCompletionSource<LumaImage> Sent)>();
        f.Camera.Field = settings =>
        {
            var sent = new TaskCompletionSource<LumaImage>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (pictures) pictures.Add((user.Star.RenderField(settings), sent));
            return sent.Task;
        };
        int Count() { lock (pictures) return pictures.Count; }
        await Until(user, () => Count() == 1);
        int steps = f.Feedback.Count;
        ScrewInstruction turn = user.Display.Turn!.Value;
        user.Star.TurnScrew(turn.Screw, turn.Turns / 2);
        user.Panel.DoneCommand.Execute(null);
        Check(false);
        pictures[0].Sent.SetResult(pictures[0].Image); // from before the turn
        await Until(user, () => Count() == 2);
        Check(false);
        Assert.Null(user.Session.Estimate);
        pictures[1].Sent.SetResult(pictures[1].Image);
        await Until(user, () => Count() == 3);
        Check(false); // one picture alone may show the turn itself
        Assert.Equal(steps, f.Feedback.Count);
        pictures[2].Sent.SetResult(pictures[2].Image);
        await Until(user, () => user.Panel.Steps.Count > 0);
        Check(true);
        Assert.Equal("step", f.Feedback[^1]);
        Assert.True(Math.Abs(user.Session.Estimate!.Error - OffBalance(user.Star)) < 2 * user.Session.Uncertainty, "not the telescope after the turn");
        user.Session.Stop();

        // Compares what the user sees. Param isReady: whether there is an instruction.
        void Check(bool isReady)
        {
            Assert.Equal((isReady, isReady), (user.Panel.Steps.Count > 0, user.Panel.DoneCommand.CanExecute(null)));
            Assert.Equal(isReady ? LargeDisplayKind.Turn : LargeDisplayKind.Measuring, user.Display.Kind);
            if (!isReady) Assert.StartsWith("Don't turn a screw now.", user.Panel.Hint);
            Assert.Equal(user.Panel.Hint, user.Display.Detail);
        }
    });

    /// <summary>With the simulated star, Apply makes the turn; the instruction leaves at once, and the next one is about the telescope after it.</summary>
    [Fact]
    public Task ApplyTurnsTheSimulatedSecondary() => PanelTests.Run(async f =>
    {
        SyntheticFrameSource star = FieldStar(Balanceable(new Point2(2, 1)));
        f.MakeStar = _ => star;
        SessionMountTests.Prepare(f, p => p with { Telescope = new Telescope(TelescopeType.Rc, Answer.No, Answer.No), Calibrations = new[] { Saved } });
        ScopeSession s = await f.CreateAsync(simulated: true);
        using var vm = new GuidanceViewModel(s);
        using var display = new LargeDisplayViewModel(s);
        s.Activate();
        await WaitFor(() => s.LatestResult is not null, "a frame");
        s.SetSecondaryStep(true);
        s.KeepScrewCalibration();
        await Ready();
        Assert.Equal(("The measurement is ready. Apply turns the simulated screw.", false), (vm.Hint, vm.DoneCommand.CanExecute(null)));
        RcTelescope before = star.Scene.Rc!;
        display.ApplyCommand.Execute(null);
        Assert.Equal(before.Primary, star.Scene.Rc!.Primary);
        Assert.NotEqual(before.Secondary, star.Scene.Rc.Secondary);
        Assert.Empty(vm.Steps);
        Assert.Equal(LargeDisplayKind.Stop, display.Kind);
        await Ready();
        Assert.True(Math.Abs(s.Estimate!.Error - OffBalance(star)) < 2 * s.Uncertainty);
        s.Stop();

        // Waits for an instruction.
        Task Ready() => WaitFor(() =>
        {
            if (vm.Steps.Count > 0) return true;
            f.Time.Advance(TimeSpan.FromSeconds(0.1));
            return false;
        }, "an instruction");
    });

    /// <summary>A turn without a tap on Done is noticed: the measurement starts over.</summary>
    [Fact]
    public Task ATurnThatNobodyMentionedIsNoticed() => SessionUser.Run(async f =>
    {
        using SessionUser user = await Start(f, new Point2(2, 1));
        await Until(user, () => user.Panel.Steps.Count > 0);
        user.Star.TurnScrew(ScrewID.A, 0.25);
        await Until(user, () => user.Session.Estimate is null);
        Assert.Empty(user.Panel.Steps);
        await Until(user, () => user.Panel.Steps.Count > 0);
        Assert.True(Math.Abs(user.Session.Estimate!.Error - OffBalance(user.Star)) < 2 * user.Session.Uncertainty);
        user.Session.Stop();
    });

    /// <summary>
    /// When a picture shows the turn before the user has finished it, Done stays: the pictures taken during the turn are dropped then too.
    /// </summary>
    [Fact]
    public Task ATurnThatWasNoticedCanStillBeConfirmed() => SessionUser.Run(async f =>
    {
        using SessionUser user = await Start(f, new Point2(2, 1));
        Assert.False(user.Panel.DoneCommand.CanExecute(null)); // nothing was asked for yet
        await Until(user, () => user.Panel.Steps.Count > 0);
        user.Star.TurnScrew(ScrewID.A, 0.25);
        await Until(user, () => user.Session.Estimate is null);
        await Until(user, () => user.Session.Estimate is not null); // one picture from during the turn
        Assert.Empty(user.Panel.Steps);
        Assert.StartsWith("If you are turning a screw, finish the turn and tap Done.", user.Panel.Hint);
        Assert.Equal(user.Panel.Hint, user.Display.Detail);
        user.Star.TurnScrew(ScrewID.A, 0.02);
        user.Panel.DoneCommand.Execute(null);
        Assert.Null(user.Session.Estimate);
        Assert.False(user.Panel.DoneCommand.CanExecute(null));
        Assert.StartsWith("Don't turn a screw now.", user.Panel.Hint);
        user.Session.Stop();
    });

    /// <summary>
    /// An error that is not much larger than its uncertainty is measured for longer before the app asks for a turn, which would otherwise go in a
    /// direction that is mostly noise. Once given, the instruction stays.
    /// </summary>
    /// <param name="x">The direction of the secondary's tilt.</param>
    /// <param name="y">The vertical part.</param>
    [Theory]
    [InlineData(2, 1)]
    [InlineData(-1.5, 2)]
    [InlineData(1, -2)]
    public Task ASmallErrorIsMeasuredForLonger(double x, double y) => SessionUser.Run(async f =>
    {
        var tilt = new Point2(x, y);
        tilt *= 0.013 / OffBalance(FieldStar(Balanceable(tilt)));
        using SessionUser user = await Start(f, tilt);
        await Until(user, () => user.Panel.Steps.Count > 0);
        RollingEstimator.Estimate found = user.Session.Estimate!;
        double uncertainty = user.Session.Uncertainty!.Value;
        Assert.True(found.Error > 2 * uncertainty || uncertainty <= MeasurementUncertainty.FieldLimit / 2 || found.SampleCount >= 40,
            $"a turn for {found.Error} ± {uncertainty} from {found.SampleCount} stars");
        for (int i = 0; i < 20; i++)
        {
            await user.Frame();
            Assert.NotEmpty(user.Panel.Steps);
        }
        user.Session.Stop();
    });

    /// <summary>An instruction does not stay when the field stars can no longer be measured; the app then says why.</summary>
    /// <param name="fails">Whether the camera gives no pictures of the field; otherwise they show too few stars.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AnInstructionEndsWithItsStars(bool fails) => SessionUser.Run(async f =>
    {
        using SessionUser user = await Start(f, new Point2(2, 1));
        await Until(user, () => user.Panel.Steps.Count > 0);
        RcTelescope rc = Balanceable(new Point2(2, 1));
        SyntheticFrameSource few = FieldStar(rc with { FieldStars = rc.FieldStars.Take(3).ToArray() });
        f.Camera.Field = settings => fails ? Task.FromException<LumaImage>(new IOException("No picture.")) : Task.FromResult(few.RenderField(settings));
        await Until(user, () => user.Panel.Steps.Count == 0);
        await Until(user, () => user.Display.Kind == LargeDisplayKind.NotMeasured);
        Assert.StartsWith(fails ? "The field stars could not be measured: No picture." : "Too few field stars: 3 of at least 5", user.Panel.Hint);
        Assert.Null(user.Session.Estimate);
        user.Session.Stop();
    });

    /// <summary>
    /// The primary step that is done offers the secondary step. When that passes without a turn, the telescope is collimated.
    /// </summary>
    [Fact]
    public Task TheStepsLeadToEachOther() => SessionUser.Run(async f =>
    {
        SessionMountTests.Prepare(f, p => p with
        {
            Telescope = new Telescope(TelescopeType.Rc, Answer.No, Answer.No),
            Calibrations = new[]
            {
                Saved,
                new ScrewCalibration(AnalysisMode.Coarse, SessionGuidanceTests.Responses.ToDictionary(r => r.Key, r => r.Value / 60), Mirror.Primary, FocusSide.Outside)
                    with { SecondaryOffset = new SecondaryOffset(default, 0.001) },
            },
        });
        using var user = new SessionUser(f, FieldStar(Balanceable(default)));
        await user.OpenSecondaryStep();
        using var camera = new CameraViewModel(user.Session);
        using var status = new StatusViewModel(user.Session);
        using var settings = new SettingsViewModel(user.Session);
        Assert.Equal("Collimation (Secondary Step)", settings.CollimationTitle); // its buttons are for the secondary's screws
        Assert.False(camera.CanChangeShowsField);
        user.Session.SetShowsField(false);
        Assert.True(user.Session.ShowsField);
        Assert.Equal("Primary Step", user.Panel.SwitchStepLabel);
        user.Panel.SwitchStepCommand.Execute(null);
        Assert.False(user.Session.IsSecondaryStep || user.Session.ShowsField);
        Assert.True(camera.CanChangeShowsField);
        Assert.Equal("Collimation (Coarse)", settings.CollimationTitle);
        Assert.False(user.Panel.SwitchStepCommand.CanExecute(null)); // the star in the centre comes first

        await user.Follow(() => user.Panel.Panel == GuidancePanel.StepDone);
        Assert.Equal(("The primary step is done", "Secondary Step", "Coma"), (user.Panel.Title, user.Panel.SwitchStepLabel, status.ReadingTitle));
        Assert.EndsWith("go on to the secondary step, which uses the stars away from the center.", user.Panel.Hint);
        user.Panel.SwitchStepCommand.Execute(null);
        Assert.True(user.Session.IsSecondaryStep);
        await user.Follow(() => user.Panel.Panel == GuidancePanel.Collimated);
        Assert.Equal(("Collimated", "Off balance", "Collimated"), (user.Panel.Title, status.ReadingTitle, status.ReadingState));
        Assert.StartsWith("Both steps passed in round 2", user.Panel.Hint); // going back from the secondary step began it
        Assert.Equal((0, "Primary Step"), (user.Turns, user.Panel.SwitchStepLabel));
        Assert.True(user.Panel.SwitchStepCommand.CanExecute(null));
        user.Session.Stop();
    });

    /// <summary>
    /// A turn of the secondary that no picture shows and that nobody confirmed still counts: the coma must be checked again before the
    /// telescope is collimated.
    /// </summary>
    [Fact]
    public Task ATurnThatNoPictureShowsNeedsAnotherRound() => SessionUser.Run(async f =>
    {
        SessionMountTests.Prepare(f, p => p with
        {
            Telescope = new Telescope(TelescopeType.Rc, Answer.No, Answer.No, Answer.No),
            Calibrations = new[]
            {
                Saved,
                new ScrewCalibration(AnalysisMode.Coarse, SessionGuidanceTests.Responses.ToDictionary(r => r.Key, r => r.Value / 60), Mirror.Primary, FocusSide.Outside)
                    with { SecondaryOffset = new SecondaryOffset(default, 0.001) },
            },
        });
        using var user = new SessionUser(f, FieldStar(Balanceable(new Point2(2, 1))));
        await user.OpenRc(default);
        await user.Follow(() => user.Session.IsSecondaryStep && user.Panel.Steps.Count > 0);
        Assert.Equal(0, user.Turns); // the primary step passed at once
        var pictures = f.Camera.Field;
        f.Camera.Field = _ => Task.FromException<LumaImage>(new IOException("No picture."));
        await Until(user, () => user.Session.Estimate is null);
        user.Star.SetScene(user.Star.Scene with { Rc = Balanceable(default) }); // turned, without a tap on Done
        f.Camera.Field = pictures;
        await Until(user, () => user.Session.Guidance.IsStepDone || user.Session.Guidance.IsCollimated);
        Assert.Equal((GuidancePanel.StepDone, false), (user.Panel.Panel, user.Panel.DoneCommand.CanExecute(null)));
        user.Session.Stop();
    });

    /// <summary>Without enough field stars the app says what to do in place of an instruction.</summary>
    [Fact]
    public Task TooFewFieldStarsAreReported() => SessionUser.Run(async f =>
    {
        RcTelescope rc = Balanceable(default);
        using var user = new SessionUser(f, FieldStar(rc with { FieldStars = rc.FieldStars.Take(3).ToArray() }));
        await user.OpenSecondaryStep();
        await Until(user, () => user.Panel.CalibrateCommand.CanExecute(null));
        user.Panel.CalibrateCommand.Execute(null);
        await Until(user, () => user.Display.Kind == LargeDisplayKind.NotMeasured);
        Assert.StartsWith("Too few field stars: 3 of at least 5 can be measured.", user.Panel.Hint);
        Assert.Equal(("Field not measured", user.Panel.Hint), (user.Display.Headline, user.Display.Detail));
        user.Session.Stop();
    });

    /// <summary>The step ends with what it is for, and does not begin without it.</summary>
    /// <param name="what">What changes.</param>
    [Theory]
    [InlineData("telescope")]
    [InlineData("mode")]
    [InlineData("star")]
    [InlineData("profile")]
    public Task TheStepEndsWithTheField(string what) => SessionUser.Run(async f =>
    {
        using var user = new SessionUser(f, FieldStar(Balanceable(default)));
        await user.OpenSecondaryStep();
        ScopeSession s = user.Session;
        if (what == "telescope") s.SetTelescope(new Telescope(TelescopeType.Sct));
        else if (what == "mode") s.SetAnalysisMode(AnalysisMode.Fine);
        else if (what == "star") s.SetUsesSimulatedStar(true);
        else s.CreateProfile("C8", new Telescope(TelescopeType.Sct));
        Assert.False(s.IsSecondaryStep);
        Assert.NotEqual(AnalysisMode.Field, s.Guidance.Mode);
        s.SetSecondaryStep(true);
        Assert.Equal(s.CanShowField, s.IsSecondaryStep);
        s.Stop();
    });
}
