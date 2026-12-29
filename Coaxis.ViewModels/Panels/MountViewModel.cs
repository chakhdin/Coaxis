// Coaxis.ViewModels/Panels/MountViewModel.cs
// Purpose:
//   The mount panel: picking a mount, connecting, moving, centering and the protocol log.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using Coaxis.Core;
using CommunityToolkit.Mvvm.Input;

namespace Coaxis.ViewModels.Panels;

/// <summary>The mount panel and the arrows over the picture.</summary>
public sealed class MountViewModel : PanelViewModel
{
    /// <summary>Explains the centering switches.</summary>
    public static string CenteringText => Texts.Get("MountNoteCentering");

    /// <summary>Explains the star guide's button.</summary>
    public static string StarsText => Texts.Get("MountNoteStars");

    /// <summary>How often a held arrow repeats. The mount stops by itself when the repeats stop coming.</summary>
    private static readonly TimeSpan JogRepeat = TimeSpan.FromMilliseconds(250);

    /// <summary>The most log lines shown.</summary>
    private const int LogLength = 60;

    /// <summary>The held arrow, or null.</summary>
    private CancellationTokenSource? held;

    /// <summary>Backs <see cref="LogLines"/>.</summary>
    private IReadOnlyList<MountLogEntry> logLines = Array.Empty<MountLogEntry>();

    /// <summary>Creates the panel.</summary>
    /// <param name="session">The session.</param>
    public MountViewModel(ScopeSession session)
        : base(session, nameof(ScopeSession.Mount), nameof(ScopeSession.MountChoice), nameof(ScopeSession.MountLog), nameof(ScopeSession.UsesSimulatedStar), nameof(ScopeSession.AutoRecenter),
            nameof(ScopeSession.IsPickingDevice), nameof(ScopeSession.Replay), nameof(ScopeSession.Focuser))
    {
        Jogging = session.Jog;
        PickAscomCommand = Add(new AsyncRelayCommand(PickAscomAsync, () => CanChoose));
        FindAlpacaCommand = Add(new AsyncRelayCommand(FindAlpacaAsync, () => CanChoose));
        ConnectCommand = Command(session.ConnectMount, () => session.CanConnectMount);
        DisconnectCommand = Command(session.DisconnectMount, () => Mount.Connection.Kind is MountConnectionKind.Connected or MountConnectionKind.Reconnecting);
        StopCommand = Command(() =>
        {
            EndJog(); // an arrow still held must not start the mount again
            session.StopMotion();
        });
        CalibrateCommand = Command(session.CalibrateMount, () => IsConnected && !IsBusy);
        RecenterCommand = Command(session.Recenter, () => IsConnected && !IsBusy && IsCalibrated);
        RecenterOrStopCommand = Command(() => { if (IsRecentering) session.StopMotion(); else session.Recenter(); }, () => IsConnected && IsCalibrated);
        ClearCalibrationCommand = Command(session.ClearMountCalibration, () => IsConnected && IsCalibrated && !IsBusy);
        ProbeCommand = Command(session.ProbeMount, () => IsConnected);
    }

    /// <summary>The connection.</summary>
    public string ConnectionTitle => TitleOf(Mount);

    /// <summary>The picked mount's name, or that there is none yet.</summary>
    public string ChosenMount => Session.MountChoice is { } m ? Texts.Format("MountChosen", m.Name) : Texts.Get("MountNoneChosen");

    /// <summary>Whether to show how a mount is picked: not for the simulated one, nor while connected.</summary>
    public bool ShowsChoice => !Session.UsesSimulatedStar && Mount.Connection.Kind is (MountConnectionKind.Disconnected or MountConnectionKind.Failed);

    /// <summary>Whether a mount can be picked now: not while ASCOM's dialog is open either.</summary>
    public bool CanChoose => !Session.UsesSimulatedStar && Session.CanChooseMount;

    /// <summary>The Alpaca server's address as typed; blank searches the network.</summary>
    public string AlpacaAddress { get; set; } = "";

    /// <summary>The Alpaca mounts found last.</summary>
    public IReadOnlyList<MountChoice> FoundMounts { get; private set; } = Array.Empty<MountChoice>();

    /// <summary>How picking a mount went, or null.</summary>
    public string? ChoiceMessage { get; private set; }

    /// <summary>The found mount that is picked, or null; setting it picks one.</summary>
    public MountChoice? SelectedMount
    {
        get => FoundMounts.FirstOrDefault(m => m.IsSameMount(Session.MountChoice));
        set { if (value is not null && !value.IsSameMount(Session.MountChoice)) Session.ChooseMount(value); }
    }

    /// <summary>The connected mount's name or what went wrong, or null.</summary>
    public string? ConnectionDetail => DetailOf(Mount);

    /// <summary>How to connect.</summary>
    public string ConnectionHint => Mount.IsSimulated || Session.UsesSimulatedStar
        ? Texts.Get("MountHintSimulated")
        : Texts.Get("MountHintConnect");

    /// <summary>True when the mount can be moved.</summary>
    public bool IsConnected => Mount.Connection.IsConnected;

    /// <summary>True while a connection is being made.</summary>
    public bool IsConnecting => Mount.Connection.Kind is MountConnectionKind.Connecting or MountConnectionKind.Reconnecting;

    /// <summary>The disconnect button: "Cancel" while reconnecting.</summary>
    public string DisconnectTitle => Mount.Connection.Kind == MountConnectionKind.Reconnecting ? Texts.Get("MountCancel") : Texts.Get("MountDisconnect");

    /// <summary>Why the mount needs the user's attention, or null.</summary>
    public string? Problem => IsConnected ? ProblemOf(Mount) : null;

    /// <summary>Whether pulse guiding is offered, because the driver cannot move the axes as needed.</summary>
    public bool OffersPulseGuiding => IsConnected && Mount.OffersPulseGuiding;

    /// <summary>Whether the mount is moved by pulse guiding.</summary>
    public bool UsesPulseGuiding
    {
        get => Mount.UsesPulseGuiding;
        set { if (value != Mount.UsesPulseGuiding) Session.SetPulseGuiding(value); }
    }

    /// <summary>
    /// The mount's last message, or null. After a stop <see cref="Problem"/> says why the mount was stopped, and this what
    /// else is wrong. Without a connection there is no <see cref="Problem"/>, so the message is always shown.
    /// </summary>
    public string? Message => Mount.StopReason is null || !IsConnected ? Mount.Message : FaultOf(Mount);

    /// <summary>Whether the large Stop button is shown: whenever there is a mount or a focuser to stop.</summary>
    public bool CanStop => Session.Focuser.IsConnected || Mount.Connection.Kind is MountConnectionKind.Connected or MountConnectionKind.Connecting or MountConnectionKind.Reconnecting;

    /// <summary>True while anything moves the mount or the focuser, and until it has confirmed that it stopped.</summary>
    public bool IsMoving => Session.Focuser.IsBusy || Mount.Activity.Kind != MountActivityKind.Idle || Mount.Stopping != MountStopping.None || Mount.WasLostWhileMoving;

    /// <summary>True while an arrow moves the mount or it comes to a stop. Shown beside the arrows' title, so that they stay in place.</summary>
    public bool IsJogging => Mount.Activity.Kind == MountActivityKind.Jogging
        || (Mount.Activity.Kind == MountActivityKind.Idle && Mount.Stopping == MountStopping.Asked);

    /// <summary>True while the app itself moves the mount: calibrating, recentering, searching or slewing.</summary>
    public bool IsAutomating => Mount.Activity.Kind is not (MountActivityKind.Idle or MountActivityKind.Jogging);

    /// <summary>What the mount is doing; empty when idle.</summary>
    public string Activity => TextOf(Mount);

    /// <summary>Whether the app knows how the axes move the star.</summary>
    public bool IsCalibrated => Mount.IsCalibrated;

    /// <summary>The calibrate button's title.</summary>
    public string CalibrateTitle => IsCalibrated ? Texts.Get("MountRecalibrate") : Texts.Get("MountCalibrate");

    /// <summary>What the arrows do.</summary>
    public string MoveHint => IsCalibrated
        ? Texts.Get("MountMoveHint")
        : Texts.Get("MountMoveHintUncalibrated");

    /// <summary>The arrows' speed, 1 to 9.</summary>
    public int JogRate
    {
        get => Mount.JogRate;
        set { if (value != Mount.JogRate) Session.SetJogRate(value); }
    }

    /// <summary>Whether the star is recentered whenever it drifts. Needs the calibration.</summary>
    public bool KeepCentered
    {
        get => Mount.KeepCentered;
        set { if (value != Mount.KeepCentered) Session.SetKeepCentered(value); }
    }

    /// <summary>Whether the star is recentered while collimating. Needs the calibration.</summary>
    public bool AutoRecenter
    {
        get => Session.AutoRecenter;
        set => Session.SetAutoRecenter(value);
    }

    /// <summary>The title of the button over the picture.</summary>
    public string RecenterOrStopTitle => IsRecentering ? Texts.Get("MountStop") : Texts.Get("MountRecenter");

    /// <summary>What a screen reader says for the button over the picture.</summary>
    public string RecenterOrStopName => IsRecentering ? Texts.Get("MountStopRecentering") : Texts.Get("MountRecenterStar");

    /// <summary>"12 messages".</summary>
    public string LogTitle => Texts.Format("MountLogTitle", Session.MountLog.Count);

    /// <summary>The newest log lines, newest first; show each with <see cref="Display.LogLine"/>.</summary>
    public IReadOnlyList<MountLogEntry> LogLines => Keep(ref logLines, Session.MountLog.TakeLast(LogLength).Reverse());

    /// <summary>Picks a mount in ASCOM's own dialog.</summary>
    public IAsyncRelayCommand PickAscomCommand { get; }

    /// <summary>Looks for Alpaca mounts.</summary>
    public IAsyncRelayCommand FindAlpacaCommand { get; }

    /// <summary>Connects.</summary>
    public IRelayCommand ConnectCommand { get; }

    /// <summary>Disconnects, or gives up reconnecting.</summary>
    public IRelayCommand DisconnectCommand { get; }

    /// <summary>Stops the mount and the focuser; always on.</summary>
    public IRelayCommand StopCommand { get; }

    /// <summary>Learns how the axes move the star.</summary>
    public IRelayCommand CalibrateCommand { get; }

    /// <summary>Puts the star in the middle.</summary>
    public IRelayCommand RecenterCommand { get; }

    /// <summary>Puts the star in the middle, or stops doing so.</summary>
    public IRelayCommand RecenterOrStopCommand { get; }

    /// <summary>Forgets the calibration.</summary>
    public IRelayCommand ClearCalibrationCommand { get; }

    /// <summary>Reads the positions into the log.</summary>
    public IRelayCommand ProbeCommand { get; }

    /// <summary>Sends a jog; tests listen in.</summary>
    internal Action<JogDirection?> Jogging { get; set; }

    /// <summary>The mount's state.</summary>
    private MountState Mount => Session.Mount;

    /// <summary>True while the mount moves by itself.</summary>
    private bool IsBusy => IsRecentering || Mount.Activity.Kind == MountActivityKind.Calibrating || Mount.Stopping == MountStopping.NotConfirmed;

    /// <summary>True while the mount brings the star to the middle or goes to one.</summary>
    private bool IsRecentering => Mount.Activity.Kind is MountActivityKind.Recentering or MountActivityKind.Searching or MountActivityKind.Slewing;

    /// <summary>An arrow is pressed: moves the star until <see cref="EndJog"/>. Another arrow takes its place.</summary>
    /// <param name="direction">The arrow.</param>
    public void BeginJog(JogDirection direction)
    {
        if (IsDisposed) return;
        held?.Cancel();
        held = new CancellationTokenSource();
        _ = RepeatAsync(direction, held.Token);
    }

    /// <summary>The arrow is released, or its release was lost (the window lost focus). Does nothing when none is held.</summary>
    public void EndJog()
    {
        if (held is null) return;
        held.Cancel();
        held = null;
        Jogging(null);
    }

    /// <inheritdoc/>
    public override void Dispose()
    {
        EndJog();
        base.Dispose();
    }

    /// <summary>The connection's title.</summary>
    /// <param name="mount">The state.</param>
    /// <returns>The text.</returns>
    internal static string TitleOf(MountState mount) => mount.Connection.Kind switch
    {
        MountConnectionKind.Connecting => Texts.Get("MountConnecting"),
        MountConnectionKind.Reconnecting => Texts.Get("MountReconnecting"),
        MountConnectionKind.Connected => mount.IsSimulated ? Texts.Get("MountSimulated") : Texts.Get("MountConnected"),
        MountConnectionKind.Failed => Texts.Get("MountConnectionFailed"),
        _ => Texts.Get("MountNotConnected"),
    };

    /// <summary>The connection's detail.</summary>
    /// <param name="mount">The state.</param>
    /// <returns>The text, or null.</returns>
    internal static string? DetailOf(MountState mount) => mount.Connection.Kind switch
    {
        MountConnectionKind.Connected => mount.IsSimulated ? null : mount.Connection.Text,
        MountConnectionKind.Failed or MountConnectionKind.Reconnecting => mount.Connection.Text,
        _ => null,
    };

    /// <summary>What is wrong with the mount.</summary>
    /// <param name="mount">The state.</param>
    /// <returns>The text, or null when all is well.</returns>
    internal static string? ProblemOf(MountState mount) => mount.Connection.Kind == MountConnectionKind.Reconnecting
            ? mount.WasLostWhileMoving || mount.Stopping == MountStopping.NotConfirmed ? Texts.Format("MountLostMoving", mount.Connection.Text) : Texts.Format("MountLost", mount.Connection.Text)
        : mount.Connection.Kind == MountConnectionKind.Failed ? mount.Connection.Text
        : !mount.Connection.IsConnected ? null
        : mount.Stopping == MountStopping.NotConfirmed ? MountCoordinator.MayBeMoving
        : mount.StopReason is { } reason ? Texts.Format("MountRecenteringStopped", reason)
        : FaultOf(mount);

    /// <summary>What keeps a connected mount from recentering, apart from a stop.</summary>
    /// <param name="mount">The state.</param>
    /// <returns>The text, or null when nothing does.</returns>
    private static string? FaultOf(MountState mount) =>
        !mount.CanMoveAxes ? mount.OffersPulseGuiding ? Texts.Get("MountOffersPulses") : Texts.Get("MountCannotMove")
        : mount.IsTrackingLost ? Texts.Get("MountNotTracking")
        : mount.CalibrationProblem.Text();

    /// <summary>What a mount is doing.</summary>
    /// <param name="mount">The state.</param>
    /// <returns>The text; empty when idle.</returns>
    internal static string TextOf(MountState mount) =>
        mount.Activity.Kind == MountActivityKind.Idle && mount.Stopping != MountStopping.None ? Texts.Get("MountActivityStopping") : TextOf(mount.Activity);

    /// <summary>What an activity is called.</summary>
    /// <param name="activity">The activity.</param>
    /// <returns>The text; empty when idle.</returns>
    internal static string TextOf(MountActivity activity) => activity.Kind switch
    {
        MountActivityKind.Jogging => Texts.Get("MountActivityMoving"),
        MountActivityKind.Calibrating => Texts.Format("MountActivityCalibrating", activity.Text),
        MountActivityKind.Recentering => Texts.Format("MountActivityRecentering", activity.Number),
        MountActivityKind.Searching => Texts.Format("MountActivitySearching", activity.Number, activity.Of),
        MountActivityKind.Slewing => Texts.Format("MountActivitySlewing", activity.Text),
        _ => "",
    };

    /// <summary>Picks a mount in ASCOM's own dialog.</summary>
    /// <returns>A task that completes when the dialog has closed; it never faults.</returns>
    private async Task PickAscomAsync()
    {
        ChoiceMessage = await Session.PickAscomMountAsync();
        Refresh();
    }

    /// <summary>Looks for Alpaca mounts, and picks the only one found.</summary>
    /// <returns>A task that completes when the search has ended; it never faults.</returns>
    private async Task FindAlpacaAsync()
    {
        ChoiceMessage = Texts.Get("MountSearching");
        Refresh();
        (IReadOnlyList<MountChoice> found, string? problem) = await Session.FindAlpacaMountsAsync(AlpacaAddress);
        if (IsDisposed) return;
        FoundMounts = found;
        ChoiceMessage = problem ?? (found.Count == 0 ? Texts.Get("MountNoneFound") : null);
        if (found.Count == 1) SelectedMount = found[0];
        Refresh();
    }

    /// <summary>Repeats a jog until cancelled. Never faults.</summary>
    /// <param name="direction">The arrow.</param>
    /// <param name="token">Ends it.</param>
    /// <returns>A task that completes when it has ended.</returns>
    private async Task RepeatAsync(JogDirection direction, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                Jogging(direction);
                await Task.Delay(JogRepeat, Session.Time, token);
            }
        }
        catch (OperationCanceledException) { }
    }
}
