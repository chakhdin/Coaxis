# 04: Safe recentring

**What to build:** The mount brings the star back whenever it drifts too far, and can never wander off.

- A maximum total distance counts from the last position the user confirmed. A successful recentring does not reset it.
- Recentring stops when the star is lost, or when it moves the wrong way compared with the mount calibration.
- A large Stop button and a keyboard shortcut stop the mount at once in every state, mount calibration included.
- After a stop, automatic recentring stays off until the user turns it on again. The app shows why it stopped.
- Guidance pauses while the mount moves, and says so.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 03

**Status:** ready-for-agent

- [ ] Session tests cover star lost, wrong-way movement, maximum total distance reached by many small moves, and Stop in every mount state. In each the simulated mount ends up stopped.
- [ ] A stop command that the driver refuses is repeated and reported; the app never shows the mount as stopped without confirmation.
- [ ] No screw instruction is shown while the mount moves.
- [ ] The shortcut works whatever control has the focus.
- [ ] Needs manual verification: Stop button and shortcut with an ASCOM simulator while it recentres and calibrates.
