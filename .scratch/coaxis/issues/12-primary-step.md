# 12: RC primary step

**What to build:** An RC owner removes coma from the star in the centre of the field by adjusting the primary mirror, with live guidance as on an SCT.

- Includes the screw calibration of the primary.
- Shadow offset alone is not coma: a mechanically offset secondary also shifts the shadow. The app compares both sides of focus where it needs to separate the two.
- If the focuser moves with the primary screws, the app takes the resulting star shift into account.
- Before the first turn it warns never to touch the secondary's central screw or the spider.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 07, 09, 11

**Status:** needs-verification

- [x] Measurement tests on rendered stars recover a known coma, with noise and seeing, and do not report coma for an offset secondary alone.
- [x] A closed-loop session test brings coma below the measurable limit from several starting errors.
- [x] SCT guidance is unchanged.
- [ ] Needs manual verification: the primary step in the app with the RC simulation.

## Comments

30/12/2026, closed:
An RC profile now leads through the primary step: screw calibration of the primary, comparison of the two sides of focus, and live guidance until the coma is too small to measure.

**How it works**
- After the screw calibration the app measures the star on one side of focus, asks for the other side (the motor focuser or the simulated star goes there by itself), and measures again. Coma moves the shadow by the same distance on both sides, an offset secondary in proportion to the ring and to opposite sides (`SecondaryOffset`). Before that there are no instructions and no verdict.
- The result is kept with the screw calibration and turns with the picture. From then on the reading is called "Coma", its uncertainty includes that of the comparison, and one screw calibration fits both sides of focus. A new screw calibration needs a new comparison. In air that is too poor the comparison waits.
- During the screw calibration the app measures how far each screw moves the star (`StarShift`). A turn that would move the star out of the picture is given in part, and then the app asks to recenter the star.
- "Never touch the secondary's central screw or the spider" is shown from before the first turn and with every instruction of an RC.
- The simulated RC star moves with the primary screws when the profile says that the focuser does. The factor is chosen to be seen, not measured on a telescope.

**SCT guidance**: the comparison, the limit on turns and the warning apply to the primary of an RC only. The existing SCT session tests pass with their expectations unchanged.

**Run time of the tests**
- Whole sessions side by side ran into their 60 s limits: the garbage collector stopped all threads for about 40% of the time. The median, the ray profiles, the circle fit and the RC renderer now allocate far less; 40 rendered stars gave the same checksum before and after.
- `Coaxis.Core` is now optimised in Debug builds too. To step through it, build with `-p:Optimize=false`.
- The session tests run one body per two logical processors, and the time limit starts when the body does.
- All three test projects side by side take 74 to 84 s in the Linux container (151 s with 13 failures before). The time on the Windows gate was not measured.

**Seen, not changed**
- Close to the limit of what can be measured, the guidance can go round the three screws in steps of 1/16 turn before it says "collimated": 58 turns in the worst of six simulated starts. It comes from amounts rounded to 1/16 turn and the preference for tightening, in code that SCT guidance shares, so it needs its own ticket.
- Accuracy is shown in simulation only, not on a real RC.

**Needs manual verification**
- The whole primary step in the app with the RC simulation: calibration, comparison, instructions, "Collimated".
- The button "Go to the Other Side" / "It's on the Other Side" appears only while the comparison waits for it, in the guidance panel.
- With "focuser moves with the primary screws" answered Yes: the star moves with each turn, "Only turn this far…" and "Recenter the star" can be read on the large display.
- The warning about the central screw and the spider fits in the panel and on the large display, also together with the one about a reducer.
- The new paragraphs in the help on telescope profiles.
- The tests stay within the 180 seconds of the Windows gate.

30/12/2026, comment:
Review: the criteria that can be checked without Windows and the cited behaviour are met, and SCT guidance is unchanged. Findings:

**Fixed**
- A turn of less than 1/16 was given in full when it would move the star out of the picture, although recentering would have made room for it. The app now asks to recenter the star first (`StarShift.Limit`, with a test).
- After the screw calibration was removed, the side of focus measured for the comparison was kept, so "Defocus the Star" still went to the other side. It is now forgotten (with a test).
- The help said that the arrow on the image points to the thin side of the ring. On an RC it shows the coma alone after the comparison; the help now says so.
- `AReplayGivesTheSameVerdict` failed now and then: in 2 of 6 runs of all view model tests, and in 1 of 6 runs of the test alone. The recording had too few frames after the last turn to replace the earlier readings, and once the live uncertainty was not known yet. The test now records longer and waits for the uncertainty. Since then it passed 12 of 12 runs, 4 at a time, and the full run. In 6 runs on the commit before this issue it did not fail, so the new speed of the tests may have made it more likely.
- Comments: "calibration" on its own where the glossary asks for "screw calibration", and a test summary that named a case it did not have.

**Not fixed, needs manual verification**
- Run time on the Windows gate: the view model tests took between 39 and 101 s here from run to run, more than the 74 to 84 s noted above. Check that the gate stays within its 180 seconds.
- `Coaxis.App` was only read, not built. The list above still applies.

31/12/2026, comment:
Checked in the app window: build of e8cd22f, simulated star, Windows 10.
- Works: the questions about the telescope in Settings, the warning about the central screw, the screw calibration, the comparison of both sides of focus with the motor focuser, the instructions and the large display. The primary step ended with a coma of 0.2% ± 0.4%.
- It took 15 and 24 turns in two runs with the motor focuser; see ticket 20.
- Works without a motor focuser, with "Yes" for a focuser that moves with the primary screws and the simulated mount calibrated. Automatic recentering was not seen, because the simulated star did not move.
- Not checked: a real star, and the Telescope Profiles topic of the help.
