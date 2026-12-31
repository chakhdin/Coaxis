// Coaxis.ViewModels.Tests/RcFieldTests.cs
// Purpose:
//   Tests of the field stars in the session: when they are measured, what the user sees, and that the live star goes on.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Coaxis.Core;
using Coaxis.ViewModels;
using Coaxis.ViewModels.Panels;
using static Coaxis.ViewModels.Tests.UiThread;

namespace Coaxis.ViewModels.Tests;

/// <summary>Tests of the field stars of an RC.</summary>
public class RcFieldTests
{
    /// <summary>An RC.</summary>
    private static readonly Telescope Rc = new(TelescopeType.Rc);

    /// <summary>Opens a session with the simulated RC and measures its field stars.</summary>
    /// <param name="f">The fixture.</param>
    /// <param name="rc">The telescope.</param>
    /// <returns>The session and the simulated star.</returns>
    private static async Task<(ScopeSession Session, SyntheticFrameSource Star)> StartAsync(SessionFixture f, RcTelescope rc)
    {
        var star = new SyntheticFrameSource(SyntheticFrameSource.SceneSettings.DefaultRc with
        {
            Width = 480, Height = 327, OuterRadius = 30, InnerRadius = 13.5, FramesPerSecond = 50, SeeingJitter = 0.1, Rc = rc,
        });
        f.MakeStar = type => type == TelescopeType.Rc ? star : new SyntheticFrameSource();
        ScopeSession s = await f.CreateAsync(simulated: true);
        s.SetTelescope(Rc);
        s.SetFocusSide(FocusSide.Outside);
        s.Activate();
        await WaitFor(() => s.LatestResult is not null, "a frame");
        s.SetShowsField(true);
        return (s, star);
    }

    /// <summary>Opens a session with an RC and a scripted camera that has pictures of the field.</summary>
    /// <param name="f">The fixture.</param>
    /// <param name="field">Gives the pictures.</param>
    /// <returns>The session, with a live star and the field stars on.</returns>
    private static async Task<ScopeSession> StartScriptedAsync(SessionFixture f, Func<CameraSettings, Task<LumaImage>> field)
    {
        f.Camera.Field = field;
        ScopeSession s = await f.CreateAsync();
        s.SetTelescope(Rc);
        s.SetFocusSide(FocusSide.Outside);
        s.Activate();
        await WaitFor(() => s.CameraCapabilities is not null, "the camera");
        await f.Feed(s, 1);
        s.SetShowsField(true);
        return s;
    }

    /// <summary>Lets the session's time pass until a condition holds.</summary>
    /// <param name="f">The fixture.</param>
    /// <param name="condition">The condition.</param>
    /// <param name="what">Named in the failure.</param>
    /// <returns>A task.</returns>
    private static Task Pass(SessionFixture f, Func<bool> condition, string what) => WaitFor(() =>
    {
        if (condition()) return true;
        f.Time.Advance(TimeSpan.FromSeconds(0.1));
        return false;
    }, what);

    /// <summary>The motor focuser gives the stars a size at which those of the field stay apart, on both sides of focus.</summary>
    /// <param name="side">The side of focus.</param>
    [Theory]
    [InlineData(FocusSide.Inside)]
    [InlineData(FocusSide.Outside)]
    public Task DefocusingKeepsTheFieldStarsApart(FocusSide side) => PanelTests.Run(async f =>
    {
        var star = new SyntheticFrameSource(SyntheticFrameSource.SceneSettings.DefaultRc with
        {
            Width = 490, Height = 327, OuterRadius = 30, InnerRadius = 13.5, FramesPerSecond = 100, SeeingJitter = 0.1, // half the usual size, to be quick
            Defocus = side == FocusSide.Outside ? 1.4 : -1.4, // the size for a single star
        });
        f.MakeStar = _ => star;
        ScopeSession s = await f.CreateAsync(simulated: true);
        s.SetTelescope(Rc);
        s.Activate();
        await WaitFor(() => s.LatestResult is not null, "a frame");
        s.ConnectFocuser();
        await WaitFor(() => s.Focuser.IsConnected, "the focuser");
        s.Defocus(side);
        Assert.True(s.Focuser.IsBusy);
        await WaitFor(() => !s.Focuser.IsBusy, "the star to be defocused");
        Assert.Equal((null, side), (s.Focuser.Message, s.FocusSide));

        s.SetShowsField(true);
        await Pass(f, () => s.Field is { IsExposureFound: true }, "the field stars");
        Assert.Equal((8, FieldVerdict.Usable), (s.Field!.Reading.FieldStars.Count, s.Field.Reading.Verdict));
        s.Stop();
    });

    /// <summary>
    /// The user sees the whole field with the astigmatism of eight stars, again and again and after a turn of a screw, while
    /// the live star goes on with its own exposure. Turned off, the live star is shown again.
    /// </summary>
    [Fact]
    public Task FieldStarsAreMeasuredAgainAndAgain() => PanelTests.Run(async f =>
    {
        var (s, star) = await StartAsync(f, new RcTelescope());
        using var status = new StatusViewModel(s);
        Assert.Equal("Measuring the field stars…", status.FieldStars);
        await Pass(f, () => s.Field is { IsExposureFound: true }, "the field stars");
        FieldView first = s.Field!;
        Check(first);
        Assert.Equal("8 field stars measured. Each line shows the direction in which the star is stretched, 10 times enlarged.", status.FieldStars);
        Assert.Same(first.Image, s.ShownImage);
        Assert.Equal(960, first.Image.Width);

        LumaImage live = s.LatestImage!;
        await WaitFor(() => s.LatestImage != live, "the live star to go on");
        Assert.Equal(480, s.LatestImage!.Width);
        await Pass(f, () => s.Field is { } next && next != first, "the next measurement");

        s.SimulateScrewTurn(new ScrewInstruction(ScrewID.B, 0.2));
        Assert.Null(s.Field); // measured before the turn
        await Pass(f, () => s.Field is not null, "the field stars after the turn");
        Check(s.Field!);

        s.SetShowsField(false);
        Assert.Null(status.FieldStars);
        Assert.Same(s.LatestImage, s.ShownImage);
        s.Stop();

        // Compares the measurement with the telescope. Param view: the measurement.
        void Check(FieldView view)
        {
            Assert.Equal((8, FieldVerdict.Usable), (view.Reading.FieldStars.Count, view.Reading.Verdict));
            RcTelescope rc = star.Scene.Rc!;
            double strongest = 0;
            foreach (FieldStar found in view.Reading.FieldStars)
            {
                Point2 expected = rc.AstigmatismAt(rc.FieldStars.Select(r => r.Position).MinBy(p => (p - view.Reading.PlaceOf(found)).Length)) * 2;
                Assert.InRange((found.Astigmatism(FocusSide.Outside) - expected).Length, 0, 1);
                strongest = Math.Max(strongest, expected.Length);
            }
            Assert.True(strongest > 3);
        }
    });

    /// <summary>With too few field stars, or all on one side, the app says so and what to do.</summary>
    /// <param name="count">The number of stars.</param>
    /// <param name="text">What the user reads.</param>
    [Theory]
    [InlineData(3, "Too few field stars: 3 of at least 5 can be measured. Try a longer exposure under Camera, or a field with more bright stars.")]
    [InlineData(5, "The field stars are all on one side of the center. Try a longer exposure under Camera, or another field.")]
    public Task AFieldThatIsNotEnough(int count, string text) => PanelTests.Run(async f =>
    {
        RcFieldStar[] stars = new RcFieldStar[] { new(new(0.67, 0), 0.6), new(new(0.62, 0.38), 0.6), new(new(0.62, -0.38), 0.6), new(new(0.2, 0.39), 0.6), new(new(0.2, -0.39), 0.6) };
        var (s, _) = await StartAsync(f, new RcTelescope { FieldStars = stars.Take(count).ToArray() });
        using var status = new StatusViewModel(s);
        await Pass(f, () => s.Field is { IsExposureFound: true }, "the field stars");
        Assert.Equal(text, status.FieldStars);
        s.Stop();
    });

    /// <summary>The user can choose the exposure of the field stars; that of the live star stays.</summary>
    [Fact]
    public Task TheUserCanChooseTheExposure() => PanelTests.Run(async f =>
    {
        var asked = new List<double>();
        ScopeSession s = await StartScriptedAsync(f, settings =>
        {
            lock (asked) asked.Add(settings.ExposureDuration);
            return Task.FromResult(SessionFixture.Dark());
        });
        using var camera = new CameraViewModel(s);
        Assert.True(camera.ShowsFieldChoice && camera.ShowsField && camera.AutoFieldExposure);
        await Pass(f, () => s.Field is not null, "a picture");
        camera.LongerFieldExposureCommand.Execute(null);
        Assert.False(camera.AutoFieldExposure);
        double wanted = s.FieldSettings!.ExposureDuration;
        await Pass(f, () => { lock (asked) return asked.Count(e => e == wanted) >= 2; }, "pictures with that exposure");
        Assert.Equal(wanted, s.FieldSettings.ExposureDuration);
        camera.ShorterFieldExposureCommand.Execute(null);
        Assert.Equal(wanted / 2, s.FieldSettings.ExposureDuration, 9);
        Assert.Contains("ISO", camera.FieldExposureText);
        Assert.Equal(CameraSettings.Default.ExposureDuration, s.CameraSettings.ExposureDuration);
        while (camera.LongerFieldExposureCommand.CanExecute(null)) camera.LongerFieldExposureCommand.Execute(null);
        Assert.Equal(1, s.FieldSettings.ExposureDuration); // the camera's longest
        s.Stop();
    });

    /// <summary>A picture that fails is reported and tried again; the live star goes on.</summary>
    [Fact]
    public Task AFailedPictureIsTriedAgain() => PanelTests.Run(async f =>
    {
        bool fails = true;
        ScopeSession s = await StartScriptedAsync(f, _ => fails ? Task.FromException<LumaImage>(new InvalidOperationException("Sensor too hot.")) : Task.FromResult(SessionFixture.Dark()));
        using var status = new StatusViewModel(s);
        await Pass(f, () => s.FieldProblem is not null, "the problem");
        Assert.Equal("The field stars could not be measured: Sensor too hot.", status.FieldStars);
        await f.Feed(s, 2);
        Assert.Null(s.StatusMessage);
        fails = false;
        await Pass(f, () => s.Field is not null, "the next picture");
        Assert.Null(s.FieldProblem);
        s.Stop();
    });

    /// <summary>A picture taken while something changed the stars is dropped, and one under way ends when the camera stops.</summary>
    [Fact]
    public Task APictureFromBeforeAChangeIsDropped() => PanelTests.Run(async f =>
    {
        var pictures = new List<TaskCompletionSource<LumaImage>>();
        ScopeSession s = await StartScriptedAsync(f, _ =>
        {
            var next = new TaskCompletionSource<LumaImage>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (pictures) pictures.Add(next);
            return next.Task;
        });
        int Count() { lock (pictures) return pictures.Count; }
        await Pass(f, () => Count() == 1, "the first picture");
        s.SetFocusSide(FocusSide.Inside);
        pictures[0].SetResult(SessionFixture.Dark());
        bool shown = false;
        s.PropertyChanged += (_, e) => shown |= e.PropertyName == nameof(ScopeSession.Field) && s.Field is not null;
        await Pass(f, () => Count() == 2, "the second picture");
        Assert.False(shown);
        s.Stop();
        await WaitFor(() => f.Camera.Calls[^1] == "stop", "the camera to stop"); // though the picture never came
    });

    /// <summary>
    /// A mount that asks where the star is while a picture of the field is taken gets its answer after it, because no frames
    /// come before.
    /// </summary>
    [Fact]
    public Task TheMountWaitsForThePicture() => PanelTests.Run(async f =>
    {
        var picture = new TaskCompletionSource<LumaImage>(TaskCreationOptions.RunContinuationsAsynchronously);
        ScopeSession s = await StartScriptedAsync(f, _ => picture.Task);
        await Pass(f, () => f.Camera.Calls.Contains("field"), "the picture");
        Task<StarFix?> measured = s.MeasureStarAsync();
        f.Time.Advance(TimeSpan.FromSeconds(10)); // far longer than frames are waited for
        await Task.Delay(20);
        Assert.False(measured.IsCompleted);
        s.SetShowsField(false);
        for (int i = 0; i < 20 && !measured.IsCompleted; i++) await f.Feed(s, 1);
        Assert.NotNull(await measured);
        s.Stop();
    });

    /// <summary>The field stars are offered only for an RC, with a defocused star and a camera that gives the whole sensor, and wait for the screw calibration.</summary>
    [Fact]
    public Task FieldStarsNeedAnRcAndTheWholeSensor() => PanelTests.Run(async f =>
    {
        ScopeSession s = await StartScriptedAsync(f, _ => Task.FromResult(SessionFixture.Dark()));
        using var status = new StatusViewModel(s);
        Assert.True(s.CanShowField);
        await Pass(f, () => s.Field is not null, "a picture");
        s.StartScrewCalibration();
        Assert.Null(s.Field);
        Assert.StartsWith("The field stars are measured once", status.FieldStars);
        s.CancelScrewCalibration();
        await Pass(f, () => s.Field is not null, "a picture after the screw calibration");
        s.SetAnalysisMode(AnalysisMode.Fine);
        Assert.False(s.CanShowField);
        Assert.Null(s.Field);
        s.SetAnalysisMode(AnalysisMode.Coarse);
        Assert.True(s.CanShowField);
        s.SetTelescope(default);
        Assert.False(s.CanShowField);
        s.SetTelescope(Rc);
        f.Camera.Field = null;
        Assert.False(s.CanShowField);
        s.SetShowsField(false);
        s.SetShowsField(true);
        Assert.False(s.ShowsField);
        s.Stop();
    });
}
