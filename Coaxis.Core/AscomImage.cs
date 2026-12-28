// Coaxis.Core/AscomImage.cs
// Purpose:
//   A picture as ASCOM cameras give it, and how it is read from a COM array, from Alpaca's ImageBytes and from
//   Alpaca's JSON.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Coaxis.Core;

/// <summary>
/// The pixels of one exposure in the camera's own units. ASCOM's order is by column: the pixel at x, y starts at
/// <c>(x * Height + y) * Planes</c>, and its planes follow each other.
/// </summary>
/// <param name="Width">The width in pixels.</param>
/// <param name="Height">The height in pixels.</param>
/// <param name="Planes">1, or the number of colours that every pixel has.</param>
/// <param name="Values">The values, Width * Height * Planes of them.</param>
public sealed record AscomImage(int Width, int Height, int Planes, int[] Values)
{
    /// <summary>The media type of Alpaca's binary pictures.</summary>
    internal const string BytesMediaType = "application/imagebytes";

    /// <summary>The length of the header of a binary picture, version 1.</summary>
    private const int HeaderLength = 44;

    /// <summary>Reads the array that a COM driver gives: [x, y] or [x, y, plane].</summary>
    /// <param name="array">The array.</param>
    /// <returns>The picture.</returns>
    /// <exception cref="InvalidCastException">When it is not a picture.</exception>
    /// <exception cref="OverflowException">When a value is too large.</exception>
    public static AscomImage FromArray(Array array)
    {
        if (array.Rank is not (2 or 3) || array.Length == 0) throw new InvalidCastException();
        var values = new int[array.Length];
        if (array.GetType().GetElementType() == typeof(int)) Buffer.BlockCopy(array, 0, values, 0, Buffer.ByteLength(array));
        else
        {
            int at = 0;
            foreach (object? value in array) values[at++] = Convert.ToInt32(value);
        }
        return new AscomImage(array.GetLength(0), array.GetLength(1), array.Rank == 3 ? array.GetLength(2) : 1, values);
    }

    /// <summary>Reads Alpaca's ImageBytes: a header of little-endian numbers, then the pixels.</summary>
    /// <param name="data">The answer's body.</param>
    /// <returns>The picture, or null when it is damaged.</returns>
    /// <exception cref="AscomException">When the camera reports an error instead of a picture.</exception>
    internal static AscomImage? FromBytes(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderLength || Number(data, 0) != 1) return null;
        int error = Number(data, 4), start = Number(data, 16);
        if (start < HeaderLength || start > data.Length) return null;
        ReadOnlySpan<byte> pixels = data[start..];
        if (error != 0) throw AscomException.FromNumber(error, Encoding.UTF8.GetString(pixels));
        int type = Number(data, 24), rank = Number(data, 28), width = Number(data, 32), height = Number(data, 36);
        int planes = rank == 3 ? Number(data, 40) : 1;
        int size = type switch { 6 => 1, 1 or 8 => 2, 2 or 4 or 9 => 4, 3 => 8, _ => 0 };
        if (size == 0 || rank is not (2 or 3) || width <= 0 || height <= 0 || planes is <= 0 or > 16) return null;
        long count = (long)width * height * planes;
        if (count * size > pixels.Length) return null;
        pixels = pixels[..(int)(count * size)];
        var values = new int[count];
        switch (type)
        {
            case 1: Copy(MemoryMarshal.Cast<byte, short>(pixels), values, static v => v); break;
            case 2: MemoryMarshal.Cast<byte, int>(pixels).CopyTo(values); break;
            case 3: Copy(MemoryMarshal.Cast<byte, double>(pixels), values, static v => (int)v); break;
            case 4: Copy(MemoryMarshal.Cast<byte, float>(pixels), values, static v => (int)v); break;
            case 6: Copy(pixels, values, static v => v); break;
            case 8: Copy(MemoryMarshal.Cast<byte, ushort>(pixels), values, static v => v); break;
            default: Copy(MemoryMarshal.Cast<byte, uint>(pixels), values, static v => (int)Math.Min(v, int.MaxValue)); break;
        }
        return new AscomImage(width, height, planes, values);
    }

    /// <summary>Reads the nested arrays of Alpaca's JSON: [x][y] or [x][y][plane].</summary>
    /// <param name="value">The outer array.</param>
    /// <returns>The picture, or null when it is not one.</returns>
    internal static AscomImage? FromJson(JsonElement value)
    {
        int width = Length(value), height = width > 0 ? Length(value[0]) : 0;
        if (height == 0) return null;
        int planes = Math.Max(1, Length(value[0][0]));
        var values = new List<int>(width * height * planes);
        foreach (JsonElement column in value.EnumerateArray())
        {
            if (Length(column) != height) return null;
            foreach (JsonElement pixel in column.EnumerateArray())
            {
                if (pixel.ValueKind == JsonValueKind.Array)
                {
                    if (Length(pixel) != planes) return null;
                    foreach (JsonElement plane in pixel.EnumerateArray()) values.Add(plane.GetInt32());
                }
                else values.Add(pixel.GetInt32());
            }
        }
        return values.Count == (long)width * height * planes ? new AscomImage(width, height, planes, values.ToArray()) : null;

        // The length of an array; 0 for anything else.
        static int Length(JsonElement json) => json.ValueKind == JsonValueKind.Array ? json.GetArrayLength() : 0;
    }

    /// <summary>Reads a number of the header.</summary>
    /// <param name="data">The body.</param>
    /// <param name="at">Where it starts.</param>
    /// <returns>The number.</returns>
    private static int Number(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadInt32LittleEndian(data[at..]);

    /// <summary>Converts pixels one by one.</summary>
    /// <typeparam name="T">Their type.</typeparam>
    /// <param name="from">The pixels.</param>
    /// <param name="to">Receives them.</param>
    /// <param name="convert">Converts one.</param>
    private static void Copy<T>(ReadOnlySpan<T> from, int[] to, Func<T, int> convert)
    {
        for (int i = 0; i < to.Length; i++) to[i] = convert(from[i]);
    }
}
