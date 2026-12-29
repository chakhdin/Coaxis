// Coaxis.Core/ScrewDrawings.cs
// Purpose:
//   How far the user has turned the drawing of each mirror's screws, and where that puts the screws.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Coaxis.Core;

/// <summary>
/// The angle of each mirror's drawing of the screws, so that it matches the telescope. Only drawings use it: screw
/// calibrations and instructions go by the screws' letters. The default value has screw A at 10 o'clock on both mirrors. JSON is
/// <c>{"secondary": 30, "primary": 0}</c>, in degrees.
/// </summary>
[JsonConverter(typeof(ScrewDrawingsJsonConverter))]
public readonly record struct ScrewDrawings
{
    /// <summary>How far one press turns a drawing, degrees: one clock hour.</summary>
    private const int Step = 30;

    /// <summary>Where screw A is in a drawing that has not been turned, in clock hours.</summary>
    private const int FirstHour = 10;

    /// <summary>Takes saved angles.</summary>
    /// <param name="secondary">The secondary's angle.</param>
    /// <param name="primary">The primary's angle. An angle that no number of presses gives becomes 0.</param>
    internal ScrewDrawings(int secondary, int primary)
    {
        Secondary = Valid(secondary);
        Primary = Valid(primary);
    }

    /// <summary>How far the secondary's drawing is turned clockwise: 0 to 330 degrees, in steps of 30.</summary>
    public int Secondary { get; }

    /// <summary>How far the primary's drawing is turned clockwise: 0 to 330 degrees, in steps of 30.</summary>
    public int Primary { get; }

    /// <summary>Turns one mirror's drawing a further clock hour clockwise.</summary>
    /// <param name="mirror">The mirror.</param>
    /// <returns>The new angles; after 12 turns the first ones.</returns>
    public ScrewDrawings Rotated(Mirror mirror) => mirror == Mirror.Primary
        ? new ScrewDrawings(Secondary, (Primary + Step) % 360)
        : new ScrewDrawings((Secondary + Step) % 360, Primary);

    /// <summary>Where a screw is in a mirror's drawing. B and C follow A clockwise, a third of a turn apart.</summary>
    /// <param name="mirror">The mirror.</param>
    /// <param name="screw">The screw.</param>
    /// <returns>The clock hour, 1 to 12.</returns>
    public int ClockHour(Mirror mirror, ScrewID screw)
    {
        int turned = (mirror == Mirror.Primary ? Primary : Secondary) / Step;
        return (FirstHour + turned + 4 * (int)screw - 1) % 12 + 1;
    }

    /// <summary>Checks an angle.</summary>
    /// <param name="angle">The angle, degrees.</param>
    /// <returns>The angle, or 0 when no number of presses gives it.</returns>
    private static int Valid(int angle) => angle is >= 0 and < 360 && angle % Step == 0 ? angle : 0;
}

/// <summary>Reads and writes <see cref="ScrewDrawings"/>. Damage only costs the angle: the profile holds things that are harder to replace.</summary>
public sealed class ScrewDrawingsJsonConverter : JsonConverter<ScrewDrawings>
{
    /// <summary>True: a null is read here too, as damage.</summary>
    public override bool HandleNull => true;

    /// <summary>Reads the angles; one that is missing or damaged is 0.</summary>
    /// <param name="reader">The reader, at the start of any value.</param>
    /// <param name="typeToConvert">Ignored.</param>
    /// <param name="options">Ignored.</param>
    /// <returns>The angles.</returns>
    public override ScrewDrawings Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using JsonDocument document = JsonDocument.ParseValue(ref reader);
        JsonElement saved = document.RootElement;
        return new ScrewDrawings(Angle("secondary"), Angle("primary"));

        // Reads one angle.
        int Angle(string name) => saved.ValueKind == JsonValueKind.Object && saved.TryGetProperty(name, out JsonElement value)
            && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int angle) ? angle : 0;
    }

    /// <summary>Writes both angles.</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The angles.</param>
    /// <param name="options">Ignored.</param>
    public override void Write(Utf8JsonWriter writer, ScrewDrawings value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteNumber("secondary", value.Secondary);
        writer.WriteNumber("primary", value.Primary);
        writer.WriteEndObject();
    }
}
