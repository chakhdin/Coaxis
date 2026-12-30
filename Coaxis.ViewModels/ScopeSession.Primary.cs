// Coaxis.ViewModels/ScopeSession.Primary.cs
// Purpose:
//   What only the primary step of an RC needs: the comparison of the two sides of focus, and how far the screws move the star.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Coaxis.Core;

namespace Coaxis.ViewModels;

/// <content>The primary step.</content>
public sealed partial class ScopeSession
{
    /// <summary>
    /// How far the simulated star moves with the primary's screws, compared with the shadow, when the focuser moves with them:
    /// far enough to see it move, and near enough for the turns of a screw calibration to stay in the picture.
    /// </summary>
    private const double SimulatedStarShift = 5;

    /// <summary>Follows the star while the wizard has a screw of the primary turned.</summary>
    private readonly StarShiftMeter shiftMeter = new();

    /// <summary>The star's movement per full turn of each screw, from the wizard that runs; see <see cref="ScrewCalibration.StarShifts"/>.</summary>
    private readonly Dictionary<ScrewID, Point2> starShifts = new();

    /// <summary>The side of focus that was measured first, and the star there; null when the comparison has not begun.</summary>
    private (FocusSide Side, SideReading Reading)? firstSide;

    /// <summary>Frames until the mount may recenter the star after a turn in the wizard; null when it need not.</summary>
    private int? framesToRecenter;

    /// <summary>
    /// Whether <see cref="Estimate"/> is the coma, and not the shadow's offset, which can have another cause: true for the
    /// primary of an RC once the two sides of focus have been compared.
    /// </summary>
    public bool IsComaMeasured => AnalysisMode == AnalysisMode.Coarse && Mirror == Mirror.Primary && FocusSide is not null
        && ActiveScrewCalibration?.SecondaryOffset is not null;

    /// <summary>The side of focus that has been measured, while the other one is still to be measured; null otherwise.</summary>
    internal FocusSide? MeasuredSide => firstSide?.Side;

    /// <summary>True when <see cref="GoToOtherSide"/> moves the star; false when the user turns the focuser and says when it is done.</summary>
    internal bool MovesToOtherSide => Focuser.IsConnected || source is SyntheticFrameSource;

    /// <summary>
    /// Whether the shadow's offset may have another cause than coma, so that it gives neither instructions nor a verdict. In
    /// Fine mode the star is near focus, where a secondary off the axis moves the shadow too little to matter.
    /// </summary>
    private bool IsComaUnknown => AnalysisMode == AnalysisMode.Coarse && Mirror == Mirror.Primary && !IsComaMeasured;

    /// <summary>
    /// Takes the star to the other side of focus, for the comparison: with the motor focuser, or the simulated star by itself. Without
    /// either, the user has done it, and says so. Ignored when the comparison does not wait for that, and while the focuser cannot move.
    /// </summary>
    public void GoToOtherSide()
    {
        services.Ui.VerifyAccess();
        if (Guidance.Comparison != SideComparison.GoToOtherSide || firstSide is not { } first) return;
        FocusSide other = Opposite(first.Side);
        if (Focuser.IsConnected)
        {
            Defocus(other);
            return;
        }
        if (source is SyntheticFrameSource star) star.SetDefocus(-star.Scene.Defocus);
        SetFocusSide(other);
    }

    /// <summary>The other side of focus.</summary>
    /// <param name="side">A side.</param>
    /// <returns>The opposite one.</returns>
    private static FocusSide Opposite(FocusSide side) => side == Core.FocusSide.Inside ? Core.FocusSide.Outside : Core.FocusSide.Inside;

    /// <summary>What <see cref="Estimate"/> becomes: the imbalance in the secondary step, the coma where it is known, or else the smoothed measurement.</summary>
    /// <returns>The estimate, or null without one.</returns>
    private RollingEstimator.Estimate? CurrentEstimate() => IsSecondaryStep ? balance.Current
        : estimator.Current is { } e && IsComaMeasured ? ActiveScrewCalibration!.SecondaryOffset!.ComaOf(e, FocusSide!.Value) : estimator.Current;

    /// <summary>
    /// Compares the two sides of focus when the coma is not known. The first side is measured once; when the star has come to the
    /// other side, the comparison is made and kept with the screw calibration.
    /// </summary>
    /// <param name="measured">Whether the newest frame could be measured.</param>
    private void CompareSides(bool measured)
    {
        // A recording brings the result with it. A screw calibration in doubt is asked about first.
        if (IsReplaying || !measured || !IsComaUnknown || FocusSide is not { } side || SizeNeed != FocusNeed.None
            || ActiveScrewCalibration is not { } calibration || DoubtAbout(calibration) is not null) return;
        if (firstSide?.Side == side || !IsSteadyEnough || Estimate is not { } e || Uncertainty is not { } uncertainty) return;
        var reading = new SideReading(e.Vector, e.Radius, uncertainty, LatestResult?.Coarse is { } c ? c.Inner.Radius / c.Outer.Radius : 0);
        if (firstSide is not { } first) firstSide = (side, reading);
        else
        {
            calibrations[(calibration.Mirror, calibration.Mode)] = calibration with
            {
                SecondaryOffset = side == Core.FocusSide.Outside ? SecondaryOffset.Between(first.Reading, reading) : SecondaryOffset.Between(reading, first.Reading),
            };
            PersistCalibrations();
            firstSide = null;
            calibrationMonitor.Restart(); // the coma is another reading than the shadow's offset
            Estimate = CurrentEstimate();
        }
        services.Feedback.Step();
    }

    /// <summary>
    /// Whether the star can be compared now: enough samples that agree, and air in which the result is of use. The comparison is
    /// kept, so a bad one would spoil every later verdict.
    /// </summary>
    private bool IsSteadyEnough => Estimate is { SampleCount: >= CalibrationSamples, Confidence: >= CalibrationConfidence }
        && Uncertainty <= MeasurementUncertainty.Limit(AnalysisMode);

    /// <summary>How far the comparison is.</summary>
    /// <returns>The step.</returns>
    private SideComparison ComparisonStep() =>
        firstSide is { } first && first.Side == FocusSide ? SideComparison.GoToOtherSide : SideComparison.Measuring;

    /// <summary>Forgets the side that was measured: the other one can no longer be compared with it.</summary>
    private void ForgetFirstSide() => firstSide = null;

    /// <summary>Follows the star while the wizard has a screw of the primary turned, and recenters it after the turn.</summary>
    /// <param name="result">The analysis of the newest frame.</param>
    private void FollowStarShift(AnalysisResult result)
    {
        if (calibrator is not { Mirror: Mirror.Primary } wizard)
        {
            framesToRecenter = null;
            return;
        }
        shiftMeter.Add(IsStill && !result.Quality.HasFlag(AnalysisQuality.NoStar) ? result.StarCenter : null);
        if (framesToRecenter is not { } left) return;
        framesToRecenter = left > 1 ? left - 1 : null;
        if (framesToRecenter is null) RecenterForScrewStep();
    }

    /// <summary>Takes the star's movement by the turn that the wizard is about to record, if any, and gets ready for the next turn.</summary>
    /// <param name="wizard">The wizard, while it measures.</param>
    private void TakeStarShift(ScrewCalibrator wizard)
    {
        if (wizard.Phase is { Kind: CalibrationPhaseKind.MeasuringResponse, Screw: { } screw } && LatestResult is { } result)
            starShifts[screw] = shiftMeter.Furthest / (Math.Min(result.ImageWidth, result.ImageHeight) * wizard.Step);
        shiftMeter.Restart();
    }

    /// <summary>Lets the simulated star of an RC move with the primary's screws when the user said that the focuser does.</summary>
    private void MatchSimulatedFocuser() =>
        (source as SyntheticFrameSource)?.SetStarShift(Telescope.FocuserMovesWithPrimary == Answer.Yes ? SimulatedStarShift : 0);
}
