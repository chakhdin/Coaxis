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

**Status:** ready-for-agent

- [ ] View-model tests cover each instruction, each reason for not measuring, and the change from one instruction to the next without flicker.
- [ ] The layout holds at 1366 x 768 and at 150% scaling.
- [ ] Needs manual verification: read the instruction from 3 metres on a laptop in a dark room, in both themes.
