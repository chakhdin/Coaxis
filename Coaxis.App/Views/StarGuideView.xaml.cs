// Coaxis.App/Views/StarGuideView.xaml.cs
// Purpose:
//   Bright stars to collimate on.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using Coaxis.ViewModels;
using Coaxis.ViewModels.Panels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Coaxis.App.Views;

/// <summary>The star guide, shown in a dialog.</summary>
public sealed partial class StarGuideView : UserControl
{
    /// <summary>Creates the guide.</summary>
    /// <param name="session">The session it shows.</param>
    public StarGuideView(ScopeSession session)
    {
        Guide = new StarGuideViewModel(session);
        InitializeComponent();
        Lowest.Changed += value => Guide.MinAltitude = value;
        Highest.Changed += value => Guide.MaxAltitude = value;
        Guide.PropertyChanged += (_, _) => Update();
        Update();
    }

    /// <summary>What the guide shows.</summary>
    internal StarGuideViewModel Guide { get; }

    /// <summary>Shows the altitudes.</summary>
    private void Update()
    {
        Lowest.Set(Guide.MinAltitude, 0, Guide.HighestMinimum);
        Highest.Set(Guide.MaxAltitude, Guide.LowestMaximum, 90);
    }

    /// <summary>Hides a star's note when it has none.</summary>
    /// <param name="sender">The element.</param>
    /// <param name="e">Unused.</param>
    private void OnNoteLoaded(object sender, RoutedEventArgs e) => Show.RowText(sender, (((FrameworkElement)sender).DataContext as StarRow)?.Note);
}
