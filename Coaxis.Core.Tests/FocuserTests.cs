// Coaxis.Core.Tests/FocuserTests.cs
// Purpose:
//   Tests of the focuser: the driver, the simulated one, finding the focus, defocusing, limits and stops.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Coaxis.Core;
using Microsoft.Extensions.Time.Testing;

namespace Coaxis.Core.Tests;

/// <summary>Tests of <see cref="FocuserCoordinator"/>, <see cref="AscomFocuser"/>, <see cref="SimulatedFocuser"/> and <see cref="DefocusMonitor"/>.</summary>
public class FocuserTests
{
    /// <summary>The shorter side of the simulated picture, pixels.</summary>
    private const double Side = 540;

    /// <summary>A focuser that passes everything on, and can be made to fail or to hold a move.</summary>
    /// <param name="inner">The real one.</param>
    private sealed class Wrapped(IFocuser inner) : IFocuser
    {
        /// <summary>What it says about itself in place of the inner one's answer.</summary>
        public Func<FocuserInfo, FocuserInfo> Info { get; set; } = info => info;

        /// <summary>Called before each reading; may fail or wait.</summary>
        public Func<Task> OnRead { get; set; } = () => Task.CompletedTask;

        /// <summary>Whether moves are ignored.</summary>
        public bool IsStuck { get; set; }

        /// <summary>Called after each move was asked for, before it is accepted; may fail or wait.</summary>
        public Func<Task> OnMove { get; set; } = () => Task.CompletedTask;

        /// <summary>The positions moved to.</summary>
        public List<int> Moves { get; } = new();

        /// <summary>The stops asked for.</summary>
        public int Halts { get; private set; }

        /// <inheritdoc/>
        public async Task<FocuserInfo> ConnectAsync(CancellationToken cancellationToken) => Info(await inner.ConnectAsync(cancellationToken));

        /// <inheritdoc/>
        public async Task<FocuserReading> ReadAsync(CancellationToken cancellationToken)
        {
            await OnRead();
            return await inner.ReadAsync(cancellationToken);
        }

        /// <inheritdoc/>
        public async Task MoveAsync(int position, CancellationToken cancellationToken)
        {
            Moves.Add(position);
            if (!IsStuck) await inner.MoveAsync(position, cancellationToken);
            await OnMove();
        }

        /// <inheritdoc/>
        public Task HaltAsync()
        {
            Halts++;
            return inner.HaltAsync();
        }

        /// <inheritdoc/>
        public Task DisconnectAsync() => inner.DisconnectAsync();
    }

    /// <summary>A coordinator with a simulated star and focuser.</summary>
    /// <param name="defocus">Where the star is at the start.</param>
    /// <param name="limit">The highest position.</param>
    /// <param name="slack">The slack of the gears.</param>
    private sealed class Rig(double defocus, int limit = SimulatedFocuser.DefaultLimit, int slack = 0)
    {
        /// <summary>The time of moves.</summary>
        public VirtualMountClock Clock { get; } = new();

        /// <summary>The time between looks.</summary>
        public FakeTimeProvider Time { get; } = new();

        /// <summary>The star.</summary>
        public SyntheticFrameSource Star { get; } = new(new SyntheticFrameSource.SceneSettings { Defocus = defocus });

        /// <summary>The focuser.</summary>
        public Wrapped Focuser { get; private set; } = null!;

        /// <summary>The coordinator.</summary>
        public FocuserCoordinator Coordinator { get; private set; } = null!;

        /// <summary>Whether the star is hidden.</summary>
        public bool IsDark { get; set; }

        /// <summary>The star's radius, pixels.</summary>
        public double Radius => Math.Max(3, Star.Scene.OuterRadius * Math.Abs(Star.Scene.Defocus));

        /// <summary>Connects.</summary>
        /// <param name="info">Changes what the focuser says about itself.</param>
        /// <returns>This rig.</returns>
        public async Task<Rig> ConnectAsync(Func<FocuserInfo, FocuserInfo>? info = null)
        {
            Focuser = new Wrapped(new SimulatedFocuser(Star, Clock, limit, slack));
            if (info is not null) Focuser.Info = info;
            Coordinator = new FocuserCoordinator(_ => Task.FromResult(IsDark ? (StarSize?)null : new StarSize(Radius, Side)), Clock, Time);
            await Coordinator.ConnectAsync(Focuser);
            Assert.True(Coordinator.State.IsConnected);
            return this;
        }
    }

    /// <summary>From anywhere, the star gets the wanted size on the wanted side, and the app knows the side.</summary>
    /// <param name="defocus">Where the star starts.</param>
    /// <param name="slack">The slack of the gears, steps.</param>
    [Theory]
    [InlineData(1.0, 0)]
    [InlineData(-1.0, 0)]
    [InlineData(2.5, 0)]
    [InlineData(-3.0, 0)]
    [InlineData(0.3, 0)]
    [InlineData(-0.3, 0)]
    [InlineData(0.0, 0)]
    [InlineData(1.0, 40)]
    [InlineData(-0.4, 40)]
    public async Task DefocusesOnBothSides(double defocus, int slack)
    {
        foreach (FocusSide wanted in new[] { FocusSide.Inside, FocusSide.Outside })
        {
            Rig rig = await new Rig(defocus, slack: slack).ConnectAsync();
            await rig.Coordinator.DefocusAsync(wanted);
            Assert.Null(rig.Coordinator.State.Message);
            Assert.Equal(wanted, rig.Coordinator.State.Side);
            Assert.Equal(wanted == FocusSide.Outside, rig.Star.Scene.Defocus > 0);
            Assert.InRange(rig.Radius, 0.8 * Side / 8, 1.2 * Side / 8);
            Assert.False(rig.Coordinator.State.IsBusy);
        }
    }

    /// <summary>Without a wanted side the star stays on its own.</summary>
    /// <param name="defocus">Where the star starts.</param>
    [Theory]
    [InlineData(2.0)]
    [InlineData(-2.0)]
    public async Task StaysOnItsSide(double defocus)
    {
        Rig rig = await new Rig(defocus).ConnectAsync();
        Assert.Null(rig.Coordinator.State.Side);
        await rig.Coordinator.DefocusAsync(null);
        Assert.Equal(defocus > 0 ? FocusSide.Outside : FocusSide.Inside, rig.Coordinator.State.Side);
        Assert.Equal(Math.Sign(defocus), Math.Sign(rig.Star.Scene.Defocus));
    }

    /// <summary>A move ends at the driver's limits, and the app says so.</summary>
    [Fact]
    public async Task MovesEndAtTheLimits()
    {
        Rig rig = await new Rig(1).ConnectAsync();
        await rig.Coordinator.MoveByAsync(100);
        Assert.Equal((5800, null), (rig.Coordinator.State.Position, rig.Coordinator.State.Message));
        await rig.Coordinator.MoveByAsync(9_000);
        Assert.Equal(10_000, rig.Coordinator.State.Position);
        Assert.Equal(Texts.Get("FocuserAtLimit"), rig.Coordinator.State.Message);
        await rig.Coordinator.MoveByAsync(int.MinValue);
        Assert.Equal(0, rig.Coordinator.State.Position);
        Assert.All(rig.Focuser.Moves, p => Assert.InRange(p, 0, 10_000));
    }

    /// <summary>When the travel ends too close behind focus, the app says so and never asks for more than the limit.</summary>
    [Fact]
    public async Task TheLimitMayBeTooNear()
    {
        Rig rig = await new Rig(-1, limit: 5_100).ConnectAsync();
        await rig.Coordinator.DefocusAsync(FocusSide.Outside);
        Assert.Equal(Texts.Get("FocuserLimitDefocus"), rig.Coordinator.State.Message);
        Assert.All(rig.Focuser.Moves, p => Assert.InRange(p, 0, 5_100));
    }

    /// <summary>A driver that allows only short moves gets several.</summary>
    [Fact]
    public async Task LongMovesAreDivided()
    {
        Rig rig = await new Rig(0).ConnectAsync(info => info with { LargestMove = 300 });
        await rig.Coordinator.MoveByAsync(1_000);
        Assert.Equal(new[] { 5_300, 5_600, 5_900, 6_000 }, rig.Focuser.Moves);
    }

    /// <summary>Stop ends a move at once, and nothing moves afterwards.</summary>
    /// <param name="defocusing">Whether the app was defocusing the star.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StopEndsAMove(bool defocusing)
    {
        Rig rig = await new Rig(1).ConnectAsync();
        var held = new TaskCompletionSource();
        var reading = new TaskCompletionSource();
        rig.Focuser.OnRead = () => { reading.TrySetResult(); return held.Task; };
        Task move = defocusing ? rig.Coordinator.DefocusAsync(FocusSide.Inside) : rig.Coordinator.MoveByAsync(4_000);
        await reading.Task;
        Assert.True(rig.Coordinator.State.IsBusy);
        Task<bool> stop = rig.Coordinator.StopAsync();
        Assert.True(rig.Coordinator.State.IsStopping);
        Assert.Equal(1, rig.Focuser.Halts); // before the driver has answered anything else
        held.SetResult();
        Assert.True(await stop);
        await move;
        Assert.False(rig.Coordinator.State.IsBusy);
        Assert.Single(rig.Focuser.Moves);
        Assert.NotEqual(9_700, rig.Coordinator.State.Position);
    }

    /// <summary>A driver without a stop is moved in small steps, and stops after one of them.</summary>
    [Fact]
    public async Task WithoutHaltTheStepsAreSmall()
    {
        Rig rig = await new Rig(0).ConnectAsync(info => info with { CanHalt = false });
        Assert.Equal(Texts.Get("FocuserCannotHalt"), rig.Coordinator.State.Message);
        Task? stop = null;
        rig.Focuser.OnRead = () =>
        {
            if (rig.Focuser.Moves.Count == 3) stop ??= rig.Coordinator.StopAsync();
            return Task.CompletedTask;
        };
        await rig.Coordinator.MoveByAsync(4_000);
        await stop!;
        Assert.Equal(new[] { 5_100, 5_200, 5_300 }, rig.Focuser.Moves);
        Assert.Equal(0, rig.Focuser.Halts);
        Assert.Equal(5_300, rig.Coordinator.State.Position);
    }

    /// <summary>A driver that accepts a move only when it is over hears no stop before, so its next moves are small.</summary>
    [Fact]
    public async Task ADriverThatAcceptsLateMovesInSmallSteps()
    {
        Rig rig = await new Rig(0).ConnectAsync(info => info with { LargestMove = 2_000 });
        rig.Focuser.OnMove = () => rig.Clock.SleepAsync(2, default);
        await rig.Coordinator.MoveByAsync(2_300);
        Assert.Equal(new[] { 7_000, 7_100, 7_200, 7_300 }, rig.Focuser.Moves);
    }

    /// <summary>A stop reaches a focuser that stands still too, but does not make the app think that it moves.</summary>
    [Fact]
    public async Task StoppingAtRestIsNotAMove()
    {
        Rig rig = await new Rig(1).ConnectAsync();
        bool wasBusy = false;
        rig.Coordinator.Changed += () => wasBusy |= rig.Coordinator.State.IsBusy;
        Assert.True(await rig.Coordinator.StopAsync());
        Assert.True(rig.Focuser.Halts >= 1);
        Assert.False(wasBusy);
    }

    /// <summary>After a refused move, the app no longer trusts the position it counts for a relative focuser.</summary>
    [Fact]
    public async Task ARefusedMoveForgetsACountedFocus()
    {
        Rig rig = await new Rig(1).ConnectAsync(info => info with { Limit = null });
        await rig.Coordinator.DefocusAsync(null);
        Assert.NotNull(rig.Coordinator.State.Side);
        rig.Focuser.OnMove = () => throw new AscomException(AscomErrorKind.Refused, "no");
        await rig.Coordinator.MoveByAsync(10);
        Assert.Equal((null, "no"), (rig.Coordinator.State.Side, rig.Coordinator.State.Message));
    }

    /// <summary>A stop that the driver does not carry out is reported.</summary>
    [Fact]
    public async Task AnUnconfirmedStopIsReported()
    {
        var device = Driver();
        var f = new FocuserCoordinator(_ => Task.FromResult<StarSize?>(null), new VirtualMountClock(), new FakeTimeProvider());
        await f.ConnectAsync(new AscomFocuser(_ => Task.FromResult<IAscomDevice>(device)));
        device.Has("IsMoving", true);
        Assert.False(await f.StopAsync());
        Assert.Equal(Texts.Get("FocuserStopNotConfirmed"), f.State.Message);
        Assert.True(f.State.IsBusy); // the driver still says that it moves
    }

    /// <summary>A blocked focuser is reported, not pushed on.</summary>
    [Fact]
    public async Task ABlockedFocuserIsReported()
    {
        Rig rig = await new Rig(1).ConnectAsync();
        rig.Focuser.IsStuck = true;
        await rig.Coordinator.DefocusAsync(FocusSide.Inside);
        Assert.Equal(Texts.Get("FocuserStuck"), rig.Coordinator.State.Message);
        Assert.Single(rig.Focuser.Moves);
    }

    /// <summary>Without a star the focuser goes back to where it was.</summary>
    [Fact]
    public async Task WithoutAStarItGoesBack()
    {
        Rig rig = await new Rig(1).ConnectAsync();
        rig.IsDark = true;
        await rig.Coordinator.DefocusAsync(FocusSide.Inside);
        Assert.Equal(Texts.Get("FocuserNoStar"), rig.Coordinator.State.Message);
        Assert.Equal(5_700, rig.Coordinator.State.Position);
    }

    /// <summary>A connection lost during a move, or while the focuser stands still, is reported, and the side is forgotten.</summary>
    /// <param name="moving">Whether it is lost during a move.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALostConnectionIsReported(bool moving)
    {
        Rig rig = await new Rig(1).ConnectAsync();
        await rig.Coordinator.DefocusAsync(null);
        Assert.NotNull(rig.Coordinator.State.Side);
        rig.Focuser.OnRead = () => throw new AscomException(AscomErrorKind.NotConnected, "gone");
        if (moving) await rig.Coordinator.MoveByAsync(100);
        else rig.Time.Advance(TimeSpan.FromSeconds(1.5));
        for (int i = 0; i < 1_000 && rig.Coordinator.State.IsConnected; i++) await Task.Delay(1);
        FocuserState state = rig.Coordinator.State;
        Assert.Equal((FocuserConnection.Failed, "gone", null, false), (state.Connection, state.Message, state.Side, state.IsBusy));
        Assert.True(await rig.Coordinator.StopAsync()); // nothing to stop any more
    }

    /// <summary>An absolute ASCOM focuser gets positions; its limits come from the driver, and temperature compensation is off meanwhile.</summary>
    [Fact]
    public async Task AbsoluteDrivers()
    {
        FakeAscomDevice device = Driver();
        device.Has("TempComp", true);
        var focuser = new AscomFocuser(_ => Task.FromResult<IAscomDevice>(device));
        Assert.Equal(new FocuserInfo("Fake focuser", 20_000, 5_000, true), await focuser.ConnectAsync(default));
        Assert.Equal(new FocuserReading(8_000, false), await focuser.ReadAsync(default));
        await focuser.MoveAsync(8_500, default);
        await focuser.HaltAsync();
        await focuser.DisconnectAsync();
        Assert.Equal(new[] { "Connected = True", "TempComp = False", "Halt", "Move 8500", "Halt", "TempComp = True", "Connected = False" }, device.Sent);
        Assert.True(device.IsDisposed);
    }

    /// <summary>A driver that refuses to turn its temperature compensation on again is disconnected all the same.</summary>
    [Fact]
    public async Task DisconnectsWithoutCompensation()
    {
        FakeAscomDevice device = Driver();
        device.Has("TempComp", true);
        var focuser = new AscomFocuser(_ => Task.FromResult<IAscomDevice>(device));
        await focuser.ConnectAsync(default);
        device.Fails("TempComp", new AscomException(AscomErrorKind.Refused, "no"));
        await focuser.DisconnectAsync();
        Assert.Equal("Connected = False", device.Sent[^1]);
        Assert.True(device.IsDisposed);
    }

    /// <summary>A relative ASCOM focuser gets distances, and the app counts its position. One that refuses Halt cannot stop.</summary>
    [Fact]
    public async Task RelativeDrivers()
    {
        FakeAscomDevice device = Driver();
        device.Has("Absolute", false);
        device.Has("Position", null);
        device.Fails("Halt", AscomException.FromNumber(0x400, ""));
        var focuser = new AscomFocuser(_ => Task.FromResult<IAscomDevice>(device));
        Assert.Equal(new FocuserInfo("Fake focuser", null, 5_000, false), await focuser.ConnectAsync(default));
        await focuser.MoveAsync(300, default);
        await focuser.MoveAsync(100, default);
        Assert.Equal(new[] { "Move 300", "Move -200" }, device.Sent.Where(s => s.StartsWith("Move", StringComparison.Ordinal)));
        Assert.Equal(100, (await focuser.ReadAsync(default)).Position);
    }

    /// <summary>The size limits do not flicker, and a lost star changes nothing.</summary>
    [Fact]
    public void TheMonitorIsSteady()
    {
        var monitor = new DefocusMonitor();
        // Shows the monitor some frames with a star of a radius.
        FocusNeed? See(double radius)
        {
            for (int i = 0; i < 5; i++)
                monitor.Add(RingAnalyzer.Analyze(new LumaImage(960, 540, 0), AnalysisMode.Coarse) with { Quality = AnalysisQuality.None, StarRadius = radius });
            return monitor.Need;
        }
        Assert.Null(monitor.Need);
        Assert.Equal(FocusNeed.None, See(70));
        Assert.Equal(FocusNeed.TooClose, See(19));
        Assert.Equal(FocusNeed.TooClose, See(21));
        Assert.Equal(FocusNeed.None, See(23));
        Assert.Equal(FocusNeed.TooFar, See(220));
        Assert.Equal(FocusNeed.TooFar, See(200));
        Assert.Equal(FocusNeed.None, See(190));
        monitor.Reset();
        Assert.Null(monitor.Need);
    }

    /// <summary>The side is saved with a screw calibration; one saved before has none.</summary>
    [Fact]
    public void CalibrationsKeepTheirSide()
    {
        var responses = new Dictionary<ScrewID, Point2> { [ScrewID.A] = new(1, 0), [ScrewID.B] = new(0, 1), [ScrewID.C] = new(-1, -1) };
        var made = new ScrewCalibration(AnalysisMode.Coarse, responses, DateTimeOffset.UnixEpoch) with { Side = FocusSide.Inside };
        string json = System.Text.Json.JsonSerializer.Serialize(made);
        Assert.Contains("\"inside\"", json);
        Assert.Equal(FocusSide.Inside, System.Text.Json.JsonSerializer.Deserialize<ScrewCalibration>(json)!.Side);
        string old = System.Text.Json.JsonSerializer.Serialize(made with { Side = null });
        Assert.DoesNotContain("side", old, StringComparison.OrdinalIgnoreCase);
        Assert.Null(System.Text.Json.JsonSerializer.Deserialize<ScrewCalibration>(old)!.Side);
    }

    /// <summary>A driver of an absolute focuser.</summary>
    /// <returns>The driver.</returns>
    private static FakeAscomDevice Driver()
    {
        var device = new FakeAscomDevice();
        device.Has("Name", "Fake focuser");
        device.Has("Absolute", true);
        device.Has("MaxIncrement", 5_000);
        device.Has("MaxStep", 20_000);
        device.Has("Position", 8_000);
        device.Has("IsMoving", false);
        return device;
    }
}
