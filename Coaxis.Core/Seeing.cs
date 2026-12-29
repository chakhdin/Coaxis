// Coaxis.Core/Seeing.cs
// Purpose:
//   Rates the atmospheric seeing from the frame-to-frame scatter of the measurement (port of Seeing.swift).
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using System.Text.Json.Serialization;

namespace Coaxis.Core;

/// <summary>
/// How steady the air is, judged by how much the measurement wobbles from frame to frame
/// compared with the uncertainty that is still useful.
/// </summary>
[JsonConverter(typeof(RawValueEnumConverter<SeeingRating>))]
public enum SeeingRating
{
    /// <summary>The wobble is well under the limit: the reading settles quickly.</summary>
    Good,

    /// <summary>The wobble is close to the limit: the reading settles, slowly.</summary>
    Fair,

    /// <summary>The wobble is larger than the limit: the reading can't tell whether the scope is collimated.</summary>
    Poor,
}

/// <summary>Display texts for <see cref="SeeingRating"/>.</summary>
public static class SeeingRatingExtensions
{
    /// <summary>Short title.</summary>
    /// <param name="rating">The rating.</param>
    /// <returns>"Good", "Fair" or "Poor".</returns>
    public static string Title(this SeeingRating rating) => rating switch
    {
        SeeingRating.Good => Texts.Get("SeeingGood"),
        SeeingRating.Fair => Texts.Get("SeeingFair"),
        _ => Texts.Get("SeeingPoor"),
    };
}

/// <summary>A seeing rating with the numbers behind it.</summary>
/// <param name="Mode">The analysis mode the reading belongs to.</param>
/// <param name="Rating">The rating.</param>
/// <param name="Scatter">Frame-to-frame scatter of a single measurement, in error units (coarse: fraction of the ring radius; fine: asymmetry), per axis.</param>
/// <param name="Ratio"><see cref="Wobble"/>, or <paramref name="Scatter"/> while that is not known, divided by the reference it was rated against.</param>
public sealed record SeeingReading(AnalysisMode Mode, SeeingRating Rating, double Scatter, double Ratio)
{
    /// <summary>
    /// <see cref="Scatter"/>, or more when the measurement also wobbles over several frames, which frame-to-frame scatter does
    /// not show; null until enough frames have been seen.
    /// </summary>
    public double? Wobble { get; init; }

    /// <summary>Advice to show; null when there is nothing to do about it.</summary>
    [JsonIgnore]
    public string? Advice => (Rating, Mode) switch
    {
        (SeeingRating.Good, _) => null,
        (SeeingRating.Fair, _) => Texts.Get("SeeingAdviceFair"),
        (SeeingRating.Poor, AnalysisMode.Fine) => Texts.Get("SeeingAdvicePoorFine"),
        _ => Texts.Get("SeeingAdvicePoorCoarse"),
    };
}

/// <summary>
/// Rates the seeing from the scatter between consecutive measurements, and from how much the medians of consecutive groups
/// of frames disagree (see <see cref="SeeingReading.Wobble"/>).
/// Both cancel a steady change, such as a screw being turned evenly, so that the wobble from the air is left.
/// For independent Gaussian scatter sigma per axis, the length of a difference vector is Rayleigh distributed with scale sigma*sqrt(2), whose median is
/// sigma*sqrt(4 ln 2), about 1.665 sigma. A class here (a mutable struct in Swift); not thread-safe.
/// Deviation from Swift, which does not guard: results or times that are not finite are ignored.
/// </summary>
public sealed class SeeingMonitor
{
    /// <summary>Ratio (wobble / reference) below which the seeing is good.</summary>
    public const double GoodBelow = 0.5;

    /// <summary>Ratio above which the seeing is poor.</summary>
    public const double PoorAbove = 1.25;

    /// <summary>How far past a boundary the ratio must go before the rating changes (fraction of the boundary).</summary>
    public const double Hysteresis = 0.15;

    /// <summary>The longest time between frames for a camera with long exposures: an exposure and its download, seconds.</summary>
    public const double SlowestFrames = 5;

    /// <summary>Median of a Rayleigh distribution with scale 1, sqrt(4 ln 2).</summary>
    internal static readonly double RayleighMedian = Math.Sqrt(4 * Math.Log(2.0));

    /// <summary>Frames in a group. Three groups are as long as the smoothing of <see cref="RollingEstimator"/>.</summary>
    private const int GroupSize = 5;

    /// <summary>
    /// Turns the median length of first - 2 * second + third, for the medians of three groups, into the scatter of a single
    /// frame that gives it when the frames are independent. The median of 5 frames has 0.536 of a frame's scatter per axis, the
    /// sum has sqrt(6) times that, and sqrt(2 ln 2) is the median of a Rayleigh distribution. A steady change cancels in the sum.
    /// </summary>
    private static readonly double BendToScatter = 1 / (0.536 * Math.Sqrt(6) * Math.Sqrt(2 * Math.Log(2)));

    /// <summary>Mode of the stored differences; null when empty or after reset.</summary>
    private AnalysisMode? mode;

    /// <summary>The previous usable vector and its time.</summary>
    private (Point2 Vector, double Time)? last;

    /// <summary>The most recent differences, oldest first.</summary>
    private readonly List<double> differences = new();

    /// <summary>The newest vectors without a gap, oldest first; at most three groups.</summary>
    private readonly List<Point2> recent = new();

    /// <summary>The most recent disagreements between three groups, oldest first.</summary>
    private readonly List<double> bends = new();

    /// <summary>The remembered rating, for hysteresis.</summary>
    private SeeingRating? rating;

    /// <summary>Creates a monitor.</summary>
    /// <param name="capacity">Differences kept (about 2 to 4 s of frames); at least <paramref name="minimumSamples"/>. Default 40.</param>
    /// <param name="minimumSamples">Differences needed before rating; positive. Default 12.</param>
    /// <param name="maxGap">Consecutive usable frames further apart than this, in seconds, are not compared. Default 1.5.</param>
    /// <exception cref="ArgumentOutOfRangeException">When <paramref name="minimumSamples"/> is not positive or <paramref name="capacity"/> is smaller than it.</exception>
    public SeeingMonitor(int capacity = 40, int minimumSamples = 12, double maxGap = 1.5)
    {
        if (!(capacity >= minimumSamples && minimumSamples > 0))
            throw new ArgumentOutOfRangeException(nameof(capacity), "Capacity must be at least minimumSamples, which must be positive.");
        Capacity = capacity;
        MinimumSamples = minimumSamples;
        MaxGap = maxGap;
    }

    /// <summary>Differences kept (about 2 to 4 s of frames).</summary>
    public int Capacity { get; set; }

    /// <summary>Differences needed before rating.</summary>
    public int MinimumSamples { get; set; }

    /// <summary>Consecutive usable frames further apart than this are not compared, seconds.</summary>
    public double MaxGap { get; set; }

    /// <summary>Forgets the mode, all frames and what was made of them, and the remembered rating.</summary>
    public void Reset()
    {
        mode = null;
        last = null;
        differences.Clear();
        recent.Clear();
        bends.Clear();
        rating = null;
    }

    /// <summary>The pattern has changed, for example because a screw was turned: later frames are not compared with earlier ones.</summary>
    public void Interrupt()
    {
        last = null;
        recent.Clear();
    }

    /// <summary>Adds a frame's result. Unusable results are skipped; a mode change resets.</summary>
    /// <param name="result">The analysis result.</param>
    /// <param name="time">When the frame was taken, in seconds; must be finite or the frame is ignored.</param>
    public void Add(AnalysisResult result, double time)
    {
        if (!result.IsUsable || !double.IsFinite(time) || Vector(result) is not { } v) return;
        if (!double.IsFinite(v.X) || !double.IsFinite(v.Y)) return;
        if (mode != result.Mode) { Reset(); mode = result.Mode; }
        if (last is { } l && time - l.Time <= MaxGap && time > l.Time)
        {
            differences.Add((v - l.Vector).Length);
            if (differences.Count > Capacity) differences.RemoveRange(0, differences.Count - Capacity);
        }
        else recent.Clear();
        last = (v, time);
        recent.Add(v);
        if (recent.Count < 3 * GroupSize) return;
        bends.Add((GroupMedian(0) - GroupMedian(1) * 2 + GroupMedian(2)).Length);
        if (bends.Count > Capacity) bends.RemoveRange(0, bends.Count - Capacity);
        recent.RemoveAt(0);
    }

    /// <summary>The median of a group of <see cref="recent"/>.</summary>
    /// <param name="group">0 for the oldest, to 2.</param>
    /// <returns>The median of each coordinate.</returns>
    private Point2 GroupMedian(int group)
    {
        List<Point2> frames = recent.GetRange(group * GroupSize, GroupSize);
        return new Point2(Stats.Median(frames.Select(f => f.X).ToArray()), Stats.Median(frames.Select(f => f.Y).ToArray()));
    }

    /// <summary>
    /// The current reading against <paramref name="reference"/>, null until enough frames have been seen.
    /// Updates the remembered rating (for hysteresis).
    /// </summary>
    /// <param name="reference">The wobble that counts as fair (<see cref="MeasurementUncertainty.SeeingReference"/>); a value that is not positive gives null.</param>
    /// <returns>The reading, or null.</returns>
    public SeeingReading? Reading(double reference)
    {
        if (mode is not { } m || differences.Count < MinimumSamples || !(reference > 0)) return null;
        double scatter = Stats.Median(differences) / RayleighMedian;
        // The larger one: the groups are fewer, so their median alone is sometimes too low by chance.
        double? wobble = bends.Count < MinimumSamples ? null : Math.Max(scatter, Stats.Median(bends) * BendToScatter);
        double ratio = (wobble ?? scatter) / reference;
        var next = Rate(ratio, rating);
        rating = next;
        return new SeeingReading(m, next, scatter, ratio) { Wobble = wobble };
    }

    /// <summary>Rates a ratio, holding the previous rating until the ratio is clearly past a boundary.</summary>
    /// <param name="ratio">Wobble divided by the reference.</param>
    /// <param name="previous">The previous rating, or null.</param>
    /// <returns>The new rating.</returns>
    internal static SeeingRating Rate(double ratio, SeeingRating? previous)
    {
        var plain = ratio < GoodBelow ? SeeingRating.Good : ratio > PoorAbove ? SeeingRating.Poor : SeeingRating.Fair;
        if (previous is not { } prev || prev == plain) return plain;
        // Only leave the previous rating once the ratio is clearly past the boundary.
        double h = 1 + Hysteresis;
        return (prev, plain) switch
        {
            (SeeingRating.Good, _) => ratio > GoodBelow * h ? plain : SeeingRating.Good,
            (SeeingRating.Poor, _) => ratio < PoorAbove / h ? plain : SeeingRating.Poor,
            (SeeingRating.Fair, SeeingRating.Good) => ratio < GoodBelow / h ? SeeingRating.Good : SeeingRating.Fair,
            (SeeingRating.Fair, SeeingRating.Poor) => ratio > PoorAbove * h ? SeeingRating.Poor : SeeingRating.Fair,
            _ => plain,
        };
    }

    /// <summary>The per-frame error vector, in the same units as the error (so its length is the error).</summary>
    /// <param name="r">The analysis result.</param>
    /// <returns>The vector, or null when the measurement is missing or the coarse ring radius is not positive.</returns>
    internal static Point2? Vector(AnalysisResult r)
    {
        switch (r.Mode)
        {
            case AnalysisMode.Coarse:
                if (r.Coarse is not { } c || !(c.Outer.Radius > 0)) return null;
                return c.Offset * (1 / c.Outer.Radius);
            default:
                if (r.Fine is not { } f) return null;
                return new Point2(Math.Cos(f.AsymmetryAngle), Math.Sin(f.AsymmetryAngle)) * f.Asymmetry;
        }
    }
}
