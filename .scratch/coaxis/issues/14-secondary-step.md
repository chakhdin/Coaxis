# 14: RC secondary step

**What to build:** An RC owner balances the astigmatism of the field stars by adjusting the secondary mirror, guided by the same large display, updated every few seconds.

- Includes the screw calibration of the secondary, with its own error quantity and response model. It does not reuse the shadow-offset vector.
- The error is the distance of the astigmatism pattern from balance around the centre, with its uncertainty.
- The app says when the next measurement is ready, so that the user does not turn on old data.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 07, 09, 13

**Status:** needs-verification

- [x] A closed-loop session test balances the pattern from several starting errors, with seeing and noise.
- [x] The same astigmatism over the whole field does not lead to endless instructions.
- [x] An instruction is never based on frames taken before the last turn.
- [ ] Needs manual verification: the secondary step in the app with the RC simulation.

## Comments

30/12/2026, closed:
The secondary step guides the secondary screws of an RC by the astigmatism of the field stars, in the guidance panel and on the large display.

What was done and why:

- **Error quantity:** `FieldBalance` fits a pattern to the field stars of one picture: a part that grows with the square of the distance (the design), a part that grows with the distance (the imbalance) and a part that is the same everywhere. Only the imbalance is the error, as a share of the stars' radius with a 95 % uncertainty. Astigmatism that is the same everywhere is therefore never an instruction.
- **Screw calibration:** its own `AnalysisMode.Field` for the secondary, saved in the profile next to that of the primary. It fits both sides of focus. The shadow's offset is not used.
- **Old pictures:** the user taps Done after each turn. Every picture begun before that is dropped, and an instruction needs two later pictures that agree. A turn without Done is noticed by the change of the pattern, and the measurement starts over. The app says "Don't turn a screw now" until the next measurement is ready, then plays the step sound.
- **Small turns:** a turn between 1/32 and 1/16 is halved, so that it reads "a tiny amount". The display rounded it up to 1/16, and in the simulation the user then went from screw to screw without end (up to 41 turns). After each measurement the largest turn is shown, not the screw of the turn before.
- **Verdict:** 0.9 % is the largest useful uncertainty. More pictures lower the uncertainty further, but an error that is not clearly over that limit does not end the verdict. The app says "balanced", not "collimated".
- **Changing the step:** Secondary Step is offered when the primary step is done and the camera gives pictures of the whole sensor; Primary Step leads back. Leading through both steps is issue 15.
- Results of the secondary step are not in the history or in recordings yet.

Tests: closed loops from six starting errors with seeing and noise, by hand and with a mount, two of them with the same astigmatism everywhere, one of those balanced from the start. Sixteen more starting errors were tried once and took 2 to 8 turns. `SctSessionWithDevicesTests.FollowingTheAppCollimates` (-9, -7, 90) failed once in a full run (it saw the "Doubtful" panel) and passed in the next full run and in four runs by itself. The cause was not found; no failure was seen in the code before this change either, in one full run and four runs by itself.

**Needs manual verification** (`Coaxis.App` was not built here):

- The app builds, and its XAML loads.
- With the RC simulation: finish the primary step, tap Secondary Step, calibrate the screws, follow the instructions with Apply to "The field stars are balanced", then go back with Primary Step.
- The Secondary Step and Primary Step button in the guidance panel and on the large display, and that the row of buttons still fits.
- The large display in this step: "Off balance", "Field not measured", "Balanced", and Done with a real camera.
- "Measure field stars" under Camera is on and greyed out during the step.
- The new texts in the status panel and in the help under Telescope Profiles.
- On a real RC: whether the limit of 0.9 %, the size of the turns and the time for a measurement are right.

30/12/2026, comment:
Review. Checked against the acceptance criteria, the cited spec stories and every rule of `CODING_STANDARDS.md`.

Found and fixed:

- **Endless instructions (criteria 1 and 2):** near the end the app could lead from screw A to B to C and round again. "A tiny amount" (1/64 turn) changes the imbalance of the simulated RC by 1.3 %, so such turns can leave up to about 0.8 %, but the app went on until less than 0.63 % was left. The number of turns depended on thread timing: up to 10 in 24 sessions with the code before this review, up to 20 in 24 sessions with the first fixes of this review, which did not touch this. The closed-loop tests therefore failed now and then ("13 turns"). Now an error under the limit of 0.9 % counts as balanced, and the verdict still ends at 1.26 %. An error that is not much larger than its uncertainty is measured for longer before a turn is asked for, and so is the verdict. After that: at most 5 turns in the 34 sessions that got a result, and none for the telescope that is balanced from the start. The tests now allow 8 turns instead of 12, and up to 1.5 % left instead of the smaller of that and twice the uncertainty.
- **Old instruction (story 37):** when the field stars could no longer be measured (too few, or the camera failed), the last instruction or verdict stayed without end. Now three such pictures in a row end it, and the app says why.
- **Done after a turn that was noticed (criterion 3):** when a picture taken during a turn showed the change, the instruction went away and Done with it, so that a picture from during the turn could count. Done now stays until it is tapped or the field is balanced, with a hint that says what to do.
- **Settings:** the title said "Collimation (Coarse)" while its buttons calibrated or cleared the screws of the secondary. It now says "Collimation (Secondary Step)".
- A private property stood among the fields of `ScopeSession.Secondary.cs`.

Not fixed: `SctSessionWithOneDeviceTests` (8, 7, 130, with a mount) and `SctSessionTests` (-9, 5, 40) failed once in the first of four full runs because they saw the "Doubtful" panel, as the implementer saw with another case. They passed in the other three full runs. The cause was not found. The changes here do not touch what an SCT session does.

The build has no warnings. The last two full runs passed (1681 tests each, without WindowsOnly).

**Needs manual verification**, besides the list above (`Coaxis.App` was not built here):

- With a real camera: Done stays while a turn is noticed, the new hint fits in the guidance panel and on the large display, and the title in Settings changes with the step.
- On a real RC: whether 0.9 % is a good point to stop, and whether the longer measurement of small errors is not too slow.
- `SctSession*` tests on the Windows gate: whether the "Doubtful" panel appears there too.

31/12/2026, comment:
Checked in the app window: build of e8cd22f, simulated star, Windows 10.
- Works: the calibration of the secondary screws, the instructions and "The field stars are balanced". Before e8cd22f the step never ended with the motor focuser; see ticket 13.
- Not checked: a real star.
