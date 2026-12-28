# 08: Side of focus and motor focuser

**What to build:** The app always knows which side of focus the star is on.

- With an ASCOM or Alpaca focuser it defocuses the star itself, by the right amount, on the side it needs.
- Without one it asks the user, and guides defocusing by hand.
- It says when the star is too close to or too far from focus to measure.
- A focuser has travel limits set by the driver, a stop command, and the same Stop button as the mount.
- There is a simulated focuser. The simulated star reacts to it, on both sides of focus.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 06

**Status:** ready-for-agent

- [ ] Session tests cover both ways, a focuser at its limit, a lost connection and Stop during a move.
- [ ] A test shows that guidance names the correct direction on both sides of focus, for the same misalignment.
- [ ] Changing side makes the app take the change into account in the screw calibration or ask for a new one; it never uses it silently.
- [ ] Needs manual verification: an ASCOM focuser simulator, and the questions shown without a focuser.
