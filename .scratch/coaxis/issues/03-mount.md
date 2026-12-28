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
