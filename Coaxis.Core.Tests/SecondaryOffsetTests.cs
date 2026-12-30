// Coaxis.Core.Tests/SecondaryOffsetTests.cs
// Purpose:
//   Measures the coma of rendered stars on both sides of focus, and tells it from a secondary that sits off the axis.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using System.Text.Json;
using Coaxis.Core;

namespace Coaxis.Core.Tests;

/// <summary>Tests of <see cref="SecondaryOffset"/>.</summary>
public class SecondaryOffsetTests
{
    /// <summary>
    /// A known coma is recovered from rendered stars with seeing and noise, on either side, also when the two rings differ in
    /// size; and an offset secondary alone is not reported as coma.
    /// </summary>
    /// <param name="comaX">The coma, pixels.</param>
    /// <param name="comaY">The vertical part.</param>
    /// <param name="offsetX">The movement of the shadow by the secondary's place, for a ring with a radius of 60 outside focus, pixels.</param>
    /// <param name="offsetY">The vertical part.</param>
    /// <param name="inside">The distance from focus inside.</param>
    /// <param name="outside">The distance from focus outside.</param>
    /// <param name="jitter">The seeing, pixels.</param>
    [Theory]
    [InlineData(5, -2, 0, 0, 1, 1, 0.6)]
    [InlineData(5, -2, 4, 3, 1, 1, 0.6)]
    [InlineData(-3, 6, -6, 1, 0.75, 1.3, 0.6)]
    [InlineData(2, 1, 0, -7, 1.3, 0.8, 1.5)]
    [InlineData(0, 0, 6, -4, 1, 1, 0.6)] // the secondary's place alone
    [InlineData(0, 0, -7, 0, 0.8, 1.2, 1.5)]
    [InlineData(0, 0, 0, 0, 1, 1, 0.6)]
    public async Task ComaIsToldFromAnOffsetSecondary(double comaX, double comaY, double offsetX, double offsetY, double inside, double outside, double jitter)
    {
        var coma = new Point2(comaX, comaY);
        var rc = new RcTelescope
        {
            Primary = RcMirror.DefaultPrimary with { Tilt = coma }, Secondary = RcMirror.DefaultSecondary with { Tilt = default }, SecondaryOffset = new Point2(offsetX, offsetY),
        };
        var (first, u1) = await Measure(rc, -inside, jitter, seed: 1);
        var (second, u2) = await Measure(rc, outside, jitter, seed: 2);
        SecondaryOffset offset = SecondaryOffset.Between(new SideReading(first.Vector, first.Radius, u1), new SideReading(second.Vector, second.Radius, u2));
        Assert.True((offset.Shift - rc.SecondaryOffset / 60).Length <= 1.5 * offset.Uncertainty, $"{offset}");

        // Later frames, as during guidance.
        foreach (var (side, defocus) in new[] { (FocusSide.Inside, -inside), (FocusSide.Outside, outside) })
        {
            var (e, u) = await Measure(rc, defocus, jitter, seed: 3);
            RollingEstimator.Estimate left = offset.ComaOf(e, side);
            double uncertainty = offset.UncertaintyOfComa(u);
            Assert.True((left.Vector - coma).Length / left.Radius <= uncertainty, $"{left} +- {uncertainty}");
            Assert.InRange(uncertainty, 0, MeasurementUncertainty.CoarseLimit);
            if (coma == default) Assert.True(left.Error < uncertainty);
            else Assert.True(left.Error > uncertainty);
        }
    }

    /// <summary>Two rings of different size give the exact parts when nothing disturbs them.</summary>
    [Fact]
    public void TheSizeOfTheRingsIsTakenIntoAccount()
    {
        Point2 coma = new(3, -1), shift = new(0.05, 0.02);
        SecondaryOffset offset = SecondaryOffset.Between(new(coma - shift * 40, 40, 0.01), new(coma + shift * 80, 80, 0.01));
        Assert.True((offset.Shift - shift).Length < 1e-12);
        Assert.Equal(Math.Sqrt(0.4 * 0.4 + 0.8 * 0.8) / 120, offset.Uncertainty, 12);
        var estimate = new RollingEstimator.Estimate(AnalysisMode.Coarse, coma - shift * 50, 0.1, 50, 1, 15);
        RollingEstimator.Estimate left = offset.ComaOf(estimate, FocusSide.Inside);
        Assert.True((left.Vector - coma).Length < 1e-12);
        Assert.Equal(coma.Length / 50, left.Error, 12);
        Assert.Equal(0.05, new SecondaryOffset(default, 0.03).UncertaintyOfComa(0.04), 12);
    }

    /// <summary>A shadow whose size differs clearly between the sides puts the distance between the mirrors in doubt; the size alone does not.</summary>
    /// <param name="inside">The shadow's share of the ring inside focus; 0 when it is not known.</param>
    /// <param name="outside">The same outside focus.</param>
    /// <param name="doubtful">Whether the distance is in doubt.</param>
    [Theory]
    [InlineData(0.45, 0.45, false)]
    [InlineData(0.43, 0.47, false)]
    [InlineData(0.40, 0.50, true)]
    [InlineData(0.50, 0.40, true)]
    [InlineData(0, 0.45, false)]
    public void AWrongDistanceBetweenTheMirrorsIsNoticed(double inside, double outside, bool doubtful) =>
        Assert.Equal(doubtful, SecondaryOffset.Between(new(default, 60, 0.01, inside), new(default, 60, 0.01, outside)).IsSpacingDoubtful);

    /// <summary>The result is saved with the screw calibration and turns with the picture; a screw calibration without it is written as before.</summary>
    [Fact]
    public void ItIsKeptWithTheScrewCalibration()
    {
        var vectors = new Dictionary<ScrewID, Point2> { [ScrewID.A] = new(1, 2), [ScrewID.B] = new(-2, 0), [ScrewID.C] = new(1, -2) };
        var plain = new ScrewCalibration(AnalysisMode.Coarse, vectors, DateTimeOffset.UnixEpoch, Mirror.Primary, FocusSide.Inside);
        ScrewCalibration full = plain with { SecondaryOffset = new SecondaryOffset(new Point2(0.1, 0.2), 0.01) { ShadowGrowth = 0.2 }, StarShifts = vectors };
        Assert.NotEqual(plain, full);
        string json = JsonSerializer.Serialize(full, AnalysisResultJson.Options);
        Assert.Equal(full, JsonSerializer.Deserialize<ScrewCalibration>(json, AnalysisResultJson.Options));
        string old = JsonSerializer.Serialize(plain, AnalysisResultJson.Options);
        Assert.DoesNotContain("secondaryOffset", old, StringComparison.Ordinal);
        Assert.DoesNotContain("starShifts", old, StringComparison.Ordinal);
        Assert.Equal(plain, JsonSerializer.Deserialize<ScrewCalibration>(old, AnalysisResultJson.Options));

        VectorTransform turn = ImageRotation.Clockwise90.Transform();
        ScrewCalibration turned = full.Transformed(turn);
        Assert.Equal(turn.Apply(new Point2(0.1, 0.2)), turned.SecondaryOffset!.Shift);
        Assert.Equal(turn.Apply(vectors[ScrewID.A]), turned.StarShifts![ScrewID.A]);
    }

    /// <summary>Measures the centre star as the session does.</summary>
    /// <param name="rc">The telescope.</param>
    /// <param name="defocus">The distance from focus.</param>
    /// <param name="jitter">The seeing, pixels.</param>
    /// <param name="seed">The seed of the seeing and the noise.</param>
    /// <returns>The smoothed measurement and its uncertainty.</returns>
    private static async Task<(RollingEstimator.Estimate Estimate, double Uncertainty)> Measure(RcTelescope rc, double defocus, double jitter, ulong seed)
    {
        var source = new SyntheticFrameSource(SyntheticFrameSource.SceneSettings.DefaultRc with
        {
            Width = 320, Height = 260, Defocus = defocus, SeeingJitter = jitter, Rc = rc with { FieldStars = Array.Empty<RcFieldStar>() },
        }, seed);
        await source.ApplyAsync(CameraSettings.Default with { ExposureDuration = CameraSettings.Default.ExposureDuration * defocus * defocus });
        var estimator = new RollingEstimator();
        var seeing = new SeeingMonitor();
        for (int i = 0; i < 30; i++)
        {
            CapturedFrame frame = source.RenderFrame()!.Value.Frame;
            AnalysisResult result = RingAnalyzer.Analyze(frame.Image);
            Assert.True(result.IsUsable, $"{result.Quality}");
            estimator.Add(result);
            seeing.Add(result, frame.Timestamp);
        }
        return (estimator.Current!, MeasurementUncertainty.Of(estimator.Current, seeing.Reading(MeasurementUncertainty.SeeingReference(AnalysisMode.Coarse)))!.Value);
    }
}
