// Coaxis.App/Views/ScrewDiagram.cs
// Purpose:
//   The three screws of a mirror, with the one to turn and which way.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using Coaxis.App.Themes;
using Coaxis.Core;
using Coaxis.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace Coaxis.App.Views;

/// <summary>
/// A mirror's screws as the user looks at them, the secondary from the front and the primary from behind: A where the
/// user has turned it, B and C clockwise from it. The primary has the focuser in its middle.
/// </summary>
public sealed partial class ScrewDiagram : Canvas
{
    /// <summary>The mirror.</summary>
    private Mirror mirror;

    /// <summary>How far the drawings are turned.</summary>
    private ScrewDrawings drawings;

    /// <summary>The screw to turn, or null.</summary>
    private ScrewID? screw;

    /// <summary>Whether to tighten it.</summary>
    private bool tighten = true;

    /// <summary>Creates the diagram.</summary>
    public ScrewDiagram()
    {
        ActualThemeChanged += (_, _) => Draw();
        Loaded += (_, _) => Draw();
    }

    /// <summary>Shows a turn.</summary>
    /// <param name="of">The mirror.</param>
    /// <param name="turned">How far the drawings are turned.</param>
    /// <param name="which">The screw, or null for none.</param>
    /// <param name="tightens">Whether to tighten it.</param>
    internal void ShowTurn(Mirror of, ScrewDrawings turned, ScrewID? which, bool tightens)
    {
        if (of == mirror && turned == drawings && which == screw && tightens == tighten && Children.Count > 0) return;
        mirror = of;
        drawings = turned;
        screw = which;
        tighten = tightens;
        Draw();
    }

    /// <summary>Gives the diagram another size and draws it at once: its own SizeChanged does not come reliably.</summary>
    /// <param name="size">The width and the height.</param>
    internal void Resize(double size)
    {
        if (size == Width && size == Height) return;
        Width = Height = size;
        Draw();
    }

    /// <summary>The width of the lines, which grows with a large drawing.</summary>
    /// <param name="r">Half the size of the drawing.</param>
    /// <returns>The width.</returns>
    private static double LineWidth(double r) => Math.Max(1.5, 0.035 * r);

    /// <summary>Draws everything.</summary>
    private void Draw()
    {
        Children.Clear();
        AutomationProperties.SetName(this, screw is { } s ? Texts.Format("DiagramScrew", s.Label())
            : mirror == Mirror.Primary ? Texts.Get("DiagramScrewsPrimary") : Texts.Get("DiagramScrews"));
        double r = Math.Min(Width, Height) / 2;
        if (!double.IsFinite(r) || r <= 1) return;
        Rgba white = new(255, 255, 255), turn = tighten ? new Rgba(255, 214, 10) : new Rgba(255, 159, 10);
        Add(new Ellipse { Width = 2 * r - 2, Height = 2 * r - 2, Stroke = Brush(white with { A = 128 }), StrokeThickness = 1.5 }, 1, 1);
        if (mirror == Mirror.Primary)
            Add(new Ellipse { Width = 0.26 * r, Height = 0.26 * r, Stroke = Brush(white with { A = 128 }), StrokeThickness = 1.5 }, 0.87 * r, 0.87 * r); // inside the arrows
        foreach (ScrewID id in Enum.GetValues<ScrewID>())
        {
            double angle = drawings.ClockHour(mirror, id) * Math.PI / 6 - Math.PI / 2; // 12 is at the top
            var at = new Point(r + 0.58 * r * Math.Cos(angle), r + 0.58 * r * Math.Sin(angle)); // the arrow stays in the drawing at every hour
            bool on = id == screw;
            double dot = 0.2 * r;
            Add(new Ellipse { Width = 2 * dot, Height = 2 * dot, Fill = Brush(on ? turn : white with { A = 89 }) }, at.X - dot, at.Y - dot);
            var label = new TextBlock
            {
                Text = id.Label(), FontSize = Math.Max(8, 0.24 * r), FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                Foreground = Brush(on ? new Rgba(0, 0, 0) : white),
            };
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Add(label, at.X - label.DesiredSize.Width / 2, at.Y - label.DesiredSize.Height / 2);
            if (on) AddTurn(at, dot * 1.7, 0.12 * r, turn, LineWidth(r));
        }
    }

    /// <summary>Draws the curved arrow around a screw.</summary>
    /// <param name="center">The screw.</param>
    /// <param name="radius">The arrow's distance from its middle.</param>
    /// <param name="head">The length of the arrow's head.</param>
    /// <param name="color">Its color.</param>
    /// <param name="width">The width of its lines.</param>
    private void AddTurn(Point center, double radius, double head, Rgba color, double width)
    {
        double one = (-150 - 60) * Math.PI / 180, other = 0; // 210 degrees, over the top of the screw
        (double start, double end) = tighten ? (one, other) : (other, one);
        // The point on the arc at an angle in radians.
        Point On(double angle) => new(center.X + radius * Math.Cos(angle), center.Y + radius * Math.Sin(angle));
        var arc = new PathFigure { StartPoint = On(start) };
        arc.Segments.Add(new ArcSegment
        {
            Point = On(end), Size = new Size(radius, radius), IsLargeArc = true,
            SweepDirection = tighten ? SweepDirection.Clockwise : SweepDirection.Counterclockwise,
        });
        var shape = new PathGeometry();
        shape.Figures.Add(arc);
        double way = end + (tighten ? Math.PI / 2 : -Math.PI / 2);
        Point tip = On(end);
        foreach (double side in new[] { -0.5, 0.5 })
        {
            var line = new PathFigure { StartPoint = tip };
            line.Segments.Add(new LineSegment { Point = new Point(tip.X - head * Math.Cos(way + side), tip.Y - head * Math.Sin(way + side)) });
            shape.Figures.Add(line);
        }
        Children.Add(new Microsoft.UI.Xaml.Shapes.Path { Data = shape, Stroke = Brush(color), StrokeThickness = width });
    }

    /// <summary>Adds an element.</summary>
    /// <param name="element">The element.</param>
    /// <param name="left">Its left edge.</param>
    /// <param name="top">Its top edge.</param>
    private void Add(FrameworkElement element, double left, double top)
    {
        SetLeft(element, left);
        SetTop(element, top);
        Children.Add(element);
    }

    /// <summary>A brush for now.</summary>
    /// <param name="day">The day color.</param>
    /// <returns>The brush.</returns>
    private static SolidColorBrush Brush(Rgba day) => new(NightTheme.Now(day));
}
