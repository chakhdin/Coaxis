// Coaxis.Cameras/AscomFrames.cs
// Purpose:
//   Which part of an ASCOM camera's sensor is read, and how its pixels become the analyser's image.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Coaxis.Core;

namespace Coaxis.Cameras;

/// <summary>The sensor of an ASCOM camera and the zooms it allows.</summary>
public sealed class AscomSensor
{
    /// <summary>The width aimed at for the whole sensor's picture.</summary>
    private const double PictureWidth = 960;

    /// <summary>How many sensor pixels make one picture pixel at 1x, along each side.</summary>
    private readonly int full;

    /// <summary>The side of the repeating pattern of colour filters.</summary>
    private readonly int cell;

    /// <summary>Describes a sensor.</summary>
    /// <param name="width">Its width in pixels.</param>
    /// <param name="height">Its height in pixels.</param>
    /// <param name="type">ASCOM's SensorType, or null when the driver does not tell it.</param>
    public AscomSensor(int width, int height, int? type)
    {
        Width = width;
        Height = height;
        // Blocks are a multiple of it, so that the pattern averages out.
        cell = type switch
        {
            0 or 1 => 1, // no filters, or every pixel has all colours
            2 or 3 or null => 2, // RGGB, CMYG; a sensor of unknown type may have such a pattern too
            _ => 4, // CMYG2, LRGB, and patterns that ASCOM may add
        };
        int nearest = (int)Math.Round(width / PictureWidth, MidpointRounding.AwayFromZero), step = 2 * cell;
        full = nearest >= step ? nearest / step * step : cell;
        ZoomRange = full >= step ? ZwoRegion.ZoomRange : new ClosedRange(1, 1);
    }

    /// <summary>The width in pixels.</summary>
    public int Width { get; }

    /// <summary>The height in pixels.</summary>
    public int Height { get; }

    /// <summary>1 to 2, or only 1 when half the scaling would show the colour filters or enlarge pixels.</summary>
    public ClosedRange ZoomRange { get; }

    /// <summary>The part to read for a picture of the whole field: all of the sensor, as fine as is useful.</summary>
    public ZwoRegion Field => new(0, 0, Width, Height, ZwoRegion.FieldDownscale(Width, cell));

    /// <summary>The part to read for a zoom: at 1x all of the sensor, at 2x its middle at twice the size.</summary>
    /// <param name="zoom">The zoom, 1 or 2.</param>
    /// <returns>The part.</returns>
    public ZwoRegion Region(double zoom) => zoom < 1.5 ? new ZwoRegion(0, 0, Width, Height, full)
        : ZwoRegion.Centered(Width, Height, zoom) with { Downscale = full / 2 };
}

/// <summary>Turns ASCOM pictures into the analyser's 8-bit image.</summary>
public static class AscomFrameConverter
{
    /// <summary>Averages blocks of pixels, and the colours of each.</summary>
    /// <param name="image">The picture.</param>
    /// <param name="part">The part of it to use, and the side of a block.</param>
    /// <param name="white">The value of a saturated pixel, more than 0.</param>
    /// <param name="marksSaturation">Whether a block with a saturated pixel becomes 255: with colour filters, one colour saturates before the average shows it.</param>
    /// <returns>The image; pixels that do not fill a block are left out.</returns>
    /// <exception cref="ArgumentException">When the part is not inside the picture or smaller than a block.</exception>
    public static LumaImage Luma(AscomImage image, ZwoRegion part, int white, bool marksSaturation = false)
    {
        ArgumentNullException.ThrowIfNull(image);
        int f = Math.Max(1, part.Downscale), w = part.Width / f, h = part.Height / f, run = f * image.Planes;
        if (w <= 0 || h <= 0 || part.X < 0 || part.Y < 0 || part.X + part.Width > image.Width || part.Y + part.Height > image.Height)
            throw new ArgumentException("The part is not inside the picture.", nameof(part));
        var pixels = new byte[w * h];
        var sums = new long[h];
        var isSaturated = new bool[h];
        double saturated = marksSaturation ? 0.99 * white : double.PositiveInfinity;
        double factor = 255.0 / ((double)white * f * run);
        for (int x = 0; x < w; x++)
        {
            Array.Clear(sums);
            Array.Clear(isSaturated);
            for (int dx = 0; dx < f; dx++)
            {
                ReadOnlySpan<int> column = image.Values.AsSpan(((part.X + x * f + dx) * image.Height + part.Y) * image.Planes, h * run);
                for (int y = 0, at = 0; y < sums.Length; y++)
                {
                    for (int i = 0; i < run; i++, at++)
                    {
                        sums[y] += column[at];
                        if (column[at] >= saturated) isSaturated[y] = true;
                    }
                }
            }
            for (int y = 0; y < sums.Length; y++) pixels[y * w + x] = isSaturated[y] ? (byte)255 : (byte)Math.Clamp(sums[y] * factor + 1e-6, 0, 255);
        }
        return new LumaImage(w, h, pixels);
    }
}
