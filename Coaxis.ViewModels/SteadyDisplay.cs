// Coaxis.ViewModels/SteadyDisplay.cs
// Purpose:
//   Decides what the large display says from frame to frame, so that it can be read while the measurements jitter.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Coaxis.Core;
using Coaxis.ViewModels.Panels;

namespace Coaxis.ViewModels;

/// <summary>What kind of message the large display shows.</summary>
public enum LargeDisplayKind
{
    /// <summary>Turn a screw.</summary>
    Turn,

    /// <summary>The screw has been turned far enough.</summary>
    Stop,

    /// <summary>No turn is left, but the reading has not held yet.</summary>
    Settling,

    /// <summary>There are too few measurements yet.</summary>
    Measuring,

    /// <summary>The frames cannot be measured.</summary>
    NotMeasured,

    /// <summary>No frames arrive.</summary>
    NoPicture,

    /// <summary>The mount or the focuser moves.</summary>
    Paused,

    /// <summary>The star is too close to focus.</summary>
    TooClose,

    /// <summary>The star is too far from focus.</summary>
    TooFar,

    /// <summary>The scope is collimated.</summary>
    Collimated,

    /// <summary>The error is too small to measure, but the seeing is too poor to call that collimated.</summary>
    SeeingTooPoor,

    /// <summary>The screw calibration may no longer fit.</summary>
    Doubtful,

    /// <summary>The screw calibration failed.</summary>
    Failed,

    /// <summary>The star must be recentered before the next turn, which would move it out of the picture.</summary>
    Recenter,

    /// <summary>A step of an RC is done, and the other one comes next.</summary>
    StepDone,

    /// <summary>The locking screws must be loosened before the next turn.</summary>
    LoosenLocks,

    /// <summary>The locking screws must be tightened before the measurement that counts.</summary>
    TightenLocks,

    /// <summary>The rounds of an RC, or the locking of its primary, no longer bring it closer.</summary>
    Stalled,
}

/// <summary>Where the guidance is. A message of another step replaces the one shown at once.</summary>
/// <param name="Mode">The analysis mode.</param>
/// <param name="Mirror">The mirror whose screws are turned.</param>
/// <param name="Panel">What the guidance panel shows.</param>
/// <param name="Phase">The step of the screw calibration, or null.</param>
/// <param name="HasPicture">Whether frames arrive.</param>
/// <param name="WaitsForField">Whether the secondary step has no measurement yet, so that a turn that was made leaves the display at once.</param>
internal readonly record struct LargeDisplayStep(AnalysisMode Mode, Mirror Mirror, GuidancePanel Panel, CalibrationPhase? Phase, bool HasPicture, bool WaitsForField = false);

/// <summary>A message of the large display.</summary>
/// <param name="Step">Where the guidance is.</param>
/// <param name="Kind">What it says.</param>
/// <param name="Problem">For <see cref="LargeDisplayKind.NotMeasured"/>: the one problem to name; none when it is about the field stars.</param>
/// <param name="Turn">For <see cref="LargeDisplayKind.Turn"/>: the turn, in whole sixteenths, or less than <see cref="GuidanceSolver.TinyTurn"/>.</param>
internal sealed record LargeMessage(LargeDisplayStep Step, LargeDisplayKind Kind, AnalysisQuality Problem = AnalysisQuality.None, ScrewInstruction? Turn = null);

/// <summary>
/// Keeps the large display steady. Within one step of the guidance, a screw stays until its turn is done, its amount
/// changes only when it is clearly another one, and any other message must last before it is shown.
/// </summary>
internal sealed class SteadyDisplay
{
    /// <summary>
    /// How long a change must last before it is shown, seconds: long enough to read a word, short enough to follow.
    /// </summary>
    internal const double HoldSeconds = 1;

    /// <summary>
    /// How far a turn must be from the amount shown before another is shown, sixteenths. Rounding alone would change at
    /// 0.5, and jump to and fro there.
    /// </summary>
    private const double AmountMargin = 0.75;

    /// <summary>
    /// A screw with at most this much left, in turns, was finished when its instruction ends. With more left, the solver
    /// has only changed its mind, which must last like any other change.
    /// </summary>
    private const double NearlyDone = 1.0 / 8;

    /// <summary>The message that wants to replace <see cref="Shown"/>, and since when; null when there is none.</summary>
    private (LargeMessage Message, double Since)? waiting;

    /// <summary>
    /// The turn last shown, until it is done. After a pause or a gap in the measurements the display goes on with its
    /// screw. Null when no turn was begun, in the screw calibration, and while a new measurement of the field stars must show which screw is next.
    /// </summary>
    private ScrewInstruction? begun;

    /// <summary>What the display says; null before the first update.</summary>
    public LargeMessage? Shown { get; private set; }

    /// <summary>Feeds the newest state of the guidance.</summary>
    /// <param name="next">What the display would say without regard to what it says now. A turn of its own is a fixed
    /// amount; without one, the display chooses from <paramref name="turns"/>.</param>
    /// <param name="turns">The turns that correct the telescope, the largest first; empty when nothing is measured or left.</param>
    /// <param name="now">The time, seconds.</param>
    /// <returns>What to show.</returns>
    public LargeMessage Update(LargeMessage next, IReadOnlyList<ScrewInstruction> turns, double now)
    {
        if (next.Step.Phase is not null || next.Step.WaitsForField || next.Kind is LargeDisplayKind.Collimated or LargeDisplayKind.SeeingTooPoor
            or LargeDisplayKind.StepDone or LargeDisplayKind.LoosenLocks or LargeDisplayKind.TightenLocks or LargeDisplayKind.Stalled
            || (Shown is { Step: var before } && (before.Mode != next.Step.Mode || before.Mirror != next.Step.Mirror))) begun = null;
        if (next.Kind == LargeDisplayKind.Turn && next.Turn is null)
            next = next with { Turn = Rounded(turns.FirstOrDefault(t => t.Screw == begun?.Screw && t.Tighten == begun?.Tighten, turns[0])) };
        if (Shown is not { } shown || shown.Step != next.Step) return Show(next);
        if (shown is { Kind: LargeDisplayKind.Turn, Turn: { } current } && next.Step.Phase is null)
        {
            foreach (ScrewInstruction turn in turns)
            {
                if (turn.Screw != current.Screw || turn.Tighten != current.Tighten) continue;
                if (IsTiny(turn) && !IsTiny(current)) continue; // done, as far as it was named; the rest is a turn of its own
                bool isSame = Math.Abs(turn.Turns - current.Turns) * 16 <= AmountMargin;
                return Show(isSame ? shown : shown with { Turn = Rounded(turn) });
            }
            bool isMeasured = next.Kind is LargeDisplayKind.Turn or LargeDisplayKind.Settling or LargeDisplayKind.Recenter;
            if (isMeasured && Math.Abs(current.Turns) <= NearlyDone)
            {
                Finish();
                waiting = (next, now);
                return Shown!;
            }
        }
        else if (IsSame(shown, next)) return Show(shown);
        else if (next.Kind == LargeDisplayKind.Turn && shown.Kind != LargeDisplayKind.Stop) return Show(next);

        double since = waiting is { } w && (IsSame(w.Message, next) || (IsOver(w.Message) && IsOver(next))) ? w.Since : now;
        if (now - since >= HoldSeconds) return Show(next);
        waiting = (next, since);
        return shown;
    }

    /// <summary>Says that the turn shown is done.</summary>
    /// <returns>What to show.</returns>
    /// <exception cref="InvalidOperationException">Before the first update.</exception>
    public LargeMessage Finish()
    {
        if (Shown is not { } shown) throw new InvalidOperationException("Nothing is shown yet.");
        begun = null;
        return Show(new LargeMessage(shown.Step, LargeDisplayKind.Stop));
    }

    /// <summary>Shows a message, and forgets the one that was waiting.</summary>
    /// <param name="message">The message.</param>
    /// <returns>The message.</returns>
    private LargeMessage Show(LargeMessage message)
    {
        waiting = null;
        if (message is { Turn: { } turn, Step.Phase: null }) begun = turn;
        return Shown = message;
    }

    /// <summary>Whether two messages say the same, apart from which turn to make.</summary>
    /// <param name="a">A message.</param>
    /// <param name="b">Another of the same step.</param>
    /// <returns>True when they do.</returns>
    private static bool IsSame(LargeMessage a, LargeMessage b) => a.Kind == b.Kind && a.Problem == b.Problem;

    /// <summary>
    /// Whether a message that waits to replace a turn says that the turn is over. Near the end, noise makes it change
    /// between "wait" and a tiny turn; the finished turn must not stay on the display for that.
    /// </summary>
    /// <param name="message">The message that waits.</param>
    /// <returns>True when a turn is shown, and another one or none is measured to be left.</returns>
    private bool IsOver(LargeMessage message) =>
        Shown is { Kind: LargeDisplayKind.Turn } && message.Kind is (LargeDisplayKind.Turn or LargeDisplayKind.Settling or LargeDisplayKind.Recenter);

    /// <summary>Whether a turn is too small to be named in sixteenths.</summary>
    /// <param name="turn">The turn.</param>
    /// <returns>True for "a tiny amount".</returns>
    private static bool IsTiny(ScrewInstruction turn) => Math.Abs(turn.Turns) < GuidanceSolver.TinyTurn;

    /// <summary>A turn in whole sixteenths, at least one; a tiny turn stays as it is.</summary>
    /// <param name="turn">The turn.</param>
    /// <returns>The rounded turn.</returns>
    private static ScrewInstruction Rounded(ScrewInstruction turn)
    {
        if (IsTiny(turn)) return turn;
        double sixteenths = Math.Max(1, Math.Round(Math.Abs(turn.Turns) * 16, MidpointRounding.AwayFromZero));
        return turn with { Turns = Math.CopySign(sixteenths / 16, turn.Turns) };
    }
}
