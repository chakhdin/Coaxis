// Coaxis.Core.Tests/FinishRuleTests.cs
// Purpose:
//   Tests of the rule that decides "collimated" by the seeing: the measured wobble, the uncertainty and the verdict.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Coaxis.Core;

namespace Coaxis.Core.Tests;

/// <summary>Tests of <see cref="SeeingReading.Wobble"/>, <see cref="MeasurementUncertainty"/> and <see cref="CollimationDetector"/> together.</summary>
public class FinishRuleTests
{
    /// <summary>The radius of the simulated stars, pixels.</summary>
    private const double Radius = 45;

    /// <summary>What the app would say after each frame.</summary>
    /// <param name="Verdict">The verdict.</param>
    /// <param name="Error">The smoothed error; null when there is none.</param>
    /// <param name="Uncertainty">Its uncertainty; null while it is not known.</param>
    /// <param name="Rating">How the seeing is rated; null while it is not known.</param>
    private sealed record Step(CollimationVerdict Verdict, double? Error, double? Uncertainty, SeeingRating? Rating);

    /// <summary>Measures frames as the app does.</summary>
    /// <param name="frames">The analysed frames.</param>
    /// <param name="fps">Frames a second.</param>
    /// <returns>What it says after each.</returns>
    private static List<Step> Follow(IEnumerable<AnalysisResult> frames, double fps = 10)
    {
        var estimator = new RollingEstimator();
        var seeing = new SeeingMonitor(maxGap: SeeingMonitor.SlowestFrames);
        var detector = new CollimationDetector();
        var steps = new List<Step>();
        foreach (AnalysisResult frame in frames)
        {
            double time = steps.Count / fps;
            estimator.Add(frame);
            seeing.Add(frame, time);
            RollingEstimator.Estimate? estimate = estimator.Current;
            SeeingReading? reading = seeing.Reading(MeasurementUncertainty.SeeingReference(frame.Mode));
            double? uncertainty = MeasurementUncertainty.Of(estimate, reading);
            detector.Update(estimate, uncertainty, time, frame.IsUsable);
            steps.Add(new Step(detector.Verdict, estimate?.Error, uncertainty, reading?.Rating));
        }
        return steps;
    }

    /// <summary>Renders a defocused star in the seeing and analyses it.</summary>
    /// <param name="error">How far off the telescope is, in ring radii.</param>
    /// <param name="wobble">How much the seeing moves the shadow per axis, in ring radii.</param>
    /// <param name="count">How many frames.</param>
    /// <returns>The analysed frames.</returns>
    private static IEnumerable<AnalysisResult> Rendered(double error, double wobble, int count)
    {
        var random = new SplitMix64(11);
        for (int i = 0; i < count; i++)
        {
            yield return RingAnalyzer.Analyze(StarRenderer.Render(new StarRenderer.Defocused
            {
                Width = 140, Height = 140, Center = new Point2(69.5 + random.NextGaussian() * 0.5, 69.5 + random.NextGaussian() * 0.5),
                OuterRadius = Radius, InnerRadius = 16, Seed = (ulong)(i + 1),
                ShadowOffset = new Point2(error * Radius, 0) + new Point2(random.NextGaussian(), random.NextGaussian()) * (wobble * Radius),
            }), AnalysisMode.Coarse);
        }
    }

    /// <summary>Makes analysed frames without pictures, for long runs.</summary>
    /// <param name="error">How far off the telescope is at a frame, in ring radii.</param>
    /// <param name="wobble">How much the seeing moves the shadow per axis, in ring radii.</param>
    /// <param name="count">How many frames.</param>
    /// <param name="memory">How much of a frame's wobble is still there in the next one, 0 to 1.</param>
    /// <param name="seed">The seed of the seeing.</param>
    /// <returns>The frames.</returns>
    private static IEnumerable<AnalysisResult> Measured(Func<int, double> error, double wobble, int count, double memory = 0, ulong seed = 5)
    {
        var random = new SplitMix64(seed);
        Point2 air = default;
        for (int i = 0; i < count; i++)
        {
            air = air * memory + new Point2(random.NextGaussian(), random.NextGaussian()) * Math.Sqrt(1 - memory * memory);
            Point2 offset = (new Point2(error(i), 0) + air * wobble) * Radius, center = new(99.5, 79.5);
            yield return new AnalysisResult(AnalysisMode.Coarse, AnalysisQuality.None, 200, 160, 10, 200, center, Radius, 0,
                new CoarseMeasurement(new Circle(center, Radius), new Circle(center + offset, 16), offset, offset.Length / Radius, offset.Angle, 0.5, 0.5), null, null);
        }
    }

    /// <summary>How often the verdict changes.</summary>
    /// <param name="steps">What the app says.</param>
    /// <returns>The number of changes.</returns>
    private static int Changes(List<Step> steps) => steps.Zip(steps.Skip(1)).Count(p => p.First.Verdict != p.Second.Verdict);

    /// <summary>Simulated stars with a known error and seeing get the right verdict.</summary>
    /// <param name="error">The error, in ring radii.</param>
    /// <param name="wobble">The seeing, in ring radii.</param>
    /// <param name="expected">The verdict after 8 seconds.</param>
    [Theory]
    [InlineData(0, 0.003, CollimationVerdict.Collimated)]
    [InlineData(0, 0.015, CollimationVerdict.Collimated)]
    [InlineData(0.03, 0.003, CollimationVerdict.None)]
    [InlineData(0.1, 0.015, CollimationVerdict.None)]
    [InlineData(0, 0.05, CollimationVerdict.SeeingTooPoor)]
    [InlineData(0.2, 0.05, CollimationVerdict.None)] // poor seeing, but this error is plain to see
    public void SimulatedStarsAreJudged(double error, double wobble, CollimationVerdict expected)
    {
        List<Step> steps = Follow(Rendered(error, wobble, 80));
        Assert.Equal(expected, steps[^1].Verdict);
        Assert.All(steps, s => Assert.True(s.Verdict == CollimationVerdict.None || s.Verdict == expected));
        Assert.InRange(steps[^1].Uncertainty!.Value, 0.7 * wobble, 1.6 * wobble);
    }

    /// <summary>The same small error is collimated in poor seeing, and not in good seeing.</summary>
    [Fact]
    public void TheSeeingDecidesAboutASmallError()
    {
        const double error = 0.008;
        Assert.Equal(CollimationVerdict.Collimated, Follow(Rendered(error, 0.02, 80))[^1].Verdict);
        Assert.All(Follow(Rendered(error, 0.002, 80)), s => Assert.Equal(CollimationVerdict.None, s.Verdict));
    }

    /// <summary>Too few frames give no verdict, however long they take, and neither does a new estimate in known seeing.</summary>
    [Fact]
    public void TooFewFramesGiveNoVerdict()
    {
        AnalysisResult[] frames = Measured(_ => 0, 0.003, 60).ToArray();
        var seeing = new SeeingMonitor(maxGap: 5);
        var estimator = new RollingEstimator();
        var detector = new CollimationDetector();
        for (int i = 0; i < 25; i++)
        {
            seeing.Add(frames[i], i * 4);
            estimator.Add(frames[i]);
            SeeingReading? reading = seeing.Reading(MeasurementUncertainty.SeeingReference(AnalysisMode.Coarse));
            Assert.Null(MeasurementUncertainty.Of(estimator.Current, reading));
            Assert.False(detector.Update(estimator.Current, null, i * 4));
        }
        for (int i = 25; i < 40; i++) seeing.Add(frames[i], i * 4);
        SeeingReading known = seeing.Reading(MeasurementUncertainty.SeeingReference(AnalysisMode.Coarse))!;
        estimator.Reset();
        double before = double.PositiveInfinity;
        for (int i = 40; i < 49; i++)
        {
            estimator.Add(frames[i]);
            double uncertainty = MeasurementUncertainty.Of(estimator.Current, known)!.Value;
            Assert.True(uncertainty < before); // fewer frames, larger uncertainty
            before = uncertainty;
            detector.Update(estimator.Current, uncertainty, i * 4);
            Assert.Equal(CollimationVerdict.None, detector.Verdict);
        }
    }

    /// <summary>In 20 minutes around the limits the verdict changes at most a few times.</summary>
    /// <param name="error">The error, in uncertainties.</param>
    /// <param name="wobble">The seeing, in ring radii.</param>
    /// <param name="memory">How much neighboring frames share.</param>
    /// <param name="most">The most changes.</param>
    [Theory]
    [InlineData(0, 0.01, 0, 1)]
    [InlineData(0.5, 0.01, 0.6, 1)]
    [InlineData(1, 0.01, 0, 3)]
    [InlineData(1, 0.01, 0.6, 3)]
    [InlineData(2, 0.01, 0, 1)]
    [InlineData(0, MeasurementUncertainty.CoarseLimit, 0, 5)]
    public void TheVerdictDoesNotFlicker(double error, double wobble, double memory, int most)
    {
        List<Step> steps = Follow(Measured(_ => error * wobble, wobble, 12000, memory));
        Assert.InRange(Changes(steps), 0, most);
    }

    /// <summary>
    /// When neighboring frames share the same air, frame-to-frame scatter is too small. The wobble must still be found, or a
    /// collimated telescope would never be called so.
    /// </summary>
    /// <param name="memory">How much neighboring frames share.</param>
    [Theory]
    [InlineData(0.6)]
    [InlineData(0.8)]
    public void SlowSeeingIsRecognized(double memory)
    {
        List<Step> steps = Follow(Measured(_ => 0, 0.01, 3000, memory));
        Assert.True(steps.Count(s => s.Verdict == CollimationVerdict.Collimated) > 0.85 * steps.Count);
    }

    /// <summary>A screw that is being turned steadily does not count as seeing.</summary>
    [Fact]
    public void TurningAScrewIsNotSeeing()
    {
        double still = Follow(Measured(_ => 0.2, 0.003, 100))[^1].Uncertainty!.Value;
        double turning = Follow(Measured(i => 0.4 - 0.003 * i, 0.003, 100))[^1].Uncertainty!.Value;
        Assert.InRange(turning / still, 0.7, 1.5);
    }

    /// <summary>The error while screws are turned, after 20 seconds at rest, until it is 0.</summary>
    /// <param name="fps">Frames a second.</param>
    /// <param name="size">How much a turn takes away, in ring radii.</param>
    /// <param name="count">How many turns.</param>
    /// <param name="every">Seconds from one turn to the next.</param>
    /// <param name="lasts">Seconds that a turn takes; 0 for one made at once.</param>
    /// <returns>The error at a frame.</returns>
    private static Func<int, double> Turns(double fps, double size, int count, double every, double lasts) => frame =>
        size * Enumerable.Range(0, count).Sum(i =>
        {
            double since = frame / fps - 20 - i * every;
            return since < 0 ? 1 : since < lasts ? 1 - since / lasts : 0;
        });

    /// <summary>
    /// Turns that nobody told the app of do not count as seeing: it is never called poor, and the uncertainty stays that of the
    /// air. "Collimated" comes, but not before the error has been gone for as long as the finish rule asks.
    /// </summary>
    /// <param name="fps">Frames a second.</param>
    /// <param name="size">How much a turn takes away, in ring radii.</param>
    /// <param name="count">How many turns.</param>
    /// <param name="every">Seconds from one turn to the next.</param>
    /// <param name="lasts">Seconds that a turn takes.</param>
    /// <param name="memory">How much neighboring frames share.</param>
    [Theory]
    [InlineData(0.5, 0.2, 1, 2, 0, 0)]
    [InlineData(0.5, 0.1, 8, 2.4, 0, 0)]
    [InlineData(0.5, 0.2, 1, 2, 8, 0)]
    [InlineData(2, 0.08, 6, 4, 1.5, 0)]
    [InlineData(2.5, 0.08, 6, 4, 1.5, 0)]
    [InlineData(2.5, 0.2, 1, 2, 0, 0)]
    [InlineData(3, 0.1, 8, 2.4, 0, 0)]
    [InlineData(3, 0.1, 8, 2.4, 0, 0.4)]
    [InlineData(3, 0.08, 6, 4, 1.5, 0)]
    [InlineData(3, 0.04, 6, 0.8, 0, 0)]
    [InlineData(10, 0.1, 8, 2.4, 0, 0)]
    [InlineData(10, 0.1, 8, 2.4, 0, 0.6)]
    [InlineData(10, 0.2, 1, 2, 3, 0)]
    [InlineData(10, 0.04, 6, 0.8, 0, 0)]
    [InlineData(30, 0.1, 8, 2.4, 0, 0)]
    [InlineData(30, 0.2, 1, 2, 1, 0)]
    [InlineData(30, 0.08, 6, 4, 1.5, 0)] // longer than the frames that are searched for a turn
    public void TurnsNobodyToldOfAreNotSeeing(double fps, double size, int count, double every, double lasts, double memory)
    {
        const double wobble = 0.006;
        double end = 20 + (count - 1) * every + lasts;
        int frames = (int)(fps * (end + 10 + 60 / fps));
        for (ulong seed = 1; seed <= 8; seed++)
        {
            List<Step> steps = Follow(Measured(Turns(fps, size, count, every, lasts), wobble, frames, memory, seed), fps);
            Assert.All(steps, s => Assert.NotEqual(CollimationVerdict.SeeingTooPoor, s.Verdict));
            Assert.All(steps, s => Assert.NotEqual(SeeingRating.Poor, s.Rating));
            Assert.All(steps.Skip(26), s => Assert.True(s.Uncertainty is null or < 0.8 * MeasurementUncertainty.CoarseLimit));
            Assert.InRange(steps[^1].Uncertainty!.Value, 0.5 * wobble, 1.8 * wobble);
            Assert.Equal(CollimationVerdict.Collimated, steps[^1].Verdict);
            Assert.True(steps.FindIndex(s => s.Verdict == CollimationVerdict.Collimated) >= fps * (end + 3));
        }
    }

    /// <summary>A screw that is turned too far and back, again and again, does not count as seeing either.</summary>
    /// <param name="fps">Frames a second.</param>
    /// <param name="memory">How much neighboring frames share.</param>
    [Theory]
    [InlineData(2.5, 0)]
    [InlineData(2.5, 0.6)]
    [InlineData(10, 0)]
    [InlineData(10, 0.6)]
    public void TurningBackIsNotSeeing(double fps, double memory)
    {
        const double wobble = 0.006;
        Func<int, double> error = frame => frame / fps is >= 20 and < 40 && (int)((frame / fps - 20) / 2) % 2 == 0 ? 0.08 : 0;
        for (ulong seed = 1; seed <= 8; seed++)
        {
            List<Step> steps = Follow(Measured(error, wobble, (int)(60 * fps), memory, seed), fps);
            Assert.All(steps, s => Assert.NotEqual(CollimationVerdict.SeeingTooPoor, s.Verdict));
            Assert.All(steps, s => Assert.NotEqual(SeeingRating.Poor, s.Rating));
            Assert.Equal(CollimationVerdict.Collimated, steps[^1].Verdict);
        }
    }

    /// <summary>Poor air is still called poor when it comes with a turn, and while screws are turned.</summary>
    /// <param name="fps">Frames a second.</param>
    /// <param name="count">How many turns.</param>
    /// <param name="lasts">Seconds that a turn takes.</param>
    /// <param name="before">The seeing before the first turn, in ring radii.</param>
    [Theory]
    [InlineData(0.5, 1, 0, 0.006)]
    [InlineData(2.5, 1, 0, 0.006)]
    [InlineData(2.5, 1, 2, 0.006)]
    [InlineData(2.5, 8, 0, 0.006)]
    [InlineData(2.5, 8, 0, 0.05)]
    [InlineData(10, 1, 0, 0.006)]
    [InlineData(10, 1, 2, 0.006)]
    [InlineData(10, 8, 0, 0.006)]
    [InlineData(10, 8, 0, 0.05)]
    [InlineData(30, 8, 0, 0.006)]
    public void PoorAirIsNotTakenForATurn(double fps, int count, double lasts, double before)
    {
        const double wobble = 0.05;
        int first = (int)(20 * fps), wait = 32; // frames until most of those kept are new, and a few for chance
        int frames = first + (int)(fps * (count * 2.4 + 10 + 60 / fps));
        for (ulong seed = 1; seed <= 8; seed++)
        {
            Func<int, double> error = Turns(fps, 0.1, count, 2.4, lasts);
            IEnumerable<AnalysisResult> calm = Measured(error, before, first, seed: seed);
            IEnumerable<AnalysisResult> poor = Measured(i => error(i + first), wobble, frames - first, seed: seed + 100);
            List<Step> steps = Follow(calm.Concat(poor), fps);
            Assert.All(steps.Skip(first + wait), s => Assert.Equal(SeeingRating.Poor, s.Rating));
            Assert.All(steps.Skip(first + wait), s => Assert.NotEqual(CollimationVerdict.Collimated, s.Verdict));
            Assert.Equal(CollimationVerdict.SeeingTooPoor, steps[^1].Verdict);
        }
    }

    /// <summary>A telescope that goes out of collimation loses the verdict within seconds.</summary>
    [Fact]
    public void AnErrorThatComesBackEndsTheVerdict()
    {
        List<Step> steps = Follow(Measured(i => i < 120 ? 0 : 0.06, 0.005, 200));
        Assert.Equal(CollimationVerdict.Collimated, steps[119].Verdict);
        Assert.Equal(CollimationVerdict.None, steps[^1].Verdict);
    }

    /// <summary>The verdict changes when the seeing does: too poor, and collimated once it is good again.</summary>
    [Fact]
    public void TheVerdictFollowsTheSeeing()
    {
        var detector = new CollimationDetector();
        var estimate = new RollingEstimator.Estimate(AnalysisMode.Coarse, default, 0.004, 60, 1, 15);
        const double limit = MeasurementUncertainty.CoarseLimit;
        Assert.False(detector.Update(estimate, 1.1 * limit, 0));
        Assert.False(detector.Update(estimate, 1.1 * limit, 3));
        Assert.Equal(CollimationVerdict.SeeingTooPoor, detector.Verdict);
        Assert.False(detector.Update(estimate, 0.9 * limit, 4)); // not clearly better
        Assert.Equal(CollimationVerdict.SeeingTooPoor, detector.Verdict);
        Assert.False(detector.Update(estimate, 0.5 * limit, 5)); // must hold in the better seeing too
        Assert.Equal(CollimationVerdict.None, detector.Verdict);
        Assert.True(detector.Update(estimate, 0.5 * limit, 8));
        Assert.True(detector.IsCollimated);
        Assert.False(detector.Update(estimate, 1.2 * limit, 9));
        Assert.True(detector.IsCollimated);
        Assert.False(detector.Update(estimate, 1.5 * limit, 10));
        Assert.Equal(CollimationVerdict.SeeingTooPoor, detector.Verdict);
    }

    /// <summary>When the air calms down enough to measure the error, the app no longer says that the seeing is too poor.</summary>
    [Fact]
    public void CalmerAirEndsTooPoorAlsoWhenTheErrorShows()
    {
        const double error = 0.015;
        List<Step> steps = Follow(Measured(_ => error, 0.05, 100).Concat(Measured(_ => error, 0.01, 200, seed: 6)));
        Assert.Contains(steps.Take(100), s => s.Verdict == CollimationVerdict.SeeingTooPoor);
        Assert.InRange(error / steps[^1].Uncertainty!.Value, 1, 2); // measurable, but not by twice the uncertainty
        Assert.Equal(CollimationVerdict.None, steps[^1].Verdict);
    }

    /// <summary>Perfectly equal frames still have the error that is the same in each of them; seeing of the other mode does not count.</summary>
    [Fact]
    public void TheUncertaintyIsNeverZero()
    {
        var coarse = new RollingEstimator.Estimate(AnalysisMode.Coarse, default, 0, 50, 1, 15);
        var calm = new SeeingReading(AnalysisMode.Coarse, SeeingRating.Good, 0, 0) { Wobble = 0 };
        Assert.Equal(MeasurementUncertainty.CoarseFloorPixels / 50, MeasurementUncertainty.Of(coarse, calm));
        Assert.Equal(MeasurementUncertainty.FineFloor, MeasurementUncertainty.Of(coarse with { Mode = AnalysisMode.Fine }, calm with { Mode = AnalysisMode.Fine }));
        Assert.Null(MeasurementUncertainty.Of(coarse, calm with { Mode = AnalysisMode.Fine }));
        Assert.Null(MeasurementUncertainty.Of(coarse, calm with { Wobble = null }));
        Assert.Null(MeasurementUncertainty.Of(null, calm));
    }

    /// <summary>An error that can be measured gives a turn, also when it is too small to be named.</summary>
    [Fact]
    public void ATinyTurnIsStillATurn()
    {
        var calibration = new ScrewCalibration(AnalysisMode.Coarse, new Dictionary<ScrewID, Point2>
        {
            [ScrewID.A] = new Point2(0.6, 0), [ScrewID.B] = new Point2(-0.3, 0.5), [ScrewID.C] = new Point2(-0.3, -0.5),
        });
        var error = new Point2(-0.006, 0);
        Assert.Empty(GuidanceSolver.Solve(error, calibration));
        ScrewInstruction turn = Assert.Single(GuidanceSolver.SolveFully(error, calibration));
        Assert.Equal((ScrewID.A, true, "a tiny amount"), (turn.Screw, turn.Tighten, turn.AmountText));
        Assert.Equal(GuidanceSolver.Solve(new Point2(-0.1, 0.01), calibration), GuidanceSolver.SolveFully(new Point2(-0.1, 0.01), calibration));
    }

    /// <summary>
    /// Near the end, turns made as they are named lead to an error that cannot be measured, and not round the three screws again and again:
    /// tightening each of them by 1/16 turn changes nothing.
    /// </summary>
    /// <param name="response">How far a full turn moves the shadow, in ring radii.</param>
    /// <param name="uncertainty">The uncertainty of a measurement, in ring radii.</param>
    /// <param name="mirror">The mirror.</param>
    [Theory]
    [InlineData(0.23, 0.005, Mirror.Secondary)]
    [InlineData(0.27, 0.005, Mirror.Primary)]
    [InlineData(0.4, 0.005, Mirror.Primary)]
    [InlineData(1.2, 0.015, Mirror.Primary)]
    public void SmallTurnsDoNotGoRoundTheScrews(double response, double uncertainty, Mirror mirror)
    {
        var random = new SplitMix64(7);
        ScrewCalibration calibration = new(AnalysisMode.Coarse, ScrewIDs.AllCases.ToDictionary(s => s, s => Along((int)s * 2 * Math.PI / 3) * response), mirror);
        int twice = 0, mostRounds = 0, mostTurns = 0;
        for (int start = 0; start < 500; start++)
        {
            Point2 error = Along(start * 2.4) * (response * (0.05 + 0.1 * start / 500));
            var round = new HashSet<ScrewID>();
            int rounds = 0, turns = 0;
            while (turns < 50)
            {
                Point2 measured = error + new Point2(random.NextGaussian(), random.NextGaussian()) * (uncertainty / 2.45);
                if (measured.Length < uncertainty) break;
                ScrewInstruction told = GuidanceSolver.SolveFully(measured, calibration)[0].Named();
                double turned = Math.Abs(told.Turns) < GuidanceSolver.TinyTurn ? Math.CopySign(1.0 / 64, told.Turns) : told.Turns;
                error += calibration.Responses[told.Screw] * (turned * (1 + 0.05 * random.NextGaussian()));
                turns++;
                if (Math.Abs(told.Turns) > 1.0 / 16) continue;
                round.Add(told.Screw);
                if (round.Count < 3) continue;
                rounds++;
                round.Clear();
            }
            if (rounds > 1) twice++;
            mostRounds = Math.Max(mostRounds, rounds);
            mostTurns = Math.Max(mostTurns, turns);
        }
        // The seeing can lead a few of the many starts round a second time.
        Assert.True(mostRounds <= 2 && twice <= 5, $"{twice} starts more than once round the screws, at most {mostRounds} times and {mostTurns} turns");

        static Point2 Along(double angle) => new(Math.Cos(angle), Math.Sin(angle));
    }

    /// <summary>
    /// A screw turned a little too far is loosened near the end, where that takes the least turning. While the error is large, and in the
    /// secondary step, the two others are tightened instead.
    /// </summary>
    /// <param name="mode">What is measured.</param>
    /// <param name="response">How far a full turn moves the pattern.</param>
    /// <param name="error">How far the pattern is off in the direction of A.</param>
    /// <param name="loosens">Whether A is loosened.</param>
    [Theory]
    [InlineData(AnalysisMode.Coarse, 0.25, 0.015, true)]
    [InlineData(AnalysisMode.Coarse, 0.25, 0.002, true)] // a tiny amount
    [InlineData(AnalysisMode.Coarse, 0.25, 0.03, false)] // 1/8 turn
    [InlineData(AnalysisMode.Coarse, 1.4, 0.1, false)] // little turning, but a large error
    [InlineData(AnalysisMode.Fine, 1, 0.06, true)]
    [InlineData(AnalysisMode.Field, 0.8, 0.012, false)]
    public void OnlySmallTurnsLoosen(AnalysisMode mode, double response, double error, bool loosens)
    {
        var calibration = new ScrewCalibration(mode, new Dictionary<ScrewID, Point2>
        {
            [ScrewID.A] = new Point2(1, 0) * response, [ScrewID.B] = new Point2(-0.5, 0.8) * response, [ScrewID.C] = new Point2(-0.5, -0.9) * response,
        });
        IReadOnlyList<ScrewInstruction> turns = GuidanceSolver.SolveFully(new Point2(error, 0), calibration);
        if (loosens) Assert.Equal((ScrewID.A, false), (turns[0].Screw, turns[0].Tighten));
        else Assert.Equal(new[] { ScrewID.B, ScrewID.C }, turns.Where(t => t.Tighten).Select(t => t.Screw).Order());
    }
}
