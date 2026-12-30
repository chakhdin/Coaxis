// Coaxis.Core.Tests/FieldBalanceTests.cs
// Purpose:
//   Tests of the balance of the astigmatism over the field: what is an error of the screws, how sure it is, and when the telescope has changed.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Coaxis.Core;
using Xunit.Abstractions;

namespace Coaxis.Core.Tests;

/// <summary>Tests of <see cref="FieldBalance"/> and <see cref="FieldBalanceMeter"/>.</summary>
/// <param name="output">Takes the share of measurements within their uncertainty.</param>
public class FieldBalanceTests(ITestOutputHelper output)
{
    /// <summary>How many times larger a picture of the field is than the telescope's pixels.</summary>
    private const int Scale = 2;

    /// <summary>The simulated RC with a balance and no coma.</summary>
    /// <param name="center">The point that the astigmatism is balanced around, half-diagonals.</param>
    /// <returns>The telescope.</returns>
    private static RcTelescope Rc(Point2 center) => new()
    {
        Primary = RcMirror.DefaultPrimary with { Tilt = default }, Secondary = RcMirror.DefaultSecondary with { Tilt = center / 0.2 },
    };

    /// <summary>What a telescope's lack of balance is in a picture of the field.</summary>
    /// <param name="rc">The telescope.</param>
    /// <returns>The imbalance, pixels.</returns>
    private static Point2 Expected(RcTelescope rc) => rc.AstigmatismCenter * (-2 * rc.DesignAstigmatism * Scale);

    /// <summary>Takes a picture of the simulated field and finds the pattern in it.</summary>
    /// <param name="star">The simulated telescope.</param>
    /// <returns>The pattern.</returns>
    private static FieldBalance Take(SyntheticFrameSource star) => FieldBalance.Of(FieldAnalyzer.Analyze(star.RenderField(CameraSettings.Default)),
        star.Scene.Defocus > 0 ? FocusSide.Outside : FocusSide.Inside)!;

    /// <summary>Makes a simulated telescope.</summary>
    /// <param name="rc">Its optics.</param>
    /// <param name="defocus">The distance from focus.</param>
    /// <param name="seed">The seed of seeing and noise.</param>
    /// <returns>The telescope, in the usual seeing.</returns>
    private static SyntheticFrameSource Star(RcTelescope rc, double defocus = 1, ulong seed = 1) =>
        new(SyntheticFrameSource.SceneSettings.DefaultRc with { Rc = rc, Defocus = defocus }, seed);

    /// <summary>Stars without a picture, whose astigmatism follows the telescope with random errors.</summary>
    /// <param name="rc">The telescope.</param>
    /// <param name="rng">The source of the errors.</param>
    /// <param name="noise">Their size in each part, pixels.</param>
    /// <param name="fixedErrors">Errors that are the same in every picture, one for each star; null for none.</param>
    /// <param name="count">How many of the eight field stars there are, without a centre star.</param>
    /// <returns>The pattern found.</returns>
    private static FieldBalance Drawn(RcTelescope rc, SplitMix64 rng, double noise, Point2[]? fixedErrors = null, int count = 8)
    {
        const int width = 1920, height = 1308;
        double half = new Point2(width, height).Length / 2;
        FieldStar[] stars = Enumerable.Range(0, count).Select(i =>
        {
            double angle = 2 * Math.PI * i / count + 0.2;
            Point2 place = new Point2(Math.Cos(angle) * 0.7, Math.Sin(angle) * 0.42);
            Point2 stretch = rc.AstigmatismAt(place) * Scale + new Point2(rng.NextGaussian(), rng.NextGaussian()) * noise + (fixedErrors?[i] ?? default);
            return new FieldStar(new Point2((width - 1) / 2.0, (height - 1) / 2.0) + place * half, 120, stretch, 100, FieldStarProblem.None);
        }).ToArray();
        return FieldBalance.Of(new FieldReading(width, height, stars), FocusSide.Outside)!;
    }

    /// <summary>
    /// The lack of balance is found on rendered fields with seeing and noise, on both sides of focus, within the uncertainty. The same
    /// astigmatism over the whole field is told apart from it.
    /// </summary>
    /// <param name="x">The point of balance, half-diagonals.</param>
    /// <param name="y">The vertical part.</param>
    /// <param name="same">The same astigmatism everywhere, pixels of the telescope.</param>
    /// <param name="defocus">The distance from focus.</param>
    [Theory]
    [InlineData(0, 0, 0, 1)]
    [InlineData(0, 0, 3, 1)]
    [InlineData(0.6, -0.4, 0, 1)]
    [InlineData(-0.3, 0.5, 2, -1.1)]
    public void TheLackOfBalanceIsFound(double x, double y, double same, double defocus)
    {
        SyntheticFrameSource star = Star(Rc(new(x, y)) with { ConstantAstigmatism = new(-0.6 * same, 0.8 * same) }, defocus);
        var meter = new FieldBalanceMeter();
        for (int i = 0; i < 3; i++) Assert.True(meter.Add(Take(star)));
        RollingEstimator.Estimate found = meter.Current!;
        double uncertainty = meter.Uncertainty!.Value * found.Radius;
        Assert.InRange(uncertainty, 0.1, 0.6);
        Assert.InRange((found.Vector - Expected(star.Scene.Rc!)).Length, 0, uncertainty);
        Assert.Equal(found.Vector.Length / found.Radius, found.Error, 9);
        Assert.InRange((Take(star).Everywhere - star.Scene.Rc!.ConstantAstigmatism * Scale).Length, 0, 0.6);
    }

    /// <summary>The imbalance turns and mirrors with the picture like a direction in it, as a screw calibration does.</summary>
    [Fact]
    public void ItTurnsWithThePicture()
    {
        SyntheticFrameSource star = Star(Rc(new(0.5, -0.2)));
        LumaImage picture = star.RenderField(CameraSettings.Default);
        foreach (ImageOrientation turned in new ImageOrientation[] { new() { Rotation = ImageRotation.Clockwise90 }, new() { Rotation = ImageRotation.None, FlipHorizontal = true } })
        {
            Point2 found = FieldBalance.Of(FieldAnalyzer.Analyze(picture.Oriented(turned)), FocusSide.Outside)!.Imbalance;
            Assert.InRange((found - turned.Transform.Apply(Expected(star.Scene.Rc!))).Length, 0, 1);
        }
    }

    /// <summary>
    /// The error is within the uncertainty in about 95 % of cases, for few and many stars and pictures, and also when each star has an error
    /// that no averaging removes.
    /// </summary>
    /// <param name="stars">The field stars.</param>
    /// <param name="pictures">The pictures.</param>
    /// <param name="fixedNoise">The size of the errors that stay, pixels.</param>
    [Theory]
    [InlineData(5, 2, 0)]
    [InlineData(8, 1, 0)]
    [InlineData(8, 2, 0)]
    [InlineData(8, 8, 0)]
    [InlineData(8, 8, 0.6)]
    [InlineData(5, 8, 0.6)]
    public void TheUncertaintyIsHonest(int stars, int pictures, double fixedNoise)
    {
        var rng = new SplitMix64(7);
        RcTelescope rc = Rc(new(0.1, 0.1));
        const int Runs = 1000;
        int inside = 0;
        for (int run = 0; run < Runs; run++)
        {
            Point2[] stays = Enumerable.Range(0, stars).Select(_ => new Point2(rng.NextGaussian(), rng.NextGaussian()) * fixedNoise).ToArray();
            var meter = new FieldBalanceMeter();
            for (int i = 0; i < pictures; i++) meter.Add(Drawn(rc, rng, 0.6, stays, stars));
            if (meter.Current is { } e && (e.Vector - Expected(rc)).Length <= meter.Uncertainty * e.Radius) inside++;
        }
        output.WriteLine($"{inside} of {Runs}");
        Assert.InRange(inside, 0.92 * Runs, Runs);
    }

    /// <summary>
    /// A turn of a screw that the app was not told about drops the pictures from before it, and the one that shows it. Two that agree are needed
    /// for ten samples.
    /// </summary>
    [Fact]
    public void ATurnStartsOver()
    {
        var rng = new SplitMix64(3);
        RcTelescope before = Rc(new(0.3, 0)), after = before.Turned(Mirror.Secondary, ScrewID.A, 1.0 / 16);
        var meter = new FieldBalanceMeter();
        for (int i = 0; i < 20; i++)
        {
            Assert.True(meter.Add(Drawn(before, rng, 0.3)));
            Assert.Equal(i > 0, meter.Current!.SampleCount >= CalibrationMonitor.MinimumSamples);
        }
        Assert.True(meter.IsFull);
        Assert.False(meter.Add(Drawn(after, rng, 0.3)));
        Assert.Null(meter.Current);
        Assert.Null(meter.Uncertainty);
        Assert.True(meter.Add(Drawn(after, rng, 0.3)));
        Assert.InRange((meter.Current!.Vector - Expected(after)).Length, 0, 1);
    }

    /// <summary>A few pictures without enough field stars do no harm; several in a row end the measurement.</summary>
    [Fact]
    public void PicturesWithoutStarsEndTheMeasurement()
    {
        var rng = new SplitMix64(5);
        RcTelescope rc = Rc(new(0.3, 0));
        var meter = new FieldBalanceMeter();
        Assert.False(meter.Miss()); // there was nothing to end
        for (int i = 0; i < 2; i++)
        {
            Assert.True(meter.Add(Drawn(rc, rng, 0.3)));
            for (int miss = 1; miss < FieldBalanceMeter.MostMisses; miss++) Assert.False(meter.Miss());
            Assert.NotNull(meter.Current);
        }
        Assert.True(meter.Miss());
        Assert.Null(meter.Current);
    }

    /// <summary>Without enough field stars there is no balance to speak of.</summary>
    [Fact]
    public void TooFewStarsGiveNone() => Assert.Null(FieldBalance.Of(new FieldReading(100, 100, Array.Empty<FieldStar>()), FocusSide.Outside));

    /// <summary>A screw calibration made with the field stars is for the secondary of an RC, fits both sides of focus, and is saved.</summary>
    [Fact]
    public void ItsScrewCalibrationIsForTheSecondaryOfAnRc()
    {
        var calibration = new ScrewCalibration(AnalysisMode.Field, ScrewIDs.AllCases.ToDictionary(s => s, s => new Point2((int)s, 1)), new DateTimeOffset(2026, 12, 30, 1, 2, 3, TimeSpan.Zero), Mirror.Secondary, FocusSide.Inside);
        Assert.True(calibration.FitsBothSides);
        Assert.True(new Telescope(TelescopeType.Rc).CanUse(calibration));
        Assert.False(new Telescope(TelescopeType.Sct).CanUse(calibration));
        Assert.False(new Telescope(TelescopeType.Rc).CanUse(calibration with { Mode = AnalysisMode.Coarse }));
        string json = System.Text.Json.JsonSerializer.Serialize(calibration, SwiftJson.Options);
        Assert.Equal(calibration, System.Text.Json.JsonSerializer.Deserialize<ScrewCalibration>(json, SwiftJson.Options));
    }

    /// <summary>The same astigmatism over the whole field is reported when it is clearly more than what is of use, and not for a sound telescope that is out of balance.</summary>
    /// <param name="x">The same astigmatism everywhere, pixels of the telescope.</param>
    /// <param name="center">The point that the astigmatism is balanced around, half-diagonals.</param>
    /// <param name="reported">Whether it is reported.</param>
    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(0, 0.3, false)]
    [InlineData(2.4, 0, true)]
    [InlineData(-2.4, 0.3, true)]
    public void TheSameAstigmatismEverywhereIsReported(double x, double center, bool reported)
    {
        SyntheticFrameSource star = Star(Rc(new Point2(center, 0)) with { ConstantAstigmatism = new Point2(x, 0) });
        var meter = new FieldBalanceMeter();
        Assert.Null(meter.Everywhere);
        for (int i = 0; i < 4; i++) Assert.True(meter.Add(Take(star)));
        Assert.Equal(reported, meter.Everywhere is not null);
        if (reported) Assert.InRange(meter.Everywhere!.Value, 0.03, 0.05); // 2.4 of 60 pixels
    }
}
