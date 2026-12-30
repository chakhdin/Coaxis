// Coaxis.App/Views/TelescopeView.xaml.cs
// Purpose:
//   The type of a telescope, and the questions about an RC.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Coaxis.Core;
using Microsoft.UI.Xaml.Controls;

namespace Coaxis.App.Views;

/// <summary>Lets the user say what kind of telescope it is.</summary>
public sealed partial class TelescopeView : UserControl
{
    /// <summary>True while the controls are being set, so their changes are not the user's.</summary>
    private bool isUpdating;

    /// <summary>Creates the control.</summary>
    public TelescopeView() => InitializeComponent();

    /// <summary>The user chose something else.</summary>
    internal event Action<Telescope>? Changed;

    /// <summary>Shows what is known about a telescope.</summary>
    /// <param name="telescope">What the user said about it.</param>
    internal void Set(Telescope telescope)
    {
        isUpdating = true;
        try
        {
            Kind.SelectedIndex = (int)telescope.Type;
            FocuserMoves.SelectedIndex = (int)telescope.FocuserMovesWithPrimary;
            Locks.SelectedIndex = (int)telescope.PrimaryHasLocks;
            Reducer.SelectedIndex = (int)telescope.HasReducerOrFlattener;
            Questions.Visibility = Show.If(telescope.Type == TelescopeType.Rc);
        }
        finally { isUpdating = false; }
    }

    /// <summary>The user made a choice.</summary>
    /// <param name="sender">The list.</param>
    /// <param name="e">Unused.</param>
    private void OnChoice(object sender, SelectionChangedEventArgs e)
    {
        if (isUpdating || Kind.SelectedIndex < 0 || FocuserMoves.SelectedIndex < 0 || Locks.SelectedIndex < 0 || Reducer.SelectedIndex < 0) return;
        Changed?.Invoke(new Telescope((TelescopeType)Kind.SelectedIndex, (Answer)FocuserMoves.SelectedIndex, (Answer)Reducer.SelectedIndex, (Answer)Locks.SelectedIndex));
    }
}
