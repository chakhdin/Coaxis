// Coaxis.ViewModels.Tests/PanelTests.cs
// Purpose:
//   Tests of the texts, enabled states and commands of the status, guidance and camera panels.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using Coaxis.Core;
using Coaxis.ViewModels;
using Coaxis.ViewModels.Panels;
using static Coaxis.ViewModels.Tests.UiThread;

namespace Coaxis.ViewModels.Tests;

/// <summary>Tests of the panels beside the picture.</summary>
public class PanelTests
{
    /// <summary>Runs a test with a fixture on the UI thread.</summary>
    /// <param name="body">The test.</param>
    /// <returns>The running test.</returns>
    internal static Task Run(Func<SessionFixture, Task> body) => RunAsync(async ui =>
    {
        using var f = new SessionFixture(ui);
        await body(f);
    });

    #region Display

    /// <summary>Numbers read as in the Apple apps, and a value that is not a number is a dash.</summary>
    [Fact]
    public void NumbersAreReadable()
    {
        Assert.Equal("3.4%", Display.Percent(0.0341));
        Assert.Equal("1/30 s", Display.Exposure(1 / 30.0));
        Assert.Equal("0.5 s", Display.Exposure(0.5));
        Assert.Equal("0.3 s", Display.Exposure(0.3));
        Assert.Equal("1 min", Display.Minutes(5));
        Assert.Equal("12 min", Display.Minutes(12.4 * 60));
        foreach (double bad in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
        {
            Assert.Equal("–", Display.Percent(bad));
            Assert.Equal("–", Display.Exposure(bad));
            Assert.Equal("–", Display.Minutes(bad));
            Assert.Equal("–", Display.Reading(AnalysisMode.Coarse, bad));
            Assert.Equal("–", Display.Reading(AnalysisMode.Fine, bad));
        }
        Assert.Equal("–", Display.Exposure(0));
        Assert.Equal("–", Display.Exposure(-1));
        Assert.Equal("–", Display.Exposure(double.Epsilon));
        Assert.Equal("0.034", Display.Reading(AnalysisMode.Fine, 0.0341));
    }

    /// <summary>A log line shows the local time, the direction and the text.</summary>
    /// <param name="kind">The kind of line.</param>
    /// <param name="mark">Its mark.</param>
    [Theory]
    [InlineData(MountLogEntry.LineKind.Sent, "→")]
    [InlineData(MountLogEntry.LineKind.Received, "←")]
    [InlineData(MountLogEntry.LineKind.Echo, "↺")]
    [InlineData(MountLogEntry.LineKind.Info, "•")]
    [InlineData(MountLogEntry.LineKind.Error, "!")]
    public void LogLinesAreMarked(MountLogEntry.LineKind kind, string mark)
    {
        var local = new DateTime(2026, 12, 21, 21, 5, 9, DateTimeKind.Local);
        Assert.Equal($"21:05:09 {mark} hello", Display.LogLine(new MountLogEntry(1, new DateTimeOffset(local), kind, "hello")));
    }

    #endregion

    #region Status

    /// <summary>From waiting to a reading to collimated.</summary>
    [Fact]
    public Task StatusFollowsTheReading() => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        using var vm = new StatusViewModel(s);
        Assert.False(vm.HasReading);
        Assert.Equal("Waiting for frames…", vm.WaitingText);
        await f.FeedOne(s, SessionFixture.Dark());
        Assert.Equal("Looking for a star…", vm.WaitingText);
        Assert.Equal(new[] { "No star found. Center a bright star and defocus it." }, vm.Warnings);

        int raised = 0;
        vm.PropertyChanged += (_, _) => raised++;
        await f.Feed(s, 6, new Point2(8, 0));
        Assert.True(raised > 0);
        Assert.True(vm.HasReading);
        Assert.Equal("± ?", vm.Uncertainty);
        Assert.Equal("Shadow offset", vm.ReadingTitle);
        Assert.Equal(Display.Percent(s.Estimate!.Error), vm.Reading);
        Assert.False(vm.IsWithinUncertainty);
        Assert.Null(vm.ReadingState);
        Assert.InRange(vm.Steadiness, 0, 1);
        Assert.Empty(vm.Warnings);

        await f.Feed(s, 30);
        Assert.Equal("± " + Display.Percent(s.Uncertainty!.Value), vm.Uncertainty);
        Assert.True(vm.IsWithinUncertainty);
        Assert.Equal("Almost there…", vm.ReadingState);
        await f.Feed(s, 40);
        Assert.Equal("Collimated", vm.ReadingState);
        Assert.Matches("^[0-9]+ fps$", vm.FramesPerSecond);

        Assert.Null(vm.Recording);
        await s.SetRecordingAsync(true);
        await f.Feed(s, 1);
        Assert.Equal("REC 1", vm.Recording);
    });

    /// <summary>Without a message, the panel says what the mount is doing, or that the star is simulated.</summary>
    [Fact]
    public Task StatusSaysWhatIsGoingOn() => Run(async f =>
    {
        Assert.Equal("Calibrating mount…", StatusViewModel.NoteFor(new MountState { Activity = MountActivity.Calibrating("up") }, true));
        Assert.Equal("Recentering…", StatusViewModel.NoteFor(new MountState { Activity = MountActivity.Recentering(2) }, true));
        Assert.Equal("Searching for the star…", StatusViewModel.NoteFor(new MountState { Activity = MountActivity.Searching(1, 8) }, false));
        Assert.Equal("Going to Vega…", StatusViewModel.NoteFor(new MountState { Activity = MountActivity.Slewing("Vega") }, false));
        Assert.Equal("Simulated star", StatusViewModel.NoteFor(new MountState { Activity = MountActivity.Jogging }, true));
        Assert.Null(StatusViewModel.NoteFor(new MountState { Activity = MountActivity.Idle }, false));
        Assert.Equal("The connection to the mount was lost. Cable out.", StatusViewModel.NoteFor(new MountState { Connection = MountConnection.Reconnecting("Cable out.") }, false));
        Assert.Equal("The connection was lost while the mount moved, so it may still be moving. Cable out.",
            StatusViewModel.NoteFor(new MountState { Connection = MountConnection.Reconnecting("Cable out."), WasLostWhileMoving = true }, false));
        var connected = new MountState { Connection = MountConnection.Connected("EQ6") };
        Assert.Equal("Stopping…", StatusViewModel.NoteFor(connected with { Stopping = MountStopping.Asked }, true));
        Assert.Equal(MountCoordinator.MayBeMoving, StatusViewModel.NoteFor(connected with { Stopping = MountStopping.NotConfirmed, StopReason = "Why." }, true));
        Assert.Equal("Why. Automatic recentering is off until you turn it on again in the Mount panel.",
            StatusViewModel.NoteFor(connected with { StopReason = "Why.", IsTrackingLost = true }, true));
        Assert.Equal("The mount is not tracking the stars.", StatusViewModel.NoteFor(connected with { IsTrackingLost = true }, false));
        Assert.Contains("Use Pulse Guiding", StatusViewModel.NoteFor(connected with { CanMoveAxes = false, OffersPulseGuiding = true }, false));
        Assert.DoesNotContain("Use Pulse Guiding", StatusViewModel.NoteFor(connected with { CanMoveAxes = false }, false));
        Assert.Contains("other side of its pier", StatusViewModel.NoteFor(connected with { CalibrationProblem = MountCalibrationProblem.PierSideChanged }, false));

        ScopeSession s = await f.StartAsync(simulated: true);
        using var vm = new StatusViewModel(s);
        Assert.Equal("Simulated star", vm.Note);
        int raised = 0;
        vm.PropertyChanged += (_, _) => raised++;
        s.SetUsesSimulatedStar(false);
        Assert.Null(vm.Note);
        Assert.True(raised > 0);
    });

    /// <summary>Every problem in the picture has its warning, in the Apple apps' order.</summary>
    [Fact]
    public Task EveryQualityProblemIsExplained() => Run(async f =>
    {
        AnalysisQuality all = AnalysisQuality.NoStar | AnalysisQuality.Saturated | AnalysisQuality.NearEdge
            | AnalysisQuality.NoShadow | AnalysisQuality.RatioImplausible | AnalysisQuality.PoorFit;
        f.Analyze = (image, _, mode) => (image, new AnalysisResult(mode, all, image.Width, image.Height, 0, 0, null, null, 0, null, null, null));
        ScopeSession s = await f.StartAsync();
        using var vm = new StatusViewModel(s);
        await f.Feed(s, 1);
        Assert.Equal(new[]
        {
            "No star found. Center a bright star and defocus it.",
            "Overexposed. Lower the exposure or ISO.",
            "Star is near the edge. Recenter it.",
            "No central shadow. Defocus further, or use Fine mode near focus.",
            "This doesn't look like a defocused SCT star.",
            "Unsteady image (seeing or clouds).",
        }, vm.Warnings);
        IReadOnlyList<string> before = vm.Warnings;
        await f.Feed(s, 1);
        Assert.Same(before, vm.Warnings); // an unchanged list keeps its object, so the screen does not rebuild it
    });

    /// <summary>The seeing is shown only for the mode on screen.</summary>
    [Fact]
    public void SeeingBelongsToItsMode()
    {
        var poor = new SeeingReading(AnalysisMode.Coarse, SeeingRating.Poor, 0.1, 2);
        Assert.Same(poor, StatusViewModel.SeeingFor(AnalysisMode.Coarse, poor));
        Assert.Null(StatusViewModel.SeeingFor(AnalysisMode.Fine, poor));
        Assert.Null(StatusViewModel.SeeingFor(AnalysisMode.Fine, null));
    }

    /// <summary>In Fine mode the focus meter shows the star's size.</summary>
    [Fact]
    public Task FocusIsShownInFineMode() => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        using var vm = new StatusViewModel(s);
        Assert.False(vm.HasFocus);
        Assert.Equal("–", vm.FocusSize);
        s.SetAnalysisMode(AnalysisMode.Fine);
        await f.Feed(s, 6, fine: true);
        Assert.True(vm.HasFocus);
        Assert.Matches(@"^[0-9]+\.[0-9] px$", vm.FocusSize);
        Assert.Matches(@"^best [0-9]+\.[0-9]$", vm.FocusBest);
        Assert.True(vm.IsAtBestFocus);
        Assert.NotEmpty(vm.FocusHistory);
        vm.ResetFocusCommand.Execute(null);
        Assert.False(vm.HasFocus);
    });

    /// <summary>A disposed panel stops listening.</summary>
    [Fact]
    public Task DisposedPanelsAreQuiet() => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        var vm = new StatusViewModel(s);
        vm.PropertyChanged += (_, _) => Assert.Fail("disposed");
        vm.Dispose();
        vm.Dispose();
        await f.Feed(s, 1);
    });

    #endregion

    #region Guidance

    /// <summary>The wizard's texts and buttons, step by step.</summary>
    [Fact]
    public Task WizardTexts() => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        using var vm = new GuidanceViewModel(s);
        Assert.Equal((GuidancePanel.Camera, "No picture yet"), (vm.Panel, vm.Title));
        Assert.StartsWith("Plug the camera in", vm.Hint);
        await f.FeedOne(s, SessionFixture.Dark());
        Assert.Equal((GuidancePanel.Star, "Find a star"), (vm.Panel, vm.Title));
        await f.Feed(s, 1);
        Assert.Equal(GuidancePanel.Uncalibrated, vm.Panel);
        Assert.Equal("Screws not calibrated", vm.Title);
        Assert.Equal("The arrow points to the thin side of the ring. Calibrate to get screw-by-screw instructions.", vm.Hint);
        Assert.False(vm.DoneCommand.CanExecute(null));
        Assert.False(vm.CancelCommand.CanExecute(null));

        vm.CalibrateCommand.Execute(null);
        Assert.Equal(GuidancePanel.Calibrating, vm.Panel);
        Assert.Equal("Calibrating screws", vm.Title);
        Assert.Equal("Hold steady while the pattern is measured.", vm.Text);
        Assert.Equal("Pick any secondary screw as A. B and C follow clockwise as you face the front of the scope.", vm.Hint);
        Assert.True(vm.IsMeasuring);
        await f.Feed(s, 5);
        Assert.Equal(0.5, vm.MeasurementProgress, 6);
        await f.Feed(s, 5);

        Assert.Equal("Tighten screw A by 1/8 turn (clockwise, facing the front).", vm.Text);
        Assert.Equal("If the star moves away from the center, recenter it, then tap Done.", vm.Hint);
        Assert.Equal(ScrewID.A, vm.Screw);
        Assert.False(vm.IsMeasuring);
        Assert.True(vm.DoneCommand.CanExecute(null));
        vm.DoneCommand.Execute(null);
        Assert.Equal("Measuring the effect of screw A…", vm.Text);
        Assert.Null(vm.Hint);
        Assert.False(vm.DoneCommand.CanExecute(null));

        await f.Feed(s, 10); // the screw was not turned
        Assert.True(vm.HasFailed);
        Assert.Equal(("Repeat Screw A", "Start Over"), (vm.RepeatLabel, vm.CalibrateLabel));
        Assert.Equal(s.Guidance.CalibrationPhase!.Message, vm.Text);
        Assert.StartsWith("Repeat measures again", vm.Hint);
        Assert.Equal(ScrewID.A, vm.Screw);
        vm.CalibrateCommand.Execute(null); // Start Over
        Assert.False(vm.HasFailed);
        Assert.False(vm.RepeatCommand.CanExecute(null));
        for (int i = 0; i < 15; i++) await f.FeedOne(s, SessionFixture.Dark());
        Assert.StartsWith("No star", vm.Hint); // why the measurement does not go on
        await f.Feed(s, 1);
        vm.CancelCommand.Execute(null);
        Assert.Equal(GuidancePanel.Uncalibrated, vm.Panel);
        s.SetAnalysisMode(AnalysisMode.Fine);
        Assert.Equal(GuidancePanel.Focus, vm.Panel); // the user turns the focuser now, perhaps through focus
        s.SetFocusSide(FocusSide.Outside);
        Assert.Equal("The arrow points to the bright side of the rings. Calibrate in Fine mode for instructions.", vm.Hint);
    });

    /// <summary>Calibrated: instructions, then the collimated message.</summary>
    [Fact]
    public Task InstructionsThenCollimated() => Run(async f =>
    {
        var responses = SessionGuidanceTests.Responses.ToDictionary(r => r.Key, r => r.Value * (1 / 60.0)); // pixels to star radii
        SessionMountTests.Prepare(f, p => p with { Calibrations = new[] { new ScrewCalibration(AnalysisMode.Coarse, responses) { Side = FocusSide.Outside } } });
        ScopeSession s = await f.StartAsync();
        using var vm = new GuidanceViewModel(s);
        await f.Feed(s, 1);
        Assert.Equal(GuidancePanel.Doubtful, vm.Panel);
        Assert.Equal("Has the camera moved?", vm.Title);
        Assert.Equal("The screws were calibrated earlier. If the camera has been taken off or turned since then, the app can name the wrong screw.", vm.Hint);
        Assert.Equal("Recalibrate", vm.CalibrateLabel);
        Assert.Equal("It Hasn't Moved", vm.KeepLabel);
        Assert.True(vm.KeepCommand.CanExecute(null));
        vm.KeepCommand.Execute(null);
        Assert.False(vm.KeepCommand.CanExecute(null));
        Assert.Equal(GuidancePanel.Instructions, vm.Panel);
        Assert.Equal(("Measuring…", "Don't turn a screw now."), (vm.Title, vm.Hint));
        Assert.Empty(vm.Steps);
        await f.Feed(s, 6, new Point2(8, 0));
        Assert.Equal("Adjust the secondary", vm.Title);
        Assert.NotEmpty(vm.Steps);
        ScrewInstruction first = s.Guidance.Instructions[0];
        Assert.Equal($"Screw {first.Screw.Label()}", vm.Steps[0].Title);
        Assert.Equal($"{(first.Tighten ? "Tighten" : "Loosen")} {first.AmountText}", vm.Steps[0].Text);
        Assert.False(vm.ApplyCommand.CanExecute(vm.Steps[0])); // only the simulated star has screws the app can turn
        Assert.False(vm.CanApply);

        // A new reading changes the amounts, not the rows, so a button in a row keeps the focus and a click is not lost.
        ScrewStep row = vm.Steps[0];
        IReadOnlyList<ScrewStep> rows = vm.Steps;
        var changed = new List<string?>();
        row.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        await f.Feed(s, 8, new Point2(9, 0));
        Assert.NotEqual(first, s.Guidance.Instructions[0]);
        Assert.Same(rows, vm.Steps);
        Assert.Same(row, vm.Steps[0]);
        Assert.Equal(s.Guidance.Instructions[0], row.Instruction);
        Assert.Contains(string.Empty, changed);

        await f.Feed(s, 60);
        Assert.Equal(GuidancePanel.Collimated, vm.Panel);
        Assert.Equal("Collimated", vm.Title);
        Assert.Equal("Calibrate", vm.CalibrateLabel);
        Assert.Equal("For the final touch, focus close to the star and switch to Fine.", vm.Hint);
        vm.SwitchToFineCommand.Execute(null);
        Assert.Equal(AnalysisMode.Fine, s.AnalysisMode);
        Assert.False(vm.SwitchToFineCommand.CanExecute(null));
    });

    /// <summary>Seeing too poor to judge has its own panel, with advice for each mode.</summary>
    [Fact]
    public Task SeeingTooPoorTexts() => Run(async f =>
    {
        f.SkipPictures();
        ScopeSession s = await f.StartAsync();
        using var vm = new GuidanceViewModel(s);
        using var status = new StatusViewModel(s);
        await SessionGuidanceTests.FeedSeeing(f, s, new SplitMix64(9), 100, default, 3);
        Assert.Equal(GuidancePanel.SeeingTooPoor, vm.Panel);
        Assert.Equal("Seeing too poor to judge", vm.Title);
        Assert.Equal("The error is hidden by the wobble of the air. Wait for steadier air; the app keeps measuring.", vm.Hint);
        Assert.False(vm.SwitchToFineCommand.CanExecute(null));
        Assert.Null(status.ReadingState);
        Assert.Equal("Poor seeing: the reading wanders. Wait for steadier air.", status.SeeingAdvice);
    });

    /// <summary>For an RC the texts are about the primary, seen from behind, and say that one star does not prove collimation.</summary>
    [Fact]
    public Task RcTexts() => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        using var vm = new GuidanceViewModel(s);
        Assert.Equal(Mirror.Secondary, vm.Mirror);
        s.SetTelescope(new Telescope(TelescopeType.Rc));
        Assert.Equal(Mirror.Primary, vm.Mirror);
        await f.Feed(s, 1);
        vm.CalibrateCommand.Execute(null);
        Assert.Equal("Pick any primary screw as A. B and C follow clockwise as you look at the back of the scope.", vm.Hint);
        await f.Feed(s, 10);
        Assert.Equal("Tighten screw A by 1/8 turn (clockwise, seen from behind).", vm.Text);
        await SessionGuidanceTests.CalibrateScrews(f, s, default);
        await SessionGuidanceTests.CompareSides(f, s);
        await f.Feed(s, 15, new Point2(8, 0));
        Assert.Equal("Adjust the primary", vm.Title);
        await f.Feed(s, 60);
        Assert.Equal((GuidancePanel.StepDone, "The primary step is done"), (vm.Panel, vm.Title));
        Assert.False(s.Guidance.IsCollimated);
        Assert.False(vm.SwitchStepCommand.CanExecute(null)); // this camera gives no pictures of the field
        Assert.StartsWith("The star in the center looks right. That alone does not prove that an RC is collimated", vm.Hint);
    });

    /// <summary>A reducer or flattener that is or may be fitted to an RC makes the results less certain.</summary>
    [Fact]
    public Task ReducerMakesResultsLessCertain() => Run(async f =>
    {
        ScopeSession s = await f.CreateAsync();
        using var vm = new GuidanceViewModel(s);
        int raised = 0;
        vm.PropertyChanged += (_, _) => raised++;
        // The caution for a telescope.
        string? Caution(Telescope telescope)
        {
            s.SetTelescope(telescope);
            return vm.Caution;
        }
        Assert.Null(vm.Caution);
        Assert.Equal("If a reducer or flattener is fitted, the results are less certain.", Caution(new Telescope(TelescopeType.Rc)));
        Assert.Null(Caution(new Telescope(TelescopeType.Rc, HasReducerOrFlattener: Answer.No)));
        raised = 0;
        Assert.Equal("A reducer or flattener is fitted, so the results are less certain.",
            Caution(new Telescope(TelescopeType.Rc, HasReducerOrFlattener: Answer.Yes)));
        Assert.True(raised > 0);
        Assert.Null(Caution(new Telescope(TelescopeType.Rc, HasReducerOrFlattener: Answer.No)));
        Assert.Null(Caution(new Telescope(TelescopeType.Sct, HasReducerOrFlattener: Answer.Yes)));
    });

    /// <summary>What the panel says when a turn made the reading worse.</summary>
    [Fact]
    public Task WorseReadingTexts() => Run(async f =>
    {
        var responses = SessionGuidanceTests.Responses.ToDictionary(r => r.Key, r => r.Value * (1 / 60.0));
        SessionMountTests.Prepare(f, p => p with { Calibrations = new[] { new ScrewCalibration(AnalysisMode.Coarse, responses) } });
        ScopeSession s = await f.StartAsync();
        using var vm = new GuidanceViewModel(s);
        vm.KeepCommand.Execute(null);
        await f.Feed(s, 45, new Point2(8, 0));
        await f.Feed(s, 60, new Point2(14, 0));
        Assert.Equal(GuidancePanel.Doubtful, vm.Panel);
        Assert.Equal("The reading got worse", vm.Title);
        Assert.Equal("If you turned the screw as shown, the calibration no longer fits. The camera may have turned. If the shadow has gone, turn the last screw back before you recalibrate.", vm.Hint);
        Assert.Equal("Keep Going", vm.KeepLabel);
        Assert.Empty(vm.Steps);
        vm.CalibrateCommand.Execute(null);
        Assert.Equal(GuidancePanel.Calibrating, vm.Panel);
    });

    /// <summary>A correction of more than half a turn is done in two goes.</summary>
    /// <param name="turns">The largest turn.</param>
    /// <param name="big">Whether it counts as big.</param>
    [Theory]
    [InlineData(0.5, false)]
    [InlineData(0.51, true)]
    [InlineData(-0.75, true)]
    public void BigCorrectionsAreHalved(double turns, bool big) => Assert.Equal(
        big ? "That is a big correction: do about half, then check again."
            : "Make the first adjustment, recenter the star if needed, and let the reading settle.",
        GuidanceViewModel.Advice(new[] { new ScrewInstruction(ScrewID.A, turns) }));

    /// <summary>The fine-mode collimated message.</summary>
    [Fact]
    public void FineIsTheEnd() => Assert.Equal("The rings are even. You're done.", GuidanceViewModel.CollimatedHint(AnalysisMode.Fine));

    #endregion

    #region Camera

    /// <summary>Sliders are logarithmic and off while exposure is automatic.</summary>
    [Fact]
    public Task CameraSliders() => Run(async f =>
    {
        ScopeSession s = await f.CreateAsync();
        using var vm = new CameraViewModel(s);
        Assert.True(vm.ShowsAutoExposure);
        Assert.False(vm.ShowsExposure);
        Assert.False(vm.ShowsOptics);
        f.Camera.Capabilities = new CameraCapabilities(new[] { CameraLens.Wide, CameraLens.Telephoto }, new ClosedRange(0.001, 10),
            new ClosedRange(50, 3200), new ClosedRange(1, 5), supportsFocusLock: true);
        s.Activate();
        await WaitFor(() => vm.ShowsExposure);
        Assert.Equal((-3.0, 0.0), (vm.ExposureMinimum, vm.ExposureMaximum)); // at most 1 s
        Assert.True(vm.HasExposureSlider);
        Assert.Equal("1/30 s", vm.ExposureText);
        Assert.Equal(("ISO", "400"), (vm.SensitivityTitle, vm.SensitivityText));

        Assert.False(vm.CanSetExposure);
        vm.Exposure = -2;
        Assert.Equal(1 / 30.0, s.CameraSettings.ExposureDuration, 6);
        vm.AutoExposure = false;
        Assert.True(vm.CanSetExposure);
        vm.Exposure = -2;
        Assert.Equal(0.01, s.CameraSettings.ExposureDuration, 6);
        Assert.Equal("1/100 s", vm.ExposureText);
        vm.Sensitivity = Math.Log10(800);
        Assert.Equal("800", vm.SensitivityText);
        vm.Sensitivity = double.NaN;
        Assert.Equal("800", vm.SensitivityText);

        Assert.True(vm.ShowsLenses);
        Assert.Equal(new[] { "Wide (1×)", "Telephoto" }, vm.Lenses.Select(l => l.Title));
        Assert.True(vm.ShowsZoomSlider);
        Assert.False(vm.ShowsZoomChoice);
        vm.Zoom = 2.5;
        Assert.Equal("2.5×", vm.ZoomText);
        Assert.True(vm.ShowsFocus);
        vm.LensPosition = 0.5;
        Assert.Equal("0.50", vm.LensPositionText);
    });

    /// <summary>Picking a camera: from ASCOM's dialog, from the Alpaca cameras found, and back to one plugged in.</summary>
    [Fact]
    public Task PickingACamera() => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        using var vm = new CameraViewModel(s);
        Assert.Equal("Camera: ZWO or USB, plugged into this PC", vm.ChosenCamera);
        Assert.False(vm.UsePluggedInCommand.CanExecute(null));
        f.PickCamera = () => Task.FromResult<string?>("Some.Camera");
        await vm.PickAscomCommand.ExecuteAsync(null);
        Assert.Equal(new CameraChoice(DriverKind.Ascom, "Some.Camera", 0, "Some.Camera"), s.CameraChoice);
        Assert.Equal("Camera: Some.Camera", vm.ChosenCamera);
        f.PickCamera = () => Task.FromResult<string?>(null); // cancelled
        await vm.PickAscomCommand.ExecuteAsync(null);
        Assert.NotNull(s.CameraChoice);
        f.PickCamera = () => Task.FromException<string?>(new AscomException(AscomErrorKind.Unreachable, "no platform"));
        await vm.PickAscomCommand.ExecuteAsync(null);
        Assert.Equal("no platform", vm.ChoiceMessage);

        await vm.FindAlpacaCommand.ExecuteAsync(null);
        Assert.StartsWith("No Alpaca camera found.", vm.ChoiceMessage);
        CameraChoice a = new(DriverKind.Alpaca, "http://a:1", 0, "A"), b = a with { Number = 1, Name = "B" };
        string? asked = null;
        f.FindCameras = address =>
        {
            asked = address;
            return Task.FromResult<IReadOnlyList<CameraChoice>>(new[] { a, b });
        };
        vm.AlpacaAddress = "a:1";
        await vm.FindAlpacaCommand.ExecuteAsync(null);
        Assert.Equal(("a:1", null, null), (asked, vm.ChoiceMessage, vm.SelectedCamera));
        vm.SelectedCamera = b;
        Assert.Equal(b, s.CameraChoice);
        f.FindCameras = _ => Task.FromResult<IReadOnlyList<CameraChoice>>(new[] { a });
        await vm.FindAlpacaCommand.ExecuteAsync(null);
        Assert.Equal(a, s.CameraChoice);

        vm.UsePluggedInCommand.Execute(null);
        Assert.Null(s.CameraChoice);
        s.SetUsesSimulatedStar(true);
        Assert.False(vm.ShowsChoice);
        Assert.False(vm.PickAscomCommand.CanExecute(null));
    });

    /// <summary>A USB camera shows its gain, and zooms by exactly 1× or 2×.</summary>
    [Fact]
    public Task GainCameras() => Run(async f =>
    {
        f.Camera.Capabilities = new CameraCapabilities(new[] { CameraLens.Wide }, new ClosedRange(0.001, 0.001), new ClosedRange(400, 400),
            new ClosedRange(1, 2), supportsFocusLock: false, Sensitivity.Gain);
        ScopeSession s = await f.StartAsync();
        using var vm = new CameraViewModel(s);
        Assert.Equal(("Gain", ZWOGain.Gain(s.CameraSettings.Iso).ToString()), (vm.SensitivityTitle, vm.SensitivityText));
        Assert.False(vm.HasSensitivitySlider);
        Assert.False(vm.HasExposureSlider);
        Assert.True(vm.ShowsZoomChoice);
        Assert.False(vm.ShowsZoomSlider);
        Assert.False(vm.ShowsLenses);
        Assert.False(vm.ShowsFocus);
        vm.Zoom = 2;
        Assert.Equal(2, s.CameraSettings.Zoom);
    });

    /// <summary>A camera with ISO that zooms by cropping offers 1× and 2×, not zooms in between that it does not have.</summary>
    [Fact]
    public Task IsoCamerasThatCrop() => Run(async f =>
    {
        f.Camera.Capabilities = new CameraCapabilities(new[] { CameraLens.Wide }, new ClosedRange(0.001, 1), new ClosedRange(100, 800),
            new ClosedRange(1, 2), supportsFocusLock: false, Sensitivity.Iso, isoSteps: new double[] { 100, 800 }, onlyWholeZoom: true);
        ScopeSession s = await f.StartAsync();
        using var vm = new CameraViewModel(s);
        Assert.Equal("ISO", vm.SensitivityTitle);
        Assert.True(vm.ShowsZoomChoice);
        Assert.False(vm.ShowsZoomSlider);
    });

    /// <summary>A camera that exposes by itself has no exposure controls, only an explanation.</summary>
    [Fact]
    public Task AutoOnlyCameras() => Run(async f =>
    {
        f.Camera.Capabilities = new CameraCapabilities(new[] { CameraLens.Wide }, new ClosedRange(0.001, 1), new ClosedRange(400, 400),
            new ClosedRange(1, 1), supportsFocusLock: false, Sensitivity.Gain, manualExposure: false);
        ScopeSession s = await f.StartAsync();
        using var vm = new CameraViewModel(s);
        Assert.False(vm.ShowsAutoExposure);
        Assert.False(vm.ShowsExposure);
        Assert.False(vm.ShowsZoomChoice);
        Assert.Equal("This camera sets its own exposure. For a camera whose exposure can be set, see Help.", CameraViewModel.AutoOnlyText);
    });

    #endregion
}
