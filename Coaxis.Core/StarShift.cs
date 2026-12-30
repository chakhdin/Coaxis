// Coaxis.Core/StarShift.cs
// Purpose:
//   How far the screws of the primary move the star, and how far one can be turned before the star leaves the picture.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

namespace Coaxis.Core;

/// <summary>Whether the star's place in the picture limits the turns.</summary>
public enum StarRoom
{
    /// <summary>No.</summary>
    Enough,

    /// <summary>A turn can be made only in part before the star must be recentered.</summary>
    Limited,

    /// <summary>The star must be recentered before the next turn.</summary>
    None,
}

/// <summary>
/// Follows the star while a screw is turned. The largest distance from where it began counts, because the user may bring the star
/// back before saying that the turn is made. What the mount moves is left out.
/// </summary>
public sealed class StarShiftMeter
{
    /// <summary>Places that the median is taken of, against the wobble of the air.</summary>
    private const int Window = 5;

    /// <summary>The newest places since the star last stood still, oldest first, pixels.</summary>
    private readonly List<Point2> places = new();

    /// <summary>The place that the present movement is counted from; null until there is one.</summary>
    private Point2? from;

    /// <summary>The movement before the mount last moved the star, pixels.</summary>
    private Point2 before;

    /// <summary>The movement as far as it is known, pixels.</summary>
    private Point2 now;

    /// <summary>The movement when the star was furthest from where it began, pixels.</summary>
    public Point2 Furthest { get; private set; }

    /// <summary>Follows the star in a frame.</summary>
    /// <param name="place">Where it is, pixels; null when the mount moves or there is no star.</param>
    public void Add(Point2? place)
    {
        if (place is not { } p)
        {
            if (from is { } start && places.Count > 0) Moved(before + (places[^1] - start)); // the last frame may be the first after the turn
            places.Clear();
            from = null;
            before = now;
            return;
        }
        places.Add(p);
        if (places.Count > Window) places.RemoveAt(0);
        if (places.Count < Window) return;
        var middle = new Point2(Stats.Median(places.Select(q => q.X).ToArray()), Stats.Median(places.Select(q => q.Y).ToArray()));
        from ??= middle;
        Moved(before + (middle - from.Value));
    }

    /// <summary>Starts over from where the star is now, before the next turn.</summary>
    public void Restart()
    {
        from = null;
        before = now = Furthest = default;
    }

    /// <summary>Takes a new value of the movement.</summary>
    /// <param name="movement">The movement, pixels.</param>
    private void Moved(Point2 movement)
    {
        now = movement;
        if (now.Length > Furthest.Length) Furthest = now;
    }
}

/// <summary>Keeps the star in the picture while the screws are turned.</summary>
public static class StarShift
{
    /// <summary>The space to keep around the ring, as a share of its radius: with less, the analysis says that the star is near the edge.</summary>
    private const double Margin = 0.6;

    /// <summary>
    /// Shortens the turns that would move the star out of the picture, to whole sixteenths. Each turn counts from where the star is now, because the
    /// turns are worked out anew while the user makes them.
    /// </summary>
    /// <param name="turns">The turns that correct the telescope.</param>
    /// <param name="calibration">The screw calibration; without <see cref="ScrewCalibration.StarShifts"/> nothing is shortened.</param>
    /// <param name="star">The newest analysis; without a measured ring nothing is shortened.</param>
    /// <returns>The turns that can be made now, and whether they are fewer or shorter.</returns>
    public static (IReadOnlyList<ScrewInstruction> Turns, StarRoom Room) Limit(IReadOnlyList<ScrewInstruction> turns, ScrewCalibration calibration, AnalysisResult star)
    {
        ArgumentNullException.ThrowIfNull(turns);
        ArgumentNullException.ThrowIfNull(calibration);
        ArgumentNullException.ThrowIfNull(star);
        if (calibration.StarShifts is not { } shifts || star.Coarse?.Outer is not { Radius: var radius } ring || turns.Count == 0) return (turns, StarRoom.Enough);
        Point2 place = ring.Center - new Point2((star.ImageWidth - 1) / 2.0, (star.ImageHeight - 1) / 2.0);
        double keep = radius * (1 + Margin), right = star.ImageWidth / 2.0 - keep, down = star.ImageHeight / 2.0 - keep;
        var possible = new List<ScrewInstruction>();
        bool isShorter = false;
        foreach (ScrewInstruction turn in turns)
        {
            Point2 move = shifts.GetValueOrDefault(turn.Screw) * (Math.Min(star.ImageWidth, star.ImageHeight) * turn.Turns);
            double part = PartFrom(place, move);
            isShorter |= part < 1;
            if (part >= 1)
            {
                possible.Add(turn);
                continue;
            }
            // Whole sixteenths, as amounts are shown, and never rounded up.
            double shorter = Sixteenths(part);
            // Where recentering gives no room either, the smallest turn is the best that can be done.
            if (shorter == 0 && PartFrom(default, move) is < 1 and var fromMiddle && Sixteenths(fromMiddle) == 0) shorter = Math.Min(1.0 / 16, Math.Abs(turn.Turns));
            if (shorter > 0) possible.Add(turn with { Turns = Math.CopySign(shorter, turn.Turns) });

            // A part of the turn. Param share: how much of it, 0 to 1. Returns: turns, in whole sixteenths.
            double Sixteenths(double share) => Math.Floor(Math.Abs(turn.Turns * share) * 16 + 1e-6) / 16;
        }
        return (possible, !isShorter ? StarRoom.Enough : possible.Count > 0 ? StarRoom.Limited : StarRoom.None);

        // The share of a movement that keeps the star in the picture. Param at: where it begins. Returns: 0 to 1.
        double PartFrom(Point2 at, Point2 move) => Math.Min(Part(at.X, move.X, right), Part(at.Y, move.Y, down));

        // The share of a movement along one axis that keeps the star within a distance of the middle. A star that is already
        // further out may still move back. Returns: 0 to 1.
        static double Part(double at, double move, double limit) =>
            move == 0 || Math.Abs(at + move) <= Math.Max(limit, 0) || Math.Abs(at + move) <= Math.Abs(at) ? 1
            : Math.Clamp((Math.CopySign(Math.Max(limit, 0), move) - at) / move, 0, 1);
    }
}
