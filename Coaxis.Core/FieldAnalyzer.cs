// Coaxis.Core/FieldAnalyzer.cs
// Purpose:
//   Finds the stars in a picture of the whole sensor and measures the astigmatism of each from the shape of its rim.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

namespace Coaxis.Core;

/// <summary>Measures the astigmatism of defocused stars over the whole field.</summary>
public static class FieldAnalyzer
{
    /// <summary>The longer side of the picture in which the stars are looked for, pixels, at most.</summary>
    private const int SearchSide = 1000;

    /// <summary>The smallest star that is looked at, as a radius in that picture. Smaller ones are too close to focus or are not stars.</summary>
    private const double SmallestRadius = 12;

    /// <summary>Stars that are measured, at most, so that a crowded field does not take longer.</summary>
    private const int MostMeasured = 60;

    /// <summary>The radius to which a star is scaled down before it is measured, pixels. Averaging pixels takes the noise away.</summary>
    private const double MeasuredRadius = 60;

    /// <summary>The least brightness of a ring above the sky, 8-bit levels.</summary>
    private const double LeastLevel = 12;

    /// <summary>A star below this brightness whose shape cannot be told is lost in the noise, 8-bit levels.</summary>
    private const double NoisyLevel = 30;

    /// <summary>The value from which a pixel counts as saturated.</summary>
    private const byte SaturationLevel = 250;

    /// <summary>The share of a star's pixels that may be saturated.</summary>
    private const double MostSaturated = 0.02;

    /// <summary>The share of a star's light found outside its rim from which on another star touches it.</summary>
    private const double MostOutside = 0.03;

    /// <summary>The share of the rays that must agree on the rim.</summary>
    private const double LeastAgreement = 0.75;

    /// <summary>How far the rim may be from an ellipse, RMS, as a share of its radius.</summary>
    private const double MostMisfit = 0.04;

    /// <summary>How far a star's size, or its shadow's, may be from the middle one of the field, as a share. All stars are equally far from focus.</summary>
    private const double MostDifference = 0.25;

    /// <summary>How the edges are looked for.</summary>
    private static readonly RingAnalyzerConfiguration Rays = new();

    /// <summary>Measures the stars in a picture.</summary>
    /// <param name="picture">The whole sensor.</param>
    /// <returns>The stars.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="picture"/> is null.</exception>
    public static FieldReading Analyze(LumaImage picture)
    {
        ArgumentNullException.ThrowIfNull(picture);
        int scale = Math.Max(1, (int)Math.Ceiling(Math.Max(picture.Width, picture.Height) / (double)SearchSide));
        if (Math.Min(picture.Width, picture.Height) / scale < 2 * SmallestRadius) return new FieldReading(picture.Width, picture.Height, Array.Empty<FieldStar>());
        LumaImage small = WithoutSky(picture.Downscaled(scale), out double noise);
        var sky = new bool[small.Pixels.Length];
        double threshold = Math.Max(LeastLevel / 2, 5 * noise);
        for (int i = 0; i < sky.Length; i++) sky[i] = small.Pixels[i] <= threshold;

        var found = RingAnalyzer.Components(small, threshold)
            .Where(c => c.Pixels.Count >= SmallestRadius * SmallestRadius) // cheap, before the hole is filled
            .Select(c => (Component: c, Filled: RingAnalyzer.FilledRegion(c, small.Width)))
            .Where(c => c.Filled.Area >= Math.PI * SmallestRadius * SmallestRadius)
            .OrderByDescending(c => c.Component.Pixels.Count)
            .Take(MostMeasured)
            .ToArray();
        var measured = new Measured[found.Length];
        Parallel.For(0, found.Length, i => measured[i] = Measure(picture, scale, small.Width, sky, found[i].Component, found[i].Filled));

        Measured[] good = measured.Where(m => m.Star.Problem == FieldStarProblem.None).ToArray();
        double radius = good.Length == 0 ? 0 : Stats.Median(good.Select(m => m.Star.Radius).ToArray());
        double shadow = good.Length == 0 ? 0 : Stats.Median(good.Select(m => m.Shadow).ToArray());
        return new FieldReading(picture.Width, picture.Height, measured.Select(m =>
            m.Star.Problem == FieldStarProblem.None && (IsOther(m.Star.Radius, radius) || IsOther(m.Shadow, shadow))
                ? m.Star with { Problem = FieldStarProblem.Overlapping } : m.Star).ToArray());

        // Whether a size is not that of the other stars. Param size: the size. Param usual: the middle one. Returns: true when it differs.
        static bool IsOther(double size, double usual) => Math.Abs(size - usual) > MostDifference * usual;
    }

    /// <summary>A star, and what is needed to compare it with the others.</summary>
    /// <param name="Star">The star.</param>
    /// <param name="Shadow">The radius of its shadow, pixels.</param>
    private readonly record struct Measured(FieldStar Star, double Shadow);

    /// <summary>
    /// Takes the sky away. It can be brighter on one side of a wide field, so it is found as the median in each of 4 by 3
    /// tiles, which are much larger than a star, and evened out between their middles.
    /// </summary>
    /// <param name="image">The picture.</param>
    /// <param name="noise">The noise that is left in the sky, levels.</param>
    /// <returns>The picture with a sky of 0.</returns>
    private static LumaImage WithoutSky(LumaImage image, out double noise)
    {
        const int across = 4, down = 3;
        int w = image.Width, h = image.Height;
        var tiles = new double[down, across];
        for (int ty = 0; ty < down; ty++)
        {
            for (int tx = 0; tx < across; tx++)
            {
                var levels = new int[256];
                int count = 0;
                for (int y = h * ty / down; y < h * (ty + 1) / down; y++)
                    for (int x = w * tx / across; x < w * (tx + 1) / across; x++, count++) levels[image[x, y]]++;
                tiles[ty, tx] = RingAnalyzer.Percentile(levels, count, 0.5);
            }
        }
        var pixels = new byte[w * h];
        var below = new int[256]; // the stars are all above the sky, so the noise shows below it
        int belowCount = 0;
        for (int y = 0; y < h; y++)
        {
            (int top, double fy) = Between((y + 0.5) / h * down - 0.5, down);
            for (int x = 0; x < w; x++)
            {
                (int left, double fx) = Between((x + 0.5) / w * across - 0.5, across);
                double sky = (tiles[top, left] * (1 - fx) + tiles[top, left + 1] * fx) * (1 - fy)
                    + (tiles[top + 1, left] * (1 - fx) + tiles[top + 1, left + 1] * fx) * fy;
                double above = image[x, y] - sky;
                pixels[y * w + x] = StarRenderer.Clamp8(above);
                if (above > 0) continue;
                below[(int)Math.Min(255, Math.Round(-above))]++;
                belowCount++;
            }
        }
        noise = 1.4826 * RingAnalyzer.Percentile(below, Math.Max(1, belowCount), 0.5);
        return new LumaImage(w, h, pixels);

        // The tiles on both sides of a place. Param at: the place, in tiles. Param count: how many there are.
        // Returns: the first tile, and the share of the second, 0 to 1.
        static (int First, double Share) Between(double at, int count)
        {
            double inside = Math.Clamp(at, 0, count - 1);
            int first = Math.Min((int)inside, count - 2);
            return (first, inside - first);
        }
    }

    /// <summary>Measures a star.</summary>
    /// <param name="picture">The whole sensor.</param>
    /// <param name="scale">How much smaller the picture is in which the star was found.</param>
    /// <param name="smallWidth">The width of that picture.</param>
    /// <param name="sky">Which of its pixels show only sky.</param>
    /// <param name="component">The star's pixels there.</param>
    /// <param name="filled">The same with the shadow filled in.</param>
    /// <returns>The star, with what is wrong with it.</returns>
    private static Measured Measure(LumaImage picture, int scale, int smallWidth, bool[] sky, RingAnalyzer.Component component, (int Area, Point2 Centroid) filled)
    {
        Point2 toPicture = new((scale - 1) / 2.0, (scale - 1) / 2.0);
        Point2 center = filled.Centroid * scale + toPicture;
        double radius = Math.Sqrt(filled.Area / Math.PI) * scale;

        // The star and some sky around it, scaled down.
        int factor = Math.Max(1, (int)(radius / MeasuredRadius)), reach = (int)Math.Ceiling(1.5 * radius);
        int left = Math.Max(0, (int)center.X - reach), top = Math.Max(0, (int)center.Y - reach);
        int width = (Math.Min(picture.Width, (int)center.X + reach + 1) - left) / factor, height = (Math.Min(picture.Height, (int)center.Y + reach + 1) - top) / factor;
        var pixels = new byte[width * height];
        int[] around = new int[256], inside = new int[256];
        int aroundCount = 0, insideCount = 0, saturated = 0, starPixels = 0;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int sum = 0, clipped = 0;
                for (int dy = 0; dy < factor; dy++)
                {
                    int row = (top + y * factor + dy) * picture.Width + left + x * factor;
                    for (int dx = 0; dx < factor; dx++)
                    {
                        byte value = picture.Pixels[row + dx];
                        sum += value;
                        if (value >= SaturationLevel) clipped++;
                    }
                }
                byte mean = (byte)Math.Round((double)sum / (factor * factor));
                pixels[y * width + x] = mean;
                int px = left + x * factor + factor / 2, py = top + y * factor + factor / 2;
                double distance = (new Point2(px, py) - center).Length;
                if (distance <= radius)
                {
                    inside[mean]++;
                    insideCount++;
                    saturated += clipped;
                    starPixels += factor * factor;
                }
                else if (distance > 1.2 * radius && sky[Math.Min(py / scale, sky.Length / smallWidth - 1) * smallWidth + Math.Min(px / scale, smallWidth - 1)])
                {
                    around[mean]++;
                    aroundCount++;
                }
            }
        }
        bool isClipped = saturated > MostSaturated * starPixels;
        double background = aroundCount == 0 ? 0 : RingAnalyzer.Percentile(around, aroundCount, 0.5);
        double level = isClipped ? 255 : RingAnalyzer.Percentile(inside, insideCount, 0.6) - background;
        if (component.TouchesEdge) return Left(FieldStarProblem.CutOff);
        if (isClipped) return Left(FieldStarProblem.Saturated);
        if (aroundCount == 0) return Left(FieldStarProblem.Overlapping);
        if (level < LeastLevel) return Left(FieldStarProblem.Faint);

        var star = new LumaImage(width, height, pixels);
        var corner = new Point2(left, top) + new Point2((factor - 1) / 2.0, (factor - 1) / 2.0);
        Point2 from = (center - corner) / factor;
        var (outer, _, _) = RingAnalyzer.EdgePoints(star, from, 1.35 * radius / factor, background + level / 2, background, Rays);
        if (EllipseFit.Robust(outer) is not { } rim || rim.InlierCount < LeastAgreement * Rays.RayCount || rim.RmsResidual > MostMisfit * rim.Radius)
            return Left(Unclear());
        var (_, inner, _) = RingAnalyzer.EdgePoints(star, rim.Center, 1.35 * radius / factor, background + level / 2, background, Rays);
        if (CircleFit.Robust(inner) is not { } shadow || shadow.InlierCount < LeastAgreement * Rays.RayCount) return Left(Unclear());

        center = rim.Center * factor + corner;
        radius = rim.Radius * factor;
        Point2 stretch = rim.Stretch * factor;
        double longest = radius + stretch.Length;
        if (center.X < longest || center.Y < longest || picture.Width - 1 - center.X < longest || picture.Height - 1 - center.Y < longest)
            return Left(FieldStarProblem.CutOff);
        // Another star that touches this one was found as part of it. The rim itself is a little soft.
        double limit = 1.2 * longest + 6 * scale;
        int beyond = component.Pixels.Count(i => (new Point2(i % smallWidth, i / smallWidth) * scale + toPicture - center).Length > limit);
        if (beyond > MostOutside * component.Pixels.Count) return Left(FieldStarProblem.Overlapping);
        return new Measured(new FieldStar(center, radius, stretch, level, FieldStarProblem.None), shadow.Circle.Radius * factor);

        // Why the shape cannot be told. Returns: the most likely reason.
        FieldStarProblem Unclear() => level < NoisyLevel ? FieldStarProblem.Faint : FieldStarProblem.Overlapping;

        // A star that cannot be used. Param problem: why. Returns: the star, without a measurement.
        Measured Left(FieldStarProblem problem) => new(new FieldStar(center, radius, default, level, problem), 0);
    }
}
