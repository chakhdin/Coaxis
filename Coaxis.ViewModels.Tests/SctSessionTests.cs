// Coaxis.ViewModels.Tests/SctSessionTests.cs
// Purpose:
//   Whole SCT sessions on the simulated star, from an empty profile to "collimated", with a wrong saved calibration, and
//   played back from a recording. They are long, so they are in several classes, which run side by side.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Coaxis.Core;
using Coaxis.ViewModels;
using Coaxis.ViewModels.Panels;
using static Coaxis.ViewModels.Tests.SctSessionUser;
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
    public Task FollowingTheAppCollimates(double x, double y, double angle) =>
        Collimates(x, y, angle, hasMount: false, hasFocuser: false);

    /// <summary>Without a mount calibration the app offers one once; Skip goes on without, and a new connection asks again.</summary>
    [Fact]
    public Task TheMountCalibrationCanBeSkipped() => Run(async f =>
    {
        using var user = new SctSessionUser(f, StarWith(5, 0));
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
        using var user = new SctSessionUser(f, star);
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
        using var user = new SctSessionUser(f, star);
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
        using var user = new SctSessionUser(f, star);
        await user.Open(hasMount: true, hasFocuser: true);
        ScopeSession s = user.Session;
        s.RotateImage(); // recorded pictures are turned already
        await WaitFor(() => s.CameraCapabilities is not null, "the camera");
        await s.SetRecordingAsync(true);
        await user.Follow(() => finishes ? user.Panel.Panel == GuidancePanel.Collimated : user.Turns > 0);
        for (int i = 0; i < 40; i++) await user.Frame(); // without a further turn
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
}
