// Coaxis.Core/EllipseFit.cs
// Purpose:
//   Fits an ellipse that is nearly a circle to points on the rim of a star, with outlier rejection.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

namespace Coaxis.Core;

/// <summary>A fitted ellipse.</summary>
/// <param name="Center">Its middle.</param>
/// <param name="Radius">The mean of its half-axes.</param>
/// <param name="Stretch">
/// How far it differs from a circle, as a vector: the length is half the difference between the half-axes, and the angle twice
/// that of the long axis, so that opposite vectors are axes at 90 degrees.
/// </param>
/// <param name="RmsResidual">RMS distance of the points used, along the ray from the middle.</param>
/// <param name="InlierCount">Number of points used.</param>
public readonly record struct EllipseFitResult(Point2 Center, double Radius, Point2 Stretch, double RmsResidual, int InlierCount);

/// <summary>Ellipse fitting.</summary>
public static class EllipseFit
{
    /// <summary>Unknowns: the middle, the radius and the stretch.</summary>
    private const int Unknowns = 5;

    /// <summary>Fits an ellipse. Points that lie far from the others' ellipse are left out.</summary>
    /// <param name="points">The points, in all directions from the middle.</param>
    /// <param name="rejectSigma">Points further than this many robust sigmas from the ellipse are left out.</param>
    /// <returns>The fit; null when the points do not lie around a middle.</returns>
    public static EllipseFitResult? Robust(IReadOnlyList<Point2> points, double rejectSigma = 3)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (points.Count < 2 * Unknowns || CircleFit.Robust(points, rejectSigma) is not { Circle: var circle }) return null;
        Point2 center = circle.Center, stretch = default;
        double radius = circle.Radius;
        var residuals = new double[points.Count];
        for (int step = 0; ; step++)
        {
            for (int i = 0; i < residuals.Length; i++)
            {
                Point2 d = points[i] - center;
                residuals[i] = d.Length - RadiusAt(d.Angle);
            }
            double middle = Stats.Median(residuals), limit = rejectSigma * Math.Max(1.4826 * Stats.Mad(residuals, middle), 0.05);
            int[] used = Enumerable.Range(0, residuals.Length).Where(i => Math.Abs(residuals[i] - middle) <= limit).ToArray();
            if (step == 8)
                return new EllipseFitResult(center, radius, stretch, Math.Sqrt(used.Sum(i => residuals[i] * residuals[i]) / used.Length), used.Length);

            // Near a circle, each unknown changes the distance from the middle by one of these waves around it.
            double[][] normal = Enumerable.Range(0, Unknowns).Select(_ => new double[Unknowns]).ToArray();
            var right = new double[Unknowns];
            foreach (int i in used)
            {
                double angle = (points[i] - center).Angle;
                double[] waves = { Math.Cos(angle), Math.Sin(angle), 1, Math.Cos(2 * angle), Math.Sin(2 * angle) };
                for (int a = 0; a < Unknowns; a++)
                {
                    right[a] += waves[a] * residuals[i];
                    for (int b = 0; b < Unknowns; b++) normal[a][b] += waves[a] * waves[b];
                }
            }
            if (CircleFit.Solve(normal, right) is not { } change) return null;
            center += new Point2(change[0], change[1]);
            radius += change[2];
            stretch += new Point2(change[3], change[4]);
            if (!(radius > 0 && stretch.Length < radius) || !double.IsFinite(center.X + center.Y)) return null;
        }

        // The ellipse's distance from its middle. Param angle: the direction, radians. Returns: the distance.
        double RadiusAt(double angle)
        {
            double along = radius + stretch.Length, across = radius - stretch.Length, from = angle - stretch.Angle / 2;
            double u = Math.Cos(from) / along, v = Math.Sin(from) / across;
            return 1 / Math.Sqrt(u * u + v * v);
        }
    }
}
