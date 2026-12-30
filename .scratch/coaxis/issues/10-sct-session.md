# 10: Complete SCT session

**What to build:** An SCT owner goes from an empty profile to "collimated" by following the app: camera, focus, mount calibration, screw calibration, guidance, verdict. The mount and the motor focuser are optional.

- The app always shows the next thing to do.
- A saved screw calibration can be reused. The app says when the star does not respond as it predicts, and offers a new calibration.
- A turn with no measurable effect during screw calibration is reported and can be repeated.
- The history keeps before and after pictures; a session can be recorded and replayed indoors.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 04, 07, 08, 09

**Status:** needs-verification

- [x] A closed-loop session test follows the app's own instructions on the simulated star and reaches "collimated" from at least five starting errors, with seeing and noise, with and without mount and focuser.
- [x] A test with a wrong saved calibration ends in the offer of a new one, not in endless instructions.
- [x] A test replays a recorded session and gets the same verdict.
- [ ] Needs manual verification: a full simulated session in the app.
- [ ] Needs manual verification on a real star before any claim of accuracy for SCTs.

## Comments

29/12/2026, closed:
An SCT owner can go from an empty profile to "Collimated" by following the guidance panel.

What was done:
- The guidance panel names the next step from the start: camera, star, focus, side of focus, mount calibration, screw calibration, instructions, verdict. The mount calibration can be skipped.
- A turn without a measurable effect in the screw calibration can be repeated for that screw alone. "Start Over" begins again.
- A saved calibration is checked against what the star does. The app doubts it and offers a new one when the reading gets worse, moves another way than predicted, does not halve in six changes, or when turns have pushed the shadow out of reach.
- A recording can be replayed from Settings. It takes the place of the camera, with the side of focus and the screw calibration it was made with. The mount and the focuser are disconnected, and the replay changes neither the profile nor the history. A recording now holds 3600 frames instead of 600.

Key decisions:
- The user's real turn is not known, so the direction of a change is compared, not its size. A rise that the first of two turns causes by itself, and changes by the smallest named turn (1/16), are allowed for. Without that, correct calibrations were doubted in several simulated sessions.
- The large display kept a finished turn for seconds when noise showed and hid a tiny rest, so a user could make it twice. It now goes away after one second.

Tests: 12 closed-loop sessions (five starting errors without devices, five with mount and focuser, one with each alone), 7 wrong saved calibrations, a saved one that fits, and two recordings replayed. They use seeing, noise and a hand that turns about 5 % wrong. The solution builds without warnings, and all tests that run on Linux pass. The ViewModels tests now take about 75 s instead of 35 s.

Known limits:
- With a starting shadow offset of about a third of the star's radius or more, the shadow is close to what can be measured, and the screw calibration comes out less exact. Such simulated sessions often doubted a calibration just made. Most then reached "Collimated" after a new one; under heavy load one did not finish in the 60 s of the test. The tests therefore start below that.
- The simulated shadow offset stays the same in pixels when the star is defocused further, unlike a real one. Refocusing in the middle of a simulated screw calibration makes it wrong.
- Coaxis.App was only read; it has not been compiled.

**Needs manual verification**:
- The app builds. The new buttons Calibrate Mount, Skip and Repeat Screw fit in the guidance panel and on the large display, by day and at night, and a screen reader names them.
- A full simulated session in the app, from an empty profile to "Collimated", with and without mount and focuser.
- In the screw calibration, tap Done without turning: the app says so, and Repeat continues with the same screw.
- With the wrong screw turned on purpose, "The star did not respond as expected" or "The reading got worse" appears, with Recalibrate and Keep Going. The texts fit on the large display.
- Settings: record a session, then Replay a Recording…, choose it, and Stop Replay. Also with no recordings. The verdict is the same, and the camera comes back.
- A long recording at full camera resolution: its size on disk (the help says more than 1 GB) and the speed of the live picture meanwhile.
- The changed help topics fit.
- On a real star before any claim of accuracy for SCTs: a full session, and whether a calibration that fits is ever doubted.

29/12/2026, comment:
Review: checked against the ticket, stories 6, 11-14, 16-20, 22-24, 29-37, 46-47, 49 and 50, and every rule of CODING_STANDARDS.md. The three automated criteria are met.

Found and fixed, each with a test unless noted:
- While the app calibrated the mount and the star left the picture, the panel said "Find a star" and asked the user to point the telescope. It now keeps saying "Calibrating the mount".
- During a replay, a change from SCT to RC (or back) could delete the saved screw calibrations without the question that normally comes first, because only the calibrations of the recording were counted.
- A recording made with an RC gave no instructions while an SCT was chosen, and the other way round. The replay now uses the mirror of the recording.
- Replaying the recording in progress could start before its last frames were on disk, so frames were missing or it "held no frames". The replay now waits for them.
- When a recording has no side of focus (all older ones, for example), the replay asked for it with buttons that did nothing. It now says that the side was not known.
- "Clear screw calibration" could be tapped during a replay, without an effect. It is off then.
- Setting the telescope to the value it already had ended a replay. The same for the image orientation (no test of its own).
- New texts said "calibration" alone where the glossary asks for "screw calibration"; two doc comments were out of date. No test.

Tests: the solution builds without warnings, and all 1481 tests that run on Linux pass.

Not fixed:
- After a turn without a measurable effect, Repeat Screw and Start Over are both drawn as the main button. That is XAML, which cannot be seen here.
- Coaxis.App was only read, not compiled.

**Needs manual verification**, in addition to the list above:
- After a turn without a measurable effect, it is clear at a glance that Repeat Screw is the button to tap first.
- On Windows: record, and without ending the recording tap Replay a Recording and choose the newest. It plays from its first to its last frame.

30/12/2026, comment:
Window check. Windows 10, build of 53bb077, simulated star, 100% scaling.

Seen to work:
- A session in Coarse mode from an empty profile to "Collimated", without devices, and with the simulated mount and focuser. The panel led from the side of focus over Calibrate Mount to the screws.
- Calibrate Mount and Skip fit in the panel by day; at night too. Skip leads on to the screw calibration. A screen reader gets "Skip the mount calibration" as the name of Skip.
- Replay a Recording: the dialog without recordings, the choice of one, the replay to its last frame, and Stop Replay, after which the live star is back. A replay started while recording plays the newest recording.
- A recording that goes on for 20 s after "Collimated" ends with the same verdict in the replay (0.2% ± 0.3%, live 0.2% ± 0.2%).

Found, not fixed:
- A recording that ends about 2 s after the live verdict ends with "Measuring…" and "Don't turn a screw now" (0.1% ± 1.4%), not with "Collimated".
- While screws are turned, the replay says "Seeing too poor to judge" (for 12 s in this recording, with up to ± 7.8%), which the live session did not say. A turn of the simulated screw calls `ResetEstimate`, a replay does not know of the turn, and the jumps stay among the last 40 values of `SeeingMonitor`. That is a number of frames, so it lasts longer the fewer frames there are: a recording has 2 to 3 a second. The app does not know of the turns on a real star either; whether it shows there is not known.

Not checked: Repeat Screw and Start Over, a turn without effect, and a wrong turn (Done and Apply always make the right one), a long recording at full resolution, the changed help topics, Fine mode, a screen reader itself, and a real star.
