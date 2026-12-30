// Coaxis.ViewModels/ScopeSession.Secondary.cs
// Purpose:
//   The secondary step of an RC: when it is on, what a picture of the field says about the secondary's tilt, and which pictures count.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Coaxis.Core;

namespace Coaxis.ViewModels;

/// <content>The secondary step.</content>
public sealed partial class ScopeSession
{
    /// <summary>Averages the balance of the astigmatism over the pictures since the last turn.</summary>
    private readonly FieldBalanceMeter balance = new();

    /// <summary>Backs <see cref="IsSecondaryStep"/>.</summary>
    private bool isSecondaryStep;

    /// <summary>Whether the user had the field stars measured before the secondary step began.</summary>
    private bool showedFieldBefore;

    /// <summary>Backs <see cref="AwaitsTurn"/>.</summary>
    private bool awaitsTurn;

    /// <summary>
    /// Whether the secondary of an RC is adjusted by the field stars. Then <see cref="Estimate"/> is the imbalance of the
    /// astigmatism, and the star in the centre only shows the focus and where to recenter.
    /// </summary>
    public bool IsSecondaryStep => isSecondaryStep;

    /// <summary>What the guidance is made from: the field stars in the secondary step, or else the star in the centre as <see cref="AnalysisMode"/> says.</summary>
    internal AnalysisMode GuidedMode => IsSecondaryStep ? AnalysisMode.Field : AnalysisMode;

    /// <summary>
    /// Whether the measurement is good enough for instructions. In the secondary step that takes two pictures or more that agree, so that the
    /// telescope stood still from the first to the last, and more of them while the error is not much larger than its uncertainty: the direction of
    /// such an error is mostly noise, and turning by it leads from screw to screw. An instruction that was given stays.
    /// </summary>
    internal bool IsMeasured => !IsSecondaryStep ? Estimate is { SampleCount: >= InstructionSamples } e && e.Mode == GuidedMode
        : HasAgreement && (AwaitsTurn || IsErrorHidden || Estimate!.Error > detector.ReleaseFactor * Uncertainty || IsBalanceKnownTo(MeasurementUncertainty.FieldLimit / 2));

    /// <summary>
    /// Whether the secondary step has asked for a turn that the user has not confirmed. It stays so when a picture taken during the turn takes the
    /// instruction away: the user then still says when the turn is finished.
    /// </summary>
    internal bool AwaitsTurn { get => awaitsTurn; private set => SetProperty(ref awaitsTurn, value); }

    /// <summary>Whether two pictures of the field or more agree since the last turn.</summary>
    private bool HasAgreement => Estimate is { Mode: AnalysisMode.Field, SampleCount: >= CalibrationSamples };

    /// <summary>
    /// The uncertainty that the error is judged with. More pictures make <see cref="Uncertainty"/> smaller than needed, but a screw cannot be turned
    /// as finely as that: "a tiny amount" of 1/64 turn changes the imbalance of the simulated RC by 1.3 %, so that such turns can leave up to
    /// 0.8 % and then lead from screw to screw without end. So in the secondary step it counts as at least the limit, and once there
    /// is a verdict as so much that the error must exceed the limit by the detector's margin to end it.
    /// </summary>
    private double? JudgedUncertainty => IsSecondaryStep && Uncertainty is { } u
        ? Math.Max(u, MeasurementUncertainty.FieldLimit * (detector.Verdict == CollimationVerdict.None ? 1 : CollimationDetector.LimitMargin / detector.ReleaseFactor)) : Uncertainty;

    /// <summary>
    /// Changes between the primary and the secondary step; every measurement starts over. The secondary step needs
    /// <see cref="CanShowField"/>, and measures the field stars for as long as it lasts.
    /// </summary>
    /// <param name="on">True for the secondary step.</param>
    public void SetSecondaryStep(bool on)
    {
        services.Ui.VerifyAccess();
        if (on == IsSecondaryStep || (on && !CanShowField)) return;
        if (on)
        {
            passedComa = IsStepDone && Estimate is { } coma && Uncertainty is { } known ? (coma, known, Seeing?.Rating) : null;
            rounds.BeginSecondary(IsStepDone);
            showedFieldBefore = ShowsField;
            SetShowsField(true);
        }
        else rounds.BeginNextRound();
        isSecondaryStep = on;
        AwaitsTurn = false;
        if (!on && !showedFieldBefore) SetShowsField(false);
        calibrator = null; // it was for the other mirror
        calibrationMonitor.Restart();
        ForgetFirstSide(); // the turns to come change the coma
        ForgetField();
        ResetEstimate();
        detector.Reset();
        RefreshGuidance();
        OnPropertyChanged(nameof(IsSecondaryStep));
    }

    /// <summary>
    /// The user has turned a screw of the secondary as told. Only pictures taken from now on count. Ignored when no turn was asked for.
    /// </summary>
    private void ConfirmSecondaryTurn()
    {
        if (!AwaitsTurn) return;
        SecondaryTurned();
        RecenterForScrewStep(); // a turn moves the star
    }

    /// <summary>A screw of the secondary may have been turned: forgets every picture from before, also one that is being taken.</summary>
    private void SecondaryTurned()
    {
        rounds.SecondaryTurned();
        AwaitsTurn = false;
        ForgetField();
        ResetEstimate();
        detector.Reset();
        RefreshGuidance();
    }

    /// <summary>Uses a picture of the field for the secondary step: for the screw calibration, or for the instructions and the verdict.</summary>
    /// <param name="reading">The field stars.</param>
    private void MeasureBalance(FieldReading reading)
    {
        if (FocusSide is not { } side || SizeNeed != FocusNeed.None) return;
        if (FieldBalance.Of(reading, side) is not { } pattern)
        {
            MissBalance();
            return;
        }
        bool wasReady = Guidance.Instructions.Count > 0;
        if (!balance.Add(pattern))
        {
            detector.Reset(); // a screw was turned; the next pictures show how far
            rounds.SecondaryTurned();
        }
        Estimate = CurrentEstimate();
        if (calibrator is { } wizard)
        {
            // A response is the difference of two measurements, so they must be better than for an instruction.
            if (wizard.Phase.IsMeasuring && IsBalanceKnownTo(MeasurementUncertainty.FieldLimit / 2) && Estimate is { Confidence: >= CalibrationConfidence } e) RecordScrewStep(wizard, e);
        }
        else
        {
            // As long as more pictures make it surer, there is no new verdict, and one that was given stands.
            bool hasPassed = IsBalanceKnownTo(MeasurementUncertainty.FieldLimit / 2) && detector.Update(Estimate, JudgedUncertainty, Elapsed);
            if (AwaitsTurn && detector.Verdict != CollimationVerdict.None)
            {
                rounds.SecondaryTurned(); // perhaps, without saying so and without a picture that shows it
                AwaitsTurn = false;
            }
            if (hasPassed) AnnounceVerdict();
            calibrationMonitor.Observe(Estimate, true, ActiveScrewCalibration, detector.IsCollimated, services.Time.GetUtcNow().ToUnixTimeMilliseconds() / 1000.0, Uncertainty);
            if (IsMeasured && ActiveScrewCalibration is { } calibration && DoubtAbout(calibration) is null)
                rounds.Arrived(detector.Verdict != CollimationVerdict.None || IsErrorHidden ? null : Estimate?.Error);
        }
        LogHistory();
        RefreshGuidance();
        if (!wasReady && Guidance.Instructions.Count > 0) services.Feedback.Step(); // the measurement is ready
    }

    /// <summary>A picture of the field could not be used. After several in a row the measurement is dropped, and with it the instruction or the verdict.</summary>
    private void MissBalance()
    {
        if (!balance.Miss()) return;
        ResetEstimate();
        detector.Reset();
        RefreshGuidance();
    }

    /// <summary>
    /// Halves the turns that are smaller than the smallest one with a name, so that they are called a tiny amount. Named, they would be rounded
    /// up, and with nothing on screen that moves during the turn the user would go too far: from screw to screw without end.
    /// The next measurement gives the rest.
    /// </summary>
    /// <param name="turns">The turns that correct the telescope.</param>
    /// <returns>The turns to show, the largest first.</returns>
    private static IReadOnlyList<ScrewInstruction> WithoutOvershoot(IReadOnlyList<ScrewInstruction> turns) => turns
        .Select(t => Math.Abs(t.Turns) is >= GuidanceSolver.TinyTurn and < 2 * GuidanceSolver.TinyTurn ? t with { Turns = t.Turns / 2 } : t)
        .OrderByDescending(t => Math.Abs(t.Turns)).ToArray();

    /// <summary>Whether the imbalance is known as well as needed, or as well as it can be.</summary>
    /// <param name="uncertainty">The uncertainty needed.</param>
    /// <returns>True when no more pictures are needed.</returns>
    private bool IsBalanceKnownTo(double uncertainty) => HasAgreement && (balance.IsFull || Uncertainty <= uncertainty);
}
