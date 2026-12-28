# 03: Connect a mount through ASCOM or Alpaca

**What to build:** The user picks an ASCOM or Alpaca mount, connects, runs the mount calibration and can recentre the star. The Celestron Wi-Fi driver is removed; the simulated mount stays.

- Implement the existing mount-controller interface. Use the driver's reported axis rates; when the driver cannot move an axis at a rate, say so and offer pulse guiding only if the driver supports it.
- Sidereal tracking stays on while the star is being observed.
- The mount calibration becomes invalid after a change of pier side or a large move in declination, and the app asks for a new one.
- Losing the connection stops guidance on moves and shows the reason.
- Before building on it, check whether a 64-bit app can use older 32-bit ASCOM drivers. Write the result in the docs, with the official source.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 02

**Status:** needs-verification

- [x] Tests with a fake driver cover connect, move, stop, a driver without axis moves, a refused command and a lost connection.
- [x] Session tests cover the calibration, and its becoming invalid after a pier-side change and after a declination move; the declination limit is a named constant with its reason.
- [x] Nothing of the Celestron driver remains in the code, the interface or the help.
- [x] The note on 32-bit drivers is in the docs.
- [ ] Needs manual verification: connect to an ASCOM simulator and an Alpaca simulator, calibrate, recentre, disconnect.

## Comments

28/12/2026, closed:
A mount now connects through ASCOM (COM) or Alpaca (network). The Celestron Wi-Fi driver, its tests, fixtures and texts are gone; the simulated mount stays.

What was done:
- `AscomMount` implements the mount-controller interface on top of `IAscomDevice`; `ComDevice` and `AlpacaDevice` are the two ways to reach a driver. `AlpacaDiscovery` finds Alpaca mounts.
- The mount panel picks a mount (ASCOM's own Chooser, or an Alpaca search or address) and remembers it.
- 32-bit drivers: a 64-bit app cannot load a 32-bit DLL driver, but can use EXE drivers, and 32-bit DLL drivers through ASCOM Device Hub. See `docs/research/ascom-32-bit-drivers.md`.

Key decisions:
- The app uses the driver's nearest speed within a factor of 2.5 (`AscomMount.RateTolerance`). Otherwise it says so, and offers pulse guiding only when the driver supports it and only after the user turns it on.
- Night mode turns sidereal tracking on when connecting and restores it when a driver drops it after a move. Lost tracking stops Keep Centered and is shown.
- A mount calibration stores the declination, the side of the pier and the way of moving. It stops counting beyond 5 degrees of declination (`MountCalibration.MaxDeclinationChange`), on the other side of the pier, or when it was made without a known position. It counts again when the mount comes back. A driver that does not report its side of the pier cannot trigger the pier-side check.
- Picking another mount drops the calibration of the active profile only; other profiles keep theirs.
- After a connection lost during a move, nothing is measured until a stop is confirmed or the app gives up reconnecting.
- Axes are now called RA/azimuth and Dec/altitude; the parity fixtures with those words were changed.
- Slewing to a star is hidden in the star guide, as the spec says; the session code stays.

Not checked: `Coaxis.App` was only read, not compiled. `ComDevice` has never run; its two tests are WindowsOnly. No real driver or simulator has been used.

**Needs manual verification** (Windows):
- `Coaxis.App` builds, and the WindowsOnly tests pass.
- ASCOM simulator: Choose ASCOM Mount opens the Chooser in front of the app; connect, calibrate, recentre, Keep Centered, disconnect.
- Alpaca simulator: found by the search and by a typed address; connect, calibrate, recentre, disconnect. Note whether Windows Firewall asks about the search.
- Without the ASCOM Platform, choosing an ASCOM mount says that it is missing.
- An older 32-bit DLL driver gives the Device Hub message, and works through Device Hub.
- With a simulator: change the side of the pier, and move more than 5 degrees in declination. The app asks for a new calibration.
- Close the simulator while connected, and during a move: the reason shows, guidance pauses during a move, and the app reconnects.
- A simulator without axis moves: pulse guiding is offered, and calibration works with it.
- Mount panel: chosen mount, address box (typing R, Space and arrows there does not move the mount), list of found mounts, warning text and pulse guiding switch, in both themes.
- Star guide: no Sync or Go, and the list, altitude limits and location still show. The help topic "Moving the Telescope" reads well.

28/12/2026, comment:
Review of 7ca718f against this issue, stories 22, 23, 24, 28, 29 and 30, and CODING_STANDARDS.md.

Findings, all fixed:
- Bug: a move could reach the mount after a stop. `AscomMount.MoveAsync` first reads `Tracking`; a Stop or disconnect during that read went out before the move, and the axis kept turning. A move overtaken by a stop is now never sent, and an arrow let go that early shows no error.
- Bug: the same with pulse guiding. A stop during the first pulse did not find the chain of pulses, which then ran on. The chain no longer starts; at most the pulse already sent (0.25 s) ends by itself.
- With Recenter While Collimating on and the tracking lost, a drifting star started one failing recenter after the other. The app now waits until the mount tracks. Recenter by hand still says why it cannot.
- `AlpacaDiscovery.BroadcastTargets` reads this PC's network adapters but had no plausibility test. It is now compared with the address the system's own routing picks.
- Help, "Moving the Telescope": it said that a calibration made with another mount never counts, but only the active profile's is dropped. It also left out that screw instructions come back when the app gives up reconnecting. Both now say what the app does.
- Outdated comments: hand-control rate, socket, axis names in the backlash text.

Left as it is:
- Other telescope profiles keep a mount calibration made with an earlier mount. The app cannot notice this, because a calibration does not store its mount; the help tells the user to calibrate again.

Checked here (Linux): `Coaxis.sln` builds without warnings; all tests except WindowsOnly pass (Core 847, ViewModels 244, Cameras 93). `Coaxis.App`, `ComDevice` and the WindowsOnly tests were only read.

**Needs manual verification**: the list in the comment above still stands. In addition, with an Alpaca simulator:
- Tap an arrow very briefly, many times, also with pulse guiding: the mount always stands still afterwards.

28/12/2026, comment:
Simulator results.
Setup: Windows 10, ASCOM Platform 7.1.3 with OmniSim, and a test Alpaca server with a star camera that follows the simulated mount and can fake faults. No real mount or camera was used.

Work:
- ASCOM (COM) and Alpaca mount: connect, calibrate, recentre, disconnect. Alpaca was found by the search and by a typed address.
- Pulse guiding with a mount without axis moves.
- A change of pier side and a move of more than 5 degrees in declination both ask for a new calibration.
- The app reconnects after a lost connection.
- A 32-bit EXE driver works; a 32-bit DLL driver gives the Device Hub message.

Found and fixed:
- ASCOM's Chooser does not block the app's window, so Connect and the other Chooser could be used while it was open. Until it closes, no device can now be picked and no mount connected. Tested in PanelMountTests, and in the app window with the mount's Chooser, closed by Cancel.
- Night theme: the label above the address box was black on dark red. It is now red in the Mount and Camera panels. The same style applies to the name box in Settings, which was not looked at.

Not checked: connection lost during a move, very brief arrow taps, Device Hub, a PC without the ASCOM Platform, a real mount.
