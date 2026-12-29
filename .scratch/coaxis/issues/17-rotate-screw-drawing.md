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

**Status:** needs-verification

- [x] Tests cover saving and loading both angles, a profile file without them, a damaged value, and 12 presses.
- [x] A test shows that turning the drawing leaves the screw calibration and the instructions as they were.
- [ ] A screen reader hears what the button does and where screw A is now.
- [ ] Needs manual verification: turn both drawings of an RC profile, restart the app, and compare Settings, the guidance panel and the large display, by day and at night.

## Comments

29/12/2026, closed:
Settings has a Rotate button under the drawing of each mirror. Each press turns that drawing one clock hour clockwise; 12 presses bring it back.

What was done:
- The secondary and the primary each have their own angle, saved in the telescope profile as `screwDrawings`, in degrees. A profile without it has screw A at 10 o'clock, as before.
- Settings, the guidance panel, the screw calibration and the large display all draw from that angle. The letters and the arrow stay upright.
- Below each drawing Settings says where screw A is ("Screw A is at 11 o'clock"). For a screen reader the button is called "Rotate the drawing of the primary screws" (or secondary), with the place of screw A as its help text; the line below the drawing is a live region, so a press should be read out.
- Help: "Calibrating the Screws" explains the button, and "Telescope Profiles" and the note in Settings name the drawings among the things a profile keeps.

Key decisions:
- A damaged angle (not a number, or not one of 0, 30 ... 330) becomes 0. The rest of the profile and the other angle are kept, because a drawing is not worth losing a screw calibration for.
- The angles stay when the type of telescope changes, so an RC that is an SCT for a while finds its primary drawing as it was.
- Turning the drawing does not touch the measurements, the screw calibration, the instructions or a replay.
- The spec was not changed; this ticket is still the only description of the button.

Checked on Linux: Coaxis.sln builds without warnings, and all tests except the Windows-only ones pass (Core 1008, Cameras 129, ViewModels 382). Coaxis.App was only read, not compiled.

**Needs manual verification** (Windows):
- Coaxis.App builds and starts.
- Turn both drawings of an RC profile, restart the app, and compare Settings, the guidance panel (screw calibration and instructions) and the large display, by day and at night.
- Turn a drawing while the guidance panel shows instructions: the small drawings beside them turn at once.
- Switch between two profiles with different angles: the drawings follow.
- With the screw to turn at 3 o'clock, the arrow reaches slightly past the circle of the drawing (calculated: 6% of its radius). It must not be cut off or touch anything, small and large, for Tighten and Loosen. For the primary it must not touch the inner circle at any hour.
- Settings in a narrow window: the button and the line about screw A fit under both drawings.
- Narrator: on the button it says what the button does and where screw A is; after a press it says the new place, once.
- Help topic "Calibrating the Screws".
