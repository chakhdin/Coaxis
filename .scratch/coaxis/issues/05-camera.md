# 05: Use a camera through ASCOM or Alpaca

**What to build:** The user picks an ASCOM or Alpaca camera and gets the same live star and guidance as with a native ZWO camera.

- Implement the existing frame-source interface. Exposure, gain and region follow what the driver reports.
- Colour sensors give a usable brightness image.
- A slow camera never makes the app lag behind: only the newest frame counts.
- A disconnected camera gives a clear message, and old guidance disappears.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 02

**Status:** needs-verification

- [x] Tests with a fake driver cover start, settings outside the driver's limits, a camera without gain control, a failed exposure, a disconnection and a colour sensor.
- [x] The app picks exposure and gain with this source as it does with a native ZWO camera, and the user can override them.
- [ ] Needs manual verification: live picture from an ASCOM camera simulator and an Alpaca one.

## Comments

28/12/2026, closed:
A camera can now be used through ASCOM (COM) or Alpaca (network), picked in the Camera panel. ZWO and USB cameras work as before.

What was done:
- `AscomFrameSource` (with `AscomCamera`) implements the frame-source interface on top of `IAscomDevice`, one exposure after the other. Exposure range, gain and sensor size come from the driver.
- `AlpacaDevice` gets pictures in Alpaca's binary form (ImageBytes), or in JSON from servers without it. `ComDevice` reads the arrays of COM drivers.
- Camera panel: ASCOM's own Chooser, an Alpaca search or address, and a way back to a ZWO or USB camera. The choice is remembered.
- Colour sensors: blocks of pixels cover whole filter patterns, so that the pattern averages out. 2x zoom is offered only where that still holds. Sensors with all colours in each pixel give the average.
- When any camera fails, the old instructions, the collimated state and the measurements now disappear. Before, instructions stayed on screen under the message.
- Help, README, privacy policy and the note on 32-bit drivers are updated.

Key decisions:
- Only the newest frame is kept. A frame taken with settings that have since been replaced is dropped; otherwise auto exposure would correct twice with a slow camera.
- Gain is the driver's own number, treated as 0.1 dB steps like ZWO's. If a driver uses other units, auto exposure still gets there by measuring again, in more steps. A list of gains is used when its names hold numbers ("ISO 800"); otherwise the gain stays as set in the driver.
- A lost connection, or no answer in time, is tried again every 3 seconds. Three failed exposures in a row end the frames with the driver's reason, without a retry.
- A driver that refuses to read a part of the sensor is read whole, and the app cuts out the middle.
- The choice belongs to this PC, like the mount, not to a telescope profile. Another camera drops the active profile's mount calibration, puts the screw calibrations in doubt and ends a running screw calibration.
- Finding the star after a mount move now waits longer when the camera is slow. Before, it gave up after about 3 seconds.
- Device Hub does not serve cameras, so for a 32-bit camera driver the message suggests ASCOM Remote. This follows from ASCOM's documentation and has not been tried.

Known limit: after "Done" in the screw calibration, one frame that was exposed during the turn can still count among the ten samples. This matters most with slow cameras.

Checked: `Coaxis.sln` builds without warnings, and all its tests except the Windows-only ones pass (Core 886, Cameras 123, ViewModels 275). `Coaxis.App` was only read, not compiled. No real driver or simulator has been used.

**Needs manual verification** (Windows):
- `Coaxis.App` builds and starts.
- ASCOM camera simulator: Choose ASCOM Camera opens the Chooser in front of the app; live picture, auto exposure, exposure and gain by hand, zoom.
- Alpaca camera simulator: found by the search and by a typed address; the same checks. Note the frame rate.
- The picture is not turned or mirrored compared with the simulator's own.
- A colour simulator (RGGB and full colour) shows an even picture without a pattern.
- Close the simulator during the live picture: the message appears, the instructions disappear, and the picture comes back once it runs again.
- Restart the app: the picked camera starts by itself. Use ZWO or USB Camera goes back.
- An older 32-bit camera driver gives the ASCOM Remote message, and works that way.
- Camera panel: the new section in both themes and in a narrow window; it is hidden with the simulated star; typing in the address box does not move the mount.
- The help topic "Getting Started".

28/12/2026, comment:
28/12/2026, review:
Checked against every criterion, stories 8 to 11 of the spec and the coding standards.

Found and fixed, each with a test that fails without the fix:
- A camera with a list of ISO values (such as a DSLR) could keep auto exposure from settling: it asked for an ISO between two entries, and the picture became too bright and too dark in turn, or a wide step was never taken. The app now picks an ISO that the camera has and adjusts the exposure to match.
- Such a camera also got a zoom slider with zooms that do not exist. It now offers 1x and 2x, like the other cameras that zoom by cropping.
- A driver that tells its gain but refuses to set it could never be used: the app reported a failed connection and tried again for ever. It now counts as a camera without gain control and gives a picture.
- With a driver that answers only when the exposure is over, the app waited for the length of the exposure a second time. That halved the frame rate and gave frames a time that was too late.

Checked: `Coaxis.sln` builds without warnings, and all its tests except the Windows-only ones pass (Core 892, Cameras 129, ViewModels 276). `Coaxis.App` was only read, not compiled.

Not fixed:
- If one step of a driver's gain is much more than 0.1 dB, auto exposure may keep changing on a faint star. In a rough simulation this happened only at 0.2 dB per step, for 4 of 50 brightnesses. The driver does not tell its unit. Auto exposure can be turned off.
- After "Done" in the screw calibration, one frame that was exposed during the turn can still count among the ten samples, as noted above.
- A camera that needs more than 1.5 seconds per picture gets no seeing rating, because frames that far apart are not compared.
- The last criterion (live picture from both simulators) needs Windows.

**Needs manual verification** (Windows), besides the list above:
- Auto exposure settles on a faint star with a camera whose gain is not in 0.1 dB steps.
- A camera with ISO values shows the 1x and 2x choice, and auto exposure settles.
- Screw calibration with exposures of a second or more gives a usable result.
- Guidance with a camera that needs more than 1.5 seconds per picture, without a seeing rating.

28/12/2026, comment:
Simulator results.
Setup: Windows 10, ASCOM Platform 7.1.3 with OmniSim, and a test Alpaca server with a star camera that follows the simulated mount and can fake faults. No real mount or camera was used.

Work:
- Live picture from an ASCOM (COM) and an Alpaca camera.

Found and fixed: while ASCOM's Chooser is open, no other device can be picked (see 03).

Not checked: colour simulator, orientation of the picture, cameras with ISO values, gain by hand, screw calibration with long exposures, ASCOM Remote, a real camera.
