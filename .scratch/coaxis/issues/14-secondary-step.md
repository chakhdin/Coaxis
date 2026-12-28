# 14: RC secondary step

**What to build:** An RC owner balances the astigmatism of the field stars by adjusting the secondary mirror, guided by the same large display, updated every few seconds.

- Includes the screw calibration of the secondary, with its own error quantity and response model. It does not reuse the shadow-offset vector.
- The error is the distance of the astigmatism pattern from balance around the centre, with its uncertainty.
- The app says when the next measurement is ready, so that the user does not turn on old data.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 07, 09, 13

**Status:** ready-for-agent

- [ ] A closed-loop session test balances the pattern from several starting errors, with seeing and noise.
- [ ] The same astigmatism over the whole field does not lead to endless instructions.
- [ ] An instruction is never based on frames taken before the last turn.
- [ ] Needs manual verification: the secondary step in the app with the RC simulation.
