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
