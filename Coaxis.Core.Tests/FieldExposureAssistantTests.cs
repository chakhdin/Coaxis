// Coaxis.Core.Tests/FieldExposureAssistantTests.cs
// Purpose:
//   Tests of the exposure and gain chosen for the field stars, step by step and with the simulated RC.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Coaxis.Core;

namespace Coaxis.Core.Tests;

/// <summary>Tests of <see cref="FieldExposureAssistant"/>.</summary>
public class FieldExposureAssistantTests
{
    /// <summary>A camera with a wide range.</summary>
    private static readonly CameraCapabilities Camera = new(new[] { CameraLens.Wide }, new ClosedRange(0.001, 5), new ClosedRange(100, 100_000), new ClosedRange(1, 2), false);

    /// <summary>Takes pictures of stars until the exposure stays.</summary>
    /// <param name="lights">The stars' brightness at an exposure of 1 second and ISO 100, levels. They are on a ring.</param>
    /// <returns>The last settings, the stars then, and the number of changes.</returns>
    private static (CameraSettings Settings, FieldReading Reading, int Changes) Settle(params double[] lights)
    {
        var assistant = new FieldExposureAssistant();
        CameraSettings settings = CameraSettings.Default;
        for (int changes = 0; ; changes++)
        {
            Assert.InRange(changes, 0, 15);
            double gain = settings.ExposureDuration * settings.Iso / 100;
            var stars = new List<FieldStar> { Star(0, 0, 100 * lights.DefaultIfEmpty(1).Max() * gain) }; // a centre star that is much brighter
            for (int i = 0; i < lights.Length; i++) stars.Add(Star(360.0 * i / lights.Length, 0.6, lights[i] * gain));
            var reading = new FieldReading(2000, 1500, stars.Where(s => s.Level > 5).ToArray()); // the others are not even found
            if (assistant.Suggest(settings, Camera, reading) is not { } next) return (settings, reading, changes);
            settings = next;
        }

        // A star at a place on the ring, with what the analysis says about its brightness.
        static FieldStar Star(double degrees, double distance, double level) => new(
            new Point2(999.5, 749.5) + new Point2(Math.Cos(degrees * Math.PI / 180), Math.Sin(degrees * Math.PI / 180)) * (distance * 1250), 60, default, Math.Min(level, 255),
            level > 235 ? FieldStarProblem.Saturated : level < 12 ? FieldStarProblem.Faint : FieldStarProblem.None);
    }

    /// <summary>Stars much alike become bright, whatever the centre star does; the exposure stays short enough for a picture every few seconds.</summary>
    /// <param name="light">Their brightness.</param>
    [Theory]
    [InlineData(0.5)]
    [InlineData(5)]
    [InlineData(300)]
    [InlineData(20_000)]
    public void FieldStarsBecomeBright(double light)
    {
        var (settings, reading, _) = Settle(light, light, 0.9 * light, light, 0.8 * light, light, light, 0.7 * light);
        Assert.Equal(8, reading.FieldStars.Count);
        Assert.InRange(reading.FieldStars.Max(s => s.Level), 140, 220);
        Assert.InRange(settings.ExposureDuration, 0, FieldExposureAssistant.LongestExposure);
    }

    /// <summary>One star that is much brighter than the others is given up for them.</summary>
    [Fact]
    public void ABrightStarIsGivenUp()
    {
        FieldReading reading = Settle(1000, 10, 10, 9, 8, 10, 9, 10).Reading;
        Assert.Equal(7, reading.FieldStars.Count);
        Assert.InRange(reading.FieldStars.Min(s => s.Level), 60, 255);
    }

    /// <summary>An exposure is found also when no field is good enough, or there are no stars at all.</summary>
    [Fact]
    public void TheSearchEnds()
    {
        Assert.Equal(4, Settle(100, 100, 100, 100, 1, 1, 1).Reading.FieldStars.Count);
        Assert.Single(Settle(5).Reading.FieldStars);
        Assert.Equal(CameraSettings.Default, Settle().Settings);
    }

    /// <summary>Without enough stars the search starts again after some pictures, because the user may have turned to another field.</summary>
    [Fact]
    public void ASearchIsRepeated()
    {
        var assistant = new FieldExposureAssistant();
        var empty = new FieldReading(2000, 1500, Array.Empty<FieldStar>());
        CameraSettings used = CameraSettings.Default;
        while (assistant.Suggest(used, Camera, empty) is { } next) used = next;
        Assert.Contains(Enumerable.Range(0, 12), _ => assistant.Suggest(used, Camera, empty) is not null);
    }

    /// <summary>
    /// An exposure longer than the longest is shortened, also when the stars are bright enough or a search has just ended: the
    /// first picture has the exposure of the live star, and the user may have chosen a longer one before.
    /// </summary>
    /// <param name="stars">The number of field stars.</param>
    [Theory]
    [InlineData(8)]
    [InlineData(0)]
    public void ATooLongExposureIsShortened(int stars)
    {
        var assistant = new FieldExposureAssistant();
        var reading = new FieldReading(2000, 1500, Enumerable.Range(0, stars).Select(i => new FieldStar(
            new Point2(999.5, 749.5) + new Point2(Math.Cos(i * Math.PI / 4), Math.Sin(i * Math.PI / 4)) * 700, 60, default, 180, FieldStarProblem.None)).ToArray());
        CameraSettings used = CameraSettings.Default with { ExposureDuration = 5 };
        for (int i = 0; i < 20 && assistant.Suggest(used, Camera, reading) is { } next; i++) used = next;
        Assert.InRange(used.ExposureDuration, 0, FieldExposureAssistant.LongestExposure);
    }

    /// <summary>A camera that sets its own exposure is left alone.</summary>
    [Fact]
    public void AnAutomaticCameraIsLeftAlone() => Assert.Null(new FieldExposureAssistant().Suggest(CameraSettings.Default,
        new CameraCapabilities(new[] { CameraLens.Wide }, new ClosedRange(1, 1), new ClosedRange(100, 100), new ClosedRange(1, 1), false, manualExposure: false),
        new FieldReading(100, 100, Array.Empty<FieldStar>())));

    /// <summary>With the simulated RC, the pictures lead to eight field stars from a very short and a very long exposure.</summary>
    /// <param name="exposure">The first exposure, seconds.</param>
    [Theory]
    [InlineData(0.001)]
    [InlineData(1)]
    public void TheSimulatedFieldIsExposed(double exposure)
    {
        var star = new SyntheticFrameSource(SyntheticFrameSource.SceneSettings.DefaultRc);
        var assistant = new FieldExposureAssistant();
        CameraSettings settings = CameraSettings.Default with { ExposureDuration = exposure };
        FieldReading reading = FieldAnalyzer.Analyze(star.RenderField(settings));
        for (int i = 0; i < 15 && assistant.Suggest(settings, star.Capabilities, reading) is { } next; i++) reading = FieldAnalyzer.Analyze(star.RenderField(settings = next));
        Assert.Equal((8, FieldVerdict.Usable), (reading.FieldStars.Count, reading.Verdict));
        Assert.Null(assistant.Suggest(settings, star.Capabilities, reading));
    }
}
