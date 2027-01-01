# 06: Telescope type and screws per mirror

**What to build:** The profile knows which telescope it belongs to. The user chooses SCT or RC when creating it.

- For an RC the app asks whether the focuser moves with the primary screws, and whether a reducer or flattener is fitted. "I don't know" is allowed for both. A fitted or unknown corrector shows that results are less certain.
- A screw belongs to a mirror: secondary for an SCT, primary or secondary for an RC. A screw calibration is stored per mirror and per kind of measurement.
- The app shows where screws A, B and C are as the user looks at that mirror.
- Existing profiles load as SCT, with their screw calibration on the secondary.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 02

**Status:** needs-verification

- [x] Tests cover saving and loading both types, separate calibrations for each mirror, and an existing profile file.
- [x] Changing the telescope type of a profile with screw calibrations asks first and removes those that no longer apply.
- [x] The SCT flow works as before.
- [x] Needs manual verification: create an SCT and an RC profile and restart the app.

## Comments

29/12/2026, closed:
A profile now knows which telescope it belongs to: SCT or RC, chosen when it is created and changeable in Settings.

What was done:
- For an RC the app asks whether the focuser moves with the primary screws, and whether a reducer or flattener is fitted. Both start at "I don't know".
- With a reducer or flattener fitted or unknown, the guidance panel says that results are less certain.
- A screw calibration belongs to a mirror. The profile keeps one per mirror and kind of measurement.
- Settings shows where screws A, B and C are on each mirror: the secondary from the front, and for an RC also the primary from behind (drawn with the focuser in its middle). The guidance drawing and texts follow the mirror.
- Files saved before this load as SCT with their calibration on the secondary. The JSON of an SCT is unchanged.
- Help and README are updated.

Key decisions:
- An RC is guided on its primary only for now. Every measurement the app has today uses the star in the centre, and the spec forbids using the shadow offset for the secondary step. Ticket 14 adds the secondary with its own measurement; the profile can already hold its calibration.
- So a change of type removes the calibrations of the mirror that the new type does not adjust by the centre star: SCT to RC removes those of the secondary, RC to SCT those of the primary. The app asks whenever the profile has any screw calibration. Changing only the two answers never asks.
- On an RC, "Collimated" comes with the text that this alone does not prove that an RC is collimated. The primary step itself is ticket 12.
- The answer about the focuser is only stored; ticket 12 uses it.
- The first profile, My Telescope, is made without asking and is an SCT. An RC owner changes it in Settings.

Checked on Linux: `Coaxis.sln` builds without warnings, and all its tests except the Windows-only ones pass (Core 896, Cameras 129, ViewModels 288). The C# of `Coaxis.App` was compiled against the WinUI references with stand-ins for the XAML fields; its XAML has not been compiled and the app has not been run.

**Needs manual verification** (Windows):
- `Coaxis.App` builds and starts.
- Create an SCT and an RC profile, with different answers for the RC, and restart the app: types and answers are kept.
- New Profile dialog: the two questions appear only for an RC, the lists open and can be used, and the dialog fits a 1366 x 768 screen.
- Settings, Telescope: the same lists, and one drawing for an SCT, two for an RC. Look at both themes and a narrow window.
- Change the type of a profile with a screw calibration: the app asks; after Cancel the list shows the old type again; after Change the screws are uncalibrated.
- Simulated star with an RC profile: the screw calibration speaks of the primary, seen from behind, and its drawing has the inner circle. The line about the reducer or flattener appears and disappears with the answer.
- Simulated star with an SCT profile: calibration and guidance as before.
- An existing profile from an earlier version still has its screw calibration.
- Help topics "Calibrating the Screws" and "Telescope Profiles".

29/12/2026, comment:
Review. Every acceptance criterion and stories 1, 3, 4, 5 and 21 are met in the code. There were no bugs in saving, loading or changing the type.

Found and fixed:
- Primary drawing: the arrow around a screw crossed the circle of the focuser. The circle is smaller now.
- New Profile dialog: with the questions about an RC it could be longer than a small window, without a way to scroll. It scrolls now.
- Help, Getting Started said "Only ever adjust the secondary screws", which is wrong for an RC. It now says this of an SCT and points to Telescope Profiles for an RC.
- The note under Telescope in Settings said "calibrations"; it now says "screw calibrations", as in the glossary.
- The new enums that are saved in the profile now name their JSON converter, like the other saved ones. The file is the same.
- Comments that still spoke of the secondary only, or of all calibrations of the telescope, and one test summary, now say what the code does.

Not changed, for ticket 15:
- On an RC the guidance title and the status still say "Collimated" when the centre star is good; only the text below the title says that this does not prove collimation. Story 48 (both steps in one round) belongs to that ticket.

Checked on Linux: `Coaxis.sln` builds without warnings, and all tests except the Windows-only ones pass (Core 896, Cameras 129, ViewModels 288). The changes in `Coaxis.App` were only read, not compiled.

**Needs manual verification** (Windows), besides the list above:
- New Profile dialog with RC chosen, in a low window: it scrolls, and the name can be typed at once.
- Drawing of the primary screws, large and small: the arrow does not touch the inner circle.

29/12/2026, comment:
Window check results.
Setup: Windows 10, ASCOM Platform 7.1.3 with OmniSim, and the simulated star. No real telescope, camera or focuser was used.

Work:
- `Coaxis.App` builds and starts.
- An SCT and an RC profile, made in the New Profile dialog, are kept after a restart, the RC with its answers.
- The two questions show only for an RC. The dialog fits 1366 x 768, and 720 x 440.
- Changing the type of a profile with a screw calibration asks. Cancel keeps the old type; Change leaves the screws uncalibrated.
- RC: the screw calibration speaks of the primary, seen from behind. The arrow does not touch the inner circle, and the line about the reducer or flattener shows.
- SCT: calibration and guidance up to "Collimated".
- Settings: one drawing for an SCT, two for an RC, by day and at night.

Not checked: a profile file from an earlier version, Settings in a narrow window, the help topics.

31/12/2026, comment:
Checked in the app window: build of 9a542ec, Windows 10, 100% scaling, simulated star.
- Works: a profile file written with the Core library of 876e446, the first version. Both profiles are there, and the screw calibration is kept. After the side of focus is chosen, the app asks whether the camera has moved and says that the screws were calibrated before it asked for the side. After "It Hasn't Moved" it guides with that calibration.
- Works: Settings in a window 884 wide, scrolled from top to bottom. Nothing is cut off or overlaps.
- Works: all ten help topics show every paragraph.
