// Coaxis.Core/MountCoordinator.Automation.cs
// Purpose:
//   The automation half of MountCoordinator (port of the second half of MountCoordinator.swift):
//   calibration, recentering, the keep-centered observer, the star search and the slew to a star, plus
//   AutomationError. Same threading contract as MountCoordinator.cs: everything here runs on the
//   coordinator's scheduler.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using System.Globalization;

namespace Coaxis.Core;

/// <summary>An automation failure whose message is shown to the user (port of Swift's internal <c>AutomationError</c>).</summary>
internal sealed class AutomationError : Exception
{
    /// <summary>Swift's <c>AutomationError.starLost</c> message.</summary>
    internal static string StarLostMessage => Texts.Get("StarLost");

    /// <summary>Creates the error.</summary>
    /// <param name="message">The text shown in <see cref="MountState.Message"/>.</param>
    /// <param name="isRefusal">Whether the automation did not even start, because something is missing for it.</param>
    public AutomationError(string message, bool isRefusal = false) : base(message) => IsRefusal = isRefusal;

    /// <summary>Whether the automation did not even start. Such an error stops nothing.</summary>
    public bool IsRefusal { get; }

    /// <summary>Swift's <c>AutomationError.starLost</c> (a new instance each time, so no stack trace is shared).</summary>
    /// <returns>The error.</returns>
    public static AutomationError StarLost() => new(StarLostMessage);
}

/// <summary>The automation half: calibration, recentering, keep-centered, search and slew.</summary>
public sealed partial class MountCoordinator
{
    #region Automation state

    /// <summary>Both axes in Swift's <c>allCases</c> order.</summary>
    private static readonly MountAxis[] AllAxes = { MountAxis.Azimuth, MountAxis.Altitude };

    /// <summary>The last place the star was seen, for searching; cleared once a search has used it.</summary>
    private StarFix? lastFix;

    /// <summary>When the star, last seen near an edge, was first missed (clock time), or null.</summary>
    private double? lostSince;

    #endregion

    #region Public automation

    /// <summary>Learns how each axis moves the star, then recenters. Does nothing but set the message when not connected.</summary>
    /// <returns>A task that completes once the calibration has started (it runs on in the background); it never faults.</returns>
    public Task Calibrate() => OnScheduler(() =>
    {
        if (Run(RunCalibrationAsync, CalibratingAxis(AllAxes[0]))) ConfirmPosition();
    });

    /// <summary>
    /// The user asks to put the star back in the middle (searching for it first when it is out of view and there is a clue).
    /// </summary>
    /// <returns>A task that completes once the recenter has started; it never faults.</returns>
    public Task Recenter() => OnScheduler(() =>
    {
        if (Run(token => RunRecenterAsync(searches: true, token), MountActivity.Recentering(1))) ConfirmPosition();
    });

    /// <summary>
    /// The app itself wants the star back in the middle, for example before a measurement. Does nothing while
    /// <see cref="CanRecenter"/> is false or after a stop, until <see cref="AllowAutoRecenter"/>.
    /// </summary>
    /// <returns>A task that completes once the recenter has started; it never faults.</returns>
    public Task RecenterByItself() => OnScheduler(() => { if (CanRecenter) RecenterCore(); });

    /// <summary>
    /// Feed every analyzed frame; recenters when the star has drifted past the keep-centered threshold (when on)
    /// or <paramref name="recenterBeyond"/>, a fraction of the frame (e.g. while collimating). When the star has
    /// left by an edge and stays gone, recentering searches for it. A fix whose offset is not a finite number or
    /// whose frame has no size counts as no star (deviation: Swift would use it).
    /// </summary>
    /// <param name="fix">Where the star is, or null when it was not found.</param>
    /// <param name="recenterBeyond">A fraction of the frame's shorter side beyond which to recenter, or null.</param>
    /// <returns>A task that completes once the frame was taken into account; it never faults.</returns>
    public Task Observe(StarFix? fix, double? recenterBeyond = null) => OnScheduler(() => ObserveCore(Valid(fix), recenterBeyond));

    /// <summary>The axis positions now (fractions of a turn), or null when they cannot be read (the error goes to the message).</summary>
    /// <returns>Both axes' positions, or null when not connected, on failure, or when an axis is missing.</returns>
    public Task<IReadOnlyDictionary<MountAxis, double>?> AxisPositionsAsync() =>
        Task.Factory.StartNew(AxisPositionsCoreAsync, CancellationToken.None, TaskCreationOptions.DenyChildAttach, scheduler).Unwrap();

    /// <summary>
    /// Turns both axes to the positions (fractions of a turn), then puts the star in the middle with the camera:
    /// recentering when it is in view, searching when it is not (both need the mount calibration).
    /// </summary>
    /// <param name="positions">Target per axis, fractions of a turn; a missing axis is left alone. Copied. A NaN or
    /// infinite target refuses the whole slew before anything moves (deviation: Swift traps), with the message "Could not work out where NAME is."</param>
    /// <param name="name">The star's name, for the activity, log and message.</param>
    /// <returns>A task that completes once the slew has started; it never faults.</returns>
    /// <exception cref="ArgumentNullException">When an argument is null (thrown at once).</exception>
    public Task Slew(IReadOnlyDictionary<MountAxis, double> positions, string name)
    {
        ArgumentNullException.ThrowIfNull(positions);
        ArgumentNullException.ThrowIfNull(name);
        var copy = new Dictionary<MountAxis, double>(positions);
        return OnScheduler(() =>
        {
            if (Run(token => RunSlewAsync(copy, name, token), MountActivity.Slewing(name))) ConfirmPosition();
        });
    }

    /// <summary>
    /// Where to look, as view positions relative to the starting view, in image pixels: first just past where the
    /// star was last seen (when it left by an edge), then a square spiral of rings around that.
    /// </summary>
    /// <param name="lastSeen">The last sighting.</param>
    /// <param name="step">Spacing of the places, pixels.</param>
    /// <param name="rings">Square rings around the first guess; 2 rings = 24 places.</param>
    /// <param name="nearEdge">Whether the star was last seen near an edge (adds the first guess just past it).</param>
    /// <returns>The places in the order to try.</returns>
    internal static IReadOnlyList<Point2> SearchPlaces(StarFix lastSeen, double step, int rings, bool nearEdge)
    {
        // Just past the last sighting puts a star that went out by that edge near the middle.
        Point2 first = nearEdge && lastSeen.Offset.Length > 0
            ? lastSeen.Offset + lastSeen.Offset * (0.25 * lastSeen.MinDimension / lastSeen.Offset.Length)
            : Point2.Zero;
        var places = nearEdge ? new List<Point2> { first } : new List<Point2>();
        // Square spiral: legs of 1, 1, 2, 2, 3, 3... steps, turning a quarter each time.
        Point2[] directions = { new(1, 0), new(0, 1), new(-1, 0), new(0, -1) };
        int total = (2 * rings + 1) * (2 * rings + 1) - 1;
        int cellX = 0, cellY = 0, leg = 1, turn = 0, cells = 0;
        while (cells < total)
        {
            for (int k = 0; k < 2; k++)
            {
                Point2 d = directions[turn % 4];
                for (int i = 0; i < leg && cells < total; i++)
                {
                    cellX += (int)d.X;
                    cellY += (int)d.Y;
                    places.Add(first + new Point2(cellX, cellY) * step);
                    cells++;
                }
                turn++;
            }
            leg++;
        }
        return places;
    }

    #endregion

    #region Running an automation

    /// <summary>
    /// Starts a recenter that the user did not ask for, unless the mount was stopped. It searches only for a star that was
    /// last seen near an edge: any other is more likely hidden by a hand or a cloud.
    /// </summary>
    private void RecenterCore()
    {
        if (state.IsAutoRecenterStopped) return;
        bool leftByAnEdge = lastFix is StarFix last && last.EdgeFraction >= tuning.SearchEdge;
        Run(token => RunRecenterAsync(leftByAnEdge, token), MountActivity.Recentering(1));
    }

    /// <summary>
    /// Starts an automation in the activity slot: ends a jog, cancels the previous automation and waits for it to
    /// send its last stop, then runs <paramref name="body"/>. Errors become the message (cancellation is silent), and
    /// keep the app from recentering by itself; only the latest automation clears the slot and sets the activity idle.
    /// </summary>
    /// <param name="body">The automation; gets the token that Stop, Disconnect, a drop or a newer automation cancel.</param>
    /// <param name="first">What it does first; shown at once, so that it can be stopped before the mount moves.</param>
    /// <returns>False when it was not started, because there is no connection or a stop is not confirmed; the message says so.</returns>
    private bool Run(Func<CancellationToken, Task> body, MountActivity first)
    {
        if (controller is null || !state.Connection.IsConnected)
        {
            Mutate(s => s with { Message = MountException.NotConnected().Message });
            return false;
        }
        if (IsStopOwed)
        {
            Mutate(s => s with { Message = MayBeMoving }, warnsOfMoving: true);
            return false;
        }
        EndJog();
        Task? previous = activity, jogs = jogCommands, stop = lastStop;
        Cancel(ref activityCancel);
        activityId++;
        int id = activityId;
        Mutate(s => s with { Message = null });
        var cancel = new CancellationTokenSource();
        activityCancel = cancel;
        activity = RunActivityAsync(previous, jogs, stop, body, id, cancel.Token);
        Mutate(s => s with { Activity = first });
        return true;
    }

    /// <summary>The body of an automation task; never throws.</summary>
    /// <param name="previous">The cancelled automation, awaited first, or null.</param>
    /// <param name="jogs">The arrow commands sent before, awaited too, or null.</param>
    /// <param name="stop">The last stop of both axes, awaited too, or null.</param>
    /// <param name="body">The automation.</param>
    /// <param name="id">This automation's id.</param>
    /// <param name="token">Its cancellation token.</param>
    /// <returns>A task that never faults.</returns>
    private async Task RunActivityAsync(Task? previous, Task? jogs, Task? stop, Func<CancellationToken, Task> body, int id, CancellationToken token)
    {
        try
        {
            // Start asynchronously, as Swift's Task does, so that the slot is set before the body can finish.
            await Task.Yield();
            // Let the cancelled activity send its last stop first: otherwise that stop can reach the mount
            // after this activity's first move and cut it short.
            if (previous is not null) await previous;
            // The same goes for an activity cancelled by Stop or an arrow, and for the arrow's own stop.
            if (automationMotion is { } motion) await motion;
            if (jogs is not null) await jogs;
            if (stop is not null) await stop;
            try
            {
                token.ThrowIfCancellationRequested();
                ThrowIfStopOwed(); // one of those stops may have been refused
                await body(token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // Stopped by the user (or a disconnect, a drop or a newer automation).
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                if (activityId == id)
                {
                    // A lost connection has its own message, and the app goes on after reconnecting.
                    if (e is not (AutomationError { IsRefusal: true } or MountException { Kind: MountErrorKind.NotConnected })) StopAutoRecenter(e.Message);
                    if (IsStopOwed) Mutate(s => s with { Message = MayBeMoving }, warnsOfMoving: true);
                    else Mutate(s => s with { Message = e.Message });
                }
            }
            if (activityId != id) return;
            activity = null;
            activityCancel = null;
            Mutate(s => s with { Activity = MountActivity.Idle });
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // A background task must not throw out.
        }
    }

    /// <summary>Shows what the automation is doing, unless it was cancelled meanwhile (deviation: Swift could write a stale activity).</summary>
    /// <param name="a">The activity.</param>
    /// <param name="token">The automation's token.</param>
    /// <exception cref="OperationCanceledException">When the automation was cancelled.</exception>
    private void SetActivity(MountActivity a, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Mutate(s => s with { Activity = a });
    }

    /// <summary>
    /// Measures the star. A fix whose offset is not a finite number or whose frame has no size counts as not
    /// found (deviation: Swift would use it). Checks cancellation afterwards, since the measurement itself cannot
    /// be cancelled.
    /// </summary>
    /// <param name="token">The automation's token.</param>
    /// <returns>The fix, or null when not found.</returns>
    /// <exception cref="OperationCanceledException">When the automation was cancelled meanwhile.</exception>
    /// <exception cref="Exception">Whatever the measureStar delegate throws (it becomes the message).</exception>
    private async Task<StarFix?> MeasureAsync(CancellationToken token)
    {
        StarFix? fix = await measureStar();
        token.ThrowIfCancellationRequested();
        return Valid(fix);
    }

    /// <summary>Filters out fixes that cannot be used.</summary>
    /// <param name="fix">The fix, or null.</param>
    /// <returns>The fix when its offset is finite and its frame has a size, else null.</returns>
    private static StarFix? Valid(StarFix? fix) =>
        fix is { } f && double.IsFinite(f.Offset.X) && double.IsFinite(f.Offset.Y) && f.FrameWidth > 0 && f.FrameHeight > 0 ? f : null;

    /// <summary>Swift's <c>observe(_:recenterBeyond:)</c>, on the scheduler.</summary>
    /// <param name="fix">A valid fix, or null.</param>
    /// <param name="recenterBeyond">The caller's threshold, or null.</param>
    private void ObserveCore(StarFix? fix, double? recenterBeyond)
    {
        if (fix is not null)
        {
            lastFix = fix;
            lostSince = null;
        }
        TuningOptions t = tuning;
        double? threshold = null;
        foreach (double? candidate in new[] { state.KeepCentered ? t.DriftThreshold : (double?)null, recenterBeyond })
        {
            if (candidate is double v && (threshold is not double m || v < m)) threshold = v;
        }
        if (threshold is not double limit || !CanRecenter || state.IsAutoRecenterStopped)
        {
            driftSince = null;
            lostSince = null;
            return;
        }
        if (fix is not StarFix seen)
        {
            driftSince = null;
            if (lastFix is not StarFix last || !(last.EdgeFraction >= t.SearchEdge))
            {
                lostSince = null;
                return;
            }
            double now = clock.Now;
            if (lostSince is double since)
            {
                if (now - since > t.SearchAfter)
                {
                    lostSince = null;
                    RecenterCore(); // searches, from where the star was last seen
                }
            }
            else
            {
                lostSince = now;
            }
            return;
        }
        if (seen.Offset.Length > limit * seen.MinDimension)
        {
            double now = clock.Now;
            if (driftSince is double since)
            {
                if (now - since > t.DriftHold)
                {
                    driftSince = null;
                    RecenterCore();
                }
            }
            else
            {
                driftSince = now;
            }
        }
        else
        {
            driftSince = null;
        }
    }

    #endregion

    #region Calibration and recentering

    /// <summary>Swift's <c>runCalibration()</c>: calibrates both axes, stores the result, then recenters.</summary>
    /// <param name="token">The automation's token.</param>
    /// <returns>A task.</returns>
    /// <exception cref="AutomationError">When the star is lost, does not move, or the axes are parallel.</exception>
    /// <exception cref="OperationCanceledException">When cancelled.</exception>
    private async Task RunCalibrationAsync(CancellationToken token)
    {
        IMountController c = controller ?? throw MountException.NotConnected();
        if (!state.CanMoveAxes) throw CannotMoveAxes();
        if (state.IsTrackingLost) await SetTrackingCoreAsync(true); // the user is at the telescope and asks for it
        await ReadMountAsync(c);
        token.ThrowIfCancellationRequested();
        if (state.IsTrackingLost) throw NotTracking();
        MountPointing? pointing = reading?.Pointing;
        var responses = new Dictionary<MountAxis, Point2>();
        var backlash = new Dictionary<MountAxis, double>();
        bool measuresBacklash = compensatesBacklash;
        foreach (MountAxis axis in AllAxes)
        {
            SetActivity(CalibratingAxis(axis), token);
            (responses[axis], double? slack) = await CalibrateAxisAsync(axis, measuresBacklash, token);
            if (slack is double s) backlash[axis] = s;
        }
        (double zoom, CameraLens lens) = optics();
        var result = new MountCalibration(responses, tuning.CalibrationRate, zoom, lens)
        {
            Backlash = measuresBacklash ? backlash : null, Pointing = pointing, IsPulseGuided = state.UsesPulseGuiding,
        };
        if (!result.IsUsable)
            throw new AutomationError(Texts.Get("MountAxesParallel"));
        token.ThrowIfCancellationRequested();
        calibration = result;
        ResetGears();
        foreach (GearPlay g in gears.Values) g.Engage(MoveDirection.Negative); // each axis ended with the star moving back
        RefreshCalibrationStateCore();
        RaiseChange();
        await RunRecenterAsync(searches: false, token);
        token.ThrowIfCancellationRequested();
        Mutate(s => s with { Message = measuresBacklash ? Texts.Format("MountCalibratedBacklash", BacklashText(backlash)) : Texts.Get("MountCalibrated") });
    }

    /// <summary>What is shown while an axis is calibrated.</summary>
    /// <param name="axis">The axis.</param>
    /// <returns>The activity.</returns>
    private static MountActivity CalibratingAxis(MountAxis axis) => MountActivity.Calibrating(Texts.Format("MountCalibratingAxis", AxisName(axis)));

    /// <summary>The measured backlash, for the user.</summary>
    /// <param name="backlash">Arcseconds for each axis that could be measured.</param>
    /// <returns>A sentence such as "Backlash: RA/azimuth 5.0 arcmin, Dec/altitude none."</returns>
    internal static string BacklashText(IReadOnlyDictionary<MountAxis, double> backlash)
    {
        IEnumerable<string> parts = AllAxes.Select(axis => !backlash.TryGetValue(axis, out double arcsec)
            ? Texts.Format("BacklashNotMeasured", AxisName(axis))
            : arcsec > 0 ? Texts.Format("BacklashAmount", AxisName(axis), arcsec / 60) : Texts.Format("BacklashNone", AxisName(axis)));
        return Texts.Format("Backlash", string.Join(Texts.Get("ListSeparator"), parts));
    }

    /// <summary>Pixels per second (at the calibration rate) that <paramref name="axis"/> moves the star.</summary>
    /// <param name="axis">The axis.</param>
    /// <param name="measuresBacklash">Whether to measure the slack in its gears on the way back.</param>
    /// <param name="token">The automation's token.</param>
    /// <returns>The response, and the slack in arcseconds (null when not measured).</returns>
    /// <exception cref="AutomationError">When the star is lost or does not move.</exception>
    /// <exception cref="OperationCanceledException">When cancelled.</exception>
    private async Task<(Point2 Response, double? Backlash)> CalibrateAxisAsync(MountAxis axis, bool measuresBacklash, CancellationToken token)
    {
        int rate = tuning.CalibrationRate;
        double stretch = SlewRate.Stretch(rate, SpeedOf(axis, rate));
        StarFix last = await MeasureAsync(token) ?? throw AutomationError.StarLost();
        // First move: takes up backlash and gives a rough speed.
        double duration = 0.8 * stretch;
        Point2 rough = Point2.Zero;
        for (int i = 0; i < 3; i++)
        {
            await PulseAsync(axis, MoveDirection.Positive, rate, duration, token);
            StarFix fix = await MeasureAsync(token) ?? throw AutomationError.StarLost();
            rough = fix.Offset - last.Offset;
            last = fix;
            if (rough.Length >= 0.02 * fix.MinDimension) break;
            duration *= 3;
        }
        if (!(rough.Length >= 0.02 * last.MinDimension))
            throw new AutomationError(Texts.Format("MountAxisDidNotMove", AxisName(axis)));
        // Second move in the same direction (no backlash) measures the speed.
        double target = tuning.CalibrationMove * last.MinDimension;
        double t2 = SwiftMath.Min(SwiftMath.Max(duration * target / rough.Length, 0.3), 4 * stretch);
        await PulseAsync(axis, MoveDirection.Positive, rate, t2, token);
        StarFix second = await MeasureAsync(token) ?? throw AutomationError.StarLost();
        Point2 response = (second.Offset - last.Offset) * (1 / t2);
        // Return roughly to where we started.
        double back = (second.Offset - last.Offset).Length + rough.Length;
        double tBack = SwiftMath.Min(back / SwiftMath.Max(response.Length, 1e-6), 8 * stretch);
        if (measuresBacklash) return (response, await MeasureBacklashAsync(axis, response, second, tBack, token));
        await PulseAsync(axis, MoveDirection.Negative, rate, tBack, token);
        return (response, null);
    }

    /// <summary>Moves an axis back until the star clearly follows. The time the star lagged behind is the slack.</summary>
    /// <param name="axis">The axis, whose last move was positive and moved the star.</param>
    /// <param name="response">The star's speed for a positive move at the calibration rate, pixels per second.</param>
    /// <param name="start">Where the star is now.</param>
    /// <param name="seconds">How long each move takes; more than 0.</param>
    /// <param name="token">The automation's token.</param>
    /// <returns>The slack in arcseconds, 0 when too small to matter, or null when the star was lost or never followed.</returns>
    /// <exception cref="OperationCanceledException">When cancelled.</exception>
    private async Task<double?> MeasureBacklashAsync(MountAxis axis, Point2 response, StarFix start, double seconds, CancellationToken token)
    {
        TuningOptions t = tuning;
        double speed = response.Length;
        double total = 0;
        for (int i = 0; i < t.BacklashTries; i++)
        {
            await PulseAsync(axis, MoveDirection.Negative, t.CalibrationRate, seconds, token);
            total += seconds;
            if (await MeasureAsync(token) is not StarFix fix) return null;
            Point2 moved = start.Offset - fix.Offset;
            double back = (moved.X * response.X + moved.Y * response.Y) / speed;
            if (!(back >= t.BacklashMove * fix.MinDimension)) continue;
            double late = total - back / speed;
            return late * speed >= t.SmallestBacklash * fix.MinDimension ? late * SpeedOf(axis, t.CalibrationRate) : 0;
        }
        return null;
    }

    /// <summary>
    /// Swift's <c>runRecenter()</c>: measures and pulses until the star is centered. A star that is gone at the start may be
    /// searched for. One that is lost after a move ends the recentering, since that move may have been the cause.
    /// </summary>
    /// <param name="searches">Whether to search for a star that is gone at the start.</param>
    /// <param name="token">The automation's token.</param>
    /// <returns>A task.</returns>
    /// <exception cref="AutomationError">When there is no usable calibration, the star is lost or moves the wrong way, it does not converge, or the mount would go too far.</exception>
    /// <exception cref="OperationCanceledException">When cancelled.</exception>
    private async Task RunRecenterAsync(bool searches, CancellationToken token)
    {
        MountCalibration cal = calibration ?? throw new AutomationError(Texts.Get("MountCalibrateFirst"), isRefusal: true);
        IMountController c = controller ?? throw MountException.NotConnected();
        if (!state.CanMoveAxes) throw CannotMoveAxes();
        await ReadMountAsync(c); // the mount may have been pointed elsewhere since the last heartbeat
        token.ThrowIfCancellationRequested();
        if (state.CalibrationProblem.Text() is { } problem) throw new AutomationError(problem, isRefusal: true);
        if (state.IsTrackingLost) throw NotTracking();
        (double zoom, CameraLens lens) = optics();
        Dictionary<MountAxis, Point2> responses = cal.ScaledResponses(zoom, lens)
            ?? throw new AutomationError(Texts.Get("MountLensChanged"), isRefusal: true);
        TuningOptions t = tuning;
        var errors = new List<double>();
        StarFix? before = null; // where the star was before the last pulses
        IReadOnlyList<MountPulse> pulses = Array.Empty<MountPulse>();
        for (int iteration = 1; iteration <= t.MaxIterations; iteration++)
        {
            SetActivity(MountActivity.Recentering(iteration), token);
            StarFix? found = await MeasureAsync(token);
            if (found is null && searches && iteration == 1)
            {
                found = await SearchAsync(responses, cal.Rate, token);
                SetActivity(MountActivity.Recentering(iteration), token);
            }
            StarFix fix = found ?? throw AutomationError.StarLost();
            lastFix = fix;
            if (before is StarFix from && WentAstray(from, fix, pulses, responses, cal.Rate)) throw new AutomationError(Texts.Get("RecenterWrongWay"));
            before = fix;
            double error = fix.Offset.Length;
            if (error <= t.CenteredTolerance * fix.MinDimension) return;
            // While the gears may still be crossing their slack, a star that stays put says nothing.
            bool crossing = compensatesBacklash && gears.Values.Any(g => g.IsUncertain);
            if (!crossing) errors.Add(error);
            if (errors.Count >= 4 && error > 0.8 * errors[errors.Count - 3])
                throw new AutomationError(Texts.Get("RecenterNotConverging"));
            pulses = RecenterPlanner.Plan(fix.Offset, responses, cal.Rate, cal.Rate, 0.3, 4, SpeedOf);
            if (pulses.Count == 0) return;
            foreach (MountPulse p in pulses) await CorrectAsync(p, cal.Rate, token);
        }
        throw new AutomationError(Texts.Format("RecenterTooManyMoves", t.MaxIterations));
    }

    /// <summary>Whether the star clearly moved another way than the calibration says it should after some pulses.</summary>
    /// <param name="from">Where the star was before them.</param>
    /// <param name="to">Where it is now.</param>
    /// <param name="pulses">The pulses; at most one for each axis.</param>
    /// <param name="responses">Pixels per second per axis at <paramref name="rate"/>.</param>
    /// <param name="rate">The reference rate.</param>
    /// <returns>True when it did.</returns>
    private bool WentAstray(StarFix from, StarFix to, IReadOnlyList<MountPulse> pulses, Dictionary<MountAxis, Point2> responses, int rate)
    {
        var sent = pulses.ToDictionary(p => p.Axis, p => SecondsAt(p, rate));
        Point2 expected = Point2.Zero;
        foreach (var (axis, seconds) in sent) expected += responses[axis] * seconds;
        double least = Math.Max(tuning.WrongWayMove * to.MinDimension, tuning.WrongWayPart * expected.Length);
        return RecenterPlanner.Astray(to.Offset - from.Offset, sent, responses) > least;
    }

    /// <summary>How long a pulse would take at another rate.</summary>
    /// <param name="p">The pulse.</param>
    /// <param name="rate">The rate, 1 to 9.</param>
    /// <returns>Seconds, negative for the negative direction.</returns>
    private double SecondsAt(MountPulse p, int rate) => p.Duration * SpeedOf(p.Axis, p.Rate) / SpeedOf(p.Axis, rate) * (int)p.Direction;

    #endregion

    #region Slewing to a star

    /// <summary>Swift's <c>axisPositions()</c>, on the scheduler.</summary>
    /// <returns>Both axes' positions, or null.</returns>
    private async Task<IReadOnlyDictionary<MountAxis, double>?> AxisPositionsCoreAsync()
    {
        IMountController? c = controller;
        if (c is null || !state.Connection.IsConnected) return null;
        try
        {
            IReadOnlyDictionary<MountAxis, double> p = await c.PositionsAsync(CancellationToken.None);
            return AllAxes.All(p.ContainsKey) ? new Dictionary<MountAxis, double>(p) : null;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Mutate(s => s with { Message = e.Message });
            return null;
        }
    }

    /// <summary>Swift's <c>runSlew(_:name:)</c>: goto on both axes, poll until done (or time out), then recenter.</summary>
    /// <param name="positions">Targets per axis.</param>
    /// <param name="name">The star's name.</param>
    /// <param name="token">The automation's token.</param>
    /// <returns>A task.</returns>
    /// <exception cref="MountException">NotConnected when there is no controller, or a controller error.</exception>
    /// <exception cref="AutomationError">When a target is not a finite number (before anything moves), or the slew times out (after stopping both axes).</exception>
    /// <exception cref="OperationCanceledException">When cancelled (after stopping both axes).</exception>
    private async Task RunSlewAsync(Dictionary<MountAxis, double> positions, string name, CancellationToken token)
    {
        IMountController c = controller ?? throw MountException.NotConnected();
        // Deviation: never send a goto for a NaN or infinite target.
        if (positions.Values.Any(p => !double.IsFinite(p))) throw new AutomationError(Texts.Format("SlewUnknownPosition", name), isRefusal: true);
        SetActivity(MountActivity.Slewing(name), token);
        await InMotionAsync(() => GoToAsync(c, positions, name, token));
        token.ThrowIfCancellationRequested();
        Append(new MountLogEntry(0, MountLogEntry.LineKind.Info, Texts.Format("LogArrived", name)));
        await clock.SleepAsync(tuning.Settle, token);
        // The old sighting says nothing about the new star; search around where we arrived.
        if (lastFix is StarFix f) lastFix = new StarFix(Point2.Zero, f.FrameWidth, f.FrameHeight);
        if (state.IsCalibrated && lastFix is not null) await RunRecenterAsync(searches: true, token);
        token.ThrowIfCancellationRequested();
        Mutate(s => s with { Message = Texts.Format("SlewArrived", name) });
    }

    /// <summary>Turns both axes to their positions and waits until they are there; stops them when that fails or is cancelled.</summary>
    /// <param name="c">The controller.</param>
    /// <param name="positions">Targets by axis, as fractions of a turn; an axis that is absent is not moved.</param>
    /// <param name="name">The star's name, for the error.</param>
    /// <param name="token">Cancels the slew.</param>
    /// <returns>A task that completes when both axes have arrived.</returns>
    /// <exception cref="AutomationError">When the axes have not arrived within the slew timeout.</exception>
    /// <exception cref="OperationCanceledException">When <paramref name="token"/> is cancelled.</exception>
    private async Task GoToAsync(IMountController c, Dictionary<MountAxis, double> positions, string name, CancellationToken token)
    {
        try
        {
            foreach (MountAxis axis in AllAxes)
            {
                token.ThrowIfCancellationRequested(); // a Stop during the first goto must not start the second axis
                if (positions.TryGetValue(axis, out double p)) await c.GotoAsync(axis, p, CancellationToken.None);
            }
            double start = clock.Now;
            while (true)
            {
                await clock.SleepAsync(0.5, token);
                bool done = true;
                // Both axes are asked every time, as in Swift.
                foreach (MountAxis axis in AllAxes)
                {
                    if (!await c.IsSlewDoneAsync(axis, CancellationToken.None)) done = false;
                }
                if (done) break;
                if (clock.Now - start > tuning.SlewTimeout)
                    throw new AutomationError(Texts.Format("SlewNotReached", name));
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            await SafeStopAllAsync(c); // a goto keeps going on its own unless stopped
            throw;
        }
        finally
        {
            ResetGears(); // a goto ends with moves of its own
        }
    }

    /// <summary>
    /// Runs a movement that ends with its own stop, and keeps it as <see cref="automationMotion"/> so that whatever moves
    /// the mount next can wait for that stop.
    /// </summary>
    /// <param name="move">The movement.</param>
    /// <returns>A task that ends as the movement does.</returns>
    private async Task InMotionAsync(Func<Task> move)
    {
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        automationMotion = ended.Task;
        try { await move(); }
        finally { ended.SetResult(); }
    }

    #endregion

    #region Search

    /// <summary>
    /// Points the view at a series of nearby places until the star shows up: first just past where it was last
    /// seen (it usually left by that edge), then square rings around that. Gives up after the last ring and
    /// returns to where it started.
    /// </summary>
    /// <param name="responses">Pixels per second per axis at <paramref name="rate"/>.</param>
    /// <param name="rate">The calibration rate.</param>
    /// <param name="token">The automation's token.</param>
    /// <returns>The star where it was found.</returns>
    /// <exception cref="AutomationError">When there is no sighting to go on, or the star is not found.</exception>
    /// <exception cref="OperationCanceledException">When cancelled.</exception>
    private async Task<StarFix> SearchAsync(Dictionary<MountAxis, Point2> responses, int rate, CancellationToken token)
    {
        StarFix last = lastFix ?? throw AutomationError.StarLost(); // nothing to go on (or tried already)
        lastFix = null; // one search per sighting: a failed search is not repeated automatically
        TuningOptions t = tuning;
        double size = last.MinDimension;
        IReadOnlyList<Point2> places = SearchPlaces(last, t.SearchStep * size, t.SearchRings, last.EdgeFraction >= t.SearchEdge);
        Point2 view = Point2.Zero; // where the view points now, in the image coordinates at the start
        for (int k = 0; k < places.Count; k++)
        {
            SetActivity(MountActivity.Searching(k + 1, places.Count), token);
            view += await MoveViewAsync(places[k] - view, responses, rate, token);
            if (await MeasureAsync(token) is StarFix fix)
            {
                Append(new MountLogEntry(0, MountLogEntry.LineKind.Info, Texts.Format("LogStarFound", k + 1)));
                return fix;
            }
        }
        await MoveViewAsync(Point2.Zero - view, responses, rate, token);
        throw new AutomationError(Texts.Get("StarNotFoundNearby"));
    }

    /// <summary>Moves the view by <paramref name="delta"/> image pixels (the star moves by minus delta).</summary>
    /// <param name="delta">The view move, pixels.</param>
    /// <param name="responses">Pixels per second per axis at <paramref name="rate"/>.</param>
    /// <param name="rate">The reference rate.</param>
    /// <param name="token">The automation's token.</param>
    /// <returns>How far the view went, by the responses.</returns>
    /// <exception cref="OperationCanceledException">When cancelled.</exception>
    private async Task<Point2> MoveViewAsync(Point2 delta, Dictionary<MountAxis, Point2> responses, int rate, CancellationToken token)
    {
        IReadOnlyList<MountPulse> pulses = RecenterPlanner.Plan(delta, responses, rate, Math.Min(rate + 2, 9), 0.3, 30, SpeedOf);
        Point2 moved = Point2.Zero;
        foreach (MountPulse p in pulses)
        {
            await CorrectAsync(p, rate, token);
            Point2 r = responses.TryGetValue(p.Axis, out Point2 v) ? v : Point2.Zero;
            moved -= r * SecondsAt(p, rate);
        }
        return moved;
    }

    /// <summary>Forgets where the gears stand, for example after moves that the app did not time itself.</summary>
    private void ResetGears() =>
        gears = calibration?.Backlash?.ToDictionary(kv => kv.Key, kv => new GearPlay(kv.Value, clock.Now)) ?? new();

    /// <summary>How fast the mount turns an axis at a rate.</summary>
    /// <param name="axis">The axis.</param>
    /// <param name="rate">The rate, 1 to 9.</param>
    /// <returns>Arcseconds per second; 0 when the mount cannot.</returns>
    private double SpeedOf(MountAxis axis, int rate) => controller?.Speed(axis, rate) ?? SlewRate.Speed(rate);

    /// <summary>The error for a mount that cannot be moved at the speed needed.</summary>
    /// <returns>The error; it mentions pulse guiding only when the driver supports it.</returns>
    private AutomationError CannotMoveAxes() => new(state.OffersPulseGuiding ? Texts.Get("MountOffersPulses") : Texts.Get("MountCannotMove"), isRefusal: true);

    /// <summary>The error for a mount that should track and does not.</summary>
    /// <returns>The error.</returns>
    private static AutomationError NotTracking() => new(Texts.Get("MountNotTracking"), isRefusal: true);

    /// <summary>Notes that an axis started moving or stopped, to know where its gears stand.</summary>
    /// <param name="axis">The axis.</param>
    /// <param name="direction">Which way it moves, or null when it stopped.</param>
    /// <param name="rate">The rate, 1 to 9; ignored for a stop.</param>
    private void NoteDrive(MountAxis axis, MoveDirection? direction, int rate = 0)
    {
        double speed = direction is MoveDirection d ? SpeedOf(axis, rate) * (int)d : 0;
        if (gears.TryGetValue(axis, out GearPlay? g)) g.Drive(speed, clock.Now, tracking: !wantsTrackingOff);
    }

    /// <summary>Makes a planned move; when the axis reverses and backlash is compensated, turns through the slack first.</summary>
    /// <param name="p">The move.</param>
    /// <param name="slackRate">The rate for turning through the slack, 1 to 9.</param>
    /// <param name="token">The automation's token.</param>
    /// <returns>A task.</returns>
    /// <exception cref="OperationCanceledException">When cancelled.</exception>
    private async Task CorrectAsync(MountPulse p, int slackRate, CancellationToken token)
    {
        if (compensatesBacklash)
        {
            NoteDrive(p.Axis, null); // up to date with the tracking since the last move
            double seconds = (gears.TryGetValue(p.Axis, out GearPlay? g) ? g.Slack(p.Direction) : 0) / SpeedOf(p.Axis, slackRate);
            if (seconds >= 0.05) await PulseAsync(p.Axis, p.Direction, slackRate, seconds, token, settles: false);
        }
        await PulseAsync(p.Axis, p.Direction, p.Rate, p.Duration, token);
    }

    /// <summary>
    /// Moves an axis for a time, always ending with a stop (also when cancelled), then waits for the mount to
    /// settle. Stops use <see cref="CancellationToken.None"/>. Deviations: a NaN, infinite or negative time is
    /// refused before anything moves (Swift would sleep for it); a move that fails is followed by a stop-all,
    /// since a move that timed out may still have reached the motor.
    /// </summary>
    /// <param name="axis">The axis.</param>
    /// <param name="direction">The direction.</param>
    /// <param name="rate">The rate, 1 to 9.</param>
    /// <param name="seconds">How long; finite and 0 or more.</param>
    /// <param name="token">The automation's token.</param>
    /// <param name="settles">Whether to wait afterwards; false when another move of the axis follows at once.</param>
    /// <returns>A task.</returns>
    /// <exception cref="MountException">NotConnected when there is no controller, or a controller error.</exception>
    /// <exception cref="AutomationError">When <paramref name="seconds"/> is not a usable time, the move would go too far, or a stop is not confirmed; nothing moves then.</exception>
    /// <exception cref="OperationCanceledException">When cancelled (after the stop).</exception>
    private async Task PulseAsync(MountAxis axis, MoveDirection direction, int rate, double seconds, CancellationToken token, bool settles = true)
    {
        IMountController c = controller ?? throw MountException.NotConnected();
        token.ThrowIfCancellationRequested();
        if (!double.IsFinite(seconds) || seconds < 0)
            throw new AutomationError(Texts.Get("MountMoveUnknown"));
        ThrowIfStopOwed();
        double turn = SpeedOf(axis, rate) * (int)direction;
        Point2 speed = axis == MountAxis.Azimuth ? new Point2(turn, 0) : new Point2(0, turn);
        Point2 next = travelled + speed * seconds;
        // The way back is always open.
        if (next.Length > tuning.MaxDistance && next.Length > travelled.Length)
            throw new AutomationError(Texts.Format("RecenterTooFar", tuning.MaxDistance / 3600));
        openMove = (travelled, speed, clock.Now);
        travelled = next;
        await InMotionAsync(() => MoveForAsync(c, axis, direction, rate, seconds, token));
        if (settles) await clock.SleepAsync(tuning.Settle, token);
    }

    /// <summary>Refuses to go on while the mount may still be moving, because a stop is not confirmed.</summary>
    /// <exception cref="AutomationError">When a stop is still owed.</exception>
    private void ThrowIfStopOwed()
    {
        if (IsStopOwed) throw new AutomationError(MayBeMoving, isRefusal: true);
    }

    /// <summary>Moves an axis for a time and stops it, also when that fails or is cancelled.</summary>
    /// <param name="c">The controller.</param>
    /// <param name="axis">The axis.</param>
    /// <param name="direction">The direction.</param>
    /// <param name="rate">The slew rate, 1 to 9.</param>
    /// <param name="seconds">How long; 0 or more.</param>
    /// <param name="token">Cancels the wait.</param>
    /// <returns>A task that completes when the axis has stopped.</returns>
    private async Task MoveForAsync(IMountController c, MountAxis axis, MoveDirection direction, int rate, double seconds, CancellationToken token)
    {
        try
        {
            await c.MoveAsync(axis, direction, rate, CancellationToken.None);
            NoteDrive(axis, direction, rate);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            ResetGears();
            await SafeStopAllAsync(c);
            throw;
        }
        try
        {
            await clock.SleepAsync(seconds, token);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            try
            {
                await c.StopAsync(axis, CancellationToken.None);
                NoteDrive(axis, null);
                CountOpenMove();
            }
            catch (Exception stopError) when (stopError is not OutOfMemoryException)
            {
                ResetGears();
                await SafeStopAllAsync(c); // a stop must not be lost; the original error is the one reported
            }
            throw;
        }
        try
        {
            await c.StopAsync(axis, CancellationToken.None);
            NoteDrive(axis, null);
            openMove = null; // it went as planned
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            ResetGears();
            await SafeStopAllAsync(c);
            throw;
        }
    }

    /// <summary>The axis name used in messages.</summary>
    /// <param name="axis">The axis.</param>
    /// <returns>"RA/azimuth" or "Dec/altitude".</returns>
    private static string AxisName(MountAxis axis) => axis == MountAxis.Azimuth ? Texts.Get("AxisAzimuth") : Texts.Get("AxisAltitude");

    #endregion
}
