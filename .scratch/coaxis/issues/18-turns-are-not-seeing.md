# 18: Do not take the turn of a screw for bad seeing

**What to build:** When the shadow moves because a screw was turned, the app does not count that jump as wobble of the air, also when nobody told it of the turn: with a real star, and in a replay.

- After a turn, the uncertainty and the seeing soon describe the air again. "Seeing too poor to judge" and "Poor" do not appear because of the turn alone.
- This holds for a turn made at once and for one made slowly or in several parts, on both sides of focus, and at the frame rates the app meets: from a recording (2 to 3 frames a second) or slower to a fast camera.
- Air that is really poor is still called poor, also when it gets worse at the moment of a turn. "Collimated" does not come earlier than the finish rule of ticket 09 allows.
- A replay shows the same verdicts as the live session, also when the recording ends soon after "Collimated". If that cannot be reached because the recording has too few frames, say so in the closing comment.

What was seen (window check of ticket 10, 30/12/2026): in the replay of a simulated session, screws turned about every 2 seconds gave an uncertainty of up to 7.8% and "Seeing too poor to judge" for 12 seconds. The live session did not show this, because `SimulateScrewTurn` calls `ResetEstimate`. A replay does not know of the turn, and the jumps stay among the last 40 values that `SeeingMonitor` keeps. Whether it shows on a real star is not known; first find out with a test that turns the screws without telling the app.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 09, 10

**Status:** ready-for-agent

- [ ] A test that fails before the change shows the problem at 2 to 3 frames a second, with turns the app is not told of.
- [ ] Tests cover sudden, slow and repeated turns, slow and fast cameras, and poor air during and after a turn.
- [ ] The tests of tickets 09 and 10 pass unchanged, or the closing comment says why one had to change.
- [ ] Needs manual verification: record a simulated session, replay it, and compare the verdicts; and a real star.
