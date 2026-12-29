# 09: "Collimated" decided by the seeing

**What to build:** The app says "collimated" when the remaining error is too small to measure in the current seeing. It always shows the value and its uncertainty.

- Replaces the fixed thresholds and the tolerance setting of Collimation Buddy.
- The uncertainty comes from the measured scatter of the current star, not from a table.
- When the seeing is too poor for a useful result, the app says so instead of reporting success. The limit is a named constant with its reason.
- The verdict does not flicker around the limit.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 02

**Status:** needs-verification

- [x] Tests on simulated stars with known error and seeing cover: collimated, not collimated, and seeing too poor.
- [x] The same small error counts as collimated in poor seeing and not in good seeing.
- [x] Too few frames never give a verdict.
- [x] The history stores the value and its uncertainty.

## Comments

29/12/2026, closed:
The app now says "collimated" when the error stays below its own uncertainty. The value and its uncertainty are shown everywhere.

**How it decides**
- The uncertainty comes from the scatter of the current star between frames, and from the slower wander of groups of five frames. Steady drift is taken out, so turning a screw does not count as seeing. It is known after 26 frames (about 2.6 s at 10 frames per second); until then there is no verdict and "?" is shown.
- It never goes below a floor for what the analysis itself can resolve: 0.1 pixel of shadow offset, or 0.015 near focus. These come from rendered stars.
- Error below the uncertainty for 3 s: collimated. Error above twice the uncertainty for 3 s: no longer collimated. In 20 simulated minutes the verdict did not flicker.
- If the uncertainty is above a limit, the app says that the seeing is too poor to judge. `MeasurementUncertainty.CoarseLimit` is 0.026 (coma of 0.6 wave, 20 % loss of peak brightness, at 20 waves of defocus). `FineLimit` is 0.085, the loosest limit of Collimation Buddy; it is a starting value, not derived from the optics.
- No screw instruction is given while the error is hidden under the uncertainty. A turn below 1/32 that still matters is shown as "a tiny amount".

**Also changed**
- The fixed thresholds and the tolerance setting are gone. The parity tests with Swift leave out the verdict lines and compare the rest; the fixtures are unchanged.
- The history and the recording report store the value and its uncertainty. The history no longer asks for a minimum confidence, because verdicts in rougher seeing would never have been saved.
- `SessionSafetyTests.StopInEveryState` failed now and then, also on the commit before this ticket (one of two full runs). The simulated mount could report "stopped" while its last background update was still moving the star. `SimulatedMount.StopAllAsync` now waits for it, with a test. Real mounts are not affected.

**Needs manual verification** (Coaxis.App was not compiled here, only read)
- The app builds, and the status panel shows "± value" beside the reading, with "?" at first. The large display shows it too, and the texts fit.
- Settings has no tolerance choice any more, and shows the note on how "collimated" is decided.
- With the simulated star: the reading and the arrow turn green when collimated. With strong simulated seeing, the guidance panel and the large display say that the seeing is too poor to judge.
- Instructions of "a tiny amount" read well in the guidance panel and on the large display.
- History rows show ±, and the help topics read well.
- On a real star: whether the uncertainty matches what the eye sees, and whether `CoarseLimit` and above all `FineLimit` are sensible.

29/12/2026, comment:
Review of coaxis/09. The criteria, stories 46 and 47 (and the part of 49 on the history) and the coding standards were checked against the diff.

Found and fixed. The first four have a test, or a changed test, that fails without the fix:
- "Seeing too poor to judge" could stay after the air had calmed down: an error between one and two times the uncertainty neither ended nor changed it, so there were no instructions either. The app now judges anew as soon as the uncertainty is clearly under the limit.
- From "too poor", the app went to "Collimated" at once in better seeing, without the 3 seconds that the settings and the help promise. It now waits for them.
- The recording report compared only frames up to 1.5 seconds apart, the app up to 5. A recording with long exposures got no uncertainty and no verdict. Both now use `SeeingMonitor.SlowestFrames`.
- The large display showed the uncertainty one frame late, several seconds with long exposures.
- The help said that the seeing looks only at the wobble from frame to frame. It now says that steady changes are left out, and that turning in jerks can make the uncertainty too large for a few seconds. Comments and test names that no longer fitted are corrected.

Found, not fixed:
- Turning a screw in jerks widens the uncertainty for a few seconds, because only a steady change is taken out. In 960 simulated runs that stopped at an error of 3 % this never gave a wrong "Collimated"; smaller remaining errors were not tried.

Checked: the solution builds without warnings, and all tests that run on Linux pass. In one run with four test processes at the same time, `AFocuserAtItsLimit` and `NoInstructionsWhileTheMountMoves` failed. Both depend on real time and passed when run again, five times, with less load. `Coaxis.App` was only read; no problem found there.

**Needs manual verification** (in addition to the list above):
- With seeing that goes from strong to weak on the simulated star: "Seeing too poor to judge" goes away, and instructions or "Collimated" follow.
- On a real star: turn a screw in small jerks close to collimation. The uncertainty settles within a few seconds, and "Collimated" does not appear while the error is still plain to see.

29/12/2026, comment:
Window check results.
Setup: Windows 10, commit a1a59b5, simulated star only, Coarse mode, day display, window of 1366 x 768. The simulated star cannot change its seeing, so a test copy of the app read the wobble and the shadow offset from a file; nothing else was changed in it. No real star or camera was used.

Work:
- The unchanged app builds, without warnings.
- The status panel shows "± ?" at first and then the uncertainty; the large display shows it too. The texts fit.
- Collimated: the reading and the title are green, in the panel and on the large display.
- Strong seeing: the panel and the large display say "Seeing too poor to judge", 7 to 10 s after the change. When the air calms, the instruction comes back after 5 s, and "Collimated" comes after 8 s when the star has no error.
- "Tighten a tiny amount" reads well in the panel and on the large display.
- Settings has no tolerance choice and shows the note on how "Collimated" is decided.
- History shows ±, also for the end of a session whose start has no uncertainty. The entries were written by hand, as simulated sessions are not recorded.
- The first help topic opens and fits.

Not checked: Fine mode, the night display, the green arrow (it is too short to see when collimated), the other help topics, turning a screw in jerks, and everything on a real star, including `CoarseLimit` and `FineLimit`.
