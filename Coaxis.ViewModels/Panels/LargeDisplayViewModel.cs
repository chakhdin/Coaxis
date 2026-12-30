// Coaxis.ViewModels/Panels/LargeDisplayViewModel.cs
// Purpose:
//   The large display: one instruction, or why there is none, to be read from the telescope.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Coaxis.Core;
using CommunityToolkit.Mvvm.Input;

namespace Coaxis.ViewModels.Panels;

/// <summary>
/// The large display, which takes the place of the panels while the user calibrates the screws or follows the
/// instructions.
/// </summary>
public sealed class LargeDisplayViewModel : PanelViewModel
{
    /// <summary>Keeps the message steady.</summary>
    private readonly SteadyDisplay steady = new();

    /// <summary>The readout, for the small texts.</summary>
    private readonly StatusViewModel status;

    /// <summary>What the display says.</summary>
    private LargeMessage message;

    /// <summary>Whether the user is calibrating the screws or following the instructions.</summary>
    private bool isGuiding;

    /// <summary>False after the user went back to the panels.</summary>
    private bool isWanted = true;

    /// <summary>Creates the display.</summary>
    /// <param name="session">The session.</param>
    public LargeDisplayViewModel(ScopeSession session)
        : base(session, nameof(ScopeSession.Guidance), nameof(ScopeSession.LatestImage), nameof(ScopeSession.LatestResult),
            nameof(ScopeSession.Seeing), nameof(ScopeSession.StatusMessage), nameof(ScopeSession.Mount), nameof(ScopeSession.UsesSimulatedStar),
            nameof(ScopeSession.Telescope), nameof(ScopeSession.Focuser), nameof(ScopeSession.FocusSide), nameof(ScopeSession.Replay),
            nameof(ScopeSession.ScrewDrawings), nameof(ScopeSession.IsSecondaryStep), nameof(ScopeSession.Field), nameof(ScopeSession.FieldProblem),
            nameof(ScopeSession.AwaitsTurn))
    {
        Guidance = new GuidanceViewModel(session);
        status = new StatusViewModel(session);
        HideCommand = Command(() => SetWanted(false));
        ShowCommand = Command(() => SetWanted(true), () => isGuiding && !isWanted);
        ApplyCommand = Command(Apply, () => CanApply);
        message = Follow();
    }

    /// <summary>The guidance panel, for its buttons, its mirror, the drawing of the screws and its progress.</summary>
    public GuidanceViewModel Guidance { get; }

    /// <summary>Whether the display is on screen in place of the panels.</summary>
    public bool IsShown => isGuiding && isWanted;

    /// <summary>What the display says.</summary>
    public LargeDisplayKind Kind => message.Kind;

    /// <summary>The turn to make, for the drawing; null when none.</summary>
    public ScrewInstruction? Turn => message.Turn;

    /// <summary>"Screw A", or null without a turn.</summary>
    public string? ScrewTitle => Turn is { } turn ? Texts.Format("ScrewTitle", turn.Screw.Label()) : null;

    /// <summary>"Tighten", "Loosen", or a few words that say why there is no turn.</summary>
    public string Headline => Kind == LargeDisplayKind.Paused && Session.Focuser.IsBusy ? Texts.Get("LargePausedFocuser")
        : Kind == LargeDisplayKind.Doubtful && Session.Guidance.CalibrationDoubt == CalibrationDoubt.Unexpected ? Texts.Get("LargeUnexpected")
        : Session.IsSecondaryStep && Kind == LargeDisplayKind.StepDone ? Texts.Get("LargeBalanced")
        : Session.IsSecondaryStep && Kind == LargeDisplayKind.NotMeasured && message.Problem == AnalysisQuality.None ? Texts.Get("LargeFieldProblem") : HeadlineFor(message);

    /// <summary>"1/8 turn", or null without a turn.</summary>
    public string? Amount => Turn?.AmountText;

    /// <summary>What to do or to know, in smaller letters; or null.</summary>
    public string? Detail => Kind switch
    {
        LargeDisplayKind.Turn when message.Step.Phase is null && Session.Guidance.StarRoom == StarRoom.Limited => Texts.Get("GuidanceAdviceInParts"),
        LargeDisplayKind.Turn when message.Step.Phase is null && !Session.IsSecondaryStep => GuidanceViewModel.AdviceForBig(Turn!.Value)
            ?? (Guidance.Mirror == Mirror.Primary ? Texts.Get("GuidanceTitleAdjustPrimary") : null),
        LargeDisplayKind.Turn => Guidance.Hint,
        LargeDisplayKind.Stop or LargeDisplayKind.Settling => Texts.Get("LargeDetailCheck"),
        LargeDisplayKind.Measuring => Guidance.Hint ?? Guidance.Text,
        LargeDisplayKind.NotMeasured when message.Problem == AnalysisQuality.None => Guidance.Hint,
        LargeDisplayKind.NotMeasured => StatusViewModel.WarningFor(message.Problem),
        LargeDisplayKind.NoPicture => Session.StatusMessage ?? status.WaitingText,
        LargeDisplayKind.Failed => Guidance.Text,
        _ => Guidance.Hint,
    };

    /// <summary>"Shadow offset: 3.4% ± 0.5%", or the same for the coma, the rings or the field stars; null while nothing is measured.</summary>
    public string? Reading => !status.HasReading ? null
        : Session.IsSecondaryStep ? Texts.Format("LargeImbalance", Measured)
        : Session.IsComaMeasured ? Texts.Format("LargeComa", Measured)
        : Session.AnalysisMode == AnalysisMode.Coarse ? Texts.Format("LargeShadowOffset", Measured) : Texts.Format("LargeRingAsymmetry", Measured);

    /// <summary>The measurement and its uncertainty.</summary>
    private string Measured => Display.WithUncertainty(status.Reading, status.UncertaintyText);

    /// <summary>An error, what the mount is doing, or what to be careful about; null when there is nothing to say.</summary>
    public string? Notice => (Kind == LargeDisplayKind.NoPicture ? null : status.Message) ?? status.Note ?? Guidance.Caution;

    /// <summary>True when the app can turn the screw on the display itself (the simulated star).</summary>
    public bool CanApply => Kind == LargeDisplayKind.Turn && message.Step.Phase is null && Guidance.CanApply;

    /// <summary>Goes back to the panels.</summary>
    public IRelayCommand HideCommand { get; }

    /// <summary>Shows the display again.</summary>
    public IRelayCommand ShowCommand { get; }

    /// <summary>Turns the simulated screw as the display says.</summary>
    public IRelayCommand ApplyCommand { get; }

    /// <inheritdoc/>
    public override void Dispose()
    {
        base.Dispose();
        Guidance.Dispose();
        status.Dispose();
    }

    /// <summary>The largest words of a message.</summary>
    /// <param name="message">The message.</param>
    /// <returns>The words, short enough for <see cref="Drawing.LargeLayout"/>.</returns>
    internal static string HeadlineFor(LargeMessage message) => message.Kind switch
    {
        LargeDisplayKind.Turn => message.Turn!.Value.Tighten ? Texts.Get("LargeTighten") : Texts.Get("LargeLoosen"),
        LargeDisplayKind.Stop => Texts.Get("LargeStop"),
        LargeDisplayKind.Settling => Texts.Get("LargeSettling"),
        LargeDisplayKind.Measuring => Texts.Get("GuidanceTitleMeasuring"),
        LargeDisplayKind.NoPicture => Texts.Get("LargeNoPicture"),
        LargeDisplayKind.Paused => Texts.Get("LargePaused"),
        LargeDisplayKind.TooClose => GuidanceViewModel.FocusTitle(FocusNeed.TooClose),
        LargeDisplayKind.TooFar => GuidanceViewModel.FocusTitle(FocusNeed.TooFar),
        LargeDisplayKind.Collimated => Texts.Get("GuidanceTitleCollimated"),
        LargeDisplayKind.StepDone => Texts.Get("LargePrimaryDone"),
        LargeDisplayKind.LoosenLocks => Texts.Get("GuidanceTitleLoosenLocks"),
        LargeDisplayKind.TightenLocks => Texts.Get("GuidanceTitleTightenLocks"),
        LargeDisplayKind.Stalled => Texts.Get("GuidanceTitleStalled"),
        LargeDisplayKind.SeeingTooPoor => Texts.Get("GuidanceTitleSeeingTooPoor"),
        LargeDisplayKind.Doubtful => Texts.Get("GuidanceTitleGotWorse"),
        LargeDisplayKind.Failed => Texts.Get("GuidanceTitleUncalibrated"),
        LargeDisplayKind.Recenter => Texts.Get("GuidanceTitleRecenter"),
        _ => message.Problem switch
        {
            AnalysisQuality.Saturated => Texts.Get("LargeSaturated"),
            AnalysisQuality.NearEdge => Texts.Get("LargeNearEdge"),
            AnalysisQuality.NoShadow => Texts.Get("LargeNoShadow"),
            AnalysisQuality.RatioImplausible => Texts.Get("LargeImplausible"),
            AnalysisQuality.PoorFit => Texts.Get("LargePoorFit"),
            _ => Texts.Get("LargeNoStar"),
        },
    };

    /// <inheritdoc/>
    private protected override void OnSessionChanged(string property) => message = Follow();

    /// <summary>Shows the display or the panels.</summary>
    /// <param name="wanted">True for the display.</param>
    private void SetWanted(bool wanted)
    {
        isWanted = wanted;
        Refresh();
    }

    /// <summary>Turns the simulated screw. The turn then leaves the display at once, so that it cannot be made twice.</summary>
    private void Apply()
    {
        if (Turn is not { } turn) return;
        Session.SimulateScrewTurn(turn);
        message = steady.Finish();
        Refresh();
    }

    /// <summary>Follows the session.</summary>
    /// <returns>What to show now.</returns>
    private LargeMessage Follow()
    {
        GuidanceState state = Session.Guidance;
        GuidancePanel panel = Guidance.Panel;
        isGuiding = panel switch
        {
            GuidancePanel.Calibrating or GuidancePanel.Instructions or GuidancePanel.Locks => true,
            // Whether the camera has moved is asked before guidance starts, a wrong response during it.
            GuidancePanel.Doubtful => state.CalibrationDoubt is CalibrationDoubt.GotWorse or CalibrationDoubt.Unexpected,
            // The question about the side of focus needs the panel's longer explanation, as does their comparison.
            GuidancePanel.Focus => isGuiding && state.FocusNeed != FocusNeed.Side,
            // A picture or a star that is lost comes back.
            GuidancePanel.Camera or GuidancePanel.Star => isGuiding || state is { IsCalibrated: true, CalibrationDoubt: null, FocusNeed: FocusNeed.None },
            // Centering the star, or finding it collimated already or the seeing too poor, does not start guidance.
            GuidancePanel.Paused or GuidancePanel.Collimated or GuidancePanel.SeeingTooPoor or GuidancePanel.StepDone or GuidancePanel.Stalled => isGuiding,
            _ => false,
        };
        var step = new LargeDisplayStep(state.Mode, state.Mirror, panel, state.CalibrationPhase, Session.LatestResult is not null,
            Session.IsSecondaryStep && !Session.IsMeasured);
        LargeMessage wanted = Wanted(step);
        return steady.Update(wanted, wanted.Kind == LargeDisplayKind.NotMeasured ? Array.Empty<ScrewInstruction>() : state.Instructions, Session.Time.GetElapsedTime(0).TotalSeconds);
    }

    /// <summary>What the display would say about this moment alone.</summary>
    /// <param name="step">Where the guidance is.</param>
    /// <returns>The message.</returns>
    private LargeMessage Wanted(LargeDisplayStep step)
    {
        switch (step.Panel)
        {
            case GuidancePanel.Paused: return new LargeMessage(step, LargeDisplayKind.Paused);
            case GuidancePanel.Focus when Session.Guidance.FocusNeed == FocusNeed.TooFar: return new LargeMessage(step, LargeDisplayKind.TooFar);
            case GuidancePanel.Focus when Session.Guidance.FocusNeed == FocusNeed.TooClose: return new LargeMessage(step, LargeDisplayKind.TooClose);
            case GuidancePanel.Collimated: return new LargeMessage(step, LargeDisplayKind.Collimated);
            case GuidancePanel.StepDone: return new LargeMessage(step, LargeDisplayKind.StepDone);
            case GuidancePanel.Locks: return new LargeMessage(step, Session.Guidance.Locks == LockStep.Loosen ? LargeDisplayKind.LoosenLocks : LargeDisplayKind.TightenLocks);
            case GuidancePanel.Stalled: return new LargeMessage(step, LargeDisplayKind.Stalled);
            case GuidancePanel.SeeingTooPoor: return new LargeMessage(step, LargeDisplayKind.SeeingTooPoor);
            case GuidancePanel.Doubtful: return new LargeMessage(step, LargeDisplayKind.Doubtful);
        }
        if (step.Phase is { Kind: CalibrationPhaseKind.Failed }) return new LargeMessage(step, LargeDisplayKind.Failed);
        if (Session.LatestResult is not { } result) return new LargeMessage(step, LargeDisplayKind.NoPicture);
        if (step.Phase is { Kind: CalibrationPhaseKind.AwaitingTurn, Screw: { } screw })
            return new LargeMessage(step, LargeDisplayKind.Turn, Turn: new ScrewInstruction(screw, Session.Guidance.CalibrationStep));
        // Before the instructions, which the session keeps for a while without new measurements.
        if (Session.IsSecondaryStep)
        {
            if (!Session.IsMeasured && StatusViewModel.FieldObstacle(Session) is not null) return new LargeMessage(step, LargeDisplayKind.NotMeasured);
        }
        else if (!result.IsUsable) return new LargeMessage(step, LargeDisplayKind.NotMeasured,
            StatusViewModel.FirstProblem(result));
        if (Session.IsCalibrationUnsteady) return new LargeMessage(step, LargeDisplayKind.NotMeasured, AnalysisQuality.PoorFit);
        if (Session.Guidance.StarRoom == StarRoom.None) return new LargeMessage(step, LargeDisplayKind.Recenter);
        if (Session.Guidance.Instructions.Count > 0) return new LargeMessage(step, LargeDisplayKind.Turn);
        bool isMeasured = step.Phase is null && Session.IsMeasured;
        return new LargeMessage(step, isMeasured ? LargeDisplayKind.Settling : LargeDisplayKind.Measuring);
    }
}
