// Coaxis.ViewModels/HelpContent.cs
// Purpose:
//   How to use the app, by topic (port of HelpView.swift, worded for a PC).
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

namespace Coaxis.ViewModels;

/// <summary>One help topic.</summary>
/// <param name="Title">Its title.</param>
/// <param name="Paragraphs">Its text. The only markup is <c>**bold**</c>.</param>
public sealed record HelpTopic(string Title, IReadOnlyList<string> Paragraphs);

/// <summary>The help text.</summary>
public static class HelpContent
{
    /// <summary>The topics, in the order shown.</summary>
    public static IReadOnlyList<HelpTopic> Topics { get; } = new HelpTopic[]
    {
        new(Texts.Get("HelpGettingStarted"), new[]
        {
            Texts.Get("HelpGettingStarted1"),
            Texts.Get("HelpGettingStarted2"),
            Texts.Get("HelpGettingStarted3"),
            Texts.Get("HelpGettingStarted4"),
            Texts.Get("HelpGettingStartedSide"),
            Texts.Get("HelpGettingStarted5"),
            Texts.Get("HelpGettingStarted6"),
            Texts.Get("HelpGettingStartedNext"),
            Texts.Get("HelpGettingStartedAscom"),
            Texts.Get("HelpGettingStartedAscom2"),
            Texts.Get("HelpGettingStartedFocuser"),
            Texts.Get("HelpGettingStartedFocuser2"),
        }),
        new(Texts.Get("HelpCoarseAndFine"), new[]
        {
            Texts.Get("HelpCoarseAndFine1"),
            Texts.Get("HelpCoarseAndFine2"),
            Texts.Get("HelpCoarseAndFine3"),
        }),
        new(Texts.Get("HelpCalibratingTheScrews"), new[]
        {
            Texts.Get("HelpCalibratingTheScrews1"),
            Texts.Get("HelpCalibratingTheScrews2"),
            Texts.Get("HelpCalibratingTheScrewsRepeat"),
            Texts.Get("HelpCalibratingTheScrewsOrder"),
            Texts.Get("HelpCalibratingTheScrewsRotate"),
            Texts.Get("HelpCalibratingTheScrewsSide"),
            Texts.Get("HelpCalibratingTheScrews3"),
            Texts.Get("HelpCalibratingTheScrews4"),
            Texts.Get("HelpCalibratingTheScrews5"),
            Texts.Get("HelpCalibratingTheScrewsUnexpected"),
        }),
        new(Texts.Get("HelpTelescopeProfiles"), new[]
        {
            Texts.Get("HelpTelescopeProfiles1"),
            Texts.Get("HelpTelescopeProfiles2"),
            Texts.Get("HelpTelescopeProfilesType"),
            Texts.Get("HelpTelescopeProfilesRc"),
            Texts.Get("HelpTelescopeProfilesRcPrimary"),
            Texts.Get("HelpTelescopeProfilesRcShift"),
            Texts.Get("HelpTelescopeProfilesRcTouch"),
            Texts.Get("HelpTelescopeProfilesRcField"),
            Texts.Get("HelpTelescopeProfilesRcField2"),
            Texts.Get("HelpTelescopeProfilesRcSecondary"),
            Texts.Get("HelpTelescopeProfilesRcSecondary2"),
            Texts.Get("HelpTelescopeProfilesRcRounds"),
            Texts.Get("HelpTelescopeProfilesRcLocks"),
            Texts.Get("HelpTelescopeProfilesRcFaults"),
            Texts.Get("HelpTelescopeProfiles3"),
            Texts.Get("HelpTelescopeProfiles4"),
        }),
        new(Texts.Get("HelpHistory"), new[]
        {
            Texts.Get("HelpHistory1"),
            Texts.Get("HelpHistory2"),
            Texts.Get("HelpHistory3"),
            Texts.Get("HelpHistory4"),
        }),
        new(Texts.Get("HelpFollowingTheInstructions"), new[]
        {
            Texts.Get("HelpFollowingTheInstructions1"),
            Texts.Get("HelpFollowingTheInstructionsLarge"),
            Texts.Get("HelpFollowingTheInstructions2"),
            Texts.Get("HelpFollowingTheInstructions3"),
            Texts.Get("HelpFollowingTheInstructions4"),
        }),
        new(Texts.Get("HelpSeeing"), new[]
        {
            Texts.Get("HelpSeeing1"),
            Texts.Get("HelpSeeing2"),
            Texts.Get("HelpSeeing3"),
            Texts.Get("HelpSeeing4"),
        }),
        new(Texts.Get("HelpMovingTheTelescope"), new[]
        {
            Texts.Get("HelpMovingTheTelescope1"),
            Texts.Get("HelpMovingTheTelescope10"),
            Texts.Get("HelpMovingTheTelescope2"),
            Texts.Get("HelpMovingTheTelescope8"),
            Texts.Get("HelpMovingTheTelescope9"),
            Texts.Get("HelpMovingTheTelescope3"),
            Texts.Get("HelpMovingTheTelescopeStop"),
            Texts.Get("HelpMovingTheTelescope4"),
            Texts.Get("HelpMovingTheTelescopeSafety"),
            Texts.Get("HelpMovingTheTelescope5"),
            Texts.Get("HelpMovingTheTelescope11"),
            Texts.Get("HelpMovingTheTelescope6"),
            Texts.Get("HelpMovingTheTelescope7"),
        }),
        new(Texts.Get("HelpDayModeAndArtificialStars"), new[]
        {
            Texts.Get("HelpDayModeAndArtificialStars1"),
            Texts.Get("HelpDayModeAndArtificialStars2"),
            Texts.Get("HelpDayModeAndArtificialStars3"),
            Texts.Get("HelpDayModeAndArtificialStars4"),
        }),
        new(Texts.Get("HelpRecordingFrames"), new[]
        {
            Texts.Get("HelpRecordingFrames1"),
            Texts.Get("HelpRecordingFrames2"),
            Texts.Get("HelpRecordingFramesReplay"),
        }),
    };
}
