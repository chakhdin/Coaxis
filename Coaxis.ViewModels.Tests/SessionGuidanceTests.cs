// Coaxis.ViewModels.Tests/SessionGuidanceTests.cs
// Purpose:
//   Tests of the session's guidance: the screw wizard, instructions, the collimated state, focus and seeing.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using Coaxis.Core;
using Coaxis.ViewModels;
using static Coaxis.ViewModels.Tests.UiThread;

namespace Coaxis.ViewModels.Tests;

/// <summary>Tests of <see cref="ScopeSession"/>'s guidance half.</summary>
public class SessionGuidanceTests
{
    /// <summary>How far a full turn of each screw moves the shadow, pixels.</summary>
    internal static readonly Dictionary<ScrewID, Point2> Responses = new()
    {
        [ScrewID.A] = new Point2(40, 0), [ScrewID.B] = new Point2(-20, 35), [ScrewID.C] = new Point2(-20, -35),
    };

    /// <summary>Runs a test with a fixture on the UI thread.</summary>
    /// <param name="body">The test.</param>
    /// <returns>The running test.</returns>
    private static Task Run(Func<SessionFixture, Task> body) => RunAsync(async ui =>
    {
        using var f = new SessionFixture(ui);
        await body(f);
    });

    /// <summary>Takes the wizard from start to finish, turning the screws it asks for.</summary>
    /// <param name="f">The fixture.</param>
    /// <param name="s">The session, running.</param>
    /// <param name="shadow">Where the shadow is at the start.</param>
    /// <returns>Where the shadow is at the end.</returns>
    internal static async Task<Point2> CalibrateScrews(SessionFixture f, ScopeSession s, Point2 shadow)
    {
        if (s.FocusSide is null) s.SetFocusSide(FocusSide.Outside); // another telescope was chosen
        s.StartScrewCalibration();
        for (int i = 0; i < 20 && s.Guidance.CalibrationPhase is { } phase; i++)
        {
            Assert.NotEqual(CalibrationPhaseKind.Failed, phase.Kind);
            if (phase.Kind == CalibrationPhaseKind.AwaitingTurn)
            {
                shadow += Responses[phase.Screw!.Value] * s.Guidance.CalibrationStep;
                s.ConfirmScrewTurned();
            }
            else await f.Feed(s, 10, shadow);
        }
        Assert.Null(s.Guidance.CalibrationPhase);
        return shadow;
    }

    /// <summary>Takes the star of an RC to the other side of focus and back into view, as the app asks for its comparison.</summary>
    /// <param name="f">The fixture.</param>
    /// <param name="s">The session, running, with a screw calibration of the primary.</param>
    /// <param name="coma">How far coma moves the shadow, pixels.</param>
    /// <param name="offset">How far the secondary's place moves it outside focus, pixels.</param>
    /// <returns>A task that completes when the sides are compared.</returns>
    internal static async Task CompareSides(SessionFixture f, ScopeSession s, Point2 coma = default, Point2 offset = default)
    {
        for (int i = 0; i < 100 && s.Guidance.Comparison is { } step; i++)
        {
            Assert.Empty(s.Guidance.Instructions);
            if (step == SideComparison.GoToOtherSide) s.GoToOtherSide();
            await f.Feed(s, 1, coma + offset * (s.FocusSide == FocusSide.Outside ? 1 : -1));
        }
        Assert.Null(s.Guidance.Comparison);
        Assert.True(s.IsComaMeasured);
    }

    /// <summary>The wizard asks for A, B and C in turn, measures ten samples each time, and saves the result.</summary>
    [Fact]
    public Task WizardCalibratesTheScrews() => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        s.StartScrewCalibration();
        await f.Feed(s, 9, new Point2(3, -2));
        Assert.Equal(CalibrationPhase.MeasuringBaseline(ScrewID.A), s.Guidance.CalibrationPhase);
        Assert.Equal(0.9, s.Guidance.MeasurementProgress, 6);
        await f.Feed(s, 1, new Point2(3, -2));
        Assert.Equal(CalibrationPhase.AwaitingTurn(ScrewID.A), s.Guidance.CalibrationPhase);
        s.CancelScrewCalibration();
        Assert.Null(s.Guidance.CalibrationPhase);
        f.Feedback.Clear();

        await CalibrateScrews(f, s, new Point2(3, -2));
        Assert.Equal(new[] { "step", "step", "step", "calibrated" }, f.Feedback);
        Assert.True(s.Guidance.IsCalibrated);
        await s.FlushAsync();
        ScrewCalibration saved = Assert.Single(ProfileLoader.Load(f.Store).Profiles.Active.Calibrations);
        Assert.Equal(40 / 60.0, saved.Responses[ScrewID.A].X, 1);
        Assert.Equal(35 / 60.0, saved.Responses[ScrewID.B].Y, 1);
    });

    /// <summary>
    /// The user who defocuses further after a turn, as the app asks when the shadow is out of reach, still gets the right screw calibration:
    /// the smaller share that the shadow's offset then has of the ring is not the effect of the screw.
    /// </summary>
    [Fact]
    public Task DefocusingInTheWizardDoesNotSpoilIt() => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        var shadow = new Point2(-14, 8);
        double radius = 50;
        s.StartScrewCalibration();
        for (int i = 0; i < 100 && s.Guidance.CalibrationPhase is { } phase; i++)
        {
            if (phase.Kind == CalibrationPhaseKind.AwaitingTurn)
            {
                shadow += Responses[phase.Screw!.Value] * s.Guidance.CalibrationStep;
                s.ConfirmScrewTurned();
                radius = 60;
            }
            f.Time.Advance(TimeSpan.FromSeconds(0.1));
            await f.FeedOne(s, StarRenderer.Render(new StarRenderer.Defocused
            {
                Width = 320, Height = 240, Center = new Point2(159.5, 119.5), OuterRadius = radius, InnerRadius = 0.35 * radius, ShadowOffset = shadow, Noise = 0,
            }));
        }
        Assert.True(s.Guidance.IsCalibrated);
        await s.FlushAsync();
        ScrewCalibration saved = Assert.Single(ProfileLoader.Load(f.Store).Profiles.Active.Calibrations);
        foreach ((ScrewID screw, Point2 pixels) in Responses)
            Assert.True((saved.Responses[screw] - pixels / radius).Length < 0.05 * pixels.Length / radius, $"{screw}: {saved.Responses[screw]} instead of {pixels / radius}");
    });

    /// <summary>
    /// A change of zoom in the wizard, and in Fine a star of another size, are not taken for the effect of a screw: they do not change the error.
    /// </summary>
    /// <param name="mode">The mode; in Coarse the zoom changes, in Fine the size of the star.</param>
    [Theory]
    [InlineData(AnalysisMode.Coarse)]
    [InlineData(AnalysisMode.Fine)]
    public Task AnotherSizeWithTheSameErrorDoesNotSpoilTheWizard(AnalysisMode mode) => Run(async f =>
    {
        var error = new Point2(-0.3, 0.2);
        double radius = 30;
        var center = new Point2(159.5, 119.5);
        f.Analyze = (image, _, _) => (image, new AnalysisResult(mode, AnalysisQuality.None, 320, 240, 10, 200, center, radius, 0,
            mode == AnalysisMode.Fine ? null : new CoarseMeasurement(new Circle(center, radius), new Circle(center + error * radius, 0.35 * radius), error * radius, error.Length, error.Angle, 0.2, 0.2),
            mode == AnalysisMode.Fine ? new FineMeasurement(center, radius, 2 * radius, 3 * radius, error.Length, error.Angle, new double[] { 1 }) : null, null));
        ScopeSession s = await f.StartAsync();
        s.SetAnalysisMode(mode);
        s.SetFocusSide(FocusSide.Outside);
        s.StartScrewCalibration();
        for (int i = 0; i < 100 && s.Guidance.CalibrationPhase is { } phase; i++)
        {
            if (phase.Kind == CalibrationPhaseKind.AwaitingTurn)
            {
                error += Responses[phase.Screw!.Value] / 60 * s.Guidance.CalibrationStep;
                s.ConfirmScrewTurned();
                if (mode == AnalysisMode.Coarse && phase.Screw == ScrewID.A) s.SetCameraSettings(s.CameraSettings with { Zoom = s.CameraSettings.Zoom + 1 });
                radius = 60;
            }
            f.Time.Advance(TimeSpan.FromSeconds(0.1));
            await f.FeedOne(s, new LumaImage(320, 240, 12));
        }
        Assert.True(s.Guidance.IsCalibrated);
        await s.FlushAsync();
        ScrewCalibration saved = Assert.Single(ProfileLoader.Load(f.Store).Profiles.Active.Calibrations);
        foreach ((ScrewID screw, Point2 pixels) in Responses)
            Assert.True((saved.Responses[screw] - pixels / 60).Length < 1e-6, $"{screw}: {saved.Responses[screw]} instead of {pixels / 60}");
    });

    /// <summary>A turn that changed nothing fails the wizard with an explanation.</summary>
    [Fact]
    public Task WizardNoticesAnUnturnedScrew() => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        s.StartScrewCalibration();
        await f.Feed(s, 10);
        s.ConfirmScrewTurned();
        await f.Feed(s, 10);
        Assert.Equal(CalibrationPhaseKind.Failed, s.Guidance.CalibrationPhase!.Kind);
        s.ConfirmScrewTurned(); // nothing to confirm
        Assert.Equal(CalibrationPhaseKind.Failed, s.Guidance.CalibrationPhase!.Kind);
    });

    /// <summary>Only the turn that changed nothing is made again; the screws before it are not lost.</summary>
    [Fact]
    public Task AnUnturnedScrewIsRepeated() => Run(async f =>
    {
        f.SkipPictures();
        ScopeSession s = await f.StartAsync();
        s.RepeatScrewTurn(); // nothing to repeat
        s.StartScrewCalibration();
        await f.Feed(s, 10);
        Point2 shadow = default;
        bool forgot = false;
        for (int i = 0; i < 20 && s.Guidance.CalibrationPhase is { } phase; i++)
        {
            if (phase.Kind == CalibrationPhaseKind.Failed)
            {
                Assert.Equal(ScrewID.B, s.Guidance.UnfeltScrew);
                s.RepeatScrewTurn();
                Assert.Equal(CalibrationPhase.MeasuringBaseline(ScrewID.B), s.Guidance.CalibrationPhase);
            }
            else if (phase.Kind == CalibrationPhaseKind.AwaitingTurn)
            {
                if (phase.Screw == ScrewID.B && !forgot) forgot = true;
                else shadow += Responses[phase.Screw!.Value] * s.Guidance.CalibrationStep;
                s.ConfirmScrewTurned();
            }
            else await f.Feed(s, 10, shadow);
        }
        Assert.True(forgot && s.Guidance.IsCalibrated);
        await s.FlushAsync();
        ScrewCalibration saved = Assert.Single(ProfileLoader.Load(f.Store).Profiles.Active.Calibrations);
        Assert.All(Responses, r => Assert.True((saved.Responses[r.Key] - r.Value / 60).Length < 1e-6, $"{r.Key}: {saved.Responses[r.Key]}"));
    });

    /// <summary>Instructions appear after five samples and lead back to an even ring.</summary>
    [Fact]
    public Task InstructionsNeedFiveSamples() => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        await CalibrateScrews(f, s, default);
        var shadow = new Point2(10, 0);
        s.Stop();
        s.Start();
        await WaitFor(() => f.Camera.Starts == 2 && f.Camera.IsRunning); // not the run being stopped
        await f.Feed(s, 4, shadow);
        Assert.Empty(s.Guidance.Instructions);
        await f.Feed(s, 1, shadow);
        Assert.NotEmpty(s.Guidance.Instructions);
        foreach (ScrewInstruction i in s.Guidance.Instructions) shadow += Responses[i.Screw] * i.Turns;
        Assert.True(shadow.Length < 1.5, $"left with {shadow}");
    });

    /// <summary>A star that is lost before the three seconds are over does not count as collimated.</summary>
    [Fact]
    public Task ALostStarIsNotCollimated() => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        await f.Feed(s, 25);
        for (int i = 0; i < 40; i++)
        {
            f.Time.Advance(TimeSpan.FromSeconds(0.1));
            await f.FeedOne(s, SessionFixture.Dark());
            Assert.False(s.Guidance.IsCollimated);
        }
        Assert.Empty(f.Feedback);
        Assert.Null(s.Estimate);
    });

    /// <summary>Collimated is announced once, after three steady seconds.</summary>
    /// <param name="sound">Whether sounds are wanted.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task CollimatedIsAnnouncedOnce(bool sound) => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        s.SetSoundCues(sound);
        await f.Feed(s, 55); // 2.6 seconds until the seeing is known, then 3 more
        Assert.False(s.Guidance.IsCollimated);
        await f.Feed(s, 5);
        Assert.True(s.Guidance.IsCollimated);
        await f.Feed(s, 40);
        Assert.Equal(new[] { sound ? "collimated with sound" : "collimated" }, f.Feedback);
    });

    /// <summary>Sends stars whose shadow wobbles in the seeing.</summary>
    /// <param name="f">The fixture.</param>
    /// <param name="s">The session, running.</param>
    /// <param name="random">The seeing.</param>
    /// <param name="count">How many frames.</param>
    /// <param name="shadow">Where the shadow is without seeing, pixels.</param>
    /// <param name="wobble">How far the seeing moves it per axis, pixels.</param>
    /// <returns>A task that completes when all are handled.</returns>
    internal static async Task FeedSeeing(SessionFixture f, ScopeSession s, SplitMix64 random, int count, Point2 shadow, double wobble)
    {
        for (int i = 0; i < count; i++)
            await f.Feed(s, 1, shadow + new Point2(random.NextGaussian(), random.NextGaussian()) * wobble);
    }

    /// <summary>The same small error is collimated in poor seeing; in good seeing it gives a turn, however small.</summary>
    [Fact]
    public Task TheSeeingDecidesAboutASmallError() => Run(async f =>
    {
        f.SkipPictures();
        var shadow = new Point2(0.6, 0); // 1% of the radius: less than 1/32 turn of any screw
        ScopeSession s = await f.StartAsync();
        await CalibrateScrews(f, s, default);
        await FeedSeeing(f, s, new SplitMix64(3), 90, shadow, 0.1);
        Assert.False(s.Guidance.IsCollimated);
        Assert.False(s.IsWithinUncertainty);
        Assert.NotEmpty(s.Guidance.Instructions);
        await FeedSeeing(f, s, new SplitMix64(4), 110, shadow, 1.2);
        Assert.True(s.Guidance.IsCollimated);
        Assert.Empty(s.Guidance.Instructions);
        Assert.InRange(s.Uncertainty!.Value, 0.012, 0.03);
    });

    /// <summary>In seeing too poor to judge there is no success and no sound; an error that is plain to see still gives instructions.</summary>
    [Fact]
    public Task SeeingTooPoorIsSaid() => Run(async f =>
    {
        f.SkipPictures();
        ScopeSession s = await f.StartAsync();
        await CalibrateScrews(f, s, default);
        f.Feedback.Clear();
        var random = new SplitMix64(9);
        await FeedSeeing(f, s, random, 60, new Point2(20, 0), 3);
        Assert.NotEmpty(s.Guidance.Instructions);
        await FeedSeeing(f, s, random, 100, default, 3);
        Assert.Equal((false, true), (s.Guidance.IsCollimated, s.Guidance.IsSeeingTooPoor));
        Assert.False(s.IsWithinUncertainty);
        Assert.Empty(s.Guidance.Instructions);
        Assert.Equal(SeeingRating.Poor, s.Seeing!.Rating);
        Assert.Empty(f.Feedback);
    });

    /// <summary>A camera with long exposures also reaches a verdict.</summary>
    [Fact]
    public Task SlowFramesAreEnough() => Run(async f =>
    {
        f.SkipPictures();
        ScopeSession s = await f.StartAsync();
        await f.Feed(s, 25, interval: 3);
        Assert.False(s.Guidance.IsCollimated); // too few
        await f.Feed(s, 5, interval: 3);
        Assert.True(s.Guidance.IsCollimated);
    });

    /// <summary>Changing the mode starts every measurement over.</summary>
    [Fact]
    public Task ModeChangeStartsOver() => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        s.SetAnalysisMode(AnalysisMode.Fine);
        await f.Feed(s, 20, fine: true);
        Assert.NotNull(s.Focus);
        Assert.NotNull(s.Seeing);
        Assert.NotNull(s.Estimate);
        s.StartScrewCalibration();
        s.SetAnalysisMode(AnalysisMode.Coarse);
        Assert.Null(s.Estimate);
        Assert.Null(s.Focus);
        Assert.Null(s.Seeing);
        Assert.Equal(new GuidanceState { Mode = AnalysisMode.Coarse, CalibrationStep = 1.0 / 8, FocusNeed = FocusNeed.Side }, s.Guidance);
        await f.Feed(s, 20);
        Assert.Null(s.Focus); // Coarse has no focus meter
        Assert.Equal(AnalysisMode.Coarse, s.Seeing!.Mode);
    });

    /// <summary>A frame analysed for the mode just left is dropped.</summary>
    [Fact]
    public Task FrameForTheOldModeIsDropped() => Run(async f =>
    {
        using var gate = new SemaphoreSlim(0);
        f.Analyze = (image, _, mode) => { gate.Wait(); return (image, RingAnalyzer.Analyze(image, mode)); };
        ScopeSession s = await f.StartAsync();
        f.Camera.Push(SessionFixture.Coarse());
        await Task.Delay(20);
        s.SetAnalysisMode(AnalysisMode.Fine);
        f.Camera.Push(SessionFixture.Fine());
        gate.Release(2);
        await WaitFor(() => s.LatestResult is not null);
        Assert.Equal(AnalysisMode.Fine, s.LatestResult!.Mode);
    });

    /// <summary>The best focus can be forgotten.</summary>
    [Fact]
    public Task FocusCanBeReset() => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        s.SetAnalysisMode(AnalysisMode.Fine);
        await f.Feed(s, 5, fine: true);
        s.ResetFocus();
        Assert.Null(s.Focus);
    });

    /// <summary>Clearing forgets the calibration of the current mode only.</summary>
    [Fact]
    public Task ClearingKeepsTheOtherMode() => Run(async f =>
    {
        ProfileStore profiles = ProfileLoader.Load(f.Store).Profiles;
        profiles.Active = profiles.Active with
        {
            Calibrations = new[] { new ScrewCalibration(AnalysisMode.Coarse, Responses), new ScrewCalibration(AnalysisMode.Fine, Responses) },
        };
        ProfilePersistence.Save(profiles, f.Store);
        ScopeSession s = await f.CreateAsync();
        Assert.True(s.Guidance.IsCalibrated);
        s.ClearScrewCalibration();
        Assert.False(s.Guidance.IsCalibrated);
        s.SetAnalysisMode(AnalysisMode.Fine);
        Assert.True(s.Guidance.IsCalibrated);
        await s.FlushAsync();
        Assert.Equal(AnalysisMode.Fine, Assert.Single(ProfileLoader.Load(f.Store).Profiles.Active.Calibrations).Mode);
    });

    /// <summary>With the simulated star the wizard and Apply turn the simulated screws.</summary>
    [Fact]
    public Task SimulatedScrewsTurn() => Run(async f =>
    {
        var star = new SyntheticFrameSource(new SyntheticFrameSource.SceneSettings { FramesPerSecond = 100, SeeingJitter = 0.1 });
        f.Star = star;
        ScopeSession s = await f.CreateAsync(simulated: true);
        s.Activate();
        s.StartScrewCalibration();
        await WaitFor(() => s.Guidance.CalibrationPhase?.Kind == CalibrationPhaseKind.AwaitingTurn, "the baseline");
        Point2 before = star.Scene.ShadowOffset;
        s.ConfirmScrewTurned();
        await WaitFor(() => star.Scene.ShadowOffset != before, "the simulated screw");
        before = star.Scene.ShadowOffset;
        s.SimulateScrewTurn(new ScrewInstruction(ScrewID.B, 0.25));
        await WaitFor(() => star.Scene.ShadowOffset != before, "the applied turn");
        s.Stop();
    });

    /// <summary>The guidance preferences are kept for the next start.</summary>
    [Fact]
    public Task PreferencesAreKept() => Run(async f =>
    {
        ScopeSession s = await f.CreateAsync();
        Assert.Equal((true, true), (s.SoundCues, s.AutoRecenter));
        s.SetSoundCues(false);
        s.SetAutoRecenter(false);
        await s.FlushAsync();
        s = await f.CreateAsync();
        Assert.Equal((false, false), (s.SoundCues, s.AutoRecenter));
    });

    /// <summary>What the screws do, as a saved calibration has it: star radii per turn.</summary>
    /// <param name="factor">1 for the truth, -1 for a camera turned half around.</param>
    /// <returns>The responses.</returns>
    private static Dictionary<ScrewID, Point2> Saved(double factor = 1) => Responses.ToDictionary(r => r.Key, r => r.Value * (factor / 60));

    /// <summary>A saved calibration gives instructions only after the user says that the camera hasn't moved.</summary>
    [Fact]
    public Task ASavedCalibrationIsAskedAbout() => Run(async f =>
    {
        SessionMountTests.Prepare(f, p => p with { Calibrations = new[] { new ScrewCalibration(AnalysisMode.Coarse, Saved()) } });
        ScopeSession s = await f.StartAsync();
        Assert.Equal(CalibrationDoubt.MayHaveMoved, s.Guidance.CalibrationDoubt);
        await f.Feed(s, 6, new Point2(8, 0));
        Assert.Empty(s.Guidance.Instructions);

        s.StartScrewCalibration();
        Assert.Null(s.Guidance.CalibrationDoubt); // the wizard comes first
        s.CancelScrewCalibration();
        Assert.Equal(CalibrationDoubt.MayHaveMoved, s.Guidance.CalibrationDoubt);

        s.KeepScrewCalibration();
        Assert.Null(s.Guidance.CalibrationDoubt);
        await f.Feed(s, 6, new Point2(8, 0)); // the wizard started the measurement over
        Assert.NotEmpty(s.Guidance.Instructions);
        s.CreateProfile("Other");
        Assert.Null(s.Guidance.CalibrationDoubt); // nothing to doubt
        s.SelectProfile(s.Profiles[0].Id);
        Assert.Equal(CalibrationDoubt.MayHaveMoved, s.Guidance.CalibrationDoubt);
    });

    /// <summary>A calibration just made is used at once, also after a short stop, but not for another camera.</summary>
    [Fact]
    public Task AFreshCalibrationIsNotAskedAbout() => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        Point2 shadow = await CalibrateScrews(f, s, new Point2(5, 0));
        Assert.Null(s.Guidance.CalibrationDoubt);
        s.RotateImage(); // the calibration turns with the picture
        Assert.Null(s.Guidance.CalibrationDoubt);
        s.SetUsesSimulatedStar(true);
        Assert.Equal(CalibrationDoubt.MayHaveMoved, s.Guidance.CalibrationDoubt);
    });

    /// <summary>Following a calibration that no longer fits makes the reading worse, and the app says so.</summary>
    [Fact]
    public Task AWorseReadingSuggestsRecalibrating() => Run(async f =>
    {
        SessionMountTests.Prepare(f, p => p with { Calibrations = new[] { new ScrewCalibration(AnalysisMode.Coarse, Saved(-1)) } });
        ScopeSession s = await f.StartAsync();
        s.KeepScrewCalibration();
        var shadow = new Point2(8, 0);
        await f.Feed(s, 45, shadow);
        ScrewInstruction first = s.Guidance.Instructions[0];
        shadow += Responses[first.Screw] * first.Turns;
        await f.Feed(s, 60, shadow);
        Assert.Equal(CalibrationDoubt.GotWorse, s.Guidance.CalibrationDoubt);
        Assert.Empty(s.Guidance.Instructions);
        s.KeepScrewCalibration();
        Assert.Null(s.Guidance.CalibrationDoubt);
        Assert.NotEmpty(s.Guidance.Instructions);
    });
}
