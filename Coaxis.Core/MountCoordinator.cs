// Coaxis.Core/MountCoordinator.cs
// Purpose:
//   Jogging, mount calibration state, connection, heartbeat and reconnection on top of an
//   IMountController (port of the first half of MountCoordinator.swift), plus StarFix. The automation
//   (calibrate, recenter, keep-centered loop, star search, slew) is in MountCoordinator.Automation.cs.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using System.Globalization;

namespace Coaxis.Core;

/// <summary>Where the star is: its offset from the frame center in analysis-image pixels (port of Swift <c>StarFix</c>).</summary>
/// <param name="Offset">The star's offset from the frame center, image pixels.</param>
/// <param name="FrameWidth">The analysis frame's width in pixels.</param>
/// <param name="FrameHeight">The analysis frame's height in pixels.</param>
public record struct StarFix(Point2 Offset, int FrameWidth, int FrameHeight)
{
    /// <summary>The frame's shorter side in pixels (internal in Swift).</summary>
    public readonly double MinDimension => Math.Min(FrameWidth, FrameHeight);

    /// <summary>
    /// How far toward the frame's edge the star is: 0 at the center, 1 on the nearest edge it heads for
    /// (internal in Swift). A zero-size frame gives infinity or NaN, as in Swift.
    /// </summary>
    public readonly double EdgeFraction =>
        SwiftMath.Max(Math.Abs(Offset.X) / (FrameWidth / 2.0), Math.Abs(Offset.Y) / (FrameHeight / 2.0));
}

/// <summary>
/// Jogging, mount calibration, recentering and keep-centered on top of an <see cref="IMountController"/>
/// (port of Swift <c>MountCoordinator</c>, a <c>@MainActor</c> class).
/// <para>
/// Safety: every timed move ends with an explicit stop (also when cancelled), jogs stop by themselves unless
/// refreshed (dead-man), and <see cref="Stop"/>/<see cref="DisconnectAsync"/> stop both axes. A stop that the mount does
/// not confirm is repeated until it does, and nothing else moves the mount before that. After <see cref="Stop"/> or a
/// recentering that failed, the app recenters by itself only once the user allows it again. If the connection drops by itself (cable or network lost, driver closed, or it stops answering the heartbeat), the
/// coordinator reconnects with backoff and restores tracking on or off and keep-centered.
/// </para>
/// <para>
/// Threading contract (stands in for Swift's <c>@MainActor</c>): all coordinator state is touched on ONE
/// serial context, <see cref="Scheduler"/>: a private <see cref="ConcurrentExclusiveSchedulerPair.ExclusiveScheduler"/>
/// by default, or the app's UI scheduler when one is passed to the constructor. Public methods may be called
/// from any thread; they marshal onto the scheduler (<c>Task.Factory.StartNew(..., scheduler).Unwrap()</c>) and
/// return a task that completes once the call has taken effect. Code running there awaits without
/// <c>ConfigureAwait(false)</c>, so every continuation returns to the scheduler: with the exclusive scheduler
/// because <c>await</c> captures <see cref="TaskScheduler.Current"/>, with a UI scheduler because it captures the
/// UI synchronization context. The coordinator relies on this, so no lock guards its state, and it never blocks
/// on the scheduler (no <c>Wait()</c> or <c>Result</c>). Like an actor, it is re-entrant at every await.
/// <see cref="OnChange"/> is raised on the scheduler. <see cref="State"/>, <see cref="Calibration"/>,
/// <see cref="Log"/> and <see cref="Tuning"/> are immutable snapshots and may be read from any thread.
/// </para>
/// <para>
/// Callers await the returned tasks or let them run (fire and forget); they never block on them. A
/// <c>.Wait()</c> or <c>.Result</c> on the UI thread deadlocks when the coordinator runs on the UI scheduler.
/// The returned tasks never fault, except that methods which call the optics delegate
/// (<see cref="RefreshCalibrationState"/>, <see cref="SetCalibration"/>, <see cref="ClearCalibration"/>,
/// <see cref="TransformCalibration"/>) fault their task when it throws; inside an automation an optics
/// failure becomes <see cref="MountState.Message"/>.
/// </para>
/// <para>
/// Background tasks (log and connection-lost readers, heartbeat, reconnect, jog watchdog, jog commands) never
/// throw out: controller errors become <see cref="MountState.Message"/> or the connection state, using
/// <see cref="Exception.Message"/> where Swift uses <c>localizedDescription</c>. They hold the coordinator
/// strongly (Swift uses weak references), so call <see cref="DisconnectAsync"/> before dropping a connected
/// coordinator.
/// </para>
/// </summary>
public sealed partial class MountCoordinator
{
    #region Tuning

    /// <summary>
    /// Tuning values (Swift's nested <c>Tuning</c> struct; renamed because C# forbids a property with its nested
    /// type's name). Immutable: change it with <c>coordinator.Tuning = coordinator.Tuning with { ... }</c>.
    /// Record equality compares <see cref="ReconnectDelays"/> by reference.
    /// </summary>
    public sealed record TuningOptions
    {
        /// <summary>Backing store of <see cref="ReconnectDelays"/>: a read-only wrapper around a private copy.</summary>
        private readonly IReadOnlyList<double> reconnectDelays = Array.AsReadOnly(new double[] { 1, 2, 4, 8, 10 });

        /// <summary>Wait after a move before measuring (mount settling, frames in the pipeline), seconds; 0 or more, finite. Default 0.5.</summary>
        public double Settle { get; init; } = 0.5;

        /// <summary>A jog stops unless refreshed within this time, seconds; more than 0. Default 0.75.</summary>
        public double JogTimeout { get; init; } = 0.75;

        /// <summary>Rate used to calibrate (and the fastest rate used to recenter); 1 to 9. Default 3.</summary>
        public int CalibrationRate { get; init; } = 3;

        /// <summary>Star movement to aim for when calibrating each axis, as a fraction of the frame; 0 to 1. Default 0.12.</summary>
        public double CalibrationMove { get; init; } = 0.12;

        /// <summary>Star movement that shows the gears have crossed their slack, as a fraction of the frame; 0 to 1. Default 0.02.</summary>
        public double BacklashMove { get; init; } = 0.02;

        /// <summary>A slack that moves the star less than this fraction of the frame counts as none; 0 to 1. Default 0.01.</summary>
        public double SmallestBacklash { get; init; } = 0.01;

        /// <summary>How many moves back are tried before giving up on measuring the slack; 1 or more. Default 5.</summary>
        public int BacklashTries { get; init; } = 5;

        /// <summary>Centered when within this fraction of the frame's shorter side; 0 to 1. Default 0.04.</summary>
        public double CenteredTolerance { get; init; } = 0.04;

        /// <summary>Keep-centered recenters after the star stays beyond this fraction for <see cref="DriftHold"/> s; 0 to 1. Default 0.12.</summary>
        public double DriftThreshold { get; init; } = 0.12;

        /// <summary>How long a drift must last before keep-centered recenters, seconds; 0 or more. Default 1.5.</summary>
        public double DriftHold { get; init; } = 1.5;

        /// <summary>Most recentering moves before giving up; 1 or more (0 or less fails every recenter at once). Default 10.</summary>
        public int MaxIterations { get; init; } = 10;

        /// <summary>
        /// Finding a lost star: keep-centered (and recentering while collimating) start a search when the star was
        /// last seen beyond this fraction toward an edge and has been gone for <see cref="SearchAfter"/> s; 0 to 1. Default 0.5.
        /// </summary>
        public double SearchEdge { get; init; } = 0.5;

        /// <summary>How long a star that left by an edge must stay gone before a search, seconds; 0 or more. Default 3.</summary>
        public double SearchAfter { get; init; } = 3.0;

        /// <summary>Spacing of the places tried, as a fraction of the frame's shorter side (overlapping views); more than 0. Default 0.6.</summary>
        public double SearchStep { get; init; } = 0.6;

        /// <summary>Square rings tried around the first guess: 2 rings = 24 places; 0 to about 10 (the places grow as (2r+1) squared). Default 2.</summary>
        public int SearchRings { get; init; } = 2;

        /// <summary>
        /// How far the app's own moves may take the axes from the last place the user confirmed, in arcseconds; more
        /// than 0. Default 7200 (2 degrees): enough for a whole search around a view of half a degree and for the drift of
        /// a long session, too little to bring the telescope near its pier or to leave the part of the sky that
        /// <see cref="MountCalibration.MaxDeclinationChange"/> allows.
        /// </summary>
        public double MaxDistance { get; init; } = 7200;

        /// <summary>
        /// A star that moves the wrong way by more than this fraction of the frame stops the recentering; 0 to 1. Default
        /// 0.02: above the star's shimmer, and half of the smallest move that recentering makes (<see cref="CenteredTolerance"/>).
        /// </summary>
        public double WrongWayMove { get; init; } = 0.02;

        /// <summary>
        /// The wrong movement must also be more than this fraction of the move that was asked for; 0 to 1. Default 0.3, so
        /// that a long move that is slightly off its direction does not count.
        /// </summary>
        public double WrongWayPart { get; init; } = 0.3;

        /// <summary>Seconds between the repeats of a stop that the mount did not confirm; more than 0. Default 1.</summary>
        public double StopRetry { get; init; } = 1;

        /// <summary>A slew to a star gives up (and stops) after this long, seconds; more than 0. Default 180.</summary>
        public double SlewTimeout { get; init; } = 180;

        /// <summary>Seconds between heartbeats while idle (they detect a silent drop and a mount that was pointed elsewhere); more than 0, or null for none. Default 3.</summary>
        public double? Heartbeat { get; init; } = 3;

        /// <summary>Missed heartbeats in a row that count as a lost connection; 1 or more. Default 2.</summary>
        public int MissedHeartbeats { get; init; } = 2;

        /// <summary>Waits between reconnection attempts in seconds, each more than 0 (the last one repeats; empty means 2). Copied on set.</summary>
        /// <exception cref="ArgumentNullException">When set to null.</exception>
        public IReadOnlyList<double> ReconnectDelays
        {
            get => reconnectDelays;
            init => reconnectDelays = Array.AsReadOnly((value ?? throw new ArgumentNullException(nameof(value))).ToArray());
        }

        /// <summary>Give up reconnecting after this long, seconds; 0 or more. Default 300.</summary>
        public double ReconnectFor { get; init; } = 300;
    }

    #endregion

    #region Fields

    /// <summary>Shown while disconnected from a mount that was not confirmed to have stopped.</summary>
    public static string LeftMoving => Texts.Get("MountLeftMoving");

    /// <summary>Shown while connected to a mount that did not confirm its stop.</summary>
    public static string MayBeMoving => Texts.Get("MountMayBeMoving");

    /// <summary>Most log lines kept (Swift keeps 200).</summary>
    private const int LogLimit = 200;

    /// <summary>Seconds between dead-man checks while jogging (Swift's 0.1).</summary>
    private const double JogWatchdogInterval = 0.1;

    /// <summary>The serial context all state is touched on.</summary>
    private readonly TaskScheduler scheduler;

    /// <summary>The star position from fresh frames taken after the call (null if not found); used by the automation.</summary>
    private readonly Func<Task<StarFix?>> measureStar;

    /// <summary>The current zoom and lens, to scale or invalidate the calibration.</summary>
    private readonly Func<(double Zoom, CameraLens Lens)> optics;

    /// <summary>Time source.</summary>
    private readonly IMountClock clock;

    /// <summary>The UI state; replaced (never mutated) on the scheduler.</summary>
    private volatile MountState state = new();

    /// <summary>The calibration in use, or null.</summary>
    private volatile MountCalibration? calibration;

    /// <summary>The newest log lines (at most <see cref="LogLimit"/>), a read-only snapshot replaced on append.</summary>
    private volatile IReadOnlyList<MountLogEntry> log = Array.Empty<MountLogEntry>();

    /// <summary>The tuning values.</summary>
    private volatile TuningOptions tuning = new();

    /// <summary>Backs <see cref="CompensatesBacklash"/>.</summary>
    private volatile bool compensatesBacklash;

    /// <summary>Where the gears of each axis with a measured backlash stand.</summary>
    private Dictionary<MountAxis, GearPlay> gears = new();

    /// <summary>The controller in use, or null when disconnected (or after giving up).</summary>
    private IMountController? controller;

    /// <summary>Cancels the log and connection-lost readers of the current connect.</summary>
    private CancellationTokenSource? streamsCancel;

    /// <summary>Cancels the heartbeat loop.</summary>
    private CancellationTokenSource? heartbeatCancel;

    /// <summary>Cancels the reconnect loop.</summary>
    private CancellationTokenSource? reconnectCancel;

    /// <summary>Counts connection drops; a reconnect task acts only while its drop is the latest.</summary>
    private int reconnectGeneration;

    /// <summary>
    /// Counts connects and disconnects (not in Swift): a connect acts only while it is the latest, and jog moves
    /// queued before a disconnect or a newer connect are not sent.
    /// </summary>
    private int session;

    /// <summary>The disconnect still stopping and disconnecting the old controller, awaited by a later one; never faults.</summary>
    private Task? pendingTeardown;

    /// <summary>
    /// Which mounts may still be moving, true for the simulated one: a stop was not confirmed, or the link dropped while
    /// moving. A confirmed stop of both axes takes a mount out; the next connect sends the stop that is still owed.
    /// </summary>
    private readonly HashSet<bool> stopsOwed = new();

    /// <summary>Whether the message shown is <see cref="LeftMoving"/> or <see cref="MayBeMoving"/>; kept by <see cref="Mutate"/>.</summary>
    private bool showsMovingWarning;

    /// <summary>Whether the message shown says that tracking was turned off; <see cref="Mutate"/> clears it with the message.</summary>
    private bool showsTrackingOff;

    /// <summary>Stop commands that the mount has not answered yet.</summary>
    private int stopsPending;

    /// <summary>The last stop of both axes that was asked for, which later moves wait for; null before the first one. Never faults.</summary>
    private Task? lastStop;

    /// <summary>The controller for which <see cref="RepeatStopAsync"/> runs, or null.</summary>
    private IMountController? repeatsStopOf;

    /// <summary>
    /// How far the app's own moves have taken the axes from the last place the user confirmed, arcseconds: X is the
    /// azimuth axis, Y the altitude axis.
    /// </summary>
    private Point2 travelled;

    /// <summary>
    /// The app's own move whose stop is not confirmed yet, or null: what <see cref="travelled"/> was when it began, the speed
    /// in arcseconds per second, and the clock time when it began.
    /// </summary>
    private (Point2 From, Point2 Speed, double Since)? openMove;

    /// <summary>What the mount last said about itself; null when not connected or not known.</summary>
    private MountReading? reading;

    /// <summary>The user chose pulse guiding; used only when the driver offers nothing better.</summary>
    private bool wantsPulseGuiding;

    /// <summary>
    /// Day mode asked for tracking off: redone after a reconnect. Follows the current observing mode through
    /// <see cref="SetTrackingAsync"/>, even while disconnected or reconnecting.
    /// </summary>
    private bool wantsTrackingOff;

    /// <summary>
    /// The reason of a ConnectionLost from the current controller that came while the state was still Connecting or
    /// Reconnecting (its ConnectAsync not yet returned); null when none. Cleared before each connect attempt and
    /// replayed by <see cref="ReplayLostWhileConnecting"/> once the attempt succeeds, so the drop is not lost.
    /// </summary>
    private string? lostWhileConnecting;

    /// <summary>The running automation (calibration, recentering, search, slew), or null; set by the automation half.</summary>
    private volatile Task? activity;

    /// <summary>Cancels <see cref="activity"/>.</summary>
    private CancellationTokenSource? activityCancel;

    /// <summary>
    /// The automation's movement in progress, or its last one: it completes once the movement's stop has been sent, also
    /// after a cancellation. Never faults.
    /// </summary>
    private Task? automationMotion;

    /// <summary>Counts automation starts and cancellations; an automation acts only while its id is the latest.</summary>
    private int activityId;

    /// <summary>The axis move of the running jog, or null.</summary>
    private (MountAxis Axis, MoveDirection Direction)? jogMove;

    /// <summary>Clock time after which an unrefreshed jog stops.</summary>
    private double jogDeadline;

    /// <summary>Cancels the dead-man watchdog of the running jog.</summary>
    private CancellationTokenSource? jogWatchdogCancel;

    /// <summary>The last of the chained jog move/stop commands (sent in order); never faults.</summary>
    private Task? jogCommands;

    /// <summary>When keep-centered first saw the star beyond the drift threshold (clock time), or null.</summary>
    private double? driftSince;

    /// <summary>
    /// Counts link drops, connects and disconnects (not in Swift): a jog move queued in an older epoch is not
    /// sent. Stops are always sent.
    /// </summary>
    private int jogEpoch;

    /// <summary>The last log id used; ids increment from 1.</summary>
    private int logCounter;

    #endregion

    #region Construction and public state

    /// <summary>Creates a coordinator. Calls <paramref name="optics"/> once, on the calling thread, to set the calibration state.</summary>
    /// <param name="calibration">The calibration to start with, or null.</param>
    /// <param name="measureStar">The star position from fresh frames taken after this call (null if not found); called on the scheduler.</param>
    /// <param name="optics">Current zoom and lens, to scale or invalidate the calibration; called on the scheduler.</param>
    /// <param name="clock">The time source; null means <see cref="SystemMountClock"/>.</param>
    /// <param name="scheduler">The serial context for all state (for example the UI scheduler), or null for a private exclusive scheduler.</param>
    /// <exception cref="ArgumentNullException">When <paramref name="measureStar"/> or <paramref name="optics"/> is null.</exception>
    public MountCoordinator(
        MountCalibration? calibration,
        Func<Task<StarFix?>> measureStar,
        Func<(double Zoom, CameraLens Lens)> optics,
        IMountClock? clock = null,
        TaskScheduler? scheduler = null)
    {
        this.measureStar = measureStar ?? throw new ArgumentNullException(nameof(measureStar));
        this.optics = optics ?? throw new ArgumentNullException(nameof(optics));
        this.calibration = calibration;
        this.clock = clock ?? new SystemMountClock();
        this.scheduler = scheduler ?? new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler;
        ResetGears();
        RefreshCalibrationStateCore();
    }

    /// <summary>Called on the scheduler when <see cref="State"/>, <see cref="Calibration"/> or <see cref="Log"/> changes.
    /// A handler that throws is ignored (it must not break the coordinator).</summary>
    public event Action? OnChange;

    /// <summary>The mount state shown in the UI (an immutable snapshot).</summary>
    public MountState State => state;

    /// <summary>The calibration in use, or null.</summary>
    public MountCalibration? Calibration => calibration;

    /// <summary>The newest 200 log lines, oldest first (a read-only snapshot).</summary>
    public IReadOnlyList<MountLogEntry> Log => log;

    /// <summary>The tuning values; read when used, so a change applies to the next use.</summary>
    /// <exception cref="ArgumentNullException">When set to null.</exception>
    public TuningOptions Tuning
    {
        get => tuning;
        set => tuning = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>
    /// Whether calibrating measures the backlash (the slack in the gears) and the app's own moves make up for it when
    /// an axis reverses; read when used. Changes nothing until the mount has been calibrated with this on.
    /// </summary>
    public bool CompensatesBacklash
    {
        get => compensatesBacklash;
        set => compensatesBacklash = value;
    }

    /// <summary>Calibration or recentering is running (set as soon as it is asked for).</summary>
    public bool IsAutomating => activity is not null;

    /// <summary>True when a recenter can start now and has a chance: connected, calibrated, tracking (unless it should not) and idle.</summary>
    public bool CanRecenter
    {
        get
        {
            MountState s = state;
            return s.Connection.IsConnected && s.IsCalibrated && !s.IsTrackingLost && s.Activity.Kind == MountActivityKind.Idle
                && s.Stopping == MountStopping.None;
        }
    }

    /// <summary>The serial context all state is touched on (for tests and the app).</summary>
    internal TaskScheduler Scheduler => scheduler;

    #endregion

    #region Connection

    /// <summary>
    /// Disconnects any current controller, then connects to <paramref name="controller"/>. Afterwards the state is
    /// <c>Connected</c> or <c>Failed</c> (with the error text); a failed controller is disconnected. When two
    /// connects (or a connect and a disconnect) overlap, the later call wins and the earlier one gives way.
    /// </summary>
    /// <param name="controller">The mount.</param>
    /// <param name="simulated">Shown in <see cref="MountState.IsSimulated"/> (the simulated mount drives the simulated star).</param>
    /// <param name="stopTracking">Day mode: turn the mount's tracking off after connecting (and after every reconnect).</param>
    /// <returns>A task that completes when connected or failed; it never faults.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="controller"/> is null (thrown at once).</exception>
    public Task ConnectAsync(IMountController controller, bool simulated, bool stopTracking)
    {
        ArgumentNullException.ThrowIfNull(controller);
        return OnScheduler(() => ConnectCoreAsync(controller, simulated, stopTracking));
    }

    /// <summary>Stops the automation and both axes, then disconnects. Harmless when not connected.</summary>
    /// <returns>True when nothing is left moving; false when a motor may still run because no stop was confirmed. It never faults.</returns>
    public Task<bool> DisconnectAsync() => OnScheduler(async () =>
    {
        session++;
        jogEpoch++;
        await TearDownAsync();
        return stopsOwed.Count == 0;
    });

    /// <summary>
    /// Follows the observing mode: day mode (fixed artificial star) turns the mount's tracking off, night mode turns
    /// sidereal tracking on. The wish is kept and redone after a reconnect.
    /// </summary>
    /// <param name="enabled">False for day mode, true for night mode.</param>
    /// <returns>A task that completes when done; it never faults.</returns>
    public Task SetTrackingAsync(bool enabled) => OnScheduler(() => SetTrackingCoreAsync(enabled));

    /// <summary>
    /// Chooses pulse guiding for a mount whose driver cannot move its axes at the speed needed. The wish is kept for later
    /// connections; it changes nothing for a mount that does not need it or cannot pulse guide. Stops what is running.
    /// </summary>
    /// <param name="enabled">Whether to pulse guide.</param>
    /// <returns>A task that completes when applied; it faults only when the optics delegate throws.</returns>
    public Task SetPulseGuiding(bool enabled) => OnScheduler(async () =>
    {
        if (enabled == wantsPulseGuiding) return;
        wantsPulseGuiding = enabled;
        if (controller is not { } c || !state.Connection.IsConnected) return;
        await StopCore();
        if (ReferenceEquals(controller, c) && state.Connection.IsConnected) ChooseMoveMethod(c);
    });

    /// <summary>Reads the axis positions into the log (protocol check).</summary>
    /// <returns>A task that completes when the line is logged; it never faults.</returns>
    public Task ProbeAsync() => OnScheduler(ProbeCoreAsync);

    /// <summary>The connect, on the scheduler.</summary>
    /// <param name="c">The controller.</param>
    /// <param name="simulated">Whether it is the simulated mount.</param>
    /// <param name="stopTracking">Day mode.</param>
    /// <returns>A task that never faults.</returns>
    private async Task ConnectCoreAsync(IMountController c, bool simulated, bool stopTracking)
    {
        int mine = ++session;
        jogEpoch++;
        await TearDownAsync();
        if (session != mine) return; // a newer connect or disconnect owns the coordinator now
        controller = c;
        Mutate(s => s with { IsSimulated = simulated });
        Mutate(s => s with { Connection = MountConnection.Connecting });
        Mutate(s => s with { Message = null });
        ConfirmPosition();
        wantsTrackingOff = stopTracking;
        reading = null;
        RefreshCalibrationStateCore(); // another mount says nothing about where this one points
        ResetGears(); // the hand control may have moved the mount
        // The streams live as long as this controller, across reconnections.
        var streams = new CancellationTokenSource();
        streamsCancel = streams;
        _ = ReadLogAsync(c, streams.Token);
        _ = ReadConnectionLostAsync(c, streams.Token);
        try
        {
            lostWhileConnecting = null;
            string description = await c.ConnectAsync(CancellationToken.None);
            if (!ReferenceEquals(controller, c) || session != mine) return;
            ChooseMoveMethod(c);
            Mutate(s => s with { Connection = MountConnection.Connected(description) });
            if (ReplayLostWhileConnecting(c)) return;
            if (IsStopOwed)
            {
                await SafeStopAllAsync(c); // left moving when the link was lost
                if (!ReferenceEquals(controller, c) || session != mine || !state.Connection.IsConnected) return;
            }
            await SetTrackingCoreAsync(!wantsTrackingOff);
            if (!ReferenceEquals(controller, c) || session != mine) return;
            await TryReadAsync(c);
            if (!ReferenceEquals(controller, c) || session != mine || !state.Connection.IsConnected) return;
            if (IsStopOwed) Mutate(s => s with { Message = MayBeMoving }, warnsOfMoving: true);
            StartHeartbeat(c);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (!ReferenceEquals(controller, c) || session != mine) return;
            Mutate(s => s with { Connection = MountConnection.Failed(e.Message) });
            ForgetReading();
            WarnIfLeftMoving();
            controller = null;
            StopConnectionTasks();
            // A connect can fail with the link still open: always disconnect.
            await SafeDisconnectAsync(c);
        }
    }

    /// <summary>
    /// Swift's <c>disconnect()</c> body, on the scheduler: cancels the automation, ends the jog, then stops and
    /// disconnects the controller. When there is none but an earlier disconnect is still finishing, waits for it.
    /// </summary>
    /// <returns>A task that never faults.</returns>
    private Task TearDownAsync()
    {
        stopsPending++; // so that the mount never looks stopped in between
        CancelActivity();
        EndJog();
        Mutate(s => s with { KeepCentered = false });
        IMountController? c = controller;
        if (c is null)
        {
            StopAnswered();
            return pendingTeardown ?? Task.CompletedTask;
        }
        controller = null;
        StopConnectionTasks();
        // Without a link no stop can be confirmed; whether one is needed was settled when it dropped.
        Task teardown = FinishTearDownAsync(c, linkWasUp: state.Connection.IsConnected);
        pendingTeardown = teardown;
        StopAnswered();
        return teardown;
    }

    /// <summary>Stops both axes (so no jog is left running), disconnects, then shows Disconnected unless a newer connect took over.</summary>
    /// <param name="c">The controller being let go.</param>
    /// <param name="linkWasUp">Whether it was connected, so that a stop should have been confirmed.</param>
    /// <returns>A task that never faults.</returns>
    private async Task FinishTearDownAsync(IMountController c, bool linkWasUp)
    {
        try
        {
            bool owed = IsStopOwed;
            if (!await SafeStopAllAsync(c) && !linkWasUp && !owed) stopsOwed.Remove(state.IsSimulated);
            await SafeDisconnectAsync(c);
            if (controller is not null) return; // a newer connect owns the state
            Mutate(s => s with { Connection = MountConnection.Disconnected });
            Mutate(s => s with { Activity = MountActivity.Idle });
            ForgetReading();
            WarnIfLeftMoving();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // Unreachable in practice; guard so that the teardown task never faults.
        }
    }

    /// <summary>Sees how the mount can be moved: by axis moves, or by guide pulses when the user chose them.</summary>
    /// <param name="c">The connected controller.</param>
    private void ChooseMoveMethod(IMountController c)
    {
        c.UsesPulseGuiding = false;
        bool movesAxes = MovesAxes(c), offers = !movesAxes && c.CanPulseGuide;
        c.UsesPulseGuiding = offers && wantsPulseGuiding;
        ResetGears();
        Mutate(s => s with { OffersPulseGuiding = offers, UsesPulseGuiding = c.UsesPulseGuiding, CanMoveAxes = movesAxes || MovesAxes(c) });
        RefreshCalibrationStateCore();
    }

    /// <summary>Whether a mount moves both axes at the speed the app calibrates with.</summary>
    /// <param name="c">The connected controller.</param>
    /// <returns>True when it does.</returns>
    private bool MovesAxes(IMountController c) => AllAxes.All(axis => c.Speed(axis, tuning.CalibrationRate) > 0);

    /// <summary>
    /// Asks the mount where it points and whether it tracks, and judges the calibration by the answer. Turns
    /// keep-centered off when the calibration no longer fits or the tracking has stopped.
    /// </summary>
    /// <param name="c">The controller.</param>
    /// <returns>A task.</returns>
    /// <exception cref="MountException">When the mount does not answer.</exception>
    private async Task ReadMountAsync(IMountController c)
    {
        MountReading now = await c.ReadAsync(CancellationToken.None);
        if (!ReferenceEquals(controller, c) || !state.Connection.IsConnected) return;
        reading = now;
        Mutate(s => s with { IsTrackingLost = !wantsTrackingOff && !now.IsTracking });
        RefreshCalibrationStateCore();
        if (state.KeepCentered && (state.IsTrackingLost || state.CalibrationProblem != MountCalibrationProblem.None)) SetKeepCenteredCore(false);
    }

    /// <summary>Reads the mount as <see cref="ReadMountAsync"/> does, after connecting. A failure is left to the heartbeat.</summary>
    /// <param name="c">The controller.</param>
    /// <returns>A task that never faults.</returns>
    private async Task TryReadAsync(IMountController c)
    {
        try { await ReadMountAsync(c); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // Recentering reads it again before it moves, and then reports the failure.
        }
    }

    /// <summary>Forgets what a mount said that is no longer connected.</summary>
    private void ForgetReading()
    {
        reading = null;
        Mutate(s => s with
        {
            IsTrackingLost = false, CanMoveAxes = true, OffersPulseGuiding = false, UsesPulseGuiding = false, WasLostWhileMoving = false,
        });
        RefreshCalibrationStateCore();
    }

    /// <summary>Cancels the stream readers, the heartbeat and the reconnect loop.</summary>
    private void StopConnectionTasks()
    {
        Cancel(ref streamsCancel);
        Cancel(ref heartbeatCancel);
        Cancel(ref reconnectCancel);
    }

    /// <summary>Appends every log line of the controller to <see cref="Log"/> until cancelled; never throws.</summary>
    /// <param name="c">The controller (its log stream is single-consumer: this is the one reader).</param>
    /// <param name="token">Cancelled at disconnect; a cancelled reader leaves the stream to the next one.</param>
    /// <returns>A task that never faults.</returns>
    private async Task ReadLogAsync(IMountController c, CancellationToken token)
    {
        try
        {
            IAsyncEnumerable<MountLogEntry>? stream = c.Log;
            if (stream is null) return;
            // An item already taken when the token is cancelled is still delivered, so none is lost.
            await foreach (MountLogEntry entry in stream.WithCancellation(token)) Append(entry);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // A broken or cancelled stream just ends the reader.
        }
    }

    /// <summary>Handles every connection-lost reason of the controller until cancelled; never throws.</summary>
    /// <param name="c">The controller (its stream is single-consumer: this is the one reader).</param>
    /// <param name="token">Cancelled at disconnect.</param>
    /// <returns>A task that never faults.</returns>
    private async Task ReadConnectionLostAsync(IMountController c, CancellationToken token)
    {
        try
        {
            IAsyncEnumerable<string>? stream = c.ConnectionLost;
            if (stream is null) return;
            // An item already taken when the token is cancelled is still handled; ConnectionLostCore ignores
            // it unless this controller is still connected.
            await foreach (string reason in stream.WithCancellation(token)) ConnectionLostCore(c, reason);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // A broken or cancelled stream just ends the reader.
        }
    }

    /// <summary>Swift's <c>setTracking(enabled:)</c>, on the scheduler.</summary>
    /// <param name="enabled">False for day mode.</param>
    /// <returns>A task that never faults.</returns>
    private async Task SetTrackingCoreAsync(bool enabled)
    {
        wantsTrackingOff = !enabled;
        IMountController? c = controller;
        if (c is null || !state.Connection.IsConnected) return;
        try
        {
            await c.SetTrackingAsync(enabled, CancellationToken.None);
            Mutate(s => s with { IsTrackingLost = false, Message = !enabled ? Texts.Get("TrackingOff") : showsTrackingOff ? null : s.Message });
            showsTrackingOff = !enabled;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Mutate(s => s with { Message = enabled ? Texts.Format("TrackingOnFailed", e.Message) : Texts.Format("TrackingOffFailed", e.Message) });
        }
    }

    /// <summary>Swift's <c>probe()</c>, on the scheduler.</summary>
    /// <returns>A task that never faults.</returns>
    private async Task ProbeCoreAsync()
    {
        IMountController? c = controller;
        if (c is null) return;
        try
        {
            IReadOnlyDictionary<MountAxis, double> p = await c.PositionsAsync(CancellationToken.None);
            // Swift sorts by raw value, the strings "altitude" and "azimuth": altitude comes first.
            string text = string.Join(Texts.Get("ListSeparator"), p.Keys
                .OrderBy(RawValue, StringComparer.Ordinal)
                .Select(k => Texts.Format("LogAxisPosition", k.ShortName(), p[k] * 360)));
            // Quirk kept: the id taken here is replaced by Append, which takes another.
            Append(new MountLogEntry(NextLogId(), MountLogEntry.LineKind.Info, text.Length == 0 ? Texts.Get("LogNoPosition") : Texts.Format("LogPosition", text)));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Append(new MountLogEntry(NextLogId(), MountLogEntry.LineKind.Error, e.Message));
        }
    }

    /// <summary>Swift's raw value of an axis.</summary>
    /// <param name="axis">The axis.</param>
    /// <returns>"azimuth" or "altitude".</returns>
    private static string RawValue(MountAxis axis) => axis == MountAxis.Azimuth ? "azimuth" : "altitude";

    #endregion

    #region Reconnection

    /// <summary>
    /// Pings and reads the mount while idle; repeated failures count as a lost connection, and a mount that was pointed
    /// elsewhere loses its calibration. Replaces any running heartbeat.
    /// </summary>
    /// <param name="c">The connected controller.</param>
    private void StartHeartbeat(IMountController c)
    {
        Cancel(ref heartbeatCancel);
        TuningOptions t = tuning;
        if (t.Heartbeat is not double interval) return;
        var cancel = new CancellationTokenSource();
        heartbeatCancel = cancel;
        _ = HeartbeatLoopAsync(c, interval, t.MissedHeartbeats, cancel.Token);
    }

    /// <summary>The heartbeat loop; never throws.</summary>
    /// <param name="c">The controller.</param>
    /// <param name="interval">Seconds between pings.</param>
    /// <param name="missedLimit">Missed pings in a row that count as a lost connection.</param>
    /// <param name="token">Cancels the loop.</param>
    /// <returns>A task that never faults.</returns>
    private async Task HeartbeatLoopAsync(IMountController c, double interval, int missedLimit, CancellationToken token)
    {
        try
        {
            int missed = 0;
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await clock.SleepAsync(interval, token);
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    // Swift's try?: a cancelled sleep is noticed just below.
                }
                if (token.IsCancellationRequested || !ReferenceEquals(controller, c) || !state.Connection.IsConnected) return;
                if (state.Activity.Kind != MountActivityKind.Idle)
                {
                    missed = 0; // commands are flowing
                    continue;
                }
                try
                {
                    await c.PingAsync(CancellationToken.None);
                    if (state.Activity.Kind == MountActivityKind.Idle) await ReadMountAsync(c);
                    missed = 0;
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    if (token.IsCancellationRequested) return; // deviation: a cancelled heartbeat never declares a loss
                    missed++;
                    if (missed >= missedLimit)
                    {
                        ConnectionLostCore(c, Texts.Get("MountStoppedAnswering"));
                        return;
                    }
                }
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // A background task must not throw out.
        }
    }

    /// <summary>
    /// The connection dropped by itself: forgets the automation and the jog (the link is down, so no stop is sent),
    /// shows Reconnecting and starts a reconnect task for this drop. Ignored unless it comes from the current controller;
    /// while that controller is still connecting it is kept and replayed once the connect succeeds.
    /// </summary>
    /// <param name="c">The controller that dropped.</param>
    /// <param name="reason">Why, shown in the state and the log.</param>
    private void ConnectionLostCore(IMountController c, string reason)
    {
        if (!ReferenceEquals(controller, c)) return;
        if (state.Connection.Kind is MountConnectionKind.Connecting or MountConnectionKind.Reconnecting)
        {
            lostWhileConnecting = reason; // the connect in progress replays it when it succeeds
            return;
        }
        if (!state.Connection.IsConnected) return;
        bool keepCentered = state.KeepCentered;
        if (state.Activity.Kind != MountActivityKind.Idle || stopsPending > 0) stopsOwed.Add(state.IsSimulated);
        Mutate(s => s with { WasLostWhileMoving = IsStopOwed });
        CancelActivity();
        Cancel(ref jogWatchdogCancel);
        jogMove = null;
        jogEpoch++; // jog moves still queued behind a slow command are not sent over the new link
        ResetGears();
        Mutate(s => s with { Activity = MountActivity.Idle });
        Mutate(s => s with { KeepCentered = false });
        Cancel(ref heartbeatCancel);
        Mutate(s => s with { Connection = MountConnection.Reconnecting(reason) });
        Append(new MountLogEntry(0, MountLogEntry.LineKind.Error, Texts.Format("LogReconnecting", reason)));
        reconnectGeneration++;
        int generation = reconnectGeneration;
        Cancel(ref reconnectCancel); // an older reconnect would stop at its generation check anyway
        var cancel = new CancellationTokenSource();
        reconnectCancel = cancel;
        _ = ReconnectLoopAsync(c, reason, keepCentered, generation, cancel.Token);
    }

    /// <summary>
    /// Handles a ConnectionLost that came while <paramref name="c"/> was still connecting, now that the state shows
    /// Connected; deviation from Swift, which drops such an event.
    /// </summary>
    /// <param name="c">The controller that just connected.</param>
    /// <returns>True when a drop was replayed (a reconnect task now owns the state); false when there was none.</returns>
    private bool ReplayLostWhileConnecting(IMountController c)
    {
        if (lostWhileConnecting is not string reason) return false;
        lostWhileConnecting = null;
        ConnectionLostCore(c, reason);
        return true;
    }

    /// <summary>Retries the connection with backoff until it works, a newer event takes over, or time runs out; never throws.</summary>
    /// <param name="c">The controller.</param>
    /// <param name="reason">Why the connection dropped.</param>
    /// <param name="keepCentered">Whether keep-centered was on at the drop (restored when still calibrated).</param>
    /// <param name="generation">The drop this task handles.</param>
    /// <param name="token">Cancels the task (disconnect, newer connect, newer drop, giving up).</param>
    /// <returns>A task that never faults.</returns>
    private async Task ReconnectLoopAsync(IMountController c, string reason, bool keepCentered, int generation, CancellationToken token)
    {
        try
        {
            double start = clock.Now;
            int attempt = 0;
            while (!token.IsCancellationRequested)
            {
                TuningOptions t = tuning;
                IReadOnlyList<double> delays = t.ReconnectDelays;
                double delay = delays.Count == 0 ? 2 : delays[Math.Min(attempt, delays.Count - 1)];
                attempt++;
                try
                {
                    await clock.SleepAsync(delay, token);
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    return;
                }
                if (!Owns(c, token)) return;
                await SafeDisconnectAsync(c); // clean slate before trying again
                if (!Owns(c, token)) return; // deviation: never connect a controller the user let go meanwhile
                try
                {
                    lostWhileConnecting = null;
                    string description = await c.ConnectAsync(CancellationToken.None);
                    if (!Owns(c, token)) return;
                    ChooseMoveMethod(c);
                    Mutate(s => s with { Connection = MountConnection.Connected(description) });
                    Append(new MountLogEntry(0, MountLogEntry.LineKind.Info, attempt == 1 ? Texts.Get("LogReconnectedOne") : Texts.Format("LogReconnected", attempt)));
                    if (ReplayLostWhileConnecting(c)) return; // that drop starts its own reconnect task
                    // The link can drop again during these awaits; a newer drop then owns the state and its
                    // own reconnect task, so this one stops.
                    await SafeStopAllAsync(c); // nothing should be moving after a drop
                    if (!IsCurrent(generation, c, token)) return;
                    await SetTrackingCoreAsync(!wantsTrackingOff);
                    if (!IsCurrent(generation, c, token)) return;
                    await TryReadAsync(c);
                    if (!IsCurrent(generation, c, token)) return;
                    Mutate(s => s with { KeepCentered = keepCentered && s.IsCalibrated && !s.IsTrackingLost && !s.IsAutoRecenterStopped });
                    Mutate(s => s with { Message = IsStopOwed ? MayBeMoving : Texts.Get("MountReconnected") }, warnsOfMoving: IsStopOwed);
                    reconnectCancel = null;
                    StartHeartbeat(c);
                    return;
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    if (!Owns(c, token)) return;
                    if (clock.Now - start >= t.ReconnectFor)
                    {
                        Mutate(s => s with { Connection = MountConnection.Failed(Texts.Format("MountReconnectFailed", reason)) });
                        ForgetReading();
                        WarnIfLeftMoving();
                        controller = null;
                        StopConnectionTasks();
                        await SafeDisconnectAsync(c); // deviation: the failed connect may have left the driver connected
                        return;
                    }
                    Mutate(s => s with { Connection = MountConnection.Reconnecting(Texts.Format("MountReconnectAttempt", reason, attempt + 1)) });
                }
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // A background task must not throw out.
        }
    }

    /// <summary>Whether a reconnect task may still act: its controller is current and it was not cancelled.</summary>
    /// <param name="c">The controller it reconnects.</param>
    /// <param name="token">Its cancellation token.</param>
    /// <returns>True while the task owns the reconnection.</returns>
    private bool Owns(IMountController c, CancellationToken token) => ReferenceEquals(controller, c) && !token.IsCancellationRequested;

    /// <summary>Whether a reconnect task started for drop <paramref name="generation"/> may still change the state.</summary>
    /// <param name="generation">The drop the task is handling.</param>
    /// <param name="c">The controller it reconnected.</param>
    /// <param name="token">Its cancellation token.</param>
    /// <returns>True while that drop is the latest, the controller current and the link up.</returns>
    private bool IsCurrent(int generation, IMountController c, CancellationToken token) =>
        generation == reconnectGeneration && ReferenceEquals(controller, c) && state.Connection.IsConnected && !token.IsCancellationRequested;

    #endregion

    #region Stop

    /// <summary>
    /// The user's stop: cancels any automation, stops both axes and keeps the app from recentering by itself until
    /// <see cref="AllowAutoRecenter"/> or <see cref="SetKeepCentered"/>.
    /// </summary>
    /// <returns>A task that completes when the stop-all was attempted; it never faults.</returns>
    public Task Stop() => OnScheduler(() =>
    {
        Task stop = StopCore();
        if (controller is not null) StopAutoRecenter(Texts.Get("StoppedByUser"));
        return stop;
    });

    /// <summary>Cancels any automation and stops both axes, for a reason of the app's own. The app may still recenter by itself afterwards.</summary>
    /// <returns>A task that completes when the stop-all was attempted; it never faults.</returns>
    public Task StopMoving() => OnScheduler(StopCore);

    /// <summary>Swift's <c>stop()</c>, on the scheduler.</summary>
    /// <returns>The stop-all, already sent (callers need not await it); never faults.</returns>
    private Task StopCore()
    {
        stopsPending++; // so that the mount never looks stopped in between
        jogEpoch++; // arrow moves still queued behind a slow command are not sent
        CancelActivity();
        EndJog();
        IMountController? c = controller;
        Task stop = c is null ? Task.CompletedTask : SafeStopAllAsync(c);
        StopAnswered();
        return stop;
    }

    /// <summary>A stop command has been answered, well or not: shows what that means for the mount.</summary>
    private void StopAnswered()
    {
        stopsPending--;
        Mutate(s => s);
    }

    /// <summary>
    /// The mount did not confirm a stop: says so, and repeats the stop until it is confirmed. Ends with the link too; the
    /// next connection then sends the stop that is owed.
    /// </summary>
    /// <param name="c">The controller.</param>
    /// <returns>A task that never faults.</returns>
    private async Task RepeatStopAsync(IMountController c)
    {
        if (ReferenceEquals(repeatsStopOf, c) || !MayRepeat()) return;
        repeatsStopOf = c;
        try
        {
            jogEpoch++; // nothing that still waits may move the mount now
            EndJog();
            Mutate(s => s with { Message = MayBeMoving }, warnsOfMoving: true);
            while (MayRepeat())
            {
                await clock.SleepAsync(tuning.StopRetry, CancellationToken.None);
                if (MayRepeat()) await SafeStopAllAsync(c);
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // A background task must not throw out.
        }
        finally { if (ReferenceEquals(repeatsStopOf, c)) repeatsStopOf = null; }

        bool MayRepeat() => ReferenceEquals(controller, c) && state.Connection.IsConnected && IsStopOwed;
    }

    /// <summary>Keeps the app from recentering by itself until the user allows it again.</summary>
    /// <param name="reason">Why, as a whole sentence for the user.</param>
    private void StopAutoRecenter(string reason)
    {
        driftSince = null;
        lostSince = null;
        Mutate(s => s with { KeepCentered = false, IsAutoRecenterStopped = true, StopReason = reason });
    }

    /// <summary>The user takes the place where the mount points for the right one; the largest distance counts from here.</summary>
    private void ConfirmPosition()
    {
        travelled = Point2.Zero;
        if (openMove is { } move) openMove = (Point2.Zero, move.Speed, clock.Now);
        Mutate(s => s with { StopReason = null });
    }

    /// <summary>
    /// A stop has been confirmed: when it ended a move of the app earlier or later than planned, counts that move for as long
    /// as it lasted.
    /// </summary>
    private void CountOpenMove()
    {
        if (openMove is not { } move) return;
        openMove = null;
        travelled = move.From + move.Speed * (clock.Now - move.Since);
    }

    /// <summary>
    /// The PC goes to sleep (Swift's twin is <c>prepareForSleep</c>, which can hold up the Mac's sleep and so also
    /// blocks new movements until it wakes): stops whatever moves the mount and turns Keep
    /// Centered off. A mount that isn't moving is left alone, because the hand control may be slewing it. Call it on the
    /// scheduler's thread: the stop has been handed to the controller when it returns, and that thread may then wait for
    /// the result.
    /// </summary>
    /// <returns>Whether the stop was confirmed; true when there was nothing to stop.</returns>
    public Task<bool> StopForSleep()
    {
        bool wasCentering = state.KeepCentered, simulated = state.IsSimulated;
        bool moves = state.Activity.Kind != MountActivityKind.Idle || jogCommands is { IsCompleted: false } || automationMotion is { IsCompleted: false };
        SetKeepCenteredCore(false);
        if (controller is not { } c || !moves)
        {
            if (wasCentering) Mutate(s => s with { Message = Texts.Get("SleptCenteringOff") });
            return Task.FromResult(true);
        }
        stopsOwed.Add(simulated); // until it is confirmed
        jogEpoch++;
        CancelActivity();
        EndJog();
        Mutate(s => s with { Message = MayBeMoving }, warnsOfMoving: true);
        Task<bool> stop;
        try { stop = c.StopAllAsync(); }
        catch (Exception e) when (e is not OutOfMemoryException) { stop = Task.FromResult(false); }
        StopAutoRecenter(Texts.Get("SleptStopped"));
        _ = ConfirmAsync();
        return stop;

        // Waits for the stop. Notes that none is owed any more, or repeats it when it was not confirmed. Never throws, except when memory runs out.
        async Task ConfirmAsync()
        {
            bool confirmed = false;
            try { confirmed = await stop.ConfigureAwait(false); }
            catch (Exception e) when (e is not OutOfMemoryException) { } // as good as not confirmed
            if (!confirmed)
            {
                await OnScheduler(() => RepeatStopAsync(c)).ConfigureAwait(false);
                return;
            }
            await OnScheduler(() =>
            {
                stopsOwed.Remove(simulated);
                CountOpenMove();
                Mutate(s => s);
                // Null: the cancelled automation's own stop was confirmed first.
                if (state.Message is null || showsMovingWarning)
                    Mutate(s => s with { Message = wasCentering ? Texts.Get("SleptStoppedCenteringOff") : Texts.Get("SleptStopped") });
            }).ConfigureAwait(false);
        }
    }

    /// <summary>Cancels the automation and invalidates it (its id moves on); the activity goes idle unless jogging.</summary>
    private void CancelActivity()
    {
        Cancel(ref activityCancel);
        activity = null;
        activityId++;
        if (state.Activity.Kind != MountActivityKind.Jogging) Mutate(s => s with { Activity = MountActivity.Idle });
    }

    #endregion

    #region Jog

    /// <summary>Sets the jog rate (clamped to 1 to 9) and applies it to a running jog.</summary>
    /// <param name="rate">The rate; values outside 1 to 9 are clamped.</param>
    /// <returns>A task that completes when applied; it never faults.</returns>
    public Task SetJogRate(int rate) => OnScheduler(() =>
    {
        Mutate(s => s with { JogRate = Math.Clamp(rate, SlewRate.Min, SlewRate.Max) });
        if (jogMove is { } move) Send(move.Axis, move.Direction, state.JogRate);
    });

    /// <summary>
    /// Starts (or keeps alive) a jog; null stops. Callers repeat the call every ~0.25 s while held: a jog stops by
    /// itself after <see cref="TuningOptions.JogTimeout"/> without a refresh. Does nothing unless connected.
    /// </summary>
    /// <param name="direction">The screen direction, or null to stop.</param>
    /// <returns>A task that completes when applied; it never faults.</returns>
    public Task Jog(JogDirection? direction) => OnScheduler(() => JogCore(direction));

    /// <summary>Screen direction to axis move: the learned mapping when calibrated, else azimuth = left/right.</summary>
    /// <param name="direction">The screen direction.</param>
    /// <returns>The axis and the direction along it.</returns>
    public (MountAxis Axis, MoveDirection Direction) AxisMove(JogDirection direction)
    {
        MountCalibration? c = calibration;
        if (c is not null && c.IsUsable && state.CalibrationProblem == MountCalibrationProblem.None) return c.AxisMove(direction.Vector());
        return direction.RawAxisMove();
    }

    /// <summary>Swift's <c>jog(_:)</c>, on the scheduler.</summary>
    /// <param name="direction">The screen direction, or null to stop.</param>
    private void JogCore(JogDirection? direction)
    {
        if (controller is null || !state.Connection.IsConnected) return;
        if (direction is not JogDirection d)
        {
            EndJog();
            return;
        }
        if (IsStopOwed)
        {
            Mutate(s => s with { Message = MayBeMoving }, warnsOfMoving: true);
            return; // the repeated stop would end the move, and it must not start again after it
        }
        if (activity is not null) CancelActivity(); // manual control overrides automation
        ConfirmPosition();
        var move = AxisMove(d);
        jogDeadline = clock.Now + tuning.JogTimeout;
        if (jogMove is { } current && current == move) return;
        if (jogMove is { } old && old.Axis != move.Axis) Send(old.Axis, null, 0);
        jogMove = move;
        Mutate(s => s with { Activity = MountActivity.Jogging });
        Send(move.Axis, move.Direction, state.JogRate);
        if (jogWatchdogCancel is null)
        {
            var cancel = new CancellationTokenSource();
            jogWatchdogCancel = cancel;
            _ = JogWatchdogAsync(cancel.Token);
        }
    }

    /// <summary>The dead-man timer: ends the jog once the deadline passes without a refresh; never throws.</summary>
    /// <param name="token">Cancelled when the jog ends.</param>
    /// <returns>A task that never faults.</returns>
    private async Task JogWatchdogAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await clock.SleepAsync(JogWatchdogInterval, token);
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    // Swift's try?: a cancelled sleep is noticed just below.
                }
                if (token.IsCancellationRequested) return;
                if (clock.Now > jogDeadline)
                {
                    EndJog();
                    return;
                }
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // A background task must not throw out.
        }
    }

    /// <summary>Ends the jog: cancels the watchdog and sends a stop for the jogging axis.</summary>
    private void EndJog()
    {
        Cancel(ref jogWatchdogCancel);
        if (jogMove is not { } move) return;
        jogMove = null;
        Send(move.Axis, null, 0);
        if (state.Activity.Kind == MountActivityKind.Jogging) Mutate(s => s with { Activity = MountActivity.Idle });
    }

    /// <summary>Sends move/stop commands in order without blocking the caller.</summary>
    /// <param name="axis">The axis.</param>
    /// <param name="direction">The direction, or null to stop.</param>
    /// <param name="rate">The rate; 0 stops.</param>
    private void Send(MountAxis axis, MoveDirection? direction, int rate)
    {
        IMountController? c = controller;
        if (c is null) return;
        if (direction is null) stopsPending++;
        jogCommands = SendAfterAsync(jogCommands, c, axis, direction, rate, jogEpoch);
    }

    /// <summary>One chained jog command: waits for the previous one, then moves or stops. Never throws.</summary>
    /// <param name="previous">The previous command, or null.</param>
    /// <param name="c">The controller.</param>
    /// <param name="axis">The axis.</param>
    /// <param name="direction">The direction, or null to stop.</param>
    /// <param name="rate">The rate; 0 stops.</param>
    /// <param name="sentIn">The jog epoch the command was sent in.</param>
    /// <returns>A task that never faults.</returns>
    private async Task SendAfterAsync(Task? previous, IMountController c, MountAxis axis, MoveDirection? direction, int rate, int sentIn)
    {
        try
        {
            if (previous is not null) await previous;
            // An automation that the arrow interrupted sends its last stop first, or that stop would end this move.
            if (automationMotion is { } motion) await motion;
            // The same goes for a stop of both axes that the mount is still working on.
            if (direction is not null && lastStop is { } stop) await stop;
            try
            {
                if (direction is MoveDirection d && rate > 0)
                {
                    if (jogEpoch != sentIn) return; // deviation: no move after a Stop, a drop, a disconnect or a newer connect
                    await c.MoveAsync(axis, d, rate, CancellationToken.None);
                    NoteDrive(axis, d, rate);
                }
                else
                {
                    await c.StopAsync(axis, CancellationToken.None);
                    NoteDrive(axis, null);
                }
            }
            catch (OperationCanceledException) when (direction is not null)
            {
                ResetGears(); // a stop overtook the move, so there is nothing to report
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                ResetGears();
                if (!ReferenceEquals(controller, c)) return; // letting the mount go stops both axes itself
                Mutate(s => s with { Message = e.Message });
                if (direction is null) await SafeStopAllAsync(c); // a stop must not be lost
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // A background task must not throw out.
        }
        finally { if (direction is null) StopAnswered(); }
    }

    #endregion

    #region Calibration state

    /// <summary>
    /// The user lets the app recenter by itself again after a stop, and so confirms where the mount points now. The caller
    /// decides when that happens, by <see cref="Observe"/> or <see cref="RecenterByItself"/>.
    /// </summary>
    /// <returns>A task that completes when applied; it never faults.</returns>
    public Task AllowAutoRecenter() => OnScheduler(AllowAutoRecenterCore);

    /// <summary>
    /// Turns keep-centered on or off (the recentering itself is driven by the automation half). Turning it on also does
    /// what <see cref="AllowAutoRecenter"/> does.
    /// </summary>
    /// <param name="enabled">Whether to keep the star centered.</param>
    /// <returns>A task that completes when applied; it never faults.</returns>
    public Task SetKeepCentered(bool enabled) => OnScheduler(() => SetKeepCenteredCore(enabled));

    /// <summary>The camera image was turned or mirrored: keep the calibration, transformed the same way.</summary>
    /// <param name="t">The transform; the identity changes nothing.</param>
    /// <returns>A task that completes when applied; it faults only when the optics delegate throws.</returns>
    public Task TransformCalibration(VectorTransform t) => OnScheduler(() =>
    {
        MountCalibration? c = calibration;
        if (t == VectorTransform.Identity || c is null) return;
        calibration = c.Transformed(t);
        RefreshCalibrationStateCore();
        RaiseChange();
    });

    /// <summary>Another telescope profile was chosen: stop what is running and use its calibration.</summary>
    /// <param name="newCalibration">The profile's calibration, or null.</param>
    /// <returns>A task that completes when applied; it faults only when the optics delegate throws.</returns>
    public Task SetCalibration(MountCalibration? newCalibration) => OnScheduler(() =>
    {
        _ = StopCore();
        SetKeepCenteredCore(false);
        calibration = newCalibration;
        ResetGears();
        RefreshCalibrationStateCore();
        RaiseChange();
    });

    /// <summary>Forgets the calibration.</summary>
    /// <returns>A task that completes when applied; it faults only when the optics delegate throws.</returns>
    public Task ClearCalibration() => OnScheduler(() =>
    {
        calibration = null;
        ResetGears();
        RefreshCalibrationStateCore();
        RaiseChange();
    });

    /// <summary>Call when the zoom or lens changes.</summary>
    /// <returns>A task that completes when applied; it faults only when the optics delegate throws.</returns>
    public Task RefreshCalibrationState() => OnScheduler(RefreshCalibrationStateCore);

    /// <summary><see cref="AllowAutoRecenter"/>, on the scheduler.</summary>
    private void AllowAutoRecenterCore()
    {
        ConfirmPosition();
        Mutate(s => s with { IsAutoRecenterStopped = false });
    }

    /// <summary>Swift's <c>setKeepCentered(_:)</c>, on the scheduler.</summary>
    /// <param name="enabled">Whether to keep the star centered.</param>
    private void SetKeepCenteredCore(bool enabled)
    {
        if (enabled) AllowAutoRecenterCore();
        Mutate(s => s with { KeepCentered = enabled });
        driftSince = null;
        if (enabled && !state.IsCalibrated)
            Mutate(s => s with { Message = Texts.Get("MountCalibrateFirst") });
    }

    /// <summary>
    /// Swift's <c>refreshCalibrationState()</c>: calibrated when usable, valid for the current lens, and fitting the mount
    /// as it last described itself.
    /// </summary>
    private void RefreshCalibrationStateCore()
    {
        (double zoom, CameraLens lens) = optics();
        MountCalibration? c = calibration;
        MountCalibrationProblem problem = c is null || reading is null ? MountCalibrationProblem.None
            : c.ProblemAt(reading.Pointing, state.UsesPulseGuiding);
        bool calibrated = c is not null && c.IsUsable && c.ScaledResponses(zoom, lens) is not null && problem == MountCalibrationProblem.None;
        Mutate(s => s with { IsCalibrated = calibrated, CalibrationProblem = problem });
    }

    #endregion

    #region Helpers

    /// <summary>Runs a synchronous body on the scheduler.</summary>
    /// <param name="body">The body.</param>
    /// <returns>A task that completes after the body ran (faulted if it threw).</returns>
    private Task OnScheduler(Action body) =>
        Task.Factory.StartNew(body, CancellationToken.None, TaskCreationOptions.DenyChildAttach, scheduler);

    /// <summary>Starts an asynchronous body on the scheduler; its continuations stay there.</summary>
    /// <param name="body">The body.</param>
    /// <returns>A task that completes when the body's task does.</returns>
    private Task OnScheduler(Func<Task> body) =>
        Task.Factory.StartNew(body, CancellationToken.None, TaskCreationOptions.DenyChildAttach, scheduler).Unwrap();

    /// <summary>Starts an asynchronous body with a result on the scheduler; its continuations stay there.</summary>
    /// <typeparam name="T">The result type.</typeparam>
    /// <param name="body">The body.</param>
    /// <returns>The body's result.</returns>
    private Task<T> OnScheduler<T>(Func<Task<T>> body) =>
        Task.Factory.StartNew(body, CancellationToken.None, TaskCreationOptions.DenyChildAttach, scheduler).Unwrap();

    /// <summary>
    /// The guarded state mutation (Swift's <c>didSet</c>): replaces the state and raises <see cref="OnChange"/>
    /// when it changed. Call on the scheduler only.
    /// </summary>
    /// <param name="change">Makes the new state from the current one.</param>
    /// <param name="warnsOfMoving">Whether the new message warns that the mount may still be moving.</param>
    private void Mutate(Func<MountState, MountState> change, bool warnsOfMoving = false)
    {
        MountState old = state;
        MountState next = change(old);
        next = next with { Stopping = StoppingIn(next) };
        if (warnsOfMoving || next.Message != old.Message) showsMovingWarning = warnsOfMoving;
        if (next.Message != old.Message) showsTrackingOff = false;
        if (next == old) return;
        state = next;
        RaiseChange();
    }

    /// <summary>Whether a stop is still to be confirmed. Once the app has let the mount go, only a stop still on its way counts.</summary>
    /// <param name="s">The state.</param>
    /// <returns>How far the stop has come.</returns>
    private MountStopping StoppingIn(MountState s) =>
        stopsOwed.Contains(s.IsSimulated) && s.Connection.Kind is not (MountConnectionKind.Disconnected or MountConnectionKind.Failed) ? MountStopping.NotConfirmed
        : stopsPending > 0 ? MountStopping.Asked : MountStopping.None;

    /// <summary>Raises <see cref="OnChange"/>; a throwing handler is ignored so that it cannot break the coordinator.</summary>
    private void RaiseChange()
    {
        Action? handler = OnChange;
        if (handler is null) return;
        try
        {
            handler();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // Swift's onChange cannot throw; a handler bug must not stop a connect, a stop or a reconnect.
        }
    }

    /// <summary>Appends a line to the log with the next id, keeping the newest <see cref="LogLimit"/>.</summary>
    /// <param name="entry">The line; its id is replaced.</param>
    private void Append(MountLogEntry entry)
    {
        MountLogEntry e = entry with { Id = NextLogId() };
        IReadOnlyList<MountLogEntry> old = log;
        int keep = Math.Min(old.Count, LogLimit - 1);
        var next = new MountLogEntry[keep + 1];
        for (int i = 0; i < keep; i++) next[i] = old[old.Count - keep + i];
        next[keep] = e;
        log = Array.AsReadOnly(next);
        RaiseChange();
    }

    /// <summary>The next log id.</summary>
    /// <returns>An id one more than the last.</returns>
    private int NextLogId() => ++logCounter;

    /// <summary>Cancels a task's token source and forgets it (not disposed: a loop may still look at its token).</summary>
    /// <param name="cancel">The source; set to null.</param>
    private static void Cancel(ref CancellationTokenSource? cancel)
    {
        cancel?.Cancel();
        cancel = null;
    }

    /// <summary>
    /// Stop-all that never throws, even when the controller breaks its contract. When it is not confirmed,
    /// <see cref="RepeatStopAsync"/> goes on with it. Later moves wait for it.
    /// </summary>
    /// <param name="c">The controller.</param>
    /// <returns>True when both stops were confirmed; a task that never faults.</returns>
    private Task<bool> SafeStopAllAsync(IMountController c)
    {
        Task<bool> stop = SendStopAllAsync(c);
        lastStop = stop;
        return stop;
    }

    /// <summary>The body of <see cref="SafeStopAllAsync"/>.</summary>
    /// <param name="c">The controller.</param>
    /// <returns>True when both stops were confirmed; a task that never faults.</returns>
    private async Task<bool> SendStopAllAsync(IMountController c)
    {
        bool stopped = false, simulated = state.IsSimulated;
        stopsPending++;
        Mutate(s => s);
        try
        {
            stopped = await c.StopAllAsync();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // Best effort, as the contract says.
        }
        if (controller is not null && !ReferenceEquals(controller, c))
        {
            StopAnswered(); // too late: letting that mount go settled its stop, and this says nothing about the one in use
            return stopped;
        }
        if (!stopped)
        {
            stopsOwed.Add(simulated);
            StopAnswered();
            _ = RepeatStopAsync(c);
            return false;
        }
        stopsOwed.Remove(simulated);
        CountOpenMove();
        StopAnswered();
        Mutate(s => s with { WasLostWhileMoving = false });
        if (showsMovingWarning) Mutate(s => s with { Message = null });
        return true;
    }

    /// <summary>Whether the mount in use, or used last, may still be moving.</summary>
    private bool IsStopOwed => stopsOwed.Contains(state.IsSimulated);

    /// <summary>Tells the user that a mount without a connection may still be moving, if that is so.</summary>
    private void WarnIfLeftMoving()
    {
        if (IsStopOwed) Mutate(s => s with { Message = LeftMoving }, warnsOfMoving: true);
    }

    /// <summary>Disconnect that never throws, even when the controller breaks its contract.</summary>
    /// <param name="c">The controller.</param>
    /// <returns>A task that never faults.</returns>
    private static async Task SafeDisconnectAsync(IMountController c)
    {
        try
        {
            await c.DisconnectAsync();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // Best effort, as the contract says.
        }
    }

    #endregion
}
