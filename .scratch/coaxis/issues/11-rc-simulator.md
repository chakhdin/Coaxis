# 11: RC simulator with two mirrors

**What to build:** The simulated star can be an RC telescope: a field of stars whose shapes follow the tilt of both mirrors. It serves learning indoors and the tests of the following tickets.

- Each mirror changes both coma and the balance of astigmatism over the field, as described in `docs/research/rc-collimation.md`. State the model and its simplifications in the docs.
- Turning a simulated screw of either mirror changes the picture. Screw responses can be set.
- It covers both sides of focus, seeing, noise, a mechanically offset secondary, and the same astigmatism over the whole field.
- The existing SCT simulation does not change.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 08

**Status:** needs-verification

- [x] Tests check that coma keeps its direction through focus and astigmatism turns by 90 degrees.
- [x] Tests check that with coma removed on the axis, a tilted secondary still leaves unbalanced field astigmatism.
- [x] The same seed gives the same pictures.
- [x] The user can choose the RC simulation with an RC profile.

## Comments

29/12/2026, closed:
With an RC profile, the simulated star is now an RC telescope: a centre star with eight field stars, whose shapes follow the tilt of both mirrors.

What was done:
- `RcTelescope` holds the optics, `FieldRenderer` draws the stars, and `SyntheticFrameSource` shows them when `Scene.Rc` is set. Exposure, zoom, focus, the simulated mount and the simulated focuser work as for the SCT.
- Each mirror changes both the coma and the point that the astigmatism is balanced around. The secondary moves that point 3.5 times as far as the primary for the same coma, as in the research notes. The order primary, then secondary converges in this model, and the other order diverges.
- It has both sides of focus, seeing for each star by itself, noise, a secondary that sits off the axis, and the same astigmatism over the whole field. The effect of every screw, the field stars and the seed can be set.
- `docs/rc-simulator.md` states the model and its simplifications.

Key decisions:
- There is no new setting. Simulated Star follows the type of the profile in use. When the type changes, the star is replaced, the simulated mount and focuser are disconnected, and the app asks for the side of focus again.
- The wizard and Apply turn the screws of the mirror that is guided now: the primary of an RC. The secondary's screws can be turned in code and tests, but not in the app before ticket 14.
- The astigmatism of an aligned telescope is about five times too strong by default, because the real one could hardly be seen on a picture of this size. Tests can set it.
- The field stars are fainter than the centre star, so that the analysis of a single star finds that one. The app still takes the largest star in the picture; tickets 12 and 13 must not rely on this with a real field.
- Turning a screw does not move the star, as with the SCT. Ticket 12 needs that for a focuser that moves with the primary screws.
- The drawing code of the SCT is unchanged, and its tests against the recorded pictures pass.

Checked on Linux: `Coaxis.sln` builds without warnings, and all 1504 tests except the Windows-only ones pass. They were run in parts, not as one command. `Coaxis.App` was not changed.

Found, not fixed: `FollowingTheAppCollimates` with a simulated mount can fail when the PC is very busy ("Doubtful" seen). The code from before this change does the same: 2 of 12 runs at once failed. Run normally, it passes.

**Needs manual verification** (Windows):
- RC profile with Simulated Star on: nine stars show, and the measured one is the bright star in the centre.
- Calibrate the screws and apply the turns: the shadow of the centre star moves to the middle, and the field stars change as well.
- Simulated focuser on both sides of focus: the long axes of the field stars turn by 90 degrees, and the shadows stay on the same side.
- Change between an SCT and an RC profile with the simulated star on: the picture changes, and the simulated mount and focuser are disconnected.
- The picture is fluent with nine stars, and the new sentences in the note under Simulated Star and in the help topic "Telescope Profiles" read well.

29/12/2026, comment:
Review: checked against the ticket, story 6 and the RC simulator part of the spec's testing decisions (the ticket cites no story by number), the research notes, and every rule of CODING_STANDARDS.md. The four criteria are met. The numbers of the model were compared with source [B] and agree: 1.25 mm and 0.36 mm for 10 degrees, and a design astigmatism of about five times the real one.

Found and fixed:
- A strongly stretched star, as near focus with astigmatism, was cut off at a sharp border instead of fading out. New test.
- A picture that is too large failed with another exception for an RC than for an SCT and than the documentation says. Both now use the same check. New test case.
- The description of SyntheticFrameSource spoke only of a shadow that the screws move; it now covers the RC. A constant stood among the fields. No test.

Tests: the solution builds without warnings, and all 1505 tests that run on Linux pass, in one command.

Not fixed: nothing found that is left open. Coaxis.App is not changed by this ticket and was not compiled. The list under **Needs manual verification** above still stands.

30/12/2026, comment:
Window check. Windows 10, build of 53bb077, simulated star, 100% scaling.

Seen to work:
- An RC profile shows nine stars, and the measured one is the bright star in the center.
- Calibrating the screws and applying two turns ended with "Collimated", at 0.1% ± 0.2%, with the note that the stars away from the center are not checked.
- On the other side of focus the long axes of the field stars are turned by 81 to 95 degrees, measured on the screenshots for the five stars that are stretched by more than 3% and not covered. The shadow of the center star stays on the same side.
- A change between the RC and the SCT profile changes the picture, and the app asks for the side of focus again.
- The picture runs at 4 to 6 frames a second, against 6 to 8 for the SCT.

Not checked: that a connected simulated mount and focuser are disconnected by the change of profile, how the field stars change with a turn, and the new sentences in Settings and help.
