# 06: Telescope type and screws per mirror

**What to build:** The profile knows which telescope it belongs to. The user chooses SCT or RC when creating it.

- For an RC the app asks whether the focuser moves with the primary screws, and whether a reducer or flattener is fitted. "I don't know" is allowed for both. A fitted or unknown corrector shows that results are less certain.
- A screw belongs to a mirror: secondary for an SCT, primary or secondary for an RC. A screw calibration is stored per mirror and per kind of measurement.
- The app shows where screws A, B and C are as the user looks at that mirror.
- Existing profiles load as SCT, with their screw calibration on the secondary.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 02

**Status:** ready-for-agent

- [ ] Tests cover saving and loading both types, separate calibrations for each mirror, and an existing profile file.
- [ ] Changing the telescope type of a profile with screw calibrations asks first and removes those that no longer apply.
- [ ] The SCT flow works as before.
- [ ] Needs manual verification: create an SCT and an RC profile and restart the app.
