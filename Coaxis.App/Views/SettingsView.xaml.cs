// Coaxis.App/Views/SettingsView.xaml.cs
// Purpose:
//   The telescope, observing, collimation, recording and display settings.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using Coaxis.App.Services;
using Coaxis.Core;
using Coaxis.ViewModels;
using Coaxis.ViewModels.Panels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Coaxis.App.Views;

/// <summary>The settings panel.</summary>
public sealed partial class SettingsView : UserControl
{
    /// <summary>The session.</summary>
    private readonly ScopeSession session;

    /// <summary>True while the controls are being set, so their changes are not the user's.</summary>
    private bool isUpdating;

    /// <summary>Creates the panel.</summary>
    /// <param name="session">The session it shows.</param>
    public SettingsView(ScopeSession session)
    {
        this.session = session;
        Settings = new SettingsViewModel(session);
        InitializeComponent();
        Scope.Changed += OnTelescope;
        Settings.PropertyChanged += (_, _) => Update();
        Update();
    }

    /// <summary>What the panel shows.</summary>
    internal SettingsViewModel Settings { get; }

    /// <summary>Shows the choices.</summary>
    private void Update()
    {
        isUpdating = true;
        try
        {
            if (Profile.ItemsSource != Settings.Profiles) Profile.ItemsSource = Settings.Profiles;
            Profile.SelectedItem = Settings.SelectedProfile;
            Scope.Set(Settings.Telescope);
            PrimaryDiagram.ShowTurn(Mirror.Primary, Settings.ScrewDrawings, null, tightens: true);
            SecondaryDiagram.ShowTurn(Mirror.Secondary, Settings.ScrewDrawings, null, tightens: true);
            PrimaryScrews.Visibility = Show.If(Settings.Telescope.Type == TelescopeType.Rc);
            Delete.Visibility = Show.If(Settings.DeleteProfileCommand.CanExecute(null));
            ClearScrews.Visibility = Show.If(Settings.ClearCalibrationCommand.CanExecute(null));
            (Settings.ObservingMode == ObservingMode.Night ? Night : Day).IsChecked = true;
        }
        finally { isUpdating = false; }
    }

    /// <summary>The user chose a telescope.</summary>
    /// <param name="sender">The list.</param>
    /// <param name="e">Unused.</param>
    private void OnProfile(object sender, SelectionChangedEventArgs e)
    {
        if (!isUpdating) Settings.SelectedProfile = Profile.SelectedItem as ProfileSummary;
    }

    /// <summary>The user said something else about the telescope; another type may need a confirmation.</summary>
    /// <param name="telescope">What the user said.</param>
    private async void OnTelescope(Telescope telescope) => await Settings.ChangeTelescopeAsync(telescope, async (question, text) =>
    {
        var dialog = new ContentDialog
        {
            Title = question, Content = Text(text), PrimaryButtonText = Texts.Get("SettingsChange"), CloseButtonText = Texts.Get("SettingsCancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        return await Dialogs.ShowAsync(dialog, this) == ContentDialogResult.Primary;
    });

    /// <summary>The user chose night or day.</summary>
    /// <param name="sender">The choice.</param>
    /// <param name="e">Unused.</param>
    private void OnObserving(object sender, RoutedEventArgs e)
    {
        if (!isUpdating) Settings.ObservingMode = ReferenceEquals(sender, Night) ? ObservingMode.Night : ObservingMode.Day;
    }

    /// <summary>Asks for the name and the type of a new telescope.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Unused.</param>
    private async void OnNewProfile(object sender, RoutedEventArgs e)
    {
        var name = new TextBox { Header = Texts.Get("SettingsName"), MaxLength = 60 };
        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(Text(SettingsViewModel.NewProfileText));
        content.Children.Add(name);
        var scope = new TelescopeView();
        content.Children.Add(scope);
        var dialog = new ContentDialog
        {
            Title = Texts.Get("SettingsNewProfileTitle"),
            // The questions about an RC can make it longer than the window.
            Content = new ScrollViewer { Content = content, Padding = new Thickness(0, 0, 16, 0), HorizontalScrollMode = ScrollMode.Disabled },
            PrimaryButtonText = Texts.Get("SettingsCreate"), CloseButtonText = Texts.Get("SettingsCancel"),
            DefaultButton = ContentDialogButton.Primary, IsPrimaryButtonEnabled = false,
        };
        Settings.NewProfileName = "";
        Settings.NewTelescope = default;
        scope.Set(Settings.NewTelescope);
        scope.Changed += telescope =>
        {
            Settings.NewTelescope = telescope;
            scope.Set(telescope);
        };
        name.TextChanged += (_, _) =>
        {
            Settings.NewProfileName = name.Text;
            dialog.IsPrimaryButtonEnabled = Settings.CreateProfileCommand.CanExecute(null);
        };
        if (await Dialogs.ShowAsync(dialog, this) == ContentDialogResult.Primary && Settings.CreateProfileCommand.CanExecute(null))
            Settings.CreateProfileCommand.Execute(null);
    }

    /// <summary>Deletes the telescope after asking.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Unused.</param>
    private async void OnDeleteProfile(object sender, RoutedEventArgs e)
    {
        Guid? asked = Settings.SelectedProfile?.Id;
        var dialog = new ContentDialog
        {
            Title = Settings.DeleteQuestion, Content = Text(SettingsViewModel.DeleteText), PrimaryButtonText = Texts.Get("SettingsDelete"), CloseButtonText = Texts.Get("SettingsCancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        if (await Dialogs.ShowAsync(dialog, this) == ContentDialogResult.Primary && asked == Settings.SelectedProfile?.Id
            && Settings.DeleteProfileCommand.CanExecute(null))
            Settings.DeleteProfileCommand.Execute(null);
    }

    /// <summary>Asks for a recording and plays it back.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Unused.</param>
    private async void OnReplay(object sender, RoutedEventArgs e)
    {
        IReadOnlyList<string> names = await Settings.RecordingsAsync();
        if (names.Count == 0)
        {
            await Dialogs.TellAsync(Texts.Get("SettingsReplay"), Texts.Get("SettingsNoRecordings"), this);
            return;
        }
        var list = new ListView { ItemsSource = names, SelectedIndex = 0, MaxHeight = 320 };
        AutomationProperties.SetName(list, Texts.Get("SettingsRecordings"));
        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(Text(Texts.Get("SettingsNoteReplay")));
        content.Children.Add(list);
        var dialog = new ContentDialog
        {
            Title = Texts.Get("SettingsReplay"), Content = content, PrimaryButtonText = Texts.Get("SettingsReplayStart"), CloseButtonText = Texts.Get("SettingsCancel"),
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await Dialogs.ShowAsync(dialog, this) == ContentDialogResult.Primary && list.SelectedItem is string name) Settings.Replay(name);
    }

    /// <summary>Opens the folder with the recordings.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Unused.</param>
    private async void OnOpenRecordings(object sender, RoutedEventArgs e)
    {
        try
        {
            string folder = AppServices.RecordingsFolder;
            await Task.Run(() => Directory.CreateDirectory(folder)); // there is none before the first recording
            using var _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            await Dialogs.TellAsync(Texts.Get("SettingsRecordings"), Texts.Format("SettingsFolderFailed", error.Message), this);
        }
    }

    /// <summary>Shows the history.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Unused.</param>
    private async void OnHistory(object sender, RoutedEventArgs e)
    {
        var view = new HistoryView(session);
        try { await Dialogs.ShowPanelAsync(Texts.Get("SettingsHistory"), view, this); }
        finally { view.History.Dispose(); }
    }

    /// <summary>Shows the help.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Unused.</param>
    private async void OnHelp(object sender, RoutedEventArgs e) => await Dialogs.ShowPanelAsync(Texts.Get("SettingsHowToCollimate"), new HelpView(), this);

    /// <summary>Shows the About box.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Unused.</param>
    private async void OnAbout(object sender, RoutedEventArgs e) => await Dialogs.ShowPanelAsync(Texts.Get("SettingsAbout"), new AboutView(Settings.Version), this);

    /// <summary>A text for a dialog.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The element.</returns>
    private static TextBlock Text(string text) => new() { Text = text, Style = (Style)Application.Current.Resources["BodyText"] };
}
