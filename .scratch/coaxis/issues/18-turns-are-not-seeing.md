# 18: Do not take the turn of a screw for bad seeing

**What to build:** When the shadow moves because a screw was turned, the app does not count that jump as wobble of the air, also when nobody told it of the turn: with a real star, and in a replay.

- After a turn, the uncertainty and the seeing soon describe the air again. "Seeing too poor to judge" and "Poor" do not appear because of the turn alone.
- This holds for a turn made at once and for one made slowly or in several parts, on both sides of focus, and at the frame rates the app meets: from a recording (2 to 3 frames a second) or slower to a fast camera.
- Air that is really poor is still called poor, also when it gets worse at the moment of a turn. "Collimated" does not come earlier than the finish rule of ticket 09 allows.
- A replay shows the same verdicts as the live session, also when the recording ends soon after "Collimated". If that cannot be reached because the recording has too few frames, say so in the closing comment.

What was seen (window check of ticket 10, 30/12/2026): in the replay of a simulated session, screws turned about every 2 seconds gave an uncertainty of up to 7.8% and "Seeing too poor to judge" for 12 seconds. The live session did not show this, because `SimulateScrewTurn` calls `ResetEstimate`. A replay does not know of the turn, and the jumps stay among the last 40 values that `SeeingMonitor` keeps. Whether it shows on a real star is not known; first find out with a test that turns the screws without telling the app.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 09, 10

**Status:** needs-verification

- [x] A test that fails before the change shows the problem at 2 to 3 frames a second, with turns the app is not told of.
- [x] Tests cover sudden, slow and repeated turns, slow and fast cameras, and poor air during and after a turn.
- [x] The tests of tickets 09 and 10 pass unchanged, or the closing comment says why one had to change.
- [ ] Needs manual verification: record a simulated session, replay it, and compare the verdicts; and a real star.

## Comments

30/12/2026, closed:
A turn of a screw no longer counts as wobble of the air, also when nobody told the app of it: live, in a replay and in the recording report.

**What was wrong**
- It is not only the replay: in a simulated live session at 10 frames a second, the old code also called the seeing poor after turns it was not told of. So it can be expected on a real star, which was not tried.
- The cause is mostly the comparison of groups of five frames. With turns a few seconds apart, most of the last 40 values held a jump. Slow turns also spoiled the frame-to-frame scatter.

**How it works now**
- `SeeingMonitor` looks for a clear move from one level to another: four frames at rest before, four after, and up to 40 steps between them. What was measured in between is left out. What was measured before the turn stays, as when the app is told of a turn.
- A move only counts when the distance is at least 5 times the wobble at both ends, and more when it takes many frames. The way may be at most twice the distance, because poor air goes back and forth. The limits were chosen by simulation; the reasons are with the constants.
- The finish rule and its limits are unchanged. The help text on seeing no longer says that jerks make the uncertainty too large.

**Tests**
- 16 cases of turns nobody told of (at once, slow, repeated, in small parts; 0.5 to 30 frames a second). 11 of them fail with the old code, among them those at 2 to 3 frames a second.
- 10 cases of poor air that comes with a turn or is there all along.
- A session with turns, live and replayed, which fails with the old code.
- The tests of tickets 09 and 10 pass unchanged; only their helper `Follow` got a frame rate and the rating. The solution builds without warnings, and all 1547 tests that run on Linux pass.

**Known limits**
- A recording that ends 2 s after "Collimated" still does not end with that verdict, because it has too few frames. The reading is the median of 15 frames. At 2.5 frames a second it needs about 3 s to follow a turn, live about 1 s, and then come the 3 s of the finish rule. In the test, 4 s after the live verdict was enough and 2 s was not. The replay says no verdict until then, not "Seeing too poor to judge".
- If the screws are turned before 26 frames at rest have been seen, the uncertainty stays "?" until there are enough. The old code showed one that was wrong.
- When the air gets worse at the moment of a turn, "Poor" can come a few frames later than before (about 6 s at one frame every 2 s, under 1 s at 3 frames a second in independent wobble), because the old code counted the turn itself as poor air.
- In air that changes slowly from frame to frame, a wander is now and then taken for a turn. In a simulated case "Collimated" stood for 81% of the time instead of 82%.
- Turns small compared with the wobble are not found. They make the uncertainty a little larger, but were not called poor in the simulations.

**Needs manual verification** (Coaxis.App was not changed)
- Record a simulated session with several turns about every 2 seconds, let it run 5 s or more after "Collimated", and replay it: the replay does not say "Seeing too poor to judge" or "Poor" because of the turns, and ends with "Collimated".
- On a real star: turn a screw at once, slowly and in jerks. The uncertainty settles within seconds, and the seeing is not called poor because of the turn. On a night of poor seeing it is still called poor.
- The changed help topic on seeing fits.

30/12/2026, comment:
Review of coaxis/18. The criteria, story 46 with the spec's paragraph on "Collimated", and the coding standards were checked against the diff. The old and the new code were also compared in simulated sessions (636 combinations of turn, frame rate and air).

Found and fixed (no change in behaviour):
- No test covered the inside of focus, which the ticket names. The session with turns that is replayed now runs once on each side.
- No test covered a screw turned too far and back. Four cases were added; all four fail with the code before this ticket.
- Slow turns in a row were not tested on a fast camera. One case at 30 frames a second was added, with turns longer than the 40 frames that are searched. It also passes with the old code, so it only guards against a later change.
- The comments on `Capacity` said "kept", but more values are now kept than used. The comment on `LongestTurn` counted one frame too few.

Found, not fixed:
- Turns of 3 seconds with pauses of only 1.5 seconds, at 2.5 frames a second and in rougher air (wobble of 1 % of the radius), can still be called poor: "Poor" 5 % and "too poor to judge" 5 % of the time in the worst case, before 21 % and 7 %. A pause then has fewer than the four frames that a rest needs, and with fewer, air would be taken for turns.
- In calm air that changes slowly, "Collimated" can stand for less time than before: with a wobble that keeps 85 % from frame to frame, 23 % instead of 29 % of the time at 30 frames a second without any turn. The closing comment gives a milder case.

No "Collimated" was found that the finish rule does not allow. When the shadow swings away for 2 seconds and back, the verdict stays, because the rule asks for 3 seconds; that was so before.

Checked: the solution builds without warnings, and all 1552 tests that run on Linux pass. `Coaxis.App` was not changed.

**Needs manual verification** (besides the list above)
- On a real star with long exposures or in a replay: turn a screw slowly several times with pauses under 2 seconds. "Seeing too poor to judge" appears at most briefly and goes away after the last turn.

31/12/2026, comment:
Checked in the app window: build of e8cd22f, simulated star, Windows 10.
- Works: a recorded SCT session and its replay both reach "Collimated", in two runs, with "Seeing: Good" during the turns of the replay.
- Not checked: a recording of a real star.
