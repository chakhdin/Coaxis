// Coaxis.ViewModels/Drawing/LargeLayout.cs
// Purpose:
//   Where the parts of the large display are, and how large its letters are.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

namespace Coaxis.ViewModels.Drawing;

/// <summary>A place in a view, in units of 1/96 inch.</summary>
/// <param name="X">The left edge.</param>
/// <param name="Y">The top edge.</param>
/// <param name="Width">The width.</param>
/// <param name="Height">The height.</param>
public readonly record struct ViewRect(double X, double Y, double Width, double Height);

/// <summary>
/// The large display: the words as large as fit, with the drawing of the screws and the star beside them, or below them
/// in a tall window. A bar at the bottom stays free for the buttons.
/// </summary>
/// <param name="Words">The words: three lines of the instruction and two small ones.</param>
/// <param name="Diagram">The drawing of the screws; a square.</param>
/// <param name="Star">The live star; a square.</param>
/// <param name="Reading">The line of text below the star; wider than a small star, so that the text fits.</param>
/// <param name="FontSize">The size of the instruction's letters. It does not depend on the words, so it never jumps.</param>
/// <param name="DetailSize">The size of the letters of the small lines.</param>
public readonly record struct LargeLayout(ViewRect Words, ViewRect Diagram, ViewRect Star, ViewRect Reading, double FontSize, double DetailSize)
{
    /// <summary>The height of the bar at the bottom: that of the Stop button with its margins.</summary>
    public const double BarHeight = 96;

    /// <summary>The height of the line of text below the star.</summary>
    public const double CaptionHeight = 22;

    /// <summary>The height of a line, in font sizes.</summary>
    public const double LineSpacing = 1.2;

    /// <summary>The most letters in a line of the instruction: "1 15/16 turns".</summary>
    internal const int LineLength = 13;

    /// <summary>The lines of the instruction: screw, direction and amount.</summary>
    internal const int Lines = 3;

    /// <summary>The space around and between the parts.</summary>
    private const double Gap = 16;

    /// <summary>The width of a letter, in font sizes: a little more than the average of semi-bold Segoe UI.</summary>
    private const double LetterWidth = 0.56;

    /// <summary>The size of the small letters, in sizes of the large ones.</summary>
    private const double DetailShare = 0.25;

    /// <summary>The smallest size of the small letters.</summary>
    private const double LeastDetail = 14;

    /// <summary>Arranges the parts in a window, in the way that gives the larger letters.</summary>
    /// <param name="width">The width inside the window.</param>
    /// <param name="height">The height inside the window.</param>
    /// <returns>The layout.</returns>
    public static LargeLayout Arrange(double width, double height)
    {
        double wide = Math.Max(0, width - 3 * Gap), high = Math.Max(0, height - BarHeight - 2 * Gap);

        // Side by side: the words left, the screws above the star at the right.
        double words = 0.66 * wide, side = wide - words;
        double square = Math.Max(0, Math.Min(side, (high - Gap - CaptionHeight) / 2));
        double left = 2 * Gap + words + (side - square) / 2;
        var beside = Make(new ViewRect(Gap, Gap, words, high), new ViewRect(left, Gap, square, square),
            new ViewRect(left, 2 * Gap + square, square, square), new ViewRect(2 * Gap + words, 2 * (Gap + square), side, CaptionHeight));

        // Stacked: the words above, the screws and the star next to each other below.
        double top = 0.62 * high, half = wide / 2;
        square = Math.Max(0, Math.Min(half, high - top - Gap - CaptionHeight));
        double below = 2 * Gap + top, inset = (half - square) / 2;
        var stacked = Make(new ViewRect(Gap, Gap, wide + Gap, top), new ViewRect(Gap + inset, below, square, square),
            new ViewRect(2 * Gap + half + inset, below, square, square), new ViewRect(2 * Gap + half, below + square, half, CaptionHeight));

        return stacked.FontSize > beside.FontSize ? stacked : beside;
    }

    /// <summary>Makes a layout with the largest letters that fit.</summary>
    /// <param name="words">The place of the words.</param>
    /// <param name="diagram">The place of the drawing.</param>
    /// <param name="star">The place of the star.</param>
    /// <param name="reading">The place of the line below it.</param>
    /// <returns>The layout.</returns>
    private static LargeLayout Make(ViewRect words, ViewRect diagram, ViewRect star, ViewRect reading)
    {
        // The two small lines take their share, or their smallest size where that is more.
        double byHeight = Math.Min(words.Height / (LineSpacing * (Lines + 2 * DetailShare)),
            (words.Height / LineSpacing - 2 * LeastDetail) / Lines);
        double font = Math.Max(1, Math.Min(byHeight, words.Width / (LineLength * LetterWidth))); // WinUI refuses a size of 0
        return new LargeLayout(words, diagram, star, reading, font, Math.Max(LeastDetail, DetailShare * font));
    }
}
