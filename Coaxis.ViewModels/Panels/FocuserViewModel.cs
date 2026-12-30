// Coaxis.ViewModels/Panels/FocuserViewModel.cs
// Purpose:
//   The focuser panel: the side of focus, picking a focuser, connecting, moving and defocusing the star.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Coaxis.Core;
using CommunityToolkit.Mvvm.Input;

namespace Coaxis.ViewModels.Panels;

/// <summary>The focuser panel.</summary>
public sealed class FocuserViewModel : PanelViewModel
{
    /// <summary>Creates the panel.</summary>
    /// <param name="session">The session.</param>
    public FocuserViewModel(ScopeSession session)
        : base(session, nameof(ScopeSession.Focuser), nameof(ScopeSession.FocuserChoice), nameof(ScopeSession.FocusSide), nameof(ScopeSession.UsesSimulatedStar),
            nameof(ScopeSession.IsPickingDevice), nameof(ScopeSession.Replay), nameof(ScopeSession.Guidance), nameof(ScopeSession.Mount), nameof(ScopeSession.LatestResult))
    {
        PickAscomCommand = Add(new AsyncRelayCommand(PickAscomAsync, () => CanChoose));
        FindAlpacaCommand = Add(new AsyncRelayCommand(FindAlpacaAsync, () => CanChoose));
        ConnectCommand = Command(session.ConnectFocuser, () => session.CanConnectFocuser);
        DisconnectCommand = Command(session.DisconnectFocuser, () => Focuser.Connection is FocuserConnection.Connected or FocuserConnection.Connecting);
        InsideCommand = Command(() => session.SetFocusSide(FocusSide.Inside), () => !Focuser.IsBusy && session.FocusSide != FocusSide.Inside);
        OutsideCommand = Command(() => session.SetFocusSide(FocusSide.Outside), () => !Focuser.IsBusy && session.FocusSide != FocusSide.Outside);
        InCommand = Command(() => session.MoveFocuser(-session.FocuserSteps.Large), () => session.CanMoveFocuser);
        InSlightlyCommand = Command(() => session.MoveFocuser(-session.FocuserSteps.Small), () => session.CanMoveFocuser);
        OutSlightlyCommand = Command(() => session.MoveFocuser(session.FocuserSteps.Small), () => session.CanMoveFocuser);
        OutCommand = Command(() => session.MoveFocuser(session.FocuserSteps.Large), () => session.CanMoveFocuser);
        DefocusCommand = Command(() => session.Defocus(), () => session.CanDefocus);
        OtherSideCommand = Command(() => session.Defocus(session.FocusSide == FocusSide.Inside ? FocusSide.Outside : FocusSide.Inside),
            () => session.CanDefocus && session.FocusSide is not null);
    }

    /// <summary>The side of focus that the star is on.</summary>
    public string SideText => Session.FocusSide switch
    {
        FocusSide.Inside => Texts.Get("FocuserSideInside"),
        FocusSide.Outside => Texts.Get("FocuserSideOutside"),
        _ => Texts.Get("FocuserSideUnknown"),
    };

    /// <summary>The connection.</summary>
    public string ConnectionTitle => Focuser.Connection switch
    {
        FocuserConnection.Connecting => Texts.Get("MountConnecting"),
        FocuserConnection.Connected => Focuser.Name.Length > 0 ? Focuser.Name : Texts.Get("FocuserConnected"),
        FocuserConnection.Failed => Texts.Get("MountConnectionFailed"),
        _ => Texts.Get("MountNotConnected"),
    };

    /// <summary>The picked focuser's name, or that there is none yet.</summary>
    public string ChosenFocuser => Session.FocuserChoice is { } f ? Texts.Format("FocuserChosen", f.Name) : Texts.Get("FocuserNoneChosen");

    /// <summary>Whether to show how a focuser is picked: not for the simulated one, nor while connected.</summary>
    public bool ShowsChoice => !Session.UsesSimulatedStar && Focuser.Connection is FocuserConnection.Disconnected or FocuserConnection.Failed;

    /// <summary>Whether a focuser can be picked now: not while ASCOM's dialog is open either.</summary>
    public bool CanChoose => !Session.UsesSimulatedStar && Session.CanChooseFocuser;

    /// <summary>The Alpaca server's address as typed; blank searches the network.</summary>
    public string AlpacaAddress { get; set; } = "";

    /// <summary>The Alpaca focusers found last.</summary>
    public IReadOnlyList<FocuserChoice> FoundFocusers { get; private set; } = Array.Empty<FocuserChoice>();

    /// <summary>How picking a focuser went, or null.</summary>
    public string? ChoiceMessage { get; private set; }

    /// <summary>The found focuser that is picked, or null; setting it picks one.</summary>
    public FocuserChoice? SelectedFocuser
    {
        get => FoundFocusers.FirstOrDefault(f => f.IsSameFocuser(Session.FocuserChoice));
        set { if (value is not null && !value.IsSameFocuser(Session.FocuserChoice)) Session.ChooseFocuser(value); }
    }

    /// <summary>What a focuser is for, and how to connect.</summary>
    public string ConnectionHint => Session.UsesSimulatedStar ? Texts.Get("FocuserHintSimulated") : Texts.Get("FocuserHintConnect");

    /// <summary>True when the focuser can be moved.</summary>
    public bool IsConnected => Focuser.IsConnected;

    /// <summary>True while a connection is being made.</summary>
    public bool IsConnecting => Focuser.Connection == FocuserConnection.Connecting;

    /// <summary>True while the focuser moves or may move.</summary>
    public bool IsMoving => Focuser.IsBusy;

    /// <summary>What went wrong, or null.</summary>
    public string? Message => Focuser.Message;

    /// <summary>What the focuser is doing; empty when idle.</summary>
    public string Activity => TextOf(Focuser);

    /// <summary>"Position 5700 of 10000".</summary>
    public string Position => Focuser switch
    {
        { Position: { } p, Limit: { } limit } => Texts.Format("FocuserPositionOf", p, limit),
        { Position: { } p } => Texts.Format("FocuserPosition", p),
        _ => "",
    };

    /// <summary>"In 100".</summary>
    public string InTitle => Texts.Format("FocuserIn", Session.FocuserSteps.Large);

    /// <summary>"In 10".</summary>
    public string InSlightlyTitle => Texts.Format("FocuserIn", Session.FocuserSteps.Small);

    /// <summary>"Out 10".</summary>
    public string OutSlightlyTitle => Texts.Format("FocuserOut", Session.FocuserSteps.Small);

    /// <summary>"Out 100".</summary>
    public string OutTitle => Texts.Format("FocuserOut", Session.FocuserSteps.Large);

    /// <summary>The user says that the star is inside focus.</summary>
    public IRelayCommand InsideCommand { get; }

    /// <summary>The user says that the star is outside focus.</summary>
    public IRelayCommand OutsideCommand { get; }

    /// <summary>Picks a focuser in ASCOM's own dialog.</summary>
    public IAsyncRelayCommand PickAscomCommand { get; }

    /// <summary>Looks for Alpaca focusers.</summary>
    public IAsyncRelayCommand FindAlpacaCommand { get; }

    /// <summary>Connects.</summary>
    public IRelayCommand ConnectCommand { get; }

    /// <summary>Disconnects, or gives up connecting.</summary>
    public IRelayCommand DisconnectCommand { get; }

    /// <summary>Moves far in.</summary>
    public IRelayCommand InCommand { get; }

    /// <summary>Moves a little in.</summary>
    public IRelayCommand InSlightlyCommand { get; }

    /// <summary>Moves a little out.</summary>
    public IRelayCommand OutSlightlyCommand { get; }

    /// <summary>Moves far out.</summary>
    public IRelayCommand OutCommand { get; }

    /// <summary>Gives the star the right size, on the side that is still to be compared or that the screw calibration needs, when there is one.</summary>
    public IRelayCommand DefocusCommand { get; }

    /// <summary>Gives the star the right size on the other side of focus.</summary>
    public IRelayCommand OtherSideCommand { get; }

    /// <summary>The focuser's state.</summary>
    private FocuserState Focuser => Session.Focuser;

    /// <summary>What the focuser is doing or what is wrong with it, for the readout.</summary>
    /// <param name="focuser">The state.</param>
    /// <returns>The text, or null when there is nothing to say.</returns>
    internal static string? NoteFor(FocuserState focuser) => focuser.IsBusy ? TextOf(focuser) : focuser.Message;

    /// <summary>What a focuser is doing.</summary>
    /// <param name="focuser">The state.</param>
    /// <returns>The text; empty when idle.</returns>
    private static string TextOf(FocuserState focuser) =>
        !focuser.IsBusy ? "" : focuser.IsStopping ? Texts.Get("FocuserStopping")
        : focuser.Activity == FocuserActivity.Defocusing ? Texts.Get("FocuserDefocusing") : Texts.Get("FocuserMoving");

    /// <summary>Picks a focuser in ASCOM's own dialog.</summary>
    /// <returns>A task that completes when the dialog has closed; it never faults.</returns>
    private async Task PickAscomAsync()
    {
        ChoiceMessage = await Session.PickAscomFocuserAsync();
        Refresh();
    }

    /// <summary>Looks for Alpaca focusers, and picks the only one found.</summary>
    /// <returns>A task that completes when the search has ended; it never faults.</returns>
    private async Task FindAlpacaAsync()
    {
        ChoiceMessage = Texts.Get("FocuserSearching");
        Refresh();
        (IReadOnlyList<FocuserChoice> found, string? problem) = await Session.FindAlpacaFocusersAsync(AlpacaAddress);
        if (IsDisposed) return;
        FoundFocusers = found;
        ChoiceMessage = problem ?? (found.Count == 0 ? Texts.Get("FocuserNoneFound") : null);
        if (found.Count == 1) SelectedFocuser = found[0];
        Refresh();
    }
}
