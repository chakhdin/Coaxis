// Coaxis.ViewModels/ScopeSession.Rounds.cs
// Purpose:
//   Leads through the collimation of an RC: when a step or the whole telescope is done, the locking screws of the primary, and
//   the faults that the screws cannot remove.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Coaxis.Core;

namespace Coaxis.ViewModels;

/// <content>The rounds of an RC.</content>
public sealed partial class ScopeSession
{
    /// <summary>
    /// Seconds that the locked primary must show coma before the user is asked to loosen the locking screws: as long as a verdict takes. That
    /// work is too much for a reading that only wobbles.
    /// </summary>
    private const double ComaHoldSeconds = 3;

    /// <summary>Follows the rounds of an RC.</summary>
    private readonly RcRounds rounds = new();

    /// <summary>Since when the locked primary shows coma, <see cref="Elapsed"/> seconds; null while it does not.</summary>
    private double? comaSince;

    /// <summary>The coma, its uncertainty and the seeing with which the primary step passed in this round; null when it did not.</summary>
    private (RollingEstimator.Estimate Estimate, double Uncertainty, SeeingRating? Seeing)? passedComa;

    /// <summary>The round of an RC, from 1.</summary>
    internal int Round => rounds.Round;

    /// <summary>Whether locking has moved the primary in this step, so that it must be adjusted again.</summary>
    internal bool HasLockingMoved => rounds.HasLockingMoved;

    /// <summary>Whether the locking screws are loosened for a screw calibration, which then begins.</summary>
    internal bool IsLooseningToCalibrate { get; private set; }

    /// <summary>The astigmatism that is the same over the whole field, as a share of the stars' radius, when it matters; null otherwise and outside the secondary step.</summary>
    internal double? AstigmatismEverywhere => IsSecondaryStep ? balance.Everywhere : null;

    /// <summary>Whether the comparison of the two sides of focus showed that the distance between the mirrors may be wrong.</summary>
    internal bool IsSpacingDoubtful => IsRc && calibrations.GetValueOrDefault((Mirror.Primary, AnalysisMode.Coarse))?.SecondaryOffset is { IsSpacingDoubtful: true };

    /// <summary>Whether an RC is guided, also one in a recording.</summary>
    private bool IsRc => IsSecondaryStep || Mirror == Mirror.Primary;

    /// <summary>Whether the telescope is collimated: an RC when both steps have passed in the same round.</summary>
    private bool IsCollimated => detector.IsCollimated && (!IsRc || (IsSecondaryStep && rounds.CompletesRound));

    /// <summary>Whether a step of an RC has passed, but the telescope is not collimated yet. A primary with locking screws passes only when it is locked.</summary>
    private bool IsStepDone => IsRc && detector.IsCollimated && !IsCollimated && !(UsesLocks && (rounds.AreLocksLoose || rounds.Locks is not null));

    /// <summary>Whether the user must lock and unlock the mirror that is adjusted now.</summary>
    private bool UsesLocks => !IsReplaying && Mirror == Mirror.Primary && Telescope.PrimaryHasLocks == Answer.Yes;

    /// <summary>Whether the screws cannot be turned because the mirror is locked.</summary>
    private bool NeedsLooseLocks => UsesLocks && !rounds.AreLocksLoose;

    /// <summary>Goes on although the rounds or the locking no longer bring the telescope closer. Ignored when the app has not said so.</summary>
    public void KeepGoing()
    {
        services.Ui.VerifyAccess();
        if (Guidance.Stall is null) return;
        rounds.KeepGoing();
        RefreshGuidance();
    }

    /// <summary>Leaves the secondary step and begins again with the first round: another telescope, star or way of measuring is in use.</summary>
    /// <param name="isOtherTelescope">Whether it is another telescope, whose locking screws count as tight.</param>
    private void EndRounds(bool isOtherTelescope = false)
    {
        SetSecondaryStep(false);
        rounds.Restart(isOtherTelescope);
        comaSince = null;
        passedComa = null;
        IsLooseningToCalibrate = false;
    }

    /// <summary>Forgets what the user was asked to do with the locking screws.</summary>
    private void CancelLocks()
    {
        rounds.CancelLocks();
        IsLooseningToCalibrate = false;
    }

    /// <summary>Tells the user that a verdict has come: a small sound for a step of an RC, the one for "collimated" only at the end.</summary>
    private void AnnounceVerdict()
    {
        if (IsRc && !IsCollimated) services.Feedback.Step();
        else services.Feedback.Collimated(SoundCues);
    }

    /// <summary>Has the locking screws loosened first; the screw calibration follows.</summary>
    private void LoosenToCalibrate()
    {
        calibrator = null;
        IsLooseningToCalibrate = true;
        rounds.Ask(LockStep.Loosen);
        RefreshGuidance();
    }

    /// <summary>Asks for the locking screws to be tightened when the coma is gone, and loosened when the locked primary has coma.</summary>
    private void FollowLocks()
    {
        bool hasComa = NeedsLooseLocks && rounds is { Locks: null, Stall: null } && !IsComaUnknown && detector.Verdict == CollimationVerdict.None && SizeNeed == FocusNeed.None
            && ActiveScrewCalibration is { } calibration && DoubtAbout(calibration) is null
            && Estimate is { SampleCount: >= CalibrationSamples } && Uncertainty is not null && !IsErrorHidden;
        if (UsesLocks && rounds is { AreLocksLoose: true, Locks: null } && detector.IsCollimated) rounds.Ask(LockStep.Tighten);
        if (!hasComa)
        {
            comaSince = null;
            return;
        }
        comaSince ??= Elapsed;
        if (Elapsed - comaSince < ComaHoldSeconds) return;
        comaSince = null;
        rounds.FoundComaLocked(Estimate!.Error);
    }

    /// <summary>The user has loosened or tightened the locking screws. That can move the mirror, so only frames from now on count.</summary>
    private void ConfirmLocks()
    {
        rounds.ConfirmLocks();
        comaSince = null;
        ForgetFirstSide();
        ForgetField();
        ResetEstimate();
        detector.Reset();
        calibrationMonitor.Restart(); // the change is not the response to a turn
        RefreshGuidance();
        bool calibrates = IsLooseningToCalibrate;
        IsLooseningToCalibrate = false;
        if (calibrates) StartScrewCalibration();
        else RecenterForScrewStep(); // it can move the star, too
    }
}
