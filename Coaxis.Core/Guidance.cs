// Coaxis.Core/Guidance.cs
// Purpose:
//   Collimation guidance (port of Guidance.swift): the three screws of a mirror, the screw calibration
//   and the wizard that learns it, the solver that turns the measured error into screw turns, the
//   detector that decides when the scope is collimated, and the guidance state shown by the UI.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Coaxis.Core;

// MARK: - Screws

/// <summary>
/// The three collimation screws of a <see cref="Mirror"/>. The user picks any screw as A; B and C follow clockwise
/// as the user looks at them: from the front for the secondary, from behind for the primary. Ordered A &lt; B &lt; C (Swift compares the
/// raw values, which sort the same way). JSON is the raw value (<c>"a"</c>, <c>"b"</c>, <c>"c"</c>).
/// </summary>
[JsonConverter(typeof(RawValueEnumConverter<ScrewID>))]
public enum ScrewID
{
    /// <summary>The screw the user calls A.</summary>
    A,

    /// <summary>The next screw clockwise from A.</summary>
    B,

    /// <summary>The next screw clockwise from B.</summary>
    C,
}

/// <summary>Members of <see cref="ScrewID"/> (Swift's computed properties and <c>allCases</c>).</summary>
public static class ScrewIDs
{
    /// <summary>All screws in order A, B, C.</summary>
    public static IReadOnlyList<ScrewID> AllCases { get; } = new[] { ScrewID.A, ScrewID.B, ScrewID.C };

    /// <summary>The identifier, which is the raw value.</summary>
    /// <param name="screw">The screw.</param>
    /// <returns>"a", "b" or "c".</returns>
    public static string Id(this ScrewID screw) => screw switch
    {
        ScrewID.A => "a",
        ScrewID.B => "b",
        _ => "c",
    };

    /// <summary>The label shown to the user.</summary>
    /// <param name="screw">The screw.</param>
    /// <returns>"A", "B" or "C".</returns>
    public static string Label(this ScrewID screw) => screw.Id().ToUpperInvariant();

    /// <summary>The screw calibrated after this one.</summary>
    /// <param name="screw">The screw.</param>
    /// <returns>B after A, C after B, null after C.</returns>
    public static ScrewID? Next(this ScrewID screw) => screw switch
    {
        ScrewID.A => ScrewID.B,
        ScrewID.B => ScrewID.C,
        _ => null,
    };
}

/// <summary>The 2-D cross product (Swift's <c>Point2.cross</c> extension, declared in Guidance.swift).</summary>
public static class Point2CrossExtensions
{
    /// <summary>2-D cross product (z component), <c>x * o.y - y * o.x</c>.</summary>
    /// <param name="p">The first vector.</param>
    /// <param name="o">The second vector.</param>
    /// <returns>The signed area of the parallelogram; positive when <paramref name="o"/> is counter-clockwise of <paramref name="p"/> in x-right, y-up axes.</returns>
    public static double Cross(this Point2 p, Point2 o) => p.X * o.Y - p.Y * o.X;
}

/// <summary>
/// Learned effect of each screw on the measured error vector. The error vector is the shadow offset
/// divided by the ring radius (coarse mode), the ring asymmetry vector (fine mode) or the imbalance of the astigmatism divided by the
/// stars' radius (field stars). All are
/// independent of zoom, so the calibration stays valid until the camera is turned in the telescope or the star is taken to
/// the other side of focus. Tilt moves the shadow the same way on both sides, but a mechanically offset secondary the
/// opposite way, and one picture does not tell them apart: so a calibration is not converted to the other side. Only for the
/// primary of an RC does the app compare the sides, which gives <see cref="SecondaryOffset"/>; that calibration fits both, as does
/// one made with the field stars.
/// Immutable: the responses and the star's shifts are copied on construction, so no two calibrations share a dictionary.
/// JSON has the Swift shape: <c>responses</c> is a flat array <c>[screw, point, screw, point]</c>
/// (written in screw order here; Swift writes hash order).
/// </summary>
public sealed record ScrewCalibration
{
    /// <summary>Backing store of <see cref="Responses"/>: a read-only wrapper around a private copy.</summary>
    private readonly IReadOnlyDictionary<ScrewID, Point2> responses = new ReadOnlyDictionary<ScrewID, Point2>(new Dictionary<ScrewID, Point2>());

    /// <summary>Backing store of <see cref="StarShifts"/>: a read-only wrapper around a private copy.</summary>
    private readonly IReadOnlyDictionary<ScrewID, Point2>? starShifts;

    /// <summary>Creates a calibration.</summary>
    /// <param name="mode">The analysis mode it was measured in.</param>
    /// <param name="responses">Change of the error vector per full turn of tightening, per screw; copied.</param>
    /// <param name="date">When it was measured.</param>
    /// <param name="mirror">The mirror the screws tilt.</param>
    /// <param name="side">The side of focus it was measured on; null when unknown.</param>
    /// <exception cref="ArgumentNullException">When <paramref name="responses"/> is null.</exception>
    public ScrewCalibration(AnalysisMode mode, IReadOnlyDictionary<ScrewID, Point2> responses, DateTimeOffset date, Mirror mirror = Mirror.Secondary, FocusSide? side = null)
    {
        Side = side;
        Mirror = mirror;
        Mode = mode;
        Responses = responses;
        Date = date;
    }

    /// <summary>
    /// Used by the JSON reader, which then sets every property; going through setters (not constructor
    /// parameters) lets <see cref="JsonRequiredAttribute"/> reject a missing key, as Swift does.
    /// </summary>
    [JsonConstructor]
    private ScrewCalibration() { }

    /// <summary>Creates a calibration dated now.</summary>
    /// <param name="mode">The analysis mode it was measured in.</param>
    /// <param name="responses">Change of the error vector per full turn of tightening, per screw; copied.</param>
    /// <param name="mirror">The mirror the screws tilt.</param>
    /// <param name="side">The side of focus it was measured on; null when unknown.</param>
    /// <exception cref="ArgumentNullException">When <paramref name="responses"/> is null.</exception>
    public ScrewCalibration(AnalysisMode mode, IReadOnlyDictionary<ScrewID, Point2> responses, Mirror mirror = Mirror.Secondary, FocusSide? side = null)
        : this(mode, responses, DateTimeOffset.UtcNow, mirror, side) { }

    /// <summary>The mirror the screws tilt. Left out of the JSON for the secondary, as in files from before there was a choice.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Mirror Mirror { get; init; }

    /// <summary>The side of focus it was measured on. Null, and left out of the JSON, when unknown, as in files from before the app asked.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FocusSide? Side { get; init; }

    /// <summary>
    /// The part of the shadow's offset that is not coma. Null, and left out of the JSON, until the two sides of focus have been
    /// compared, which only the primary of an RC needs.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SecondaryOffset? SecondaryOffset { get; init; }

    /// <summary>
    /// How far a full turn of tightening moves the star, per screw, as a share of the picture's shorter side at the zoom of the
    /// screw calibration. Unlike the ring, this does not depend on the distance from focus. Copied on set; read-only. Null, and
    /// left out of the JSON, when it was not measured, as for the secondary and in Fine mode.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonConverter(typeof(ScrewResponsesJsonConverter))]
    public IReadOnlyDictionary<ScrewID, Point2>? StarShifts
    {
        get => starShifts;
        init => starShifts = value is null ? null : new ReadOnlyDictionary<ScrewID, Point2>(new Dictionary<ScrewID, Point2>(value));
    }

    /// <summary>
    /// Whether it holds on both sides of focus: a tilt of the primary moves the shadow the same way on both, and
    /// <see cref="SecondaryOffset"/> accounts for the rest. The astigmatism of the field stars is given for the side that it
    /// is measured on. A Fine measurement is not compared between the sides.
    /// </summary>
    [JsonIgnore]
    public bool FitsBothSides => Mode == AnalysisMode.Field || (Mirror == Mirror.Primary && Mode == AnalysisMode.Coarse);

    /// <summary>The analysis mode the calibration was measured in.</summary>
    [JsonRequired]
    public AnalysisMode Mode { get; init; }

    /// <summary>Change of the error vector per full turn of tightening, per screw. Copied on set; read-only.</summary>
    /// <exception cref="ArgumentNullException">When set to null.</exception>
    [JsonRequired]
    [JsonConverter(typeof(ScrewResponsesJsonConverter))]
    public IReadOnlyDictionary<ScrewID, Point2> Responses
    {
        get => responses;
        init => responses = new ReadOnlyDictionary<ScrewID, Point2>(
            new Dictionary<ScrewID, Point2>(value ?? throw new ArgumentNullException(nameof(value))));
    }

    /// <summary>When it was measured.</summary>
    [JsonRequired]
    public DateTimeOffset Date { get; init; }

    /// <summary>
    /// True when every direction can be corrected by tightening only (the three response vectors
    /// surround the origin). False when a screw is missing.
    /// </summary>
    [JsonIgnore]
    public bool TighteningCoversAllDirections
    {
        get
        {
            if (!Responses.TryGetValue(ScrewID.A, out var a) || !Responses.TryGetValue(ScrewID.B, out var b)
                || !Responses.TryGetValue(ScrewID.C, out var c)) return false;
            double s1 = a.Cross(b), s2 = b.Cross(c), s3 = c.Cross(a);
            return (s1 > 0 && s2 > 0 && s3 > 0) || (s1 < 0 && s2 < 0 && s3 < 0);
        }
    }

    /// <summary>Value equality that compares the responses and the star's shifts by content, as Swift's dictionary equality does.</summary>
    /// <param name="other">The other calibration.</param>
    /// <returns>True when everything is equal.</returns>
    public bool Equals(ScrewCalibration? other) =>
        other is not null && Mirror == other.Mirror && Mode == other.Mode && Side == other.Side && Date == other.Date && SecondaryOffset == other.SecondaryOffset
        && HaveSameContent(Responses, other.Responses) && HaveSameContent(StarShifts, other.StarShifts);

    /// <summary>Hash consistent with <see cref="Equals(ScrewCalibration?)"/>.</summary>
    /// <returns>The hash code.</returns>
    public override int GetHashCode() =>
        HashCode.Combine(Mirror, Mode, Side, Date, Responses.Aggregate(0, (h, kv) => h ^ HashCode.Combine(kv.Key, kv.Value)));

    /// <summary>Whether two dictionaries hold the same vectors.</summary>
    /// <param name="a">One, or null.</param>
    /// <param name="b">The other, or null.</param>
    /// <returns>True when they do, or both are null.</returns>
    private static bool HaveSameContent(IReadOnlyDictionary<ScrewID, Point2>? a, IReadOnlyDictionary<ScrewID, Point2>? b) =>
        a is null || b is null ? a is null && b is null : a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && v == kv.Value);
}

/// <summary>
/// Reads Swift's flat-array <c>[ScrewID: Point2]</c> JSON into a read-only dictionary and writes it in
/// screw order (deterministic; Swift's order follows its per-process hash seed).
/// </summary>
public sealed class ScrewResponsesJsonConverter : JsonConverter<IReadOnlyDictionary<ScrewID, Point2>>
{
    /// <summary>The flat-array reader shared with other Swift dictionaries.</summary>
    private static readonly SwiftDictionaryConverter<ScrewID, Point2> Inner = new();

    /// <summary>Also called for JSON null, so null is rejected with a <see cref="JsonException"/>.</summary>
    public override bool HandleNull => true;

    /// <summary>Reads <c>[k1, v1, k2, v2]</c>.</summary>
    /// <param name="reader">The reader, positioned at the array start.</param>
    /// <param name="typeToConvert">Ignored.</param>
    /// <param name="options">Options used for keys and values.</param>
    /// <returns>The responses (empty for <c>[]</c>).</returns>
    /// <exception cref="JsonException">When the value is null or not an array, the array has an odd length, or an element is invalid.</exception>
    public override IReadOnlyDictionary<ScrewID, Point2> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) throw new JsonException("Screw responses must not be null.");
        return Inner.Read(ref reader, typeof(Dictionary<ScrewID, Point2>), options);
    }

    /// <summary>Writes screws and responses alternately, in screw order.</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The responses.</param>
    /// <param name="options">Options used for keys and values.</param>
    public override void Write(Utf8JsonWriter writer, IReadOnlyDictionary<ScrewID, Point2> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var (k, v) in value.OrderBy(kv => kv.Key))
        {
            JsonSerializer.Serialize(writer, k, options);
            JsonSerializer.Serialize(writer, v, options);
        }
        writer.WriteEndArray();
    }
}

/// <summary>One instruction: turn <paramref name="Screw"/> by <paramref name="Turns"/> (positive = tighten, clockwise as the user looks at the screw).</summary>
/// <param name="Screw">The screw to turn.</param>
/// <param name="Turns">Full turns; positive tightens, negative loosens.</param>
public readonly record struct ScrewInstruction(ScrewID Screw, double Turns)
{
    /// <summary>The identifier, which is the screw (one instruction per screw).</summary>
    [JsonIgnore]
    public ScrewID Id => Screw;

    /// <summary>True when the screw is tightened (positive turns).</summary>
    [JsonIgnore]
    public bool Tighten => Turns > 0;

    /// <summary>The amount as text, for example "1/8 turn"; rounded to the nearest 1/16.</summary>
    [JsonIgnore]
    public string AmountText => FormatTurns(Math.Abs(Turns));

    /// <summary>The turn as it is named: in whole sixteenths, at least one. A turn under <see cref="GuidanceSolver.TinyTurn"/>, "a tiny amount", stays as it is.
    /// A method, because a record writes its properties in <see cref="object.ToString"/>, and this one has no end.</summary>
    /// <returns>The rounded turn.</returns>
    public ScrewInstruction Named() => Math.Abs(Turns) < GuidanceSolver.TinyTurn ? this
        : this with { Turns = Math.CopySign(Sixteenths(Math.Abs(Turns)) / 16.0, Turns) };

    /// <summary>
    /// Formats an amount: "1/8 turn", "3/16 turn", "1 1/4 turns"; rounded to the nearest 1/16 (halves away from zero).
    /// </summary>
    /// <param name="t">Turns. Zero, negative and amounts under 1/32 give "a tiny amount".</param>
    /// <returns>The text. Deviation from Swift, which traps: NaN, infinite and over-large amounts give "a tiny amount".</returns>
    public static string FormatTurns(double t)
    {
        long sixteenths = Sixteenths(t);
        if (sixteenths <= 0) return Texts.Get("TurnsTiny");
        long whole = sixteenths / 16;
        long frac = sixteenths % 16, den = 16;
        while (frac > 0 && frac % 2 == 0) { frac /= 2; den /= 2; }
        string fracText = frac > 0 ? $"{N(frac)}/{N(den)}" : "";
        if (whole == 0) return Texts.Format("TurnsFraction", fracText);
        if (fracText.Length == 0) return whole == 1 ? Texts.Get("TurnsOne") : Texts.Format("TurnsWhole", N(whole));
        return Texts.Format("TurnsMixed", N(whole), fracText);
    }

    /// <summary>
    /// The amount as it should be spoken: "an eighth of a turn", "a quarter turn", "half a turn",
    /// "three sixteenths of a turn", "one and a quarter turns" (rounded to the nearest 1/16; the sign is ignored).
    /// </summary>
    /// <param name="t">Turns; the absolute value is used.</param>
    /// <returns>The text. Deviation from Swift, which traps: NaN, infinite and over-large amounts give "a tiny amount".</returns>
    public static string SpokenTurns(double t)
    {
        long sixteenths = Sixteenths(Math.Abs(t));
        if (sixteenths <= 0) return Texts.Get("TurnsTiny");
        long whole = sixteenths / 16;
        int rest = (int)(sixteenths % 16);
        if (rest == 0) return whole == 1 ? Texts.Get("SpokenTurnsOne") : Texts.Format("SpokenTurnsWhole", SpokenNumber(whole));
        string fraction = Texts.Get("SpokenSixteenths").Split('|')[rest - 1];
        if (whole > 0) return Texts.Format("SpokenTurnsMixed", SpokenNumber(whole), fraction);
        return rest switch
        {
            8 => Texts.Get("SpokenTurnsHalf"),
            4 => Texts.Get("SpokenTurnsQuarter"),
            _ => Texts.Format("SpokenTurnsFraction", fraction),
        };
    }

    /// <summary>Rounds turns to whole sixteenths like Swift's <c>Int((t * 16).rounded())</c>.</summary>
    /// <param name="t">Turns.</param>
    /// <returns>The sixteenths, halves rounded away from zero; 0 for NaN, infinities and values beyond the long range.</returns>
    private static long Sixteenths(double t)
    {
        double r = Math.Round(t * 16, MidpointRounding.AwayFromZero);
        return double.IsFinite(r) && Math.Abs(r) < 9.2e18 ? (long)r : 0;
    }

    /// <summary>Formats an integer with invariant digits.</summary>
    /// <param name="n">The number.</param>
    /// <returns>The digits.</returns>
    private static string N(long n) => n.ToString(CultureInfo.InvariantCulture);

    /// <summary>A number as a word for 1 to 15, otherwise as digits.</summary>
    /// <param name="n">The number; 1 or more.</param>
    /// <returns>The word or digits.</returns>
    private static string SpokenNumber(long n)
    {
        string[] words = Texts.Get("SpokenNumbers").Split('|');
        return n <= words.Length ? words[n - 1] : N(n);
    }
}

// MARK: - Calibration

/// <summary>Which case a <see cref="CalibrationPhase"/> is.</summary>
public enum CalibrationPhaseKind
{
    /// <summary>Hold steady while the current pattern is measured.</summary>
    MeasuringBaseline,

    /// <summary>The user should tighten the screw by the calibration step, then confirm.</summary>
    AwaitingTurn,

    /// <summary>Measuring the pattern after the turn.</summary>
    MeasuringResponse,

    /// <summary>The calibration failed; the message says why.</summary>
    Failed,
}

/// <summary>
/// Where the calibration wizard is (Swift enum with payloads). JSON is Swift's
/// <c>{"awaitingTurn":{"_0":"b"}}</c> and <c>{"failed":{"_0":"text"}}</c>.
/// </summary>
[JsonConverter(typeof(CalibrationPhaseJsonConverter))]
public sealed record CalibrationPhase
{
    /// <summary>Creates a value; use the static members.</summary>
    /// <param name="kind">The case.</param>
    /// <param name="screw">The screw for every case but Failed.</param>
    /// <param name="message">The failure text for Failed.</param>
    private CalibrationPhase(CalibrationPhaseKind kind, ScrewID? screw, string? message)
    {
        Kind = kind;
        Screw = screw;
        Message = message;
    }

    /// <summary>Which case this is.</summary>
    public CalibrationPhaseKind Kind { get; }

    /// <summary>The screw being calibrated; null when failed.</summary>
    public ScrewID? Screw { get; }

    /// <summary>The failure text; null unless failed (C# addition: Swift reads it by pattern matching).</summary>
    public string? Message { get; }

    /// <summary>True while a stable measurement is wanted (baseline or response).</summary>
    public bool IsMeasuring => Kind is CalibrationPhaseKind.MeasuringBaseline or CalibrationPhaseKind.MeasuringResponse;

    /// <summary>Hold steady while the current pattern is measured.</summary>
    /// <param name="screw">The screw about to be calibrated.</param>
    /// <returns>The value.</returns>
    public static CalibrationPhase MeasuringBaseline(ScrewID screw) => new(CalibrationPhaseKind.MeasuringBaseline, screw, null);

    /// <summary>The user should tighten the screw by the calibration step, then confirm.</summary>
    /// <param name="screw">The screw to turn.</param>
    /// <returns>The value.</returns>
    public static CalibrationPhase AwaitingTurn(ScrewID screw) => new(CalibrationPhaseKind.AwaitingTurn, screw, null);

    /// <summary>Measuring the pattern after the turn.</summary>
    /// <param name="screw">The screw that was turned.</param>
    /// <returns>The value.</returns>
    public static CalibrationPhase MeasuringResponse(ScrewID screw) => new(CalibrationPhaseKind.MeasuringResponse, screw, null);

    /// <summary>The calibration failed.</summary>
    /// <param name="message">Why, as shown to the user.</param>
    /// <returns>The value.</returns>
    public static CalibrationPhase Failed(string message) => new(CalibrationPhaseKind.Failed, null, message);
}

/// <summary>Reads and writes <see cref="CalibrationPhase"/> in Swift's Codable shape.</summary>
public sealed class CalibrationPhaseJsonConverter : JsonConverter<CalibrationPhase>
{
    /// <summary>Reads <c>{"case":{"_0":value}}</c>.</summary>
    /// <param name="reader">The reader, positioned at the object start.</param>
    /// <param name="typeToConvert">Ignored.</param>
    /// <param name="options">Ignored.</param>
    /// <returns>The value.</returns>
    /// <exception cref="JsonException">When the shape is wrong, the case or screw is unknown, or the payload is missing.</exception>
    public override CalibrationPhase Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var (name, payload) = SwiftCaseJson.ReadCase(ref reader);
        string value = SwiftCaseJson.String(payload, "_0");
        if (name == "failed") return CalibrationPhase.Failed(value);
        ScrewID screw = value switch
        {
            "a" => ScrewID.A,
            "b" => ScrewID.B,
            "c" => ScrewID.C,
            _ => throw new JsonException($"Unknown screw '{value}'."),
        };
        return name switch
        {
            "measuringBaseline" => CalibrationPhase.MeasuringBaseline(screw),
            "awaitingTurn" => CalibrationPhase.AwaitingTurn(screw),
            "measuringResponse" => CalibrationPhase.MeasuringResponse(screw),
            _ => throw new JsonException($"Unknown calibration phase '{name}'."),
        };
    }

    /// <summary>Writes <c>{"case":{"_0":value}}</c>.</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The value.</param>
    /// <param name="options">Ignored.</param>
    public override void Write(Utf8JsonWriter writer, CalibrationPhase value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WritePropertyName(SwiftCaseJson.CaseName(value.Kind.ToString()));
        writer.WriteStartObject();
        writer.WriteString("_0", value.Kind == CalibrationPhaseKind.Failed ? value.Message : value.Screw!.Value.Id());
        writer.WriteEndObject();
        writer.WriteEndObject();
    }
}

/// <summary>
/// Walks the user through tightening each screw by a small step and records how the error vector moves.
/// The caller supplies stable (smoothed) measurements while <c>Phase.IsMeasuring</c>.
/// A class here (a mutable struct in Swift); not thread-safe. Where Swift would copy the value, call
/// <see cref="Clone"/>: two holders of one instance share its state.
/// </summary>
public sealed class ScrewCalibrator
{
    /// <summary>The error vector at the last measurement; null before the baseline.</summary>
    private Point2? current;

    /// <summary>The ring's radius at the last measurement, pixels; null when it is not known.</summary>
    private double? currentRadius;

    /// <summary>Responses learned so far, per screw (change of the error vector per full turn).</summary>
    private Dictionary<ScrewID, Point2> responses = new();

    /// <summary>
    /// How many times its uncertainty a change must be to count as real. The change is the difference of two measurements,
    /// each off by up to its uncertainty, so chance alone gives up to 1.4 times that.
    /// </summary>
    private const double ChangeFactor = 1.5;

    /// <summary>Starts a calibration at the baseline measurement for screw A.</summary>
    /// <param name="mode">The analysis mode to calibrate.</param>
    /// <param name="mirror">The mirror whose screws are calibrated.</param>
    /// <param name="side">The side of focus that the star is on; null when unknown.</param>
    public ScrewCalibrator(AnalysisMode mode, Mirror mirror = Mirror.Secondary, FocusSide? side = null)
    {
        Side = side;
        Mirror = mirror;
        Mode = mode;
        Step = StepFor(mode);
        MinimumChange = mode == AnalysisMode.Fine ? 0.02 : 0.004;
        Phase = CalibrationPhase.MeasuringBaseline(ScrewID.A);
    }

    /// <summary>The mirror whose screws are calibrated.</summary>
    public Mirror Mirror { get; }

    /// <summary>The side of focus that the star is on; null when unknown.</summary>
    public FocusSide? Side { get; }

    /// <summary>The analysis mode being calibrated.</summary>
    public AnalysisMode Mode { get; }

    /// <summary>Turn used per screw, in turns: 1/8, or 1/16 in fine.</summary>
    public double Step { get; }

    /// <summary>Smallest error-vector change a step must produce to count as a real response: 0.004, or 0.02 in fine.</summary>
    public double MinimumChange { get; }

    /// <summary>Where the wizard is.</summary>
    public CalibrationPhase Phase { get; private set; }

    /// <summary>The screw whose turn made no measurable change, so that the calibration failed; null otherwise.</summary>
    public ScrewID? UnfeltScrew { get; private set; }

    /// <summary>
    /// The calibration, once all three screws are measured; null until then. Like Swift, it is kept if a
    /// later (stray) measurement fails the phase.
    /// </summary>
    public ScrewCalibration? Result { get; private set; }

    /// <summary>The calibration turn for a mode (Swift's static <c>step(for:)</c>; renamed because C# cannot share the name with <see cref="Step"/>).</summary>
    /// <param name="mode">The analysis mode.</param>
    /// <returns>1/16 turn for fine, 1/8 for the others.</returns>
    public static double StepFor(AnalysisMode mode) => mode == AnalysisMode.Fine ? 1.0 / 16 : 1.0 / 8;

    /// <summary>
    /// Records a stable measurement of the error vector. Ignored unless measuring. A response smaller than
    /// <see cref="MinimumChange"/>, hidden by the uncertainty, or NaN fails the calibration; <see cref="RepeatTurn"/> goes on from there. Like Swift, the phase stays at the
    /// response of C after success, so a further measurement is recorded again.
    /// </summary>
    /// <param name="v">The measured error vector.</param>
    /// <param name="uncertainty">Its uncertainty in the current seeing; 0 when it is not known.</param>
    /// <param name="radius">The radius that the error is a share of, pixels; null when it is no such share, or the radius is not known.</param>
    public void Record(Point2 v, double uncertainty = 0, double? radius = null)
    {
        if (Phase.IsMeasuring) FollowSize(radius);
        switch (Phase.Kind)
        {
            case CalibrationPhaseKind.MeasuringBaseline:
                current = v;
                Phase = CalibrationPhase.AwaitingTurn(Phase.Screw!.Value);
                break;
            case CalibrationPhaseKind.MeasuringResponse:
                var s = Phase.Screw!.Value;
                if (current is not { } before) return;
                var delta = v - before;
                if (!(delta.Length >= Math.Max(MinimumChange, ChangeFactor * uncertainty)))
                {
                    UnfeltScrew = s;
                    Phase = CalibrationPhase.Failed(Texts.Format("ScrewNoChange", s.Label()));
                    return;
                }
                responses[s] = delta / Step;
                current = v;
                if (s.Next() is { } next) Phase = CalibrationPhase.AwaitingTurn(next);
                else Finish();
                break;
        }
    }

    /// <summary>
    /// Brings what was measured before to the ring's size now. The user may defocus further after a turn that pushed the shadow out of
    /// reach. A tilted mirror moves the shadow by as many pixels at any distance from focus, and a larger ring makes that a smaller
    /// share; without this the difference would count as the effect of the screw. The part of the shadow's offset that an RC's
    /// secondary off the axis adds does grow with the ring, but how large it is, is not known here.
    /// </summary>
    /// <param name="radius">The radius now, pixels; null when it is not known.</param>
    private void FollowSize(double? radius)
    {
        if (radius is > 0 && currentRadius is { } before)
        {
            double factor = before / radius.Value;
            current *= factor;
            foreach (ScrewID screw in responses.Keys.ToArray()) responses[screw] *= factor;
        }
        currentRadius = radius is > 0 ? radius : null;
    }

    /// <summary>The picture is now shown at another scale, which changes the ring's radius in pixels but no error.</summary>
    public void ScaleChanged() => currentRadius = null;

    /// <summary>The user has turned the screw. Ignored unless awaiting a turn.</summary>
    public void ConfirmTurn()
    {
        if (Phase.Kind == CalibrationPhaseKind.AwaitingTurn) Phase = CalibrationPhase.MeasuringResponse(Phase.Screw!.Value);
    }

    /// <summary>
    /// Goes back to the screw whose turn made no measurable change. Its pattern is measured afresh, because the screw may
    /// have been turned since; the screws before it keep their responses. Ignored without <see cref="UnfeltScrew"/>.
    /// </summary>
    public void RepeatTurn()
    {
        if (UnfeltScrew is not { } screw) return;
        UnfeltScrew = null;
        Phase = CalibrationPhase.MeasuringBaseline(screw);
    }

    /// <summary>An independent copy, the equivalent of copying the Swift struct.</summary>
    /// <returns>A calibrator with the same state that shares nothing mutable with this one.</returns>
    public ScrewCalibrator Clone()
    {
        var c = (ScrewCalibrator)MemberwiseClone();
        c.responses = new Dictionary<ScrewID, Point2>(responses);
        return c;
    }

    /// <summary>Checks the three responses and stores the result, or fails when they all move the pattern along one line.</summary>
    private void Finish()
    {
        var r = ScrewIDs.AllCases.Where(responses.ContainsKey).Select(id => responses[id]).ToList();
        // Swift indexes r[0...2] unguarded; Record only gets here after all three screws, so this never triggers.
        double longest = SwiftMath.Max(r.Select(x => x.Length)) ?? 0;
        double spread = r.Count < 3 ? 0
            : SwiftMath.Max(new[] { r[0].Cross(r[1]), r[1].Cross(r[2]), r[2].Cross(r[0]) }.Select(Math.Abs)) ?? 0;
        // All three moving the pattern along one line means two of them were not really turned.
        if (!(spread > 0.15 * longest * longest))
        {
            Phase = CalibrationPhase.Failed(Mirror == Mirror.Primary ? Texts.Get("ScrewsSameDirectionPrimary") : Texts.Get("ScrewsSameDirection"));
            return;
        }
        Result = new ScrewCalibration(Mode, responses, Mirror, Side);
    }
}

// MARK: - Guidance

/// <summary>Turns the measured error into screw turns.</summary>
public static class GuidanceSolver
{
    /// <summary>Turns below this are too small to be named in sixteenths: "a tiny amount". Turns.</summary>
    public const double TinyTurn = 1.0 / 32;

    /// <summary>Turns below this are named as 1/16 or "a tiny amount". Turns.</summary>
    internal const double SmallTurn = 1.5 / 16;

    /// <summary>
    /// How many times <see cref="MeasurementUncertainty.Limit"/> an error can be and still count as near the end. A screw calibration that
    /// no longer fits can make the turns for a large error small, so their size alone does not tell. 1/32 turn, what rounding can leave,
    /// stays under this as long as a full turn moves the shadow by less than 1.6 ring radii.
    /// </summary>
    private const double NearLimits = 2;

    /// <summary>What a loosened turn costs more than a tightened one when the screws are chosen.</summary>
    private const double LooseningCost = 2;

    /// <summary>
    /// Screw turns for an error that can be measured. When all of them are smaller than <see cref="TinyTurn"/>, they are given
    /// all the same: in good seeing the error can still be measured then, and without an instruction the user could not go on.
    /// </summary>
    /// <param name="error">The error vector to cancel.</param>
    /// <param name="calibration">The screw calibration.</param>
    /// <returns>Zero to two instructions, largest turn first.</returns>
    public static IReadOnlyList<ScrewInstruction> SolveFully(Point2 error, ScrewCalibration calibration)
    {
        IReadOnlyList<ScrewInstruction> all = SolveExactly(error, calibration);
        ScrewInstruction[] turns = all.Where(t => Math.Abs(t.Turns) >= TinyTurn).ToArray();
        return turns.Length > 0 ? turns : all;
    }

    /// <summary>
    /// The turns behind <see cref="SolveFully"/>, also those too small to be named. Near the end, with a small error (<see cref="NearLimits"/>)
    /// and only small turns (<see cref="SmallTurn"/>), the screws that need the least turning are chosen, also when one must be loosened.
    /// With tightening preferred, a screw turned a little too far would be made up for by tightening the two others, each rounded up to 1/16.
    /// Tightening all three screws by the same amount changes nothing, so that would go round them without end. The secondary step of an RC
    /// keeps the preference.
    /// </summary>
    /// <param name="error">The error vector to cancel.</param>
    /// <param name="calibration">The screw calibration.</param>
    /// <returns>Zero to two instructions, largest turn first.</returns>
    internal static IReadOnlyList<ScrewInstruction> SolveExactly(Point2 error, ScrewCalibration calibration)
    {
        IReadOnlyList<ScrewInstruction> turns = Solve(error, calibration, minimumTurn: 1e-6);
        return IsNearEnd(error, calibration, turns) ? Solve(error, calibration, minimumTurn: 1e-6, looseningCost: 0) : turns;
    }

    /// <summary>
    /// The turns that <see cref="SolveExactly"/> can give for readings that differ from this one by the noise. Where that decides whether the
    /// error counts as near the end, these are the turns of both choices of screws.
    /// </summary>
    /// <param name="error">The error vector to cancel.</param>
    /// <param name="calibration">The screw calibration.</param>
    /// <param name="noise">How far apart two readings are that differ by more than noise.</param>
    /// <returns>Zero to four instructions, each with the turn that this reading needs.</returns>
    internal static IReadOnlyList<ScrewInstruction> SolveWithin(Point2 error, ScrewCalibration calibration, double noise)
    {
        IReadOnlyList<ScrewInstruction> turns = Solve(error, calibration, minimumTurn: 1e-6);
        if (!IsNearEnd(error, calibration, turns, noise)) return turns;
        IReadOnlyList<ScrewInstruction> least = Solve(error, calibration, minimumTurn: 1e-6, looseningCost: 0);
        return IsNearEnd(error, calibration, turns, -noise) ? least : turns.Union(least).ToArray();
    }

    /// <summary>Whether an error is near the end: it is small (<see cref="NearLimits"/>), and so are all its turns (<see cref="SmallTurn"/>).</summary>
    /// <param name="error">The error vector.</param>
    /// <param name="calibration">The screw calibration.</param>
    /// <param name="turns">The turns that cancel the error, with tightening preferred.</param>
    /// <param name="margin">How much larger the error may be, in its own units; negative for how much smaller it must be.</param>
    /// <returns>True near the end; never in the secondary step.</returns>
    private static bool IsNearEnd(Point2 error, ScrewCalibration calibration, IReadOnlyList<ScrewInstruction> turns, double margin = 0) =>
        calibration.Mode != AnalysisMode.Field && error.Length < NearLimits * MeasurementUncertainty.Limit(calibration.Mode) + margin
        && turns.All(t => Math.Abs(t.Turns) < SmallTurn + margin / calibration.Responses[t.Screw].Length);

    /// <summary>
    /// Screw turns that move the error vector to zero, using the two screws that need the least turning
    /// and preferring tightening (Celestron advises keeping screws snug). Pairs whose responses are
    /// parallel (or NaN) are skipped, so a singular calibration gives no instructions rather than NaN.
    /// </summary>
    /// <param name="error">The error vector to cancel.</param>
    /// <param name="calibration">The screw calibration; screws without a response are not used.</param>
    /// <param name="minimumTurn">Turns smaller than this (in absolute value) are dropped; NaN turns always are. Default <see cref="TinyTurn"/>.</param>
    /// <param name="looseningCost">What a loosened turn costs more than a tightened one; 0 for no preference.</param>
    /// <returns>Zero to two instructions, largest turn first.</returns>
    public static IReadOnlyList<ScrewInstruction> Solve(Point2 error, ScrewCalibration calibration, double minimumTurn = TinyTurn, double looseningCost = LooseningCost)
    {
        var target = error * -1;
        (double Cost, (ScrewID, double)[] Turns)? best = null;
        var ids = ScrewIDs.AllCases;
        for (int i = 0; i < ids.Count; i++)
        {
            for (int j = i + 1; j < ids.Count; j++)
            {
                if (!calibration.Responses.TryGetValue(ids[i], out var ri) || !calibration.Responses.TryGetValue(ids[j], out var rj)) continue;
                double det = ri.Cross(rj);
                if (!(Math.Abs(det) > 1e-12)) continue;
                double ti = target.Cross(rj) / det;
                double tj = ri.Cross(target) / det;
                double loosening = Math.Max(0, -ti) + Math.Max(0, -tj);
                double cost = Math.Abs(ti) + Math.Abs(tj) + looseningCost * loosening;
                // As in Swift, a NaN cost on the first pair is never beaten (NaN compares false).
                if (best is null || cost < best.Value.Cost) best = (cost, new[] { (ids[i], ti), (ids[j], tj) });
            }
        }
        return (best?.Turns ?? Array.Empty<(ScrewID, double)>())
            .Where(t => Math.Abs(t.Item2) >= minimumTurn)
            .Select(t => new ScrewInstruction(t.Item1, t.Item2))
            .OrderByDescending(s => Math.Abs(s.Turns)) // stable, like Swift's sort for these two elements
            .ToArray();
    }

    /// <summary>The error vector a guidance solver works on, from a smoothed estimate.</summary>
    /// <param name="e">The estimate.</param>
    /// <returns>Coarse and field stars: the vector divided by the radius (at least 1e-9); fine: the vector itself.</returns>
    public static Point2 ErrorVector(RollingEstimator.Estimate e) =>
        e.Mode == AnalysisMode.Fine ? e.Vector : e.Vector / SwiftMath.Max(e.Radius, 1e-9);
}

/// <summary>What can be said about a telescope whose error is too small to measure.</summary>
public enum CollimationVerdict
{
    /// <summary>Nothing: the error can be measured, or there are too few frames.</summary>
    None,

    /// <summary>The telescope is collimated as well as can be measured.</summary>
    Collimated,

    /// <summary>Also a telescope that is visibly off would look like this, so nothing can be said.</summary>
    SeeingTooPoor,
}

/// <summary>
/// Decides when the scope is collimated: error under its uncertainty continuously for a few seconds, while that uncertainty
/// is small enough to be of use. Hysteresis keeps the verdict from flickering at both limits. A class here (a mutable struct in
/// Swift); not thread-safe. Where Swift would copy the value, call <see cref="Clone"/>.
/// </summary>
public sealed class CollimationDetector
{
    /// <summary>
    /// How many times <see cref="MeasurementUncertainty.Limit"/> the uncertainty must be before a verdict of collimated is taken
    /// back, and how many times smaller before one of too poor seeing is. The uncertainty itself varies by about 15 % from one
    /// few seconds to the next in the same air.
    /// </summary>
    public const double LimitMargin = 1.4;

    /// <summary>When the error first went under the uncertainty, seconds; null when it is not under or there is a verdict.</summary>
    private double? belowSince;

    /// <summary>When the error first went over the release limit, seconds; null when it is not over or there is no verdict.</summary>
    private double? aboveSince;

    /// <summary>Creates a detector.</summary>
    /// <param name="holdSeconds">Seconds the error must stay under the uncertainty. Default 3.</param>
    /// <param name="releaseFactor">The verdict ends when the error exceeds the uncertainty times this. Default 2: an error as large
    /// as the uncertainty is measured up to 1.6 times as large in good air, and more when frames share the same air.</param>
    /// <param name="releaseSeconds">Seconds it must exceed that. Default 3: twice as long as the smoothing at 10 frames a second.</param>
    /// <param name="minimumSamples">Samples an estimate needs. Default <see cref="MeasurementUncertainty.MinimumSamples"/>.</param>
    public CollimationDetector(double holdSeconds = 3, double releaseFactor = 2, double releaseSeconds = 3, int minimumSamples = MeasurementUncertainty.MinimumSamples)
    {
        HoldSeconds = holdSeconds;
        ReleaseFactor = releaseFactor;
        ReleaseSeconds = releaseSeconds;
        MinimumSamples = minimumSamples;
    }

    /// <summary>Seconds the error must stay under the uncertainty.</summary>
    public double HoldSeconds { get; }

    /// <summary>The verdict ends when the error exceeds the uncertainty times this.</summary>
    public double ReleaseFactor { get; }

    /// <summary>Seconds the error must exceed the release limit.</summary>
    public double ReleaseSeconds { get; }

    /// <summary>Samples an estimate needs.</summary>
    public int MinimumSamples { get; }

    /// <summary>The verdict now.</summary>
    public CollimationVerdict Verdict { get; private set; }

    /// <summary>True while the scope counts as collimated.</summary>
    public bool IsCollimated => Verdict == CollimationVerdict.Collimated;

    /// <summary>Forgets the state: no verdict, clocks stopped.</summary>
    public void Reset()
    {
        Verdict = CollimationVerdict.None;
        belowSince = null;
        aboveSince = null;
    }

    /// <summary>
    /// Feeds the latest estimate. No estimate, too few samples or an unknown uncertainty resets. NaN errors never count
    /// as under the uncertainty and never release (as in Swift).
    /// </summary>
    /// <param name="estimate">The smoothed estimate; null when there is none.</param>
    /// <param name="uncertainty">Its uncertainty (<see cref="MeasurementUncertainty.Of"/>); null when it is not known.</param>
    /// <param name="time">Monotonic time, seconds.</param>
    /// <param name="measured">False when this frame could not be measured, so <paramref name="estimate"/> only repeats
    /// earlier frames. No verdict is given on such a frame.</param>
    /// <returns>True only at the moment the scope becomes collimated.</returns>
    public bool Update(RollingEstimator.Estimate? estimate, double? uncertainty, double time, bool measured = true)
    {
        if (estimate is not { } e || e.SampleCount < MinimumSamples || uncertainty is not { } u)
        {
            Reset();
            return false;
        }
        double limit = MeasurementUncertainty.Limit(e.Mode);
        if (Verdict == CollimationVerdict.SeeingTooPoor && u < limit / LimitMargin) Reset(); // good enough now: judge anew
        if (Verdict != CollimationVerdict.None)
        {
            if (e.Error > u * ReleaseFactor)
            {
                aboveSince ??= time;
                if (time - aboveSince >= ReleaseSeconds) Reset();
                return false;
            }
            aboveSince = null;
            if (IsCollimated && u > limit * LimitMargin) Verdict = CollimationVerdict.SeeingTooPoor;
            return false;
        }
        if (!(e.Error < u))
        {
            belowSince = null;
            return false;
        }
        belowSince ??= time;
        if (!measured || time - belowSince < HoldSeconds) return false;
        belowSince = null;
        Verdict = u > limit ? CollimationVerdict.SeeingTooPoor : CollimationVerdict.Collimated;
        return IsCollimated;
    }

    /// <summary>An independent copy, the equivalent of copying the Swift struct.</summary>
    /// <returns>A detector with the same state.</returns>
    public CollimationDetector Clone() => (CollimationDetector)MemberwiseClone();
}

/// <summary>
/// How far the comparison of the two sides of focus is, which tells coma from a secondary that sits off the axis.
/// </summary>
public enum SideComparison
{
    /// <summary>The star is measured on the side of focus that it is on.</summary>
    Measuring,

    /// <summary>The user or the focuser must take the star to the other side of focus.</summary>
    GoToOtherSide,
}

/// <summary>
/// Everything the UI needs to show guidance. Immutable (<c>with</c> gives a copy); the instruction list is
/// copied on set. Like Swift, every key but <c>calibrationPhase</c> and <c>calibrationDoubt</c> is required when decoding.
/// </summary>
public sealed record GuidanceState
{
    /// <summary>Backing store of <see cref="Instructions"/>.</summary>
    private readonly IReadOnlyList<ScrewInstruction> instructions = Array.Empty<ScrewInstruction>();

    /// <summary>The analysis mode. Default coarse.</summary>
    [JsonRequired]
    public AnalysisMode Mode { get; init; } = AnalysisMode.Coarse;

    /// <summary>The mirror whose screws are calibrated and turned now (omitted from JSON for the secondary).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Mirror Mirror { get; init; }

    /// <summary>A calibration exists for <see cref="Mirror"/> and <see cref="Mode"/>.</summary>
    [JsonRequired]
    public bool IsCalibrated { get; init; }

    /// <summary>Why the calibration may no longer fit, so there are no instructions; null otherwise (omitted from JSON).</summary>
    public CalibrationDoubt? CalibrationDoubt { get; init; }

    /// <summary>Present while the calibration wizard runs; null otherwise (omitted from JSON).</summary>
    public CalibrationPhase? CalibrationPhase { get; init; }

    /// <summary>The screw whose turn made no measurable change and can be repeated; null otherwise (omitted from JSON).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ScrewID? UnfeltScrew { get; init; }

    /// <summary>Turn size used by the calibration wizard, turns. Default 1/8.</summary>
    [JsonRequired]
    public double CalibrationStep { get; init; } = 1.0 / 8;

    /// <summary>Progress of the current calibration measurement, 0 to 1.</summary>
    [JsonRequired]
    public double MeasurementProgress { get; init; }

    /// <summary>The screw instructions, largest first. Copied on set.</summary>
    /// <exception cref="ArgumentNullException">When set to null.</exception>
    [JsonRequired]
    public IReadOnlyList<ScrewInstruction> Instructions
    {
        get => instructions;
        init => instructions = (value ?? throw new ArgumentNullException(nameof(value))).ToArray();
    }

    /// <summary>The scope counts as collimated. An RC does when both of its steps have passed in the same round.</summary>
    [JsonRequired]
    public bool IsCollimated { get; init; }

    /// <summary>The error is too small to measure, but the seeing is too poor to call that collimated (omitted from JSON when false).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsSeeingTooPoor { get; init; }

    /// <summary>The primary or the secondary step of an RC has passed, but not yet both in the same round (omitted from JSON when false).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsStepDone { get; init; }

    /// <summary>What to do with the locking screws of an RC's primary; there are no instructions meanwhile. Null when nothing (omitted from JSON).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LockStep? Locks { get; init; }

    /// <summary>What no longer gets better on an RC, so that there are no instructions; null otherwise (omitted from JSON).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RcStall? Stall { get; init; }

    /// <summary>Guidance waits until the mount stands still; there are no instructions meanwhile (omitted from JSON when false).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsPaused { get; init; }

    /// <summary>What must be known or changed about the focus first; there are no instructions meanwhile (omitted from JSON when nothing).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public FocusNeed FocusNeed { get; init; }

    /// <summary>What the app does or needs to compare the sides of focus; there are no instructions meanwhile. Null when it need not (omitted from JSON).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SideComparison? Comparison { get; init; }

    /// <summary>Whether the star's place in the picture limits <see cref="Instructions"/> (omitted from JSON when it does not).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public StarRoom StarRoom { get; init; }

    /// <summary>Value equality that compares the instructions element by element.</summary>
    /// <param name="other">The other state.</param>
    /// <returns>True when every field is equal.</returns>
    public bool Equals(GuidanceState? other) =>
        other is not null && Mode == other.Mode && Mirror == other.Mirror && IsCalibrated == other.IsCalibrated && Equals(CalibrationPhase, other.CalibrationPhase) && UnfeltScrew == other.UnfeltScrew
        && CalibrationStep.Equals(other.CalibrationStep) && MeasurementProgress.Equals(other.MeasurementProgress)
        && Instructions.SequenceEqual(other.Instructions) && IsCollimated == other.IsCollimated && CalibrationDoubt == other.CalibrationDoubt
        && IsSeeingTooPoor == other.IsSeeingTooPoor && IsPaused == other.IsPaused && FocusNeed == other.FocusNeed
        && Comparison == other.Comparison && StarRoom == other.StarRoom
        && IsStepDone == other.IsStepDone && Locks == other.Locks && Stall == other.Stall;

    /// <summary>Hash consistent with <see cref="Equals(GuidanceState?)"/>.</summary>
    /// <returns>The hash code.</returns>
    public override int GetHashCode() =>
        HashCode.Combine(Mode, IsCalibrated, CalibrationPhase, CalibrationStep, MeasurementProgress, Instructions.Count, IsCollimated, CalibrationDoubt);
}

/// <summary>Swift's <c>min</c> and <c>max</c> semantics, which differ from .NET's for NaN.</summary>
internal static class SwiftMath
{
    /// <summary>Swift's <c>max(x, y)</c>: <c>y &gt;= x ? y : x</c>.</summary>
    /// <param name="x">First value.</param>
    /// <param name="y">Second value.</param>
    /// <returns>The larger value; <paramref name="x"/> when the comparison fails (so NaN in x wins).</returns>
    public static double Max(double x, double y) => y >= x ? y : x;

    /// <summary>Swift's <c>min(x, y)</c>: <c>y &lt; x ? y : x</c>.</summary>
    /// <param name="x">First value.</param>
    /// <param name="y">Second value.</param>
    /// <returns>The smaller value; <paramref name="x"/> when the comparison fails (so NaN in y loses to x).</returns>
    public static double Min(double x, double y) => y < x ? y : x;

    /// <summary>Swift's <c>Sequence.max()</c>: starts with the first element and keeps any later one that is greater.</summary>
    /// <param name="values">The values.</param>
    /// <returns>The maximum, or null when empty; NaN when the first element is NaN.</returns>
    public static double? Max(IEnumerable<double> values)
    {
        double? best = null;
        foreach (double v in values)
        {
            if (best is not { } b || v > b) best = v;
        }
        return best;
    }
}
