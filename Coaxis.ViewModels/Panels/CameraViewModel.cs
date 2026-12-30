// Coaxis.ViewModels/Panels/CameraViewModel.cs
// Purpose:
//   The camera panel: picking a camera, exposure, gain or ISO, lens, zoom and focus.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using System.Globalization;
using Coaxis.Core;
using CommunityToolkit.Mvvm.Input;

namespace Coaxis.ViewModels.Panels;

/// <summary>A lens to choose.</summary>
/// <param name="Lens">The lens.</param>
/// <param name="Title">Its name.</param>
public sealed record LensChoice(CameraLens Lens, string Title);

/// <summary>The camera panel. Which controls exist depends on the camera.</summary>
public sealed class CameraViewModel : PanelViewModel
{
    /// <summary>Shown in place of the exposure controls when <see cref="ShowsAutoExposure"/> is false.</summary>
    public static string AutoOnlyText => Texts.Get("CameraNoteAutoOnly");

    /// <summary>Shown below the focus slider.</summary>
    public static string FocusHint => Texts.Get("CameraNoteFocusHint");

    /// <summary>Backs <see cref="Lenses"/>.</summary>
    private IReadOnlyList<LensChoice> lenses = Array.Empty<LensChoice>();

    /// <summary>Creates the panel.</summary>
    /// <param name="session">The session.</param>
    public CameraViewModel(ScopeSession session)
        : base(session, nameof(ScopeSession.CameraSettings), nameof(ScopeSession.CameraCapabilities), nameof(ScopeSession.AutoExposure),
            nameof(ScopeSession.CameraChoice), nameof(ScopeSession.UsesSimulatedStar), nameof(ScopeSession.Mount),
            nameof(ScopeSession.IsPickingDevice), nameof(ScopeSession.Replay), nameof(ScopeSession.Telescope), nameof(ScopeSession.AnalysisMode),
            nameof(ScopeSession.ShowsField), nameof(ScopeSession.FieldSettings), nameof(ScopeSession.AutoFieldExposure),
            nameof(ScopeSession.IsSecondaryStep))
    {
        PickAscomCommand = Add(new AsyncRelayCommand(PickAscomAsync, () => CanChoose));
        FindAlpacaCommand = Add(new AsyncRelayCommand(FindAlpacaAsync, () => CanChoose));
        UsePluggedInCommand = Command(() => session.ChooseCamera(null), () => CanChoose && session.CameraChoice is not null);
        LongerFieldExposureCommand = Command(() => session.ChangeFieldExposure(true), () => FieldExposure < Capabilities?.ExposureRange.Upper);
        ShorterFieldExposureCommand = Command(() => session.ChangeFieldExposure(false), () => FieldExposure > Capabilities?.ExposureRange.Lower);
    }

    /// <summary>Whether to show how a camera is picked: not with the simulated star.</summary>
    public bool ShowsChoice => !Session.UsesSimulatedStar;

    /// <summary>Whether a camera can be picked now: not while the mount moves or ASCOM's dialog is open either.</summary>
    public bool CanChoose => Session.CanChooseCamera;

    /// <summary>The camera in use.</summary>
    public string ChosenCamera => Session.CameraChoice is { } c ? Texts.Format("CameraChosen", c.Name) : Texts.Get("CameraPluggedIn");

    /// <summary>The Alpaca server's address as typed; blank searches the network.</summary>
    public string AlpacaAddress { get; set; } = "";

    /// <summary>The Alpaca cameras found last.</summary>
    public IReadOnlyList<CameraChoice> FoundCameras { get; private set; } = Array.Empty<CameraChoice>();

    /// <summary>How picking a camera went, or null.</summary>
    public string? ChoiceMessage { get; private set; }

    /// <summary>The found camera that is picked, or null; setting it picks one.</summary>
    public CameraChoice? SelectedCamera
    {
        get => FoundCameras.FirstOrDefault(c => c.IsSameCamera(Session.CameraChoice));
        set { if (value is not null && !value.IsSameCamera(Session.CameraChoice)) Session.ChooseCamera(value); }
    }

    /// <summary>Picks a camera in ASCOM's own dialog.</summary>
    public IAsyncRelayCommand PickAscomCommand { get; }

    /// <summary>Looks for Alpaca cameras.</summary>
    public IAsyncRelayCommand FindAlpacaCommand { get; }

    /// <summary>Goes back to a ZWO or USB camera without an ASCOM driver.</summary>
    public IRelayCommand UsePluggedInCommand { get; }

    /// <summary>Whether auto exposure can be turned on and off.</summary>
    public bool ShowsAutoExposure => Capabilities?.ManualExposure != false;

    /// <summary>Whether the app keeps the exposure right.</summary>
    public bool AutoExposure
    {
        get => Session.AutoExposure;
        set => Session.SetAutoExposure(value);
    }

    /// <summary>Whether exposure and sensitivity are shown.</summary>
    public bool ShowsExposure => Capabilities?.ManualExposure == true;

    /// <summary>Whether they can be changed by hand.</summary>
    public bool CanSetExposure => ShowsExposure && !AutoExposure;

    /// <summary>The exposure time.</summary>
    public string ExposureText => Display.Exposure(Settings.ExposureDuration);

    /// <summary>Whether there is a range of exposures.</summary>
    public bool HasExposureSlider => ShowsExposure && ExposureMinimum < ExposureMaximum;

    /// <summary>The slider's lower end: the logarithm of the seconds.</summary>
    public double ExposureMinimum => Log(Capabilities?.ExposureRange.Lower ?? 1);

    /// <summary>The slider's upper end; at most 1 second.</summary>
    public double ExposureMaximum => Log(Math.Min(Capabilities?.ExposureRange.Upper ?? 1, 1));

    /// <summary>The slider's position: the logarithm of the seconds.</summary>
    public double Exposure
    {
        get => Log(Settings.ExposureDuration);
        set { if (CanSetExposure) Change(Exposure, value, s => s with { ExposureDuration = Math.Pow(10, value) }); }
    }

    /// <summary>"Gain" or "ISO", as the camera calls it.</summary>
    public string SensitivityTitle => UsesGain ? Texts.Get("CameraGain") : Texts.Get("CameraIso");

    /// <summary>The gain or ISO.</summary>
    public string SensitivityText => TextOf(Settings.Iso);

    /// <summary>Whether the camera has more than one sensitivity.</summary>
    public bool HasSensitivitySlider => ShowsExposure && SensitivityMinimum < SensitivityMaximum;

    /// <summary>The slider's lower end: the logarithm of the ISO.</summary>
    public double SensitivityMinimum => Log(Capabilities?.IsoRange.Lower ?? 1);

    /// <summary>The slider's upper end.</summary>
    public double SensitivityMaximum => Log(Capabilities?.IsoRange.Upper ?? 1);

    /// <summary>The slider's position: the logarithm of the ISO.</summary>
    public double Sensitivity
    {
        get => Log(Settings.Iso);
        set { if (CanSetExposure) Change(Sensitivity, value, s => s with { Iso = Math.Pow(10, value) }); }
    }

    /// <summary>Whether lens, zoom and focus are shown.</summary>
    public bool ShowsOptics => Capabilities is not null;

    /// <summary>Whether there is a lens to choose.</summary>
    public bool ShowsLenses => Lenses.Count > 1;

    /// <summary>The lenses.</summary>
    public IReadOnlyList<LensChoice> Lenses =>
        Keep(ref lenses, (Capabilities?.Lenses ?? Array.Empty<CameraLens>()).Select(l => new LensChoice(l, l.Title())));

    /// <summary>The lens in use. Setting null, as a list being refilled does, changes nothing.</summary>
    public LensChoice? Lens
    {
        get => Lenses.FirstOrDefault(l => l.Lens == Settings.Lens);
        set { if (value is not null && value.Lens != Settings.Lens) Session.SetCameraSettings(Settings with { Lens = value.Lens }); }
    }

    /// <summary>
    /// Whether zoom is a choice of 1× and 2×: a camera with gain, or one that says so, zooms by cropping, and only those keep
    /// the star's scale exact.
    /// </summary>
    public bool ShowsZoomChoice => ZoomsByCropping && ZoomMaximum >= 2;

    /// <summary>Whether zoom is a slider.</summary>
    public bool ShowsZoomSlider => ShowsOptics && !ZoomsByCropping;

    /// <summary>The smallest zoom.</summary>
    public double ZoomMinimum => Capabilities?.ZoomRange.Lower ?? 1;

    /// <summary>The largest zoom.</summary>
    public double ZoomMaximum => Capabilities?.ZoomRange.Upper ?? 1;

    /// <summary>The zoom.</summary>
    public double Zoom
    {
        get => Settings.Zoom;
        set => Change(Zoom, value, s => s with { Zoom = value });
    }

    /// <summary>"2.0×".</summary>
    public string ZoomText => Display.Number(Settings.Zoom, 1, Texts.Get("CameraZoom"));

    /// <summary>Whether the camera's own focus can be set.</summary>
    public bool ShowsFocus => Capabilities?.SupportsFocusLock == true;

    /// <summary>The camera's own focus, 0 to 1 (infinity).</summary>
    public double LensPosition
    {
        get => Settings.LensPosition;
        set => Change(LensPosition, value, s => s with { LensPosition = value });
    }

    /// <summary>"1.00".</summary>
    public string LensPositionText => Display.Number(Settings.LensPosition, 2);

    /// <summary>Whether the field stars can be measured.</summary>
    public bool ShowsFieldChoice => Session.CanShowField;

    /// <summary>Whether the field stars are measured.</summary>
    public bool ShowsField
    {
        get => Session.ShowsField;
        set => Session.SetShowsField(value);
    }

    /// <summary>Whether the user can turn the field stars on and off: not in the secondary step, which needs them.</summary>
    public bool CanChangeShowsField => !Session.IsSecondaryStep;

    /// <summary>Whether the exposure of the field stars is shown.</summary>
    public bool ShowsFieldExposure => ShowsField && ShowsExposure && Session.FieldSettings is not null;

    /// <summary>"0.5 s, gain 120", for the field stars.</summary>
    public string FieldExposureText => Session.FieldSettings is not { } s ? Display.None
        : UsesGain ? Texts.Format("CameraFieldGain", Display.Exposure(s.ExposureDuration), TextOf(s.Iso))
        : Texts.Format("CameraFieldIso", Display.Exposure(s.ExposureDuration), TextOf(s.Iso));

    /// <summary>Whether the app chooses the exposure of the field stars.</summary>
    public bool AutoFieldExposure
    {
        get => Session.AutoFieldExposure;
        set { if (value != Session.AutoFieldExposure) Session.SetAutoFieldExposure(value); }
    }

    /// <summary>Doubles the exposure of the field stars.</summary>
    public IRelayCommand LongerFieldExposureCommand { get; }

    /// <summary>Halves the exposure of the field stars.</summary>
    public IRelayCommand ShorterFieldExposureCommand { get; }

    /// <summary>The exposure of the field stars, seconds; null before the first picture.</summary>
    private double? FieldExposure => ShowsFieldExposure ? Session.FieldSettings?.ExposureDuration : null;

    /// <summary>What the camera can do; null until it runs.</summary>
    private CameraCapabilities? Capabilities => Session.CameraCapabilities;

    /// <summary>The settings in use.</summary>
    private CameraSettings Settings => Session.CameraSettings;

    /// <summary>Whether the camera has gain rather than ISO.</summary>
    private bool UsesGain => Capabilities?.Sensitivity == Core.Sensitivity.Gain;

    /// <summary>Whether the camera zooms by cropping.</summary>
    private bool ZoomsByCropping => UsesGain || Capabilities?.OnlyWholeZoom == true;

    /// <summary>Picks a camera in ASCOM's own dialog.</summary>
    /// <returns>A task that completes when the dialog has closed; it never faults.</returns>
    private async Task PickAscomAsync()
    {
        ChoiceMessage = await Session.PickAscomCameraAsync();
        Refresh();
    }

    /// <summary>Looks for Alpaca cameras, and picks the only one found.</summary>
    /// <returns>A task that completes when the search has ended; it never faults.</returns>
    private async Task FindAlpacaAsync()
    {
        ChoiceMessage = Texts.Get("CameraSearching");
        Refresh();
        (IReadOnlyList<CameraChoice> found, string? problem) = await Session.FindAlpacaCamerasAsync(AlpacaAddress);
        if (IsDisposed) return;
        FoundCameras = found;
        ChoiceMessage = problem ?? (found.Count == 0 ? Texts.Get("CameraNoneFound") : null);
        if (found.Count == 1) SelectedCamera = found[0];
        Refresh();
    }

    /// <summary>A gain or ISO as the camera counts it.</summary>
    /// <param name="iso">The ISO equivalent.</param>
    /// <returns>The text.</returns>
    private string TextOf(double iso) => !double.IsFinite(iso) ? Display.None
        : UsesGain ? ZWOGain.Gain(iso).ToString(CultureInfo.InvariantCulture)
        : Display.Number(Math.Round(iso, MidpointRounding.AwayFromZero), 0);

    /// <summary>A slider position for a value.</summary>
    /// <param name="value">The value.</param>
    /// <returns>Its logarithm, base 10.</returns>
    private static double Log(double value) => Math.Log10(Math.Max(value, 1e-6));

    /// <summary>Applies a slider's new position, unless it is not a number or only the slider repeating what it was given.</summary>
    /// <param name="old">The position now.</param>
    /// <param name="value">The new position.</param>
    /// <param name="change">Changes the settings.</param>
    private void Change(double old, double value, Func<CameraSettings, CameraSettings> change)
    {
        if (double.IsFinite(value) && Math.Abs(value - old) > 1e-9) Session.SetCameraSettings(change(Settings));
    }
}
