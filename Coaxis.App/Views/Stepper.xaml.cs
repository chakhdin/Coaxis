// Coaxis.App/Views/Stepper.xaml.cs
// Purpose:
//   A number with buttons to lower and raise it.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Coaxis.App.Views;

/// <summary>A number the user changes in steps.</summary>
public sealed partial class Stepper : UserControl
{
    /// <summary>The number.</summary>
    private double value;

    /// <summary>The lowest number.</summary>
    private double minimum;

    /// <summary>The highest number.</summary>
    private double maximum;

    /// <summary>Creates the control.</summary>
    public Stepper() => InitializeComponent();

    /// <summary>The user asked for another number; it is shown once <see cref="Set"/> is called with it.</summary>
    internal event Action<double>? Changed;

    /// <summary>What the number is.</summary>
    public string Label
    {
        get => LabelText.Text;
        set
        {
            LabelText.Text = value;
            AutomationProperties.SetName(Less, Texts.Format("StepperLower", value));
            AutomationProperties.SetName(More, Texts.Format("StepperRaise", value));
        }
    }

    /// <summary>The text around the number, with {0} for the number, such as "{0}°".</summary>
    public string Format { get; set; } = "{0}";

    /// <summary>The size of a step.</summary>
    public double Step { get; set; } = 1;

    /// <summary>Shows a number.</summary>
    /// <param name="number">The number.</param>
    /// <param name="lowest">The lowest the user can choose.</param>
    /// <param name="highest">The highest the user can choose.</param>
    internal void Set(double number, double lowest, double highest)
    {
        (value, minimum, maximum) = (number, lowest, highest);
        ValueText.Text = string.Format(CultureInfo.InvariantCulture, Format, number.ToString("0", CultureInfo.InvariantCulture));
        Less.IsEnabled = number - Step >= lowest;
        More.IsEnabled = number + Step <= highest;
    }

    /// <summary>One step down.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Unused.</param>
    private void OnLess(object sender, RoutedEventArgs e)
    {
        if (value - Step >= minimum) Changed?.Invoke(value - Step);
    }

    /// <summary>One step up.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Unused.</param>
    private void OnMore(object sender, RoutedEventArgs e)
    {
        if (value + Step <= maximum) Changed?.Invoke(value + Step);
    }
}
