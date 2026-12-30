// Coaxis.ViewModels/ScopeSession.Mount.cs
// Purpose:
//   The session's mount control, keeping its calibration with the right telescope, and shutting down safely.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using Coaxis.Core;

namespace Coaxis.ViewModels;

/// <content>Moving the telescope.</content>
public sealed partial class ScopeSession
{
    /// <summary>
    /// While collimating, recenter when the star is this far off centre (fraction of the frame): off-axis stars show
    /// coma that biases the measurement.
    /// </summary>
    private const double CollimatingRecenterBeyond = 0.06;

    /// <summary>New frames a star measurement waits for; the camera may hold one or two older ones.</summary>
    private const int FreshFrames = 3;

    /// <summary>The shortest time between updates of <see cref="MountLog"/>, seconds.</summary>
    private const double LogInterval = 0.1;

    /// <summary>The longest <see cref="ShutdownAsync"/> takes, seconds.</summary>
    private const double ShutdownSeconds = 5;

    /// <summary>The longest <see cref="PrepareForSleep"/> takes, seconds.</summary>
    private const double SleepStopSeconds = 1.5;

    /// <summary>Drives the mount; its state is touched only on the UI thread.</summary>
    private readonly MountCoordinator coordinator;

    /// <summary>Star measurements waiting for a fresh frame that shows the star.</summary>
    private readonly List<(int From, TaskCompletionSource<StarFix?> Done)> starWaiters = new();

    /// <summary>Frames taken from the camera so far.</summary>
    private int framesDequeued;

    /// <summary>The mount calibration saved in the active profile.</summary>
    private MountCalibration? savedMountCalibration;

    /// <summary>
    /// Calibration changes the coordinator has been asked for but not made yet. Until then it still holds the previous
    /// calibration, perhaps another telescope's, so nothing it holds may be saved.
    /// </summary>
    private int calibrationChanges;

    /// <summary>When <see cref="MountLog"/> was last updated, <see cref="Elapsed"/> seconds.</summary>
    private double lastLogUpdate = double.NegativeInfinity;

    /// <summary>True while a later update of <see cref="MountLog"/> is on its way.</summary>
    private bool logUpdateWaiting;

    /// <summary>The shutdown, once asked for.</summary>
    private Task<ShutdownProblems>? shutdown;

    /// <summary>The last stop before the PC slept, or null.</summary>
    private Task<bool>? sleepStop;

    /// <summary>Backs <see cref="Mount"/>.</summary>
    private MountState mount = new();

    /// <summary>Backs <see cref="IsPickingDevice"/>.</summary>
    private bool isPickingDevice;

    /// <summary>Whether the user goes on without calibrating the mount that is connected.</summary>
    private bool skipsMountCalibration;

    /// <summary>Backs <see cref="MountLog"/>.</summary>
    private IReadOnlyList<MountLogEntry> mountLog = Array.Empty<MountLogEntry>();

    /// <summary>The mount's connection, activity and settings.</summary>
    public MountState Mount { get => mount; private set => SetProperty(ref mount, value); }

    /// <summary>The newest lines of the mount's log, oldest first; updated at most ten times a second.</summary>
    public IReadOnlyList<MountLogEntry> MountLog { get => mountLog; private set => SetProperty(ref mountLog, value); }

    /// <summary>The mount the user picked, or null. The simulated star has its own.</summary>
    public MountChoice? MountChoice => preferences.Mount;

    /// <summary>True when there is a mount to connect to and none is connected; not during a replay, whose star is not in the sky.</summary>
    public bool CanConnectMount => !IsReplaying && (UsesSimulatedStar || MountChoice is not null) && CanChooseMount;

    /// <summary>True when the mount may be changed: none is connected or being connected, and ASCOM's dialog is not open.</summary>
    public bool CanChooseMount => !IsPickingDevice && Mount.Connection.Kind is MountConnectionKind.Disconnected or MountConnectionKind.Failed;

    /// <summary>True while ASCOM's own dialog for picking a mount, a camera or a focuser is open; it does not block the app's window.</summary>
    public bool IsPickingDevice { get => isPickingDevice; private set => SetProperty(ref isPickingDevice, value); }

    /// <summary>Night sky, or an artificial star by day.</summary>
    public ObservingMode ObservingMode => preferences.ObservingMode;

    /// <summary>
    /// True when it is time to calibrate the mount, or that is being done: it is connected and could keep the star centred
    /// while the screws are turned, but does not know how, and the user has not chosen to go on without.
    /// </summary>
    public bool OffersMountCalibration => Mount is { Connection.IsConnected: true, IsCalibrated: false, CanMoveAxes: true, IsTrackingLost: false }
        && AutoRecenter && !skipsMountCalibration;

    /// <summary>The coordinator, for tests.</summary>
    internal MountCoordinator Coordinator => coordinator;

    /// <summary>The mount calibration kept with the active profile, for tests.</summary>
    internal MountCalibration? ProfileMountCalibration => profileStore.Active.MountCalibration;

    /// <summary>True once <see cref="ShutdownAsync"/> was called; nothing may be started any more.</summary>
    private bool IsClosing => shutdown is not null;

    /// <summary>
    /// True when the mount is not moving the scope. Before it has confirmed a stop, or when the link was lost during a move,
    /// nobody knows.
    /// </summary>
    private bool MountIsIdle => Mount.Activity.Kind == MountActivityKind.Idle && Mount.Stopping == MountStopping.None && !Mount.WasLostWhileMoving;

    /// <summary>Collimating by the screws (the wizard, or calibrated instructions) and not done yet.</summary>
    private bool IsCollimating => calibrator is not null || (ActiveScrewCalibration is not null && !detector.IsCollimated);

    /// <summary>
    /// Picks the mount to connect to. Another mount than before drops the active telescope's mount calibration, which was
    /// not made with it. Ignored while a mount is connected.
    /// </summary>
    /// <param name="choice">The mount.</param>
    /// <exception cref="ArgumentNullException">When <paramref name="choice"/> is null.</exception>
    public void ChooseMount(MountChoice choice)
    {
        services.Ui.VerifyAccess();
        ArgumentNullException.ThrowIfNull(choice);
        if (IsClosing || !CanChooseMount) return;
        MountChoice? before = MountChoice;
        if (choice.IsSameMount(before)) choice = choice with { UsesPulseGuiding = before!.UsesPulseGuiding };
        else if (before is not null) ClearMountCalibration();
        SaveMountChoice(choice);
    }

    /// <summary>Lets the user pick a mount in ASCOM's own dialog. Does nothing while such a dialog is open.</summary>
    /// <returns>What went wrong, or null. The task never faults.</returns>
    public Task<string?> PickAscomMountAsync() => PickAscomAsync(
        () => services.PickAscomMount(MountChoice is { Kind: DriverKind.Ascom } m ? m.Address : null),
        picked => ChooseMount(new MountChoice(DriverKind.Ascom, picked, 0, picked)));

    /// <summary>Shows one of ASCOM's own dialogs; until it closes, no device can be chosen and no mount connected.</summary>
    /// <param name="pick">Shows the dialog; gives the ProgID, or null when the user cancelled.</param>
    /// <param name="choose">Takes the ProgID.</param>
    /// <returns>What went wrong, or null. The task never faults.</returns>
    private async Task<string?> PickAscomAsync(Func<Task<string?>> pick, Action<string> choose)
    {
        services.Ui.VerifyAccess();
        if (IsPickingDevice) return null;
        try
        {
            IsPickingDevice = true;
            string? picked;
            try { picked = await pick(); }
            finally { IsPickingDevice = false; }
            if (picked is not null) choose(picked);
            return null;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return e.Message; }
    }

    /// <summary>Lists the Alpaca mounts of a server or of the network.</summary>
    /// <param name="address">The server's address; null or blank for the whole network.</param>
    /// <returns>The mounts, and what went wrong or null. The task never faults.</returns>
    public async Task<(IReadOnlyList<MountChoice> Found, string? Problem)> FindAlpacaMountsAsync(string? address)
    {
        services.Ui.VerifyAccess();
        try { return (await services.FindAlpacaMounts(address, starsCancel.Token), null); }
        catch (Exception e) when (e is not OutOfMemoryException) { return (Array.Empty<MountChoice>(), e.Message); }
    }

    /// <summary>Chooses whether a mount that cannot move its axes as needed is moved by pulse guiding. Kept with the mount.</summary>
    /// <param name="enabled">Whether to.</param>
    public void SetPulseGuiding(bool enabled)
    {
        services.Ui.VerifyAccess();
        if (MountChoice is { } choice) SaveMountChoice(choice with { UsesPulseGuiding = enabled });
    }

    /// <summary>Saves the choice and tells the coordinator how to move that mount.</summary>
    /// <param name="choice">The mount.</param>
    private void SaveMountChoice(MountChoice choice)
    {
        UpdatePreferences(p => p with { Mount = choice });
        _ = coordinator.SetPulseGuiding(choice.UsesPulseGuiding);
        OnPropertyChanged(nameof(MountChoice));
    }

    /// <summary>Connects to the mount the user picked, or to the simulated one when the simulated star is on.</summary>
    public void ConnectMount()
    {
        services.Ui.VerifyAccess();
        if (IsClosing || IsReplaying || IsPickingDevice || !(UsesSimulatedStar || MountChoice is not null)) return;
        ForgetStarSyncs();
        IMountController controller = UsesSimulatedStar && source is SyntheticFrameSource star
            ? new SimulatedMount(delta =>
            {
                star.MoveStar(delta);
                return Task.CompletedTask;
            }, clock: services.MountClock)
            : services.CreateMount(MountChoice!);
        _ = coordinator.ConnectAsync(controller, UsesSimulatedStar, stopTracking: ObservingMode == ObservingMode.Day);
    }

    /// <summary>Stops the motors and disconnects.</summary>
    public void DisconnectMount()
    {
        services.Ui.VerifyAccess();
        ForgetStarSyncs();
        _ = coordinator.DisconnectAsync();
    }

    /// <summary>
    /// Moves the star on screen. Repeat the call every 0.25 seconds while the arrow is held: the mount stops by itself
    /// when the calls stop coming.
    /// </summary>
    /// <param name="direction">The direction on screen; null stops.</param>
    public void Jog(JogDirection? direction)
    {
        services.Ui.VerifyAccess();
        if (IsClosing) return;
        _ = coordinator.Jog(direction);
    }

    /// <summary>Sets the jog speed.</summary>
    /// <param name="rate">1 to 9; other values are brought into range.</param>
    public void SetJogRate(int rate)
    {
        services.Ui.VerifyAccess();
        int clamped = Math.Clamp(rate, SlewRate.Min, SlewRate.Max);
        UpdatePreferences(p => p with { JogRate = clamped });
        _ = coordinator.SetJogRate(clamped);
    }

    /// <summary>
    /// The user's stop: stops the mount, the focuser and whatever was moving them. The app recenters by itself again only after
    /// <see cref="SetKeepCentered"/> or <see cref="SetAutoRecenter"/> turns that on.
    /// </summary>
    public void StopMotion()
    {
        services.Ui.VerifyAccess();
        _ = coordinator.Stop();
        _ = focusing.StopAsync();
    }

    /// <summary>Learns how each axis moves the star, then recenters.</summary>
    public void CalibrateMount()
    {
        services.Ui.VerifyAccess();
        if (!IsClosing) _ = coordinator.Calibrate();
    }

    /// <summary>Goes on without a mount calibration until a mount is connected again; the user recenters the star.</summary>
    public void SkipMountCalibration()
    {
        services.Ui.VerifyAccess();
        skipsMountCalibration = true;
        OnPropertyChanged(nameof(OffersMountCalibration));
    }

    /// <summary>Forgets the mount calibration.</summary>
    public void ClearMountCalibration()
    {
        services.Ui.VerifyAccess();
        _ = ChangeMountCalibrationAsync(null, coordinator.ClearCalibration);
    }

    /// <summary>Puts the star back in the middle.</summary>
    public void Recenter()
    {
        services.Ui.VerifyAccess();
        if (!IsClosing) _ = coordinator.Recenter();
    }

    /// <summary>Recenters whenever the star drifts.</summary>
    /// <param name="enabled">Whether to.</param>
    public void SetKeepCentered(bool enabled)
    {
        services.Ui.VerifyAccess();
        _ = coordinator.SetKeepCentered(enabled);
    }

    /// <summary>Reads the axis positions into the log.</summary>
    public void ProbeMount()
    {
        services.Ui.VerifyAccess();
        _ = coordinator.ProbeAsync();
    }

    /// <summary>Changes between night and day. By day the star stands still, so the mount's tracking is turned off; at night it is turned on.</summary>
    /// <param name="mode">The mode.</param>
    public void SetObservingMode(ObservingMode mode)
    {
        services.Ui.VerifyAccess();
        UpdatePreferences(p => p with { ObservingMode = mode });
        OnPropertyChanged(nameof(ObservingMode));
        _ = coordinator.SetTrackingAsync(mode != ObservingMode.Day); // kept for a reconnect
    }

    /// <summary>
    /// Call when Windows says that the PC goes to sleep: once it sleeps nothing can stop a moving mount. Stops whatever
    /// moves the mount, turns Keep Centered off, and holds up the window for up to 1.5 seconds until the mount has
    /// confirmed, because Windows waits no longer than the call (and 2 seconds at most).
    /// </summary>
    public void PrepareForSleep()
    {
        services.Ui.VerifyAccess();
        if (IsClosing || sleepStop is { IsCompleted: false }) return; // Windows may tell a window twice
        if (Focuser.IsBusy) _ = focusing.StopAsync(); // it would also end by itself at the end of its move
        sleepStop = coordinator.StopForSleep();
        if (Mount.IsSimulated) return;
        try { sleepStop.Wait(TimeSpan.FromSeconds(SleepStopSeconds)); } // in real time, like Windows' limit
        catch (AggregateException) { } // the mount may still be moving, and the message says so
    }

    /// <summary>
    /// Call when the window closes or the app exits, and wait for it before letting the process end: once the link is
    /// gone nothing can stop a moving mount. Stops the motors, disconnects, stops the camera, ends a recording and
    /// saves. Afterwards the session changes nothing more. Further calls give the same task.
    /// </summary>
    /// <returns>What did not end cleanly within 5 seconds. Show <see cref="ShutdownProblems.Mount"/> before closing.</returns>
    public Task<ShutdownProblems> ShutdownAsync()
    {
        services.Ui.VerifyAccess();
        if (shutdown is not null) return shutdown;
        var done = new TaskCompletionSource<ShutdownProblems>(TaskCreationOptions.RunContinuationsAsynchronously);
        shutdown = done.Task;
        _ = CloseAsync(done);
        return shutdown;
    }

    /// <summary>The shutdown. Never faults.</summary>
    /// <param name="done">Completed with the result.</param>
    /// <returns>A task that completes when done.</returns>
    private async Task CloseAsync(TaskCompletionSource<ShutdownProblems> done)
    {
        // First, because the motors matter most. Nothing below may keep this from running, so each step fails alone.
        Task<bool> mountStopped = coordinator.DisconnectAsync();
        Task focuserStopped = focusing.DisconnectAsync(); // at worst it ends its move and stands still by itself
        Attempt(starsCancel.Cancel);
        Attempt(() => fieldCancel?.Cancel());
        Attempt(logger.EndSession);
        Attempt(Stop);
        _ = SetRecordingAsync(false); // it cannot throw here; only the files count, not the counter on screen
        Task<bool> recorded = Succeeds(recordingsEnded);
        Task<bool> cameraStopped = Succeeds(sourceCalls);
        Task<bool> saved = saver.FlushAsync();

        using var limit = new CancellationTokenSource();
        Task timeUp = Task.Delay(TimeSpan.FromSeconds(ShutdownSeconds), services.Time, limit.Token);
        await Task.WhenAny(Task.WhenAll(mountStopped, focuserStopped, recorded, cameraStopped, saved), timeUp);
        // What stopping the mount may have changed.
        if (!timeUp.IsCompleted) await Task.WhenAny(saved = saver.FlushAsync(), timeUp);
        limit.Cancel();

        ShutdownProblems problems = Unless(mountStopped, ShutdownProblems.Mount) | Unless(cameraStopped, ShutdownProblems.Camera)
            | Unless(recorded, ShutdownProblems.Recording) | Unless(saved, ShutdownProblems.Saving);
        coordinator.OnChange -= MountChanged;
        focusing.Changed -= FocuserChanged;
        done.SetResult(problems);

        // Runs a step and ignores its failure.
        static void Attempt(Action step)
        {
            try { step(); }
            catch (Exception e) when (e is not OutOfMemoryException) { } // a failing screen, for example
        }

        // Waits for some work. Returns whether it ended without an error.
        static async Task<bool> Succeeds(Task work)
        {
            try
            {
                await work;
                return true;
            }
            catch (Exception e) when (e is not OutOfMemoryException) { return false; }
        }

        // No problem when the work ended well; otherwise the given problem.
        static ShutdownProblems Unless(Task<bool> ended, ShutdownProblems problem) =>
            ended is { IsCompletedSuccessfully: true, Result: true } ? ShutdownProblems.None : problem;
    }

    /// <summary>The coordinator's state, calibration or log changed. Called on the UI thread, for every log line.</summary>
    private void MountChanged()
    {
        bool wasIdle = MountIsIdle, wasStopped = Mount.IsAutoRecenterStopped;
        if (coordinator.State.Connection.Kind == MountConnectionKind.Reconnecting && Mount.Connection.IsConnected) LoseStarSyncs();
        if (coordinator.State.Connection.IsConnected && Mount.Connection.Kind != MountConnectionKind.Reconnecting && !Mount.Connection.IsConnected) skipsMountCalibration = false;
        Mount = coordinator.State;
        if (Mount.IsAutoRecenterStopped && !wasStopped) SaveAutoRecenter(false); // also after a restart it waits for the user
        if (wasIdle != MountIsIdle)
        {
            ResetEstimate(); // measure only frames taken after the move
            ForgetField();
            RefreshGuidance();
        }
        if (!ReferenceEquals(coordinator.Log, MountLog)) UpdateMountLog();
        SaveMountCalibration();
    }

    /// <summary>Shows the log now, or a little later when it was just updated.</summary>
    private void UpdateMountLog()
    {
        if (logUpdateWaiting) return;
        double wait = lastLogUpdate + LogInterval - Elapsed;
        if (wait > 0)
        {
            logUpdateWaiting = true;
            _ = UpdateLaterAsync(TimeSpan.FromSeconds(wait));
            return;
        }
        lastLogUpdate = Elapsed;
        MountLog = coordinator.Log;

        // Shows the log after a delay, unless the session is closing.
        async Task UpdateLaterAsync(TimeSpan delay)
        {
            await Task.Delay(delay, services.Time);
            logUpdateWaiting = false;
            if (IsClosing) return;
            lastLogUpdate = Elapsed;
            MountLog = coordinator.Log;
        }
    }

    /// <summary>Saves a calibration the coordinator has learned, unless it may still hold an older one.</summary>
    private void SaveMountCalibration()
    {
        if (calibrationChanges > 0 || coordinator.Calibration == savedMountCalibration) return;
        MountCalibration? learned = coordinator.Calibration;
        savedMountCalibration = learned;
        UpdateActiveProfile(p => p with { MountCalibration = learned });
    }

    /// <summary>
    /// Changes the calibration in the active profile at once and in the coordinator when it gets to it. Never faults.
    /// </summary>
    /// <param name="calibration">What the calibration will be.</param>
    /// <param name="change">Asks the coordinator for the same change.</param>
    /// <returns>A task that completes when the coordinator has made it.</returns>
    private async Task ChangeMountCalibrationAsync(MountCalibration? calibration, Func<Task> change)
    {
        savedMountCalibration = calibration;
        UpdateActiveProfile(p => p with { MountCalibration = calibration });
        calibrationChanges++;
        bool changed = false;
        try
        {
            await change();
            changed = true;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { }
        calibrationChanges--;
        if (changed) SaveMountCalibration(); // one that finished just before the change
    }

    /// <summary>Recenters before a screw-calibration measurement, when the mount can. Frames taken while it moves are not measured.</summary>
    private void RecenterForScrewStep()
    {
        if (AutoRecenter && !IsClosing) _ = coordinator.RecenterByItself();
    }

    /// <summary>Finds the star in frames taken after this call.</summary>
    /// <returns>Where it is, or null when it was not found in time.</returns>
    internal async Task<StarFix?> MeasureStarAsync()
    {
        if (!fieldCapture.IsCompleted) await FieldCaptureEnded(); // no frames come before that
        if (IsClosing) return null;
        var waiter = (From: framesDequeued + FreshFrames, Done: new TaskCompletionSource<StarFix?>(TaskCreationOptions.RunContinuationsAsynchronously));
        starWaiters.Add(waiter);
        using var limit = new CancellationTokenSource();
        // A camera that needs seconds for a picture gets the time for the new frames, with one to spare.
        double frames = FramesPerSecond > 0 ? (FreshFrames + 1) / FramesPerSecond : 0;
        Task timeout = Task.Delay(TimeSpan.FromSeconds(Math.Max(3 + 4 * CameraSettings.ExposureDuration, frames)), services.Time, limit.Token);
        Task first = await Task.WhenAny(waiter.Done.Task, timeout);
        limit.Cancel();
        starWaiters.Remove(waiter);
        return first == waiter.Done.Task ? await waiter.Done.Task : null;
    }

    /// <summary>Hands a frame's star position to those waiting for one and to the coordinator.</summary>
    /// <param name="result">The analysis.</param>
    /// <param name="frame">The frame's number.</param>
    private void ReportStar(AnalysisResult result, int frame)
    {
        if (IsReplaying) return; // no mount may follow a recorded star
        StarFix? fix = result.StarOffsetFromFrameCenter is { } offset ? new StarFix(offset, result.ImageWidth, result.ImageHeight) : null;
        if (fix is not null)
        {
            foreach (var (from, done) in starWaiters)
                if (frame >= from) done.TrySetResult(fix);
        }
        _ = coordinator.Observe(fix, AutoRecenter && IsCollimating && !Focuser.IsBusy ? CollimatingRecenterBeyond : null);
    }
}
