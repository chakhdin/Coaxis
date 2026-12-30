// Coaxis.Core/RcRounds.cs
// Purpose:
//   How far the collimation of an RC is: the rounds of primary and secondary step, the locking screws of the primary, and
//   whether the rounds still bring the telescope closer.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

namespace Coaxis.Core;

/// <summary>What the user is asked to do with the locking screws of the primary.</summary>
public enum LockStep
{
    /// <summary>Loosen them, so that the adjusting screws can be turned.</summary>
    Loosen,

    /// <summary>Tighten them; only what is measured after that counts.</summary>
    Tighten,
}

/// <summary>What no longer gets better, so that more turns would not help.</summary>
public enum RcStall
{
    /// <summary>The imbalance that the secondary step begins with, from round to round.</summary>
    Rounds,

    /// <summary>The coma that is left each time after the primary has been locked.</summary>
    Locking,
}

/// <summary>
/// Follows the rounds. A round is the primary step and then the secondary step. Both have passed in the same round when the secondary step
/// passes and none of its screws was turned since the primary step passed: a turn of the secondary also changes the coma, which must then
/// be checked in a new round. Not thread-safe.
/// </summary>
public sealed class RcRounds
{
    /// <summary>
    /// An error that is more than this share of the best one before it is no progress. In the simulated RC a round leaves less than a third.
    /// </summary>
    internal const double ProgressShare = 0.7;

    /// <summary>
    /// How many times in a row there may be no progress. The first time can be a turn that went wrong. As every progress takes away at least
    /// a fixed share, the rounds always come to an end.
    /// </summary>
    internal const int MostMisses = 2;

    /// <summary>Follows the imbalance that each secondary step begins with.</summary>
    private Progress ofRounds;

    /// <summary>Follows the coma after each locking in one primary step.</summary>
    private Progress ofLocking;

    /// <summary>Whether the primary step passed in this round.</summary>
    private bool hasPrimaryPassed;

    /// <summary>Whether a screw of the secondary was turned in this round.</summary>
    private bool wasSecondaryTurned;

    /// <summary>Whether the error that this round's secondary step begins with is known.</summary>
    private bool hasArrived;

    /// <summary>Whether the primary was locked in this step.</summary>
    private bool wasLockedInStep;

    /// <summary>The round, from 1.</summary>
    public int Round { get; private set; } = 1;

    /// <summary>Whether the user has loosened the locking screws and not tightened them since.</summary>
    public bool AreLocksLoose { get; private set; }

    /// <summary>What the user is asked to do with the locking screws. It stays until <see cref="ConfirmLocks"/>, because doing it changes the reading.</summary>
    public LockStep? Locks { get; private set; }

    /// <summary>What no longer gets better, or null. It stays until <see cref="KeepGoing"/> or the next step.</summary>
    public RcStall? Stall { get; private set; }

    /// <summary>Whether there was coma after the primary was locked in this step.</summary>
    public bool HasLockingMoved => ofLocking.Best is not null;

    /// <summary>Whether both steps have passed in this round once the secondary step passes.</summary>
    public bool CompletesRound => hasPrimaryPassed && !wasSecondaryTurned;

    /// <summary>Begins again with the first round, for another telescope, star or way of measuring.</summary>
    /// <param name="isOtherTelescope">Whether the telescope is another one, whose primary counts as locked. Otherwise loose locking screws stay loose.</param>
    public void Restart(bool isOtherTelescope)
    {
        Round = 1;
        AreLocksLoose &= !isOtherTelescope;
        hasPrimaryPassed = wasSecondaryTurned = hasArrived = false;
        ofRounds = default;
        BeginStep();
    }

    /// <summary>The secondary step begins.</summary>
    /// <param name="hasPrimaryPassed">Whether the primary step has just passed.</param>
    public void BeginSecondary(bool hasPrimaryPassed)
    {
        this.hasPrimaryPassed = hasPrimaryPassed;
        wasSecondaryTurned = hasArrived = false;
        BeginStep();
    }

    /// <summary>The primary step of the next round begins.</summary>
    public void BeginNextRound()
    {
        Round++;
        BeginStep();
    }

    /// <summary>A screw of the secondary was turned, or may have been.</summary>
    public void SecondaryTurned() => wasSecondaryTurned = true;

    /// <summary>Asks the user to loosen or tighten the locking screws.</summary>
    /// <param name="step">Which.</param>
    public void Ask(LockStep step) => Locks = step;

    /// <summary>The user has done what <see cref="Locks"/> asks for.</summary>
    public void ConfirmLocks()
    {
        if (Locks is not { } done) return;
        AreLocksLoose = done == LockStep.Loosen;
        wasLockedInStep |= !AreLocksLoose;
        Locks = null;
    }

    /// <summary>The user need not do what <see cref="Locks"/> asks for.</summary>
    public void CancelLocks() => Locks = null;

    /// <summary>
    /// The locked primary has an error. Asks for the locking screws to be loosened, unless locking keeps leaving as much.
    /// </summary>
    /// <param name="error">The coma.</param>
    public void FoundComaLocked(double error)
    {
        if (wasLockedInStep && ofLocking.IsOver(error)) Stall = RcStall.Locking;
        else Ask(LockStep.Loosen);
    }

    /// <summary>The secondary step has its first measurement that can be used. Later ones in the same round are ignored.</summary>
    /// <param name="imbalance">The error; null when it is too small to matter.</param>
    public void Arrived(double? imbalance)
    {
        if (hasArrived) return;
        hasArrived = true;
        if (imbalance is { } error && ofRounds.IsOver(error)) Stall = RcStall.Rounds;
    }

    /// <summary>The user wants to go on although nothing got better: the comparison starts afresh.</summary>
    public void KeepGoing()
    {
        Stall = null;
        ofRounds = ofLocking = default;
    }

    /// <summary>Forgets what belongs to the step before.</summary>
    private void BeginStep()
    {
        Locks = null;
        Stall = null;
        ofLocking = default;
        wasLockedInStep = false;
    }

    /// <summary>Errors that should get smaller.</summary>
    private struct Progress
    {
        /// <summary>The smallest error that was progress; null before the first.</summary>
        public double? Best { get; private set; }

        /// <summary>How many errors in a row were no progress.</summary>
        private int misses;

        /// <summary>Adds an error.</summary>
        /// <param name="error">The error.</param>
        /// <returns>True when it is time to stop.</returns>
        public bool IsOver(double error)
        {
            if (Best is { } best && error > ProgressShare * best) return ++misses >= MostMisses;
            Best = error;
            misses = 0;
            return false;
        }
    }
}
