# 17: Rotate the drawing of the screws

**What to build:** The user turns the drawing of the screws until it matches the telescope.

- Settings has a Rotate button under the drawing of each mirror. Each press turns that drawing 30 degrees clockwise, one clock hour; after 12 presses it is back where it started.
- The secondary and, for an RC, the primary each have their own angle.
- The angles are saved in the telescope profile. A profile without them loads with the present drawing: A at 10 o'clock.
- Every drawing of that mirror follows: Settings, the guidance panel, the screw calibration and the large display.
- Only the drawing turns. The letters stay upright, B and C still follow A clockwise, and the arrow still shows clockwise for tighten. Screw calibrations, instructions and amounts do not change.
- The help topic on calibrating the screws explains the button.

Spec: `.scratch/coaxis/spec.md`. The spec does not have this yet; the user asked for it on 29/12/2026 (Q62).

**Blocked by:** 06, 07

**Status:** ready-for-agent

- [ ] Tests cover saving and loading both angles, a profile file without them, a damaged value, and 12 presses.
- [ ] A test shows that turning the drawing leaves the screw calibration and the instructions as they were.
- [ ] A screen reader hears what the button does and where screw A is now.
- [ ] Needs manual verification: turn both drawings of an RC profile, restart the app, and compare Settings, the guidance panel and the large display, by day and at night.
