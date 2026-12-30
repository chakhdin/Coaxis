// Coaxis.ViewModels/Panels/SettingsViewModel.cs
// Purpose:
//   The settings: telescope profiles, observing mode, collimation, recording and display.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using Coaxis.Core;
using CommunityToolkit.Mvvm.Input;

namespace Coaxis.ViewModels.Panels;

/// <summary>The settings panel.</summary>
public sealed class SettingsViewModel : PanelViewModel
{
    /// <summary>Explains profiles.</summary>
    public static string ProfileText => Texts.Get("SettingsNoteProfile");

    /// <summary>Asks for a new profile's name.</summary>
    public static string NewProfileText => Texts.Get("SettingsNoteNewProfile");

    /// <summary>Warns before deleting a profile.</summary>
    public static string DeleteText => Texts.Get("SettingsNoteDelete");

    /// <summary>Explains the mount settings.</summary>
    public static string MountText => Texts.Get("SettingsNoteMount");

    /// <summary>Explains when the app says "Collimated".</summary>
    public static string CollimationText => Texts.Get("SettingsNoteCollimation");

    /// <summary>Explains the picture settings.</summary>
    public static string DisplayText => Texts.Get("SettingsNoteDisplay");

    /// <summary>Explains the simulated star.</summary>
    public static string SimulatedText => Texts.Get("SettingsNoteSimulated");

    /// <summary>Backs <see cref="NewProfileName"/>.</summary>
    private string newProfileName = "";

    /// <summary>Creates the panel.</summary>
    /// <param name="session">The session.</param>
    public SettingsViewModel(ScopeSession session)
        : base(session, nameof(ScopeSession.Profiles), nameof(ScopeSession.ActiveProfileId), nameof(ScopeSession.ObservingMode),
            nameof(ScopeSession.AnalysisMode), nameof(ScopeSession.Guidance), nameof(ScopeSession.SoundCues),
            nameof(ScopeSession.RecordedFrames), nameof(ScopeSession.ImageOrientation), nameof(ScopeSession.ShowStarInset),
            nameof(ScopeSession.UsesSimulatedStar), nameof(ScopeSession.CompensatesBacklash),
            nameof(ScopeSession.Telescope), nameof(ScopeSession.Focuser), nameof(ScopeSession.FocusSide),
            nameof(ScopeSession.Replay), nameof(ScopeSession.ScrewDrawings), nameof(ScopeSession.IsSecondaryStep))
    {
        CreateProfileCommand = Command(CreateProfile, () => IsUsable(NewProfileName));
        DeleteProfileCommand = Command(() => session.DeleteProfile(session.ActiveProfileId), () => Profiles.Count > 1);
        CalibrateCommand = Command(session.StartScrewCalibration, () => session.CanCalibrateScrews);
        ClearCalibrationCommand = Command(session.ClearScrewCalibration, () => session.Guidance.IsCalibrated && session.Replay is null);
        RotateSecondaryScrewsCommand = Command(() => session.RotateScrewDrawing(Mirror.Secondary));
        RotatePrimaryScrewsCommand = Command(() => session.RotateScrewDrawing(Mirror.Primary));
        RotateCommand = Command(session.RotateImage);
        StopReplayCommand = Command(session.StopReplay, () => session.Replay is not null);
    }

    /// <summary>The telescopes.</summary>
    public IReadOnlyList<ProfileSummary> Profiles => Session.Profiles;

    /// <summary>The telescope in use. Setting null, as a list being refilled does, changes nothing.</summary>
    public ProfileSummary? SelectedProfile
    {
        get => Profiles.FirstOrDefault(p => p.Id == Session.ActiveProfileId);
        set { if (value is not null && value.Id != Session.ActiveProfileId) Session.SelectProfile(value.Id); }
    }

    /// <summary>The name typed for a new telescope.</summary>
    public string NewProfileName
    {
        get => newProfileName;
        set { if (SetProperty(ref newProfileName, value ?? "")) CreateProfileCommand.NotifyCanExecuteChanged(); }
    }

    /// <summary>What the user says about a new telescope.</summary>
    public Telescope NewTelescope { get; set; }

    /// <summary>What the user said about the telescope in use; <see cref="ChangeTelescopeAsync"/> changes it.</summary>
    public Telescope Telescope => Session.Telescope;

    /// <summary>How far the drawings of the screws are turned.</summary>
    public ScrewDrawings ScrewDrawings => Session.ScrewDrawings;

    /// <summary>"Screw A is at 10 o'clock", in the secondary's drawing.</summary>
    public string SecondaryScrewA => ScrewAText(Mirror.Secondary);

    /// <summary>"Screw A is at 10 o'clock", in the primary's drawing.</summary>
    public string PrimaryScrewA => ScrewAText(Mirror.Primary);

    /// <summary>The question before deleting.</summary>
    public string DeleteQuestion => Texts.Format("SettingsDeleteQuestion", SelectedProfile?.Name);

    /// <summary>Night or day.</summary>
    public ObservingMode ObservingMode
    {
        get => Session.ObservingMode;
        set { if (value != Session.ObservingMode) Session.SetObservingMode(value); }
    }

    /// <summary>Explains the observing mode.</summary>
    public string ObservingText => ObservingMode.Summary();

    /// <summary>"Collimation (Coarse)", or "Collimation (Secondary Step)", so that it is clear which screw calibration the buttons are for.</summary>
    public string CollimationTitle => Texts.Format("SettingsCollimation", Session.IsSecondaryStep ? Texts.Get("GuidanceSecondaryStep") : HistoryRow.TitleOf(Session.AnalysisMode));

    /// <summary>The calibrate button's title.</summary>
    public string CalibrateTitle => Session.Guidance.IsCalibrated ? Texts.Get("SettingsRecalibrateScrews") : Texts.Get("SettingsCalibrateScrews");

    /// <summary>Whether a sound plays when collimated.</summary>
    public bool SoundCues
    {
        get => Session.SoundCues;
        set => Session.SetSoundCues(value);
    }

    /// <summary>Whether the mount's backlash is measured and made up for.</summary>
    public bool CompensatesBacklash
    {
        get => Session.CompensatesBacklash;
        set => Session.SetCompensatesBacklash(value);
    }

    /// <summary>Whether frames are being saved. Turns itself back off when recording cannot start.</summary>
    public bool IsRecording
    {
        get => Session.RecordedFrames is not null;
        set => _ = RecordAsync(value);
    }

    /// <summary>"12 of 3600 frames", or null when not recording.</summary>
    public string? Saved => Session.RecordedFrames is { } n ? Texts.Format("SettingsSavedFrames", n, FrameRecorder.MaxFrames) : null;

    /// <summary>Whether frames can be recorded: not while a recording is played back.</summary>
    public bool CanRecord => Session.Replay is null;

    /// <summary>Explains recording.</summary>
    public string RecordingText => Texts.Format("SettingsNoteRecording", Session.RecordingsDirectory);

    /// <summary>How far the picture is turned.</summary>
    public string Rotation => Session.ImageOrientation.Rotation.Title();

    /// <summary>Whether the picture is mirrored left to right.</summary>
    public bool FlipHorizontal
    {
        get => Session.ImageOrientation.FlipHorizontal;
        set => Session.SetFlipHorizontal(value);
    }

    /// <summary>Whether the picture is mirrored top to bottom.</summary>
    public bool FlipVertical
    {
        get => Session.ImageOrientation.FlipVertical;
        set => Session.SetFlipVertical(value);
    }

    /// <summary>Whether the enlarged star is shown.</summary>
    public bool ShowStarInset
    {
        get => Session.ShowStarInset;
        set => Session.SetShowStarInset(value);
    }

    /// <summary>Whether the simulated star replaces the camera.</summary>
    public bool UsesSimulatedStar
    {
        get => Session.UsesSimulatedStar;
        set { if (value != Session.UsesSimulatedStar) Session.SetUsesSimulatedStar(value); }
    }

    /// <summary>The app and its version.</summary>
    public string Version => Texts.Format("SettingsVersion", Session.AppVersion);

    /// <summary>Adds the telescope named in <see cref="NewProfileName"/> and switches to it.</summary>
    public IRelayCommand CreateProfileCommand { get; }

    /// <summary>Deletes the telescope in use; ask <see cref="DeleteQuestion"/> first.</summary>
    public IRelayCommand DeleteProfileCommand { get; }

    /// <summary>Starts the screw wizard.</summary>
    public IRelayCommand CalibrateCommand { get; }

    /// <summary>Forgets the screw calibration of the mode on screen, or in the secondary step that of the secondary.</summary>
    public IRelayCommand ClearCalibrationCommand { get; }

    /// <summary>Turns the drawing of the secondary's screws one clock hour.</summary>
    public IRelayCommand RotateSecondaryScrewsCommand { get; }

    /// <summary>Turns the drawing of the primary's screws one clock hour.</summary>
    public IRelayCommand RotatePrimaryScrewsCommand { get; }

    /// <summary>Turns the picture a further 90 degrees.</summary>
    public IRelayCommand RotateCommand { get; }

    /// <summary>Ends the replay.</summary>
    public IRelayCommand StopReplayCommand { get; }

    /// <summary>Lists the recordings that can be played back.</summary>
    /// <returns>Their names, newest first. The task never faults.</returns>
    public Task<IReadOnlyList<string>> RecordingsAsync() => Session.RecordingsAsync();

    /// <summary>Plays a recording back.</summary>
    /// <param name="name">One of <see cref="RecordingsAsync"/>.</param>
    public void Replay(string name) => Session.StartReplay(name);

    /// <summary>
    /// Changes what is known about the telescope in use. Asks first when its type changes and it has screw calibrations.
    /// </summary>
    /// <param name="wanted">What the user chose.</param>
    /// <param name="ask">Shows a question and its explanation; gives whether the user agrees.</param>
    /// <returns>A task that completes when it is changed or refused.</returns>
    public async Task ChangeTelescopeAsync(Telescope wanted, Func<string, string, Task<bool>> ask)
    {
        if (wanted.Type != Telescope.Type && Session.HasScrewCalibrations)
        {
            Guid asked = Session.ActiveProfileId;
            string question = wanted.Type == TelescopeType.Rc
                ? Texts.Format("SettingsChangeToRcQuestion", SelectedProfile?.Name)
                : Texts.Format("SettingsChangeToSctQuestion", SelectedProfile?.Name);
            if (!await ask(question, Texts.Get("SettingsNoteChangeType")) || asked != Session.ActiveProfileId)
            {
                Refresh(); // the screen shows the choice that was refused
                return;
            }
        }
        Session.SetTelescope(wanted);
    }

    /// <summary>Says where screw A is.</summary>
    /// <param name="mirror">The mirror.</param>
    /// <returns>The text.</returns>
    private string ScrewAText(Mirror mirror) => Texts.Format("SettingsScrewA", ScrewDrawings.ClockHour(mirror, ScrewID.A));

    /// <summary>Whether a new telescope may have a name.</summary>
    /// <param name="name">The name.</param>
    /// <returns>False when it is empty or in use, ignoring case.</returns>
    private bool IsUsable(string name)
    {
        string trimmed = name.Trim();
        return trimmed.Length > 0 && !Profiles.Any(p => string.Equals(p.Name, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Adds the named telescope.</summary>
    private void CreateProfile()
    {
        Session.CreateProfile(NewProfileName.Trim(), NewTelescope);
        NewProfileName = "";
        NewTelescope = default;
    }

    /// <summary>Starts or ends a recording, then shows what came of it. Never faults.</summary>
    /// <param name="enabled">Whether to record.</param>
    /// <returns>A task that completes when done.</returns>
    private async Task RecordAsync(bool enabled)
    {
        await Session.SetRecordingAsync(enabled);
        Refresh();
    }
}
