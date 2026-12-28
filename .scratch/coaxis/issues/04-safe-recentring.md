# 04: Safe recentring

**What to build:** The mount brings the star back whenever it drifts too far, and can never wander off.

- A maximum total distance counts from the last position the user confirmed. A successful recentring does not reset it.
- Recentring stops when the star is lost, or when it moves the wrong way compared with the mount calibration.
- A large Stop button and a keyboard shortcut stop the mount at once in every state, mount calibration included.
- After a stop, automatic recentring stays off until the user turns it on again. The app shows why it stopped.
- Guidance pauses while the mount moves, and says so.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 03

**Status:** needs-verification

- [x] Session tests cover star lost, wrong-way movement, maximum total distance reached by many small moves, and Stop in every mount state. In each the simulated mount ends up stopped.
- [x] A stop command that the driver refuses is repeated and reported; the app never shows the mount as stopped without confirmation.
- [x] No screw instruction is shown while the mount moves.
- [ ] The shortcut works whatever control has the focus.
- [ ] Needs manual verification: Stop button and shortcut with an ASCOM simulator while it recentres and calibrates.

## Comments

28/12/2026, closed:
The mount can no longer wander off, and the user can stop it at any time.

What was done:
- Largest distance: the app's own moves may take the axes at most 2 degrees (net, `Tuning.MaxDistance`) from the last position the user confirmed. A successful recentring does not reset it. An arrow move, Calibrate Mount, Recenter by hand, turning automatic recentring on, a slew and a new connection count as confirming.
- Recentring ends when the star is lost after a move, or moves the wrong way compared with the mount calibration (`RecenterPlanner.Astray`; backlash and overshoot do not count).
- Large Stop button on the picture, and the Esc key. Both stop the mount in every state, mount calibration included.
- After a stop or a failed recentring, automatic recentring stays off, also after a restart, until the user turns it on again. The app shows the reason.
- A stop that the mount does not confirm is reported and repeated every second. Until it is confirmed the mount is never shown as stopped, and no other move is sent.
- Guidance is paused while the mount moves or its stop is not confirmed: no screw instruction, and the panel says why.
- Help and texts updated.

Key decisions:
- Searching for a lost star is only possible at the start of a recentring, never after a move of that recentring.
- A request that is refused before anything moves does not turn automatic recentring off. Neither does a lost connection: it resumes after reconnecting, unless the user stopped it.
- Esc was chosen because Space types a space or presses a button when such a control has the focus. A keyboard hook on the app's own thread sees Esc first. It acts only while the mount moves, and never keeps the key from the control. Space works as before.

Checked: `Coaxis.sln` builds without warnings, and all its tests except the Windows-only ones pass. `Coaxis.App` was only read, not compiled, so the keyboard hook has never run. The checkbox on the shortcut and the focus is therefore left open; tests cover only what Esc does once the app receives it.

**Needs manual verification** (Windows):
- `Coaxis.App` builds and starts.
- Stop button and Esc with an ASCOM simulator while it recentres, calibrates, slews and moves by an arrow.
- Esc stops the mount with the focus in a text box, an open list, a dialog and the star guide. With nothing moving, Esc only does what it normally does there.
- The Stop button is large, does not cover the arrows, and looks right in both themes and in a narrow window.
- After a stop, the reason is shown, automatic recentring is off, also after a restart, and can be turned on again.
- The guidance panel says that it is paused while the mount moves, and Cancel stays available during the screw calibration.
- "Stopping" is shown until the mount confirms, and a driver that refuses the stop gives a warning.
- The help topic "Moving the Telescope".

28/12/2026, comment:
28/12/2026, review:
Checked against every criterion, stories 24 to 30 of the spec and the coding standards.

Found and fixed, each with a test that fails without the fix:
- After a stop, the Mount panel hid every later message. A user who disconnected from a mount that had not confirmed its stop no longer saw that it may still be moving. The panel now shows that warning, and after a stop also a lost tracking or a mount calibration that no longer fits.
- A stop refused by a newly connected mount was not repeated while the app was still repeating one for the mount before.
- A late answer to a stop of the mount before could mark the mount in use as not stopped, for good.
- Recentering or a slew asked for while a stop was still being answered went on when that stop was refused. A slew then moved the mount. Recentering kept "has not confirmed that it stopped" as the reason, also after the mount had stopped.
- A move that lasted longer than planned, because the connection dropped or a stop came late, counted only as planned towards the largest distance. It now counts for as long as it lasted.
- An arrow or recentering asked for right after a reconnection could reach the mount before the stop that the app sends then. It now waits.

Checked: `Coaxis.sln` builds without warnings, and all its tests except the Windows-only ones pass.

Not fixed, because it can only be checked on Windows:
- The first criterion still open (the shortcut works whatever control has the focus). `Coaxis.App` was only read. If Windows refuses the keyboard hook, Esc does nothing and the app does not say so.

**Needs manual verification** (Windows), besides the list above:
- Esc stops the mount with the focus in each kind of control, which also shows that the keyboard hook was installed.
- After a stop that the driver refuses, Disconnect leaves the warning that the mount may still be moving in the Mount panel.

28/12/2026, comment:
Simulator results.
Setup: Windows 10, ASCOM Platform 7.1.3 with OmniSim, and a test Alpaca server with a star camera that follows the simulated mount and can fake faults. No real mount or camera was used.

Work:
- The Stop button and Esc stop the mount; Esc worked in every focus tried.
- A stop that the driver refuses, a lost star and a star that moves the wrong way are each handled and reported.

Found and fixed:
- A parked mount refuses every stop, so the app counted it as not stopped. A mount that is parked and at rest now counts as stopped. Tested in AscomMountTests, and in the app window: OmniSim parked by another program, then Esc and Disconnect, no warning.

Not checked: a real mount.
