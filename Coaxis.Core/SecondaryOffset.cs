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
/// <param name="ShadowShare">The shadow's radius, as a share of the ring's; 0 when it is not known.</param>
public readonly record struct SideReading(Point2 Shadow, double Radius, double Uncertainty, double ShadowShare = 0);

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
    /// <summary>
    /// The difference of the shadow's size between the two sides from which on the distance between the mirrors is doubted. A wrong distance gives
    /// spherical aberration. With W waves of it at the edge of the mirror, a star that is defocused by N waves has a shadow that is
    /// 2 W (1 - e²) / N larger on one side and as much smaller on the other, for a shadow of the share e. One wave takes 20 % of the light from a
    /// star's peak. With the 20 waves of <see cref="MeasurementUncertainty.CoarseLimit"/> and a shadow of 45 % the difference is then 16 %.
    /// </summary>
    internal const double SpacingLimit = 0.16;

    /// <summary>How much larger the shadow is outside focus than inside, as a share of its size; null when it was not measured.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? ShadowGrowth { get; init; }

    /// <summary>Whether the distance between the mirrors may be wrong. No screw that the app guides can change it.</summary>
    [JsonIgnore]
    public bool IsSpacingDoubtful => Math.Abs(ShadowGrowth ?? 0) > SpacingLimit;

    /// <summary>Compares the two sides of focus. No screw may have been turned, nor the zoom changed, in between.</summary>
    /// <param name="inside">The star inside focus.</param>
    /// <param name="outside">The star outside focus.</param>
    /// <returns>The secondary's part.</returns>
    public static SecondaryOffset Between(SideReading inside, SideReading outside)
    {
        double sum = inside.Radius + outside.Radius;
        double a = inside.Uncertainty * inside.Radius, b = outside.Uncertainty * outside.Radius;
        return new SecondaryOffset((outside.Shadow - inside.Shadow) / sum, Math.Sqrt(a * a + b * b) / sum)
        {
            ShadowGrowth = inside.ShadowShare > 0 && outside.ShadowShare > 0
                ? 2 * (outside.ShadowShare - inside.ShadowShare) / (outside.ShadowShare + inside.ShadowShare) : null,
        };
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
