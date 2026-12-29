// Coaxis.App/Views/LargeView.xaml.cs
// Purpose:
//   The large display: puts its parts in their places, and shows the drawing and buttons of each step.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Coaxis.ViewModels;
using Coaxis.ViewModels.Drawing;
using Coaxis.ViewModels.Panels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Coaxis.App.Views;

/// <summary>The large display. The live star is not part of it: the page puts it where <see cref="StarPlace"/> says.</summary>
public sealed partial class LargeView : UserControl
{
    /// <summary>Creates the view.</summary>
    /// <param name="display">What it shows.</param>
    public LargeView(LargeDisplayViewModel display)
    {
        Display = display;
        InitializeComponent();
        Bar.Height = LargeLayout.BarHeight;
        ButtonPlace.Child = new GuidanceButtons(display.Guidance);
        Display.PropertyChanged += (_, _) => Update();
        Update();
    }

    /// <summary>Raised when the star has another place.</summary>
    internal event Action? StarPlaceChanged;

    /// <summary>What the view shows.</summary>
    internal LargeDisplayViewModel Display { get; }

    /// <summary>Where the live star belongs; without a size before the first layout.</summary>
    internal ViewRect StarPlace { get; private set; }

    /// <summary>Shows the drawing, the color and the buttons of the step.</summary>
    private void Update()
    {
        Diagram.Visibility = Show.If(Display.Turn is not null);
        if (Display.Turn is { } turn) Diagram.ShowTurn(Display.Guidance.Mirror, Display.Guidance.ScrewDrawings, turn.Screw, turn.Tighten);
        Apply.Visibility = Show.If(Display.CanApply);
        var style = (Style)Resources[Display.Kind == LargeDisplayKind.Collimated ? "GoodLargeText" : "LargeText"];
        if (HeadlineLine.Style != style) HeadlineLine.Style = style;
    }

    /// <summary>The view has another size.</summary>
    /// <param name="sender">This view.</param>
    /// <param name="e">The new size.</param>
    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        LargeLayout at = LargeLayout.Arrange(e.NewSize.Width, e.NewSize.Height);
        Canvas.SetLeft(Words, at.Words.X);
        Canvas.SetTop(Words, at.Words.Y);
        Words.Width = at.Words.Width;
        Words.MaxHeight = at.Words.Height;
        foreach (TextBlock line in new[] { ScrewLine, HeadlineLine, AmountLine })
        {
            line.FontSize = at.FontSize;
            line.LineHeight = LargeLayout.LineSpacing * at.FontSize;
        }
        DetailLine.FontSize = at.DetailSize;
        DetailLine.LineHeight = LargeLayout.LineSpacing * at.DetailSize;
        Canvas.SetLeft(Diagram, at.Diagram.X);
        Canvas.SetTop(Diagram, at.Diagram.Y);
        Diagram.Resize(at.Diagram.Width);
        Canvas.SetLeft(ReadingLine, at.Reading.X);
        Canvas.SetTop(ReadingLine, at.Reading.Y);
        ReadingLine.Width = at.Reading.Width;
        ReadingLine.Height = at.Reading.Height;
        StarPlace = at.Star;
        StarPlaceChanged?.Invoke();
    }
}
