// Coaxis.ViewModels.Tests/SctSessionTests.cs
// Purpose:
//   Whole SCT sessions on the simulated star, from an empty profile to "collimated", with a wrong saved calibration, and
//   played back from a recording. They are long, so they are in several classes, which run side by side.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Coaxis.Core;
using Coaxis.ViewModels;
using Coaxis.ViewModels.Panels;
using static Coaxis.ViewModels.Tests.SessionUser;
using static Coaxis.ViewModels.Tests.UiThread;

namespace Coaxis.ViewModels.Tests;

/// <summary>Closed-loop tests of an SCT session without mount and motor focuser.</summary>
public class SctSessionTests
{
    /// <summary>Following the app leads to "collimated".</summary>
    /// <param name="x">The shadow's offset at the start, pixels.</param>
    /// <param name="y">The vertical offset.</param>
    /// <param name="angle">How the camera is turned, degrees.</param>
    [Theory]
    [InlineData(6, -3, 0)]
    [InlineData(-9, 5, 40)]
    [InlineData(0, 11, 200)]
    [InlineData(-9, -7, 90)]
    [InlineData(2, 1, 300)]
    [InlineData(-4.15, 3.8, 50)] // this and the next took the user round the screws again and again
    [InlineData(-0.36, 7.87, 230)]
    public Task FollowingTheAppCollimates(double x, double y, double angle) =>
        Collimates(x, y, angle, hasMount: false, hasFocuser: false);

    /// <summary>Without a mount calibration the app offers one once; Skip goes on without, and a new connection asks again.</summary>
    [Fact]
    public Task TheMountCalibrationCanBeSkipped() => Run(async f =>
    {
        using var user = new SessionUser(f, StarWith(5, 0));
        await user.Open(hasMount: true);
        await WaitFor(() => user.Session.CameraCapabilities is not null, "the camera");
        user.Session.SetFocusSide(FocusSide.Outside);
        await user.Frame();
        Assert.Equal((GuidancePanel.MountCalibration, "Calibrate the mount"), (user.Panel.Panel, user.Panel.Title));
        user.Panel.SkipMountCommand.Execute(null);
        Assert.Equal(GuidancePanel.Uncalibrated, user.Panel.Panel);
        user.Session.DisconnectMount();
        await WaitFor(() => user.Session.CanConnectMount, "the mount to be gone");
        user.Session.ConnectMount();
        await WaitFor(() => user.Session.Mount.Connection.IsConnected, "the mount");
        Assert.Equal(GuidancePanel.MountCalibration, user.Panel.Panel);
        user.Session.SetAutoRecenter(false); // then the mount is not needed
        Assert.Equal(GuidancePanel.Uncalibrated, user.Panel.Panel);
        user.Session.Stop();
    });

    /// <summary>While the app moves the telescope to calibrate the mount, it does not ask the user to do so.</summary>
    [Fact]
    public Task AStarLostInTheMountCalibrationIsNotSoughtByHand() => Run(async f =>
    {
        using var user = new SessionUser(f, StarWith(5, 0));
        await user.Open(hasMount: true);
        await WaitFor(() => user.Session.CameraCapabilities is not null, "the camera");
        user.Session.SetFocusSide(FocusSide.Outside);
        await user.Frame();
        user.Panel.CalibrateMountCommand.Execute(null);
        await WaitFor(() => user.Session.Mount.Activity.Kind == MountActivityKind.Calibrating, "the mount calibration");
        await f.FeedOne(user.Session, SessionFixture.Dark());
        Assert.Equal((GuidancePanel.MountCalibration, "Calibrating the mount"), (user.Panel.Panel, user.Panel.Title));
        user.Session.StopMotion();
        user.Session.Stop();
    });
}

/// <summary>Closed-loop tests of an SCT session with a mount and a motor focuser.</summary>
public class SctSessionWithDevicesTests
{
    /// <summary>Following the app leads to "collimated".</summary>
    /// <param name="x">The shadow's offset at the start, pixels.</param>
    /// <param name="y">The vertical offset.</param>
    /// <param name="angle">How the camera is turned, degrees.</param>
    [Theory]
    [InlineData(6, -3, 0)]
    [InlineData(-9, 5, 40)]
    [InlineData(0, 11, 200)]
    [InlineData(-9, -7, 90)]
    [InlineData(2, 1, 300)]
    public Task FollowingTheAppCollimates(double x, double y, double angle) =>
        Collimates(x, y, angle, hasMount: true, hasFocuser: true);
}

/// <summary>Closed-loop tests of an SCT session with a mount or a motor focuser.</summary>
public class SctSessionWithOneDeviceTests
{
    /// <summary>Following the app leads to "collimated".</summary>
    /// <param name="x">The shadow's offset at the start, pixels.</param>
    /// <param name="y">The vertical offset.</param>
    /// <param name="angle">How the camera is turned, degrees.</param>
    /// <param name="hasMount">Whether there is a mount.</param>
    /// <param name="hasFocuser">Whether there is a motor focuser.</param>
    [Theory]
    [InlineData(8, 7, 130, true, false)]
    [InlineData(-4, 10, 250, false, true)]
    public Task FollowingTheAppCollimates(double x, double y, double angle, bool hasMount, bool hasFocuser) =>
        Collimates(x, y, angle, hasMount, hasFocuser);
}

/// <summary>Closed-loop tests with a saved screw calibration.</summary>
public class SctSavedCalibrationTests
{
    /// <summary>A saved calibration that no longer fits ends soon in the offer of a new one; that leads to "collimated".</summary>
    /// <param name="wrong">What has happened since: the camera was turned by some degrees, "mirrored" for a new diagonal,
    /// or "weak" when the screws now do a sixth of what they did.</param>
    [Theory]
    [InlineData("180")]
    [InlineData("90")]
    [InlineData("-120")]
    [InlineData("60")]
    [InlineData("-65")]
    [InlineData("mirrored")]
    [InlineData("weak")]
    public Task AWrongCalibrationIsNoticed(string wrong) => Run(async f =>
    {
        SyntheticFrameSource star = StarWith(9, -6);
        Dictionary<ScrewID, Point2> saved = star.Scene.ScrewResponses.ToDictionary(r => r.Key, r => wrong switch
        {
            "mirrored" => new Point2(-r.Value.X, r.Value.Y),
            "weak" => r.Value * 6,
            _ => Rotated(r.Value, double.Parse(wrong, System.Globalization.CultureInfo.InvariantCulture)),
        } / star.Scene.OuterRadius);
        SessionMountTests.Prepare(f, p => p with { Calibrations = new[] { new ScrewCalibration(AnalysisMode.Coarse, saved, side: FocusSide.Outside) } });
        using var user = new SessionUser(f, star);
        await user.Open();
        await WaitFor(() => user.Session.CameraCapabilities is not null, "the camera");
        await user.Follow(() => user.Session.Guidance.CalibrationDoubt is CalibrationDoubt.GotWorse or CalibrationDoubt.Unexpected);
        Assert.InRange(user.Turns, 1, 8);
        Assert.Contains(GuidancePanel.Doubtful, user.Seen); // whether the camera has moved
        Assert.True(user.Panel.CalibrateCommand.CanExecute(null));
        Assert.Equal(("Recalibrate", "Keep Going"), (user.Panel.CalibrateLabel, user.Panel.KeepLabel));
        Assert.Equal(LargeDisplayKind.Doubtful, user.Display.Kind);
        if (wrong == "180") await user.Follow(() => user.Panel.Panel == GuidancePanel.Collimated);
        user.Session.Stop();
    });

    /// <summary>A saved calibration that still fits is used without a new one and without a doubt.</summary>
    [Fact]
    public Task ASavedCalibrationIsReused() => Run(async f =>
    {
        SyntheticFrameSource star = StarWith(-11, 7);
        var saved = star.Scene.ScrewResponses.ToDictionary(r => r.Key, r => r.Value / star.Scene.OuterRadius);
        SessionMountTests.Prepare(f, p => p with { Calibrations = new[] { new ScrewCalibration(AnalysisMode.Coarse, saved, side: FocusSide.Outside) } });
        using var user = new SessionUser(f, star);
        await user.Open();
        await WaitFor(() => user.Session.CameraCapabilities is not null, "the camera");
        await user.Follow(() => user.Panel.Panel == GuidancePanel.Collimated);
        Assert.DoesNotContain(GuidancePanel.Calibrating, user.Seen);
        Assert.Equal(1, user.Seen.Count(p => p == GuidancePanel.Doubtful));
        user.Session.Stop();
    });
}

/// <summary>Tests of recorded sessions.</summary>
public class SctReplayTests
{
    /// <summary>
    /// A recorded session gives the same readings, instructions and verdict when it is played back. The replay leaves the saved
    /// setup, the history, the mount and the focuser alone.
    /// </summary>
    /// <param name="finishes">Whether the session goes on until "collimated".</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task AReplayGivesTheSameVerdict(bool finishes) => Run(async f =>
    {
        SyntheticFrameSource star = StarWith(8, 4);
        using var user = new SessionUser(f, star);
        await user.Open(hasMount: true, hasFocuser: true);
        ScopeSession s = user.Session;
        s.RotateImage(); // recorded pictures are turned already
        await WaitFor(() => s.CameraCapabilities is not null, "the camera");
        await s.SetRecordingAsync(true);
        await user.Follow(() => finishes ? user.Panel.Panel == GuidancePanel.Collimated : user.Turns > 0);
        // Without a further turn, until the replay, which has a quarter of the frames, has also forgotten the readings before the last one.
        for (int i = 0; i < 100 || s.Uncertainty is null; i++) await user.Frame();
        await s.SetRecordingAsync(false);
        GuidanceState live = s.Guidance;
        double error = s.Estimate!.Error, uncertainty = s.Uncertainty!.Value;
        Assert.Equal(finishes, live.IsCollimated);
        await s.FlushAsync();
        string profiles = System.Text.Json.JsonSerializer.Serialize(ProfileLoader.Load(f.Store).Profiles.Active.Calibrations);

        string name = Assert.Single(await s.RecordingsAsync());
        using var settings = new SettingsViewModel(s);
        settings.Replay(name);
        Assert.Equal(name, s.Replay);
        Assert.False(settings.CanRecord);
        Assert.False(s.CanConnectMount || s.CanConnectFocuser || s.CanCalibrateScrews || s.CanChooseCamera);
        var screws = new HashSet<ScrewID>();
        long limit = Environment.TickCount64 + 40_000;
        while (s.StatusMessage is null)
        {
            Assert.True(Environment.TickCount64 < limit, "the replay did not end");
            f.Time.Advance(TimeSpan.FromSeconds(0.1));
            await Task.Delay(1);
            if (user.Display.Turn is { } turn) screws.Add(turn.Screw);
        }
        Assert.StartsWith("The recording has ended.", s.StatusMessage);
        Assert.Equal((live.IsCollimated, live.IsSeeingTooPoor), (s.Guidance.IsCollimated, s.Guidance.IsSeeingTooPoor));
        // The app skips a frame now and then, as with a camera, so the last readings need not come from the same frames.
        Assert.True(Math.Abs(s.Estimate!.Error - error) <= 2 * uncertainty, $"{s.Estimate.Error} instead of {error} +- {uncertainty}");
        Assert.NotEmpty(screws);
        if (!finishes) Assert.Equal(live.Instructions[0].Screw, s.Guidance.Instructions[0].Screw);
        Assert.False(s.Mount.Connection.IsConnected || s.Focuser.IsConnected);

        settings.StopReplayCommand.Execute(null);
        Assert.Null(s.Replay);
        Assert.Equal(CalibrationDoubt.MayHaveMoved, s.Guidance.CalibrationDoubt); // the saved one is back
        await WaitFor(() => f.Camera.IsRunning, "the camera");
        await s.FlushAsync();
        Assert.Equal(profiles, System.Text.Json.JsonSerializer.Serialize(ProfileLoader.Load(f.Store).Profiles.Active.Calibrations));
        Assert.Single(await s.HistoryAsync(s.ActiveProfileId));
        s.Stop();
    });

    /// <summary>
    /// Turns that nobody told the app of are not taken for poor seeing, neither live nor in the replay, which has fewer frames
    /// a second. Both end with "collimated".
    /// </summary>
    /// <param name="lasts">Seconds that a turn takes.</param>
    /// <param name="side">The side of focus.</param>
    [Theory]
    [InlineData(0, FocusSide.Outside)]
    [InlineData(1.5, FocusSide.Inside)]
    public Task TurnsAreNotPoorSeeingInAReplay(double lasts, FocusSide side) => Run(async f =>
    {
        const double Rest = 15, Every = 2.4; // seconds
        const int Tail = 50; // frames after the verdict: with 2.5 frames a second instead of 10, the replay takes up to 4 seconds longer
        // Where the shadow is before, between and after the turns, pixels of a ring with a radius of 60.
        Point2[] stops = { new(16, 0), new(10, 7), new(3, 1), new(8, -6), new(0, -7), new(-6, 0), new(0, 0) };
        f.Side = side;
        ScopeSession s = await f.StartAsync();
        var seen = new List<string>();
        s.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ScopeSession.Seeing) && s.Seeing?.Rating == SeeingRating.Poor) seen.Add("poor");
            if (e.PropertyName == nameof(ScopeSession.Guidance) && s.Guidance.IsSeeingTooPoor) seen.Add("too poor");
        };
        var air = new SplitMix64(4);
        await s.SetRecordingAsync(true);
        int after = 0;
        for (int i = 0; after < Tail; i++)
        {
            Assert.True(i < 600, "never collimated");
            double turns = Math.Max(0, (i / 10.0 - Rest) / (Every + lasts)); // whole ones, and the part of the time since the last
            int made = Math.Min((int)turns, stops.Length - 1), next = Math.Min(made + 1, stops.Length - 1);
            double part = lasts > 0 ? Math.Min(1, (turns - made) * (Every + lasts) / lasts) : 1;
            Point2 shadow = i < Rest * 10 ? stops[0] : stops[made] + (stops[next] - stops[made]) * part;
            await SessionGuidanceTests.FeedSeeing(f, s, air, 1, shadow, 0.3);
            if (s.Guidance.IsCollimated) after++;
        }
        await s.SetRecordingAsync(false);
        Assert.Empty(seen);
        s.StartReplay(Assert.Single(await s.RecordingsAsync()));
        await PlayToTheEnd(f, s);
        Assert.Empty(seen);
        Assert.True(s.Guidance.IsCollimated, $"{s.Estimate?.Error} +- {s.Uncertainty}");
        s.Stop();
    });

    /// <summary>A recording that cannot be read says so, and any change of the setup ends a replay.</summary>
    [Fact]
    public Task AReplayGivesWay() => Run(async f =>
    {
        ScopeSession s = await f.CreateAsync();
        Assert.Empty(await s.RecordingsAsync());
        s.StartReplay(Path.Combine("..", "elsewhere"));
        Assert.Null(s.Replay);
        foreach (Action change in new Action[] { () => s.CreateProfile("Other"), s.RotateImage, () => s.SetUsesSimulatedStar(true), () => s.SetTelescope(new Telescope(TelescopeType.Rc)) })
        {
            s.StartReplay("gone");
            await WaitFor(() => s.StatusMessage == "The recording holds no frames that can be read.", "the message");
            change();
            Assert.Null(s.Replay);
            s.Stop();
        }
    });

    /// <summary>
    /// A replay is not asked what only the user at the telescope could have answered, and it does not hide that the telescope
    /// in use has saved screw calibrations.
    /// </summary>
    [Fact]
    public Task AReplayWithoutASide() => Run(async f =>
    {
        SessionMountTests.Prepare(f, p => p with { Calibrations = new[] { new ScrewCalibration(AnalysisMode.Coarse, StarWith(0, 0).Scene.ScrewResponses, side: FocusSide.Outside) } });
        ScopeSession s = await f.StartAsync();
        string name = await Record(f, s, 2);
        s.StartReplay(name);
        await PlayToTheEnd(f, s);
        using var panel = new GuidanceViewModel(s);
        Assert.Equal(GuidancePanel.Focus, panel.Panel);
        Assert.False(panel.InsideCommand.CanExecute(null) || panel.OutsideCommand.CanExecute(null));
        Assert.Equal("This is a recording. The side of focus was not known at this moment.", panel.Hint);

        using var settings = new SettingsViewModel(s);
        Assert.False(settings.ClearCalibrationCommand.CanExecute(null));
        s.SetTelescope(s.Telescope); // no change
        settings.RotateSecondaryScrewsCommand.Execute(null); // only turns the drawing
        Assert.Equal(name, s.Replay);
        bool asked = false;
        await settings.ChangeTelescopeAsync(new Telescope(TelescopeType.Rc), (_, _) =>
        {
            asked = true;
            return Task.FromResult(false);
        });
        Assert.True(asked);
        s.Stop();
    });

    /// <summary>A recording made with an RC gives its instructions also while an SCT is chosen.</summary>
    [Fact]
    public Task AReplayUsesTheMirrorOfTheRecording() => Run(async f =>
    {
        f.SkipPictures();
        f.Side = FocusSide.Outside;
        ScopeSession s = await f.StartAsync();
        s.SetTelescope(new Telescope(TelescopeType.Rc));
        await SessionGuidanceTests.CalibrateScrews(f, s, default);
        await SessionGuidanceTests.CompareSides(f, s, new Point2(8, 0));
        string name = await Record(f, s, 40, new Point2(8, 0));
        ScrewInstruction[] live = s.Guidance.Instructions.ToArray();
        Assert.NotEmpty(live);
        s.CreateProfile("SCT");
        s.StartReplay(name);
        await PlayToTheEnd(f, s);
        Assert.Equal(Mirror.Primary, s.Guidance.Mirror);
        Assert.Equal(live.Select(i => i.Screw), s.Guidance.Instructions.Select(i => i.Screw));
        s.StopReplay();
        Assert.Equal(Mirror.Secondary, s.Guidance.Mirror);
        s.Stop();
    });

    /// <summary>A recording that is still being written is played back whole.</summary>
    [Fact]
    public Task AReplayWaitsForTheLastFrame() => Run(async f =>
    {
        f.SkipPictures();
        ScopeSession s = await f.StartAsync();
        await s.SetRecordingAsync(true);
        var noise = new byte[1200 * 900];
        new Random(1).NextBytes(noise);
        const int Frames = 12;
        for (int i = 0; i < Frames; i++)
        {
            f.Time.Advance(TimeSpan.FromSeconds(0.5));
            await f.FeedOne(s, new LumaImage(1200, 900, noise));
        }
        Assert.Equal(Frames, s.RecordedFrames);
        s.StartReplay(Assert.Single(await s.RecordingsAsync()));
        int shown = 0;
        s.PropertyChanged += (_, e) => shown += e.PropertyName == nameof(ScopeSession.LatestImage) && s.LatestImage is not null ? 1 : 0;
        await PlayToTheEnd(f, s);
        Assert.Equal(Frames, shown);
        s.Stop();
    });

    /// <summary>Records some frames.</summary>
    /// <param name="f">The fixture.</param>
    /// <param name="s">The running session.</param>
    /// <param name="count">How many frames the camera sends.</param>
    /// <param name="shadow">The shadow's offset, pixels.</param>
    /// <returns>The recording's name.</returns>
    private static async Task<string> Record(SessionFixture f, ScopeSession s, int count, Point2 shadow = default)
    {
        await s.SetRecordingAsync(true);
        await f.Feed(s, count, shadow, interval: 0.4);
        await s.SetRecordingAsync(false);
        return Assert.Single(await s.RecordingsAsync());
    }

    /// <summary>Lets time pass until a replay has ended.</summary>
    /// <param name="f">The fixture.</param>
    /// <param name="s">The session.</param>
    /// <returns>A task that completes then.</returns>
    private static Task PlayToTheEnd(SessionFixture f, ScopeSession s) => WaitFor(() =>
    {
        f.Time.Advance(TimeSpan.FromSeconds(0.1));
        return s.StatusMessage?.StartsWith("The recording has ended.", StringComparison.Ordinal) == true;
    }, "the end of the replay");
}
