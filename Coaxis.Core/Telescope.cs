// Coaxis.Core/Telescope.cs
// Purpose:
//   Which kind of telescope a profile belongs to, which mirrors its screws tilt, and what else the user said about it.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using System.Text.Json.Serialization;

namespace Coaxis.Core;

/// <summary>The kind of telescope. JSON is <c>"sct"</c> or <c>"rc"</c>.</summary>
[JsonConverter(typeof(RawValueEnumConverter<TelescopeType>))]
public enum TelescopeType
{
    /// <summary>Schmidt-Cassegrain: only the secondary mirror has collimation screws.</summary>
    Sct,

    /// <summary>Ritchey-Chrétien: both mirrors have collimation screws.</summary>
    Rc,
}

/// <summary>The mirror that a set of screws A, B and C tilts. JSON is <c>"secondary"</c> or <c>"primary"</c>.</summary>
[JsonConverter(typeof(RawValueEnumConverter<Mirror>))]
public enum Mirror
{
    /// <summary>The small mirror; its screws are reached from the front of the telescope.</summary>
    Secondary,

    /// <summary>The large mirror; its screws are reached from behind the telescope.</summary>
    Primary,
}

/// <summary>The user's answer to a question about the telescope. JSON is <c>"unknown"</c>, <c>"no"</c> or <c>"yes"</c>.</summary>
[JsonConverter(typeof(RawValueEnumConverter<Answer>))]
public enum Answer
{
    /// <summary>The user does not know.</summary>
    Unknown,

    /// <summary>No.</summary>
    No,

    /// <summary>Yes.</summary>
    Yes,
}

/// <summary>What the user said about a telescope. The default value is an SCT, as are profiles saved without one.</summary>
/// <param name="Type">The kind of telescope.</param>
/// <param name="FocuserMovesWithPrimary">RC only: whether the primary's screws also tilt the focuser.</param>
/// <param name="HasReducerOrFlattener">RC only: whether a reducer or flattener is fitted.</param>
/// <param name="PrimaryHasLocks">RC only: whether the primary has locking screws besides the adjusting screws.</param>
public readonly record struct Telescope(TelescopeType Type, Answer FocuserMovesWithPrimary = Answer.Unknown, Answer HasReducerOrFlattener = Answer.Unknown,
    Answer PrimaryHasLocks = Answer.Unknown)
{
    /// <summary>The mirror adjusted by the star in the centre of the field: the primary of an RC, the secondary of an SCT.</summary>
    [JsonIgnore]
    public Mirror CenterStarMirror => Type == TelescopeType.Rc ? Mirror.Primary : Mirror.Secondary;

    /// <summary>
    /// Whether the app can guide this telescope with a screw calibration: one of the mirror adjusted by the star in the centre
    /// of the field, or for an RC also one of the secondary, made with the field stars.
    /// </summary>
    /// <param name="calibration">The screw calibration.</param>
    /// <returns>False when it no longer applies.</returns>
    public bool CanUse(ScrewCalibration calibration) =>
        calibration.Mode == AnalysisMode.Field ? Type == TelescopeType.Rc && calibration.Mirror == Mirror.Secondary : calibration.Mirror == CenterStarMirror;
}
