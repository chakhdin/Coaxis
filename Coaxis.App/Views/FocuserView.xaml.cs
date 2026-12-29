// Coaxis.App/Views/FocuserView.xaml.cs
// Purpose:
//   The side of focus, and picking, connecting and moving the motor focuser.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Coaxis.Core;
using Coaxis.ViewModels;
using Coaxis.ViewModels.Panels;
using Microsoft.UI.Xaml.Controls;

namespace Coaxis.App.Views;

/// <summary>The focuser panel.</summary>
public sealed partial class FocuserView : UserControl
{
    /// <summary>True while the controls are being set, so their changes are not the user's.</summary>
    private bool isUpdating;

    /// <summary>Creates the panel.</summary>
    /// <param name="session">The session.</param>
    public FocuserView(ScopeSession session)
    {
        Focuser = new FocuserViewModel(session);
        InitializeComponent();
        Focuser.PropertyChanged += (_, _) => Update();
        Update();
    }

    /// <summary>What the panel shows.</summary>
    internal FocuserViewModel Focuser { get; }

    /// <summary>Shows what the bindings cannot.</summary>
    private void Update()
    {
        ConnectButton.Visibility = Show.Unless(Focuser.DisconnectCommand.CanExecute(null));
        DisconnectButton.Visibility = Show.If(Focuser.DisconnectCommand.CanExecute(null));
        isUpdating = true;
        try
        {
            if (Found.ItemsSource != Focuser.FoundFocusers) Found.ItemsSource = Focuser.FoundFocusers;
            Found.SelectedItem = Focuser.SelectedFocuser;
            Found.Visibility = Show.If(Focuser.FoundFocusers.Count > 0);
        }
        finally { isUpdating = false; }
    }

    /// <summary>The user chose one of the focusers found.</summary>
    /// <param name="sender">The list.</param>
    /// <param name="e">Unused.</param>
    private void OnFound(object sender, SelectionChangedEventArgs e)
    {
        if (!isUpdating) Focuser.SelectedFocuser = Found.SelectedItem as FocuserChoice;
    }
}
