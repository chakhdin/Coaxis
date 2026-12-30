// Coaxis.Core.Tests/RcRoundsTests.cs
// Purpose:
//   Tests of the rounds of an RC: when both steps count, the locking screws, and the end of progress.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Coaxis.Core;

namespace Coaxis.Core.Tests;

/// <summary>Tests of <see cref="RcRounds"/>.</summary>
public class RcRoundsTests
{
    /// <summary>Both steps count only in one round, and only when the secondary was not turned after the primary step.</summary>
    [Fact]
    public void BothStepsMustPassInOneRound()
    {
        var rounds = new RcRounds();
        Assert.Equal((1, false), (rounds.Round, rounds.CompletesRound));
        rounds.BeginSecondary(hasPrimaryPassed: false);
        Assert.False(rounds.CompletesRound);
        rounds.BeginNextRound();
        rounds.BeginSecondary(hasPrimaryPassed: true);
        Assert.True(rounds.CompletesRound);
        rounds.SecondaryTurned();
        Assert.False(rounds.CompletesRound);
        rounds.BeginNextRound();
        rounds.BeginSecondary(hasPrimaryPassed: true);
        Assert.Equal((3, true), (rounds.Round, rounds.CompletesRound));
        rounds.Restart(isOtherTelescope: false);
        Assert.Equal((1, false), (rounds.Round, rounds.CompletesRound));
    }

    /// <summary>Beginning again leaves loose locking screws loose, except on another telescope.</summary>
    /// <param name="isOtherTelescope">Whether the telescope is another one.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LocksStayLooseOnTheSameTelescope(bool isOtherTelescope)
    {
        var rounds = new RcRounds();
        rounds.Ask(LockStep.Loosen);
        rounds.ConfirmLocks();
        rounds.Restart(isOtherTelescope);
        Assert.Equal((null, !isOtherTelescope), (rounds.Locks, rounds.AreLocksLoose));
    }

    /// <summary>Two rounds in a row without progress end it; one alone does not, and small errors never do.</summary>
    /// <param name="errors">What each round begins with; 0 for an error that is too small to matter.</param>
    /// <param name="stalls">Whether the last round is one too many.</param>
    [Theory]
    [InlineData(new[] { 0.09, 0.03, 0.01 }, false)]
    [InlineData(new[] { 0.09, 0.1, 0.03, 0.03 }, false)]
    [InlineData(new[] { 0.09, 0.08 }, false)]
    [InlineData(new[] { 0.09, 0.08, 0.07 }, true)]
    [InlineData(new[] { 0.09, 0.03, 0.03, 0.025 }, true)]
    [InlineData(new[] { 0.09, 0, 0, 0 }, false)]
    public void RoundsEndWithoutProgress(double[] errors, bool stalls)
    {
        var rounds = new RcRounds();
        foreach (double error in errors)
        {
            Assert.Null(rounds.Stall);
            rounds.BeginSecondary(true);
            rounds.Arrived(error > 0 ? error : null);
            rounds.Arrived(1); // later in the same round
        }
        Assert.Equal(stalls ? RcStall.Rounds : null, rounds.Stall);
        rounds.KeepGoing();
        Assert.Null(rounds.Stall);
    }

    /// <summary>The locking screws are loosened for coma, and what is asked stays until it is done. Coma before the first locking is no lack of progress.</summary>
    [Fact]
    public void LockingEndsWithoutProgress()
    {
        var rounds = new RcRounds();
        foreach (double coma in new[] { 0.02, 0.09, 0.09 })
        {
            rounds.FoundComaLocked(coma);
            Assert.Equal((LockStep.Loosen, false), (rounds.Locks, rounds.AreLocksLoose));
            rounds.ConfirmLocks();
            Assert.Equal((null, true), (rounds.Locks, rounds.AreLocksLoose));
            rounds.Ask(LockStep.Tighten);
            rounds.ConfirmLocks();
            Assert.False(rounds.AreLocksLoose);
        }
        Assert.True(rounds.HasLockingMoved);
        rounds.FoundComaLocked(0.09);
        Assert.Equal((null, RcStall.Locking), (rounds.Locks, rounds.Stall));
        rounds.BeginSecondary(true);
        Assert.Equal((null, false), (rounds.Stall, rounds.HasLockingMoved));
    }
}
