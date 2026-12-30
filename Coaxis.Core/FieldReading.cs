// Coaxis.Core/FieldReading.cs
// Purpose:
//   The stars measured in a picture of the whole sensor, and whether they are enough to judge the astigmatism over the field.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

namespace Coaxis.Core;

/// <summary>Why a star of the field is left out.</summary>
public enum FieldStarProblem
{
    /// <summary>It is not left out.</summary>
    None,

    /// <summary>It lies partly outside the picture.</summary>
    CutOff,

    /// <summary>Too many of its pixels are saturated.</summary>
    Saturated,

    /// <summary>It is too faint.</summary>
    Faint,

    /// <summary>Another star overlaps it, or its shape cannot be told for another reason.</summary>
    Overlapping,
}

/// <summary>A star in a picture of the whole sensor.</summary>
/// <param name="Center">Its middle, pixels.</param>
/// <param name="Radius">Its mean radius, pixels.</param>
/// <param name="Stretch">
/// How far the picture shows it stretched along one axis and pressed in across it, pixels. The angle of the vector is twice that
/// of the long axis. Zero for a star that is left out.
/// </param>
/// <param name="Level">The brightness of its ring above the sky, 8-bit levels; 255 when it is saturated.</param>
/// <param name="Problem">Why it is left out.</param>
public readonly record struct FieldStar(Point2 Center, double Radius, Point2 Stretch, double Level, FieldStarProblem Problem)
{
    /// <summary>The astigmatism, whose axis is the long axis of the star outside focus: inside focus the star is stretched across it.</summary>
    /// <param name="side">The side of focus that the picture was taken on.</param>
    /// <returns>The vector, pixels, with twice the angle of the axis.</returns>
    public Point2 Astigmatism(FocusSide side) => side == FocusSide.Outside ? Stretch : Stretch * -1;
}

/// <summary>Whether the field stars are enough.</summary>
public enum FieldVerdict
{
    /// <summary>They are.</summary>
    Usable,

    /// <summary>There are fewer than <see cref="FieldReading.FewestStars"/>.</summary>
    TooFew,

    /// <summary>Half of the field or more has none.</summary>
    OneSided,
}

/// <summary>
/// The stars of a picture. The astigmatism of an RC follows <c>D q² - 2 D c q + K</c> over the field (docs/rc-simulator.md): three
/// unknown vectors. So three field stars would always seem to fit. A fourth can contradict them, and only a fifth shows
/// which one is wrong; so five are the least. The stars must surround the centre, because the point of balance is
/// found by comparing opposite sides. For five stars on a ring, the error of the term with <c>c</c> is 1.5 times that of evenly spread ones when half
/// of the ring is empty, and grows quickly from there: 2.3 times with a gap of 210 degrees, and 3.7 times with 240.
/// </summary>
public sealed class FieldReading
{
    /// <summary>The fewest field stars that are accepted, without the centre star.</summary>
    public const int FewestStars = 5;

    /// <summary>The number of field stars that are used, if there are enough.</summary>
    public const int WantedStars = 8;

    /// <summary>The gap between neighbouring field stars, as seen from the centre, from which on they are on one side, degrees.</summary>
    public const double LargestGap = 180;

    /// <summary>A star at least this far out is a field star, in half-diagonals. The astigmatism grows with the distance, so nearer ones say little.</summary>
    public const double NearestPlace = 0.3;

    /// <summary>The distance wanted, in half-diagonals: the middle of 70 to 80 %.</summary>
    private const double WantedPlace = 0.75;

    /// <summary>A star at most this far from the middle is the centre star, in half-diagonals.</summary>
    private const double CenterPlace = 0.2;

    /// <summary>Judges the stars of a picture.</summary>
    /// <param name="width">The picture's width, pixels.</param>
    /// <param name="height">The picture's height, pixels.</param>
    /// <param name="all">All stars found, also those left out.</param>
    public FieldReading(int width, int height, IReadOnlyList<FieldStar> all)
    {
        ArgumentNullException.ThrowIfNull(all);
        Width = width;
        Height = height;
        All = all;
        FieldStar[] good = all.Where(s => s.Problem == FieldStarProblem.None).ToArray();
        FieldStar[] middle = good.Where(s => PlaceOf(s).Length <= CenterPlace).OrderBy(s => PlaceOf(s).Length).ToArray();
        CenterStar = middle.Length > 0 ? middle[0] : null;

        // The best star of each eighth of the ring comes first, so that they surround the centre. The others fill up the number.
        FieldStar[] ring = good.Where(IsFieldStar).OrderBy(s => Math.Abs(PlaceOf(s).Length - WantedPlace)).ToArray();
        FieldStar[] spread = ring.DistinctBy(s => (int)Math.Floor((PlaceOf(s).Angle + Math.PI) / (2 * Math.PI) * WantedStars) % WantedStars).ToArray();
        FieldStars = spread.Concat(ring.Except(spread)).Take(WantedStars).ToArray();
        Verdict = FieldStars.Count < FewestStars ? FieldVerdict.TooFew : Gap() >= LargestGap ? FieldVerdict.OneSided : FieldVerdict.Usable;
    }

    /// <summary>The picture's width, pixels.</summary>
    public int Width { get; }

    /// <summary>The picture's height, pixels.</summary>
    public int Height { get; }

    /// <summary>All stars found, also those left out.</summary>
    public IReadOnlyList<FieldStar> All { get; }

    /// <summary>The centre star, or null when there is none that can be used.</summary>
    public FieldStar? CenterStar { get; }

    /// <summary>The field stars that are used, at most <see cref="WantedStars"/>.</summary>
    public IReadOnlyList<FieldStar> FieldStars { get; }

    /// <summary>Whether <see cref="FieldStars"/> are enough.</summary>
    public FieldVerdict Verdict { get; }

    /// <summary>Where a star is in the field.</summary>
    /// <param name="star">The star.</param>
    /// <returns>Its place from the middle of the picture, in half-diagonals.</returns>
    public Point2 PlaceOf(FieldStar star) => (star.Center - new Point2((Width - 1) / 2.0, (Height - 1) / 2.0)) / (new Point2(Width, Height).Length / 2);

    /// <summary>Whether a star is far enough from the middle.</summary>
    /// <param name="star">The star.</param>
    /// <returns>True for a field star.</returns>
    internal bool IsFieldStar(FieldStar star) => PlaceOf(star).Length >= NearestPlace;

    /// <summary>The largest gap between neighbouring field stars, as seen from the middle.</summary>
    /// <returns>The angle, degrees.</returns>
    private double Gap()
    {
        double[] angles = FieldStars.Select(s => PlaceOf(s).Angle * 180 / Math.PI).Order().ToArray();
        return angles.Select((a, i) => i > 0 ? a - angles[i - 1] : a - angles[^1] + 360).Max();
    }
}
