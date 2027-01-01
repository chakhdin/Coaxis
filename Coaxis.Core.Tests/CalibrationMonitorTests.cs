// Coaxis.Core.Tests/CalibrationMonitorTests.cs
// Purpose:
//   Tests for CalibrationMonitor.cs: the ported CalibrationMonitorTests.swift cases in virtual time.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using Coaxis.Core;

namespace Coaxis.Core.Tests;

/// <summary>Tests for <see cref="CalibrationMonitor"/>.</summary>
public class CalibrationMonitorTests
{
    /// <summary>When the calibrations of these tests were made.</summary>
    private static readonly DateTimeOffset Made = new(2026, 12, 1, 20, 0, 0, TimeSpan.Zero);

    /// <summary>The monitor under test.</summary>
    private readonly CalibrationMonitor monitor = new();

    /// <summary>The time of the last frame, seconds.</summary>
    private double time;

    /// <summary>The calibration in use.</summary>
    private ScrewCalibration inUse = Calibration(AnalysisMode.Coarse);

    /// <summary>The uncertainty of the readings; null when unknown.</summary>
    private double? uncertainty;

    /// <summary>A calibration: A moves the reading right, B up, C down and left.</summary>
    /// <param name="mode">The mode.</param>
    /// <param name="days">Days after <see cref="Made"/> it was made.</param>
    /// <returns>The calibration.</returns>
    private static ScrewCalibration Calibration(AnalysisMode mode, double days = 0) =>
        new(mode, new Dictionary<ScrewID, Point2> { [ScrewID.A] = new(1, 0), [ScrewID.B] = new(0, 1), [ScrewID.C] = new(-1, -1) }, Made.AddDays(days));

    /// <summary>Feeds the same reading ten times a second.</summary>
    /// <param name="x">The horizontal error, as a fraction of the radius.</param>
    /// <param name="y">The vertical error.</param>
    /// <param name="seconds">For how long.</param>
    /// <param name="collimated">Whether the scope counts as collimated.</param>
    /// <param name="samples">Samples behind each estimate.</param>
    /// <param name="measured">Whether the frames could be measured.</param>
    private void Feed(double x, double y = 0, double seconds = 3, bool collimated = false, int samples = 15, bool measured = true)
    {
        var v = new Point2(x, y);
        var e = new RollingEstimator.Estimate(AnalysisMode.Coarse, v * 100, v.Length, 100, 0.9, samples);
        for (int i = 0; i < (int)Math.Round(seconds * 10); i++)
        {
            time += 0.1;
            monitor.Observe(e, measured, inUse, collimated, time, uncertainty);
        }
    }

    /// <summary>What the monitor doubts in coarse mode.</summary>
    private CalibrationDoubt? Doubt => monitor.Doubt(AnalysisMode.Coarse);

    /// <summary>A saved calibration is doubted until the user says nothing moved.</summary>
    [Fact]
    public void ASavedCalibrationIsAskedAbout()
    {
        Assert.Equal(CalibrationDoubt.MayHaveMoved, Doubt);
        monitor.Keep(AnalysisMode.Coarse, new[] { Calibration(AnalysisMode.Coarse) });
        Assert.Null(Doubt);
        monitor.DoubtAll();
        Assert.Equal(CalibrationDoubt.MayHaveMoved, Doubt);
    }

    /// <summary>A calibration just made needs no question, and says nothing about the other mode's.</summary>
    [Fact]
    public void AFreshCalibrationIsTrusted()
    {
        monitor.Calibrated(AnalysisMode.Coarse);
        Assert.Null(Doubt);
        Assert.Equal(CalibrationDoubt.MayHaveMoved, monitor.Doubt(AnalysisMode.Fine));
    }

    /// <summary>Not having moved since one calibration vouches for later ones, not for earlier ones.</summary>
    /// <param name="fineDays">Days from the coarse to the fine calibration.</param>
    /// <param name="trusted">Whether the fine one is trusted too.</param>
    [Theory]
    [InlineData(0.01, true)]
    [InlineData(-5, false)]
    public void OneAnswerCoversLaterCalibrations(double fineDays, bool trusted)
    {
        monitor.Keep(AnalysisMode.Coarse, new[] { Calibration(AnalysisMode.Coarse), Calibration(AnalysisMode.Fine, fineDays) });
        Assert.Null(Doubt);
        Assert.Equal(trusted, monitor.Doubt(AnalysisMode.Fine) is null);
    }

    /// <summary>Without a star for ten minutes, the camera may have been taken off.</summary>
    /// <param name="minutes">How long there was no star.</param>
    /// <param name="asks">Whether to ask again.</param>
    [Theory]
    [InlineData(9, false)]
    [InlineData(11, true)]
    public void ALongBreakAsksAgain(double minutes, bool asks)
    {
        monitor.Calibrated(AnalysisMode.Coarse);
        Feed(0.1);
        Feed(0.1, seconds: 30, measured: false); // frames without a star don't count
        time += minutes * 60 - 30;
        Feed(0.1, seconds: 0.1);
        Assert.Equal(asks, Doubt == CalibrationDoubt.MayHaveMoved);
    }

    /// <summary>A turn that makes the reading clearly worse casts doubt, until the user keeps or replaces the calibration.</summary>
    [Fact]
    public void AWorseReadingCastsDoubt()
    {
        monitor.Calibrated(AnalysisMode.Coarse);
        Feed(0.1);
        Feed(0.15);
        Assert.Equal(CalibrationDoubt.GotWorse, Doubt);
        Feed(0.1); // turning it back doesn't make the calibration right
        Assert.Equal(CalibrationDoubt.GotWorse, Doubt);
        monitor.Keep(AnalysisMode.Coarse, new[] { Calibration(AnalysisMode.Coarse) });
        Assert.Null(Doubt);
        Feed(0.1);
        Assert.Null(Doubt);
        Feed(0.15);
        Assert.Equal(CalibrationDoubt.GotWorse, Doubt);
        monitor.Calibrated(AnalysisMode.Coarse);
        Feed(0.15);
        Assert.Null(Doubt);
    }

    /// <summary>A turn may swing the error to another side, as long as that is the way the screw should move it.</summary>
    [Fact]
    public void ABetterOrSimilarReadingIsFine()
    {
        inUse = new(AnalysisMode.Coarse, new Dictionary<ScrewID, Point2> { [ScrewID.A] = new(-1, 1.1), [ScrewID.B] = new(-1, -1.1), [ScrewID.C] = new(2, 0) }, Made);
        monitor.Calibrated(AnalysisMode.Coarse);
        Feed(0.1);
        Feed(0, 0.11); // the second screw first: a little worse is normal
        Assert.Null(Doubt);
        Feed(-0.05);
        Feed(0.02);
        Assert.Null(Doubt);
        Feed(0.026); // well above by ratio, but within the noise
        Assert.Null(Doubt);
    }

    /// <summary>Several turns that each make it a little worse add up.</summary>
    [Fact]
    public void SmallStepsTheWrongWayAddUp()
    {
        monitor.Calibrated(AnalysisMode.Coarse);
        Feed(0.1);
        Feed(0.11);
        Assert.Null(Doubt);
        Feed(0.125);
        Assert.Equal(CalibrationDoubt.GotWorse, Doubt);
    }

    /// <summary>A reading counts only once it has settled, with enough samples.</summary>
    [Fact]
    public void AnUnsettledReadingIsIgnored()
    {
        monitor.Calibrated(AnalysisMode.Coarse);
        Feed(0.1);
        Feed(0.2, seconds: 1.5); // a hand in the light, say
        Feed(0.1);
        Feed(0.2, samples: 5);
        Assert.Null(Doubt);
    }

    /// <summary>The mount recentres the star after a turn; the readings before and after are still compared.</summary>
    [Fact]
    public void AGapBetweenReadingsIsBridged()
    {
        monitor.Calibrated(AnalysisMode.Coarse);
        Feed(0.1);
        monitor.Observe(null, true, Calibration(AnalysisMode.Coarse), false, time += 5);
        Feed(0.15);
        Assert.Equal(CalibrationDoubt.GotWorse, Doubt);
    }

    /// <summary>Once collimated, no turn is expected, so a change (refocusing, say) says nothing.</summary>
    [Fact]
    public void AfterCollimatedComparingStartsOver()
    {
        monitor.Calibrated(AnalysisMode.Coarse);
        Feed(0.01);
        Feed(0.01, seconds: 1, collimated: true);
        Feed(0.05);
        Assert.Null(Doubt);
        Feed(0.25);
        Assert.Equal(CalibrationDoubt.GotWorse, Doubt);
        Feed(0.01, seconds: 1, collimated: true);
        Assert.Null(Doubt);
    }

    /// <summary>After a restart (another mode or orientation), earlier readings are not compared.</summary>
    [Fact]
    public void RestartForgetsTheReadings()
    {
        monitor.Calibrated(AnalysisMode.Coarse);
        Feed(0.1);
        monitor.Restart();
        Feed(0.2);
        Assert.Null(Doubt);
    }

    /// <summary>
    /// The instructions for an error to the right are to tighten C, then B. The star may go the way of either or straight to
    /// the middle, in one go or in parts, and also too far; it may not go another way.
    /// </summary>
    /// <param name="x">The horizontal error after the turn.</param>
    /// <param name="y">The vertical error after it.</param>
    /// <param name="expected">Whether that is what the calibration predicts.</param>
    [Theory]
    [InlineData(0, -0.1, true)] // C, all of it
    [InlineData(0.06, -0.04, true)] // C, a part
    [InlineData(0.1, 0.1, true)] // B first
    [InlineData(0, 0, true)]
    [InlineData(-0.07, 0, true)] // too far
    [InlineData(0.11, -0.03, false)]
    [InlineData(0.085, 0.015, true)] // too small a change to say
    [InlineData(0.03, 0.07, false)] // left and up
    public void TheStarMustGoThePredictedWay(double x, double y, bool expected)
    {
        monitor.Calibrated(AnalysisMode.Coarse);
        Feed(0.1);
        Feed(x, y);
        Assert.Equal(expected ? null : CalibrationDoubt.Unexpected, Doubt == CalibrationDoubt.GotWorse ? null : Doubt);
        monitor.Keep(AnalysisMode.Coarse, new[] { inUse });
        Assert.Null(Doubt);
        Feed(x, y);
        Assert.Null(Doubt); // nothing has changed since
    }

    /// <summary>Changes that go the right way but hardly bring the reading nearer do not go on for ever.</summary>
    [Fact]
    public void TheErrorMustHalveInTime()
    {
        monitor.Calibrated(AnalysisMode.Coarse);
        double error = 0.2;
        Feed(error);
        for (int i = 1; i < CalibrationMonitor.ChangesToHalve; i++) Feed(error -= 0.01);
        Assert.Null(Doubt);
        Feed(error -= 0.01);
        Assert.Equal(CalibrationDoubt.Unexpected, Doubt);

        monitor.Calibrated(AnalysisMode.Coarse);
        Feed(error = 0.2);
        for (int i = 0; i < 2 * CalibrationMonitor.ChangesToHalve && error > 0.02; i++) Feed(error *= 0.8);
        Assert.Null(Doubt); // slow, but it gets there
    }

    /// <summary>A shadow that is pushed out of reach never settles, but turned the wrong way all the same.</summary>
    [Fact]
    public void AShadowPushedOutOfReachIsWorse()
    {
        monitor.Calibrated(AnalysisMode.Coarse);
        Feed(0.1);
        Feed(0.1, measured: false); // a cloud
        Assert.Null(Doubt);
        Feed(0.1);
        Feed(0.3, seconds: 1);
        Feed(0.3, seconds: 1, measured: false); // a few bad frames
        Assert.Null(Doubt);
        Feed(0.3, seconds: 3, measured: false);
        Assert.Equal(CalibrationDoubt.GotWorse, Doubt);
        monitor.Keep(AnalysisMode.Coarse, new[] { Calibration(AnalysisMode.Coarse) });
        Feed(0.3, seconds: 3, measured: false);
        Assert.Null(Doubt); // asked once
    }

    /// <summary>The same when the turns follow so fast that no reading settles at all.</summary>
    [Fact]
    public void FastTurnsTheWrongWayAreNoticed()
    {
        monitor.Calibrated(AnalysisMode.Coarse);
        foreach (double error in new[] { 0.1, 0.2, 0.3 }) Feed(error, seconds: 1.5);
        Assert.Null(Doubt);
        Feed(0.3, measured: false);
        Assert.Equal(CalibrationDoubt.GotWorse, Doubt);
    }

    /// <summary>The first of two turns, made a little too far, raises the error before the second lowers it.</summary>
    /// <param name="turns">How far C is turned; 0.1 turns are right, which raise the error by a sixth, and then 0.12 of A.</param>
    /// <param name="doubt">What is doubted then.</param>
    [Theory]
    [InlineData(0.12, null)]
    [InlineData(0.17, CalibrationDoubt.GotWorse)]
    public void AnOvershootOnTheWayIsNormal(double turns, CalibrationDoubt? doubt)
    {
        monitor.Calibrated(AnalysisMode.Coarse);
        Assert.Equal(new[] { ScrewID.A, ScrewID.C }, GuidanceSolver.SolveFully(new Point2(-0.02, 0.1), inUse).Select(i => i.Screw));
        Feed(-0.02, 0.1);
        Feed(-0.02 - turns, 0.1 - turns);
        Assert.Equal(doubt, Doubt);
    }

    /// <summary>
    /// Instructions name whole sixteenths, so a turn can be a third larger than needed when it is made as told. The screw calibration is right all the
    /// same. The readings are those of a simulated session that doubted one.
    /// </summary>
    /// <param name="screw">The screw that is turned. C needs 0.094 turns, which are named 1/8; A needs 0.092, and is named 1/8 when the reading differs a little.</param>
    /// <param name="turns">How far it is turned.</param>
    /// <param name="doubt">What is doubted then.</param>
    [Theory]
    [InlineData(ScrewID.C, 0.125, null)]
    [InlineData(ScrewID.C, 0.14, null)] // not turned exactly
    [InlineData(ScrewID.C, 0.2, CalibrationDoubt.GotWorse)]
    [InlineData(ScrewID.A, 0.14, null)]
    [InlineData(ScrewID.A, 0.2, CalibrationDoubt.GotWorse)]
    public void ATurnRoundedUpIsNormal(ScrewID screw, double turns, CalibrationDoubt? doubt)
    {
        inUse = new(AnalysisMode.Coarse, new Dictionary<ScrewID, Point2> { [ScrewID.A] = new(-0.358, -0.076), [ScrewID.B] = new(0.247, -0.27), [ScrewID.C] = new(0.118, 0.334) }, Made);
        uncertainty = 0.0052;
        var error = new Point2(0.0218, -0.0245);
        Assert.Equal(new[] { (ScrewID.C, 0.094, 0.125), (ScrewID.A, 0.092, 0.0625) },
            GuidanceSolver.SolveFully(error, inUse).Select(i => (i.Screw, Math.Round(i.Turns, 3), i.Named().Turns)));
        monitor.Calibrated(AnalysisMode.Coarse);
        Feed(error.X, error.Y);
        Point2 after = error + inUse.Responses[screw] * turns;
        Feed(after.X, after.Y);
        Assert.Equal(doubt, Doubt);
    }

    /// <summary>
    /// The app told the user to turn A by 1/16. The next reading differs by less than the noise, but needs so little of A that the instruction for it
    /// would leave it out. The turn is what the screw calibration predicts all the same. The readings are those of a simulated session.
    /// </summary>
    /// <param name="x">The horizontal error before the turn.</param>
    /// <param name="y">The vertical error before it.</param>
    /// <param name="doubt">What is doubted then.</param>
    [Theory]
    [InlineData(0.0275, -0.0357, null)]
    [InlineData(0.0223, -0.0422, CalibrationDoubt.GotWorse)] // 0.01 turns of A: no reading within the noise names that
    public void ATurnNamedForAnotherReadingIsNormal(double x, double y, CalibrationDoubt? doubt)
    {
        inUse = new(AnalysisMode.Coarse, new Dictionary<ScrewID, Point2> { [ScrewID.A] = new(-0.337, -0.374), [ScrewID.B] = new(0.461, -0.074), [ScrewID.C] = new(-0.18, 0.437) }, Made);
        uncertainty = 0.005;
        var error = new Point2(x, y);
        Assert.Equal(ScrewID.C, Assert.Single(GuidanceSolver.SolveFully(error, inUse)).Screw);
        monitor.Calibrated(AnalysisMode.Coarse);
        Feed(error.X, error.Y);
        Point2 after = error + inUse.Responses[ScrewID.A] * (1.1 / 16);
        Feed(after.X, after.Y);
        Assert.Equal(doubt, Doubt);
    }

    /// <summary>
    /// Where a small error begins to count as near the end, the noise decides whether the app tells the user to loosen one screw or to tighten
    /// the two others. Either is what the screw calibration predicts.
    /// </summary>
    /// <param name="x">The horizontal error before the turn.</param>
    /// <param name="y">The vertical error before it.</param>
    /// <param name="needsLoosening">Whether the instructions for this reading loosen a screw.</param>
    /// <param name="screw">The screw that is turned.</param>
    /// <param name="turns">How far it is turned.</param>
    /// <param name="doubt">What is doubted then.</param>
    [Theory]
    [InlineData(0.0038, -0.0359, false, ScrewID.B, -1.1 / 16, null)] // told for a reading a little smaller
    [InlineData(0.0038, -0.0359, false, ScrewID.B, 2.2 / 16, CalibrationDoubt.GotWorse)] // no reading within the noise names that
    [InlineData(-0.0165, -0.0353, true, ScrewID.C, 2.2 / 16, null)] // told for a reading a little larger
    [InlineData(-0.0165, -0.0353, true, ScrewID.C, -2.2 / 16, CalibrationDoubt.GotWorse)]
    public void ATurnOfTheOtherChoiceOfScrewsIsNormal(double x, double y, bool needsLoosening, ScrewID screw, double turns, CalibrationDoubt? doubt)
    {
        inUse = new(AnalysisMode.Coarse, new Dictionary<ScrewID, Point2> { [ScrewID.A] = new(-0.245, 0.375), [ScrewID.B] = new(-0.245, -0.306), [ScrewID.C] = new(0.444, 0.005) }, Made);
        uncertainty = 0.005;
        var error = new Point2(x, y);
        Assert.Equal(needsLoosening, GuidanceSolver.SolveFully(error, inUse).Any(i => !i.Tighten));
        monitor.Calibrated(AnalysisMode.Coarse);
        Feed(error.X, error.Y);
        Point2 after = error + inUse.Responses[screw] * turns;
        Feed(after.X, after.Y);
        Assert.Equal(doubt, Doubt);
    }

    /// <summary>
    /// Near the end 1/16 turn can be too much, again and again, which is not the calibration's fault; larger turns that are
    /// always too much are.
    /// </summary>
    /// <param name="error">The error, which changes sides with every turn; also the turn in the instructions.</param>
    /// <param name="doubt">What is doubted in the end.</param>
    [Theory]
    [InlineData(0.05, null)]
    [InlineData(0.15, CalibrationDoubt.Unexpected)]
    public void TheSmallestTurnMayBeTooMuch(double error, CalibrationDoubt? doubt)
    {
        monitor.Calibrated(AnalysisMode.Coarse);
        for (int i = 0; i < 2 * CalibrationMonitor.ChangesToHalve; i++) Feed(i % 2 == 0 ? error : -error);
        Assert.Equal(doubt, Doubt);
    }

    /// <summary>A small error that grows with the smallest turns is doubted only once it is more than they can do.</summary>
    [Fact]
    public void ASmallErrorMayGrowALittle()
    {
        monitor.Calibrated(AnalysisMode.Coarse);
        Feed(0.02);
        Feed(0.05);
        Feed(0.08);
        Assert.Null(Doubt);
        Feed(0.25);
        Assert.Equal(CalibrationDoubt.GotWorse, Doubt);
    }

    /// <summary>A calibration that gives no instructions, from a damaged file say, is compared without an exception.</summary>
    /// <param name="screws">How many screws have a response; one alone cannot correct the error.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void ACalibrationWithoutInstructionsIsNoError(int screws)
    {
        inUse = new ScrewCalibration(AnalysisMode.Coarse, inUse.Responses.Take(screws).ToDictionary(r => r.Key, r => r.Value), Made);
        monitor.Calibrated(AnalysisMode.Coarse);
        Feed(0.1);
        Feed(0.05);
        Feed(0.3);
        Assert.Equal(CalibrationDoubt.GotWorse, Doubt);
    }

    /// <summary>What the seeing hides says nothing about the calibration.</summary>
    [Fact]
    public void ChangesWithinTheUncertaintyAreIgnored()
    {
        monitor.Calibrated(AnalysisMode.Coarse);
        uncertainty = 0.03;
        Feed(0.1);
        Feed(0.1, 0.05);
        Feed(0.12);
        Assert.Null(Doubt);
        uncertainty = 0.005;
        Feed(0.1);
        Feed(0.03, 0.07);
        Assert.Equal(CalibrationDoubt.Unexpected, Doubt);
    }
}
