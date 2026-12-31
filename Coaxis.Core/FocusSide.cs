// Coaxis.Core/FocusSide.cs
// Purpose:
//   The side of focus that the star is on, and whether it is defocused by the right amount to be measured.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using System.Text.Json.Serialization;

namespace Coaxis.Core;

/// <summary>A side of focus. JSON is <c>"inside"</c> or <c>"outside"</c>.</summary>
[JsonConverter(typeof(RawValueEnumConverter<FocusSide>))]
public enum FocusSide
{
    /// <summary>The camera is nearer to the telescope than the sharp star: the focuser is too far in.</summary>
    Inside,

    /// <summary>The camera is beyond the sharp star: the focuser is too far out.</summary>
    Outside,
}

/// <summary>What must be known or changed about the focus before the star can guide the user.</summary>
public enum FocusNeed
{
    /// <summary>Nothing.</summary>
    None,

    /// <summary>The star is too close to focus.</summary>
    TooClose,

    /// <summary>The star is too far from focus.</summary>
    TooFar,

    /// <summary>The app must learn on which side of focus the star is.</summary>
    Side,
}

/// <summary>The size of the star in the picture.</summary>
/// <param name="Radius">The star's outer radius, pixels.</param>
/// <param name="ShorterSide">The shorter side of the picture, pixels.</param>
public readonly record struct StarSize(double Radius, double ShorterSide);

/// <summary>
/// Decides from the size of a defocused star whether it can be measured. Takes the median of a few frames and changes its
/// mind only clearly beyond a limit, so that a star of about that size does not make the answer flicker.
/// </summary>
public sealed class DefocusMonitor
{
    /// <summary>
    /// The smallest radius that is measured, pixels. The shadow's edge is found to a few tenths of a pixel, and 1.5 % of
    /// this radius, a well collimated telescope, is 0.3 pixels.
    /// </summary>
    public const double SmallestRadius = 20;

    /// <summary>
    /// The largest radius that is measured, as a share of the shorter side of the picture. The analysis needs 1.1 radii
    /// around the star, so at 0.45 even a star in the exact middle would touch the edge.
    /// </summary>
    public const double LargestShare = 0.4;

    /// <summary>The radius to aim for, as a share of the shorter side: a ring a quarter of the picture high.</summary>
    public const double WantedShare = 0.125;

    /// <summary>The same for an RC: smaller, so that the stars around the one in the middle do not touch each other or the edge.</summary>
    public const double WantedFieldShare = 0.1;

    /// <summary>How far beyond a limit, as a share of it, the star must be before it counts as good again.</summary>
    private const double Margin = 0.1;

    /// <summary>Sizes that the median is taken of.</summary>
    private const int Window = 5;

    /// <summary>Sizes needed for an answer.</summary>
    private const int Enough = 3;

    /// <summary>The newest sizes, oldest first.</summary>
    private readonly List<StarSize> sizes = new();

    /// <summary><see cref="FocusNeed.TooClose"/>, <see cref="FocusNeed.TooFar"/> or <see cref="FocusNeed.None"/>, or null while unknown.</summary>
    public FocusNeed? Need { get; private set; }

    /// <summary>The radius to aim for in a picture.</summary>
    /// <param name="shorterSide">The picture's shorter side, pixels.</param>
    /// <param name="usesField">Whether the stars of the whole field are measured too, as with an RC.</param>
    /// <returns>The radius, pixels; well above <see cref="SmallestRadius"/> also in a small picture.</returns>
    public static double WantedRadius(double shorterSide, bool usesField = false) =>
        Math.Max((usesField ? WantedFieldShare : WantedShare) * shorterSide, 1.5 * SmallestRadius);

    /// <summary>The star's size in a frame.</summary>
    /// <param name="result">The analysis of the frame.</param>
    /// <returns>The size, or null without a star.</returns>
    public static StarSize? SizeOf(AnalysisResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result is { StarRadius: { } radius } && !result.Quality.HasFlag(AnalysisQuality.NoStar) && double.IsFinite(radius)
            ? new StarSize(radius, Math.Min(result.ImageWidth, result.ImageHeight)) : null;
    }

    /// <summary>Follows the star. A frame without one changes nothing.</summary>
    /// <param name="result">The analysis of the newest frame.</param>
    public void Add(AnalysisResult result)
    {
        if (SizeOf(result) is not { } size) return;
        sizes.Add(size);
        if (sizes.Count > Window) sizes.RemoveAt(0);
        if (sizes.Count < Enough) return;
        double radius = Stats.Median(sizes.Select(s => s.Radius).ToArray()), largest = LargestShare * size.ShorterSide;
        double close = Need == FocusNeed.TooClose ? SmallestRadius * (1 + Margin) : SmallestRadius;
        double far = Need == FocusNeed.TooFar ? largest * (1 - Margin) : largest;
        Need = radius < close ? FocusNeed.TooClose : radius > far ? FocusNeed.TooFar : FocusNeed.None;
    }

    /// <summary>Forgets the star.</summary>
    public void Reset()
    {
        sizes.Clear();
        Need = null;
    }
}
