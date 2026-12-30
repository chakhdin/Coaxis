// Coaxis.ViewModels/Panels/StatusViewModel.cs
// Purpose:
//   The readout over the picture: the measurement, its steadiness, the seeing, warnings and the focus meter.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using Coaxis.Core;
using Coaxis.ViewModels.Drawing;
using CommunityToolkit.Mvvm.Input;

namespace Coaxis.ViewModels.Panels;

/// <summary>The status panel and the focus meter.</summary>
public sealed class StatusViewModel : PanelViewModel
{
    /// <summary>What can be wrong with a picture, in the order shown.</summary>
    internal static readonly IReadOnlyList<AnalysisQuality> Problems = new[]
    {
        AnalysisQuality.NoStar, AnalysisQuality.Saturated, AnalysisQuality.NearEdge, AnalysisQuality.NoShadow,
        AnalysisQuality.RatioImplausible, AnalysisQuality.PoorFit,
    };

    /// <summary>Backs <see cref="Warnings"/>.</summary>
    private IReadOnlyList<string> warnings = Array.Empty<string>();

    /// <summary>Creates the panel.</summary>
    /// <param name="session">The session.</param>
    public StatusViewModel(ScopeSession session)
        : base(session, nameof(ScopeSession.Estimate), nameof(ScopeSession.LatestResult), nameof(ScopeSession.AnalysisMode),
            nameof(ScopeSession.FramesPerSecond), nameof(ScopeSession.StatusMessage), nameof(ScopeSession.RecordedFrames),
            nameof(ScopeSession.Seeing), nameof(ScopeSession.Guidance), nameof(ScopeSession.Focus),
            nameof(ScopeSession.Mount), nameof(ScopeSession.UsesSimulatedStar), nameof(ScopeSession.Focuser), nameof(ScopeSession.Replay),
            nameof(ScopeSession.ShowsField), nameof(ScopeSession.Field), nameof(ScopeSession.FieldProblem),
            nameof(ScopeSession.IsSecondaryStep)) =>
        ResetFocusCommand = Command(session.ResetFocus);

    /// <summary>True when there is a measurement for the mode on screen; otherwise <see cref="WaitingText"/> is shown.</summary>
    public bool HasReading => CurrentEstimate is not null;

    /// <summary>Shown while there is no measurement.</summary>
    public string WaitingText => Session.LatestResult is null ? Texts.Get("StatusWaitingForFrames")
        : Session.Guidance.FocusNeed is FocusNeed.TooClose or FocusNeed.TooFar ? GuidanceViewModel.FocusTitle(Session.Guidance.FocusNeed)
        : Session.IsSecondaryStep ? Texts.Get("StatusFieldMeasuring")
        : Texts.Get("StatusLookingForStar");

    /// <summary>What is measured.</summary>
    public string ReadingTitle => Session.IsSecondaryStep ? Texts.Get("StatusImbalance") : Session.IsComaMeasured ? Texts.Get("StatusComa") : Session.AnalysisMode == AnalysisMode.Coarse ? Texts.Get("StatusShadowOffset") : Texts.Get("StatusRingAsymmetry");

    /// <summary>The measurement.</summary>
    public string Reading => CurrentEstimate is { } e ? Display.Reading(e.Mode, e.Error) : Display.None;

    /// <summary>The measurement's uncertainty as the readout shows it; a question mark until it is known.</summary>
    internal string UncertaintyText => CurrentEstimate is { } e && Session.Uncertainty is { } u ? Display.Reading(e.Mode, u) : Texts.Get("UncertaintyUnknown");

    /// <summary>"± 0.5%", shown next to <see cref="Reading"/>.</summary>
    public string Uncertainty => Texts.Format("StatusUncertainty", UncertaintyText);

    /// <summary>True when the error is too small to measure (shown in green).</summary>
    public bool IsWithinUncertainty => HasReading && Session.IsWithinUncertainty;

    /// <summary>"Collimated", for a step of an RC that is done "No coma" or "Balanced", or "Almost there…" until it has held; null when the error can be measured or the seeing is too poor.</summary>
    public string? ReadingState => !IsWithinUncertainty ? null : Session.Guidance.IsCollimated ? Texts.Get("StatusCollimated")
        : !Session.Guidance.IsStepDone ? Texts.Get("StatusAlmost")
        : Session.IsSecondaryStep ? Texts.Get("StatusBalanced") : Texts.Get("StatusNoComa");

    /// <summary>How far the measurements agree, 0 to 1.</summary>
    public double Steadiness => CurrentEstimate is { Confidence: var c } && double.IsFinite(c) ? Math.Clamp(c, 0, 1) : 0;

    /// <summary>True when the steadiness is good (green rather than orange).</summary>
    public bool IsSteady => Steadiness > 0.5;

    /// <summary>The seeing's rating, or null when it is not known for this mode.</summary>
    public SeeingRating? SeeingRating => CurrentSeeing?.Rating;

    /// <summary>"Seeing: Good", or null.</summary>
    public string? Seeing => CurrentSeeing is { } s ? Texts.Format("StatusSeeing", s.Rating.Title()) : null;

    /// <summary>What to do about the seeing, or null.</summary>
    public string? SeeingAdvice => CurrentSeeing?.Advice;

    /// <summary>"30 fps", or null while no frames arrive.</summary>
    public string? FramesPerSecond => Session.FramesPerSecond > 0 ? Display.Number(Session.FramesPerSecond, 0, Texts.Get("StatusFramesPerSecond")) : null;

    /// <summary>"REC 12", or null when not recording.</summary>
    public string? Recording => Session.RecordedFrames is { } n ? Texts.Format("StatusRecording", n) : null;

    /// <summary>An error or notice, or null.</summary>
    public string? Message => Session.StatusMessage;

    /// <summary>
    /// What the mount or the focuser is doing or what is wrong with it, or that the star is recorded or simulated; null when there is a
    /// message or nothing to say.
    /// </summary>
    public string? Note => Message is not null ? null : Session.Replay is { } name ? Texts.Format("StatusReplay", name)
        : NoteFor(Session.Mount, false) ?? FocuserViewModel.NoteFor(Session.Focuser) ?? NoteFor(Session.Mount, Session.UsesSimulatedStar);

    /// <summary>What the field stars show, what they need or what they wait for; null while they are not measured.</summary>
    public string? FieldStars => !Session.ShowsField || !Session.CanShowField || Session.LatestResult is null ? null
        : Session.IsFieldWaiting ? Session is { IsSecondaryStep: true, Guidance.IsPaused: false } ? Texts.Get("StatusFieldWaitingTurn") : Texts.Get("StatusFieldWaiting")
        : FieldObstacle(Session) is { } obstacle ? obstacle
        : Session.Field is not { } f ? Texts.Get("StatusFieldMeasuring")
        : f.Reading.Verdict == FieldVerdict.Usable ? Texts.Format("StatusFieldUsable", f.Reading.FieldStars.Count, OverlayScene.FieldGain)
        : Texts.Get("StatusFieldExposing");

    /// <summary>What is wrong with the picture.</summary>
    public IReadOnlyList<string> Warnings => Keep(ref warnings, WarningsFor(Session.LatestResult?.Quality ?? AnalysisQuality.None));

    /// <summary>True when the focus meter is shown.</summary>
    public bool HasFocus => CurrentFocus is not null;

    /// <summary>The star's size now.</summary>
    public string FocusSize => CurrentFocus is { } f ? Display.Number(f.Current, 1, Texts.Get("StatusFocusSize")) : Display.None;

    /// <summary>The smallest size seen.</summary>
    public string FocusBest => CurrentFocus is { } f ? Texts.Format("StatusFocusBest", Display.Number(f.Best, 1)) : Display.None;

    /// <summary>True when the star is as small as it has been.</summary>
    public bool IsAtBestFocus => CurrentFocus is { Quality: >= 0.95 };

    /// <summary>Recent sizes for the little graph, oldest first.</summary>
    public IReadOnlyList<double> FocusHistory => CurrentFocus?.History ?? Array.Empty<double>();

    /// <summary>The smallest size as a number, for the graph's guide line; 0 without a reading.</summary>
    public double FocusBestValue => CurrentFocus?.Best ?? 0;

    /// <summary>Forgets the best focus.</summary>
    public IRelayCommand ResetFocusCommand { get; }

    /// <summary>The measurement for the mode on screen.</summary>
    private RollingEstimator.Estimate? CurrentEstimate => Session.Estimate is { } e && e.Mode == Session.GuidedMode ? e : null;

    /// <summary>The seeing for the mode on screen.</summary>
    private SeeingReading? CurrentSeeing => SeeingFor(Session.AnalysisMode, Session.Seeing);

    /// <summary>The focus, shown only in Fine mode.</summary>
    private FocusReading? CurrentFocus => Session.AnalysisMode == AnalysisMode.Fine ? Session.Focus : null;

    /// <summary>What keeps the field stars from being measured, and what to do about it.</summary>
    /// <param name="session">The session.</param>
    /// <returns>The text, or null when there is nothing for the user to do.</returns>
    internal static string? FieldObstacle(ScopeSession session) => session.Field is not { } f
        ? session.FieldProblem is { } problem ? Texts.Format("StatusFieldProblem", problem) : null
        : f.Reading.Verdict == FieldVerdict.Usable || !f.IsExposureFound ? null
        : f.Reading.Verdict == FieldVerdict.OneSided ? Texts.Get("StatusFieldOneSided")
        : Texts.Format("StatusFieldTooFew", f.Reading.FieldStars.Count, FieldReading.FewestStars);

    /// <summary>The text for the mount's state.</summary>
    /// <param name="mount">The state.</param>
    /// <param name="simulated">Whether the star is simulated.</param>
    /// <returns>The text, or null.</returns>
    internal static string? NoteFor(MountState mount, bool simulated) => mount.Activity.Kind switch
    {
        MountActivityKind.Calibrating => Texts.Get("StatusCalibratingMount"),
        MountActivityKind.Recentering => Texts.Get("StatusRecentering"),
        MountActivityKind.Searching => Texts.Get("StatusSearching"),
        MountActivityKind.Slewing => MountViewModel.TextOf(mount),
        MountActivityKind.Idle when mount.Stopping == MountStopping.Asked => MountViewModel.TextOf(mount),
        _ => MountViewModel.ProblemOf(mount) is { } problem ? problem : simulated ? Texts.Get("StatusSimulatedStar") : null,
    };

    /// <summary>Seeing that belongs to a mode.</summary>
    /// <param name="mode">The mode on screen.</param>
    /// <param name="seeing">The latest reading.</param>
    /// <returns>The reading, or null when it is for the other mode.</returns>
    internal static SeeingReading? SeeingFor(AnalysisMode mode, SeeingReading? seeing) => seeing?.Mode == mode ? seeing : null;

    /// <summary>Explains the flags of an analysis.</summary>
    /// <param name="quality">The flags.</param>
    /// <returns>One line per problem.</returns>
    private static IEnumerable<string> WarningsFor(AnalysisQuality quality) => Problems.Where(p => quality.HasFlag(p)).Select(WarningFor);

    /// <summary>The problem to name when there is room for one.</summary>
    /// <param name="result">An analysis that is not usable.</param>
    /// <returns>One of <see cref="Problems"/>.</returns>
    internal static AnalysisQuality FirstProblem(AnalysisResult result) => Problems.FirstOrDefault(p => result.Quality.HasFlag(p), AnalysisQuality.NoStar);

    /// <summary>Explains one problem.</summary>
    /// <param name="problem">One of <see cref="Problems"/>.</param>
    /// <returns>What is wrong and what to do.</returns>
    internal static string WarningFor(AnalysisQuality problem) => problem switch
    {
        AnalysisQuality.Saturated => Texts.Get("WarningSaturated"),
        AnalysisQuality.NearEdge => Texts.Get("WarningNearEdge"),
        AnalysisQuality.NoShadow => Texts.Get("WarningNoShadow"),
        AnalysisQuality.RatioImplausible => Texts.Get("WarningImplausible"),
        AnalysisQuality.PoorFit => Texts.Get("WarningPoorFit"),
        _ => Texts.Get("WarningNoStar"),
    };
}
