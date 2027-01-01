// Coaxis.Core/CalibrationMonitor.cs
// Purpose:
//   Notices when a screw calibration may no longer fit, because the camera may have been moved, because a turn made
//   the reading worse (port of CalibrationMonitor.swift), or because the star did not respond as the calibration predicts.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using System.Text.Json.Serialization;

namespace Coaxis.Core;

/// <summary>Why a screw calibration may no longer fit.</summary>
[JsonConverter(typeof(RawValueEnumConverter<CalibrationDoubt>))]
public enum CalibrationDoubt
{
    /// <summary>It was made earlier, and the camera may have been taken off or turned since.</summary>
    MayHaveMoved,

    /// <summary>The reading got worse after a turn.</summary>
    GotWorse,

    /// <summary>It was made on the other side of focus.</summary>
    OtherSide,

    /// <summary>The star did not respond to the turns as it predicts.</summary>
    Unexpected,
}

/// <summary>
/// Decides whether to ask about a screw calibration before using it. A calibration is only right while the
/// camera stays as it was, which the app can't see. So one that wasn't made just now is doubted until the user
/// says that nothing moved, and any is doubted when the reading gets clearly worse, or changes otherwise than it predicts.
/// How far the user turned a screw is not known, so only the direction of a change is compared, and over several changes how
/// far they brought the reading.
/// A class here (a mutable struct in Swift); not thread-safe.
/// </summary>
public sealed class CalibrationMonitor
{
    /// <summary>Without a star for longer than this, the camera may have been taken off. Seconds.</summary>
    internal const double BreakSeconds = 600;

    /// <summary>A reading counts once it has stayed the same for this long. Seconds.</summary>
    internal const double SettleSeconds = 2;

    /// <summary>Samples a reading needs, as in the calibration.</summary>
    internal const int MinimumSamples = 10;

    /// <summary>Confidence a reading needs, 0 to 1, as in the calibration.</summary>
    internal const double MinimumConfidence = 0.35;

    /// <summary>
    /// An error this many times the earlier one is worse. Making the first of two turns can raise it by 15 % with a perfect
    /// calibration, and by more when the two screws nearly work against each other; that rise is allowed for as well.
    /// </summary>
    internal const double WorseFactor = 1.2;

    /// <summary>
    /// A change further than this from the predicted direction, as a share of its length, is not what the calibration
    /// predicts: 37 degrees. Seeing during the calibration can turn a response by 20 degrees or so.
    /// </summary>
    internal const double DirectionTolerance = 0.6;

    /// <summary>
    /// A change of less than this share of the error is not compared with the predicted direction: a star that wanders off
    /// the center, for example, also changes the reading a little.
    /// </summary>
    internal const double SmallestShare = 0.25;

    /// <summary>
    /// After this many changes the error must be at most half of what it was. A calibration that fits needs two; a user
    /// who turns in small steps needs a few more.
    /// </summary>
    internal const int ChangesToHalve = 6;

    /// <summary>The modes whose calibration fits, as far as is known.</summary>
    private readonly HashSet<AnalysisMode> trusted = new();

    /// <summary>When a star was last measured, seconds; null before the first.</summary>
    private double? lastMeasured;

    /// <summary>The reading that later ones are compared with: the first one, then settled ones; null until there is one.</summary>
    private Point2? baseline;

    /// <summary>The newest reading, and since when it has stayed the same; null when there is none.</summary>
    private (Point2 Reading, double Since)? candidate;

    /// <summary>The newest reading, settled or not, and its noise; null when there is none.</summary>
    private (Point2 Reading, double Noise)? newest;

    /// <summary>Whether the reading got worse after a turn.</summary>
    private bool gotWorse;

    /// <summary>Whether the star responded otherwise than the calibration predicts.</summary>
    private bool isUnexpected;

    /// <summary>The settled reading before the latest change; null until there is one.</summary>
    private Point2? settled;

    /// <summary>The error that the changes since must halve.</summary>
    private double errorToHalve;

    /// <summary>The changes since the error was <see cref="errorToHalve"/>.</summary>
    private int changes;

    /// <summary>How far apart two readings are that differ by more than noise.</summary>
    /// <param name="mode">The analysis mode.</param>
    /// <returns>The distance, in the units of the mode's error.</returns>
    private static double Noise(AnalysisMode mode) => mode == AnalysisMode.Fine ? 0.02 : 0.004;

    /// <summary>Why the calibration of a mode may not fit.</summary>
    /// <param name="mode">The mode; it must have a calibration.</param>
    /// <returns>The reason, or null when there is none.</returns>
    public CalibrationDoubt? Doubt(AnalysisMode mode) =>
        !trusted.Contains(mode) ? CalibrationDoubt.MayHaveMoved : gotWorse ? CalibrationDoubt.GotWorse : isUnexpected ? CalibrationDoubt.Unexpected : null;

    /// <summary>Doubts every calibration: another telescope or camera is in use.</summary>
    public void DoubtAll()
    {
        trusted.Clear();
        Restart();
    }

    /// <summary>A mode has just been calibrated.</summary>
    /// <param name="mode">The mode.</param>
    public void Calibrated(AnalysisMode mode)
    {
        trusted.Add(mode);
        Restart();
    }

    /// <summary>
    /// The user wants to go on with a mode's calibration. If the camera hasn't moved since that one was made,
    /// the ones made after it fit too.
    /// </summary>
    /// <param name="mode">The mode.</param>
    /// <param name="calibrations">The screw calibrations of the mirror in use, one per mode.</param>
    /// <exception cref="ArgumentNullException">When <paramref name="calibrations"/> is null.</exception>
    public void Keep(AnalysisMode mode, IEnumerable<ScrewCalibration> calibrations)
    {
        ArgumentNullException.ThrowIfNull(calibrations);
        ScrewCalibration[] all = calibrations.ToArray();
        if (all.FirstOrDefault(c => c.Mode == mode) is not { } kept) return;
        foreach (ScrewCalibration c in all)
            if (c.Date >= kept.Date) trusted.Add(c.Mode);
        gotWorse = false;
        isUnexpected = false;
        settled = null;
    }

    /// <summary>Forgets the readings, which can't be compared with the ones to come (another mode or orientation).</summary>
    public void Restart()
    {
        baseline = null;
        candidate = null;
        newest = null;
        settled = null;
        gotWorse = false;
        isUnexpected = false;
    }

    /// <summary>Follows the reading. Call it after every frame, except while calibrating.</summary>
    /// <param name="estimate">The smoothed estimate; null when there is none.</param>
    /// <param name="measured">Whether the frame could be measured (its star was found).</param>
    /// <param name="calibration">The calibration for the estimate's mode; null when there is none.</param>
    /// <param name="isCollimated">Whether the telescope counts as collimated.</param>
    /// <param name="time">The time in seconds, on a clock that keeps running while the device sleeps.</param>
    /// <param name="uncertainty">The uncertainty of the estimate's error; null when it is not known.</param>
    public void Observe(RollingEstimator.Estimate? estimate, bool measured, ScrewCalibration? calibration, bool isCollimated, double time, double? uncertainty = null)
    {
        if (measured)
        {
            if (time - lastMeasured > BreakSeconds) DoubtAll();
            lastMeasured = time;
        }
        if (isCollimated || calibration is null)
        {
            Restart(); // no turn is expected
            return;
        }
        if (!measured || estimate is not { SampleCount: >= MinimumSamples, Confidence: >= MinimumConfidence } e)
        {
            candidate = null;
            // Turns the wrong way can push the shadow out of reach before a reading has settled.
            if (!measured && time - lastMeasured >= SettleSeconds && baseline is { } start
                && newest is { } last && IsWorse(last.Reading, start, calibration, last.Noise))
            {
                gotWorse = true;
                baseline = last.Reading;
            }
            return;
        }
        Point2 reading = GuidanceSolver.ErrorVector(e);
        double noise = Math.Max(Noise(e.Mode), uncertainty ?? 0);
        Point2 before = baseline ??= reading;
        newest = (reading, noise);
        if (candidate is not { } c || (reading - c.Reading).Length >= noise)
        {
            candidate = (reading, time);
            return;
        }
        if (time - c.Since < SettleSeconds) return;
        CompareWithPrediction(reading, calibration, noise);
        double rise = reading.Length - before.Length;
        if (IsWorse(reading, before, calibration, noise))
        {
            gotWorse = true;
            baseline = reading;
        }
        else if (rise <= 0 || (reading - before).Length < noise)
        {
            baseline = reading;
        } // else a little worse: keep the earlier reading, so that small steps the wrong way add up
    }

    /// <summary>Whether a reading is clearly worse than an earlier one, and than the instructions make it on the way.</summary>
    /// <param name="reading">The reading.</param>
    /// <param name="before">The earlier one.</param>
    /// <param name="calibration">The calibration.</param>
    /// <param name="noise">How far apart two readings are that differ by more than noise.</param>
    /// <returns>True when it is.</returns>
    private static bool IsWorse(Point2 reading, Point2 before, ScrewCalibration calibration, double noise)
    {
        Point2 change = reading - before;
        if (reading.Length - before.Length < 2 * noise || reading.Length <= WorseFactor * before.Length || IsSmallestTurn(change, before, calibration)) return false;
        if (!IsPredicted(change, before, calibration, noise)) return true;
        double onTheWay = PossibleTurns(before, calibration, noise).SelectMany(t => new[] { t.Needed, t.Told })
            .Select(i => (before + calibration.Responses[i.Screw] * i.Turns).Length).Append(before.Length).Max();
        return reading.Length > WorseFactor * onTheWay;
    }

    /// <summary>Checks a settled reading against the one before the latest change.</summary>
    /// <param name="reading">The reading.</param>
    /// <param name="calibration">The calibration.</param>
    /// <param name="noise">How far apart two readings are that differ by more than noise.</param>
    private void CompareWithPrediction(Point2 reading, ScrewCalibration calibration, double noise)
    {
        if (settled is not { } before)
        {
            settled = reading;
            errorToHalve = reading.Length;
            changes = 0;
            return;
        }
        Point2 change = reading - before;
        if (change.Length < 2 * noise) return;
        settled = reading;
        bool isSmallest = IsSmallestTurn(change, before, calibration);
        if (change.Length < before.Length / 2 || !isSmallest) changes++;
        if (!isSmallest && change.Length >= SmallestShare * before.Length && !IsPredicted(change, before, calibration, noise)) isUnexpected = true;
        if (reading.Length <= errorToHalve / 2)
        {
            errorToHalve = reading.Length;
            changes = 0;
        }
        else if (changes >= ChangesToHalve) isUnexpected = true;
    }

    /// <summary>
    /// Whether a change is what comes of an instruction for 1/16 turn, the smallest amount that is named. Often less is
    /// needed, and turned by hand it can become twice as much, so the error can stay or grow with a perfect calibration.
    /// </summary>
    /// <param name="change">The change of the reading.</param>
    /// <param name="before">The reading that the instructions were for.</param>
    /// <param name="calibration">The calibration.</param>
    /// <returns>True when all turns, and the change, are that small.</returns>
    private static bool IsSmallestTurn(Point2 change, Point2 before, ScrewCalibration calibration) =>
        change.Length <= calibration.Responses.Values.Select(r => r.Length).Append(0).Max() * 2 / 16
        && GuidanceSolver.SolveFully(before, calibration).All(i => Math.Abs(i.Turns) < GuidanceSolver.SmallTurn);

    /// <summary>
    /// The turns that the user may have been told to make. The instructions can come from a reading that differed by the noise, which
    /// makes an amount larger, names a turn that is now too small to be named, and near the end can choose other screws. Turns are made as they are named, in whole
    /// sixteenths, which can be more than is needed.
    /// </summary>
    /// <param name="before">The reading.</param>
    /// <param name="calibration">The calibration.</param>
    /// <param name="noise">How far apart two readings are that differ by more than noise.</param>
    /// <returns>The turns as this reading needs them, and the most that can have been named for each.</returns>
    private static (ScrewInstruction Needed, ScrewInstruction Told)[] PossibleTurns(Point2 before, ScrewCalibration calibration, double noise)
    {
        IReadOnlyList<ScrewInstruction> named = GuidanceSolver.SolveFully(before, calibration);
        return GuidanceSolver.SolveWithin(before, calibration, noise)
            .Select(i => (Needed: i, Most: i with { Turns = i.Turns + Math.CopySign(noise / calibration.Responses[i.Screw].Length, i.Turns) }))
            .Where(t => named.Contains(t.Needed) || Math.Abs(t.Most.Turns) >= GuidanceSolver.TinyTurn)
            .Select(t => (t.Needed, t.Most.Named())).ToArray();
    }

    /// <summary>Whether a change goes the way of the instructions: of the first turn, of the second, or of both.</summary>
    /// <param name="change">The change of the reading.</param>
    /// <param name="before">The reading that the instructions were for.</param>
    /// <param name="calibration">The calibration.</param>
    /// <param name="noise">How far apart two readings are that differ by more than noise.</param>
    /// <returns>False when the change goes another way.</returns>
    private static bool IsPredicted(Point2 change, Point2 before, ScrewCalibration calibration, double noise)
    {
        Point2[] ways = PossibleTurns(before, calibration, noise).Select(t => calibration.Responses[t.Needed.Screw] * t.Needed.Turns).Append(before * -1).ToArray();
        return ways.Any(way => way.X * change.X + way.Y * change.Y > 0
            && Math.Abs(way.Cross(change)) <= DirectionTolerance * change.Length * way.Length);
    }
}
