// Coaxis.Core/SecondaryOffset.cs
// Purpose:
//   Tells coma from a secondary that sits off the axis, by comparing the star on both sides of focus.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using System.Text.Json.Serialization;

namespace Coaxis.Core;

/// <summary>The smoothed star on one side of focus.</summary>
/// <param name="Shadow">The shadow's offset, pixels.</param>
/// <param name="Radius">The ring's radius, pixels.</param>
/// <param name="Uncertainty">The uncertainty of the offset, as a share of the radius.</param>
public readonly record struct SideReading(Point2 Shadow, double Radius, double Uncertainty);

/// <summary>
/// The part of the shadow's offset that is not coma, because the secondary sits off the axis. Coma moves the shadow by the
/// same number of pixels in the same direction on both sides of focus. A secondary off the axis moves it in proportion to the
/// ring's radius, and to the opposite side inside focus. So two pictures, one from each side, tell them apart, also when the
/// two rings differ in size. No screw changes this part, so it is measured once.
/// </summary>
/// <param name="Shift">The movement of the shadow outside focus, as a share of the ring's radius; the opposite inside focus.</param>
/// <param name="Uncertainty">How far <paramref name="Shift"/> can be from the truth, in the same units.</param>
public sealed record SecondaryOffset([property: JsonRequired] Point2 Shift, [property: JsonRequired] double Uncertainty)
{
    /// <summary>Compares the two sides of focus. No screw may have been turned, nor the zoom changed, in between.</summary>
    /// <param name="inside">The star inside focus.</param>
    /// <param name="outside">The star outside focus.</param>
    /// <returns>The secondary's part.</returns>
    public static SecondaryOffset Between(SideReading inside, SideReading outside)
    {
        double sum = inside.Radius + outside.Radius;
        double a = inside.Uncertainty * inside.Radius, b = outside.Uncertainty * outside.Radius;
        return new SecondaryOffset((outside.Shadow - inside.Shadow) / sum, Math.Sqrt(a * a + b * b) / sum);
    }

    /// <summary>Leaves only the coma in a Coarse measurement.</summary>
    /// <param name="estimate">The smoothed shadow offset.</param>
    /// <param name="side">The side of focus that it was measured on.</param>
    /// <returns>The coma: how far it moves the shadow.</returns>
    public RollingEstimator.Estimate ComaOf(RollingEstimator.Estimate estimate, FocusSide side)
    {
        ArgumentNullException.ThrowIfNull(estimate);
        Point2 coma = estimate.Vector - Shift * (side == FocusSide.Outside ? estimate.Radius : -estimate.Radius);
        return estimate with { Vector = coma, Error = coma.Length / estimate.Radius };
    }

    /// <summary>The uncertainty of the coma. The two parts are independent, so their squares add.</summary>
    /// <param name="uncertainty">The uncertainty of the shadow's offset.</param>
    /// <returns>The uncertainty, as a share of the radius.</returns>
    public double UncertaintyOfComa(double uncertainty) => Math.Sqrt(uncertainty * uncertainty + Uncertainty * Uncertainty);
}
