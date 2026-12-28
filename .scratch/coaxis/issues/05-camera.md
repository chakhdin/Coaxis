# 05: Use a camera through ASCOM or Alpaca

**What to build:** The user picks an ASCOM or Alpaca camera and gets the same live star and guidance as with a native ZWO camera.

- Implement the existing frame-source interface. Exposure, gain and region follow what the driver reports.
- Colour sensors give a usable brightness image.
- A slow camera never makes the app lag behind: only the newest frame counts.
- A disconnected camera gives a clear message, and old guidance disappears.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 02

**Status:** ready-for-agent

- [ ] Tests with a fake driver cover start, settings outside the driver's limits, a camera without gain control, a failed exposure, a disconnection and a colour sensor.
- [ ] The app picks exposure and gain with this source as it does with a native ZWO camera, and the user can override them.
- [ ] Needs manual verification: live picture from an ASCOM camera simulator and an Alpaca one.
