// Coaxis.ViewModels/Drawing/PictureLayout.cs
// Purpose:
//   Where the camera picture is on the screen.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using Coaxis.Core;

namespace Coaxis.ViewModels.Drawing;

/// <summary>The place of the picture in its view, or around it when only a part is shown.</summary>
/// <param name="X">The left edge.</param>
/// <param name="Y">The top edge.</param>
/// <param name="Width">The width.</param>
/// <param name="Height">The height.</param>
/// <param name="Scale">View units per pixel.</param>
public readonly record struct PictureLayout(double X, double Y, double Width, double Height, double Scale)
{
    /// <summary>Fits a picture in a view.</summary>
    /// <param name="imageWidth">The picture's width, pixels.</param>
    /// <param name="imageHeight">The picture's height, pixels.</param>
    /// <param name="viewWidth">The view's width.</param>
    /// <param name="viewHeight">The view's height.</param>
    /// <returns>The place, or null when one of them has no size.</returns>
    public static PictureLayout? Fit(int imageWidth, int imageHeight, double viewWidth, double viewHeight)
    {
        if (imageWidth <= 0 || imageHeight <= 0 || !double.IsFinite(viewWidth) || !double.IsFinite(viewHeight)) return null;
        double scale = Math.Min(viewWidth / imageWidth, viewHeight / imageHeight);
        if (scale <= 0) return null;
        double width = imageWidth * scale, height = imageHeight * scale;
        return new PictureLayout((viewWidth - width) / 2, (viewHeight - height) / 2, width, height, scale);
    }

    /// <summary>Places a picture so that a part of it is as large as fits in a view, and centered; the rest lies around it.</summary>
    /// <param name="imageWidth">The picture's width, pixels.</param>
    /// <param name="imageHeight">The picture's height, pixels.</param>
    /// <param name="part">The part.</param>
    /// <param name="viewWidth">The view's width.</param>
    /// <param name="viewHeight">The view's height.</param>
    /// <returns>The place of the whole picture, or null when the part or the view has no size.</returns>
    public static PictureLayout? FitPart(int imageWidth, int imageHeight, PixelRect part, double viewWidth, double viewHeight) =>
        Fit(part.Width, part.Height, viewWidth, viewHeight) is { } at
            ? new PictureLayout(at.X - part.X * at.Scale, at.Y - part.Y * at.Scale, imageWidth * at.Scale, imageHeight * at.Scale, at.Scale)
            : null;

    /// <summary>The place of a point of the picture; whole numbers are the middles of pixels.</summary>
    /// <param name="p">The point, pixels.</param>
    /// <returns>The point in the view.</returns>
    public Point2 Map(Point2 p) => new(X + (p.X + 0.5) * Scale, Y + (p.Y + 0.5) * Scale);
}
