// Coaxis.ViewModels/Panels/StarGuideViewModel.cs
// Purpose:
//   The star guide: stars up now, syncing on one, and slewing.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using System.Globalization;
using Coaxis.Core;
using CommunityToolkit.Mvvm.Input;

namespace Coaxis.ViewModels.Panels;

/// <summary>A suggested star.</summary>
/// <param name="Name">Its name; the parameter of the sync and go commands.</param>
/// <param name="Detail">Height, direction, constellation and brightness.</param>
/// <param name="Note">Something worth knowing, or null.</param>
public sealed record StarRow(string Name, string Detail, string? Note);

/// <summary>The star guide.</summary>
public sealed class StarGuideViewModel : PanelViewModel
{
    /// <summary>The safety notice at the top.</summary>
    public static string SafetyText => Texts.Get("StarsNoteSafety");

    /// <summary>Explains the altitude limits.</summary>
    public static string AltitudeText => Texts.Get("StarsNoteAltitude");

    /// <summary>Explains syncing.</summary>
    public static string SyncText => Texts.Get("StarsNoteSync");

    /// <summary>Explains the location and the time.</summary>
    public static string LocationText => Texts.Get("StarsNoteLocation");

    /// <summary>The least distance between the altitude limits, degrees.</summary>
    private const double LeastRange = 5;

    /// <summary>Backs <see cref="Stars"/>.</summary>
    private IReadOnlyList<StarRow> stars = Array.Empty<StarRow>();

    /// <summary>Creates the panel.</summary>
    /// <param name="session">The session.</param>
    public StarGuideViewModel(ScopeSession session) : base(session, nameof(ScopeSession.StarGuide), nameof(ScopeSession.StarTime), nameof(ScopeSession.Mount))
    {
        SyncCommand = Add(new AsyncRelayCommand<string>(
            name => name is null ? Task.CompletedTask : session.SyncOnStarAsync(name), _ => Mount.Connection.IsConnected && IsIdle));
        GoCommand = Add(new RelayCommand<string>(name => { if (name is not null) session.SlewToStar(name); }, _ => SlewBlocker is null && IsIdle));
        StopCommand = Command(session.StopMount);
        ForgetSyncsCommand = Command(session.ClearStarSyncs, () => IsSynced);
        UpdateLocationCommand = Add(new AsyncRelayCommand(session.UpdateLocationAsync));
    }

    /// <summary>True while the mount goes to a star; <see cref="Message"/> names it.</summary>
    public bool IsSlewing => Mount.Activity.Kind == MountActivityKind.Slewing;

    /// <summary>What is going on, or null.</summary>
    public string? Message => IsSlewing ? MountViewModel.TextOf(Mount.Activity) : Guide.Message ?? Mount.Message;

    /// <summary>The lowest altitude, degrees.</summary>
    public double MinAltitude
    {
        get => Guide.MinAltitude;
        set => SetAltitudes(value, Guide.MaxAltitude, value >= 0 && value <= HighestMinimum);
    }

    /// <summary>The highest altitude, degrees.</summary>
    public double MaxAltitude
    {
        get => Guide.MaxAltitude;
        set => SetAltitudes(Guide.MinAltitude, value, value >= LowestMaximum && value <= 90);
    }

    /// <summary>The most <see cref="MinAltitude"/> may be.</summary>
    public double HighestMinimum => Guide.MaxAltitude - LeastRange;

    /// <summary>The least <see cref="MaxAltitude"/> may be.</summary>
    public double LowestMaximum => Guide.MinAltitude + LeastRange;

    /// <summary>True when synced on a star.</summary>
    public bool IsSynced => Guide.SyncedStars.Count > 0;

    /// <summary>The stars synced on.</summary>
    public string SyncStatus => IsSynced ? Texts.Format("StarsSyncedOn", string.Join(Texts.Get("ListSeparator"), Guide.SyncedStars)) : Texts.Get("StarsNotSynced");

    /// <summary>Whether the motors' directions are known; null when not synced.</summary>
    public string? SyncDetail => !IsSynced ? null : Guide.DirectionsConfirmed
        ? Texts.Get("StarsDirectionsConfirmed")
        : Texts.Get("StarsDirectionsAssumed");

    /// <summary>What is wrong with the syncs, or null.</summary>
    public string? SyncProblem => IsSynced ? Guide.ModelProblem : null;

    /// <summary>The stars up now, best first.</summary>
    public IReadOnlyList<StarRow> Stars => Keep(ref stars, (Guide.Location is null ? Enumerable.Empty<StarSuggestion>() : Guide.Suggestions).Select(s =>
        new StarRow(s.Name, Texts.Format("StarsDetail",
            Display.Number(s.Position.Altitude, 0), s.Position.CompassPoint, s.Constellation, Display.Number(s.Magnitude, 1)), s.Note)));

    /// <summary>Why there are no stars, or null when there are.</summary>
    public string? EmptyText => Guide.Location is null ? Guide.LocationProblem ?? Texts.Get("StarsFindingLocation")
        : Guide.Suggestions.Count > 0 ? null
        : Texts.Format("StarsNoneUp", Display.Number(Guide.MinAltitude, 0), Display.Number(Guide.MaxAltitude, 0));

    /// <summary>Why Go is off, or null.</summary>
    public string? SlewBlocker => !Mount.Connection.IsConnected ? Texts.Get("StarsConnectToSync")
        : !Mount.IsSimulated && Guide.SunIsUp ? Texts.Get("StarsSunIsUp")
        : !IsSynced ? Texts.Get("StarsSyncBeforeSlewing") : null;

    /// <summary>Where the PC is.</summary>
    public string Location => Guide.Location?.Text ?? Texts.Get("StarsLocationUnknown");

    /// <summary>The PC's clock as used for the sky, so that a wrong one can be noticed; updated every 30 seconds.</summary>
    public string Time
    {
        get
        {
            DateTimeOffset local = Session.StarTime.ToLocalTime();
            return Texts.Format("StarsTime", local.ToString("g", CultureInfo.CurrentCulture), local.ToString("zzz", CultureInfo.InvariantCulture));
        }
    }

    /// <summary>Why a newer location could not be had, or null.</summary>
    public string? LocationProblem => Guide.Location is null ? null : Guide.LocationProblem;

    /// <summary>The named star is in view.</summary>
    public IAsyncRelayCommand<string> SyncCommand { get; }

    /// <summary>Goes to the named star.</summary>
    public IRelayCommand<string> GoCommand { get; }

    /// <summary>Stops the mount; always on.</summary>
    public IRelayCommand StopCommand { get; }

    /// <summary>Forgets the syncs.</summary>
    public IRelayCommand ForgetSyncsCommand { get; }

    /// <summary>Asks for the location again.</summary>
    public IAsyncRelayCommand UpdateLocationCommand { get; }

    /// <summary>The guide's state.</summary>
    private StarGuideState Guide => Session.StarGuide;

    /// <summary>The mount's state.</summary>
    private MountState Mount => Session.Mount;

    /// <summary>True when nothing moves the mount.</summary>
    private bool IsIdle => Mount.Activity.Kind == MountActivityKind.Idle;

    /// <summary>Call when the page opens: asks for the location, because the PC may have been moved since the last time.</summary>
    /// <returns>A task that completes when the location is known or refused; it never faults.</returns>
    public Task OpenAsync() => Session.UpdateLocationAsync();

    /// <summary>Changes the limits, or puts the old ones back on screen.</summary>
    /// <param name="min">The lowest.</param>
    /// <param name="max">The highest.</param>
    /// <param name="allowed">Whether they are in range; false for a value that is not a number.</param>
    private void SetAltitudes(double min, double max, bool allowed)
    {
        if (allowed) Session.SetStarAltitudes(min, max);
        else Refresh();
    }
}
