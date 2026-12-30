// Coaxis.Core/FieldRenderer.cs
// Purpose:
//   Draws several defocused stars, each with its own coma and astigmatism, in one picture; used by the simulated RC telescope.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using System.Buffers;

namespace Coaxis.Core;

/// <summary>Draws a field of defocused stars.</summary>
internal static class FieldRenderer
{
    /// <summary>The smallest half-axis of a shadow, pixels, so that a star in focus can be drawn.</summary>
    private const double SmallestShadow = 0.01;

    /// <summary>A star to draw. All lengths are pixels.</summary>
    /// <param name="Center">The middle of its disk.</param>
    /// <param name="Radius">The disk's radius without astigmatism; negative inside focus.</param>
    /// <param name="ShadowRatio">The shadow's radius as a fraction of the disk's.</param>
    /// <param name="ShadowOffset">The shadow's place relative to the middle.</param>
    /// <param name="Astigmatism">The astigmatism vector; see <see cref="RcTelescope"/>.</param>
    /// <param name="Light">The brightness that a disk with a radius of <paramref name="FullRadius"/> has, levels.</param>
    /// <param name="FullRadius">See <paramref name="Light"/>. The same light on a smaller disk is brighter.</param>
    /// <param name="SmallestRadius">The seeing keeps every half-axis of the disk at least this long.</param>
    internal readonly record struct Star(Point2 Center, double Radius, double ShadowRatio, Point2 ShadowOffset, Point2 Astigmatism,
        double Light, double FullRadius, double SmallestRadius);

    /// <summary>Draws the stars on a dark sky. Where disks overlap, their light adds up.</summary>
    /// <param name="width">The picture's width; must be positive.</param>
    /// <param name="height">The picture's height; must be positive.</param>
    /// <param name="stars">The stars; those outside the picture are left out.</param>
    /// <param name="background">The sky's level, 8-bit levels.</param>
    /// <param name="edgeWidth">Edge softness (logistic scale), pixels.</param>
    /// <param name="noise">Gaussian read noise sigma, levels.</param>
    /// <param name="seed">The seed of the noise.</param>
    /// <returns>The picture.</returns>
    /// <exception cref="ArgumentOutOfRangeException">When the width or height is not positive or the pixel count does not fit an int.</exception>
    public static LumaImage Render(int width, int height, IEnumerable<Star> stars, double background, double edgeWidth, double noise, ulong seed)
    {
        byte[] pixels = StarRenderer.Allocate(width, height);
        double[] light = ArrayPool<double>.Shared.Rent(pixels.Length); // large, and needed for every frame
        Array.Clear(light, 0, pixels.Length);
        foreach (Star star in stars) AddLight(light, width, height, star, edgeWidth);
        var rng = new SplitMix64(seed);
        for (int i = 0; i < pixels.Length; i++) pixels[i] = StarRenderer.Clamp8(background + light[i] + noise * rng.NextGaussian());
        ArrayPool<double>.Shared.Return(light);
        return new LumaImage(width, height, pixels);
    }

    /// <summary>Adds a star's light to the picture.</summary>
    /// <param name="light">The light of each pixel, levels.</param>
    /// <param name="width">The picture's width.</param>
    /// <param name="height">The picture's height.</param>
    /// <param name="star">The star.</param>
    /// <param name="edgeWidth">Edge softness, pixels.</param>
    private static void AddLight(double[] light, int width, int height, Star star, double edgeWidth)
    {
        // Astigmatism adds the same length along its axis on both sides of focus. The radius changes sign, so the axis along
        // which the disk is longer turns by 90 degrees.
        double amount = star.Astigmatism.Length, angle = star.Astigmatism.Angle / 2;
        double along = Math.Abs(star.Radius + amount), across = Math.Abs(star.Radius - amount);
        var disk = new Ellipse(star.Center, angle, Math.Max(along, star.SmallestRadius), Math.Max(across, star.SmallestRadius));
        var shadow = new Ellipse(star.Center + star.ShadowOffset, angle,
            Math.Max(along * star.ShadowRatio, SmallestShadow), Math.Max(across * star.ShadowRatio, SmallestShadow));
        double brightness = star.Light * star.FullRadius * star.FullRadius / (disk.Along * disk.Across);

        double reach = disk.Reach(12 * edgeWidth) + 2;
        double left = Math.Max(0, Math.Floor(star.Center.X - reach)), right = Math.Min(width - 1, Math.Ceiling(star.Center.X + reach));
        double top = Math.Max(0, Math.Floor(star.Center.Y - reach)), bottom = Math.Min(height - 1, Math.Ceiling(star.Center.Y + reach));
        if (!(left <= right && top <= bottom)) return; // outside the picture, or not a number
        for (int y = (int)top; y <= (int)bottom; y++)
        {
            for (int x = (int)left; x <= (int)right; x++)
            {
                var p = new Point2(x, y);
                light[y * width + x] += brightness * StarRenderer.Logistic(-disk.Outside(p) / edgeWidth) * StarRenderer.Logistic(shadow.Outside(p) / edgeWidth);
            }
        }
    }

    /// <summary>An ellipse.</summary>
    /// <param name="Center">Its middle.</param>
    /// <param name="Angle">The direction of its first axis, radians.</param>
    /// <param name="Along">The half-axis in that direction, pixels; positive.</param>
    /// <param name="Across">The other half-axis, pixels; positive.</param>
    private readonly record struct Ellipse(Point2 Center, double Angle, double Along, double Across)
    {
        /// <summary>The cosine of <see cref="Angle"/>.</summary>
        private readonly double cos = Math.Cos(Angle);

        /// <summary>The sine of <see cref="Angle"/>.</summary>
        private readonly double sin = Math.Sin(Angle);

        /// <summary>The mean half-axis, pixels.</summary>
        private readonly double size = Math.Sqrt(Along * Across);

        /// <summary>About how far a point lies outside the edge; exact for a circle.</summary>
        /// <param name="p">The point.</param>
        /// <returns>The distance, pixels; negative inside.</returns>
        public double Outside(Point2 p)
        {
            Point2 d = p - Center;
            double u = (d.X * cos + d.Y * sin) / Along, v = (d.Y * cos - d.X * sin) / Across;
            return (Math.Sqrt(u * u + v * v) - 1) * size;
        }

        /// <summary>How far from the middle <see cref="Outside"/> can still be a given distance.</summary>
        /// <param name="outside">The distance, pixels.</param>
        /// <returns>The length, pixels: more than the distance beyond the long axis, because the edge is softer there.</returns>
        public double Reach(double outside) => Math.Max(Along, Across) * (1 + outside / size);
    }
}
