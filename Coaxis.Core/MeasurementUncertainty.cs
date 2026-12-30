// Coaxis.Core/MeasurementUncertainty.cs
// Purpose:
//   How far the smoothed measurement can be from the truth in the current seeing, and when that is too far to be of use.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

namespace Coaxis.Core;

/// <summary>
/// The uncertainty of a smoothed measurement: the wobble of a single frame, as <see cref="SeeingMonitor"/> measures it on the
/// current star. The median of <see cref="MinimumSamples"/> frames is closer to the truth than that in 95 % of cases. More
/// frames do not lower it, because neighboring frames see partly the same air. In the units of the mode's error.
/// </summary>
public static class MeasurementUncertainty
{
    /// <summary>
    /// Samples that a verdict needs. The median of n frames has an error of 1.25 / sqrt(n) of one frame's per axis, and 95 % of
    /// a two-dimensional error lies within 2.45 times that: one frame's wobble, for n = 10.
    /// </summary>
    public const int MinimumSamples = 10;

    /// <summary>
    /// The error of a Coarse measurement that is the same in every frame, so that its scatter does not show it, in pixels.
    /// Rendered stars without noise are measured to 0.05 pixels or better near zero; a real sky and sensor are less even.
    /// </summary>
    internal const double CoarseFloorPixels = 0.1;

    /// <summary>The same for a Fine measurement, as an asymmetry: even rings give up to 0.012, depending on where the star falls on the pixels.</summary>
    internal const double FineFloor = 0.015;

    /// <summary>
    /// The largest uncertainty with which a small error says something about the telescope, Coarse: 2.6 % of the ring's radius.
    /// Coma that takes 20 % of the light from a star's peak, the usual limit for a good telescope, is 0.6 waves at the edge of
    /// the mirror. It shifts the shadow by 0.88 * 0.6 / N of the radius when the star is defocused by N waves (about N rings),
    /// for a shadow of 35 %. With 20 waves that is 2.6 %: with a larger uncertainty, a telescope that is visibly off passes.
    /// </summary>
    public const double CoarseLimit = 0.026;

    /// <summary>
    /// The same for Fine, as an asymmetry. There is no such calculation for it: this is the loosest limit that Collimation Buddy
    /// offered, to be checked on real stars.
    /// </summary>
    public const double FineLimit = 0.085;

    /// <summary>
    /// The same for the field stars: 0.9 % of a star's radius. Astigmatism that takes 20 % of the light from a star's peak is
    /// 0.175 waves at the edge of the mirror. It stretches the star by 0.175 / N of the radius when it is defocused by N waves,
    /// which is 0.9 % with the 20 waves of <see cref="CoarseLimit"/>.
    /// </summary>
    public const double FieldLimit = 0.009;

    /// <summary>The largest useful uncertainty.</summary>
    /// <param name="mode">The analysis mode.</param>
    /// <returns><see cref="CoarseLimit"/>, <see cref="FineLimit"/> or <see cref="FieldLimit"/>.</returns>
    public static double Limit(AnalysisMode mode) => mode switch
    {
        AnalysisMode.Coarse => CoarseLimit,
        AnalysisMode.Fine => FineLimit,
        _ => FieldLimit,
    };

    /// <summary>What <see cref="SeeingMonitor.Reading"/> compares the wobble with, so that the seeing is poor from <see cref="Limit"/> on.</summary>
    /// <param name="mode">The analysis mode.</param>
    /// <returns>The reference; positive.</returns>
    public static double SeeingReference(AnalysisMode mode) => Limit(mode) / SeeingMonitor.PoorAbove;

    /// <summary>The uncertainty of a smoothed measurement.</summary>
    /// <param name="estimate">The smoothed measurement, or null.</param>
    /// <param name="seeing">The seeing, or null.</param>
    /// <returns>The uncertainty, positive; null while the wobble of this mode's measurement is not known.</returns>
    public static double? Of(RollingEstimator.Estimate? estimate, SeeingReading? seeing)
    {
        if (estimate is not { SampleCount: > 0 } e || seeing?.Wobble is not { } wobble || seeing.Mode != e.Mode) return null;
        double floor = e.Mode == AnalysisMode.Coarse ? CoarseFloorPixels / e.Radius : FineFloor;
        double uncertainty = Math.Max(wobble, floor) * Math.Max(1, Math.Sqrt((double)MinimumSamples / e.SampleCount));
        return double.IsFinite(uncertainty) && uncertainty > 0 ? uncertainty : null;
    }
}
