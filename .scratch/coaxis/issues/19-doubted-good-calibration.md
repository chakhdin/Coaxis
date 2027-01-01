# 19: Find out why a good screw calibration is doubted

**What to build:** In a simulated session with a correct screw calibration, the app does not show the "Doubtful" panel, also when the computer is very busy. First find the cause; it is not known.

- If the app doubts a correct calibration, that is fixed in the app. If only the test is at fault, for example because a frame is handled later than the test expects, the test is fixed, and the closing comment says how this is known.
- A calibration that is really wrong is still doubted as quickly as before.
- The tests are not made to pass by a retry, a longer time limit or by allowing the panel.

What was seen: `FollowingTheAppCollimates` of an SCT fails now and then in a full run in the container, because the "Doubtful" panel appears. By itself it passes.

- Two devices, (-9, -7, 90): once each while tickets 14 and 15 were made.
- A mount only, (8, 7, 130), and by hand, (-9, 5, 40): once each, in the same one of four full runs, in the review of ticket 14.
- A simulated mount, on a very busy PC: 2 of 12 runs at once in the review of ticket 11, and the same with the code from before that ticket. So tickets 12 to 18 are not the first cause.
- On Windows it was not seen in three full runs on 30/12/2026.

The same start sometimes passes and sometimes fails, so something depends on the timing of threads. Ticket 14 found the same in its own tests: the number of turns there depended on it.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 10, 18

**Status:** needs-verification

- [x] The closing comment names the cause, with a test that fails every time before the change.
- [x] The three cases above pass 20 times each while other work keeps the processors busy, in runs of less than 10 minutes.
- [x] The tests in which a wrong calibration is doubted pass unchanged.

## Comments

31/12/2026, comment:
- Seen on Windows too, in four full runs that took 131 to 234 seconds instead of about 70. Each had one failure, not always the same: `FollowingTheAppCollimates` (8, 7, 130, a mount only; the message was not kept); `RcFieldTests.DefocusingKeepsTheFieldStarsApart(Inside)` in two runs, a timeout waiting for the star to be defocused; `RcPrimaryStepWithOneDeviceTests.FollowingTheAppRemovesComa` (3, 9, -5, 2, a focuser only), which ended with 1.3% coma after 5 turns.
- In runs of only the RC tests on the busy PC, `RcSecondaryStepWithMountTests.FollowingTheAppBalancesTheField` (0.3, -2.5) and `RcSimulationTests.GuidanceTurnsThePrimary` (true) failed too; the messages were not kept.
- In the last of the four runs other programs were keeping all processors busy. With the same code, all 1722 tests passed in 73 seconds once the PC was quiet.

01/01/2027, closed:
The "Doubtful" panel came from two faults in the app, not from the test. No test was given a retry, a longer limit or leave to show the panel.

**Cause**
- **Why it came and went:** the exposure and the mount are set from other threads, so a change reaches the picture a frame earlier or later. The rest of the session then goes another way: the same start and the same noise gave a doubt in one run and none in the next. Load only chooses the session. With other noise, 7 of 100 sessions on a quiet computer were doubted too.
- **Fault 1, the calibration became wrong:** when the turn of a screw pushes the shadow out of reach, the app says "Defocus further". The ring is then larger in the measurement after the turn than in the one before. Errors are shares of the ring's radius, so the wizard took the difference for the effect of the screw. In the sessions that failed, screw A was learned at half of its effect, and the doubt was right.
- **Fault 2, a right calibration was doubted:** the monitor compared a turn with what was needed, not with what the app had said. An instruction of 0.094 turns reads "1/8 turn", a third more. And a turn of 1/16 that the app had named was unknown to the monitor when the next reading, within its noise, needed a little less than can be named.

**What was changed**
- `ScrewCalibrator` brings its earlier measurements to the ring's present size. A tilted mirror moves the shadow by the same number of pixels at any distance from focus. A change of zoom is left out of this.
- `CalibrationMonitor` compares with the turns that the app can have named: in whole sixteenths, and from a reading that differs by its noise. Its limits are unchanged.
- The rounding of a turn moved from `SteadyDisplay` to `ScrewInstruction.Named()`, so both use the same one.

**Tests and checks**
- These fail every time with the old code: `DefocusingInTheWizardDoesNotSpoilIt` (a session), and cases of `ATurnRoundedUpIsNormal` and `ATurnNamedForAnotherReadingIsNormal`, with readings from simulated sessions. The two tests of the calibrator with another ring size cover the new code.
- The three cases of this ticket passed 20 times each in 137 seconds, with 12 other programs keeping the processors busy (load 31 on 16 processors).
- 102 more sessions of these cases with other noise: no doubt.
- Wrong calibrations: the tests pass unchanged. In 28 sessions with a wrong calibration, the old and the new code gave the same doubt after the same number of turns; 112 sessions before the last change to the monitor gave the same result.
- The solution builds without warnings, and all 1733 tests that run on Linux pass.

**Known limits**
- In an RC, a secondary off the axis adds a part to the shadow's offset that does grow with the ring. Its size is not known during the calibration, so defocusing by hand in the wizard can still make an RC's calibration less exact.
- Not solved, and not about the doubt: `RcPrimaryStepWithOneDeviceTests.FollowingTheAppRemovesComa` (3, 9, -5, 2), named in the comment above, still fails now and then. It failed in 1 of 15 runs with the old code and in 5 of 15 with the new. With 60 kinds of noise, the coma left was over the test's limit in 15 sessions with the old code and in 13 with the new, so this change does not make it worse. In a quarter of the sessions the coma left is more than 1.5 times the uncertainty that the app gives, so that uncertainty seems too small for an RC. This needs a ticket of its own.
- The other RC tests named in the comment above were not looked into.

**Needs manual verification** (`Coaxis.App` was not changed)
- On Windows: a few full test runs, also on a busy PC. `FollowingTheAppCollimates` of an SCT does not fail.
- With a real star and no motor focuser: start the screw calibration with the ring small and the shadow far off, and defocus further when the app asks for it after a turn. The guidance afterwards leads to "Collimated" without "Doubtful".

01/01/2027, comment:
Review of 151e101. All criteria, the cited spec and every rule in `CODING_STANDARDS.md` were checked against the diff.

**Checked**
- With the old monitor, three cases of `ATurnRoundedUpIsNormal` and `ATurnNamedForAnotherReadingIsNormal` fail. Without the correction for the ring's size, `DefocusingInTheWizardDoesNotSpoilIt` fails.
- All 12 cases of `FollowingTheAppCollimates` of an SCT, the three of this ticket among them, passed 20 times each in 144 seconds, 10 runs at once on 16 processors (load 26).
- No earlier test was changed.

**Fixed**
- No test failed when the session did not tell the wizard about a change of zoom, or when it gave the wizard the radius of a star in Fine, whose error is no share of it. `AnotherSizeWithTheSameErrorDoesNotSpoilTheWizard` covers both; each case fails without its part of the code.
- `ScrewInstruction.Named()` had its own rounding to sixteenths next to `Sixteenths()`, which the texts use. It now uses that one.
- Three new comments in the tests said "calibration" where the glossary asks for "screw calibration".

**Not fixed: a test that now fails more often**
- `RcPrimaryStepWithOneDeviceTests.FollowingTheAppRemovesComa` (3, 9, -5, 2) failed in both full runs after the fixes, and passed in the one before them. All other tests passed: 1734 of 1735. By itself, 8 runs at once, it failed in 4 of 40 runs with this branch and in 0 of 40 with the code from before it. So the Windows gate can fail on it.
- The code does not leave more coma, only this test's one kind of noise comes out worse. With 64 other kinds of noise the coma left was over the test's limit in 9 sessions with this branch and in 13 with the old code; the mean was 0.79% and 0.80%, and no session showed "Doubtful".
- The misses are small: 1.05% and 1.11% coma, with limits of 1.04% and 0.98%. The limit is 1.5 times the uncertainty that the app gives, which seems too small for an RC. Correcting that changes when an RC counts as collimated, which this issue did not ask for. Another seed or a wider limit would only hide it.

**Needs manual verification** (besides the list above)
- On the Windows gate: if only `FollowingTheAppRemovesComa` (3, 9, -5, 2) fails, with "left with Rest" and about 1% coma, it is this known fault.
- Decide on a ticket for the uncertainty of an RC's coma; none has been made yet.
