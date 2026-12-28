# 12: RC primary step

**What to build:** An RC owner removes coma from the star in the centre of the field by adjusting the primary mirror, with live guidance as on an SCT.

- Includes the screw calibration of the primary.
- Shadow offset alone is not coma: a mechanically offset secondary also shifts the shadow. The app compares both sides of focus where it needs to separate the two.
- If the focuser moves with the primary screws, the app takes the resulting star shift into account.
- Before the first turn it warns never to touch the secondary's central screw or the spider.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 07, 09, 11

**Status:** ready-for-agent

- [ ] Measurement tests on rendered stars recover a known coma, with noise and seeing, and do not report coma for an offset secondary alone.
- [ ] A closed-loop session test brings coma below the measurable limit from several starting errors.
- [ ] SCT guidance is unchanged.
- [ ] Needs manual verification: the primary step in the app with the RC simulation.
