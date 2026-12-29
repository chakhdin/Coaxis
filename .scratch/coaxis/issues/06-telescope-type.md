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
- [ ] Needs manual verification: create an SCT and an RC profile and restart the app.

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
