// Coaxis.Core/FieldBalance.cs
// Purpose:
//   How far the astigmatism of the field stars is from being balanced around the centre, and how well that is known: the
//   error that the secondary step of an RC removes.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

namespace Coaxis.Core;

/// <summary>
/// The pattern of the astigmatism in one picture. Over the field it follows <c>D q² + B q + K</c>, with places <c>q</c> in
/// half-diagonals from the centre and vectors multiplied as complex numbers (docs/rc-simulator.md). <c>D</c> is the design's own
/// astigmatism, which is balanced. <c>B</c> is what a tilted mirror adds: opposite sides of the field then differ. <c>K</c> is the
/// same over the whole field; no screw changes it, so it must not count as an error of the screws.
/// </summary>
/// <param name="Imbalance">
/// <c>B</c>: what the lack of balance adds to the astigmatism half a diagonal from the centre, pixels. It turns and mirrors with the picture like
/// any direction in it, although an astigmatism turns twice as far.
/// </param>
/// <param name="Everywhere"><c>K</c>: the astigmatism that is the same over the whole field, pixels, with twice the angle of its axis.</param>
/// <param name="Radius">The middle radius of the stars, pixels.</param>
/// <param name="Variance">The variance of each part of <paramref name="Imbalance"/>, from how far the stars are from the pattern, square pixels.</param>
/// <param name="Freedom">How many values more than unknowns there were to find that variance.</param>
/// <param name="Stars">The stars used.</param>
public sealed record FieldBalance(Point2 Imbalance, Point2 Everywhere, double Radius, double Variance, int Freedom, int Stars)
{
    /// <summary>Unknown numbers: two for each of the three vectors.</summary>
    private const int Unknowns = 6;

    /// <summary>Finds the pattern in a picture.</summary>
    /// <param name="reading">Its stars.</param>
    /// <param name="side">The side of focus that it was taken on.</param>
    /// <returns>The pattern; null when the field stars are not enough.</returns>
    public static FieldBalance? Of(FieldReading reading, FocusSide side)
    {
        ArgumentNullException.ThrowIfNull(reading);
        if (reading.Verdict != FieldVerdict.Usable) return null;
        FieldStar[] stars = (reading.CenterStar is { } center ? reading.FieldStars.Append(center) : reading.FieldStars).ToArray();
        double[][] normal = Enumerable.Range(0, Unknowns).Select(_ => new double[Unknowns]).ToArray();
        var right = new double[Unknowns];
        // Each star gives two equations, one for each part of its astigmatism.
        var equations = stars.SelectMany(s =>
        {
            Point2 q = reading.PlaceOf(s), a = s.Astigmatism(side), square = new(q.X * q.X - q.Y * q.Y, 2 * q.X * q.Y);
            return new (double[] Factors, double Value)[]
            {
                (new[] { square.X, -square.Y, q.X, -q.Y, 1, 0 }, a.X),
                (new[] { square.Y, square.X, q.Y, q.X, 0, 1 }, a.Y),
            };
        }).ToArray();
        foreach (var (factors, value) in equations)
        {
            for (int i = 0; i < Unknowns; i++)
            {
                right[i] += factors[i] * value;
                for (int j = 0; j < Unknowns; j++) normal[i][j] += factors[i] * factors[j];
            }
        }
        // The second solution is a column of the inverse matrix; it says how the stars' errors add up in the imbalance.
        if (CircleFit.Solve(normal, right) is not { } found || CircleFit.Solve(normal, new double[] { 0, 0, 1, 0, 0, 0 }) is not { } spread) return null;
        double misfit = equations.Sum(e => Math.Pow(e.Value - e.Factors.Zip(found, (f, x) => f * x).Sum(), 2));
        int freedom = equations.Length - Unknowns;
        return new FieldBalance(new Point2(found[2], found[3]), new Point2(found[4], found[5]), Stats.Median(stars.Select(s => s.Radius).ToArray()),
            misfit / freedom * spread[2], freedom, stars.Length);
    }
}

/// <summary>
/// Averages the pattern over pictures of an unchanged telescope. A picture that differs clearly from the ones before it shows that
/// a screw was turned without the app being told: then they are all dropped, and so is that picture, because it may
/// have been taken during the turn. Not thread-safe.
/// </summary>
public sealed class FieldBalanceMeter
{
    /// <summary>Pictures that are averaged, at most: about half a minute.</summary>
    internal const int MostPictures = 8;

    /// <summary>Pictures in a row without enough field stars after which the earlier ones no longer count, as the telescope may have changed unseen.</summary>
    internal const int MostMisses = 3;

    /// <summary>
    /// How many times the uncertainty of their difference two measurements must be apart to come from different telescopes. By
    /// chance alone that happens once in more than 10 000 pictures.
    /// </summary>
    private const double ChangeFactor = 2;

    /// <summary>The error of the imbalance that is the same in every picture, so that nothing shows it, pixels.</summary>
    private const double FloorPixels = 0.1;

    /// <summary>The newest pictures, oldest first.</summary>
    private readonly List<FieldBalance> pictures = new();

    /// <summary>Pictures without enough field stars since the last one with them.</summary>
    private int misses;

    /// <summary>Whether more pictures would not lower the uncertainty further.</summary>
    public bool IsFull => pictures.Count == MostPictures;

    /// <summary>
    /// The smoothed imbalance: its vector in pixels, its error as a share of the stars' radius, and the number of stars measured in
    /// all pictures as the number of samples. One picture gives at most 9, so 10 samples are always two pictures or more that agree. Null without a picture.
    /// </summary>
    public RollingEstimator.Estimate? Current
    {
        get
        {
            if (pictures.Count == 0) return null;
            double radius = Radius;
            Point2 vector = Mean;
            double confidence = 1 / (1 + UncertaintyPixels / radius / MeasurementUncertainty.FieldLimit);
            return new RollingEstimator.Estimate(AnalysisMode.Field, vector, vector.Length / radius, radius, confidence, pictures.Sum(p => p.Stars));
        }
    }

    /// <summary>The uncertainty of <see cref="Current"/>, as a share of the stars' radius; null without a picture.</summary>
    public double? Uncertainty => pictures.Count == 0 ? null : UncertaintyPixels / Radius;

    /// <summary>
    /// The astigmatism that is the same over the whole field, as a share of the stars' radius, when it is surely more than
    /// <see cref="MeasurementUncertainty.FieldLimit"/>; null otherwise. <see cref="Uncertainty"/> covers it too: stars that surround the centre show it better
    /// than the imbalance, which is found from their distances.
    /// </summary>
    public double? Everywhere
    {
        get
        {
            if (Uncertainty is not { } uncertainty) return null;
            double share = (pictures.Aggregate(default(Point2), (sum, p) => sum + p.Everywhere) / pictures.Count).Length / Radius;
            return share - uncertainty > MeasurementUncertainty.FieldLimit ? share : null;
        }
    }

    /// <summary>The middle radius of the stars, pixels.</summary>
    private double Radius => Stats.Median(pictures.Select(p => p.Radius).ToArray());

    /// <summary>The mean imbalance, pixels.</summary>
    private Point2 Mean => pictures.Aggregate(default(Point2), (sum, p) => sum + p.Imbalance) / pictures.Count;

    /// <summary>
    /// How far <see cref="Mean"/> can be from the truth in 95 % of cases, pixels. What differs from picture to picture, such as the seeing, averages
    /// out; what the stars differ from the pattern beyond that is the same in every picture, and does not. For that reason more
    /// pictures do not count as more values to find it from.
    /// </summary>
    private double UncertaintyPixels
    {
        get
        {
            Point2 mean = Mean;
            double misfit = pictures.Average(p => p.Variance);
            double scatter = pictures.Count < 2 ? misfit : pictures.Sum(p => Math.Pow((p.Imbalance - mean).Length, 2)) / (2 * (pictures.Count - 1));
            return Radius95(scatter / pictures.Count + Math.Max(0, misfit - scatter), pictures.Min(p => p.Freedom));
        }
    }

    /// <summary>Forgets the pictures: the telescope has changed.</summary>
    public void Reset()
    {
        pictures.Clear();
        misses = 0;
    }

    /// <summary>Counts a picture that failed or has too few field stars. <see cref="MostMisses"/> in a row end the measurement.</summary>
    /// <returns>True when that has just ended it; then nothing is left.</returns>
    public bool Miss()
    {
        if (pictures.Count == 0 || ++misses < MostMisses) return false;
        Reset();
        return true;
    }

    /// <summary>Adds a picture.</summary>
    /// <param name="picture">Its pattern.</param>
    /// <returns>False when it shows that the telescope has changed; then nothing is left.</returns>
    public bool Add(FieldBalance picture)
    {
        ArgumentNullException.ThrowIfNull(picture);
        misses = 0;
        if (pictures.Count > 0)
        {
            double one = Radius95(picture.Variance, picture.Freedom), all = UncertaintyPixels;
            if ((picture.Imbalance - Mean).Length > ChangeFactor * Math.Sqrt(one * one + all * all))
            {
                Reset();
                return false;
            }
        }
        if (IsFull) pictures.RemoveAt(0);
        pictures.Add(picture);
        return true;
    }

    /// <summary>The distance within which a two-dimensional error lies in 95 % of cases, at least <see cref="FloorPixels"/>.</summary>
    /// <param name="variance">The variance of each part, square pixels, as measured.</param>
    /// <param name="freedom">The values it was found from; the fewer, the less it is trusted (the F distribution for two dimensions).</param>
    /// <returns>The distance, pixels.</returns>
    private static double Radius95(double variance, int freedom) =>
        Math.Max(FloorPixels, Math.Sqrt(variance * freedom * (Math.Pow(0.05, -2.0 / freedom) - 1)));
}
