// Coaxis.Core/Mount.cs
// Purpose:
//   Mount data types: axes, directions, slew rates, calibration, recentering planner and the state shown
//   in the UI (port of the platform-free part of Mount.swift). Enums with payloads read and write Swift's Codable shape.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Coaxis.Core;

/// <summary>A mount axis.</summary>
[JsonConverter(typeof(RawValueEnumConverter<MountAxis>))]
public enum MountAxis
{
    /// <summary>Left/right.</summary>
    Azimuth,

    /// <summary>Up/down.</summary>
    Altitude,
}

/// <summary>Display texts for <see cref="MountAxis"/>.</summary>
public static class MountAxisExtensions
{
    /// <summary>Short label.</summary>
    /// <param name="axis">The axis.</param>
    /// <returns>"AZ" or "ALT".</returns>
    public static string ShortName(this MountAxis axis) => axis == MountAxis.Azimuth ? Texts.Get("AxisAzimuthShort") : Texts.Get("AxisAltitudeShort");
}

/// <summary>Direction of motion along an axis; the integer raw value is 1 or -1, as in Swift.</summary>
[JsonConverter(typeof(MoveDirectionJsonConverter))]
public enum MoveDirection
{
    /// <summary>Positive direction (raw value 1).</summary>
    Positive = 1,

    /// <summary>Negative direction (raw value -1).</summary>
    Negative = -1,
}

/// <summary>Reads and writes <see cref="MoveDirection"/> as the integer 1 or -1.</summary>
public sealed class MoveDirectionJsonConverter : JsonConverter<MoveDirection>
{
    /// <summary>Reads 1 or -1.</summary>
    /// <param name="reader">The reader, positioned at a number.</param>
    /// <param name="typeToConvert">Ignored.</param>
    /// <param name="options">Ignored.</param>
    /// <returns>The direction.</returns>
    /// <exception cref="JsonException">When the token is not the integer 1 or -1.</exception>
    public override MoveDirection Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int v))
        {
            if (v == 1) return MoveDirection.Positive;
            if (v == -1) return MoveDirection.Negative;
        }
        throw new JsonException("A move direction is 1 or -1.");
    }

    /// <summary>Writes 1 or -1.</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The direction.</param>
    /// <param name="options">Ignored.</param>
    public override void Write(Utf8JsonWriter writer, MoveDirection value, JsonSerializerOptions options) =>
        writer.WriteNumberValue((int)value);
}

/// <summary>Helpers for <see cref="MoveDirection"/>.</summary>
public static class MoveDirectionExtensions
{
    /// <summary>The opposite direction.</summary>
    /// <param name="direction">The direction.</param>
    /// <returns>Negative for Positive, otherwise Positive.</returns>
    public static MoveDirection Opposite(this MoveDirection direction) =>
        direction == MoveDirection.Positive ? MoveDirection.Negative : MoveDirection.Positive;
}

/// <summary>A jog request from the UI, in screen terms.</summary>
[JsonConverter(typeof(RawValueEnumConverter<JogDirection>))]
public enum JogDirection
{
    /// <summary>Up on screen.</summary>
    Up,

    /// <summary>Down on screen.</summary>
    Down,

    /// <summary>Left on screen.</summary>
    Left,

    /// <summary>Right on screen.</summary>
    Right,
}

/// <summary>Geometry of <see cref="JogDirection"/>.</summary>
public static class JogDirectionExtensions
{
    /// <summary>Unit vector in image coordinates (y down).</summary>
    /// <param name="direction">The jog direction.</param>
    /// <returns>(0,-1) for Up, (0,1) for Down, (-1,0) for Left, (1,0) for Right.</returns>
    public static Point2 Vector(this JogDirection direction) => direction switch
    {
        JogDirection.Up => new Point2(0, -1),
        JogDirection.Down => new Point2(0, 1),
        JogDirection.Left => new Point2(-1, 0),
        _ => new Point2(1, 0),
    };

    /// <summary>Fallback before the mount is calibrated: left/right = azimuth, up/down = altitude.</summary>
    /// <param name="direction">The jog direction.</param>
    /// <returns>The axis and the direction along it.</returns>
    public static (MountAxis Axis, MoveDirection Direction) RawAxisMove(this JogDirection direction) => direction switch
    {
        JogDirection.Up => (MountAxis.Altitude, MoveDirection.Positive),
        JogDirection.Down => (MountAxis.Altitude, MoveDirection.Negative),
        JogDirection.Left => (MountAxis.Azimuth, MoveDirection.Negative),
        _ => (MountAxis.Azimuth, MoveDirection.Positive),
    };
}

/// <summary>The app's slew rates 1 to 9, as speeds (arcsec/s). A real mount uses the nearest speed that its driver offers.</summary>
public static class SlewRate
{
    /// <summary>Slowest valid rate.</summary>
    public const int Min = 1;

    /// <summary>Fastest valid rate.</summary>
    public const int Max = 9;

    /// <summary>The valid rates, 1 to 9 inclusive (Swift's <c>1...9</c>).</summary>
    public static IReadOnlyList<int> Range { get; } = Enumerable.Range(Min, Max - Min + 1).ToArray();

    /// <summary>Speed in arcsec/s for rates 0 to 9 (index 0 is stopped).</summary>
    private static readonly double[] ArcsecPerSecond = { 0, 30, 60, 120, 240, 480, 1080, 1800, 7200, 14400 };

    /// <summary>Approximate speed of a rate.</summary>
    /// <param name="rate">The rate; values outside 0 to 9 are clamped.</param>
    /// <returns>Speed in arcsec/s, 0 to 14400.</returns>
    public static double Speed(int rate) => ArcsecPerSecond[Math.Clamp(rate, 0, 9)];

    /// <summary>How much longer a move must take on a mount that is slower than a rate asks for.</summary>
    /// <param name="rate">The rate, 1 to 9.</param>
    /// <param name="speed">The mount's real speed at that rate, arcsec/s; more than 0.</param>
    /// <returns>1 or more; 1 for a mount that is as fast or faster.</returns>
    public static double Stretch(int rate, double speed) => Math.Max(1, Speed(rate) / speed);
}

/// <summary>On which side of its pier an equatorial mount points; the ASCOM "pointing state".</summary>
[JsonConverter(typeof(RawValueEnumConverter<MountPierSide>))]
public enum MountPierSide
{
    /// <summary>The mount does not say.</summary>
    Unknown,

    /// <summary>East of the pier, the normal pointing state.</summary>
    East,

    /// <summary>West of the pier, the pointing state "through the pole".</summary>
    West,
}

/// <summary>Where a mount points, as far as it matters for its calibration.</summary>
/// <param name="Declination">The declination in degrees, -90 to 90.</param>
/// <param name="PierSide">The side of the pier.</param>
public sealed record MountPointing(double Declination, MountPierSide PierSide);

/// <summary>What a mount says about itself while it is idle.</summary>
/// <param name="Pointing">Where it points, or null for a mount without a sky (the simulated one).</param>
/// <param name="IsTracking">Whether it follows the stars.</param>
public sealed record MountReading(MountPointing? Pointing, bool IsTracking);

/// <summary>Why a mount calibration no longer fits the mount.</summary>
public enum MountCalibrationProblem
{
    /// <summary>It fits.</summary>
    None,

    /// <summary>The mount has changed to the other side of its pier, which turns the picture and reverses an axis.</summary>
    PierSideChanged,

    /// <summary>The declination is too far from where the mount was calibrated.</summary>
    DeclinationChanged,

    /// <summary>It is not known where the mount pointed when it was calibrated.</summary>
    PointingUnknown,

    /// <summary>The mount was calibrated with axis moves and now uses pulse guiding, or the other way round.</summary>
    MoveMethodChanged,
}

/// <summary>Display texts for <see cref="MountCalibrationProblem"/>.</summary>
public static class MountCalibrationProblemExtensions
{
    /// <summary>What the user is told, which includes asking for a new calibration.</summary>
    /// <param name="problem">The problem.</param>
    /// <returns>The text, or null for <see cref="MountCalibrationProblem.None"/>.</returns>
    public static string? Text(this MountCalibrationProblem problem) => problem switch
    {
        MountCalibrationProblem.PierSideChanged => Texts.Get("CalibrationPierSide"),
        MountCalibrationProblem.DeclinationChanged => Texts.Format("CalibrationDeclination", MountCalibration.MaxDeclinationChange),
        MountCalibrationProblem.PointingUnknown => Texts.Get("CalibrationPointingUnknown"),
        MountCalibrationProblem.MoveMethodChanged => Texts.Get("CalibrationMoveMethod"),
        _ => null,
    };
}

/// <summary>
/// How the star moves on screen when each mount axis is driven in the positive direction at
/// <see cref="Rate"/>, learned by pulsing each axis and watching the star (like autoguider calibration).
/// JSON has the Swift shape: <c>responses</c> is a flat array <c>[axis, point, axis, point]</c>.
/// </summary>
public sealed record MountCalibration
{
    /// <summary>
    /// The change of declination, in degrees, beyond which the calibration no longer counts. A turn of the right
    /// ascension axis moves the star in proportion to the cosine of the declination. Within 5 degrees that changes by at
    /// most a quarter up to declination 70, which recentering corrects by measuring again after each move. Nearer the pole
    /// it changes faster; there recentering may stop as not converging.
    /// </summary>
    public const double MaxDeclinationChange = 5;

    /// <summary>Backing store of <see cref="Responses"/>: a read-only wrapper around a private copy.</summary>
    private readonly IReadOnlyDictionary<MountAxis, Point2> responses =
        new System.Collections.ObjectModel.ReadOnlyDictionary<MountAxis, Point2>(new Dictionary<MountAxis, Point2>());

    /// <summary>Creates a calibration.</summary>
    /// <param name="responses">Image pixels per second for each axis at <paramref name="rate"/>; copied.</param>
    /// <param name="rate">The slew rate used, 1 to 9.</param>
    /// <param name="zoom">Camera zoom at calibration time; positive.</param>
    /// <param name="lens">Camera lens at calibration time.</param>
    /// <param name="date">When it was calibrated.</param>
    /// <param name="backlash">The slack of each axis in arcseconds, 0 or more, or null when not measured; copied.</param>
    /// <exception cref="ArgumentNullException">When <paramref name="responses"/> is null.</exception>
    public MountCalibration(Dictionary<MountAxis, Point2> responses, int rate, double zoom, CameraLens lens, DateTimeOffset date,
        IReadOnlyDictionary<MountAxis, double>? backlash = null)
    {
        Backlash = backlash;
        Responses = responses;
        Rate = rate;
        Zoom = zoom;
        Lens = lens;
        Date = date;
    }

    /// <summary>
    /// Used by the JSON reader, which then sets every property; going through setters lets
    /// <see cref="JsonRequiredAttribute"/> reject a missing key and the null guard reject a null, as Swift does.
    /// </summary>
    [JsonConstructor]
    private MountCalibration() { }

    /// <summary>Creates a calibration dated now.</summary>
    /// <param name="responses">Image pixels per second for each axis at <paramref name="rate"/>.</param>
    /// <param name="rate">The slew rate used, 1 to 9.</param>
    /// <param name="zoom">Camera zoom at calibration time; positive.</param>
    /// <param name="lens">Camera lens at calibration time.</param>
    /// <exception cref="ArgumentNullException">When <paramref name="responses"/> is null.</exception>
    public MountCalibration(Dictionary<MountAxis, Point2> responses, int rate, double zoom, CameraLens lens)
        : this(responses, rate, zoom, lens, DateTimeOffset.UtcNow) { }

    /// <summary>Image pixels per second for each axis at <see cref="Rate"/>. Copied on set; read-only.</summary>
    /// <exception cref="ArgumentNullException">When set to null (also when the JSON value is null).</exception>
    [JsonRequired]
    [JsonConverter(typeof(MountResponsesJsonConverter))]
    public IReadOnlyDictionary<MountAxis, Point2> Responses
    {
        get => responses;
        init => responses = new System.Collections.ObjectModel.ReadOnlyDictionary<MountAxis, Point2>(
            new Dictionary<MountAxis, Point2>(value ?? throw new ArgumentNullException(nameof(value))));
    }

    /// <summary>The slew rate used, 1 to 9.</summary>
    [JsonRequired]
    public int Rate { get; init; }

    /// <summary>Camera zoom at calibration time; pixel scale changes with zoom.</summary>
    [JsonRequired]
    public double Zoom { get; init; }

    /// <summary>Camera lens at calibration time.</summary>
    [JsonRequired]
    public CameraLens Lens { get; init; }

    /// <summary>When it was calibrated.</summary>
    [JsonRequired]
    public DateTimeOffset Date { get; init; }

    /// <summary>Backs <see cref="Backlash"/>: a read-only wrapper around a private copy, or null.</summary>
    private readonly IReadOnlyDictionary<MountAxis, double>? backlash;

    /// <summary>
    /// How far each axis turns after a reversal before the star follows, in arcseconds at the speeds of
    /// <see cref="SlewRate"/>; 0 when too little to matter. An axis that is missing, or null: not measured. Copied on set.
    /// </summary>
    [JsonConverter(typeof(MountBacklashJsonConverter))]
    public IReadOnlyDictionary<MountAxis, double>? Backlash
    {
        get => backlash;
        init => backlash = value is null ? null
            : new System.Collections.ObjectModel.ReadOnlyDictionary<MountAxis, double>(new Dictionary<MountAxis, double>(value));
    }

    /// <summary>Where the mount pointed when it was calibrated; null when it did not say.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MountPointing? Pointing { get; init; }

    /// <summary>Whether it was calibrated with pulse guiding rather than axis moves.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsPulseGuided { get; init; }

    /// <summary>Whether the calibration fits the mount as it is now.</summary>
    /// <param name="now">Where the mount points; null when the mount does not say, and then only the way of moving counts.</param>
    /// <param name="pulseGuiding">Whether the mount is moved by pulse guiding.</param>
    /// <returns>The problem, or None. A side of the pier that is unknown, then or now, is not a problem.</returns>
    public MountCalibrationProblem ProblemAt(MountPointing? now, bool pulseGuiding)
    {
        if (pulseGuiding != IsPulseGuided) return MountCalibrationProblem.MoveMethodChanged;
        if (now is null) return MountCalibrationProblem.None;
        if (Pointing is not { } then) return MountCalibrationProblem.PointingUnknown;
        if (now.PierSide != MountPierSide.Unknown && then.PierSide != MountPierSide.Unknown && now.PierSide != then.PierSide)
            return MountCalibrationProblem.PierSideChanged;
        return Math.Abs(now.Declination - then.Declination) <= MaxDeclinationChange
            ? MountCalibrationProblem.None : MountCalibrationProblem.DeclinationChanged;
    }

    /// <summary>
    /// Responses scaled to the current zoom (Swift's <c>responses(zoom:lens:)</c>; renamed because C#
    /// cannot overload a property name).
    /// </summary>
    /// <param name="currentZoom">The current zoom.</param>
    /// <param name="currentLens">The current lens.</param>
    /// <returns>The scaled responses, or null if the lens changed (unknown scale) or the calibration zoom is not positive.</returns>
    public Dictionary<MountAxis, Point2>? ScaledResponses(double currentZoom, CameraLens currentLens)
    {
        if (currentLens != Lens || !(Zoom > 0)) return null;
        double k = currentZoom / Zoom;
        return Responses.ToDictionary(kv => kv.Key, kv => kv.Value * k);
    }

    /// <summary>The axis move that best pushes the star in a screen direction.</summary>
    /// <param name="direction">The wanted screen direction (image coordinates, y down).</param>
    /// <returns>The axis and the direction along it; azimuth positive when there are no responses.</returns>
    public (MountAxis Axis, MoveDirection Direction) AxisMove(Point2 direction)
    {
        var best = (Axis: MountAxis.Azimuth, Direction: MoveDirection.Positive, Dot: double.NegativeInfinity);
        foreach (var (axis, r) in Responses)
        {
            double len = Math.Max(r.Length, 1e-9);
            double dot = (r.X * direction.X + r.Y * direction.Y) / len;
            if (Math.Abs(dot) > Math.Abs(best.Dot) || double.IsNegativeInfinity(best.Dot))
                best = (axis, dot >= 0 ? MoveDirection.Positive : MoveDirection.Negative, dot);
        }
        return (best.Axis, best.Direction);
    }

    /// <summary>Two axes moving the star along (nearly) the same line cannot center it.</summary>
    [JsonIgnore]
    public bool IsUsable
    {
        get
        {
            if (!Responses.TryGetValue(MountAxis.Azimuth, out var a) || !Responses.TryGetValue(MountAxis.Altitude, out var b)) return false;
            double la = a.Length, lb = b.Length;
            if (!(la > 0 && lb > 0)) return false;
            // The cross product is x1*y2 - y1*x2; more than 0.3 of the product of lengths is about 17 degrees apart.
            return Math.Abs(a.X * b.Y - a.Y * b.X) / (la * lb) > 0.3;
        }
    }

    /// <summary>Value equality that compares the responses and the backlash by content, as Swift's dictionary equality does.</summary>
    /// <param name="other">The other calibration.</param>
    /// <returns>True when all fields are equal and both dictionaries hold the same entries.</returns>
    public bool Equals(MountCalibration? other) =>
        other is not null && Rate == other.Rate && Zoom.Equals(other.Zoom) && Lens == other.Lens && Date == other.Date
        && Pointing == other.Pointing && IsPulseGuided == other.IsPulseGuided
        && Responses.Count == other.Responses.Count
        && Responses.All(kv => other.Responses.TryGetValue(kv.Key, out var v) && v == kv.Value)
        && Backlash?.Count == other.Backlash?.Count
        && (Backlash is null || Backlash.All(kv => other.Backlash!.TryGetValue(kv.Key, out double v) && v.Equals(kv.Value)));

    /// <summary>Hash consistent with <see cref="Equals(MountCalibration?)"/>.</summary>
    /// <returns>The hash code.</returns>
    public override int GetHashCode() =>
        HashCode.Combine(Rate, Zoom, Lens, Date, Responses.Aggregate(0, (h, kv) => h ^ HashCode.Combine(kv.Key, kv.Value)));
}

/// <summary>Reads and writes mount responses as Swift's flat array <c>[axis, point, ...]</c>; null is rejected.</summary>
public sealed class MountResponsesJsonConverter : JsonConverter<IReadOnlyDictionary<MountAxis, Point2>>
{
    /// <summary>The flat-array reader and writer shared with other Swift dictionaries.</summary>
    private static readonly SwiftDictionaryConverter<MountAxis, Point2> Inner = new();

    /// <summary>Also called for JSON null, so null is rejected with a <see cref="JsonException"/>.</summary>
    public override bool HandleNull => true;

    /// <summary>Reads <c>[k1, v1, k2, v2]</c>.</summary>
    /// <param name="reader">The reader, positioned at the array start.</param>
    /// <param name="typeToConvert">Ignored.</param>
    /// <param name="options">Options used for keys and values.</param>
    /// <returns>The responses (empty for <c>[]</c>).</returns>
    /// <exception cref="JsonException">When the value is null or not an array, the array has an odd length, or an element is invalid.</exception>
    public override IReadOnlyDictionary<MountAxis, Point2> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) throw new JsonException("Mount responses must not be null.");
        return Inner.Read(ref reader, typeof(Dictionary<MountAxis, Point2>), options);
    }

    /// <summary>Writes axes and responses alternately.</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The responses.</param>
    /// <param name="options">Options used for keys and values.</param>
    public override void Write(Utf8JsonWriter writer, IReadOnlyDictionary<MountAxis, Point2> value, JsonSerializerOptions options) =>
        Inner.Write(writer, new Dictionary<MountAxis, Point2>(value), options);
}

/// <summary>Reads and writes the backlash as Swift's flat array <c>[axis, arcseconds, ...]</c>.</summary>
public sealed class MountBacklashJsonConverter : JsonConverter<IReadOnlyDictionary<MountAxis, double>>
{
    /// <summary>The flat-array reader and writer shared with other Swift dictionaries.</summary>
    private static readonly SwiftDictionaryConverter<MountAxis, double> Inner = new();

    /// <summary>Reads <c>[k1, v1, k2, v2]</c>.</summary>
    /// <param name="reader">The reader, positioned at the array start.</param>
    /// <param name="typeToConvert">Ignored.</param>
    /// <param name="options">Options used for keys and values.</param>
    /// <returns>The backlash by axis (empty for <c>[]</c>).</returns>
    /// <exception cref="JsonException">When the value is not an array, the array has an odd length, or an element is invalid.</exception>
    public override IReadOnlyDictionary<MountAxis, double> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        Inner.Read(ref reader, typeof(Dictionary<MountAxis, double>), options);

    /// <summary>Writes axes and arcseconds alternately.</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The backlash by axis.</param>
    /// <param name="options">Options used for keys and values.</param>
    public override void Write(Utf8JsonWriter writer, IReadOnlyDictionary<MountAxis, double> value, JsonSerializerOptions options) =>
        Inner.Write(writer, new Dictionary<MountAxis, double>(value), options);
}

/// <summary>
/// Where an axis's gears stand within their slack (backlash), worked out from the moves that were sent. After a
/// reversal the motor first turns through the slack, and only then does the star follow. The place is kept as a
/// range, because it is unknown until a move has been long enough to cross the slack. Mutable, unlike Swift's struct;
/// not thread-safe.
/// </summary>
public sealed class GearPlay
{
    /// <summary>How fast a tracking mount may turn an axis by itself, in arcseconds per second (the sky's speed).</summary>
    private const double TrackingSpeed = 15.041;

    /// <summary>The place is at least this: 0 when the gears push the negative way, <see cref="Width"/> the positive way.</summary>
    private double low;

    /// <summary>The place is at most this, 0 to <see cref="Width"/>.</summary>
    private double high;

    /// <summary>The speed the motor is driven at, arcseconds per second (negative the negative way).</summary>
    private double speed;

    /// <summary>The time up to which the range is worked out, seconds.</summary>
    private double time;

    /// <summary>Gears that may stand anywhere in their slack.</summary>
    /// <param name="width">The slack in arcseconds; anything but a finite number above 0 (a damaged file) counts as none.</param>
    /// <param name="time">The time now, seconds.</param>
    public GearPlay(double width, double time)
    {
        Width = double.IsFinite(width) && width > 0 ? width : 0;
        high = Width;
        this.time = time;
    }

    /// <summary>The slack in arcseconds, 0 or more.</summary>
    public double Width { get; }

    /// <summary>Whether the place is too uncertain to rely on the slack that <see cref="Slack"/> gives.</summary>
    public bool IsUncertain => high - low > Width / 2;

    /// <summary>Brings the place up to date and notes the motor's new speed.</summary>
    /// <param name="newSpeed">Arcseconds per second from now on, negative the negative way; 0 is stopped.</param>
    /// <param name="now">The time, seconds.</param>
    /// <param name="tracking">Whether the mount may be tracking, which slowly turns the axis either way.</param>
    public void Drive(double newSpeed, double now, bool tracking)
    {
        double elapsed = Math.Max(now - time, 0);
        double drift = tracking ? TrackingSpeed * elapsed : 0;
        low = Math.Clamp(low + speed * elapsed - drift, 0, Width);
        high = Math.Clamp(high + speed * elapsed + drift, 0, Width);
        speed = newSpeed;
        time = now;
    }

    /// <summary>The gears are known to push one way, because the star followed a move that way.</summary>
    /// <param name="direction">The way of that move.</param>
    public void Engage(MoveDirection direction)
    {
        low = direction == MoveDirection.Positive ? Width : 0;
        high = low;
    }

    /// <summary>How far the axis certainly has to turn before the star follows.</summary>
    /// <param name="direction">The way it is about to turn.</param>
    /// <returns>Arcseconds, 0 to <see cref="Width"/>.</returns>
    public double Slack(MoveDirection direction) => direction == MoveDirection.Positive ? Width - high : low;
}

/// <summary>One timed axis move.</summary>
/// <param name="Axis">The axis to move.</param>
/// <param name="Direction">The direction along it.</param>
/// <param name="Rate">The slew rate, 1 to 9.</param>
/// <param name="Duration">How long, in seconds.</param>
public sealed record MountPulse(MountAxis Axis, MoveDirection Direction, int Rate, double Duration);

/// <summary>Plans the pulses that bring a star back to the frame center, and checks what they did.</summary>
public static class RecenterPlanner
{
    /// <summary>
    /// How far a star moved in a way that the pulses sent cannot explain: against the pulse of an axis, or along an axis
    /// that got none. A star that lags behind, as while the gears cross their slack, or that goes further than planned
    /// does not count.
    /// </summary>
    /// <param name="moved">How the star moved, pixels.</param>
    /// <param name="sent">The pulses, as signed seconds at the rate of the responses; an axis that is missing got none.</param>
    /// <param name="responses">Pixels/second per axis.</param>
    /// <returns>Pixels, 0 or more; 0 when a response is missing or the axes are parallel.</returns>
    public static double Astray(Point2 moved, IReadOnlyDictionary<MountAxis, double> sent, IReadOnlyDictionary<MountAxis, Point2> responses)
    {
        if (Solve(moved, responses) is not { } seen) return 0;
        return Math.Max(Wrong(MountAxis.Azimuth, seen.Azimuth), Wrong(MountAxis.Altitude, seen.Altitude));

        double Wrong(MountAxis axis, double seconds)
        {
            double asked = sent.GetValueOrDefault(axis);
            double wrong = asked == 0 ? Math.Abs(seconds) : Math.Max(0, -seconds * Math.Sign(asked));
            return wrong * responses[axis].Length;
        }
    }

    /// <summary>Pulses that move the star by <c>-offset</c> (back to the frame center).</summary>
    /// <param name="offset">Star offset from the frame center, pixels.</param>
    /// <param name="responses">Pixels/second per axis at <paramref name="referenceRate"/>.</param>
    /// <param name="referenceRate">The rate the responses were measured at.</param>
    /// <param name="maxRate">Fastest rate to use (fine pointing near the center wants slow rates). Default 6.</param>
    /// <param name="minPulse">Preferred shortest pulse; shorter moves drop to a slower rate. Default 0.4 s.</param>
    /// <param name="maxPulse">Longest pulse at the speeds of <see cref="SlewRate"/>, longer on a slower mount; bigger moves take several iterations. Default 2.0 s.</param>
    /// <param name="speedOf">The mount's real speed for an axis and a rate, arcsec/s, 0 when it cannot; null for the speeds of <see cref="SlewRate"/>.</param>
    /// <returns>Zero, one or two pulses (azimuth first); empty when a response is missing or the axes are parallel.</returns>
    public static IReadOnlyList<MountPulse> Plan(
        Point2 offset, IReadOnlyDictionary<MountAxis, Point2> responses, int referenceRate,
        int maxRate = 6, double minPulse = 0.4, double maxPulse = 2.0, Func<MountAxis, int, double>? speedOf = null)
    {
        speedOf ??= static (_, rate) => SlewRate.Speed(rate);
        if (Solve(offset * -1, responses) is not { } seconds) return Array.Empty<MountPulse>();
        var times = new[] { (MountAxis.Azimuth, seconds.Azimuth), (MountAxis.Altitude, seconds.Altitude) };
        var pulses = new List<MountPulse>();
        foreach (var (axis, t) in times)
        {
            double refSpeed = speedOf(axis, referenceRate);
            int chosen = 0;
            for (int rate = maxRate; rate >= 1; rate--)
            {
                if (!(speedOf(axis, rate) > 0)) continue; // the mount cannot move at this rate
                chosen = rate;
                if (Math.Abs(t) * refSpeed / speedOf(axis, rate) >= minPulse) break;
            }
            if (chosen == 0) continue;
            double speed = speedOf(axis, chosen);
            double duration = Math.Abs(t) * refSpeed / speed;
            if (!(duration >= 0.05)) continue; // less than 50 ms at the slowest rate
            duration = Math.Min(duration, maxPulse * SlewRate.Stretch(chosen, speed));
            pulses.Add(new MountPulse(axis, t >= 0 ? MoveDirection.Positive : MoveDirection.Negative, chosen, duration));
        }
        return pulses;
    }

    /// <summary>How long each axis has to run to move the star by a shift.</summary>
    /// <param name="shift">The shift, pixels.</param>
    /// <param name="responses">Pixels/second per axis.</param>
    /// <returns>Signed seconds, or null when a response is missing or the axes are parallel.</returns>
    private static (double Azimuth, double Altitude)? Solve(Point2 shift, IReadOnlyDictionary<MountAxis, Point2> responses)
    {
        if (!responses.TryGetValue(MountAxis.Azimuth, out var ra) || !responses.TryGetValue(MountAxis.Altitude, out var rb)) return null;
        double det = Cross(ra, rb);
        return Math.Abs(det) > 1e-9 ? (Cross(shift, rb) / det, Cross(ra, shift) / det) : null;
    }

    /// <summary>Two-dimensional cross product, x1*y2 - y1*x2.</summary>
    /// <param name="a">First vector.</param>
    /// <param name="b">Second vector.</param>
    /// <returns>The signed area of the parallelogram.</returns>
    private static double Cross(Point2 a, Point2 b) => a.X * b.Y - a.Y * b.X;
}

/// <summary>Which case a <see cref="MountConnection"/> is.</summary>
public enum MountConnectionKind
{
    /// <summary>Not connected.</summary>
    Disconnected,

    /// <summary>Connecting.</summary>
    Connecting,

    /// <summary>Connected; the text holds a description such as firmware versions.</summary>
    Connected,

    /// <summary>The connection dropped by itself; trying again (the text has the reason and progress).</summary>
    Reconnecting,

    /// <summary>Failed; the text holds the reason.</summary>
    Failed,
}

/// <summary>
/// The mount connection state (Swift enum with payloads). JSON is Swift's <c>{"connected":{"_0":"text"}}</c>
/// and <c>{"disconnected":{}}</c>.
/// </summary>
[JsonConverter(typeof(MountConnectionJsonConverter))]
public sealed record MountConnection
{
    /// <summary>Creates a value; use the static members.</summary>
    /// <param name="kind">The case.</param>
    /// <param name="text">The payload for Connected, Reconnecting and Failed; null otherwise.</param>
    private MountConnection(MountConnectionKind kind, string? text)
    {
        Kind = kind;
        Text = text;
    }

    /// <summary>Which case this is.</summary>
    public MountConnectionKind Kind { get; }

    /// <summary>The payload text; null for Disconnected and Connecting.</summary>
    public string? Text { get; }

    /// <summary>Not connected.</summary>
    public static MountConnection Disconnected { get; } = new(MountConnectionKind.Disconnected, null);

    /// <summary>Connecting.</summary>
    public static MountConnection Connecting { get; } = new(MountConnectionKind.Connecting, null);

    /// <summary>Connected.</summary>
    /// <param name="description">Description such as firmware versions.</param>
    /// <returns>The value.</returns>
    public static MountConnection Connected(string description) => new(MountConnectionKind.Connected, description);

    /// <summary>The connection dropped by itself; trying again.</summary>
    /// <param name="reason">The reason and progress.</param>
    /// <returns>The value.</returns>
    public static MountConnection Reconnecting(string reason) => new(MountConnectionKind.Reconnecting, reason);

    /// <summary>The connection failed.</summary>
    /// <param name="reason">The reason.</param>
    /// <returns>The value.</returns>
    public static MountConnection Failed(string reason) => new(MountConnectionKind.Failed, reason);

    /// <summary>True when connected.</summary>
    [JsonIgnore]
    public bool IsConnected => Kind == MountConnectionKind.Connected;

    /// <summary>Builds a value from a case and payload (used by the JSON converter).</summary>
    /// <param name="kind">The case.</param>
    /// <param name="text">The payload; ignored for cases without one.</param>
    /// <returns>The value.</returns>
    internal static MountConnection From(MountConnectionKind kind, string? text) => kind switch
    {
        MountConnectionKind.Disconnected => Disconnected,
        MountConnectionKind.Connecting => Connecting,
        _ => new MountConnection(kind, text),
    };
}

/// <summary>Reads and writes <see cref="MountConnection"/> in Swift's Codable shape.</summary>
public sealed class MountConnectionJsonConverter : JsonConverter<MountConnection>
{
    /// <summary>Reads <c>{"case":{...}}</c>.</summary>
    /// <param name="reader">The reader, positioned at the object start.</param>
    /// <param name="typeToConvert">Ignored.</param>
    /// <param name="options">Ignored.</param>
    /// <returns>The value.</returns>
    /// <exception cref="JsonException">When the shape is wrong, the case is unknown or a payload is missing.</exception>
    public override MountConnection Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var (name, payload) = SwiftCaseJson.ReadCase(ref reader);
        if (!Enum.TryParse<MountConnectionKind>(name, ignoreCase: true, out var kind) || !Enum.IsDefined(kind))
            throw new JsonException($"Unknown connection case '{name}'.");
        bool hasText = kind is MountConnectionKind.Connected or MountConnectionKind.Reconnecting or MountConnectionKind.Failed;
        return MountConnection.From(kind, hasText ? SwiftCaseJson.String(payload, "_0") : null);
    }

    /// <summary>Writes <c>{"case":{...}}</c>.</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The value.</param>
    /// <param name="options">Ignored.</param>
    public override void Write(Utf8JsonWriter writer, MountConnection value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WritePropertyName(SwiftCaseJson.CaseName(value.Kind.ToString()));
        writer.WriteStartObject();
        if (value.Text is not null) writer.WriteString("_0", value.Text);
        writer.WriteEndObject();
        writer.WriteEndObject();
    }
}

/// <summary>Which case a <see cref="MountActivity"/> is.</summary>
public enum MountActivityKind
{
    /// <summary>Doing nothing.</summary>
    Idle,

    /// <summary>Jogging.</summary>
    Jogging,

    /// <summary>Calibrating; the text says what is being done.</summary>
    Calibrating,

    /// <summary>Recentering; the iteration counts up from 1.</summary>
    Recentering,

    /// <summary>Looking for a star that has left the field: step of count places tried.</summary>
    Searching,

    /// <summary>Going to a star by name; the text holds the name.</summary>
    Slewing,
}

/// <summary>
/// What the mount is doing (Swift enum with payloads). JSON is Swift's, for example
/// <c>{"searching":{"step":2,"of":9}}</c>, <c>{"recentering":{"iteration":3}}</c> and <c>{"slewing":{"_0":"Vega"}}</c>.
/// </summary>
[JsonConverter(typeof(MountActivityJsonConverter))]
public sealed record MountActivity
{
    /// <summary>Creates a value; use the static members.</summary>
    /// <param name="kind">The case.</param>
    /// <param name="text">The payload of Calibrating and Slewing; null otherwise.</param>
    /// <param name="number">Iteration (Recentering) or step (Searching); 0 otherwise.</param>
    /// <param name="of">Places in a search (Searching); 0 otherwise.</param>
    private MountActivity(MountActivityKind kind, string? text, int number, int of)
    {
        Kind = kind;
        Text = text;
        Number = number;
        Of = of;
    }

    /// <summary>Which case this is.</summary>
    public MountActivityKind Kind { get; }

    /// <summary>The payload text of Calibrating and Slewing; null otherwise.</summary>
    public string? Text { get; }

    /// <summary>The iteration of Recentering or the step of Searching; 0 otherwise.</summary>
    public int Number { get; }

    /// <summary>The number of places in a Searching activity; 0 otherwise.</summary>
    public int Of { get; }

    /// <summary>Doing nothing.</summary>
    public static MountActivity Idle { get; } = new(MountActivityKind.Idle, null, 0, 0);

    /// <summary>Jogging.</summary>
    public static MountActivity Jogging { get; } = new(MountActivityKind.Jogging, null, 0, 0);

    /// <summary>Calibrating.</summary>
    /// <param name="what">What is being done.</param>
    /// <returns>The value.</returns>
    public static MountActivity Calibrating(string what) => new(MountActivityKind.Calibrating, what, 0, 0);

    /// <summary>Recentering.</summary>
    /// <param name="iteration">The iteration, counting from 1.</param>
    /// <returns>The value.</returns>
    public static MountActivity Recentering(int iteration) => new(MountActivityKind.Recentering, null, iteration, 0);

    /// <summary>Looking for a star that has left the field.</summary>
    /// <param name="step">Which place is being tried.</param>
    /// <param name="of">How many places there are.</param>
    /// <returns>The value.</returns>
    public static MountActivity Searching(int step, int of) => new(MountActivityKind.Searching, null, step, of);

    /// <summary>Going to a star by name.</summary>
    /// <param name="name">The star's name.</param>
    /// <returns>The value.</returns>
    public static MountActivity Slewing(string name) => new(MountActivityKind.Slewing, name, 0, 0);
}

/// <summary>Reads and writes <see cref="MountActivity"/> in Swift's Codable shape.</summary>
public sealed class MountActivityJsonConverter : JsonConverter<MountActivity>
{
    /// <summary>Reads <c>{"case":{...}}</c>.</summary>
    /// <param name="reader">The reader, positioned at the object start.</param>
    /// <param name="typeToConvert">Ignored.</param>
    /// <param name="options">Ignored.</param>
    /// <returns>The value.</returns>
    /// <exception cref="JsonException">When the shape is wrong, the case is unknown or a payload is missing.</exception>
    public override MountActivity Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var (name, p) = SwiftCaseJson.ReadCase(ref reader);
        if (!Enum.TryParse<MountActivityKind>(name, ignoreCase: true, out var kind) || !Enum.IsDefined(kind))
            throw new JsonException($"Unknown activity case '{name}'.");
        return kind switch
        {
            MountActivityKind.Idle => MountActivity.Idle,
            MountActivityKind.Jogging => MountActivity.Jogging,
            MountActivityKind.Calibrating => MountActivity.Calibrating(SwiftCaseJson.String(p, "_0")),
            MountActivityKind.Recentering => MountActivity.Recentering(SwiftCaseJson.Int(p, "iteration")),
            MountActivityKind.Searching => MountActivity.Searching(SwiftCaseJson.Int(p, "step"), SwiftCaseJson.Int(p, "of")),
            _ => MountActivity.Slewing(SwiftCaseJson.String(p, "_0")),
        };
    }

    /// <summary>Writes <c>{"case":{...}}</c>.</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The value.</param>
    /// <param name="options">Ignored.</param>
    public override void Write(Utf8JsonWriter writer, MountActivity value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WritePropertyName(SwiftCaseJson.CaseName(value.Kind.ToString()));
        writer.WriteStartObject();
        switch (value.Kind)
        {
            case MountActivityKind.Calibrating:
            case MountActivityKind.Slewing:
                writer.WriteString("_0", value.Text);
                break;
            case MountActivityKind.Recentering:
                writer.WriteNumber("iteration", value.Number);
                break;
            case MountActivityKind.Searching:
                writer.WriteNumber("step", value.Number);
                writer.WriteNumber("of", value.Of);
                break;
        }
        writer.WriteEndObject();
        writer.WriteEndObject();
    }
}

/// <summary>Helpers shared by the converters of Swift enums with associated values (<c>{"case":{label: value}}</c>).</summary>
internal static class SwiftCaseJson
{
    /// <summary>Lower-cases the first letter of a C# case name to give the Swift case name.</summary>
    /// <param name="name">The C# member name.</param>
    /// <returns>The Swift case name.</returns>
    public static string CaseName(string name) => char.ToLowerInvariant(name[0]) + name[1..];

    /// <summary>Reads an object with exactly one property and returns its name and value.</summary>
    /// <param name="reader">The reader, positioned at the object start.</param>
    /// <returns>The case name and its payload object.</returns>
    /// <exception cref="JsonException">When the value is not an object with exactly one property whose value is an object.</exception>
    public static (string Name, JsonElement Payload) ReadCase(ref Utf8JsonReader reader)
    {
        var e = JsonElement.ParseValue(ref reader);
        if (e.ValueKind != JsonValueKind.Object) throw new JsonException("An enum with a payload must be a JSON object.");
        var props = e.EnumerateObject().ToArray();
        if (props.Length != 1 || props[0].Value.ValueKind != JsonValueKind.Object)
            throw new JsonException("An enum with a payload must be an object with exactly one case holding an object.");
        return (props[0].Name, props[0].Value);
    }

    /// <summary>Reads a required string field.</summary>
    /// <param name="payload">The payload object.</param>
    /// <param name="key">The field name.</param>
    /// <returns>The string.</returns>
    /// <exception cref="JsonException">When the field is missing or not a string.</exception>
    public static string String(JsonElement payload, string key) =>
        payload.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()!
            : throw new JsonException($"Missing or invalid string '{key}'.");

    /// <summary>Reads a required integer field.</summary>
    /// <param name="payload">The payload object.</param>
    /// <param name="key">The field name.</param>
    /// <returns>The integer.</returns>
    /// <exception cref="JsonException">When the field is missing or not an integer.</exception>
    public static int Int(JsonElement payload, string key) =>
        payload.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i)
            ? i
            : throw new JsonException($"Missing or invalid integer '{key}'.");
}

/// <summary>How far a stop has come.</summary>
public enum MountStopping
{
    /// <summary>No stop is under way.</summary>
    None,

    /// <summary>The mount was told to stop and has not answered yet.</summary>
    Asked,

    /// <summary>The mount did not confirm that it stopped, so it may still be moving.</summary>
    NotConfirmed,
}

/// <summary>The mount state shown in the UI.</summary>
public sealed record MountState
{
    /// <summary>The connection state.</summary>
    public MountConnection Connection { get; init; } = MountConnection.Disconnected;

    /// <summary>Simulated mount (drives the simulated star) instead of a real one.</summary>
    public bool IsSimulated { get; init; }

    /// <summary>What the mount is doing.</summary>
    public MountActivity Activity { get; init; } = MountActivity.Idle;

    /// <summary>Whether a calibration is available that fits the mount as it is now.</summary>
    public bool IsCalibrated { get; init; }

    /// <summary>Why the calibration there is no longer fits, so that a new one is needed; None also when there is none.</summary>
    public MountCalibrationProblem CalibrationProblem { get; init; }

    /// <summary>The mount should follow the stars but says that it does not.</summary>
    public bool IsTrackingLost { get; init; }

    /// <summary>Whether the mount can move both axes at the speed the app calibrates with, by the method in use.</summary>
    public bool CanMoveAxes { get; init; } = true;

    /// <summary>The driver cannot move the axes at the speed needed, but it can pulse guide.</summary>
    public bool OffersPulseGuiding { get; init; }

    /// <summary>The mount is moved by pulse guiding.</summary>
    public bool UsesPulseGuiding { get; init; }

    /// <summary>The connection was lost while the mount moved, and no stop has been confirmed since.</summary>
    public bool WasLostWhileMoving { get; init; }

    /// <summary>Whether a stop is still to be confirmed. The mount stands still only when this is None and <see cref="Activity"/> is idle.</summary>
    public MountStopping Stopping { get; init; }

    /// <summary>The app may not recenter by itself, because the mount was stopped. It stays so until the user turns that on again.</summary>
    public bool IsAutoRecenterStopped { get; init; }

    /// <summary>Why the mount was stopped, as a whole sentence; null once the user has given another command.</summary>
    public string? StopReason { get; init; }

    /// <summary>Whether the mount keeps the star centered by itself.</summary>
    public bool KeepCentered { get; init; }

    /// <summary>The rate used for jogging, 1 to 9. Default 3.</summary>
    public int JogRate { get; init; } = 3;

    /// <summary>A notice such as the last error or a tracking hint; null when none.</summary>
    public string? Message { get; init; }
}

/// <summary>One line of the mount's protocol log (diagnostics).</summary>
public sealed record MountLogEntry
{
    /// <summary>The kind of a log line (Swift's nested <c>Kind</c>; renamed because C# forbids a property with its nested type's name).</summary>
    [JsonConverter(typeof(RawValueEnumConverter<LineKind>))]
    public enum LineKind
    {
        /// <summary>Sent to the mount.</summary>
        Sent,

        /// <summary>Received from the mount.</summary>
        Received,

        /// <summary>Echo of a sent packet.</summary>
        Echo,

        /// <summary>Information.</summary>
        Info,

        /// <summary>An error.</summary>
        Error,
    }

    /// <summary>Creates a log line.</summary>
    /// <param name="id">Identifier, unique within a log.</param>
    /// <param name="time">When it happened.</param>
    /// <param name="kind">The kind of line.</param>
    /// <param name="text">The text.</param>
    [JsonConstructor]
    public MountLogEntry(int id, DateTimeOffset time, LineKind kind, string text)
    {
        Id = id;
        Time = time;
        Kind = kind;
        Text = text;
    }

    /// <summary>Creates a log line stamped now.</summary>
    /// <param name="id">Identifier, unique within a log.</param>
    /// <param name="kind">The kind of line.</param>
    /// <param name="text">The text.</param>
    public MountLogEntry(int id, LineKind kind, string text) : this(id, DateTimeOffset.UtcNow, kind, text) { }

    /// <summary>Identifier, unique within a log.</summary>
    public int Id { get; init; }

    /// <summary>When it happened.</summary>
    public DateTimeOffset Time { get; init; }

    /// <summary>The kind of line.</summary>
    public LineKind Kind { get; init; }

    /// <summary>The text.</summary>
    public string Text { get; init; }
}
