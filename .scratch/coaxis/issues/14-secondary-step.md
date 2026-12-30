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
