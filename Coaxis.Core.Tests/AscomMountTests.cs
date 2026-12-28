// Coaxis.Core.Tests/AscomMountTests.cs
// Purpose:
//   Tests for AscomMount with a fake driver: connecting, moving, stopping, drivers without axis moves, refused commands
//   and lost connections; and one session of the coordinator on top of it.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Coaxis.Core;

namespace Coaxis.Core.Tests;

/// <summary>Tests for <see cref="AscomMount"/>.</summary>
public class AscomMountTests
{
    /// <summary>No cancellation.</summary>
    private static readonly CancellationToken None = CancellationToken.None;

    /// <summary>Makes a mount for a driver. A request that is never answered fails at once.</summary>
    /// <param name="device">The driver.</param>
    /// <param name="connects">Whether connecting may take its time.</param>
    /// <returns>The mount.</returns>
    private static AscomMount Mount(FakeAscomDevice device, bool connects = true) => new(_ => Task.FromResult<IAscomDevice>(device),
        new VirtualMountClock(), TimeSpan.Zero, connects ? TimeSpan.FromMinutes(1) : TimeSpan.Zero);

    /// <summary>Makes a connected mount.</summary>
    /// <param name="device">The driver.</param>
    /// <returns>The mount.</returns>
    private static async Task<AscomMount> Connected(FakeAscomDevice device)
    {
        AscomMount mount = Mount(device);
        await mount.ConnectAsync(None);
        return mount;
    }

    /// <summary>The reasons of lost connections reported so far.</summary>
    /// <param name="mount">The mount.</param>
    /// <returns>The reasons.</returns>
    private static async Task<List<string>> Losses(AscomMount mount)
    {
        var found = new List<string>();
        using var end = new CancellationTokenSource();
        await using IAsyncEnumerator<string> reader = mount.ConnectionLost.GetAsyncEnumerator(end.Token);
        while (true)
        {
            ValueTask<bool> next = reader.MoveNextAsync();
            if (!next.IsCompleted) end.Cancel(); // nothing is waiting
            if (!await next) return found;
            found.Add(reader.Current);
        }
    }

    /// <summary>Connecting names the mount and tells the driver to connect; disconnecting lets it go.</summary>
    [Fact]
    public async Task ConnectsAndDisconnects()
    {
        var device = new FakeAscomDevice();
        AscomMount mount = Mount(device);
        await Assert.ThrowsAsync<MountException>(() => mount.PingAsync(None));
        Assert.Equal("Fake mount", await mount.ConnectAsync(None));
        await mount.PingAsync(None);
        await mount.DisconnectAsync();
        Assert.Equal(new[] { "Connected = True", "Connected = False" }, device.Sent);
        Assert.True(device.IsDisposed);
        Assert.Equal(MountErrorKind.NotConnected, (await Assert.ThrowsAsync<MountException>(() => mount.PingAsync(None))).Kind);
        Assert.Empty(await Losses(mount));
    }

    /// <summary>A failed connect gives the driver's reason and lets the driver go.</summary>
    [Fact]
    public async Task FailedConnectGivesTheReason()
    {
        var device = new FakeAscomDevice();
        device.Fails("Connected", AscomException.FromNumber(0x500, "COM3 is in use"));
        var error = await Assert.ThrowsAsync<MountException>(() => Mount(device).ConnectAsync(None));
        Assert.Equal(MountException.ConnectionFailed("COM3 is in use"), error);
        Assert.True(device.IsDisposed);
    }

    /// <summary>A driver that never connects does not block the app, and a disconnect or a cancel ends the wait.</summary>
    [Fact]
    public async Task EndlessConnectEnds()
    {
        var device = new FakeAscomDevice();
        device.Fails("Connected", null);
        var late = await Assert.ThrowsAsync<MountException>(() => Mount(device, connects: false).ConnectAsync(None));
        Assert.Equal(Texts.Get("MountConnectTimeout"), late.Detail);

        AscomMount mount = Mount(device);
        Task connect = mount.ConnectAsync(None);
        await mount.DisconnectAsync();
        Assert.Equal(Texts.Get("MountConnectCancelled"), (await Assert.ThrowsAsync<MountException>(() => connect)).Detail);

        using var cancel = new CancellationTokenSource();
        connect = mount.ConnectAsync(cancel.Token);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connect);
    }

    /// <summary>A move goes to the right axis with the sign of its direction, and a stop is rate 0.</summary>
    [Fact]
    public async Task MovesAndStops()
    {
        var device = new FakeAscomDevice();
        AscomMount mount = await Connected(device);
        Assert.Equal(120, mount.Speed(MountAxis.Azimuth, 3), 9);
        await mount.MoveAsync(MountAxis.Azimuth, MoveDirection.Positive, 3, None);
        Assert.True(device.IsMoving);
        await mount.StopAsync(MountAxis.Azimuth, None);
        await mount.MoveAsync(MountAxis.Altitude, MoveDirection.Negative, 5, None);
        await mount.StopAsync(MountAxis.Altitude, None);
        Assert.False(device.IsMoving);
        Assert.Equal(new[] { "MoveAxis 0 0.0333", "MoveAxis 0 0", "MoveAxis 1 -0.1333", "MoveAxis 1 0" }, device.Sent.Skip(1));
    }

    /// <summary>The nearest speed offered is used, but not one that is far from what was asked for.</summary>
    /// <param name="offered">The speed the driver offers, arcseconds per second.</param>
    /// <param name="expected">The speed used for 120 arcseconds per second.</param>
    [Theory]
    [InlineData(120, 120)]
    [InlineData(240, 240)]
    [InlineData(60, 60)]
    [InlineData(301, 0)]
    [InlineData(47, 0)]
    public async Task UsesTheNearestSpeed(double offered, double expected)
    {
        var device = new FakeAscomDevice();
        double rate = offered / 3600;
        device.Has("AxisRates", new[] { new AxisRate(4, 4), new AxisRate(rate, rate) });
        AscomMount mount = await Connected(device);
        Assert.Equal(expected, mount.Speed(MountAxis.Azimuth, 3), 6);
    }

    /// <summary>A rate the driver lacks is refused with the axis, the speed and what there is; nothing is sent.</summary>
    [Fact]
    public async Task SaysWhenARateIsMissing()
    {
        var device = new FakeAscomDevice();
        device.Has("AxisRates", new[] { new AxisRate(2, 3) });
        AscomMount mount = await Connected(device);
        var error = await Assert.ThrowsAsync<MountException>(() => mount.MoveAsync(MountAxis.Altitude, MoveDirection.Positive, 3, None));
        Assert.Equal(MountErrorKind.Unsupported, error.Kind);
        Assert.Contains("DEC/ALT", error.Message);
        Assert.Contains("2–3", error.Message);
        Assert.Single(device.Sent);
    }

    /// <summary>A driver without axis moves moves by guide pulses once told to, one after the other until the stop.</summary>
    [Fact]
    public async Task PulseGuidesWithoutAxisMoves()
    {
        var device = new FakeAscomDevice();
        device.Has("CanMoveAxis", false);
        device.Has("CanPulseGuide", true);
        device.Has("GuideRateDeclination", 10.0 / 3600);
        AscomMount mount = await Connected(device);
        Assert.True(mount.CanPulseGuide);
        Assert.Equal(0, mount.Speed(MountAxis.Azimuth, 3));
        await Assert.ThrowsAsync<MountException>(() => mount.MoveAsync(MountAxis.Azimuth, MoveDirection.Positive, 3, None));

        mount.UsesPulseGuiding = true;
        Assert.Equal(7.52, mount.Speed(MountAxis.Azimuth, 3), 6); // the usual rate, as the driver does not tell
        Assert.Equal(10, mount.Speed(MountAxis.Altitude, 3), 6);
        await mount.MoveAsync(MountAxis.Altitude, MoveDirection.Negative, 3, None);
        await MountCoordinatorTests.WaitFor("pulses", () => device.Sent.Count(s => s == "PulseGuide 1 250") >= 3);
        await mount.StopAsync(MountAxis.Altitude, None);
        int count = device.Sent.Count;
        Assert.True(await mount.StopAllAsync());
        Assert.Equal(count, device.Sent.Count); // no pulse after the stop, and no axis moves
    }

    /// <summary>A guide pulse that is refused shows, whether it is the first one or a later one.</summary>
    [Fact]
    public async Task RefusedPulseIsReported()
    {
        var device = new FakeAscomDevice();
        device.Has("CanMoveAxis", false);
        device.Has("CanPulseGuide", true);
        AscomMount mount = await Connected(device);
        mount.UsesPulseGuiding = true;
        await mount.MoveAsync(MountAxis.Azimuth, MoveDirection.Positive, 3, None);
        device.Fails("PulseGuide", AscomException.FromNumber(0x40B, "at the limit"));
        int before = device.Sent.Count;
        await MountCoordinatorTests.WaitFor("the refused pulse", () => device.Sent.Count > before);
        Assert.Equal(MountException.Refused("at the limit"), await Assert.ThrowsAsync<MountException>(() => mount.StopAsync(MountAxis.Azimuth, None)));
        Assert.Equal(MountException.Refused("at the limit"),
            await Assert.ThrowsAsync<MountException>(() => mount.MoveAsync(MountAxis.Azimuth, MoveDirection.Positive, 3, None)));
    }

    /// <summary>A driver that has neither says so.</summary>
    [Fact]
    public async Task DriverWithoutAnyMoves()
    {
        var device = new FakeAscomDevice();
        device.Has("CanMoveAxis", null);
        device.Has("CanPulseGuide", null);
        AscomMount mount = await Connected(device);
        Assert.False(mount.CanPulseGuide);
        mount.UsesPulseGuiding = true;
        Assert.Equal(0, mount.Speed(MountAxis.Azimuth, 3));
    }

    /// <summary>A refused command gives the driver's reason and leaves the connection alone.</summary>
    [Fact]
    public async Task RefusedCommandKeepsTheConnection()
    {
        var device = new FakeAscomDevice();
        AscomMount mount = await Connected(device);
        device.Fails("MoveAxis", AscomException.FromNumber(unchecked((int)0x80040401), "rate too high"));
        Assert.Equal(MountException.Refused("rate too high"),
            await Assert.ThrowsAsync<MountException>(() => mount.MoveAsync(MountAxis.Azimuth, MoveDirection.Positive, 3, None)));
        device.Fails("MoveAxis", AscomException.FromNumber(0x408, "parked"));
        Assert.Equal(MountException.Refused(Texts.Get("MountParked")),
            await Assert.ThrowsAsync<MountException>(() => mount.MoveAsync(MountAxis.Azimuth, MoveDirection.Positive, 3, None)));
        await mount.PingAsync(None);
        Assert.Empty(await Losses(mount));
    }

    /// <summary>A driver that cannot be reached is a lost connection, reported once; connecting again works.</summary>
    [Fact]
    public async Task LostConnectionIsReportedOnce()
    {
        var device = new FakeAscomDevice();
        AscomMount mount = await Connected(device);
        device.Fails("MoveAxis", new AscomException(AscomErrorKind.Unreachable, "cable out"));
        var error = await Assert.ThrowsAsync<MountException>(() => mount.MoveAsync(MountAxis.Azimuth, MoveDirection.Positive, 3, None));
        Assert.Equal(MountErrorKind.NotConnected, error.Kind);
        await Assert.ThrowsAsync<MountException>(() => mount.StopAsync(MountAxis.Azimuth, None));
        Assert.False(await mount.StopAllAsync());
        Assert.Equal(new[] { "cable out" }, await Losses(mount));
        Assert.Equal(120, mount.Speed(MountAxis.Azimuth, 3), 9);

        device.Works("MoveAxis");
        await mount.ConnectAsync(None);
        Assert.True(await mount.StopAllAsync());
        device.Has("Connected", false);
        await Assert.ThrowsAsync<MountException>(() => mount.PingAsync(None));
        Assert.Equal(new[] { Texts.Get("MountDriverNotConnected") }, await Losses(mount));
    }

    /// <summary>A driver that does not answer is a timeout, which names the request.</summary>
    [Fact]
    public async Task SilentDriverTimesOut()
    {
        var device = new FakeAscomDevice();
        AscomMount mount = await Connected(device);
        device.Fails("Connected", null);
        Assert.Equal(MountException.Timeout("Connected"), await Assert.ThrowsAsync<MountException>(() => mount.PingAsync(None)));
    }

    /// <summary>Stop all is confirmed only when the mount is at rest; one that ignores the stops is aborted.</summary>
    [Fact]
    public async Task StopAllMakesSure()
    {
        var device = new FakeAscomDevice { IgnoresStops = true };
        AscomMount mount = await Connected(device);
        await mount.MoveAsync(MountAxis.Azimuth, MoveDirection.Positive, 3, None);
        Assert.True(await mount.StopAllAsync());
        Assert.Contains("AbortSlew", device.Sent);
        Assert.False(device.IsMoving);

        await mount.MoveAsync(MountAxis.Azimuth, MoveDirection.Positive, 3, None);
        device.Fails("AbortSlew", AscomException.FromNumber(0x400, ""));
        Assert.False(await mount.StopAllAsync());

        device.Works("AbortSlew");
        device.Fails("MoveAxis", AscomException.FromNumber(0x40B, "busy"));
        Assert.True(await mount.StopAllAsync()); // refused stops, but the abort worked
    }

    /// <summary>A parked mount refuses every stop; it counts as stopped only when it is at rest, and its tracking stays off.</summary>
    [Fact]
    public async Task ParkedMountIsStopped()
    {
        var device = new FakeAscomDevice();
        AscomMount mount = await Connected(device);
        await mount.SetTrackingAsync(true, None);
        device.Fails("MoveAxis", AscomException.FromNumber(0x408, "parked"));
        device.Fails("AbortSlew", AscomException.FromNumber(0x408, "parked"));
        device.Has("AtPark", false);
        Assert.False(await mount.StopAllAsync());

        device.Has("AtPark", true);
        device.Has("Tracking", false);
        Assert.True(await mount.StopAllAsync());
        Assert.DoesNotContain("Tracking = True", device.Sent);
        device.Has("Slewing", true);
        Assert.False(await mount.StopAllAsync());

        device.Has("Slewing", false);
        device.Has("AtPark", null);
        Assert.False(await mount.StopAllAsync()); // nothing says that it is parked
    }

    /// <summary>A move that is still being prepared when a stop or a disconnect comes is not sent after it.</summary>
    /// <param name="end">What comes in between.</param>
    [Theory]
    [InlineData("stop")]
    [InlineData("stop all")]
    [InlineData("disconnect")]
    public async Task NoMoveAfterAStop(string end)
    {
        var device = new FakeAscomDevice();
        AscomMount mount = await Connected(device);
        var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        device.Holds("Tracking", answer.Task);
        Task move = mount.MoveAsync(MountAxis.Azimuth, MoveDirection.Positive, 3, None);
        await End(mount, end);
        answer.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => move);
        Assert.False(device.IsMoving);
        Assert.DoesNotContain("MoveAxis 0 0.0333", device.Sent);
    }

    /// <summary>When a stop or a disconnect comes during the first guide pulse of a move, no other pulse follows.</summary>
    /// <param name="end">What comes in between.</param>
    [Theory]
    [InlineData("stop")]
    [InlineData("stop all")]
    [InlineData("disconnect")]
    public async Task NoPulsesAfterAStop(string end)
    {
        var device = new FakeAscomDevice();
        device.Has("CanMoveAxis", false);
        device.Has("CanPulseGuide", true);
        AscomMount mount = await Connected(device);
        mount.UsesPulseGuiding = true;
        var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        device.Holds("PulseGuide", answer.Task);
        Task move = mount.MoveAsync(MountAxis.Azimuth, MoveDirection.Positive, 3, None);
        await End(mount, end);
        answer.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => move);
        Assert.Single(device.Sent, s => s.StartsWith("PulseGuide", StringComparison.Ordinal));
    }

    /// <summary>An arrow let go before its move was sent moves nothing, and is not shown as an error.</summary>
    [Fact]
    public async Task StopBeforeTheArrowsMoveIsNoError()
    {
        var device = new FakeAscomDevice();
        MountCoordinator coordinator = Coordinator();
        await coordinator.ConnectAsync(Mount(device), false, stopTracking: false);
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        device.Holds("Tracking", asked.Task);
        await coordinator.Jog(JogDirection.Up);
        Task stop = coordinator.Stop();
        await MountCoordinatorTests.WaitFor("the stops", () => device.Sent.Count(s => s.EndsWith(" 0", StringComparison.Ordinal)) >= 2);
        asked.SetResult();
        await stop;
        await coordinator.DisconnectAsync();
        Assert.DoesNotContain(device.Sent, s => s.StartsWith("MoveAxis", StringComparison.Ordinal) && !s.EndsWith(" 0", StringComparison.Ordinal));
        Assert.Null(coordinator.State.Message);
    }

    /// <summary>While the mount does not track, a drifting star does not start one failing recenter after the other.</summary>
    [Fact]
    public async Task NoAutomaticRecenterWithoutTracking()
    {
        var device = new FakeAscomDevice();
        device.Has("Tracking", false);
        device.Has("CanSetTracking", false);
        var clock = new VirtualMountClock();
        var responses = new Dictionary<MountAxis, Point2> { [MountAxis.Azimuth] = new(100, 0), [MountAxis.Altitude] = new(0, 100) };
        var calibration = new MountCalibration(responses, 3, 1, CameraLens.Wide) { Pointing = new(20, MountPierSide.East) };
        var coordinator = new MountCoordinator(calibration, () => Task.FromResult<StarFix?>(null), () => (1, CameraLens.Wide), clock);
        coordinator.Tuning = coordinator.Tuning with { Heartbeat = null };
        await coordinator.ConnectAsync(Mount(device), false, stopTracking: false);
        Assert.True(coordinator.State is { IsTrackingLost: true, IsCalibrated: true });
        string? message = coordinator.State.Message;
        var fix = new StarFix(new Point2(200, 0), 1000, 1000);
        await coordinator.Observe(fix, recenterBeyond: 0.06);
        clock.Advance(5);
        await coordinator.Observe(fix, recenterBeyond: 0.06);
        Assert.False(coordinator.IsAutomating);
        Assert.Equal(message, coordinator.State.Message);
        await coordinator.DisconnectAsync();
    }

    /// <summary>The tracking goes on after a move, also with a driver that drops it, but is not turned on by a move.</summary>
    [Fact]
    public async Task KeepsTrackingAfterAMove()
    {
        var device = new FakeAscomDevice { DropsTracking = true };
        AscomMount mount = await Connected(device);
        await mount.MoveAsync(MountAxis.Azimuth, MoveDirection.Positive, 3, None);
        await mount.StopAsync(MountAxis.Azimuth, None);
        Assert.True((await mount.ReadAsync(None)).IsTracking);

        await mount.SetTrackingAsync(false, None);
        await mount.MoveAsync(MountAxis.Azimuth, MoveDirection.Positive, 3, None);
        await mount.StopAsync(MountAxis.Azimuth, None);
        Assert.False((await mount.ReadAsync(None)).IsTracking);
    }

    /// <summary>Turning the tracking on means the sidereal rate, and a driver that cannot be told so says it.</summary>
    [Fact]
    public async Task TracksAtTheSiderealRate()
    {
        var device = new FakeAscomDevice();
        AscomMount mount = await Connected(device);
        device.Has("TrackingRate", 1); // lunar
        await mount.SetTrackingAsync(true, None);
        Assert.Equal(new[] { "TrackingRate = 0" }, device.Sent.Skip(1));

        device.Has("TrackingRate", null);
        device.Has("Tracking", false);
        await mount.SetTrackingAsync(true, None);
        Assert.Equal("Tracking = True", device.Sent[^1]);

        device.Has("Tracking", false);
        device.Has("CanSetTracking", false);
        Assert.Equal(MountErrorKind.Unsupported, (await Assert.ThrowsAsync<MountException>(() => mount.SetTrackingAsync(true, None))).Kind);
    }

    /// <summary>The reading has the declination and the side of the pier, unknown when the driver does not tell.</summary>
    [Fact]
    public async Task ReadsWhereItPoints()
    {
        var device = new FakeAscomDevice();
        AscomMount mount = await Connected(device);
        Assert.Equal(new MountReading(new(20, MountPierSide.East), true), await mount.ReadAsync(None));
        device.Has("SideOfPier", 1);
        Assert.Equal(MountPierSide.West, (await mount.ReadAsync(None)).Pointing!.PierSide);
        device.Has("SideOfPier", null);
        Assert.Equal(MountPierSide.Unknown, (await mount.ReadAsync(None)).Pointing!.PierSide);
        Assert.Equal(0.25, (await mount.PositionsAsync(None))[MountAxis.Azimuth], 9);
        await Assert.ThrowsAsync<MountException>(() => mount.GotoAsync(MountAxis.Azimuth, 0.5, None));
    }

    /// <summary>The coordinator offers guide pulses only to a driver that has nothing better, and uses them when the user says so.</summary>
    [Fact]
    public async Task CoordinatorOffersPulseGuiding()
    {
        var device = new FakeAscomDevice();
        device.Has("CanMoveAxis", false);
        device.Has("CanPulseGuide", true);
        MountCoordinator coordinator = Coordinator();
        await coordinator.ConnectAsync(Mount(device), false, false);
        Assert.True(coordinator.State.OffersPulseGuiding);
        Assert.False(coordinator.State.CanMoveAxes);
        await coordinator.SetPulseGuiding(true);
        Assert.True(coordinator.State.UsesPulseGuiding);
        Assert.True(coordinator.State.CanMoveAxes);
        await coordinator.DisconnectAsync();
        Assert.False(coordinator.State.OffersPulseGuiding);

        var able = new FakeAscomDevice();
        able.Has("CanPulseGuide", true);
        await coordinator.ConnectAsync(Mount(able), false, false);
        Assert.False(coordinator.State.OffersPulseGuiding);
        Assert.False(coordinator.State.UsesPulseGuiding);
        await coordinator.DisconnectAsync();
    }

    /// <summary>Connecting turns sidereal tracking on for the stars; a refusal is said and shows as lost tracking.</summary>
    [Fact]
    public async Task CoordinatorKeepsTheStarsTracked()
    {
        var device = new FakeAscomDevice();
        device.Has("Tracking", false);
        MountCoordinator coordinator = Coordinator();
        await coordinator.ConnectAsync(Mount(device), false, stopTracking: false);
        Assert.Contains("Tracking = True", device.Sent);
        Assert.False(coordinator.State.IsTrackingLost);
        await coordinator.SetTrackingAsync(false);
        Assert.Equal("Tracking = False", device.Sent[^1]);
        await coordinator.DisconnectAsync();

        device.Has("Tracking", false);
        device.Has("CanSetTracking", false);
        await coordinator.ConnectAsync(Mount(device), false, stopTracking: false);
        Assert.True(coordinator.State.IsTrackingLost);
        Assert.StartsWith("Could not turn sidereal tracking on", coordinator.State.Message);
        await coordinator.DisconnectAsync();
    }

    /// <summary>Ends what a mount does.</summary>
    /// <param name="mount">The mount.</param>
    /// <param name="how">"stop", "stop all" or "disconnect".</param>
    /// <returns>A task that completes when done.</returns>
    private static Task End(AscomMount mount, string how) => how switch
    {
        "stop" => mount.StopAsync(MountAxis.Azimuth, None),
        "stop all" => mount.StopAllAsync(),
        _ => mount.DisconnectAsync(),
    };

    /// <summary>A coordinator without a star and without heartbeats.</summary>
    /// <returns>The coordinator.</returns>
    private static MountCoordinator Coordinator()
    {
        var c = new MountCoordinator(null, () => Task.FromResult<StarFix?>(null), () => (1, CameraLens.Wide), new VirtualMountClock());
        c.Tuning = c.Tuning with { Heartbeat = null };
        return c;
    }
}
