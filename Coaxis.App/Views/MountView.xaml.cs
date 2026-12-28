// Coaxis.App/Views/MountView.xaml.cs
// Purpose:
//   Picking and connecting the mount, moving it and centering the star.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using Coaxis.Core;
using Coaxis.ViewModels;
using Coaxis.ViewModels.Panels;
using Microsoft.UI.Xaml.Controls;

namespace Coaxis.App.Views;

/// <summary>The mount panel.</summary>
public sealed partial class MountView : UserControl
{
    /// <summary>True while the controls are being set, so their changes are not the user's.</summary>
    private bool isUpdating;

    /// <summary>The log lines on screen.</summary>
    private IReadOnlyList<MountLogEntry>? shownLog;

    /// <summary>Creates the panel.</summary>
    /// <param name="mount">What it shows.</param>
    public MountView(MountViewModel mount)
    {
        Mount = mount;
        InitializeComponent();
        Pad.Use(mount);
        Speed.Changed += rate => Mount.JogRate = (int)rate;
        Mount.PropertyChanged += (_, _) => Update();
        Update();
    }

    /// <summary>The user wants the star guide.</summary>
    internal event Action? FindStarAsked;

    /// <summary>What the panel shows.</summary>
    internal MountViewModel Mount { get; }

    /// <summary>Ends a move.</summary>
    internal void EndJog() => Pad.End();

    /// <summary>Shows what the bindings cannot.</summary>
    private void Update()
    {
        ConnectButton.Visibility = Show.If(Mount.ConnectCommand.CanExecute(null));
        DisconnectButton.Visibility = Show.If(Mount.DisconnectCommand.CanExecute(null));
        Speed.Set(Mount.JogRate, SlewRate.Min, SlewRate.Max);
        isUpdating = true;
        try
        {
            if (Found.ItemsSource != Mount.FoundMounts) Found.ItemsSource = Mount.FoundMounts;
            Found.SelectedItem = Mount.SelectedMount;
            Found.Visibility = Show.If(Mount.FoundMounts.Count > 0);
        }
        finally { isUpdating = false; }
        if (Log.IsExpanded) ShowLog();
    }

    /// <summary>The user chose one of the mounts found.</summary>
    /// <param name="sender">The list.</param>
    /// <param name="e">Unused.</param>
    private void OnFound(object sender, SelectionChangedEventArgs e)
    {
        if (!isUpdating) Mount.SelectedMount = Found.SelectedItem as MountChoice;
    }

    /// <summary>Opens the star guide.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Unused.</param>
    private void OnFindStar(object sender, Microsoft.UI.Xaml.RoutedEventArgs e) => FindStarAsked?.Invoke();

    /// <summary>The log is opening.</summary>
    /// <param name="sender">The expander.</param>
    /// <param name="args">Unused.</param>
    private void OnLogOpening(Expander sender, ExpanderExpandingEventArgs args) => ShowLog();

    /// <summary>Writes the log lines, unless they are on screen already.</summary>
    private void ShowLog()
    {
        IReadOnlyList<MountLogEntry> lines = Mount.LogLines;
        if (lines == shownLog) return;
        shownLog = lines;
        LogText.Text = string.Join("\n", lines.Select(Display.LogLine));
    }
}
