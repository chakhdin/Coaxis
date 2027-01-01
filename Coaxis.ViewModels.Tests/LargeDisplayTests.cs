// Coaxis.ViewModels.Tests/LargeDisplayTests.cs
// Purpose:
//   Tests of the large display: what it says in every state of the guidance, that it does not flicker, and its layout.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Coaxis.Core;
using Coaxis.ViewModels;
using Coaxis.ViewModels.Drawing;
using Coaxis.ViewModels.Panels;

namespace Coaxis.ViewModels.Tests;

/// <summary>Tests of <see cref="LargeDisplayViewModel"/>, <see cref="SteadyDisplay"/> and <see cref="LargeLayout"/>.</summary>
public class LargeDisplayTests
{
    /// <summary>The step that the direct tests of <see cref="SteadyDisplay"/> are in.</summary>
    private static readonly LargeDisplayStep Step = new(AnalysisMode.Coarse, Mirror.Secondary, GuidancePanel.Instructions, null, true);

    /// <summary>The problems that keep a frame from being measured, with the words for them.</summary>
    public static TheoryData<AnalysisQuality, string, string> Problems => new()
    {
        { AnalysisQuality.NoStar, "No star found", "No star found. Center a bright star and defocus it." },
        { AnalysisQuality.Saturated | AnalysisQuality.PoorFit, "Star too bright", "Overexposed. Lower the exposure or ISO." },
        { AnalysisQuality.NearEdge | AnalysisQuality.PoorFit, "Star at the edge", "Star is near the edge. Recenter it." },
        { AnalysisQuality.NoShadow, "Star has no shadow", "No central shadow. Defocus further, or use Fine mode near focus." },
        { AnalysisQuality.RatioImplausible, "Not a defocused star", "This doesn't look like a defocused star." },
        { AnalysisQuality.PoorFit, "Image not steady", "Unsteady image (seeing or clouds)." },
    };

    #region What it says

    /// <summary>Starts a session with a saved screw calibration that the user has not confirmed yet.</summary>
    /// <param name="f">The fixture.</param>
    /// <returns>The session.</returns>
    private static Task<ScopeSession> StartCalibrated(SessionFixture f)
    {
        PrepareScrewCalibration(f);
        return f.StartAsync();
    }

    /// <summary>Saves a screw calibration that is right.</summary>
    /// <param name="f">The fixture.</param>
    private static void PrepareScrewCalibration(SessionFixture f)
    {
        var responses = SessionGuidanceTests.Responses.ToDictionary(r => r.Key, r => r.Value * (1 / 60.0)); // pixels to star radii
        SessionMountTests.Prepare(f, p => p with { Calibrations = new[] { new ScrewCalibration(AnalysisMode.Coarse, responses) } });
    }

    /// <summary>Every step of the wizard is on the large display, with the turn as screw, direction and amount.</summary>
    [Fact]
    public Task TheWizardIsShown() => PanelTests.Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        using var vm = new LargeDisplayViewModel(s);
        Assert.False(vm.IsShown); // nothing to follow yet
        s.StartScrewCalibration();
        Assert.True(vm.IsShown);
        await f.Feed(s, 5);
        Assert.Equal((LargeDisplayKind.Measuring, null, "Measuring…", null), (vm.Kind, vm.ScrewTitle, vm.Headline, vm.Amount));
        await f.Feed(s, 5);
        Assert.Equal((LargeDisplayKind.Turn, "Screw A", "Tighten", "1/8 turn"), (vm.Kind, vm.ScrewTitle, vm.Headline, vm.Amount));
        Assert.Equal("If the star moves away from the center, recenter it, then tap Done.", vm.Detail);
        Assert.Equal(ScrewID.A, vm.Turn!.Value.Screw);

        s.ConfirmScrewTurned();
        Assert.Equal((LargeDisplayKind.Measuring, "Measuring the effect of screw A…"), (vm.Kind, vm.Detail));
        await f.Feed(s, 10); // the screw was not turned
        Assert.Equal((LargeDisplayKind.Failed, "Screws not calibrated"), (vm.Kind, vm.Headline));
        Assert.Equal(s.Guidance.CalibrationPhase!.Message, vm.Detail);
        s.CancelScrewCalibration();
        Assert.False(vm.IsShown);
    });

    /// <summary>From the first instruction to the next to collimated, following the display, also with tiny turns that the user only guesses.</summary>
    /// <param name="wobble">How far the seeing moves the shadow, pixels.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(0.2)]
    [InlineData(1)]
    public Task InstructionsLeadToCollimated(double wobble) => PanelTests.Run(async f =>
    {
        f.SkipPictures();
        ScopeSession s = await StartCalibrated(f);
        using var vm = new LargeDisplayViewModel(s);
        Assert.False(vm.IsShown); // whether the camera has moved is asked in the panel
        s.KeepScrewCalibration();
        Assert.True(vm.IsShown);
        Assert.Equal((LargeDisplayKind.NoPicture, "No picture"), (vm.Kind, vm.Headline));
        var shadow = new Point2(-8, -9);
        await f.Feed(s, 2, shadow);
        Assert.Equal(LargeDisplayKind.Measuring, vm.Kind);
        await f.Feed(s, 14, shadow);
        Assert.Equal(LargeDisplayKind.Turn, vm.Kind);
        Assert.StartsWith("Shadow offset: ", vm.Reading);
        Assert.EndsWith(" ± ?", vm.Reading);

        var said = new List<string>();
        var random = new SplitMix64(21);
        for (int i = 0; i < 15 && vm.Kind != LargeDisplayKind.Collimated; i++)
        {
            if (vm.Turn is { } turn)
            {
                said.Add($"{vm.ScrewTitle} {vm.Headline}");
                Assert.True(turn.Tighten || Math.Abs(turn.Turns) <= 1.0 / 16, $"{vm.Headline} {vm.Amount}"); // tightening alone can correct every error here
                shadow += SessionGuidanceTests.Responses[turn.Screw] * (turn.Turns * (Math.Abs(turn.Turns) < GuidanceSolver.TinyTurn ? 0.6 : 1));
            }
            await SessionGuidanceTests.FeedSeeing(f, s, random, 40, shadow, wobble);
        }
        Assert.Equal((LargeDisplayKind.Collimated, "Collimated"), (vm.Kind, vm.Headline));
        Assert.Equal($"Shadow offset: {Display.Percent(s.Estimate!.Error)} ± {Display.Percent(s.Uncertainty!.Value)}", vm.Reading);
        Assert.Equal("For the final touch, focus close to the star and switch to Fine.", vm.Detail);
        Assert.Contains("Screw A Tighten", said);
        Assert.Contains("Screw B Tighten", said);
    });

    /// <summary>The screen is told of an uncertainty with the frame that made it known, not with the next one.</summary>
    [Fact]
    public Task TheUncertaintyIsShownAtOnce() => PanelTests.Run(async f =>
    {
        f.SkipPictures();
        ScopeSession s = await StartCalibrated(f);
        using var vm = new LargeDisplayViewModel(s);
        s.KeepScrewCalibration();
        string? onScreen = null;
        vm.PropertyChanged += (_, _) => onScreen = vm.Reading;
        for (int i = 0; i < 40 && s.Uncertainty is null; i++) await f.Feed(s, 1, new Point2(8, 0));
        Assert.NotNull(s.Uncertainty);
        Assert.Equal(vm.Reading, onScreen);
    });

    /// <summary>During guidance, the display says that the seeing is too poor to judge.</summary>
    [Fact]
    public Task SeeingTooPoorIsShown() => PanelTests.Run(async f =>
    {
        f.SkipPictures();
        ScopeSession s = await StartCalibrated(f);
        using var vm = new LargeDisplayViewModel(s);
        s.KeepScrewCalibration();
        await SessionGuidanceTests.FeedSeeing(f, s, new SplitMix64(9), 100, default, 3);
        Assert.True(vm.IsShown);
        Assert.Equal((LargeDisplayKind.SeeingTooPoor, "Seeing too poor to judge"), (vm.Kind, vm.Headline));
        Assert.Equal(vm.Guidance.Hint, vm.Detail);
    });

    /// <summary>When frames cannot be measured, the same place says why, during guidance and in the wizard.</summary>
    /// <param name="problem">What is wrong with the frames.</param>
    /// <param name="headline">The words for it.</param>
    /// <param name="detail">What to do.</param>
    [Theory]
    [MemberData(nameof(Problems))]
    public Task ItSaysWhyItCannotMeasure(AnalysisQuality problem, string headline, string detail) => PanelTests.Run(async f =>
    {
        bool isBad = false;
        f.Analyze = (image, _, mode) =>
        {
            AnalysisResult good = RingAnalyzer.Analyze(image, mode);
            return (image, isBad ? good with { Quality = problem, Coarse = null } : good);
        };
        ScopeSession s = await StartCalibrated(f);
        using var vm = new LargeDisplayViewModel(s);
        s.KeepScrewCalibration();
        await f.Feed(s, 15, new Point2(8, 0));
        Assert.Equal(LargeDisplayKind.Turn, vm.Kind);
        isBad = true;
        await f.Feed(s, 3, new Point2(8, 0));
        Assert.Equal(LargeDisplayKind.Turn, vm.Kind); // a few bad frames change nothing
        await f.Feed(s, 40, new Point2(8, 0));
        Assert.Equal((LargeDisplayKind.NotMeasured, headline, detail), (vm.Kind, vm.Headline, vm.Detail));
        Assert.Null(vm.Turn);
        s.StartScrewCalibration();
        await f.Feed(s, 1);
        Assert.Equal((LargeDisplayKind.NotMeasured, headline), (vm.Kind, vm.Headline));
    });

    /// <summary>A camera that fails takes the instruction away at once and is named as the reason.</summary>
    [Fact]
    public Task AFailedCameraIsNamed() => PanelTests.Run(async f =>
    {
        ScopeSession s = await StartCalibrated(f);
        using var vm = new LargeDisplayViewModel(s);
        s.KeepScrewCalibration();
        await f.Feed(s, 15, new Point2(8, 0));
        Assert.Equal(LargeDisplayKind.Turn, vm.Kind);
        f.Camera.End(new InvalidOperationException("Cable out."));
        await UiThread.WaitFor(() => vm.Kind == LargeDisplayKind.NoPicture, "the failure");
        Assert.Equal(s.StatusMessage, vm.Detail);
        Assert.Contains("Cable out.", vm.Detail);
        Assert.Null(vm.Notice); // not the same message twice
    });

    /// <summary>No screw may be turned while the mount moves: the display says so at once.</summary>
    [Fact]
    public Task AMovingMountPausesIt() => PanelTests.Run(async f =>
    {
        f.MountClock = new SystemMountClock();
        PrepareScrewCalibration(f);
        (ScopeSession s, _) = await SessionMountTests.Connect(f);
        using var vm = new LargeDisplayViewModel(s);
        s.Jog(JogDirection.Up);
        await UiThread.WaitFor(() => s.Guidance.IsPaused, "the move");
        Assert.False(vm.IsShown); // centering the star before guidance keeps the panels
        s.Jog(null);
        await UiThread.WaitFor(() => !s.Guidance.IsPaused, "the stop");

        s.KeepScrewCalibration();
        await f.Feed(s, 15, new Point2(8, 0));
        Assert.Equal(LargeDisplayKind.Turn, vm.Kind);
        s.Jog(JogDirection.Up);
        await UiThread.WaitFor(() => s.Guidance.IsPaused, "the move");
        Assert.True(vm.IsShown);
        Assert.Equal((LargeDisplayKind.Paused, "Wait: mount is moving"), (vm.Kind, vm.Headline));
        Assert.Null(vm.Turn);
        s.Jog(null);
    });

    /// <summary>With slow frames, a few that cannot be measured already take long enough to say why.</summary>
    [Fact]
    public Task SlowFramesDoNotHideAProblem() => PanelTests.Run(async f =>
    {
        bool isBad = false;
        f.Analyze = (image, _, mode) =>
        {
            AnalysisResult good = RingAnalyzer.Analyze(image, mode);
            return (image, isBad ? good with { Quality = AnalysisQuality.NoStar, Coarse = null } : good);
        };
        ScopeSession s = await StartCalibrated(f);
        using var vm = new LargeDisplayViewModel(s);
        s.KeepScrewCalibration();
        await f.Feed(s, 15, new Point2(8, 0), interval: 2);
        Assert.Equal(LargeDisplayKind.Turn, vm.Kind);
        isBad = true;
        await f.Feed(s, 3, new Point2(8, 0), interval: 2);
        Assert.Equal((LargeDisplayKind.NotMeasured, "No star found"), (vm.Kind, vm.Headline));
    });

    /// <summary>When the readings in the wizard differ too much to be used, the display says so instead of measuring for ever.</summary>
    [Fact]
    public Task TheWizardSaysThatTheImageIsNotSteady() => PanelTests.Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        using var vm = new LargeDisplayViewModel(s);
        s.StartScrewCalibration();
        for (int i = 0; i < 10; i++)
        {
            await f.Feed(s, 1, new Point2(6, 0));
            await f.Feed(s, 1, new Point2(-6, 0));
            await f.Feed(s, 1, new Point2(0, 6));
        }
        Assert.True(s.Guidance.CalibrationPhase!.IsMeasuring);
        Assert.Equal((LargeDisplayKind.NotMeasured, "Image not steady"), (vm.Kind, vm.Headline));
        await f.Feed(s, 15);
        Assert.Equal(LargeDisplayKind.Turn, vm.Kind);
    });

    /// <summary>A camera that fails while the wizard waits for a turn takes that instruction away too.</summary>
    [Fact]
    public Task AFailedCameraIsNamedInTheWizard() => PanelTests.Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        using var vm = new LargeDisplayViewModel(s);
        s.StartScrewCalibration();
        await f.Feed(s, 10);
        Assert.Equal(LargeDisplayKind.Turn, vm.Kind);
        f.Camera.End(new InvalidOperationException("Cable out."));
        await UiThread.WaitFor(() => s.LatestResult is null, "the failure");
        Assert.Equal((LargeDisplayKind.NoPicture, null), (vm.Kind, vm.Turn));
    });

    /// <summary>After the mount has moved, the display goes on with the screw the user was turning, also when another needs more.</summary>
    [Fact]
    public Task AMoveDoesNotChangeTheScrew() => PanelTests.Run(async f =>
    {
        f.MountClock = new SystemMountClock();
        PrepareScrewCalibration(f);
        (ScopeSession s, _) = await SessionMountTests.Connect(f);
        using var vm = new LargeDisplayViewModel(s);
        s.KeepScrewCalibration();
        await f.Feed(s, 15, new Point2(8, -3));
        Assert.Equal("Screw B", vm.ScrewTitle);
        s.Jog(JogDirection.Up);
        await UiThread.WaitFor(() => s.Guidance.IsPaused, "the move");
        s.Jog(null);
        await UiThread.WaitFor(() => !s.Guidance.IsPaused, "the stop");
        await f.Feed(s, 15, new Point2(8, 3));
        Assert.Equal(ScrewID.C, s.Guidance.Instructions[0].Screw);
        Assert.Equal("Screw B", vm.ScrewTitle);
    });

    /// <summary>The screws of the primary are named as such, because the panel that says so is hidden.</summary>
    [Fact]
    public Task ThePrimaryIsNamed() => PanelTests.Run(async f =>
    {
        var responses = SessionGuidanceTests.Responses.ToDictionary(r => r.Key, r => r.Value * (1 / 60.0));
        SessionMountTests.Prepare(f, p => p with
        {
            Telescope = p.Telescope with { Type = TelescopeType.Rc },
            Calibrations = new[] { new ScrewCalibration(AnalysisMode.Coarse, responses, Mirror.Primary) },
        });
        ScopeSession s = await f.StartAsync();
        using var vm = new LargeDisplayViewModel(s);
        s.KeepScrewCalibration();
        await f.Feed(s, 1);
        Assert.False(vm.IsShown); // the comparison needs the panel's longer explanation
        await SessionGuidanceTests.CompareSides(f, s);
        await f.Feed(s, 15, new Point2(8, 0));
        Assert.True(vm.IsShown);
        Assert.Equal((LargeDisplayKind.Turn, "Adjust the primary"), (vm.Kind, vm.Detail));
        Assert.StartsWith("Coma: ", vm.Reading);
    });

    /// <summary>A reading that got worse is a question for the user, on the display.</summary>
    [Fact]
    public Task AWorseReadingIsShown() => PanelTests.Run(async f =>
    {
        ScopeSession s = await StartCalibrated(f);
        using var vm = new LargeDisplayViewModel(s);
        s.KeepScrewCalibration();
        await f.Feed(s, 45, new Point2(8, 0));
        await f.Feed(s, 60, new Point2(14, 0));
        Assert.True(vm.IsShown);
        Assert.Equal((LargeDisplayKind.Doubtful, "The reading got worse"), (vm.Kind, vm.Headline));
        Assert.True(vm.Guidance.KeepCommand.CanExecute(null));
    });

    /// <summary>The user can go back to the panels, and to the display again.</summary>
    [Fact]
    public Task ItCanBeHidden() => PanelTests.Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        using var vm = new LargeDisplayViewModel(s);
        Assert.False(vm.ShowCommand.CanExecute(null));
        s.StartScrewCalibration();
        Assert.False(vm.ShowCommand.CanExecute(null));
        vm.HideCommand.Execute(null);
        Assert.False(vm.IsShown);
        await f.Feed(s, 12);
        Assert.False(vm.IsShown);
        Assert.True(vm.ShowCommand.CanExecute(null));
        vm.ShowCommand.Execute(null);
        Assert.True(vm.IsShown);
    });

    /// <summary>On a collimated telescope whose screws the user has not begun with, the panels stay.</summary>
    [Fact]
    public Task CollimatedAloneDoesNotOpenIt() => PanelTests.Run(async f =>
    {
        ScopeSession s = await StartCalibrated(f);
        using var vm = new LargeDisplayViewModel(s);
        await f.Feed(s, 65);
        Assert.True(s.Guidance.IsCollimated);
        Assert.False(vm.IsShown);
    });

    /// <summary>With the simulated star, Apply turns the screw on the display.</summary>
    [Fact]
    public Task ApplyTurnsTheSimulatedScrew() => PanelTests.Run(async f =>
    {
        var star = new SyntheticFrameSource(new SyntheticFrameSource.SceneSettings { FramesPerSecond = 100, SeeingJitter = 0.1 });
        f.Star = star;
        ScopeSession s = await f.CreateAsync(simulated: true);
        using var vm = new LargeDisplayViewModel(s);
        s.Activate();
        s.StartScrewCalibration();
        for (int i = 0; i < 3; i++)
        {
            await UiThread.WaitFor(() => s.Guidance.CalibrationPhase?.Kind == CalibrationPhaseKind.AwaitingTurn, "the measurement");
            Assert.False(vm.ApplyCommand.CanExecute(null)); // Done turns the screw in the wizard
            s.ConfirmScrewTurned();
        }
        await UiThread.WaitFor(() => vm.ApplyCommand.CanExecute(null), "an instruction");
        Point2 before = star.Scene.ShadowOffset;
        vm.ApplyCommand.Execute(null);
        Assert.Equal(LargeDisplayKind.Stop, vm.Kind);
        Assert.False(vm.ApplyCommand.CanExecute(null)); // a second press would turn the screw too far
        await UiThread.WaitFor(() => star.Scene.ShadowOffset != before, "the applied turn");
        Assert.True(star.Scene.ShadowOffset.Length < before.Length);
        s.Stop();
    });

    #endregion

    #region No flicker

    /// <summary>What is wanted when there are turns to make.</summary>
    /// <returns>The message.</returns>
    private static LargeMessage Turns() => new(Step, LargeDisplayKind.Turn);

    /// <summary>A turn, counted in sixteenths.</summary>
    /// <param name="screw">The screw.</param>
    /// <param name="sixteenths">How far; negative loosens.</param>
    /// <returns>The instruction.</returns>
    private static ScrewInstruction Turn(ScrewID screw, double sixteenths) => new(screw, sixteenths / 16);

    /// <summary>The screw stays until it is done, also when another needs a larger turn; the amount follows.</summary>
    [Fact]
    public void AScrewIsFinishedBeforeTheNext()
    {
        var display = new SteadyDisplay();
        display.Update(Turns(), new[] { Turn(ScrewID.A, 4), Turn(ScrewID.B, 3) }, 0);
        display.Update(Turns(), new[] { Turn(ScrewID.B, 3), Turn(ScrewID.A, 2) }, 0.1);
        Assert.Equal(Turn(ScrewID.A, 2), display.Shown!.Turn);

        LargeMessage done = display.Update(Turns(), new[] { Turn(ScrewID.B, 3) }, 0.2);
        Assert.Equal((LargeDisplayKind.Stop, null), (done.Kind, done.Turn)); // at once, so that the user does not turn too far
        Assert.Equal(LargeDisplayKind.Stop, display.Update(Turns(), new[] { Turn(ScrewID.B, 3) }, 1.1).Kind);
        Assert.Equal(Turn(ScrewID.B, 3), display.Update(Turns(), new[] { Turn(ScrewID.B, 3) }, 1.3).Turn);
    }

    /// <summary>An amount between two sixteenths does not jump to and fro.</summary>
    [Fact]
    public void TheAmountDoesNotJump()
    {
        var display = new SteadyDisplay();
        var shown = new List<double>();
        foreach (double sixteenths in new[] { 3.4, 3.6, 3.4, 3.7, 3.3, 2.6, 2.4, 2.2, 2.4, 2.6 })
            shown.Add(display.Update(Turns(), new[] { Turn(ScrewID.A, sixteenths) }, 0).Turn!.Value.Turns * 16);
        Assert.Equal(new double[] { 3, 3, 3, 3, 3, 3, 3, 2, 2, 2 }, shown);
    }

    /// <summary>What is left of a turn when less than 1/32 remains is a turn of its own, after "Stop turning", and stays "a tiny amount".</summary>
    [Fact]
    public void ATinyRestIsATurnOfItsOwn()
    {
        var display = new SteadyDisplay();
        display.Update(Turns(), new[] { Turn(ScrewID.A, 1) }, 0);
        ScrewInstruction[] rest = { Turn(ScrewID.A, 0.3) };
        Assert.Equal(LargeDisplayKind.Stop, display.Update(Turns(), rest, 0.1).Kind);
        Assert.Equal(LargeDisplayKind.Stop, display.Update(Turns(), rest, 1).Kind);
        Assert.Equal("a tiny amount", display.Update(Turns(), rest, 1.2).Turn!.Value.AmountText);
        foreach (double sixteenths in new[] { 0.55, 0.4, 0.6, 0.2 })
            Assert.Equal("a tiny amount", display.Update(Turns(), new[] { Turn(ScrewID.A, sixteenths) }, 1.3).Turn!.Value.AmountText);
        Assert.Equal("1/8 turn", display.Update(Turns(), new[] { Turn(ScrewID.A, 2) }, 1.4).Turn!.Value.AmountText);
    }

    /// <summary>A finished turn leaves the display, also while noise shows and hides a tiny rest.</summary>
    [Fact]
    public void AFinishedTurnDoesNotStay()
    {
        var display = new SteadyDisplay();
        display.Update(Turns(), new[] { Turn(ScrewID.A, 8) }, 0);
        var settling = new LargeMessage(Step, LargeDisplayKind.Settling);
        for (int i = 1; i <= 12; i++)
        {
            LargeMessage shown = i % 2 == 0 ? display.Update(settling, Array.Empty<ScrewInstruction>(), i * 0.1) : display.Update(Turns(), new[] { Turn(ScrewID.A, 0.3) }, i * 0.1);
            Assert.Equal(i <= 10, shown.Turn == Turn(ScrewID.A, 8));
        }
    }

    /// <summary>When two ways to correct are equally good, the display does not swing between them.</summary>
    [Fact]
    public void EqualCorrectionsDoNotSwing()
    {
        var display = new SteadyDisplay();
        ScrewInstruction[] one = { Turn(ScrewID.A, 6), Turn(ScrewID.B, -5) }, other = { Turn(ScrewID.C, 6), Turn(ScrewID.B, -5) };
        for (int i = 0; i < 50; i++)
            Assert.Equal(ScrewID.A, display.Update(Turns(), i % 2 == 0 ? one : other, i * 0.1).Turn!.Value.Screw);
        for (int i = 50; i < 65; i++) display.Update(Turns(), other, i * 0.1);
        Assert.Equal(ScrewID.C, display.Shown!.Turn!.Value.Screw); // a change that lasts is followed
    }

    /// <summary>Frames that can only sometimes be measured do not make the display flash; a lasting problem shows.</summary>
    [Fact]
    public void ShortGapsDoNotShow()
    {
        var display = new SteadyDisplay();
        var lost = new LargeMessage(Step, LargeDisplayKind.NotMeasured, AnalysisQuality.NoStar);
        var measuring = new LargeMessage(Step, LargeDisplayKind.Measuring);
        ScrewInstruction[] turns = { Turn(ScrewID.A, 4) };
        for (int i = 0; i < 40; i++)
            Assert.Equal(LargeDisplayKind.Turn, (i % 2 == 0 ? display.Update(Turns(), turns, i * 0.1) : display.Update(lost, Array.Empty<ScrewInstruction>(), i * 0.1)).Kind);
        for (int i = 0; i < 12; i++) display.Update(lost, Array.Empty<ScrewInstruction>(), 5 + i * 0.1);
        Assert.Equal(lost, display.Shown);
        for (int i = 0; i < 20; i++) Assert.Equal(lost, display.Update(i % 2 == 0 ? measuring : lost, Array.Empty<ScrewInstruction>(), 7 + i * 0.1));
        Assert.Equal(LargeDisplayKind.Turn, display.Update(Turns(), turns, 9.1).Kind); // a new measurement is of use at once
    }

    /// <summary>Another step of the guidance, such as a moving mount, shows at once.</summary>
    [Fact]
    public void AnotherStepShowsAtOnce()
    {
        var display = new SteadyDisplay();
        display.Update(Turns(), new[] { Turn(ScrewID.A, 4) }, 0);
        var paused = new LargeMessage(Step with { Panel = GuidancePanel.Paused }, LargeDisplayKind.Paused);
        Assert.Equal(paused, display.Update(paused, Array.Empty<ScrewInstruction>(), 0));
    }

    /// <summary>Once the last screw is done, nothing asks for a turn.</summary>
    [Fact]
    public void AfterTheLastScrewItIsAlmostThere()
    {
        var display = new SteadyDisplay();
        display.Update(Turns(), new[] { Turn(ScrewID.A, 1) }, 0);
        var settling = new LargeMessage(Step, LargeDisplayKind.Settling);
        Assert.Equal(LargeDisplayKind.Stop, display.Update(settling, Array.Empty<ScrewInstruction>(), 0.1).Kind);
        Assert.Equal(LargeDisplayKind.Settling, display.Update(settling, Array.Empty<ScrewInstruction>(), 1.2).Kind);
    }

    #endregion

    #region Layout

    /// <summary>
    /// Everything has its place without overlap, and the smallest text of the instruction is at least 13% of the window's height.
    /// </summary>
    /// <param name="width">The width inside the window, in units of 1/96 inch.</param>
    /// <param name="height">The height inside it, without title bar and taskbar.</param>
    [Theory]
    [InlineData(1366, 688)] // 1366 x 768
    [InlineData(910, 432)] // 1366 x 768 at 150%
    [InlineData(1200, 768)] // as the app starts
    [InlineData(1280, 640)] // 1920 x 1080 at 150%
    [InlineData(1920, 1000)]
    [InlineData(720, 408)] // the smallest window
    public void TheLayoutHolds(double width, double height)
    {
        const double titleBar = 32;
        LargeLayout at = LargeLayout.Arrange(width, height);
        Assert.True(at.FontSize >= 0.13 * (height + titleBar), $"{at.FontSize / (height + titleBar):P1}");
        AssertHolds(at, width, height);
    }

    /// <summary>In a window taller than wide, the pictures go below the words.</summary>
    [Fact]
    public void ATallWindowStacks()
    {
        LargeLayout at = LargeLayout.Arrange(720, 1000);
        AssertHolds(at, 720, 1000);
        Assert.True(at.Star.Y > at.Words.Y + at.Words.Height);
        Assert.True(at.FontSize > 90);
    }

    /// <summary>A window without a size yet gives nothing that WinUI would fail on.</summary>
    [Fact]
    public void NoRoomIsNoProblem()
    {
        LargeLayout at = LargeLayout.Arrange(0, 0);
        Assert.All(new[] { at.Words, at.Diagram, at.Star, at.Reading }, r => Assert.True(r.Width >= 0 && r.Height >= 0));
        Assert.True(at.FontSize > 0);
    }

    /// <summary>The words of every state fit in the lines they have.</summary>
    [Fact]
    public Task TheWordsFit() => PanelTests.Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        foreach (LargeDisplayKind kind in Enum.GetValues<LargeDisplayKind>())
            foreach (AnalysisQuality problem in kind == LargeDisplayKind.NotMeasured
                ? Problems.Select(p => (AnalysisQuality)p[0]) : new[] { AnalysisQuality.None })
            {
                string words = LargeDisplayViewModel.HeadlineFor(new LargeMessage(Step, kind, problem, Turn(ScrewID.A, 1)));
                int lines = 1, used = 0;
                foreach (string word in words.Split(' '))
                {
                    Assert.True(word.Length <= LargeLayout.LineLength, word);
                    if (used > 0 && used + 1 + word.Length > LargeLayout.LineLength) { lines++; used = 0; }
                    used += (used > 0 ? 1 : 0) + word.Length;
                }
                Assert.True(lines <= (kind == LargeDisplayKind.Turn ? 1 : LargeLayout.Lines), words);
            }
        Assert.True(ScrewInstruction.FormatTurns(31 / 16.0).Length <= LargeLayout.LineLength);
        Assert.True(ScrewInstruction.FormatTurns(0.01).Length <= LargeLayout.LineLength);
    });

    /// <summary>Checks that the places are inside the window, above the bar, and apart.</summary>
    /// <param name="at">The layout.</param>
    /// <param name="width">The window's width.</param>
    /// <param name="height">The window's height.</param>
    private static void AssertHolds(LargeLayout at, double width, double height)
    {
        ViewRect[] places = { at.Words, at.Diagram, at.Star, at.Reading };
        Assert.All(places, r => Assert.True(r.X >= 0 && r.Y >= 0 && r.X + r.Width <= width && r.Y + r.Height <= height - LargeLayout.BarHeight, r.ToString()));
        for (int i = 0; i < places.Length; i++)
            for (int j = i + 1; j < places.Length; j++)
            {
                ViewRect a = places[i], b = places[j];
                Assert.True(a.X + a.Width <= b.X || b.X + b.Width <= a.X || a.Y + a.Height <= b.Y || b.Y + b.Height <= a.Y, $"{a} {b}");
            }
        Assert.True(at.Star.Width >= 100, "the star must stay visible");
        Assert.True(at.Reading.Width >= 29 * 14 * 0.56, "the reading must fit"); // "Ring asymmetry: 0.050 ± 0.015" in letters of 14
        Assert.True(LargeLayout.Lines * LargeLayout.LineSpacing * at.FontSize + 2 * LargeLayout.LineSpacing * at.DetailSize <= at.Words.Height + 0.001, "the words are too high");
    }

    /// <summary>A part of the picture is shown as large as fits, with everything drawn over it in its place.</summary>
    [Fact]
    public void ThePictureCanBeZoomed()
    {
        PictureLayout at = PictureLayout.FitPart(100, 50, new PixelRect(40, 10, 20, 20), 200, 200)!.Value;
        Assert.Equal(10, at.Scale);
        Assert.Equal((1000.0, 500.0), (at.Width, at.Height));
        Assert.Equal(new Point2(100, 100), at.Map(new Point2(49.5, 19.5))); // the middle of the part is the middle of the view
        Assert.Null(PictureLayout.FitPart(100, 50, new PixelRect(40, 10, 0, 20), 200, 200));
        Assert.Null(PictureLayout.FitPart(100, 50, new PixelRect(40, 10, 20, 20), 0, 200));
    }

    #endregion
}
