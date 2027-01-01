# 08: Side of focus and motor focuser

**What to build:** The app always knows which side of focus the star is on.

- With an ASCOM or Alpaca focuser it defocuses the star itself, by the right amount, on the side it needs.
- Without one it asks the user, and guides defocusing by hand.
- It says when the star is too close to or too far from focus to measure.
- A focuser has travel limits set by the driver, a stop command, and the same Stop button as the mount.
- There is a simulated focuser. The simulated star reacts to it, on both sides of focus.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 06

**Status:** needs-verification

- [x] Session tests cover both ways, a focuser at its limit, a lost connection and Stop during a move.
- [x] A test shows that guidance names the correct direction on both sides of focus, for the same misalignment.
- [x] Changing side makes the app take the change into account in the screw calibration or ask for a new one; it never uses it silently.
- [x] Needs manual verification: an ASCOM focuser simulator, and the questions shown without a focuser.

## Comments

29/12/2026, closed:
The app now knows on which side of focus the star is. With an ASCOM or Alpaca focuser it defocuses the star itself; without one it asks, and says which way to turn.

What was done:
- `AscomFocuser` drives absolute and relative focusers through the same `IAscomDevice` as the mount; `AlpacaDiscovery` also lists focusers. `SimulatedFocuser` moves the simulated star through focus, to both sides.
- `FocuserCoordinator` connects, moves within the driver's limits, stops, and finds the focus: small moves show whether the star grows, and two sizes give the distance. It then gives the star a radius of 1/8 of the picture's shorter side, on the side asked for. Going through focus, the star must grow on the far side, which proves the side.
- `DefocusMonitor` says when the star is too close (radius below 20 pixels) or too far (above 0.4 of the shorter side). Such a star is not measured.
- New Focus panel; the guidance panel asks for the side, and the large display says "Too close to focus", "Too far from focus" or "Wait: focuser is moving".
- The large Stop button, Esc and Space stop the focuser together with the mount.

Key decisions:
- A screw calibration stores its side. On the other side the app gives no instructions and offers only to go back or to recalibrate; it never converts a calibration. Coma keeps its direction through focus, but the shadow shift of an offset secondary turns round, and the two cannot be told apart on one side.
- A calibration made before this change has no side. The app asks about it, and "It Hasn't Moved" gives it the present side.
- The side is forgotten, and asked for again, when the star may have gone through focus: after becoming too small, after a focuser move before the app has found the focus, after a connection lost during a move, and after a change of mode, telescope or camera. It is also asked at each start. A focuser that has found the focus answers by itself.
- The focuser cannot be moved from the app during the screw calibration. If it moves all the same, or the star gets the wrong size, the screw calibration ends.
- A driver that cannot stop a move is moved in steps of 1% of its travel, so that Stop still helps. The app says so.
- The driver's temperature compensation is off while connected, and restored afterwards.
- A lost focuser is reported and not reconnected by itself.

Known limits:
- Higher positions are taken as further out. With a focuser that counts the other way, inside and outside are exchanged; the help says so.
- A star larger than the picture is not seen by the analysis, so the app then says that there is no star. If it has found the focus before, Defocus the Star still brings it back.

Not checked: `Coaxis.App` was only read, not compiled. No real driver or simulator has been used. One view-model test failed once in the first run, before any change; its name was not noted, and it has not failed since.

**Needs manual verification** (Windows):
- `Coaxis.App` builds.
- ASCOM focuser simulator: Choose ASCOM Focuser opens the Chooser; connect, the four move buttons, a move beyond the limit, Defocus the Star, Other Side of Focus, disconnect. The simulator does not change a star, so with a real picture Defocus the Star must say that moving had no effect, and go back.
- Alpaca simulator: found by the search and by a typed address; connect and move.
- Stop button, Esc and Space during a move, with and without a mount. Close the simulator during a move: the reason shows, and the app asks for the side.
- Without a focuser: the question about the side with the Inside and Outside buttons, and the advice for a star too close to and too far from focus.
- Simulated star: connect the simulated focuser, defocus on both sides, calibrate the screws on one and change to the other. The app offers to go back or to recalibrate.
- Layout in both themes: the four tabs in the sidebar, the four panel buttons in a narrow window, the move buttons in the Focus panel, and the guidance buttons in one row in the panel and in the large display.
- The new help paragraphs under "Getting Started" and "Calibrating the Screws" read well.
- On a real telescope: the side the app finds is the right one, and the star gets a useful size.

29/12/2026, comment:
Review of coaxis/08. The criteria, stories 12 and 13 (and 14, which the change also covers) and the coding standards were checked against the diff.

Found and fixed, each code fix with a test that failed before:
- Pressing Stop for the mount ended a running screw calibration whenever a focuser was connected, also one that stood still. A focuser that stands still is still told to stop, but that no longer counts as a move.
- A side of focus named in the Focus panel while the star was too small was kept when the star grew again, although it may have gone through focus. The app now asks again then.
- A driver that accepts a move only when it is over cannot be stopped before (through COM, a stop waits behind the move). The app now notices a move accepted after 1 second or more, and makes the next moves in steps of 1% of the travel. The first such move still runs to its end. The comment that said a stop never waits is corrected.
- A move refused by a relative focuser left the app's counted position wrong, and so perhaps the side. The app now forgets the focus then.
- A driver that refused to turn its temperature compensation on again was not disconnected. It is now.
- The help did not say that the screw instructions also pause while the focuser moves.

Found, not fixed:
- The amount of a turn depends on the size of the star. The measured error is the shadow offset divided by the ring radius, and by this change's own model of coma the offset stays the same while the ring grows. So a star smaller or larger than during the screw calibration gives turns that are too large or too small, in the right direction. Defocus the Star always aims for the same size, but by hand the ring may be anything from 20 pixels to 0.4 of the picture. A fix would store the ring size with the screw calibration. That goes beyond this issue and needs a check on a real star.

Checked: the solution builds without warnings, and all tests that run on Linux pass. `Coaxis.App` was only read; no problem found there.

**Needs manual verification** (in addition to the list above):
- With a real ASCOM focuser: Stop during a long move, in particular with an older driver that accepts a move only when it is over.
- On a real star: calibrate the screws at one ring size, then defocus clearly more and clearly less on the same side, and compare the amounts of the turns. If they differ, store the ring size with the screw calibration.

29/12/2026, comment:
Window check results.
Setup: Windows 10, ASCOM Platform 7.1.3 with OmniSim, and the simulated star. No real telescope, camera or focuser was used.

Work:
- Without a focuser: the question about the side, with Inside and Outside.
- Simulated focuser: connect, Defocus the Star, and Other Side of Focus. After the screws were calibrated on one side, the app gives no screw instructions on the other.
- Stop button and Esc during a move of the simulated focuser: it stops and stays there.
- ASCOM simulator, in the window: the Chooser opens and blocks the other buttons, and Cancel closes it; connect, Out 500 and In 500 (25000 to 25500 and back), disconnect.
- ASCOM and Alpaca simulators, without the window: connect, move, stop, disconnect. Over Alpaca also the search, with and without an address, and a move of 1000 beyond the limit, which ended at the limit.
- The Focus panel by day and at night.

Not checked: the simulator closed during a move, Defocus the Star with a focuser that does not change the star, Space during a move, the Alpaca simulator in the window, the advice for a star too close to or too far from focus, the help texts, a real focuser and star. The known limit about the size of the star is still open.

31/12/2026, comment:
Checked in the app window: build of 9a542ec, Windows 10, 100% scaling, fake Alpaca camera.
- Works: "Find a star" for an SCT asks for a donut about a quarter of the picture high. The advice for a star too close to or too far from focus was read earlier the same day (build of d3b89c3).
- Works: all help topics show every paragraph.
