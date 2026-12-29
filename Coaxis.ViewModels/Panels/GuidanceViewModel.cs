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
}

/// <summary>One screw to turn.</summary>
public sealed class ScrewStep : ObservableObject
{
    /// <summary>Backs <see cref="Instruction"/>.</summary>
    private ScrewInstruction instruction;

    /// <summary>Creates a step.</summary>
    /// <param name="instruction">The turn.</param>
    internal ScrewStep(ScrewInstruction instruction) => this.instruction = instruction;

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
            nameof(ScopeSession.Telescope), nameof(ScopeSession.Focuser), nameof(ScopeSession.FocusSide), nameof(ScopeSession.LatestResult))
    {
        CalibrateCommand = Command(session.StartScrewCalibration, () => session.CanCalibrateScrews);
        KeepCommand = Command(session.KeepScrewCalibration, () => Panel == GuidancePanel.Doubtful && Guidance.CalibrationDoubt != CalibrationDoubt.OtherSide);
        InsideCommand = Command(() => session.SetFocusSide(FocusSide.Inside), () => AsksSide);
        OutsideCommand = Command(() => session.SetFocusSide(FocusSide.Outside), () => AsksSide);
        DefocusCommand = Command(() => session.Defocus(), () => session.CanDefocus
            && (Panel == GuidancePanel.Focus || (Panel == GuidancePanel.Doubtful && Guidance.CalibrationDoubt == CalibrationDoubt.OtherSide)));
        DoneCommand = Command(session.ConfirmScrewTurned, () => Panel == GuidancePanel.Calibrating && Phase!.Kind == CalibrationPhaseKind.AwaitingTurn);
        CancelCommand = Command(session.CancelScrewCalibration, () => Phase is not null);
        SwitchToFineCommand = Command(() => session.SetAnalysisMode(AnalysisMode.Fine),
            () => Panel == GuidancePanel.Collimated && Guidance.Mode == AnalysisMode.Coarse);
        ApplyCommand = Add(new RelayCommand<ScrewStep>(
            step => { if (step is not null) session.SimulateScrewTurn(step.Instruction); }, step => step is not null && CanApply));
    }

    /// <summary>Which panel is shown.</summary>
    public GuidancePanel Panel => Guidance.IsPaused ? GuidancePanel.Paused
        : Phase is not null ? GuidancePanel.Calibrating
        : Guidance.IsCollimated ? GuidancePanel.Collimated
        : Guidance.IsSeeingTooPoor ? GuidancePanel.SeeingTooPoor
        : Guidance.FocusNeed != FocusNeed.None ? GuidancePanel.Focus
        : Guidance.CalibrationDoubt is not null ? GuidancePanel.Doubtful
        : Guidance.IsCalibrated ? GuidancePanel.Instructions : GuidancePanel.Uncalibrated;

    /// <summary>The panel's title.</summary>
    public string Title => Panel switch
    {
        GuidancePanel.Paused => Session.Focuser.IsBusy ? Texts.Get("GuidanceTitlePausedFocuser") : Texts.Get("GuidanceTitlePaused"),
        GuidancePanel.Calibrating => Texts.Get("GuidanceTitleCalibrating"),
        GuidancePanel.Collimated => Texts.Get("GuidanceTitleCollimated"),
        GuidancePanel.SeeingTooPoor => Texts.Get("GuidanceTitleSeeingTooPoor"),
        GuidancePanel.Focus => FocusTitle(Guidance.FocusNeed),
        GuidancePanel.Doubtful => Guidance.CalibrationDoubt switch
        {
            CalibrationDoubt.GotWorse => Texts.Get("GuidanceTitleGotWorse"),
            CalibrationDoubt.OtherSide => Texts.Get("GuidanceTitleOtherSide"),
            _ => Texts.Get("GuidanceTitleMayHaveMoved"),
        },
        GuidancePanel.Instructions => Guidance.Instructions.Count == 0 ? Texts.Get("GuidanceTitleMeasuring")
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
        GuidancePanel.Calibrating => Phase!.Kind switch
        {
            CalibrationPhaseKind.MeasuringBaseline => Mirror == Mirror.Primary
                ? Texts.Get("GuidanceHintPickScrewPrimary")
                : Texts.Get("GuidanceHintPickScrew"),
            CalibrationPhaseKind.AwaitingTurn => Session.UsesSimulatedStar
                ? Texts.Get("GuidanceHintSimulated")
                : Texts.Get("GuidanceHintRecenter"),
            _ => null,
        },
        GuidancePanel.Collimated when Session.Telescope.Type == TelescopeType.Rc => Texts.Get("GuidanceCollimatedRc"),
        GuidancePanel.Collimated => CollimatedHint(Guidance.Mode),
        GuidancePanel.SeeingTooPoor => Guidance.Mode == AnalysisMode.Coarse
            ? Texts.Get("GuidanceSeeingTooPoorCoarse")
            : Texts.Get("GuidanceSeeingTooPoorFine"),
        GuidancePanel.Doubtful => Guidance.CalibrationDoubt switch
        {
            CalibrationDoubt.GotWorse => Texts.Get("GuidanceHintGotWorse"),
            CalibrationDoubt.OtherSide => Session.CalibratedSide == FocusSide.Inside
                ? Texts.Get("GuidanceHintCalibratedInside") : Texts.Get("GuidanceHintCalibratedOutside"),
            _ when Session.CalibratedSide is null => Texts.Get("GuidanceHintSideNotSaved"),
            _ => Texts.Get("GuidanceHintMayHaveMoved"),
        },
        GuidancePanel.Instructions => Guidance.Instructions.Count == 0 ? null : Advice(Guidance.Instructions),
        _ => Guidance.Mode == AnalysisMode.Coarse
            ? Texts.Get("GuidanceHintArrowCoarse")
            : Texts.Get("GuidanceHintArrowFine"),
    };

    /// <summary>Why the results are less certain than usual, or null: an RC has, or may have, a reducer or flattener.</summary>
    public string? Caution => Session.Telescope switch
    {
        { Type: TelescopeType.Rc, HasReducerOrFlattener: Answer.Yes } => Texts.Get("GuidanceCautionReducer"),
        { Type: TelescopeType.Rc, HasReducerOrFlattener: Answer.Unknown } => Texts.Get("GuidanceCautionReducerUnknown"),
        _ => null,
    };

    /// <summary>The mirror whose screws are meant, for the drawing.</summary>
    public Mirror Mirror => Guidance.Mirror;

    /// <summary>The screw the wizard is about, for the drawing; null when none.</summary>
    public ScrewID? Screw => Phase?.Screw;

    /// <summary>True while the wizard measures (shows progress).</summary>
    public bool IsMeasuring => Panel == GuidancePanel.Calibrating && Phase!.IsMeasuring;

    /// <summary>How much of the measurement is done, 0 to 1.</summary>
    public double MeasurementProgress => Guidance.MeasurementProgress;

    /// <summary>True when the wizard failed: <see cref="Text"/> says why and <see cref="CalibrateCommand"/> is "Try Again".</summary>
    public bool HasFailed => Phase?.Kind == CalibrationPhaseKind.Failed;

    /// <summary>The screws to turn, the largest turn first.</summary>
    public IReadOnlyList<ScrewStep> Steps
    {
        get
        {
            IReadOnlyList<ScrewInstruction> now = Panel == GuidancePanel.Instructions ? Guidance.Instructions : Array.Empty<ScrewInstruction>();
            if (steps.Select(s => s.Instruction.Screw).SequenceEqual(now.Select(i => i.Screw)))
                for (int i = 0; i < now.Count; i++) steps[i].Instruction = now[i];
            else steps = now.Select(i => new ScrewStep(i)).ToArray();
            return steps;
        }
    }

    /// <summary>True when the app can turn the screws itself (the simulated star).</summary>
    public bool CanApply => Session.UsesSimulatedStar;

    /// <summary>The text of the button for <see cref="CalibrateCommand"/>.</summary>
    public string CalibrateLabel => HasFailed ? Texts.Get("GuidanceTryAgain") : Panel == GuidancePanel.Doubtful ? Texts.Get("GuidanceRecalibrate") : Texts.Get("GuidanceCalibrate");

    /// <summary>The text of the button for <see cref="KeepCommand"/>.</summary>
    public string KeepLabel => Guidance.CalibrationDoubt == CalibrationDoubt.GotWorse ? Texts.Get("GuidanceKeepGoing") : Texts.Get("GuidanceNotMoved");

    /// <summary>Starts the wizard, also after a failure.</summary>
    public IRelayCommand CalibrateCommand { get; }

    /// <summary>Goes on with a calibration that may not fit.</summary>
    public IRelayCommand KeepCommand { get; }

    /// <summary>The user says that the star is inside focus.</summary>
    public IRelayCommand InsideCommand { get; }

    /// <summary>The user says that the star is outside focus.</summary>
    public IRelayCommand OutsideCommand { get; }

    /// <summary>Lets the focuser give the star the right size, on the side of the screw calibration when there is one.</summary>
    public IRelayCommand DefocusCommand { get; }

    /// <summary>The user has turned the screw.</summary>
    public IRelayCommand DoneCommand { get; }

    /// <summary>Ends the wizard.</summary>
    public IRelayCommand CancelCommand { get; }

    /// <summary>Goes on to Fine mode.</summary>
    public IRelayCommand SwitchToFineCommand { get; }

    /// <summary>Turns a simulated screw as the given step says.</summary>
    public IRelayCommand<ScrewStep> ApplyCommand { get; }

    /// <summary>True while the user is asked for the side of focus.</summary>
    private bool AsksSide => Panel == GuidancePanel.Focus && Guidance.FocusNeed == FocusNeed.Side;

    /// <summary>What to do about the focus.</summary>
    private string FocusHint
    {
        get
        {
            if (Guidance.FocusNeed != FocusNeed.Side && DefocusCommand.CanExecute(null)) return Texts.Get("FocusHintMotor");
            return (Guidance.FocusNeed, Session.FocusSide) switch
            {
                (FocusNeed.TooClose, FocusSide.Inside) => Texts.Get("FocusHintCloseInside"),
                (FocusNeed.TooClose, FocusSide.Outside) => Texts.Get("FocusHintCloseOutside"),
                (FocusNeed.TooClose, _) => Texts.Get("FocusHintClose"),
                (FocusNeed.TooFar, FocusSide.Inside) => Texts.Get("FocusHintFarInside"),
                (FocusNeed.TooFar, FocusSide.Outside) => Texts.Get("FocusHintFarOutside"),
                (FocusNeed.TooFar, _) => Texts.Get("FocusHintFar"),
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

    /// <summary>What is wrong with the focus, or what is asked about it.</summary>
    /// <param name="need">What is needed; not <see cref="FocusNeed.None"/>.</param>
    /// <returns>The title.</returns>
    internal static string FocusTitle(FocusNeed need) => need switch
    {
        FocusNeed.TooClose => Texts.Get("FocusTitleTooClose"),
        FocusNeed.TooFar => Texts.Get("FocusTitleTooFar"),
        _ => Texts.Get("FocusTitleSide"),
    };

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
