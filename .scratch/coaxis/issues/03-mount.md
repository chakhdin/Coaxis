# 03: Connect a mount through ASCOM or Alpaca

**What to build:** The user picks an ASCOM or Alpaca mount, connects, runs the mount calibration and can recentre the star. The Celestron Wi-Fi driver is removed; the simulated mount stays.

- Implement the existing mount-controller interface. Use the driver's reported axis rates; when the driver cannot move an axis at a rate, say so and offer pulse guiding only if the driver supports it.
- Sidereal tracking stays on while the star is being observed.
- The mount calibration becomes invalid after a change of pier side or a large move in declination, and the app asks for a new one.
- Losing the connection stops guidance on moves and shows the reason.
- Before building on it, check whether a 64-bit app can use older 32-bit ASCOM drivers. Write the result in the docs, with the official source.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 02

**Status:** ready-for-agent

- [ ] Tests with a fake driver cover connect, move, stop, a driver without axis moves, a refused command and a lost connection.
- [ ] Session tests cover the calibration, and its becoming invalid after a pier-side change and after a declination move; the declination limit is a named constant with its reason.
- [ ] Nothing of the Celestron driver remains in the code, the interface or the help.
- [ ] The note on 32-bit drivers is in the docs.
- [ ] Needs manual verification: connect to an ASCOM simulator and an Alpaca simulator, calibrate, recentre, disconnect.
