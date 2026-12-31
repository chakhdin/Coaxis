// Coaxis.ViewModels/ScopeSession.Focuser.cs
// Purpose:
//   The session's focus: which side the star is on, whether it has the right size, and the motor focuser.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Coaxis.Core;

namespace Coaxis.ViewModels;

/// <content>The side of focus and the motor focuser.</content>
public sealed partial class ScopeSession
{
    /// <summary>Pictures of the star that one measurement of its size takes.</summary>
    private const int SizeSamples = 5;

    /// <summary>
    /// Pictures after which a measurement of the star's size ends without a star. Auto exposure needs some of them to get
    /// from a small bright star to a large faint one.
    /// </summary>
    private const int SizeFrames = 25;

    /// <summary>The least time to wait for those pictures, seconds.</summary>
    private const double SizeSeconds = 15;

    /// <summary>Drives the focuser.</summary>
    private readonly FocuserCoordinator focusing;

    /// <summary>Follows the size of the star.</summary>
    private readonly DefocusMonitor defocus = new();

    /// <summary>Measurements of the star's size that wait for pictures.</summary>
    private readonly List<SizeWaiter> sizeWaiters = new();

    /// <summary>
    /// The side the user named, or the last one that the focuser showed. It stands until something may have changed it.
    /// </summary>
    private FocusSide? lastSide;

    /// <summary>Backs <see cref="Focuser"/>.</summary>
    private FocuserState focuser = new();

    /// <summary>The motor focuser's connection, position and activity.</summary>
    public FocuserState Focuser { get => focuser; private set => SetProperty(ref focuser, value); }

    /// <summary>The side of focus that the star is on; null until the app has found it or the user has named it.</summary>
    public FocusSide? FocusSide => Focuser.Side ?? lastSide;

    /// <summary>The side of focus that the screw calibration in use was made on, or null.</summary>
    internal FocusSide? CalibratedSide => ActiveScrewCalibration?.Side;

    /// <summary>The side of focus that the screw calibration in use needs; null when there is none or it fits both.</summary>
    private FocusSide? NeededSide => ActiveScrewCalibration is { FitsBothSides: false } c ? c.Side : null;

    /// <summary>The focuser the user picked, or null. The simulated star has its own.</summary>
    public FocuserChoice? FocuserChoice => preferences.Focuser;

    /// <summary>True when the focuser may be changed: none is connected or being connected, and ASCOM's dialog is not open.</summary>
    public bool CanChooseFocuser => !IsPickingDevice && Focuser.Connection is FocuserConnection.Disconnected or FocuserConnection.Failed;

    /// <summary>True when there is a focuser to connect to and none is connected; not during a replay.</summary>
    public bool CanConnectFocuser => !IsReplaying && CanChooseFocuser && (UsesSimulatedStar || FocuserChoice is not null);

    /// <summary>
    /// True when the user may move the focuser: not while it is busy, nor during the screw calibration, whose measurements
    /// must all be made at one focus.
    /// </summary>
    public bool CanMoveFocuser => !IsClosing && Focuser is { IsConnected: true, IsBusy: false } && calibrator is null or { Phase.Kind: CalibrationPhaseKind.Failed };

    /// <summary>True when the app can defocus the star by itself.</summary>
    public bool CanDefocus => CanMoveFocuser && MountIsIdle && AnalysisMode == AnalysisMode.Coarse && LatestResult is not null;

    /// <summary>True when the screw calibration can start: at a known side of focus, with a star of the right size that stands still, and not from a recording.</summary>
    public bool CanCalibrateScrews => !IsReplaying && FocusSide is not null && SizeNeed == FocusNeed.None && !Focuser.IsBusy;

    /// <summary>The side of focus that the simulated star is on; null for a real one.</summary>
    internal FocusSide? SimulatedSide =>
        UsesSimulatedStar && source is SyntheticFrameSource star ? star.Scene.Defocus < 0 ? Core.FocusSide.Inside : Core.FocusSide.Outside : null;

    /// <summary>The steps of the user's large and small moves.</summary>
    internal (int Large, int Small) FocuserSteps => focusing.Steps;

    /// <summary>True when neither the mount nor the focuser is changing the picture.</summary>
    private bool IsStill => MountIsIdle && !Focuser.IsBusy;

    /// <summary>The star's size is wrong for measuring; only for a defocused star.</summary>
    private FocusNeed SizeNeed => AnalysisMode == AnalysisMode.Coarse ? defocus.Need ?? FocusNeed.None : FocusNeed.None;

    /// <summary>The user says on which side of focus the star is. This also corrects what the focuser showed.</summary>
    /// <param name="side">The side.</param>
    public void SetFocusSide(FocusSide side)
    {
        services.Ui.VerifyAccess();
        FocusSide? before = FocusSide;
        if (side == before || Focuser.IsBusy) return;
        focusing.ForgetFocus(); // the star was focused in another way since
        lastSide = side;
        SideChanged(before);
    }

    /// <summary>Picks the focuser to connect to. Ignored while <see cref="CanChooseFocuser"/> is false.</summary>
    /// <param name="choice">The focuser.</param>
    /// <exception cref="ArgumentNullException">When <paramref name="choice"/> is null.</exception>
    public void ChooseFocuser(FocuserChoice choice)
    {
        services.Ui.VerifyAccess();
        ArgumentNullException.ThrowIfNull(choice);
        if (IsClosing || !CanChooseFocuser) return;
        UpdatePreferences(p => p with { Focuser = choice });
        OnPropertyChanged(nameof(FocuserChoice));
    }

    /// <summary>Lets the user pick a focuser in ASCOM's own dialog. Does nothing while such a dialog is open.</summary>
    /// <returns>What went wrong, or null. The task never faults.</returns>
    public Task<string?> PickAscomFocuserAsync() => PickAscomAsync(
        () => services.PickAscomFocuser(FocuserChoice is { Kind: DriverKind.Ascom } c ? c.Address : null),
        picked => ChooseFocuser(new FocuserChoice(DriverKind.Ascom, picked, 0, picked)));

    /// <summary>Lists the Alpaca focusers of a server or of the network.</summary>
    /// <param name="address">The server's address; null or blank for the whole network.</param>
    /// <returns>The focusers, and what went wrong or null. The task never faults.</returns>
    public async Task<(IReadOnlyList<FocuserChoice> Found, string? Problem)> FindAlpacaFocusersAsync(string? address)
    {
        services.Ui.VerifyAccess();
        try { return (await services.FindAlpacaFocusers(address, starsCancel.Token), null); }
        catch (Exception e) when (e is not OutOfMemoryException) { return (Array.Empty<FocuserChoice>(), e.Message); }
    }

    /// <summary>Connects to the focuser the user picked, or to the simulated one when the simulated star is on.</summary>
    public void ConnectFocuser()
    {
        services.Ui.VerifyAccess();
        if (IsClosing || !CanConnectFocuser) return;
        if (UsesSimulatedStar && source is SyntheticFrameSource star) _ = focusing.ConnectAsync(new SimulatedFocuser(star, services.MountClock));
        else if (FocuserChoice is { } choice) _ = focusing.ConnectAsync(services.CreateFocuser(choice));
    }

    /// <summary>Stops the focuser and disconnects.</summary>
    public void DisconnectFocuser()
    {
        services.Ui.VerifyAccess();
        _ = focusing.DisconnectAsync();
    }

    /// <summary>Moves the focuser. Ignored while <see cref="CanMoveFocuser"/> is false.</summary>
    /// <param name="steps">How far; positive is out.</param>
    public void MoveFocuser(int steps)
    {
        services.Ui.VerifyAccess();
        if (CanMoveFocuser) _ = focusing.MoveByAsync(steps);
    }

    /// <summary>Brings the star to the right size with the focuser. Ignored while <see cref="CanDefocus"/> is false.</summary>
    /// <param name="side">
    /// The side of focus; null for the one that is still to be compared, or that the screw calibration needs, or else the one the star is on.
    /// </param>
    public void Defocus(FocusSide? side = null)
    {
        services.Ui.VerifyAccess();
        if (CanDefocus) _ = focusing.DefocusAsync(side ?? (MeasuredSide is { } measured ? Opposite(measured) : NeededSide), Telescope.Type == TelescopeType.Rc);
    }

    /// <summary>The focuser's state changed. Called on the UI thread.</summary>
    private void FocuserChanged()
    {
        FocuserState before = Focuser, now = focusing.State;
        FocusSide? sideBefore = FocusSide;
        bool hasMoved = now.IsConnected ? before.IsConnected && now.Position != before.Position : before.IsBusy && before.IsConnected;
        if (now.Side is not null) lastSide = now.Side;
        // A disconnect alone leaves the star where it was.
        else if (hasMoved || (now.IsConnected && before.Side is not null)) lastSide = null;
        Focuser = now;
        if (before.IsBusy != now.IsBusy)
        {
            calibrator = null; // its measurements must all be made at one focus
            ResetEstimate(); // measure only frames taken after the move
            ForgetField();
            defocus.Reset();
            calibrationMonitor.Restart(); // a star of another size gives another reading
            RefreshGuidance();
        }
        SideChanged(sideBefore);
    }

    /// <summary>The star may be anywhere now: another telescope or camera is in use.</summary>
    private void ForgetFocusSide()
    {
        FocusSide? before = FocusSide;
        ForgetFirstSide();
        if (Focuser.Activity != FocuserActivity.Idle) _ = focusing.StopAsync();
        focusing.ForgetFocus();
        lastSide = null;
        defocus.Reset();
        SideChanged(before);
    }

    /// <summary>Starts the measurements over when the side of focus has changed: readings of the two sides must not mix.</summary>
    /// <param name="before">The side before.</param>
    private void SideChanged(FocusSide? before)
    {
        if (FocusSide == before) return;
        OnPropertyChanged(nameof(FocusSide));
        calibrator = null;
        calibrationMonitor.Restart();
        ResetEstimate();
        ForgetField();
        detector.Reset();
        RefreshGuidance();
    }

    /// <summary>Follows the size of the star in a frame, and hands it to whoever waits for it.</summary>
    /// <param name="result">The analysis.</param>
    /// <param name="frame">The frame's number.</param>
    private void FollowSize(AnalysisResult result, int frame)
    {
        foreach (SizeWaiter waiter in sizeWaiters) waiter.Add(frame, DefocusMonitor.SizeOf(result));
        if (result.Mode != AnalysisMode.Coarse || !IsStill) return;
        FocusNeed? before = defocus.Need;
        defocus.Add(result);
        if (SizeNeed != FocusNeed.None) calibrator = null; // its measurements must all be made at one focus
        // Without a focuser that knows the way, a star may go through focus unseen while it is small. So ask again when it
        // becomes small, and also when it grows again, because the user may have named the side in between.
        bool wasClose = before == FocusNeed.TooClose, isClose = defocus.Need == FocusNeed.TooClose;
        if (before is null || wasClose == isClose || Focuser.Side is not null) return;
        FocusSide? side = FocusSide;
        lastSide = null;
        SideChanged(side);
    }

    /// <summary>Measures the star's size in frames taken after this call.</summary>
    /// <param name="token">Cancels it.</param>
    /// <returns>The size, or null when there is no star.</returns>
    /// <exception cref="FocusingException">When no frames arrive.</exception>
    private async Task<StarSize?> MeasureSizeAsync(CancellationToken token)
    {
        var waiter = new SizeWaiter(framesDequeued + FreshFrames);
        sizeWaiters.Add(waiter);
        try
        {
            double frames = FramesPerSecond > 0 ? 1.5 * (FreshFrames + SizeFrames) / FramesPerSecond : 0;
            await waiter.Done.WaitAsync(TimeSpan.FromSeconds(Math.Max(SizeSeconds, frames)), services.Time, token);
        }
        catch (TimeoutException) when (waiter.Seen > 0) { } // slow; what there is must do
        catch (TimeoutException) { throw new FocusingException(Texts.Get("FocuserNoPicture")); }
        finally { sizeWaiters.Remove(waiter); }
        return waiter.Size;
    }

    /// <summary>Collects the sizes of the star in some frames.</summary>
    /// <param name="from">The number of the first frame that counts.</param>
    private sealed class SizeWaiter(int from)
    {
        /// <summary>The sizes seen.</summary>
        private readonly List<StarSize> sizes = new();

        /// <summary>Completed when there are enough frames.</summary>
        private readonly TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Completes when there are enough frames.</summary>
        public Task Done => done.Task;

        /// <summary>The frames that counted.</summary>
        public int Seen { get; private set; }

        /// <summary>The middle size, or null when most of the needed frames show no star.</summary>
        public StarSize? Size => sizes.Count <= SizeSamples / 2 ? null : sizes.OrderBy(s => s.Radius).ElementAt(sizes.Count / 2);

        /// <summary>Adds a frame.</summary>
        /// <param name="frame">Its number.</param>
        /// <param name="size">The star's size in it, or null.</param>
        public void Add(int frame, StarSize? size)
        {
            if (frame < from || done.Task.IsCompleted) return;
            Seen++;
            if (size is { } s) sizes.Add(s);
            if (sizes.Count == SizeSamples || Seen == SizeFrames) done.SetResult();
        }
    }
}
