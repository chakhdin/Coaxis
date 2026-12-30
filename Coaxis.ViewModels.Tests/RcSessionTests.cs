// Coaxis.ViewModels.Tests/RcSessionTests.cs
// Purpose:
//   Tests of the whole session of an RC: from an empty profile to "collimated" in rounds of both steps, with locking screws, with
//   faults that no screw removes, and with rounds that stop improving.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Coaxis.Core;
using Coaxis.ViewModels;
using Coaxis.ViewModels.Panels;
using static Coaxis.ViewModels.Tests.SessionUser;

namespace Coaxis.ViewModels.Tests;

/// <summary>A user who follows the app through the rounds.</summary>
internal static class RcSession
{
    /// <summary>
    /// An RC with both mirrors tilted: the simulated RC of the app at half its size, so that a turn changes the coma and the balance by the same share of
    /// a star's radius.
    /// </summary>
    /// <param name="px">The primary's tilt, pixels of shadow movement for a ring with a radius of 30.</param>
    /// <param name="py">The vertical part.</param>
    /// <param name="sx">The secondary's tilt.</param>
    /// <param name="sy">The vertical part.</param>
    /// <returns>The telescope.</returns>
    public static RcTelescope Rc(double px, double py, double sx, double sy) => new()
    {
        Primary = Half(RcMirror.DefaultPrimary, new Point2(px, py)), Secondary = Half(RcMirror.DefaultSecondary, new Point2(sx, sy)), DesignAstigmatism = 2,
    };

    /// <summary>A mirror at half its size.</summary>
    /// <param name="full">The mirror.</param>
    /// <param name="tilt">Its tilt, pixels of the smaller picture.</param>
    /// <returns>The mirror; the same turn moves the point of balance as far as before.</returns>
    private static RcMirror Half(RcMirror full, Point2 tilt) => full with
    {
        Tilt = tilt, CenterShift = 2 * full.CenterShift, ScrewA = full.ScrewA / 2, ScrewB = full.ScrewB / 2, ScrewC = full.ScrewC / 2,
    };

    /// <summary>What the user says about the telescope.</summary>
    /// <param name="hasLocks">Whether the primary has locking screws.</param>
    /// <returns>The answers.</returns>
    public static Telescope Answers(bool hasLocks = false) => new(TelescopeType.Rc, Answer.No, Answer.No, hasLocks ? Answer.Yes : Answer.No);

    /// <summary>From an empty profile, following the app leads to "collimated", and both mirrors are.</summary>
    /// <param name="rc">The telescope at the start.</param>
    /// <param name="hasMount">Whether there is a mount.</param>
    /// <param name="hasFocuser">Whether there is a motor focuser.</param>
    /// <returns>The running test.</returns>
    public static Task Collimates(RcTelescope rc, bool hasMount = false, bool hasFocuser = false) => SessionUser.Run(async f =>
    {
        using var user = new SessionUser(f, FieldStar(rc));
        await user.WithSmallLivePicture().OpenRc(Answers(), hasMount, hasFocuser);
        await user.Follow(() => user.Panel.Panel == GuidancePanel.Collimated);
        CheckCollimated(user);
        Assert.Equal("Collimated", user.Panel.Title);
        Assert.InRange(user.Session.Round, 2, 5); // two or three, one that only confirms the result, and one more for a turn that went wrong
        Assert.Equal(user.Session.Round, user.Seen.Count(p => p == GuidancePanel.StepDone) / 2 + 1);
        Assert.Equal("collimated with sound", Assert.Single(f.Feedback, said => said.StartsWith("collimated", StringComparison.Ordinal)));
        Assert.DoesNotContain(GuidancePanel.Doubtful, user.Seen);
        Assert.Null(user.Panel.Caution);
        if (hasMount) Assert.Equal(0, user.Recentered);

        await user.Session.FlushAsync();
        SessionLogEntry entry = Assert.Single(await user.Session.HistoryAsync(user.Session.ActiveProfileId));
        Assert.True(entry is { HasBeforePicture: true, HasAfterPicture: true, Before.Mode: AnalysisMode.Coarse, After.Mode: AnalysisMode.Coarse });
        Assert.True(entry.After!.Error < entry.After.Uncertainty);
        user.Session.Stop();
    });

    /// <summary>Checks the telescope itself.</summary>
    /// <param name="user">The user, who was told that it is collimated.</param>
    public static void CheckCollimated(SessionUser user)
    {
        double coma = user.Star.Scene.Rc!.Coma.Length / (user.Star.Scene.OuterRadius * Math.Abs(user.Star.Scene.Defocus)), balance = OffBalance(user.Star);
        Assert.True(coma < 0.025 && balance < 0.015, $"left with coma {coma}, imbalance {balance} after {user.Turns} turns in {user.Session.Round} rounds");
    }
}

/// <summary>Closed-loop sessions by hand.</summary>
public class RcSessionByHandTests
{
    /// <summary>Following the app collimates both mirrors.</summary>
    /// <param name="px">The primary's tilt.</param>
    /// <param name="py">The vertical part.</param>
    /// <param name="sx">The secondary's tilt.</param>
    /// <param name="sy">The vertical part.</param>
    [Theory]
    [InlineData(3.5, -2.5, -1, 1.5)]
    [InlineData(-4, 1, 2, 1)]
    public Task FollowingTheAppCollimates(double px, double py, double sx, double sy) => RcSession.Collimates(RcSession.Rc(px, py, sx, sy));
}

/// <summary>Closed-loop sessions with a motor focuser.</summary>
public class RcSessionWithFocuserTests
{
    /// <summary>Following the app collimates both mirrors.</summary>
    /// <param name="px">The primary's tilt.</param>
    /// <param name="py">The vertical part.</param>
    /// <param name="sx">The secondary's tilt.</param>
    /// <param name="sy">The vertical part.</param>
    [Theory]
    [InlineData(0, 5, -2, -1)]
    [InlineData(1.5, 1, -1.5, -1)] // no coma at first, because the mirrors hide each other's error
    public Task FollowingTheAppCollimates(double px, double py, double sx, double sy) => RcSession.Collimates(RcSession.Rc(px, py, sx, sy), hasFocuser: true);
}

/// <summary>Closed-loop sessions with a mount and a motor focuser.</summary>
public class RcSessionWithDevicesTests
{
    /// <summary>Following the app collimates both mirrors.</summary>
    /// <param name="px">The primary's tilt.</param>
    /// <param name="py">The vertical part.</param>
    /// <param name="sx">The secondary's tilt.</param>
    /// <param name="sy">The vertical part.</param>
    [Theory]
    [InlineData(-3, -4, 0.5, 2)]
    [InlineData(5, 2, 1, -1.5)]
    public Task FollowingTheAppCollimates(double px, double py, double sx, double sy) => RcSession.Collimates(RcSession.Rc(px, py, sx, sy), hasMount: true, hasFocuser: true);
}

/// <summary>Sessions with locking screws.</summary>
public class RcSessionLocksTests
{
    /// <summary>Locking that moves the mirror leads to another adjustment; only what is measured with a locked primary counts.</summary>
    [Fact]
    public Task LockingThatMovesTheMirrorLeadsToAnotherAdjustment() => SessionUser.Run(async f =>
    {
        using var user = new SessionUser(f, FieldStar(RcSession.Rc(3, -2, -1, 1))) { Locking = before => before == 0 ? new Point2(2, 1) : default };
        await user.WithSmallLivePicture().OpenRc(RcSession.Answers(hasLocks: true), hasFocuser: true);
        await user.Follow(() => user.Panel.Panel == GuidancePanel.Locks);
        Assert.Equal(("Loosen the locking screws", LargeDisplayKind.LoosenLocks, true), (user.Panel.Title, user.Display.Kind, user.Display.IsShown));
        Assert.True(user.Panel.CancelCommand.CanExecute(null)); // the screw calibration has not begun
        user.Panel.CancelCommand.Execute(null);
        Assert.Equal(GuidancePanel.Uncalibrated, user.Panel.Panel);

        await user.Follow(() => user.Locked == 1);
        Assert.Equal((1, false), (user.Session.Round, user.Session.IsSecondaryStep));
        int turns = user.Turns;
        await user.Follow(() => user.Panel.Panel == GuidancePanel.Locks);
        Assert.Equal("Loosen the locking screws", user.Panel.Title);
        Assert.StartsWith("Locking has moved the mirror", user.Panel.Hint);
        Assert.Equal(turns, user.Turns); // nothing is turned while the primary is locked
        await user.Follow(() => user.Locked == 2);
        Assert.True(user.Turns > turns);
        await user.Follow(() => user.Panel.Panel == GuidancePanel.Collimated);
        RcSession.CheckCollimated(user);
        user.Session.Stop();
    });

    /// <summary>Locking that brings the same coma back every time ends in a message with likely causes, not in endless adjustments.</summary>
    [Fact]
    public Task LockingThatAlwaysMovesTheMirrorIsReported() => SessionUser.Run(async f =>
    {
        using var user = new SessionUser(f, FieldStar(RcSession.Rc(3, -2, -1, 1))) { Locking = _ => new Point2(2, 1) };
        await user.WithSmallLivePicture().OpenRc(RcSession.Answers(hasLocks: true), hasFocuser: true);
        await user.Follow(() => user.Panel.Panel == GuidancePanel.Stalled);
        Assert.Equal((3, 1, LargeDisplayKind.Stalled), (user.Locked, user.Session.Round, user.Display.Kind));
        Assert.Equal("No further progress", user.Panel.Title);
        Assert.StartsWith("Each time you lock the primary", user.Panel.Hint);
        Assert.Empty(user.Panel.Steps);
        user.Panel.KeepCommand.Execute(null);
        await user.Follow(() => user.Panel.Panel == GuidancePanel.Locks);
        user.Session.Stop();
    });
}

/// <summary>Sessions with a telescope that cannot be collimated, or not fully.</summary>
public class RcSessionFaultTests
{
    /// <summary>With a pinched mirror and a wrong distance between the mirrors the app ends all the same, and reports both without guiding a change.</summary>
    [Fact]
    public Task FaultsThatNoScrewRemovesAreReported() => SessionUser.Run(async f =>
    {
        RcTelescope rc = RcSession.Rc(2, -2, -1, 1) with { ConstantAstigmatism = new Point2(1, 0.8), ShadowGrowth = 0.12 };
        using var user = new SessionUser(f, FieldStar(rc));
        await user.WithSmallLivePicture().OpenRc(RcSession.Answers(), hasFocuser: true);
        await user.Follow(() => user.Panel.Panel == GuidancePanel.StepDone);
        Assert.StartsWith("The shadow is not the same size on both sides of focus.", user.Panel.Caution);
        await user.Follow(() => user.Panel.Panel == GuidancePanel.Collimated);
        RcSession.CheckCollimated(user);
        Assert.StartsWith("All stars are stretched the same way, by ", user.Panel.Caution);
        Assert.Contains("The distance between the mirrors may be wrong.", user.Panel.Caution);
        Assert.Equal(user.Panel.Caution, user.Display.Notice);
        user.Session.Stop();
    });

    /// <summary>When the secondary moves by itself in every round, the rounds stop improving: the app says so and gives likely causes instead of going on.</summary>
    [Fact]
    public Task RoundsThatStopImprovingAreReported() => SessionUser.Run(async f =>
    {
        SyntheticFrameSource star = FieldStar(RcSession.Rc(2, -2, -1, 1));
        SessionUser user = null!;
        using var made = user = new SessionUser(f, star)
        {
            StepChanged = () =>
            {
                if (!user.Session.IsSecondaryStep) return;
                RcTelescope now = star.Scene.Rc!;
                star.SetScene(star.Scene with { Rc = now with { Secondary = now.Secondary with { Tilt = now.Secondary.Tilt + new Point2(1.5, 0.5) } } });
            },
        };
        await user.WithSmallLivePicture().OpenRc(RcSession.Answers(), hasFocuser: true);
        await user.Follow(() => user.Panel.Panel == GuidancePanel.Stalled);
        Assert.InRange(user.Session.Round, 3, 4);
        Assert.Equal(("No further progress", LargeDisplayKind.Stalled), (user.Panel.Title, user.Display.Kind));
        Assert.Contains("Likely causes:", user.Panel.Hint);
        Assert.Empty(user.Panel.Steps);
        for (int i = 0; i < 40; i++) await user.Frame();
        Assert.Equal(GuidancePanel.Stalled, user.Panel.Panel); // until the user decides
        Assert.Equal("Keep Going", user.Panel.KeepLabel);
        user.Panel.KeepCommand.Execute(null);
        Assert.Equal(GuidancePanel.Instructions, user.Panel.Panel);
        user.Session.Stop();
    });
}
