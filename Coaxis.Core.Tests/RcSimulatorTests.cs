// Coaxis.Core.Tests/RcSimulatorTests.cs
// Purpose:
//   Tests of the simulated RC telescope: what the pictures show when its mirrors, its focus and its other faults change.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Coaxis.Core;

namespace Coaxis.Core.Tests;

/// <summary>Tests of <see cref="SyntheticFrameSource"/> with an <see cref="RcTelescope"/>.</summary>
public class RcSimulatorTests
{
    /// <summary>A telescope with aligned mirrors.</summary>
    private static readonly RcTelescope Aligned = new()
    {
        Primary = RcMirror.DefaultPrimary with { Tilt = default },
        Secondary = RcMirror.DefaultSecondary with { Tilt = default },
    };

    /// <summary>What a star's rings show, in pixels.</summary>
    /// <param name="Shadow">The shadow's place relative to the disk.</param>
    /// <param name="Astigmatism">How far the rim is stretched, as a vector at twice the angle of the long axis.</param>
    private readonly record struct Shape(Point2 Shadow, Point2 Astigmatism);

    /// <summary>The scene of the default RC without seeing and noise.</summary>
    /// <param name="rc">The telescope.</param>
    /// <param name="defocus">The distance from focus.</param>
    /// <returns>The scene.</returns>
    private static SyntheticFrameSource.SceneSettings Calm(RcTelescope rc, double defocus = 1) =>
        SyntheticFrameSource.SceneSettings.DefaultRc with { Rc = rc, Defocus = defocus, SeeingJitter = 0, Noise = 0 };

    /// <summary>Takes one picture.</summary>
    /// <param name="scene">The scene.</param>
    /// <returns>The picture.</returns>
    private static LumaImage Picture(SyntheticFrameSource.SceneSettings scene) => new SyntheticFrameSource(scene).RenderFrame()!.Value.Frame.Image;

    /// <summary>Measures a star from the edges of its disk and shadow.</summary>
    /// <param name="scene">The scene that the picture shows.</param>
    /// <param name="image">The picture.</param>
    /// <param name="star">The number of the field star, or -1 for the centre star.</param>
    /// <returns>Its shape.</returns>
    private static Shape Measure(SyntheticFrameSource.SceneSettings scene, LumaImage image, int star = -1)
    {
        RcFieldStar s = star < 0 ? new RcFieldStar(default, 1) : scene.Rc!.FieldStars[star];
        Point2 frame = new(scene.Width, scene.Height);
        Point2 center = new Point2(scene.Width - 1, scene.Height - 1) / 2 + scene.StarOffset + s.Position * (frame.Length / 2);
        double radius = scene.OuterRadius * Math.Abs(scene.Defocus);
        double level = 12 + 170 * s.Brightness / (scene.Defocus * scene.Defocus) / 2;
        var (outer, inner, clipped) = RingAnalyzer.EdgePoints(image, center, 1.2 * radius, level, 12, new RingAnalyzerConfiguration());
        Assert.Equal((180, 180, 0), (outer.Count, inner.Count, clipped));
        Circle disk = CircleFit.Robust(outer)!.Value.Circle, shadow = CircleFit.Robust(inner)!.Value.Circle;
        Point2 stretch = default;
        foreach (Point2 p in outer)
        {
            Point2 d = p - disk.Center;
            stretch += new Point2(Math.Cos(2 * d.Angle), Math.Sin(2 * d.Angle)) * (d.Length * 2 / outer.Count);
        }
        return new Shape(shadow.Center - disk.Center, stretch);
    }

    /// <summary>Checks that two vectors agree.</summary>
    /// <param name="expected">The expected one.</param>
    /// <param name="actual">The other.</param>
    /// <param name="tolerance">How far they may be apart, pixels.</param>
    private static void Near(Point2 expected, Point2 actual, double tolerance = 0.3) =>
        Assert.True((expected - actual).Length < tolerance, $"expected {expected}, got {actual}");

    /// <summary>Coma moves the shadow the same way on both sides of focus and at any distance; astigmatism turns by 90 degrees.</summary>
    [Fact]
    public void ComaKeepsItsDirectionThroughFocusAndAstigmatismTurns()
    {
        var rc = new RcTelescope();
        Assert.True(rc.FieldStars.Count(s => rc.AstigmatismAt(s.Position).Length > 1) >= 5); // enough to see a turn
        foreach (double defocus in new[] { 1, -1, 1.2, -1.2 })
        {
            var scene = Calm(rc, defocus);
            LumaImage image = Picture(scene);
            Near(new Point2(5, -2), Measure(scene, image).Shadow);
            for (int i = 0; i < rc.FieldStars.Count; i++)
            {
                Shape star = Measure(scene, image, i);
                Near(rc.Coma, star.Shadow);
                Point2 outside = rc.AstigmatismAt(rc.FieldStars[i].Position);
                Near(outside * Math.Sign(defocus), star.Astigmatism); // opposite vectors are axes at 90 degrees
            }
        }
    }

    /// <summary>
    /// After the primary has removed the coma of a tilted secondary, the centre star looks right, but the astigmatism of the
    /// field stars is not balanced around the centre. In an aligned telescope it is.
    /// </summary>
    [Fact]
    public void TiltedSecondaryLeavesUnbalancedAstigmatismWithoutComa()
    {
        // Two stars opposite each other.
        var stars = new RcFieldStar[] { new(new(0.6, 0.35), 0.6), new(new(-0.6, -0.35), 0.6) };
        double Imbalance(RcTelescope rc)
        {
            var scene = Calm(rc with { FieldStars = stars });
            LumaImage image = Picture(scene);
            Shape center = Measure(scene, image), one = Measure(scene, image, 0), other = Measure(scene, image, 1);
            Near(default, center.Shadow);
            Near(default, center.Astigmatism);
            Near(default, one.Shadow);
            Assert.True(one.Astigmatism.Length + other.Astigmatism.Length > 2);
            return (one.Astigmatism - other.Astigmatism).Length;
        }

        Assert.InRange(Imbalance(Aligned), 0, 0.3);
        var tilt = new Point2(3, 1);
        Assert.True(Imbalance(Aligned with
        {
            Primary = Aligned.Primary with { Tilt = tilt * -1 }, Secondary = Aligned.Secondary with { Tilt = tilt },
        }) > 2);
    }

    /// <summary>The same seed gives the same pictures, also after the same turns; another seed gives others.</summary>
    [Fact]
    public void SameSeedGivesTheSamePictures()
    {
        byte[][] Pictures(ulong seed)
        {
            var source = new SyntheticFrameSource(SyntheticFrameSource.SceneSettings.DefaultRc, seed);
            var first = source.RenderFrame()!.Value.Frame.Image.Pixels.ToArray();
            source.TurnScrew(ScrewID.B, 0.25, Mirror.Primary);
            return new[] { first, source.RenderFrame()!.Value.Frame.Image.Pixels.ToArray() };
        }

        byte[][] pictures = Pictures(7);
        Assert.Equal(pictures, Pictures(7));
        Assert.NotEqual(pictures[0], Pictures(8)[0]);
        Assert.NotEqual(pictures[0], pictures[1]);
    }

    /// <summary>Every screw of either mirror changes both the coma and the astigmatism in the picture, by the response that was set.</summary>
    /// <param name="mirror">The mirror.</param>
    /// <param name="screw">The screw.</param>
    [Theory]
    [InlineData(Mirror.Primary, ScrewID.A)]
    [InlineData(Mirror.Primary, ScrewID.B)]
    [InlineData(Mirror.Primary, ScrewID.C)]
    [InlineData(Mirror.Secondary, ScrewID.A)]
    [InlineData(Mirror.Secondary, ScrewID.B)]
    [InlineData(Mirror.Secondary, ScrewID.C)]
    public void EveryScrewChangesThePicture(Mirror mirror, ScrewID screw)
    {
        // Primary screws with little effect on the centre of the astigmatism would not show; make it stronger.
        RcTelescope rc = Aligned with
        {
            Primary = Aligned.Primary with { CenterShift = 0.1, ScrewA = new(20, 0), ScrewB = new(0, 18), ScrewC = new(-15, -5) },
            Secondary = Aligned.Secondary with { ScrewA = new(0, -12), ScrewB = new(14, 14), ScrewC = new(-16, 0) },
        };
        RcMirror turned = mirror == Mirror.Primary ? rc.Primary : rc.Secondary;
        Point2 tilt = screw switch { ScrewID.A => turned.ScrewA, ScrewID.B => turned.ScrewB, _ => turned.ScrewC } * -0.25;
        var source = new SyntheticFrameSource(Calm(rc));
        source.TurnScrew(screw, -0.25, mirror);
        LumaImage image = source.RenderFrame()!.Value.Frame.Image;
        Near(tilt, Measure(source.Scene, image).Shadow);

        Shape before = Measure(Calm(rc), Picture(Calm(rc)), 1), after = Measure(source.Scene, image, 1);
        Point2 u = rc.FieldStars[1].Position, c = tilt * turned.CenterShift;
        Near(new Point2(c.X * u.X - c.Y * u.Y, c.X * u.Y + c.Y * u.X) * (-2 * rc.DesignAstigmatism), after.Astigmatism - before.Astigmatism);
        Assert.True((after.Astigmatism - before.Astigmatism).Length > 0.8);
    }

    /// <summary>
    /// Removing coma with the primary and then balancing the astigmatism with the secondary comes to rest in a few rounds; with
    /// the mirrors exchanged, the errors grow (docs/research/rc-collimation.md).
    /// </summary>
    [Fact]
    public void OnlyTheRightOrderOfStepsConverges()
    {
        // The errors left after some rounds. Param primaryForComa: which mirror removes the coma; the other balances.
        RcTelescope After(int rounds, bool primaryForComa)
        {
            var rc = new RcTelescope();
            for (int i = 0; i < rounds; i++)
            {
                rc = primaryForComa
                    ? rc with { Primary = rc.Primary with { Tilt = rc.Secondary.Tilt * -1 } }
                    : rc with { Secondary = rc.Secondary with { Tilt = rc.Primary.Tilt * -1 } };
                rc = primaryForComa
                    ? rc with { Secondary = rc.Secondary with { Tilt = rc.Primary.Tilt * (-rc.Primary.CenterShift / rc.Secondary.CenterShift) } }
                    : rc with { Primary = rc.Primary with { Tilt = rc.Secondary.Tilt * (-rc.Secondary.CenterShift / rc.Primary.CenterShift) } };
            }
            return rc;
        }

        Assert.True(After(3, true).Coma.Length < 0.05 * new RcTelescope().Coma.Length);
        Assert.True(After(3, true).AstigmatismCenter.Length < 0.01);
        Assert.True(After(3, false).Coma.Length > 10 * new RcTelescope().Coma.Length);
    }

    /// <summary>A secondary that sits off the axis moves the shadow to opposite sides inside and outside focus, unlike coma.</summary>
    [Fact]
    public void OffsetSecondaryMovesTheShadowTheOtherWayInsideFocus()
    {
        var rc = Aligned with { SecondaryOffset = new Point2(3, 4) };
        foreach (double defocus in new[] { 1, -1, 1.3 })
        {
            var scene = Calm(rc, defocus);
            Near(rc.SecondaryOffset * defocus, Measure(scene, Picture(scene)).Shadow);
        }
    }

    /// <summary>The same astigmatism over the whole field shows in the centre star too, and adds to that of the field stars.</summary>
    [Fact]
    public void ConstantAstigmatismShowsInEveryStar()
    {
        var pinched = Calm(Aligned with { ConstantAstigmatism = new Point2(0, 2) });
        LumaImage image = Picture(pinched), sound = Picture(Calm(Aligned));
        for (int i = -1; i < Aligned.FieldStars.Count; i++)
            Near(new Point2(0, 2), Measure(pinched, image, i).Astigmatism - Measure(pinched, sound, i).Astigmatism);
    }

    /// <summary>Seeing moves and deforms each star by itself, and noise changes the sky.</summary>
    [Fact]
    public void SeeingAndNoiseChangeEveryFrame()
    {
        var scene = Calm(Aligned) with { SeeingJitter = 2 };
        var source = new SyntheticFrameSource(scene);
        LumaImage one = source.RenderFrame()!.Value.Frame.Image, two = source.RenderFrame()!.Value.Frame.Image;
        Shape a = Measure(scene, one), b = Measure(scene, two), c = Measure(scene, one, 1), d = Measure(scene, two, 1);
        Assert.NotEqual(a, b);
        Assert.True(((b.Shadow - a.Shadow) - (d.Shadow - c.Shadow)).Length > 0.1);

        byte[] sky = Picture(Calm(Aligned) with { Noise = 3 }).Pixels[..960].ToArray(); // the top row has no star
        double mean = sky.Average(p => (double)p);
        Assert.InRange(Math.Sqrt(sky.Average(p => (p - mean) * (p - mean))), 2.5, 3.5);
    }

    /// <summary>
    /// The analysis of a single star measures the centre star, not one of the field stars, at the usual sizes on both sides of
    /// focus, with seeing and noise.
    /// </summary>
    /// <param name="defocus">The distance from focus; the simulated focuser makes the ring 82 pixels large.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    [InlineData(0.6)]
    [InlineData(82 / 60.0)]
    [InlineData(-82 / 60.0)]
    public async Task CentreStarIsTheOneMeasured(double defocus)
    {
        var source = new SyntheticFrameSource(SyntheticFrameSource.SceneSettings.DefaultRc with { Defocus = defocus });
        await source.ApplyAsync(CameraSettings.Default with { ExposureDuration = CameraSettings.Default.ExposureDuration * defocus * defocus });
        Point2 sum = default;
        for (int i = 0; i < 10; i++)
        {
            AnalysisResult r = RingAnalyzer.Analyze(source.RenderFrame()!.Value.Frame.Image);
            Assert.True(r.IsUsable, $"{r.Quality}");
            Near(default, r.StarOffsetFromFrameCenter!.Value, 5);
            sum += r.Coarse!.Offset / 10;
        }
        Near(new Point2(5, -2), sum, 0.5);
    }

    /// <summary>Near and in focus, and with a star that is nowhere, the picture can still be drawn.</summary>
    [Fact]
    public void OddScenesCanBeDrawn()
    {
        var scene = SyntheticFrameSource.SceneSettings.DefaultRc;
        foreach (double defocus in new[] { 0, 0.03, -0.05, double.NaN }) Assert.Equal(654, Picture(scene with { Defocus = defocus }).Height);
        LumaImage dark = Picture(scene with { StarOffset = new Point2(1e9, double.NaN) });
        Assert.True(RingAnalyzer.Analyze(dark).Quality.HasFlag(AnalysisQuality.NoStar));
        Assert.Throws<ArgumentOutOfRangeException>(() => Picture(scene with { Width = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => Picture(scene with { Width = int.MaxValue }));
    }

    /// <summary>The light of a star that is stretched to a line fades out along it, and does not end at a sharp border.</summary>
    [Fact]
    public void LongThinStarFadesOut()
    {
        var scene = Calm(Aligned with { ConstantAstigmatism = new Point2(18, 0), FieldStars = Array.Empty<RcFieldStar>() }, defocus: 1 / 3.0);
        LumaImage image = Picture(scene);
        byte[] row = image.Pixels.Skip(scene.Height / 2 * scene.Width).Take(scene.Width).ToArray();
        for (int x = scene.Width / 2 + 40; x + 1 < scene.Width; x++) // from the end of the line
        {
            int light = row[x] - 12, next = row[x + 1] - 12;
            Assert.True(next >= 0.7 * light - 1, $"from {light} to {next} at {x}");
        }
    }

    /// <summary>In focus, the light of a star is gathered on a small disk.</summary>
    [Fact]
    public void FocusedStarIsSmall()
    {
        var scene = Calm(Aligned with { FieldStars = Array.Empty<RcFieldStar>() }, defocus: 0);
        LumaImage image = Picture(scene);
        Assert.InRange(image.Pixels.Count(p => p > 100), 20, 1000);
    }
}
