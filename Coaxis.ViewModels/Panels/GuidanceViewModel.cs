// Coaxis.ViewModels/Panels/GuidanceViewModel.cs
// Purpose:
//   The guidance panel: the screw wizard, the screw instructions and the collimated message.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using Coaxis.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Coaxis.ViewModels.Panels;

/// <summary>What the guidance panel shows.</summary>
public enum GuidancePanel
{
    /// <summary>The offer to calibrate the screws.</summary>
    Uncalibrated,

    /// <summary>The calibration wizard.</summary>
    Calibrating,

    /// <summary>The question whether the calibration still fits.</summary>
    Doubtful,

    /// <summary>Screw instructions.</summary>
    Instructions,

    /// <summary>The scope is collimated.</summary>
    Collimated,

    /// <summary>The error is too small to measure, but the seeing is too poor to call that collimated.</summary>
    SeeingTooPoor,

    /// <summary>The mount or the focuser moves, so nothing is measured and no screw may be turned.</summary>
    Paused,

    /// <summary>The star has the wrong size, or the app must know on which side of focus it is.</summary>
    Focus,

    /// <summary>No picture arrives.</summary>
    Camera,

    /// <summary>There is no star in the picture.</summary>
    Star,

    /// <summary>The offer to calibrate the mount, or that is being done.</summary>
    MountCalibration,

    /// <summary>The two sides of focus are compared.</summary>
    Comparison,

    /// <summary>The locking screws of an RC's primary must be loosened or tightened.</summary>
    Locks,

    /// <summary>A step of an RC is done, and the other one comes next.</summary>
    StepDone,

    /// <summary>The rounds of an RC, or the locking of its primary, no longer bring it closer.</summary>
    Stalled,
}

/// <summary>One screw to turn.</summary>
public sealed class ScrewStep : ObservableObject
{
    /// <summary>Backs <see cref="Instruction"/>.</summary>
    private ScrewInstruction instruction;

    /// <summary>Backs <see cref="Drawings"/>.</summary>
    private ScrewDrawings drawings;

    /// <summary>Creates a step.</summary>
    /// <param name="instruction">The turn.</param>
    /// <param name="drawings">How far the drawings of the screws are turned.</param>
    internal ScrewStep(ScrewInstruction instruction, ScrewDrawings drawings)
    {
        this.instruction = instruction;
        this.drawings = drawings;
    }

    /// <summary>The turn. A new reading changes it while the row stays.</summary>
    public ScrewInstruction Instruction
    {
        get => instruction;
        internal set
        {
            if (value == instruction) return;
            instruction = value;
            OnPropertyChanged(string.Empty);
        }
    }

    /// <summary>How far the drawings of the screws are turned, for the row's drawing. The user can turn them while the row stays.</summary>
    public ScrewDrawings Drawings
    {
        get => drawings;
        internal set => SetProperty(ref drawings, value);
    }

    /// <summary>"Screw A".</summary>
    public string Title => Texts.Format("ScrewTitle", Instruction.Screw.Label());

    /// <summary>"Tighten 1/8 turn".</summary>
    public string Text => Instruction.Tighten
        ? Texts.Format("ScrewTighten", Instruction.AmountText) : Texts.Format("ScrewLoosen", Instruction.AmountText);
}

/// <summary>The guidance panel.</summary>
public sealed class GuidanceViewModel : PanelViewModel
{
    /// <summary>Backs <see cref="Steps"/>.</summary>
    private IReadOnlyList<ScrewStep> steps = Array.Empty<ScrewStep>();

    /// <summary>Creates the panel.</summary>
    /// <param name="session">The session.</param>
    public GuidanceViewModel(ScopeSession session)
        : base(session, nameof(ScopeSession.Guidance), nameof(ScopeSession.UsesSimulatedStar), nameof(ScopeSession.AnalysisMode),
            nameof(ScopeSession.Telescope), nameof(ScopeSession.Focuser), nameof(ScopeSession.FocusSide), nameof(ScopeSession.LatestResult),
            nameof(ScopeSession.Estimate), nameof(ScopeSession.Mount), nameof(ScopeSession.AutoRecenter), nameof(ScopeSession.OffersMountCalibration), nameof(ScopeSession.Replay),
            nameof(ScopeSession.ScrewDrawings), nameof(ScopeSession.IsSecondaryStep), nameof(ScopeSession.Field), nameof(ScopeSession.FieldProblem),
            nameof(ScopeSession.CameraCapabilities), nameof(ScopeSession.AwaitsTurn))
    {
        CalibrateCommand = Command(session.StartScrewCalibration, () => session.CanCalibrateScrews);
        KeepCommand = Command(Keep, () => Panel == GuidancePanel.Stalled || (Panel == GuidancePanel.Doubtful && Guidance.CalibrationDoubt != CalibrationDoubt.OtherSide));
        InsideCommand = Command(() => session.SetFocusSide(FocusSide.Inside), () => AsksSide);
        OutsideCommand = Command(() => session.SetFocusSide(FocusSide.Outside), () => AsksSide);
        DefocusCommand = Command(() => session.Defocus(), () => session.CanDefocus
            && (Panel == GuidancePanel.Focus || (Panel == GuidancePanel.Doubtful && Guidance.CalibrationDoubt == CalibrationDoubt.OtherSide)));
        OtherSideCommand = Command(session.GoToOtherSide, () => Panel == GuidancePanel.Comparison
            && Guidance.Comparison == SideComparison.GoToOtherSide && (!session.Focuser.IsConnected || session.CanDefocus));
        DoneCommand = Command(session.ConfirmScrewTurned, () => Panel == GuidancePanel.Locks || (Panel == GuidancePanel.Calibrating ? Phase!.Kind == CalibrationPhaseKind.AwaitingTurn
            : Panel == GuidancePanel.Instructions && Session.AwaitsTurn && !CanApply));
        RepeatCommand = Command(session.RepeatScrewTurn, () => Guidance.UnfeltScrew is not null);
        CalibrateMountCommand = Command(session.CalibrateMount, CanCalibrateMount);
        SkipMountCommand = Command(session.SkipMountCalibration, CanCalibrateMount);
        CancelCommand = Command(session.CancelScrewCalibration, () => Phase is not null || (Panel == GuidancePanel.Locks && session.IsLooseningToCalibrate));
        SwitchToFineCommand = Command(() => session.SetAnalysisMode(AnalysisMode.Fine),
            () => Panel == GuidancePanel.Collimated && Guidance.Mode == AnalysisMode.Coarse);
        SwitchStepCommand = Command(() => session.SetSecondaryStep(!session.IsSecondaryStep), () => session.IsSecondaryStep
            ? Phase is null && !Guidance.IsPaused : Panel == GuidancePanel.StepDone && session.CanShowField);
        ApplyCommand = Add(new RelayCommand<ScrewStep>(
            step => { if (step is not null) session.SimulateScrewTurn(step.Instruction); }, step => step is not null && CanApply));
    }

    /// <summary>Which panel is shown.</summary>
    public GuidancePanel Panel => Guidance.IsPaused ? GuidancePanel.Paused
        : Phase is not null ? GuidancePanel.Calibrating
        : Guidance.Locks is not null ? GuidancePanel.Locks
        : Guidance.IsCollimated ? GuidancePanel.Collimated
        : Guidance.IsStepDone ? GuidancePanel.StepDone
        : Guidance.IsSeeingTooPoor ? GuidancePanel.SeeingTooPoor
        : Session.LatestResult is null ? GuidancePanel.Camera
        : Guidance.FocusNeed is FocusNeed.TooClose or FocusNeed.TooFar ? GuidancePanel.Focus
        // While the mount is being calibrated, the app moves the telescope, not the user.
        : !IsMountCalibrating && Session is { Estimate: null, LatestResult: { } result } && result.Quality.HasFlag(AnalysisQuality.NoStar) ? GuidancePanel.Star
        : Guidance.FocusNeed == FocusNeed.Side ? GuidancePanel.Focus
        // Before the first instruction. Later, a mount that has lost its calibration says so itself.
        : Session.OffersMountCalibration && (!Guidance.IsCalibrated || Guidance.CalibrationDoubt == CalibrationDoubt.MayHaveMoved) ? GuidancePanel.MountCalibration
        : Guidance.CalibrationDoubt is not null ? GuidancePanel.Doubtful
        : Guidance.Comparison is not null ? GuidancePanel.Comparison
        : Guidance.Stall is not null ? GuidancePanel.Stalled
        : Guidance.IsCalibrated ? GuidancePanel.Instructions : GuidancePanel.Uncalibrated;

    /// <summary>The panel's title.</summary>
    public string Title => Panel switch
    {
        GuidancePanel.Paused => Session.Focuser.IsBusy ? Texts.Get("GuidanceTitlePausedFocuser") : Texts.Get("GuidanceTitlePaused"),
        GuidancePanel.Calibrating => Texts.Get("GuidanceTitleCalibrating"),
        GuidancePanel.Collimated => Texts.Get("GuidanceTitleCollimated"),
        GuidancePanel.StepDone => Session.IsSecondaryStep ? Texts.Get("GuidanceTitleBalanced") : Texts.Get("GuidanceTitlePrimaryDone"),
        GuidancePanel.Locks => Guidance.Locks == LockStep.Loosen ? Texts.Get("GuidanceTitleLoosenLocks") : Texts.Get("GuidanceTitleTightenLocks"),
        GuidancePanel.Stalled => Texts.Get("GuidanceTitleStalled"),
        GuidancePanel.SeeingTooPoor => Texts.Get("GuidanceTitleSeeingTooPoor"),
        GuidancePanel.Focus => FocusTitle(Guidance.FocusNeed),
        GuidancePanel.Camera => Texts.Get("GuidanceTitleCamera"),
        GuidancePanel.Star => Texts.Get("GuidanceTitleStar"),
        GuidancePanel.MountCalibration => IsMountCalibrating ? Texts.Get("GuidanceTitleMountCalibrating") : Texts.Get("GuidanceTitleMount"),
        GuidancePanel.Doubtful => Guidance.CalibrationDoubt switch
        {
            CalibrationDoubt.GotWorse => Texts.Get("GuidanceTitleGotWorse"),
            CalibrationDoubt.OtherSide => Texts.Get("GuidanceTitleOtherSide"),
            CalibrationDoubt.Unexpected => Texts.Get("GuidanceTitleUnexpected"),
            _ => Texts.Get("GuidanceTitleMayHaveMoved"),
        },
        GuidancePanel.Comparison => Guidance.Comparison == SideComparison.GoToOtherSide
            ? Texts.Get("GuidanceTitleGoToOtherSide") : Texts.Get("GuidanceTitleComparing"),
        GuidancePanel.Instructions => Guidance.StarRoom == StarRoom.None ? Texts.Get("GuidanceTitleRecenter")
            : Guidance.Instructions.Count == 0 ? Texts.Get("GuidanceTitleMeasuring")
            : Mirror == Mirror.Primary ? Texts.Get("GuidanceTitleAdjustPrimary") : Texts.Get("GuidanceTitleAdjust"),
        _ => Texts.Get("GuidanceTitleUncalibrated"),
    };

    /// <summary>What the wizard asks or does; null outside it and while guidance is paused.</summary>
    public string? Text => Panel == GuidancePanel.Paused ? null : Phase switch
    {
        null => null,
        { Kind: CalibrationPhaseKind.MeasuringBaseline } => Texts.Get("GuidanceHoldSteady"),
        { Kind: CalibrationPhaseKind.AwaitingTurn } when Mirror == Mirror.Primary =>
            Texts.Format("GuidanceTightenScrewPrimary", Screw?.Label(), ScrewInstruction.FormatTurns(Guidance.CalibrationStep)),
        { Kind: CalibrationPhaseKind.AwaitingTurn } =>
            Texts.Format("GuidanceTightenScrew", Screw?.Label(), ScrewInstruction.FormatTurns(Guidance.CalibrationStep)),
        { Kind: CalibrationPhaseKind.MeasuringResponse } => Texts.Format("GuidanceMeasuringScrew", Screw?.Label()),
        { Message: var message } => message,
    };

    /// <summary>The smaller text below, or null.</summary>
    public string? Hint => Panel switch
    {
        GuidancePanel.Paused => Session.Focuser.IsBusy ? Texts.Get("GuidanceHintPausedFocuser") : Texts.Get("GuidanceHintPaused"),
        GuidancePanel.Focus => FocusHint,
        GuidancePanel.Camera => Session.Replay is not null ? null
            : Session.UsesSimulatedStar ? Texts.Get("GuidanceHintCameraSimulated") : Texts.Get("GuidanceHintCamera"),
        GuidancePanel.Star => Texts.Format("GuidanceHintStar", FocusSize),
        GuidancePanel.MountCalibration => IsMountCalibrating ? Texts.Get("GuidanceHintMountCalibrating") : Texts.Get("GuidanceHintMount"),
        GuidancePanel.Calibrating => Phase!.Kind switch
        {
            CalibrationPhaseKind.MeasuringBaseline or CalibrationPhaseKind.MeasuringResponse when Obstacle is { } obstacle => obstacle,
            CalibrationPhaseKind.MeasuringBaseline when Screw != ScrewID.A => FieldWait,
            CalibrationPhaseKind.Failed when Guidance.UnfeltScrew is not null => Texts.Get("GuidanceHintRepeat"),
            CalibrationPhaseKind.MeasuringBaseline => Mirror == Mirror.Primary
                ? Texts.Get("GuidanceHintPickScrewPrimary")
                : Texts.Get("GuidanceHintPickScrew"),
            CalibrationPhaseKind.AwaitingTurn => Session.UsesSimulatedStar
                ? Texts.Get("GuidanceHintSimulated")
                : Mirror == Mirror.Primary && Session.Telescope.FocuserMovesWithPrimary == Answer.Yes ? Texts.Get("GuidanceHintRecenterFocuser")
                : Texts.Get("GuidanceHintRecenter"),
            CalibrationPhaseKind.MeasuringResponse => FieldWait,
            _ => null,
        },
        GuidancePanel.Collimated when Session.IsSecondaryStep => Texts.Format("GuidanceCollimatedRc", Session.Round),
        GuidancePanel.StepDone when Session.IsSecondaryStep => Texts.Format("GuidanceBalanced", Session.Round, Session.Round + 1),
        GuidancePanel.StepDone => Session.CanShowField ? Texts.Format("GuidancePrimaryDone", Session.Round) : Texts.Get("GuidancePrimaryDoneNoField"),
        GuidancePanel.Locks => Guidance.Locks == LockStep.Tighten ? Texts.Get("GuidanceHintTightenLocks")
            : Session.HasLockingMoved ? Texts.Get("GuidanceHintLockingMoved") : Texts.Get("GuidanceHintLoosenLocks"),
        GuidancePanel.Stalled => Guidance.Stall == RcStall.Locking ? Texts.Get("GuidanceHintStalledLocking") : Texts.Format("GuidanceHintStalledRounds", Session.Round),
        GuidancePanel.Collimated => CollimatedHint(Guidance.Mode),
        GuidancePanel.SeeingTooPoor when Session.IsSecondaryStep => Texts.Get("GuidanceSeeingTooPoorField"),
        GuidancePanel.SeeingTooPoor => Guidance.Mode == AnalysisMode.Coarse
            ? Texts.Get("GuidanceSeeingTooPoorCoarse")
            : Texts.Get("GuidanceSeeingTooPoorFine"),
        GuidancePanel.Doubtful => Guidance.CalibrationDoubt switch
        {
            CalibrationDoubt.GotWorse => Texts.Get("GuidanceHintGotWorse"),
            CalibrationDoubt.Unexpected => Texts.Get("GuidanceHintUnexpected"),
            CalibrationDoubt.OtherSide => Session.CalibratedSide == FocusSide.Inside
                ? Texts.Get("GuidanceHintCalibratedInside") : Texts.Get("GuidanceHintCalibratedOutside"),
            _ when Session.CalibratedSide is null => Texts.Get("GuidanceHintSideNotSaved"),
            _ => Texts.Get("GuidanceHintMayHaveMoved"),
        },
        GuidancePanel.Comparison => ComparisonHint,
        GuidancePanel.Instructions when Guidance.StarRoom == StarRoom.None => Texts.Get("GuidanceHintNoRoom"),
        GuidancePanel.Instructions when Guidance.StarRoom == StarRoom.Limited => Texts.Get("GuidanceAdviceInParts"),
        GuidancePanel.Instructions => Guidance.Instructions.Count == 0 ? Obstacle ?? FieldWait ?? Texts.Get("LargeDetailWait")
            : Session.IsSecondaryStep ? FieldAdvice(Guidance.Instructions[0]) : Advice(Guidance.Instructions),
        _ when Session.Replay is not null => Texts.Get("GuidanceHintReplay"),
        _ when Obstacle is { } obstacle => obstacle,
        _ when Session.IsSecondaryStep => Texts.Get("GuidanceHintField"),
        _ => Guidance.Mode == AnalysisMode.Coarse
            ? Texts.Get("GuidanceHintArrowCoarse")
            : Texts.Get("GuidanceHintArrowFine"),
    };

    /// <summary>
    /// What to be careful about, one line each, or null: what never to touch on an RC, the locking screws that the user has not said anything about, faults that the
    /// screws cannot remove, and why the results are less certain than usual.
    /// </summary>
    public string? Caution
    {
        get
        {
            string[] lines = new[]
            {
                WarnsOfOtherScrews ? Texts.Get("GuidanceCautionScrews") : null,
                AsksForLocks ? Texts.Get("GuidanceCautionLocksUnknown") : null,
                ReportsFaults && Session.AstigmatismEverywhere is { } everywhere ? Texts.Format("GuidanceFaultEverywhere", Display.Percent(everywhere)) : null,
                ReportsFaults && Session.IsSpacingDoubtful ? Texts.Get("GuidanceFaultSpacing") : null,
                ReducerCaution,
            }.OfType<string>().ToArray();
            return lines.Length == 0 ? null : string.Join("\n", lines);
        }
    }

    /// <summary>Whether to point to the question about the locking screws: before the primary's screws are turned, as long as it has no answer.</summary>
    private bool AsksForLocks => Mirror == Mirror.Primary && Session.Telescope.PrimaryHasLocks == Answer.Unknown
        && (Panel == GuidancePanel.Uncalibrated || (Panel == GuidancePanel.Doubtful && Guidance.CalibrationDoubt == CalibrationDoubt.MayHaveMoved));

    /// <summary>Whether to report the faults that the screws cannot remove: once turning them has done what it can.</summary>
    private bool ReportsFaults => Panel is GuidancePanel.StepDone or GuidancePanel.Collimated or GuidancePanel.Stalled;

    /// <summary>Whether to say which screws never to touch: from before the first turn for as long as the app asks for turns.</summary>
    private bool WarnsOfOtherScrews => Session.Telescope.Type == TelescopeType.Rc && Panel is GuidancePanel.Uncalibrated or GuidancePanel.Calibrating
        or GuidancePanel.Doubtful or GuidancePanel.Comparison or GuidancePanel.Instructions or GuidancePanel.Locks;

    /// <summary>Why the results are less certain than usual, or null: an RC has, or may have, a reducer or flattener.</summary>
    private string? ReducerCaution => Session.Telescope switch
    {
        { Type: TelescopeType.Rc, HasReducerOrFlattener: Answer.Yes } => Texts.Get("GuidanceCautionReducer"),
        { Type: TelescopeType.Rc, HasReducerOrFlattener: Answer.Unknown } => Texts.Get("GuidanceCautionReducerUnknown"),
        _ => null,
    };

    /// <summary>The mirror whose screws are meant, for the drawing.</summary>
    public Mirror Mirror => Guidance.Mirror;

    /// <summary>How far the drawings of the screws are turned.</summary>
    public ScrewDrawings ScrewDrawings => Session.ScrewDrawings;

    /// <summary>The screw the wizard is about, for the drawing; null when none.</summary>
    public ScrewID? Screw => Phase?.Screw ?? Guidance.UnfeltScrew;

    /// <summary>True while the wizard measures (shows progress).</summary>
    public bool IsMeasuring => Panel == GuidancePanel.Calibrating && Phase!.IsMeasuring;

    /// <summary>How much of the measurement is done, 0 to 1.</summary>
    public double MeasurementProgress => Guidance.MeasurementProgress;

    /// <summary>True when the wizard failed: <see cref="Text"/> says why and <see cref="CalibrateCommand"/> starts it again.</summary>
    public bool HasFailed => Phase?.Kind == CalibrationPhaseKind.Failed;

    /// <summary>The screws to turn, the largest turn first.</summary>
    public IReadOnlyList<ScrewStep> Steps
    {
        get
        {
            IReadOnlyList<ScrewInstruction> now = Panel == GuidancePanel.Instructions ? Guidance.Instructions : Array.Empty<ScrewInstruction>();
            if (steps.Select(s => s.Instruction.Screw).SequenceEqual(now.Select(i => i.Screw)))
                for (int i = 0; i < now.Count; i++)
                {
                    steps[i].Instruction = now[i];
                    steps[i].Drawings = ScrewDrawings;
                }
            else steps = now.Select(i => new ScrewStep(i, ScrewDrawings)).ToArray();
            return steps;
        }
    }

    /// <summary>True when the app can turn the screws itself (the simulated star).</summary>
    public bool CanApply => Session is { UsesSimulatedStar: true, Replay: null };

    /// <summary>The text of the button for <see cref="CalibrateCommand"/>.</summary>
    public string CalibrateLabel => Guidance.UnfeltScrew is not null ? Texts.Get("GuidanceStartOver") : HasFailed ? Texts.Get("GuidanceTryAgain") : Panel == GuidancePanel.Doubtful ? Texts.Get("GuidanceRecalibrate") : Texts.Get("GuidanceCalibrate");

    /// <summary>The text of the button for <see cref="RepeatCommand"/>; without a screw to repeat it has no letter.</summary>
    public string RepeatLabel => Texts.Format("GuidanceRepeat", Guidance.UnfeltScrew?.Label());

    /// <summary>The text of the button for <see cref="KeepCommand"/>.</summary>
    public string KeepLabel => Panel == GuidancePanel.Stalled || Guidance.CalibrationDoubt is CalibrationDoubt.GotWorse or CalibrationDoubt.Unexpected ? Texts.Get("GuidanceKeepGoing") : Texts.Get("GuidanceNotMoved");

    /// <summary>The text of the button for <see cref="OtherSideCommand"/>.</summary>
    public string OtherSideLabel => Session.MovesToOtherSide ? Texts.Get("GuidanceGoToOtherSide") : Texts.Get("GuidanceOnOtherSide");

    /// <summary>Takes the star to the other side of focus for the comparison, or says that the user has done so.</summary>
    public IRelayCommand OtherSideCommand { get; }

    /// <summary>Starts the wizard, also after a failure.</summary>
    public IRelayCommand CalibrateCommand { get; }

    /// <summary>Repeats the turn that made no measurable change.</summary>
    public IRelayCommand RepeatCommand { get; }

    /// <summary>Learns how the mount moves the star.</summary>
    public IRelayCommand CalibrateMountCommand { get; }

    /// <summary>Goes on without that.</summary>
    public IRelayCommand SkipMountCommand { get; }

    /// <summary>Goes on with a calibration that may not fit, or although nothing gets better any more.</summary>
    public IRelayCommand KeepCommand { get; }

    /// <summary>The user says that the star is inside focus.</summary>
    public IRelayCommand InsideCommand { get; }

    /// <summary>The user says that the star is outside focus.</summary>
    public IRelayCommand OutsideCommand { get; }

    /// <summary>Lets the focuser give the star the right size, on the side that is still to be compared or that the screw calibration needs, when there is one.</summary>
    public IRelayCommand DefocusCommand { get; }

    /// <summary>The text of the button for <see cref="SwitchStepCommand"/>.</summary>
    public string SwitchStepLabel => Session.IsSecondaryStep ? Texts.Get("GuidancePrimaryStep") : Texts.Get("GuidanceSecondaryStep");

    /// <summary>Goes on to the secondary step of an RC once the primary step is done, or back to the primary step.</summary>
    public IRelayCommand SwitchStepCommand { get; }

    /// <summary>The user has turned the screw, in the wizard or in the secondary step, or the locking screws: only pictures from now on count.</summary>
    public IRelayCommand DoneCommand { get; }

    /// <summary>Ends the wizard.</summary>
    public IRelayCommand CancelCommand { get; }

    /// <summary>Goes on to Fine mode.</summary>
    public IRelayCommand SwitchToFineCommand { get; }

    /// <summary>Turns a simulated screw as the given step says.</summary>
    public IRelayCommand<ScrewStep> ApplyCommand { get; }

    /// <summary>True while the user is asked for the side of focus; a recording has its own, or none.</summary>
    private bool AsksSide => Session.Replay is null && Panel == GuidancePanel.Focus && Guidance.FocusNeed == FocusNeed.Side;

    /// <summary>True while the mount is being calibrated.</summary>
    private bool IsMountCalibrating => Session.Mount.Activity.Kind == MountActivityKind.Calibrating;

    /// <summary>What keeps the star from being measured, or null; not for a few bad frames among good ones.</summary>
    private string? Obstacle => Session.LatestResult is null ? Texts.Get("GuidanceTitleCamera")
        : Session.IsSecondaryStep ? Session.IsMeasured ? null : StatusViewModel.FieldObstacle(Session)
        : Session is { Estimate: null or { SampleCount: < ScopeSession.InstructionSamples }, LatestResult: { IsUsable: false } result } ? StatusViewModel.WarningFor(StatusViewModel.FirstProblem(result)) : null;

    /// <summary>In the secondary step: that the measurement takes a while and the app says when it is ready, or how to end a turn that was begun. Null otherwise.</summary>
    private string? FieldWait => !Session.IsSecondaryStep ? null
        : DoneCommand.CanExecute(null) ? Texts.Get("GuidanceHintFieldTurning") : Texts.Get("GuidanceHintFieldWait");

    /// <summary>What the comparison of the two sides of focus is waiting for.</summary>
    private string ComparisonHint => Session.Replay is not null ? Texts.Get("GuidanceHintComparingReplay")
        : Guidance.Comparison == SideComparison.GoToOtherSide
            ? Session.MovesToOtherSide ? Texts.Get("GuidanceHintGoToOtherSide") : Texts.Get("GuidanceHintTurnToOtherSide")
        : Obstacle ?? (Session.Uncertainty > MeasurementUncertainty.Limit(Guidance.Mode)
            ? Texts.Get("GuidanceHintComparingUnsteady") : Texts.Get("GuidanceHintComparing"));

    /// <summary>The size of the ring to aim for by hand, as a share of the picture's height; see <see cref="DefocusMonitor.WantedRadius"/>.</summary>
    private string FocusSize => Session.Telescope.Type == TelescopeType.Rc ? Texts.Get("FocusSizeRc") : Texts.Get("FocusSizeSct");

    /// <summary>What to do about the focus.</summary>
    private string FocusHint
    {
        get
        {
            if (Guidance.FocusNeed != FocusNeed.Side && DefocusCommand.CanExecute(null)) return Texts.Get("FocusHintMotor");
            return (Guidance.FocusNeed, Session.FocusSide) switch
            {
                (FocusNeed.TooClose, _) when Session.MeasuredSide is not null => Texts.Get("FocusHintCloseComparing"),
                (FocusNeed.Side, _) when Session is { Replay: null, MeasuredSide: { } measured } =>
                    measured == FocusSide.Inside ? Texts.Get("FocusHintSideWasInside") : Texts.Get("FocusHintSideWasOutside"),
                (FocusNeed.TooClose, FocusSide.Inside) => Texts.Format("FocusHintCloseInside", FocusSize),
                (FocusNeed.TooClose, FocusSide.Outside) => Texts.Format("FocusHintCloseOutside", FocusSize),
                (FocusNeed.TooClose, _) => Texts.Format("FocusHintClose", FocusSize),
                (FocusNeed.TooFar, FocusSide.Inside) => Texts.Format("FocusHintFarInside", FocusSize),
                (FocusNeed.TooFar, FocusSide.Outside) => Texts.Format("FocusHintFarOutside", FocusSize),
                (FocusNeed.TooFar, _) => Texts.Format("FocusHintFar", FocusSize),
                _ when Session.Replay is not null => Texts.Get("FocusHintSideReplay"),
                _ when Session.SimulatedSide is { } side =>
                    side == FocusSide.Inside ? Texts.Get("FocusHintSimulatedInside") : Texts.Get("FocusHintSimulatedOutside"),
                _ => DefocusCommand.CanExecute(null) ? Texts.Get("FocusHintSideMotor") : Texts.Get("FocusHintSide"),
            };
        }
    }

    /// <summary>The session's guidance.</summary>
    private GuidanceState Guidance => Session.Guidance;

    /// <summary>The wizard's step, or null.</summary>
    private CalibrationPhase? Phase => Guidance.CalibrationPhase;

    /// <summary>Does what <see cref="KeepCommand"/> says.</summary>
    private void Keep()
    {
        if (Panel == GuidancePanel.Stalled) Session.KeepGoing();
        else Session.KeepScrewCalibration();
    }

    /// <summary>Whether the mount calibration can start: it is offered, and the mount stands still.</summary>
    /// <returns>True when it can.</returns>
    private bool CanCalibrateMount() => Panel == GuidancePanel.MountCalibration
        && Session.Mount is { Activity.Kind: MountActivityKind.Idle, Stopping: MountStopping.None };

    /// <summary>What is wrong with the focus, or what is asked about it.</summary>
    /// <param name="need">What is needed; not <see cref="FocusNeed.None"/>.</param>
    /// <returns>The title.</returns>
    internal static string FocusTitle(FocusNeed need) => need switch
    {
        FocusNeed.TooClose => Texts.Get("FocusTitleTooClose"),
        FocusNeed.TooFar => Texts.Get("FocusTitleTooFar"),
        _ => Texts.Get("FocusTitleSide"),
    };

    /// <summary>How to go about an instruction of the secondary step, so that the app knows from when on pictures count.</summary>
    /// <param name="first">The largest turn.</param>
    /// <returns>The advice.</returns>
    private string FieldAdvice(ScrewInstruction first) => CanApply ? Texts.Get("GuidanceAdviceFieldSimulated")
        : AdviceForBig(first) is not null ? Texts.Get("GuidanceAdviceFieldBig") : Texts.Get("GuidanceAdviceField");

    /// <summary>How to go about the instructions.</summary>
    /// <param name="instructions">The instructions, the largest first; not empty.</param>
    /// <returns>The advice.</returns>
    internal static string Advice(IReadOnlyList<ScrewInstruction> instructions) => AdviceForBig(instructions[0]) ?? Texts.Get("GuidanceAdvice");

    /// <summary>How to go about a turn of more than half a turn.</summary>
    /// <param name="instruction">The turn.</param>
    /// <returns>The advice, or null for a smaller turn.</returns>
    internal static string? AdviceForBig(ScrewInstruction instruction) => Math.Abs(instruction.Turns) > 0.5 ? Texts.Get("GuidanceAdviceBig") : null;

    /// <summary>What comes after being collimated.</summary>
    /// <param name="mode">The mode.</param>
    /// <returns>The text.</returns>
    internal static string CollimatedHint(AnalysisMode mode) => mode == AnalysisMode.Coarse
        ? Texts.Get("GuidanceCollimatedCoarse")
        : Texts.Get("GuidanceCollimatedFine");
}
