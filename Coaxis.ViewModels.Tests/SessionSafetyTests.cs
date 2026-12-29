// Coaxis.ViewModels.Tests/SessionSafetyTests.cs
// Purpose:
//   Tests that recentering stops when it should, that Stop works in every state of the mount, and that guidance waits
//   while the mount moves.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Coaxis.Core;
using Coaxis.ViewModels;
using Coaxis.ViewModels.Panels;
using static Coaxis.ViewModels.Tests.UiThread;

namespace Coaxis.ViewModels.Tests;

/// <summary>Tests of what keeps the mount from wandering off.</summary>
public class SessionSafetyTests
{
    /// <summary>The star must be this close to the middle after a recentering, pixels.</summary>
    private const double Centered = 0.05 * 270;

    /// <summary>A session whose simulated star follows a simulated mount behind a recording one.</summary>
    private sealed class Rig
    {
        /// <summary>The fixture.</summary>
        public required SessionFixture Fixture { get; init; }

        /// <summary>The session.</summary>
        public required ScopeSession Session { get; init; }

        /// <summary>The star.</summary>
        public required SyntheticFrameSource Star { get; init; }

        /// <summary>The mount the session talks to.</summary>
        public required FakeMount Mount { get; init; }

        /// <summary>What a move of the mount does to the star; null for what it should do.</summary>
        public Func<Point2, Point2>? Fault { get; set; }

        /// <summary>How far the star is from the middle, pixels.</summary>
        public double Distance => Star.Scene.StarOffset.Length;

        /// <summary>The moves sent so far.</summary>
        public int Moves => Mount.Calls.Count(c => c == "move");

        /// <summary>Whether the mount stands still, as the session sees it.</summary>
        public bool IsStill => Session.Mount is { Activity.Kind: MountActivityKind.Idle, Stopping: MountStopping.None };

        /// <summary>Waits while the session's time goes on, so that a star that does not show is given up.</summary>
        /// <param name="condition">What to wait for.</param>
        /// <param name="what">What it is, for the failure.</param>
        /// <returns>A task that completes then.</returns>
        public Task Until(Func<bool> condition, string what) => WaitFor(() =>
        {
            Fixture.Time.Advance(TimeSpan.FromSeconds(0.05));
            return condition();
        }, what);

        /// <summary>Lets the star drift until the app recenters by itself.</summary>
        /// <param name="by">The drift, pixels.</param>
        /// <returns>A task that completes when the recentering has ended.</returns>
        public async Task Drift(Point2 by)
        {
            int moves = Moves;
            Star.MoveStar(by);
            await WaitFor(() =>
            {
                ((VirtualMountClock)Fixture.MountClock).Advance(0.2);
                return Moves > moves || Session.Mount.IsAutoRecenterStopped;
            }, "a recentering by itself");
            await Until(() => IsStill && !Session.Coordinator.IsAutomating, "the end of the recentering");
        }

        /// <summary>Checks that the mount has stopped and that a star off centre does not start it again.</summary>
        /// <param name="reason">Why it stopped, in part.</param>
        /// <returns>A task that completes when checked.</returns>
        public async Task AssertStoppedForGood(string reason)
        {
            using var status = new StatusViewModel(Session);
            Assert.True(IsStill);
            Assert.Contains(reason, status.Note);
            Assert.EndsWith("Automatic recentering is off until you turn it on again in the Mount panel.", status.Note);
            Assert.True(Session.Mount.IsAutoRecenterStopped);
            Assert.False(Session.Mount.KeepCentered);
            Assert.False(Session.AutoRecenter);
            Star.MoveStar(new Point2(70, 0) - Star.Scene.StarOffset);
            int moves = Moves;
            Point2 at = Star.Scene.StarOffset;
            for (int i = 0; i < 10; i++)
            {
                if (Fixture.MountClock is VirtualMountClock clock) clock.Advance(1);
                await Task.Delay(10);
            }
            Assert.Equal(moves, Moves);
            Assert.Equal(at, Star.Scene.StarOffset);
        }
    }

    /// <summary>Runs a test with a session whose mount is connected, and calibrated on the star unless told otherwise.</summary>
    /// <param name="body">The test.</param>
    /// <param name="realTime">Whether moves take real time, so that something can happen during one.</param>
    /// <returns>The running test.</returns>
    private static Task Run(Func<Rig, Task> body, bool realTime = false) => RunAsync(async ui =>
    {
        using var f = new SessionFixture(ui);
        if (realTime) f.MountClock = new SystemMountClock();
        // What the simulated mount does at rate 3: 120 arcseconds per second, a quarter of a pixel each.
        SessionMountTests.Prepare(f, p => p with { MountCalibration = new(new Dictionary<MountAxis, Point2>
        {
            [MountAxis.Azimuth] = new(30 * Math.Cos(200 * Math.PI / 180), 30 * Math.Sin(200 * Math.PI / 180)),
            [MountAxis.Altitude] = new(30 * Math.Cos(115 * Math.PI / 180), 30 * Math.Sin(115 * Math.PI / 180)),
        }, 3, 1, CameraLens.Wide) });
        var star = new SyntheticFrameSource(new SyntheticFrameSource.SceneSettings
        {
            Width = 480, Height = 270, OuterRadius = 35, InnerRadius = 13, FramesPerSecond = 100, SeeingJitter = 0.2,
        });
        f.OtherCamera = star;
        Rig? rig = null;
        var follower = new SimulatedMount(delta =>
        {
            star.MoveStar(rig?.Fault?.Invoke(delta) ?? delta);
            return Task.CompletedTask;
        }, clock: f.MountClock);
        await follower.ConnectAsync(CancellationToken.None);
        var mount = new FakeMount { Follower = follower };
        f.Mount = () => mount;
        ScopeSession s = await f.CreateAsync();
        s.Coordinator.Tuning = s.Coordinator.Tuning with { Heartbeat = null, StopRetry = 0.02 }; // a heartbeat would race the virtual clock ahead
        s.ChooseMount(SessionFixture.SomeMount);
        rig = new Rig { Fixture = f, Session = s, Star = star, Mount = mount };
        s.Activate();
        s.ConnectMount();
        await WaitFor(() => s.Mount is { Connection.IsConnected: true, IsCalibrated: true } && s.LatestResult?.StarCenter is not null, "the start");
        await body(rig);
        mount.RefusesStops = false;
        await s.ShutdownAsync();
        await follower.DisconnectAsync();
    });

    /// <summary>A star that disappears after a move of the mount ends the recentering, without a search.</summary>
    [Fact]
    public Task StarLost() => Run(async r =>
    {
        r.Session.SetKeepCentered(true);
        r.Fault = _ => new Point2(5000, 0);
        await r.Drift(new Point2(60, 0));
        Assert.DoesNotContain(r.Session.MountLog, l => l.Text.Contains("search", StringComparison.Ordinal));
        Assert.InRange(r.Moves, 1, 2); // one for each axis
        r.Fault = null;
        await r.AssertStoppedForGood("Lost the star.");
    });

    /// <summary>A star that moves another way than the mount calibration says ends the recentering after the first correction.</summary>
    /// <param name="degrees">How far the camera was turned since the mount calibration.</param>
    [Theory]
    [InlineData(180)]
    [InlineData(90)]
    [InlineData(-90)]
    public Task WrongWay(double degrees) => Run(async r =>
    {
        r.Session.SetKeepCentered(true);
        double cos = Math.Cos(degrees * Math.PI / 180), sin = Math.Sin(degrees * Math.PI / 180);
        r.Fault = d => new Point2(d.X * cos - d.Y * sin, d.X * sin + d.Y * cos);
        await r.Drift(new Point2(45, 0));
        Assert.InRange(r.Moves, 1, 2);
        r.Fault = null;
        await r.AssertStoppedForGood("The star moved the wrong way");
    });

    /// <summary>
    /// Many small recenterings add up: each one succeeds, and before the largest distance is passed the mount stops. Only
    /// the user can start the count again.
    /// </summary>
    [Fact]
    public Task LargestDistanceByManySmallMoves() => Run(async r =>
    {
        const double limit = 1000; // arcseconds; 250 pixels
        r.Session.Coordinator.Tuning = r.Session.Coordinator.Tuning with { MaxDistance = limit };
        r.Session.SetKeepCentered(true);
        double drifted = 0;
        int rounds = 0;
        while (!r.Session.Mount.IsAutoRecenterStopped)
        {
            Assert.InRange(++rounds, 1, 10);
            Assert.True(r.Distance < Centered);
            await r.Drift(new Point2(50, 0));
            drifted += 50;
        }
        Assert.InRange(rounds, 4, 6);
        Assert.True(drifted - r.Star.Scene.StarOffset.X <= limit / 4 + Centered); // what the mount has made up for
        await r.AssertStoppedForGood("Recentering stopped, because it would have taken the mount more than");

        r.Session.SetAutoRecenter(true); // the user has looked, and turns it on again
        r.Session.SetKeepCentered(true);
        await WaitFor(() => r.Session.Mount is { KeepCentered: true, IsAutoRecenterStopped: false, StopReason: null });
        await r.Drift(new Point2(10, 0));
        Assert.True(r.Distance < Centered);
        Assert.False(r.Session.Mount.IsAutoRecenterStopped);
    });

    /// <summary>What the mount does when Stop is pressed.</summary>
    public enum Doing
    {
        /// <summary>It keeps the star centred, and does not move just now.</summary>
        Waiting,

        /// <summary>An arrow is held.</summary>
        Jogging,

        /// <summary>The mount calibration was only just asked for.</summary>
        StartingToCalibrate,

        /// <summary>The mount calibration moves an axis.</summary>
        Calibrating,

        /// <summary>It recenters.</summary>
        Recentering,

        /// <summary>It searches for the star.</summary>
        Searching,

        /// <summary>It goes to a star.</summary>
        Slewing,

        /// <summary>The connection was lost during a move and is being made again.</summary>
        Reconnecting,
    }

    /// <summary>Stop ends every movement at once, and nothing starts again by itself, also after the next start of the app.</summary>
    /// <param name="doing">What the mount does.</param>
    [Theory]
    [InlineData(Doing.Waiting)]
    [InlineData(Doing.Jogging)]
    [InlineData(Doing.StartingToCalibrate)]
    [InlineData(Doing.Calibrating)]
    [InlineData(Doing.Recentering)]
    [InlineData(Doing.Searching)]
    [InlineData(Doing.Slewing)]
    [InlineData(Doing.Reconnecting)]
    public Task StopInEveryState(Doing doing) => Run(async r =>
    {
        ScopeSession s = r.Session;
        s.SetKeepCentered(true);
        await WaitFor(() => s.Mount.KeepCentered);
        switch (doing)
        {
            case Doing.Jogging:
                s.Jog(JogDirection.Left);
                break;
            case Doing.StartingToCalibrate or Doing.Calibrating:
                s.CalibrateMount();
                break;
            case Doing.Recentering:
                r.Star.MoveStar(new Point2(90, 0));
                await WaitFor(() => s.LatestResult?.StarOffsetFromFrameCenter is { X: > 80 });
                s.Recenter();
                break;
            case Doing.Searching:
                r.Star.MoveStar(new Point2(2000, 0));
                await WaitFor(() => s.LatestResult?.StarCenter is null);
                s.Recenter();
                await r.Until(() => s.Mount.Activity.Kind == MountActivityKind.Searching, "the search");
                break;
            case Doing.Slewing:
                r.Mount.Arrives = false;
                _ = s.Coordinator.Slew(new Dictionary<MountAxis, double> { [MountAxis.Azimuth] = 0.4 }, "Deneb");
                await WaitFor(() => r.Mount.Calls.Contains("goto"));
                break;
            case Doing.Reconnecting:
                s.Coordinator.Tuning = s.Coordinator.Tuning with { ReconnectDelays = new[] { 0.05 } };
                s.Jog(JogDirection.Left);
                await WaitFor(() => r.Moves > 0);
                r.Mount.LinkDown = true;
                r.Mount.Lost.Publish("The cable is out.");
                await WaitFor(() => s.Mount.Connection.Kind == MountConnectionKind.Reconnecting);
                break;
        }
        if (doing is Doing.Jogging or Doing.Calibrating or Doing.Recentering or Doing.Searching) await WaitFor(() => r.Moves > 0, "a move");
        int calls = r.Mount.Calls.Count;
        using var panel = new MountViewModel(s);
        Assert.True(panel.CanStop);
        panel.StopCommand.Execute(null);
        await WaitFor(() => r.Mount.Calls.Skip(calls).Contains("stop all"), "the stop");
        r.Mount.LinkDown = false;
        await WaitFor(() => r.IsStill && s.Mount.Connection.IsConnected, "the confirmation");
        Assert.DoesNotContain("move", r.Mount.Calls.Skip(calls));
        Assert.False(s.Coordinator.IsAutomating);
        await r.AssertStoppedForGood("You stopped the mount.");
        await s.FlushAsync();
        Assert.False(SessionPreferences.Load(r.Fixture.Store).AutoRecenter);
    }, realTime: true);

    /// <summary>
    /// A stop that the driver refuses is repeated until it works. Until then the app says that the mount may be moving, and
    /// moves it no further.
    /// </summary>
    /// <param name="jogging">Whether an arrow moves the mount, instead of a mount calibration.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task RefusedStopIsRepeated(bool jogging) => Run(async r =>
    {
        ScopeSession s = r.Session;
        var shown = new List<MountState>();
        if (jogging) s.Jog(JogDirection.Left);
        else s.CalibrateMount();
        await WaitFor(() => r.Moves > 0);
        r.Mount.RefusesStops = true;
        s.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ScopeSession.Mount)) shown.Add(s.Mount); };
        s.StopMotion();
        await WaitFor(() => r.Mount.Calls.Count(c => c == "stop all") >= 4, "the repeats");
        Assert.DoesNotContain(shown, m => m.Activity.Kind == MountActivityKind.Idle && m.Stopping == MountStopping.None);
        Assert.Equal(MountStopping.NotConfirmed, s.Mount.Stopping);
        using var panel = new MountViewModel(s);
        using var status = new StatusViewModel(s);
        Assert.True(panel.IsMoving);
        Assert.Equal(MountCoordinator.MayBeMoving, panel.Problem);
        Assert.Equal(MountCoordinator.MayBeMoving, status.Note);
        int moves = r.Moves;
        s.Jog(JogDirection.Right);
        s.Recenter();
        await Task.Delay(30);
        Assert.Equal(moves, r.Moves);

        r.Mount.RefusesStops = false;
        await WaitFor(() => r.IsStill, "the confirmation");
        int stops = r.Mount.Calls.Count(c => c == "stop all");
        await r.AssertStoppedForGood("You stopped the mount.");
        Assert.Equal(stops, r.Mount.Calls.Count(c => c == "stop all"));
    }, realTime: true);

    /// <summary>
    /// After a stop the panel still tells what else is wrong: that the mount does not track, and, once the user has
    /// disconnected without a confirmed stop, that it may still be moving.
    /// </summary>
    [Fact]
    public Task TheReasonOfAStopHidesNoOtherWarning() => Run(async r =>
    {
        ScopeSession s = r.Session;
        using var panel = new MountViewModel(s);
        s.Jog(JogDirection.Left);
        await WaitFor(() => r.Moves > 0);
        r.Mount.RefusesStops = true;
        s.StopMotion();
        await WaitFor(() => s.Mount.Stopping == MountStopping.NotConfirmed);
        s.DisconnectMount();
        await WaitFor(() => s.Mount.Connection.Kind == MountConnectionKind.Disconnected);
        Assert.Equal(MountCoordinator.LeftMoving, panel.Message);

        r.Mount.RefusesStops = false;
        s.SetObservingMode(ObservingMode.Night); // by day the mount need not track
        s.Coordinator.Tuning = s.Coordinator.Tuning with { Heartbeat = 0.02 };
        s.ConnectMount();
        await WaitFor(() => s.Mount.Connection.IsConnected && r.IsStill, "the connection");
        s.StopMotion();
        await WaitFor(() => s.Mount.StopReason is not null && r.IsStill);
        r.Mount.Reading = new MountReading(null, false);
        await WaitFor(() => s.Mount.IsTrackingLost, "the reading");
        Assert.StartsWith("You stopped the mount.", panel.Problem);
        Assert.Equal("The mount is not tracking the stars.", panel.Message);
    }, realTime: true);

    /// <summary>An arrow let go is a stop too: when the driver refuses it, the mount is not shown as stopped.</summary>
    [Fact]
    public Task RefusedStopOfAnArrowIsRepeated() => Run(async r =>
    {
        r.Session.Jog(JogDirection.Left);
        await WaitFor(() => r.Moves > 0);
        r.Mount.RefusesStops = true;
        r.Session.Jog(null);
        await WaitFor(() => r.Session.Mount.Stopping == MountStopping.NotConfirmed);
        await WaitFor(() => r.Mount.Calls.Count(c => c == "stop all") >= 3, "the repeats");
        r.Mount.RefusesStops = false;
        await WaitFor(() => r.IsStill);
        Assert.False(r.Session.Mount.IsAutoRecenterStopped); // the user goes on
    }, realTime: true);

    /// <summary>Screw instructions disappear as soon as the mount moves, and come back only after it has confirmed its stop.</summary>
    [Fact]
    public Task NoInstructionsWhileTheMountMoves() => RunAsync(async ui =>
    {
        using var f = new SessionFixture(ui) { MountClock = new SystemMountClock() };
        var (s, mount) = await SessionMountTests.Connect(f);
        Point2 shadow = await SessionGuidanceTests.CalibrateScrews(f, s, new Point2(8, 0));
        await f.Feed(s, 6, shadow + new Point2(10, 0));
        using var panel = new GuidanceViewModel(s);
        Assert.NotEmpty(panel.Steps);
        var wrong = new List<string>();
        s.PropertyChanged += (_, e) =>
        {
            bool still = s.Mount is { Activity.Kind: MountActivityKind.Idle, Stopping: MountStopping.None };
            if (e.PropertyName == nameof(ScopeSession.Guidance) && !still && s.Guidance.Instructions.Count > 0) wrong.Add($"{s.Mount}");
        };
        s.Jog(JogDirection.Up);
        await WaitFor(() => s.Mount.Activity.Kind == MountActivityKind.Jogging);
        AssertPaused();
        await f.Feed(s, 6, shadow + new Point2(10, 0));
        AssertPaused();
        mount.AnswerDelay = TimeSpan.FromMilliseconds(200);
        s.StopMotion();
        await WaitFor(() => s.Mount is { Activity.Kind: MountActivityKind.Idle, Stopping: MountStopping.Asked });
        AssertPaused();
        await WaitFor(() => s.Mount.Stopping == MountStopping.None);
        await f.Feed(s, 6, shadow + new Point2(10, 0));
        Assert.Equal(GuidancePanel.Instructions, panel.Panel);
        Assert.NotEmpty(panel.Steps);
        Assert.Empty(wrong);
        await s.ShutdownAsync();

        void AssertPaused()
        {
            Assert.Equal(GuidancePanel.Paused, panel.Panel);
            Assert.Empty(panel.Steps);
            Assert.Empty(s.Guidance.Instructions);
            Assert.Equal("Paused while the mount moves", panel.Title);
        }
    });

    /// <summary>The screw calibration does not ask for a turn while the mount moves; it goes on afterwards and can be left meanwhile.</summary>
    [Fact]
    public Task TheWizardWaitsForTheMount() => RunAsync(async ui =>
    {
        using var f = new SessionFixture(ui) { MountClock = new SystemMountClock() };
        var (s, _) = await SessionMountTests.Connect(f);
        s.StartScrewCalibration();
        await f.Feed(s, 10);
        using var panel = new GuidanceViewModel(s);
        Assert.StartsWith("Tighten screw A", panel.Text);
        s.Jog(JogDirection.Up);
        await WaitFor(() => s.Mount.Activity.Kind == MountActivityKind.Jogging);
        Assert.Equal(GuidancePanel.Paused, panel.Panel);
        Assert.Null(panel.Text);
        Assert.False(panel.DoneCommand.CanExecute(null));
        Assert.True(panel.CancelCommand.CanExecute(null));
        s.ConfirmScrewTurned();
        Assert.Equal(CalibrationPhaseKind.AwaitingTurn, s.Guidance.CalibrationPhase!.Kind);
        s.Jog(null);
        await WaitFor(() => panel.Panel == GuidancePanel.Calibrating);
        Assert.StartsWith("Tighten screw A", panel.Text);
        Assert.True(panel.DoneCommand.CanExecute(null));
        await s.ShutdownAsync();
    });

    /// <summary>Turning the picture stops a move by the old directions, but the user did not ask for a stop: recentering stays on.</summary>
    [Fact]
    public Task AStopOfTheAppsOwnKeepsRecenteringOn() => Run(async r =>
    {
        r.Session.Jog(JogDirection.Left);
        await WaitFor(() => r.Moves > 0);
        r.Session.RotateImage();
        await WaitFor(() => r.Mount.Calls.Contains("stop all") && r.IsStill);
        Assert.True(r.Session.AutoRecenter);
        Assert.Null(r.Session.Mount.StopReason);
    }, realTime: true);
}
