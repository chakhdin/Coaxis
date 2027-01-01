# 20: Do not lead round the screws near the end

**What to build:** Close to the limit of what can be measured, the guidance leads to "Collimated" in a few turns, instead of going round the three screws in steps of 1/16 turn.

- This holds for an SCT and for the primary step of an RC, which share the code. The secondary step already has its own rule (ticket 14) and does not change.
- "Collimated" does not come earlier than the finish rule of ticket 09 allows, and the remaining error is still shown.
- The app still prefers tightening while the error is large.

What was seen: in ticket 12, the worst of six simulated starts took 58 turns before "Collimated". The closing comment there gives the cause as amounts rounded to 1/16 turn together with the preference for tightening. Check this first.

How ticket 14 solved it for the secondary: a turn between 1/32 and 1/16 is halved and reads "a tiny amount", an error under the limit counts as good, and an error not much larger than its uncertainty is measured for longer before a turn is asked for. Whether this fits here is for the implementer to decide.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 09, 12

**Status:** needs-verification

- [x] A test that fails before the change shows the endless turns.
- [x] The closing comment gives the number of turns before and after for at least 20 simulated starts, for an SCT and for the primary of an RC. None goes round the three screws more than once with turns of 1/16 or less.
- [x] The tests of tickets 09, 10 and 12 pass unchanged, or the closing comment says why one had to change.
- [ ] Needs manual verification: the last turns of a simulated session in the app, and on a real star.

## Comments

31/12/2026, comment:
- More data: with e8cd22f the motor focuser gives an RC a smaller star (a radius of 65 instead of 82 pixels in the simulation), so 1/16 turn is a larger share of it. Primary step, 12 simulated starts: 61 turns in all and 8 at most before, 90 in all and 32 at most after. All ended with less than 0.4% coma. In the app window: 15 and 24 turns.

01/01/2027, closed:
Near the end the guidance no longer goes round the three screws. In the simulated starts below it reaches "Collimated" in at most 8 turns, for an SCT and for the primary step of an RC.

**Cause:** as ticket 12 supposed. A screw turned a little too far was made up for by tightening the two others, each rounded up to 1/16 turn. Tightening all three screws by the same amount changes nothing, so the error came back.

**What changed**
- Near the end the app chooses the screws that need the least turning, also when one must be loosened. "Near the end" means that every turn would be named 1/16 or less, and that the error is under twice the largest useful uncertainty (5.2 % in Coarse, 17 % in Fine). Otherwise tightening is preferred as before.
- The limit on the error is needed because a screw calibration that no longer fits can make the turns for a large error small. Without it, `AWrongCalibrationIsNoticed("weak")` failed.
- The check of the screw calibration (`CalibrationMonitor`) expects the same turns as the instructions.
- The finish rule, the shown error and the secondary step are unchanged. The help says that a screw may be loosened near the end.
- The rules of ticket 14 were not taken over. Halving small turns was tried on the solver alone and gave no clear gain; measuring longer was not tried.

**Turns before "Collimated"**, for the same 24 starts of each kind, without a mount, some with a motor focuser. For the RC this is the end of the primary step.
- SCT before: 4 18 7 15 3 9 9 3 3 10 6 11 9 9 3 3 9 4 6 15 5 5 5 5 (176 in all, 18 at most)
- SCT after: 4 5 6 6 3 8 7 3 3 5 6 5 8 7 3 3 5 5 7 6 8 4 5 5 (127 in all, 8 at most)
- RC before: 3 4 10 9 6 9 4 4 12 4 2 6 8 6 6 6 8 1 7 4 2 11 11 12 (155 in all, 12 at most)
- RC after: 3 5 5 8 6 4 4 4 8 4 3 6 7 4 4 6 5 1 7 4 2 7 3 6 (116 in all, 8 at most)
- More than once round the screws with turns of 1/16 or less: 6 SCT and 5 RC starts before, none after. The real error left was at most 0.3 % (SCT) and 0.9 % (RC).
- One RC start was replaced by another, before and after: the star lost its shadow in the screw calibration, so it never came to an instruction. This is not part of this ticket.

**Limits**
- It is rare now, not impossible. In a fast test of the solver alone, with 20000 random starts for each of three telescopes, 18 to 20 % went round more than once before (16 times at most), and less than 0.11 % after (twice at most).
- One SCT start loosened, tightened and loosened the same screw by 1/16 before it went on to tiny amounts.

**Tests**
- New: `SmallTurnsDoNotGoRoundTheScrews` and `OnlySmallTurnsLoosen`, and two more starts each for the SCT and RC sessions. The whole sessions now also fail when they go round more than once. Without the change, the first test and five of these sessions failed.
- The existing cases of tickets 09, 10 and 12 pass with their expectations unchanged.
- `LargeDisplayTests.InstructionsLeadToCollimated` (ticket 07) had to change: it allowed no loosening at all, and now allows it for turns of 1/16 or less.

**Needs manual verification**
- In the app with the simulated star, SCT and RC primary step: the last turns lead to "Collimated" without going round the screws, and "Loosen" with 1/16 turn or "a tiny amount" reads well in the guidance panel and on the large display.
- The changed paragraph in the help on the instructions.
- On a real star: the last turns, and that no screw ends up loose.

01/01/2027, comment:
Review of 35687d0. The acceptance criteria that can be checked here are met; spec stories 31, 35, 46 and 47 and the coding standards were checked. The counts of turns in the closing comment were not measured again; the session tests for SCT and RC pass.

**Fixed**
- A good screw calibration could be doubted near the end. Where a small error begins to count as near the end, the noise decides whether the app says to loosen one screw or to tighten the two others. The check of the screw calibration (`CalibrationMonitor`) knew only the choice for its own reading, so it could take a turn made as told for an unexpected one. In 240000 simulated single turns with a right screw calibration there were 174 such doubts, against 13 before ticket 20. It now accepts both choices there, and there are 13 again. The instructions themselves do not change. New test: `ATurnOfTheOtherChoiceOfScrewsIsNormal`; two of its four cases fail without the fix.
- `SessionUser`: two comments said "since the last screw calibration", but the turns are not forgotten then.
- "Round" has its own meaning in the glossary, so the tests now count laps of the screws (`SmallLaps`).

**Not fixed:** nothing. The list under "Needs manual verification" above stays as it is.
