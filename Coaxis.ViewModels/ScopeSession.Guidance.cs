// Coaxis.ViewModels/ScopeSession.Guidance.cs
// Purpose:
//   The session's guidance: the screw-calibration wizard, instructions, the verdict, focus and seeing.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using Coaxis.Core;

namespace Coaxis.ViewModels;

/// <content>What the measurements mean and what to do about them.</content>
public sealed partial class ScopeSession
{
    /// <summary>Smoothed samples needed for instructions.</summary>
    internal const int InstructionSamples = 5;

    /// <summary>Smoothed samples needed for one screw-calibration measurement.</summary>
    private const int CalibrationSamples = 10;

    /// <summary>Confidence needed for one screw-calibration measurement, 0 to 1.</summary>
    private const double CalibrationConfidence = 0.35;

    /// <summary>Decides when the scope is collimated.</summary>
    private readonly CollimationDetector detector = new();

    /// <summary>Notices when a screw calibration may no longer fit.</summary>
    private readonly CalibrationMonitor calibrationMonitor = new();

    /// <summary>Follows the star's size.</summary>
    private readonly FocusTracker focusTracker = new();

    /// <summary>Rates how steady the air is.</summary>
    private readonly SeeingMonitor seeingMonitor = new(maxGap: SeeingMonitor.SlowestFrames);

    /// <summary>The active profile's screw calibrations, per mirror and kind of measurement.</summary>
    private Dictionary<(Mirror Mirror, AnalysisMode Mode), ScrewCalibration> calibrations = new();

    /// <summary>The wizard while it runs, or null.</summary>
    private ScrewCalibrator? calibrator;

    /// <summary>Backs <see cref="Guidance"/>.</summary>
    private GuidanceState guidance = new();

    /// <summary>Backs <see cref="Focus"/>.</summary>
    private FocusReading? focus;

    /// <summary>Backs <see cref="Seeing"/>.</summary>
    private SeeingReading? seeing;

    /// <summary>The wizard's step, the screw instructions, or the verdict.</summary>
    public GuidanceState Guidance { get => guidance; private set => SetProperty(ref guidance, value); }

    /// <summary>Fine mode: the star's size now and the best seen; null until measured.</summary>
    public FocusReading? Focus { get => focus; private set => SetProperty(ref focus, value); }

    /// <summary>How steady the air is, against what is still useful; null until measured.</summary>
    public SeeingReading? Seeing { get => seeing; private set => SetProperty(ref seeing, value); }

    /// <summary>The uncertainty of <see cref="Estimate"/>, in the units of its error; null until measured. Changes with <see cref="Estimate"/> and <see cref="Seeing"/>.</summary>
    public double? Uncertainty => IsSecondaryStep ? balance.Uncertainty
        : MeasurementUncertainty.Of(Estimate, Seeing) is not { } u ? null
        : IsComaMeasured ? ActiveScrewCalibration!.SecondaryOffset!.UncertaintyOfComa(u) : u;

    /// <summary>
    /// Whether the error counts as too small to measure: it is so now, or the verdict of collimated stands. False while the
    /// seeing is too poor to say so, and while it is not known how much of the shadow's offset is coma.
    /// </summary>
    public bool IsWithinUncertainty => detector.Verdict switch
    {
        CollimationVerdict.Collimated => true,
        CollimationVerdict.SeeingTooPoor => false,
        _ => !IsComaUnknown && IsErrorHidden && Uncertainty <= MeasurementUncertainty.Limit(GuidedMode),
    };

    /// <summary>Whether the error is smaller than its uncertainty at this moment.</summary>
    private bool IsErrorHidden => Estimate is { } e && e.Error < JudgedUncertainty;

    /// <summary>Play a sound when the scope becomes collimated.</summary>
    public bool SoundCues => preferences.SoundCues;

    /// <summary>With a calibrated mount, recenter around screw steps and while collimating.</summary>
    public bool AutoRecenter => preferences.AutoRecenter;

    /// <summary>Calibrating the mount measures its backlash, and the app's own moves make up for it on each reversal.</summary>
    public bool CompensatesBacklash => preferences.CompensatesBacklash;

    /// <summary>The mirror whose screws are calibrated and turned now, or were when the replayed frame was recorded.</summary>
    private Mirror Mirror => recordedMirror ?? (IsSecondaryStep ? Mirror.Secondary : Telescope.CenterStarMirror);

    /// <summary>The screw calibration for the mirror and the measurement in use, or null.</summary>
    private ScrewCalibration? ActiveScrewCalibration => calibrations.GetValueOrDefault((Mirror, GuidedMode));

    /// <summary>True when the wizard has enough samples, but they differ too much to be used.</summary>
    internal bool IsCalibrationUnsteady => calibrator is { Phase.IsMeasuring: true }
        && Estimate is { SampleCount: >= CalibrationSamples, Confidence: not >= CalibrationConfidence };

    /// <summary>Switches between Coarse and Fine; every measurement starts over.</summary>
    /// <param name="mode">The mode.</param>
    public void SetAnalysisMode(AnalysisMode mode)
    {
        services.Ui.VerifyAccess();
        if (mode == AnalysisMode) return;
        EndRounds();
        AnalysisMode = mode;
        calibrator = null; // calibrations are per mode
        calibrationMonitor.Restart();
        if (Focuser.Activity == FocuserActivity.Defocusing) _ = focusing.StopAsync();
        defocus.Reset();
        if (Focuser.Side is null)
        {
            // The two modes need the star at different distances from focus, so the user is about to turn the focuser.
            lastSide = null;
            OnPropertyChanged(nameof(FocusSide));
        }
        ResetMeasurements();
    }

    /// <summary>
    /// Starts the wizard that learns what each screw does. Ignored until the side of focus is known, because what it learns
    /// belongs to that side, while the focuser moves, and when the star is too close to or too far from focus.
    /// </summary>
    public void StartScrewCalibration()
    {
        services.Ui.VerifyAccess();
        if (!CanCalibrateScrews || FocusSide is not { } side) return;
        if (NeedsLooseLocks)
        {
            LoosenToCalibrate();
            return;
        }
        if (IsSecondaryStep) rounds.SecondaryTurned(); // the turns to come may not cancel out
        calibrator = new ScrewCalibrator(GuidedMode, Mirror, side);
        AwaitsTurn = false;
        starShifts.Clear();
        shiftMeter.Restart();
        ForgetFirstSide(); // the turns to come change the coma
        ForgetField(); // and the field stars
        ResetEstimate();
        detector.Reset();
        RefreshGuidance();
        RecenterForScrewStep(); // measure the baseline with the star centred
    }

    /// <summary>
    /// The user finished turning the screw that the wizard asked for, or in the secondary step the one that it was told to turn, or
    /// did what was asked with the locking screws; ignored at any other time and while guidance is paused.
    /// </summary>
    public void ConfirmScrewTurned()
    {
        services.Ui.VerifyAccess();
        if (Guidance.IsPaused) return;
        if (Guidance.Locks is not null)
        {
            ConfirmLocks();
            return;
        }
        if (calibrator is null) ConfirmSecondaryTurn();
        if (calibrator is not { Phase: { Kind: CalibrationPhaseKind.AwaitingTurn, Screw: { } screw } } wizard) return;
        (source as SyntheticFrameSource)?.TurnScrew(screw, wizard.Step, Mirror);
        wizard.ConfirmTurn();
        ResetEstimate(); // measure only frames taken after the turn
        ForgetField();
        RefreshGuidance();
        if (wizard.Mirror == Mirror.Primary) framesToRecenter = FreshFrames; // first see how far the turn moved the star
        else RecenterForScrewStep(); // a turn moves the star
    }

    /// <summary>Repeats the turn that made no measurable change in the wizard; ignored when there is none.</summary>
    public void RepeatScrewTurn()
    {
        services.Ui.VerifyAccess();
        if (calibrator is not { UnfeltScrew: not null } wizard) return;
        wizard.RepeatTurn();
        ResetEstimate();
        ForgetField();
        RefreshGuidance();
        RecenterForScrewStep(); // measure with the star centred
    }

    /// <summary>Leaves the wizard without changing the calibration.</summary>
    public void CancelScrewCalibration()
    {
        services.Ui.VerifyAccess();
        calibrator = null;
        if (IsLooseningToCalibrate) CancelLocks();
        if (IsSecondaryStep) SecondaryTurned(); // perhaps, without saying so
        else RefreshGuidance();
    }

    /// <summary>
    /// Goes on with the calibration that <see cref="GuidanceState.CalibrationDoubt"/> is about. Ignored for one made on the
    /// other side of focus, unless it fits both, and until the side is known. One made before the app asked for the side then belongs to this side.
    /// </summary>
    public void KeepScrewCalibration()
    {
        services.Ui.VerifyAccess();
        if (FocusSide is not { } side || ActiveScrewCalibration is not { } kept || (!kept.FitsBothSides && (kept.Side ?? side) != side)) return;
        if (kept.Side is null)
        {
            calibrations[(kept.Mirror, kept.Mode)] = kept with { Side = side };
            PersistCalibrations();
        }
        calibrationMonitor.Keep(GuidedMode, calibrations.Values.Where(c => c.Mirror == Mirror));
        RefreshGuidance();
    }

    /// <summary>Forgets the screw calibration for the current mirror and mode.</summary>
    public void ClearScrewCalibration()
    {
        services.Ui.VerifyAccess();
        calibrations.Remove((Mirror, GuidedMode));
        ForgetFirstSide(); // the comparison was for that screw calibration
        PersistCalibrations();
        RefreshGuidance();
    }

    /// <summary>Simulated star only: turns a simulated screw of the mirror that is guided now.</summary>
    /// <param name="instruction">The screw and how far.</param>
    public void SimulateScrewTurn(ScrewInstruction instruction)
    {
        services.Ui.VerifyAccess();
        if (source is not SyntheticFrameSource star) return;
        star.TurnScrew(instruction.Screw, instruction.Turns, Mirror);
        ResetEstimate(); // the pattern just changed
        ForgetField();
        AwaitsTurn = false;
        if (!IsSecondaryStep) return;
        rounds.SecondaryTurned();
        RefreshGuidance(); // the frames that go on do not renew it
    }

    /// <summary>Turns the collimated sound on or off.</summary>
    /// <param name="enabled">Whether to play it.</param>
    public void SetSoundCues(bool enabled)
    {
        services.Ui.VerifyAccess();
        UpdatePreferences(p => p with { SoundCues = enabled });
        OnPropertyChanged(nameof(SoundCues));
    }

    /// <summary>Turns recentering while collimating on or off. A stop turns it off, and only this turns it on again.</summary>
    /// <param name="enabled">Whether to recenter.</param>
    public void SetAutoRecenter(bool enabled)
    {
        services.Ui.VerifyAccess();
        SaveAutoRecenter(enabled);
        if (enabled) _ = coordinator.AllowAutoRecenter();
    }

    /// <summary>Changes and keeps whether to recenter while collimating.</summary>
    /// <param name="enabled">Whether to recenter.</param>
    private void SaveAutoRecenter(bool enabled)
    {
        UpdatePreferences(p => p with { AutoRecenter = enabled });
        OnPropertyChanged(nameof(AutoRecenter));
    }

    /// <summary>Turns measuring the mount's backlash and making up for it on or off.</summary>
    /// <param name="enabled">Whether it is on.</param>
    public void SetCompensatesBacklash(bool enabled)
    {
        services.Ui.VerifyAccess();
        UpdatePreferences(p => p with { CompensatesBacklash = enabled });
        coordinator.CompensatesBacklash = enabled;
        OnPropertyChanged(nameof(CompensatesBacklash));
    }

    /// <summary>Forgets the best focus, for example after the seeing changed.</summary>
    public void ResetFocus()
    {
        services.Ui.VerifyAccess();
        focusTracker.Reset();
        Focus = null;
    }

    /// <summary>Takes the active profile's screw calibrations into use.</summary>
    private void LoadCalibrations()
    {
        calibrations = new Dictionary<(Mirror, AnalysisMode), ScrewCalibration>();
        foreach (ScrewCalibration c in profileStore.Active.Calibrations) calibrations[(c.Mirror, c.Mode)] = c; // the last of a mirror and mode wins
    }

    /// <summary>Saves the screw calibrations in the active profile, unless they come from a recording.</summary>
    private void PersistCalibrations()
    {
        if (IsReplaying) return;
        ScrewCalibration[] values = calibrations.Values.OrderBy(c => c.Mirror).ThenBy(c => c.Mode).ToArray();
        UpdateActiveProfile(p => p with { Calibrations = values });
    }

    /// <summary>Updates the focus meter and the seeing from a frame.</summary>
    /// <param name="result">The analysis.</param>
    /// <param name="timestamp">When the frame was taken, seconds.</param>
    private void MeasureFocusAndSeeing(AnalysisResult result, double timestamp)
    {
        if (result.Mode == AnalysisMode.Fine && result.HalfFluxRadius is { } size)
        {
            focusTracker.Add(size);
            Focus = focusTracker.Reading;
        }
        seeingMonitor.Add(result, timestamp);
        Seeing = seeingMonitor.Reading(MeasurementUncertainty.SeeingReference(AnalysisMode));
    }

    /// <summary>Advances the wizard and the verdict after each frame.</summary>
    /// <param name="measured">Whether the frame could be measured (its star was found).</param>
    private void UpdateGuidance(bool measured)
    {
        if (IsSecondaryStep) // its measurements come with the pictures of the field
        {
            RefreshGuidance();
            return;
        }
        if (calibrator is { Phase.IsMeasuring: true } wizard
            && Estimate is { SampleCount: >= CalibrationSamples, Confidence: >= CalibrationConfidence } e) RecordScrewStep(wizard, e);
        if (calibrator is null)
        {
            CompareSides(measured);
            if (detector.Update(IsComaUnknown ? null : Estimate, Uncertainty, Elapsed, measured)) AnnounceVerdict();
            calibrationMonitor.Observe(Estimate, measured, IsComaUnknown ? null : ActiveScrewCalibration, detector.IsCollimated,
                services.Time.GetUtcNow().ToUnixTimeMilliseconds() / 1000.0, Uncertainty);
            FollowLocks();
        }
        LogHistory();
        RefreshGuidance();
    }

    /// <summary>Gives the wizard a measurement, and keeps the screw calibration when that was the last one.</summary>
    /// <param name="wizard">The wizard, while it measures.</param>
    /// <param name="measurement">The measurement.</param>
    private void RecordScrewStep(ScrewCalibrator wizard, RollingEstimator.Estimate measurement)
    {
        if (wizard.Mirror == Mirror.Primary) TakeStarShift(wizard);
        wizard.Record(GuidanceSolver.ErrorVector(measurement), Uncertainty ?? Seeing?.Scatter ?? 0,
            measurement.Mode == AnalysisMode.Fine ? null : measurement.Radius); // an asymmetry is not a share of a radius
        ResetEstimate();
        if (wizard.Result is { } result)
        {
            calibrations[(result.Mirror, result.Mode)] = result is { Mirror: Mirror.Primary, FitsBothSides: true } ? result with { StarShifts = starShifts } : result;
            PersistCalibrations();
            calibrator = null;
            calibrationMonitor.Calibrated(result.Mode);
            services.Feedback.CalibrationFinished();
        }
        else services.Feedback.Step();
    }

    /// <summary>Rebuilds <see cref="Guidance"/> from the state behind it.</summary>
    private void RefreshGuidance()
    {
        ScrewCalibration? calibration = ActiveScrewCalibration;
        var g = new GuidanceState
        {
            Mode = GuidedMode,
            Mirror = Mirror,
            IsCalibrated = calibration is not null,
            CalibrationStep = ScrewCalibrator.StepFor(GuidedMode),
            FocusNeed = SizeNeed != FocusNeed.None ? SizeNeed : FocusSide is null ? FocusNeed.Side : FocusNeed.None,
            // A moving focuser changes what is asked about the focus. While the mount moves, there is nothing to pause with
            // neither a wizard that goes on nor a calibration.
            IsPaused = Focuser.IsBusy || !MountIsIdle && (calibrator is null ? calibration is not null : calibrator.Phase.Kind != CalibrationPhaseKind.Failed),
        };
        if (calibrator is not null)
        {
            Guidance = g with
            {
                CalibrationPhase = calibrator.Phase,
                UnfeltScrew = calibrator.UnfeltScrew,
                MeasurementProgress = Math.Min(1, (double)(Estimate?.SampleCount ?? 0) / CalibrationSamples),
            };
            return;
        }
        g = g with { IsCollimated = IsCollimated, IsStepDone = IsStepDone, Locks = UsesLocks ? rounds.Locks : null, IsSeeingTooPoor = detector.Verdict == CollimationVerdict.SeeingTooPoor };
        if (g.IsPaused)
        {
            Guidance = g;
            return;
        }
        bool hasVerdict = detector.Verdict != CollimationVerdict.None;
        if (!hasVerdict && calibration is not null) g = g with { CalibrationDoubt = DoubtAbout(calibration) };
        if (IsComaUnknown && calibration is not null && g.CalibrationDoubt is null) g = g with { Comparison = ComparisonStep() };
        if (!hasVerdict && calibration is not null && g.CalibrationDoubt is null) g = g with { Stall = rounds.Stall };
        // An error that cannot be told from none gives no direction to turn in. Locked screws cannot be turned.
        if (!hasVerdict && g.Stall is null && !NeedsLooseLocks && !IsErrorHidden && g.Comparison is null && g.FocusNeed == FocusNeed.None && g.CalibrationDoubt is null && calibration is not null
            && IsMeasured && Estimate is { } e)
        {
            IReadOnlyList<ScrewInstruction> turns = Uncertainty is null
                ? GuidanceSolver.Solve(GuidanceSolver.ErrorVector(e), calibration) : GuidanceSolver.SolveFully(GuidanceSolver.ErrorVector(e), calibration);
            if (IsSecondaryStep) turns = WithoutOvershoot(turns);
            StarRoom room = StarRoom.Enough;
            if (LatestResult is { } star) (turns, room) = StarShift.Limit(turns, calibration, star);
            g = g with { Instructions = turns, StarRoom = room };
        }
        if (IsSecondaryStep && g.Instructions.Count > 0) AwaitsTurn = true;
        Guidance = g;
    }

    /// <summary>Why a screw calibration may not fit the star as it is now.</summary>
    /// <param name="calibration">The calibration for the mirror and the mode in use.</param>
    /// <returns>The reason, or null when there is none.</returns>
    private CalibrationDoubt? DoubtAbout(ScrewCalibration calibration) =>
        !calibration.FitsBothSides && calibration.Side is { } made && FocusSide is { } now && made != now ? CalibrationDoubt.OtherSide
        : calibration.Side is null ? CalibrationDoubt.MayHaveMoved // also when one for another mode is trusted
        : calibrationMonitor.Doubt(GuidedMode);

    /// <summary>Forgets everything measured from frames: the estimate, the verdict, focus and seeing.</summary>
    private void ResetMeasurements()
    {
        ForgetFirstSide();
        ForgetField();
        ResetEstimate();
        detector.Reset();
        ResetFocusAndSeeing();
        RefreshGuidance();
    }

    /// <summary>Forgets the focus and the seeing.</summary>
    private void ResetFocusAndSeeing()
    {
        ResetFocus();
        seeingMonitor.Reset();
        Seeing = null;
    }
}
