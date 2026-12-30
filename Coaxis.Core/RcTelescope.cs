// Coaxis.Core/RcTelescope.cs
// Purpose:
//   The optics of the simulated RC telescope: how the tilt of its two mirrors changes coma and the astigmatism over the field.
//   docs/rc-simulator.md describes the model and what it leaves out.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

namespace Coaxis.Core;

/// <summary>A mirror of the simulated RC and its three screws. Compares by value.</summary>
/// <param name="CenterShift">
/// How far a tilt moves the point that the astigmatism is balanced around, in half-diagonals of the frame per pixel of tilt.
/// </param>
public sealed record RcMirror(double CenterShift)
{
    /// <summary>How far a full turn of a screw tilts the mirror unless set otherwise, the same as for the simulated SCT.</summary>
    private const double TiltPerTurn = 16;

    /// <summary>The error of the mirror's tilt, given as the coma it causes: pixels of shadow movement at zoom 1. Zero = aligned.</summary>
    public Point2 Tilt { get; init; }

    /// <summary>The change of <see cref="Tilt"/> per full turn of tightening screw A.</summary>
    public Point2 ScrewA { get; init; }

    /// <summary>The change of <see cref="Tilt"/> per full turn of tightening screw B.</summary>
    public Point2 ScrewB { get; init; }

    /// <summary>The change of <see cref="Tilt"/> per full turn of tightening screw C.</summary>
    public Point2 ScrewC { get; init; }

    /// <summary>The primary, with screws that are seen from behind, so B and C follow the other way round in the picture.</summary>
    public static RcMirror DefaultPrimary { get; } = WithScrews(0.057, 40, -120) with { Tilt = new(7, -5) };

    /// <summary>The secondary, whose screws act as those of the simulated SCT.</summary>
    public static RcMirror DefaultSecondary { get; } = WithScrews(0.2, 100, 120) with { Tilt = new(-2, 3) };

    /// <summary>The mirror after a turn of a screw.</summary>
    /// <param name="screw">The screw.</param>
    /// <param name="turns">Turns; positive tightens.</param>
    /// <returns>The mirror with its new tilt.</returns>
    public RcMirror Turned(ScrewID screw, double turns)
    {
        Point2 response = screw switch { ScrewID.A => ScrewA, ScrewID.B => ScrewB, _ => ScrewC };
        return this with { Tilt = Tilt + response * turns };
    }

    /// <summary>Makes a mirror with three equal screws.</summary>
    /// <param name="centerShift">See <see cref="CenterShift"/>.</param>
    /// <param name="first">The direction of screw A's effect in the picture, degrees.</param>
    /// <param name="step">From one screw to the next, degrees.</param>
    /// <returns>The mirror, without an error.</returns>
    private static RcMirror WithScrews(double centerShift, double first, double step)
    {
        return new RcMirror(centerShift) { ScrewA = Response(0), ScrewB = Response(1), ScrewC = Response(2) };

        // The effect of a screw. Param k: its number. Returns: the tilt per turn.
        Point2 Response(int k)
        {
            double angle = (first + k * step) * Math.PI / 180;
            return new Point2(Math.Cos(angle), Math.Sin(angle)) * TiltPerTurn;
        }
    }
}

/// <summary>A star away from the centre of the field.</summary>
/// <param name="Position">Its place relative to the centre star, in half-diagonals of the frame at zoom 1.</param>
/// <param name="Brightness">Its brightness, as a fraction of the centre star's.</param>
public readonly record struct RcFieldStar(Point2 Position, double Brightness);

/// <summary>
/// The optics of a simulated RC telescope and the stars around the centre star. An astigmatism is given as a vector: its length
/// is how far the rim is stretched along one axis and pressed in across it, in pixels at zoom 1, and its angle is twice the angle
/// of the axis outside focus. Compares by value, except that <see cref="FieldStars"/> compares by reference.
/// </summary>
public sealed record RcTelescope
{
    /// <summary>
    /// Eight stars as far out as a 3:2 sensor allows with rings that do not touch. They are fainter than the centre star, so
    /// that the analysis of a single star finds that one.
    /// </summary>
    private static readonly IReadOnlyList<RcFieldStar> DefaultFieldStars = Array.AsReadOnly(new RcFieldStar[]
    {
        new(new(0.67, 0.01), 0.6), new(new(0.64, 0.39), 0.7), new(new(0.02, 0.40), 0.55), new(new(-0.65, 0.39), 0.6),
        new(new(-0.67, 0), 0.7), new(new(-0.64, -0.39), 0.55), new(new(-0.01, -0.40), 0.65), new(new(0.65, -0.39), 0.6),
    });

    /// <summary>The large mirror.</summary>
    public RcMirror Primary { get; init; } = RcMirror.DefaultPrimary;

    /// <summary>The small mirror.</summary>
    public RcMirror Secondary { get; init; } = RcMirror.DefaultSecondary;

    /// <summary>
    /// How far the shadow is moved because the secondary sits off the axis, pixels at zoom 1 and at a
    /// <see cref="SyntheticFrameSource.SceneSettings.Defocus"/> of 1. This is not coma: it grows with the distance from focus
    /// and turns round on the other side. Default zero.
    /// </summary>
    public Point2 SecondaryOffset { get; init; }

    /// <summary>
    /// The astigmatism that an aligned RC has half a diagonal away from the centre of the field; it grows with the square of
    /// the distance and is radial outside focus. Default 4, about five times that of a real one, so that it can be seen.
    /// </summary>
    public double DesignAstigmatism { get; init; } = 4;

    /// <summary>The same astigmatism over the whole field, as from a pinched mirror; no screw changes it. Default zero.</summary>
    public Point2 ConstantAstigmatism { get; init; }

    /// <summary>
    /// How much larger the shadow is outside focus than on average, as a share of its size, and as much smaller inside: what the spherical
    /// aberration of a wrong distance between the mirrors does. No screw changes it. Default zero.
    /// </summary>
    public double ShadowGrowth { get; init; }

    /// <summary>
    /// How far the primary's screws move the stars, compared with the shadow: more than zero when the focuser moves with them.
    /// Default zero.
    /// </summary>
    public double StarShift { get; init; }

    /// <summary>The stars around the centre star.</summary>
    public IReadOnlyList<RcFieldStar> FieldStars { get; init; } = DefaultFieldStars;

    /// <summary>The coma, the same over the whole field: pixels of shadow movement at zoom 1, in the same direction on both sides of focus.</summary>
    public Point2 Coma => Primary.Tilt + Secondary.Tilt;

    /// <summary>The point that the astigmatism is balanced around, from the centre of the frame, in half-diagonals.</summary>
    public Point2 AstigmatismCenter => Primary.Tilt * Primary.CenterShift + Secondary.Tilt * Secondary.CenterShift;

    /// <summary>The astigmatism at a place in the field.</summary>
    /// <param name="place">The place, from the centre of the frame, in half-diagonals.</param>
    /// <returns>The astigmatism vector.</returns>
    public Point2 AstigmatismAt(Point2 place) =>
        ConstantAstigmatism + (Product(place, place) - Product(AstigmatismCenter, place) * 2) * DesignAstigmatism;

    /// <summary>The telescope after a turn of a screw.</summary>
    /// <param name="mirror">The mirror that the screw tilts.</param>
    /// <param name="screw">The screw.</param>
    /// <param name="turns">Turns; positive tightens.</param>
    /// <returns>The telescope with that mirror tilted.</returns>
    public RcTelescope Turned(Mirror mirror, ScrewID screw, double turns) => mirror == Mirror.Primary
        ? this with { Primary = Primary.Turned(screw, turns) }
        : this with { Secondary = Secondary.Turned(screw, turns) };

    /// <summary>The product of two vectors as complex numbers: the lengths multiply and the angles add.</summary>
    /// <param name="a">One vector.</param>
    /// <param name="b">The other.</param>
    /// <returns>The product.</returns>
    private static Point2 Product(Point2 a, Point2 b) => new(a.X * b.X - a.Y * b.Y, a.X * b.Y + a.Y * b.X);
}
