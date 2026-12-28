# 13: Astigmatism of field stars

**What to build:** The user sees the astigmatism of the field stars, drawn over the whole field, updated every few seconds.

- Native ZWO, ASCOM/Alpaca and simulated sources deliver the whole sensor at a usable resolution. The fast live star of the other steps keeps its speed.
- Aim for the centre star plus eight field stars in a ring at 70-80% of the half-diagonal. State the minimum number and spread the app accepts, with the reason.
- With too few usable field stars, the app says so and suggests a longer exposure or another field.
- Overlapping, cut-off and saturated stars are left out.
- The app picks exposure and gain for the field stars.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 05, 11

**Status:** ready-for-agent

- [ ] Measurement tests on rendered fields recover known astigmatism (amount and direction) with noise and seeing.
- [ ] Tests cover too few stars, stars on one side only, overlapping and saturated stars.
- [ ] A full frame of 4144 x 2822 pixels is analysed in under 3 seconds on the user's PC; the closing comment gives the measured time.
- [ ] Needs manual verification: the drawing over the field with the RC simulation.
