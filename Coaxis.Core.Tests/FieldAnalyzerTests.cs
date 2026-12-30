// Coaxis.Core.Tests/FieldAnalyzerTests.cs
// Purpose:
//   Tests of the astigmatism measured on rendered fields, of the stars that are left out, and of the time it takes.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using System.Diagnostics;
using Coaxis.Core;
using Xunit.Abstractions;

namespace Coaxis.Core.Tests;

/// <summary>Tests of <see cref="FieldAnalyzer"/> and <see cref="FieldReading"/>.</summary>
/// <param name="output">Takes the measured time.</param>
public class FieldAnalyzerTests(ITestOutputHelper output)
{
    /// <summary>The radius of the stars that <see cref="Render"/> draws, pixels.</summary>
    private const double Radius = 100;

    /// <summary>The field of the simulated RC.</summary>
    /// <param name="rc">The telescope.</param>
    /// <param name="defocus">The distance from focus.</param>
    /// <param name="jitter">The seeing, pixels.</param>
    /// <param name="noise">The noise, levels.</param>
    /// <param name="seed">The seed of both.</param>
    /// <returns>The stars.</returns>
    private static FieldReading Field(RcTelescope rc, double defocus = 1, double jitter = 0, double noise = 0, ulong seed = 1) =>
        FieldAnalyzer.Analyze(new SyntheticFrameSource(SyntheticFrameSource.SceneSettings.DefaultRc with
        {
            Rc = rc, Defocus = defocus, SeeingJitter = jitter, Noise = noise,
        }, seed).RenderField(CameraSettings.Default with { ExposureDuration = defocus * defocus / 30 })); // the same light on a larger ring

    /// <summary>Draws round stars.</summary>
    /// <param name="places">Their places from the middle, in half-diagonals, and their brightness, levels.</param>
    /// <param name="width">The picture's width.</param>
    /// <param name="height">The picture's height.</param>
    /// <param name="radius">Their radius, pixels.</param>
    /// <returns>The picture.</returns>
    private static LumaImage Render(IEnumerable<(Point2 Place, double Light)> places, int width = 2072, int height = 1411, double radius = Radius) =>
        FieldRenderer.Render(width, height, places.Select(p => new FieldRenderer.Star(
            new Point2((width - 1) / 2.0, (height - 1) / 2.0) + p.Place * (new Point2(width, height).Length / 2),
            radius, 0.45, default, default, p.Light, radius, 3)), 12, 3, 4, 5);

    /// <summary>Places on a ring that fits in the picture.</summary>
    /// <param name="degrees">The directions.</param>
    /// <returns>The places.</returns>
    private static IEnumerable<(Point2 Place, double Light)> Ring(params double[] degrees) =>
        degrees.Select(d => (new Point2(Math.Cos(d * Math.PI / 180), Math.Sin(d * Math.PI / 180)) * 0.45, 100.0));

    /// <summary>
    /// The astigmatism of every field star is found, with its direction, on both sides of focus, through seeing and noise,
    /// also when coma moves the shadows and all stars share a part of it.
    /// </summary>
    /// <param name="defocus">The distance from focus.</param>
    /// <param name="jitter">The seeing, pixels at half the picture's scale.</param>
    /// <param name="noise">The noise, levels at half the picture's scale.</param>
    /// <param name="tolerance">How far a star may be off, pixels.</param>
    [Theory]
    [InlineData(1, 0, 0, 0.3)]
    [InlineData(-1, 0, 0, 0.3)]
    [InlineData(1, 0.6, 3, 1.3)]
    [InlineData(-1.2, 0.6, 3, 1.3)]
    [InlineData(0.6, 0.6, 3, 1.3)]
    public void KnownAstigmatismIsFound(double defocus, double jitter, double noise, double tolerance)
    {
        FocusSide side = defocus > 0 ? FocusSide.Outside : FocusSide.Inside;
        foreach (RcTelescope rc in new[] { new RcTelescope(), new RcTelescope { ConstantAstigmatism = new(-1.5, 2) } })
        {
            FieldReading field = Field(rc, defocus, jitter, noise);
            Assert.Equal(FieldVerdict.Usable, field.Verdict);
            Assert.Equal(8, field.FieldStars.Count);
            Assert.NotNull(field.CenterStar);
            double strongest = 0;
            foreach (FieldStar star in field.FieldStars.Append(field.CenterStar.Value))
            {
                Point2 place = rc.FieldStars.Select(s => s.Position).Append(default).MinBy(p => (p - field.PlaceOf(star)).Length);
                Point2 expected = rc.AstigmatismAt(place) * 2, found = star.Astigmatism(side);
                Assert.True((expected - found).Length < tolerance, $"{place}: expected {expected}, got {found}");
                Assert.Equal(120 * Math.Abs(defocus), star.Radius, 1.0);
                strongest = Math.Max(strongest, expected.Length);
            }
            Assert.True(strongest > 5); // there is something to find
        }
    }

    /// <summary>Round stars show no astigmatism beyond the noise.</summary>
    [Fact]
    public void RoundStarsHaveNone()
    {
        FieldReading field = FieldAnalyzer.Analyze(Render(Ring(0, 45, 90, 135, 180, 225, 270, 315)));
        Assert.Equal(8, field.FieldStars.Count);
        Assert.All(field.FieldStars, s => Assert.InRange(s.Stretch.Length, 0, 0.4));
    }

    /// <summary>Fewer than five field stars are too few; the centre star does not count.</summary>
    [Fact]
    public void FourStarsAreTooFew()
    {
        var center = (default(Point2), 120.0);
        FieldReading four = FieldAnalyzer.Analyze(Render(Ring(0, 90, 180, 270).Append(center)));
        Assert.Equal((4, FieldVerdict.TooFew), (four.FieldStars.Count, four.Verdict));
        Assert.NotNull(four.CenterStar);
        FieldReading five = FieldAnalyzer.Analyze(Render(Ring(0, 72, 144, 216, 288)));
        Assert.Equal((5, FieldVerdict.Usable), (five.FieldStars.Count, five.Verdict));
        Assert.Null(five.CenterStar);
        FieldReading none = FieldAnalyzer.Analyze(Render(Array.Empty<(Point2, double)>()));
        Assert.Equal((0, FieldVerdict.TooFew), (none.All.Count, none.Verdict));
        Assert.Equal(FieldVerdict.TooFew, FieldAnalyzer.Analyze(new LumaImage(20, 10)).Verdict);
    }

    /// <summary>Stars on one side only do not show what is balanced.</summary>
    [Fact]
    public void StarsOnOneSideAreNotEnough()
    {
        FieldReading field = FieldAnalyzer.Analyze(Render(Ring(-80, -40, 0, 40, 80)));
        Assert.Equal((5, FieldVerdict.OneSided), (field.FieldStars.Count, field.Verdict));
        Assert.Equal(FieldVerdict.Usable, FieldAnalyzer.Analyze(Render(Ring(-80, -40, 0, 40, 80, 170))).Verdict);
    }

    /// <summary>Overlapping stars are left out, whether they only touch, cover each other's middle or differ much in brightness.</summary>
    /// <param name="distance">How far apart they are, in radii.</param>
    /// <param name="light">The second one's brightness; the first has 100.</param>
    [Theory]
    [InlineData(1.95, 100)]
    [InlineData(1.5, 100)]
    [InlineData(1, 100)]
    [InlineData(0.6, 100)]
    [InlineData(1.6, 35)]
    [InlineData(0.8, 60)]
    public void OverlappingStarsAreLeftOut(double distance, double light)
    {
        var first = Ring(30).Single();
        var second = (first.Place + new Point2(-0.6, 0.8) * (distance * Radius / (new Point2(2072, 1411).Length / 2)), light);
        FieldReading field = FieldAnalyzer.Analyze(Render(Ring(90, 150, 210, 270, 330).Append(first).Append(second)));
        Assert.Equal(5, field.FieldStars.Count);
        Assert.All(field.FieldStars, s => Assert.InRange(s.Stretch.Length, 0, 0.4));
        Assert.Equal(FieldStarProblem.Overlapping, Assert.Single(field.All, s => s.Problem != FieldStarProblem.None).Problem);
    }

    /// <summary>Two stars close together that do not touch are both used.</summary>
    [Fact]
    public void NeighborsThatDoNotTouchAreUsed()
    {
        var first = Ring(30).Single();
        var second = (first.Place + new Point2(-0.6, 0.8) * (2.4 * Radius / (new Point2(2072, 1411).Length / 2)), 120.0);
        FieldReading field = FieldAnalyzer.Analyze(Render(Ring(150, 210, 270, 330).Append(first).Append(second)));
        Assert.Equal(6, field.FieldStars.Count);
        Assert.All(field.FieldStars, s => Assert.InRange(s.Stretch.Length, 0, 0.4));
    }

    /// <summary>Cut-off, saturated and faint stars are left out, each with its reason.</summary>
    /// <param name="x">The star's place, in half-diagonals.</param>
    /// <param name="y">The vertical part.</param>
    /// <param name="light">Its brightness.</param>
    /// <param name="problem">The reason.</param>
    [Theory]
    [InlineData(0.8, 0.1, 120, FieldStarProblem.CutOff)]
    [InlineData(0.4, 0.2, 400, FieldStarProblem.Saturated)]
    [InlineData(0.4, 0.2, 10, FieldStarProblem.Faint)]
    public void StarsThatCannotBeMeasuredAreLeftOut(double x, double y, double light, FieldStarProblem problem)
    {
        FieldReading field = FieldAnalyzer.Analyze(Render(Ring(90, 150, 210, 270, 330).Append((new Point2(x, y), light))));
        Assert.Equal(5, field.FieldStars.Count);
        Assert.Equal(problem, Assert.Single(field.All, s => s.Problem != FieldStarProblem.None).Problem);
    }

    /// <summary>With more than eight stars, those that surround the centre near the wanted distance are used.</summary>
    [Fact]
    public void EightStarsAroundTheCenterAreChosen()
    {
        FieldStar Star(double degrees, double distance) => new(new Point2(999.5, 749.5) + new Point2(Math.Cos(degrees * Math.PI / 180), Math.Sin(degrees * Math.PI / 180)) * (distance * 1250),
            60, default, 100, FieldStarProblem.None);
        FieldStar[] wanted = Enumerable.Range(0, 8).Select(i => Star(20 + 45 * i, 0.6)).ToArray();
        FieldStar[] others = Enumerable.Range(0, 5).Select(i => Star(21 + 5 * i, 0.7)).Concat(new[] { Star(110, 0.4), Star(200, 0.25) }).ToArray();
        var field = new FieldReading(2000, 1500, others.Concat(wanted).ToArray());
        Assert.Equal(8, field.FieldStars.Count);
        Assert.Equal(7, field.FieldStars.Intersect(wanted).Count()); // one eighth has a star nearer to the wanted distance
        Assert.Equal(FieldVerdict.Usable, field.Verdict);
    }

    /// <summary>A sky that is brighter on one side does not hide or bend stars.</summary>
    [Fact]
    public void AnUnevenSkyDoesNotMatter()
    {
        LumaImage image = Render(Ring(0, 45, 90, 135, 180, 225, 270, 315));
        for (int y = 0; y < image.Height; y++)
            for (int x = 0; x < image.Width; x++) image[x, y] = (byte)Math.Min(255, image[x, y] + 60 * x / image.Width);
        FieldReading field = FieldAnalyzer.Analyze(image);
        Assert.Equal(8, field.FieldStars.Count);
        Assert.All(field.FieldStars, s => Assert.InRange(s.Stretch.Length, 0, 0.6));
    }

    /// <summary>A full frame of the user's camera is analysed in time for a new picture every few seconds, also in a crowded field.</summary>
    [Fact]
    public void AFullFrameTakesLessThanThreeSeconds()
    {
        var crowd = Enumerable.Range(0, 70).Select(i => (new Point2(-0.74 + 0.164 * (i % 10), -0.48 + 0.16 * (i / 10)), 60.0 + i)); // some touch the edge
        LumaImage image = Render(crowd, 4144, 2822, 120);
        FieldAnalyzer.Analyze(Render(Ring(0))); // compiles the code
        var watch = Stopwatch.StartNew();
        FieldReading field = FieldAnalyzer.Analyze(image);
        output.WriteLine($"{watch.Elapsed.TotalMilliseconds:F0} ms for {field.All.Count} stars");
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 3);
        Assert.Equal(FieldVerdict.Usable, field.Verdict);
    }
}
