# 07: Very large instruction display

**What to build:** During guidance the screen shows one instruction in very large graphics: screw, direction and approximate amount. It can be read from the telescope and updates while the user turns.

- Direction is shown by shape and word, never by colour alone.
- The live star with the measured shape drawn over it stays visible but smaller. Everything else is hidden or small.
- When the app cannot measure, the same space says why in a few words.
- Tightening is preferred where possible, as in the existing guidance.
- The red night theme applies.
- State the design target in the ticket's closing comment: the smallest text height of the instruction as a share of the window height.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 02

**Status:** needs-verification

- [x] View-model tests cover each instruction, each reason for not measuring, and the change from one instruction to the next without flicker.
- [ ] The layout holds at 1366 x 768 and at 150% scaling.
- [ ] Needs manual verification: read the instruction from 3 metres on a laptop in a dark room, in both themes.

## Comments

29/12/2026, closed:
While the user calibrates the screws or follows the instructions, a large display takes the place of the panels: screw, direction and amount in three very large lines, with a drawing of the screws and the live star.

What was done:
- The direction is the word "Tighten" or "Loosen" and a curved arrow around the screw. Colour only repeats it.
- The live star is smaller and fills its own square, with the measured circles and arrow drawn over it and the reading below. Status panel, arrows and side panels are hidden. The Stop button of the mount and its messages stay.
- When the app cannot measure, the same place says why: no picture, no star, too bright, at the edge, no shadow, not a defocused star, not steady, the mount is moving, or still measuring. Smaller text says what to do.
- "Show Panels" goes back to the panels; a new button next to Coarse and Fine opens the display again.
- The window now starts no larger than the free part of the screen, and may be 440 units high instead of 480. Before, its smallest height did not fit on 1366 x 768 at 150%.
- Help: "Following the Instructions".

Key decisions:
- No flicker: a screw stays on the display until its turn is done, even when another one then needs more. The amount changes only when it is at least 3/4 of a sixteenth away. Other changes must last 1 second. A moving mount, a failed camera and "Collimated" show at once.
- When a screw is done, the display says "Stop turning" at once, and shows the next screw after 1 second.
- Tightening is preferred by the existing solver, which is unchanged.
- The display does not open for a saved screw calibration until the user has answered whether the camera has moved, so connecting and centering keep their panels.
- Sizes and places are calculated in LargeLayout (Coaxis.ViewModels), so that tests can check them.

Design target: the smallest text of the instruction has a font size of at least 13% of the window height. All three lines have the same size. Calculated: 15.6% on 1366 x 768, at 100% and at 150%; 13.1% in the window as the app starts (1200 x 800); 13.8% in the smallest window (720 x 440). Capital letters are about 0.7 of the font size. A window much taller than wide is limited by its width and falls below 13%.

Checked on Linux: Coaxis.sln builds without warnings, and all tests except the Windows-only ones pass (Core 896, Cameras 129, ViewModels 318). The layout tests cover 1366 x 768 and 150% by calculation only, with an estimated letter width, so that checkbox stays open. The C# of Coaxis.App was compiled against the WinUI references with stand-ins for the XAML fields; its XAML has not been compiled and the app has not been run.

**Needs manual verification** (Windows):
- Coaxis.App builds and starts.
- Layout at 1366 x 768 at 100% and at 150%, maximized, and in the smallest window: no word is cut off or breaks in the middle, and nothing overlaps, also with the Stop button and a long mount message.
- Read the instruction from 3 metres on a laptop in a dark room, in both themes.
- Simulated star: the display opens with Calibrate; Done, Cancel, Apply, Switch to Fine and Show Panels work; the button next to Coarse and Fine opens it again.
- The star in its square stays centered, with the circles in the right place, and nothing is drawn outside the square. After Show Panels the picture fills its space again.
- The arrow around the screw is clear at that size, for the primary and the secondary, and turns the right way for Tighten and Loosen.
- Cover the camera, unplug it, and move the mount: the display says why, without flashing.
- The Stop button and Esc stop the mount while the display is on screen; the arrow keys still move it.
- The guidance panel's buttons look and work as before (they are now a control of their own).
- Change the theme and the window size while the display is on screen, also from wide to narrow and back.

29/12/2026, comment:
Review of 209c3c1.

Found and fixed (each behaviour change has a test that failed before):
- With slow frames the last instruction stayed on the display for up to 15 frames that could not be measured (30 seconds at 2 seconds per frame). Now the reason shows once the problem has lasted 1 second.
- A camera that failed while the wizard waited for a turn left "Tighten" on the display. Now it says "No picture".
- When the readings in the wizard differed too much to be used, the display said "Measuring..." for ever. Now it says "Image not steady".
- After the mount had moved, the display could change to another screw before the first was done. Now it goes on with the same screw.
- Simulated star: after Apply the old turn stayed for about a second, and a second press turned the screw again. Now "Stop turning" shows at once.
- With the primary's screws the display did not say which mirror. Now the small line says "Adjust the primary", except in the screw calibration and for turns of more than half a turn, where the advice has that line.
- The reading below the star was estimated to be wider than its place in the smallest window. It now has the width of its column.
- The small lines used a larger line height than LargeLayout calculates with, so their end could be cut off.
- Standards: the reading was joined from two texts and is now two whole texts (Coarse, Fine); notes for translators on "Tighten" and "Loosen"; the comment on the smallest window height; "screw calibration" in a test comment.

Checked on Linux: Coaxis.sln builds without warnings, and all tests except the Windows-only ones pass (Core 896, Cameras 129, ViewModels 323). Coaxis.App was only read, not compiled.

Could not be settled here. **Needs manual verification** (Windows), besides the list above:
- In the smallest window, the reading below the star and two lines of small text are not cut off.
- In a window 720 wide with a long mount message, the message in the bottom bar stays readable next to the buttons: it has little room there while "The reading got worse" shows its three buttons.
- Simulated star: Apply shows "Stop turning" and then the next screw.

29/12/2026, comment:
Window check results.
Setup: Windows 10, ASCOM Platform 7.1.3 with OmniSim, and the simulated star. No real telescope, camera or focuser was used.

Work:
- From the screw calibration to "Collimated", with Done, Apply and Show Panels.
- Layout at 1366 x 768 by day and at night, and by day at 1500 x 1000, 600 x 900 and 720 x 440 (window sizes, at 100% scaling): nothing is cut off or overlaps, after the fix below.
- The drawing and arrow for the secondary and the primary, and "Adjust the primary".

Found and fixed: after a change of the window size, the drawing of the screws kept its old size, for more than 5 seconds in one test. In a smaller window it covered the star. The drawing relied on its own SizeChanged event; it is now drawn again as soon as the display sets its size. Checked in the window with the old and the new build. The app project has no tests, so none covers this.

Not checked: 150% scaling (so that checkbox stays open), reading from 3 metres in a dark room, a covered or unplugged camera, a moving mount, long mount messages.

31/12/2026, comment:
Checked in the app window: build of 9a542ec, Windows 10, 100% scaling, fake Alpaca camera.
- Works: a covered camera gives "No star found", and the reading goes on when the star is back.
- Works: a camera server that stops answering gives "Could not connect to the camera". It was measuring again 12 seconds after the server came back, without a restart.
- Both were seen with the panels, not with the large display. A USB camera was not unplugged.
