// Coaxis.App/Views/GuidanceButtons.xaml.cs
// Purpose:
//   The buttons of the guidance: which belong to each step.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using Coaxis.ViewModels.Panels;
using Microsoft.UI.Xaml.Controls;

namespace Coaxis.App.Views;

/// <summary>The buttons of the guidance.</summary>
public sealed partial class GuidanceButtons : UserControl
{
    /// <summary>Creates the buttons.</summary>
    /// <param name="guidance">The guidance they act on.</param>
    public GuidanceButtons(GuidanceViewModel guidance)
    {
        Guidance = guidance;
        InitializeComponent();
        Guidance.PropertyChanged += (_, _) => Update();
        Update();
    }

    /// <summary>The guidance.</summary>
    internal GuidanceViewModel Guidance { get; }

    /// <summary>Shows the buttons that belong to the step.</summary>
    private void Update()
    {
        Defocus.Visibility = Show.If(Guidance.DefocusCommand.CanExecute(null));
        Inside.Visibility = Show.If(Guidance.InsideCommand.CanExecute(null));
        Outside.Visibility = Show.If(Guidance.OutsideCommand.CanExecute(null));
        OtherSide.Visibility = Show.If(Guidance.OtherSideCommand.CanExecute(null));
        CalibrateMount.Visibility = Show.If(Guidance.CalibrateMountCommand.CanExecute(null));
        SkipMount.Visibility = Show.If(Guidance.SkipMountCommand.CanExecute(null));
        Repeat.Visibility = Show.If(Guidance.RepeatCommand.CanExecute(null));
        Calibrate.Visibility = Show.If(Guidance.Panel is GuidancePanel.Uncalibrated or GuidancePanel.Doubtful || Guidance.HasFailed);
        Keep.Visibility = Show.If(Guidance.KeepCommand.CanExecute(null));
        Done.Visibility = Show.If(Guidance.DoneCommand.CanExecute(null));
        SwitchStep.Visibility = Show.If(Guidance.SwitchStepCommand.CanExecute(null));
        Fine.Visibility = Show.If(Guidance.SwitchToFineCommand.CanExecute(null));
        Cancel.Visibility = Show.If(Guidance.CancelCommand.CanExecute(null)); // also while the wizard is paused
    }
}
