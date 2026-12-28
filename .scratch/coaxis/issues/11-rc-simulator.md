# 11: RC simulator with two mirrors

**What to build:** The simulated star can be an RC telescope: a field of stars whose shapes follow the tilt of both mirrors. It serves learning indoors and the tests of the following tickets.

- Each mirror changes both coma and the balance of astigmatism over the field, as described in `docs/research/rc-collimation.md`. State the model and its simplifications in the docs.
- Turning a simulated screw of either mirror changes the picture. Screw responses can be set.
- It covers both sides of focus, seeing, noise, a mechanically offset secondary, and the same astigmatism over the whole field.
- The existing SCT simulation does not change.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 08

**Status:** ready-for-agent

- [ ] Tests check that coma keeps its direction through focus and astigmatism turns by 90 degrees.
- [ ] Tests check that with coma removed on the axis, a tilted secondary still leaves unbalanced field astigmatism.
- [ ] The same seed gives the same pictures.
- [ ] The user can choose the RC simulation with an RC profile.
