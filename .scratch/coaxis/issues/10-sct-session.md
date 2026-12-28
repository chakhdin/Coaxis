# 10: Complete SCT session

**What to build:** An SCT owner goes from an empty profile to "collimated" by following the app: camera, focus, mount calibration, screw calibration, guidance, verdict. The mount and the motor focuser are optional.

- The app always shows the next thing to do.
- A saved screw calibration can be reused. The app says when the star does not respond as it predicts, and offers a new calibration.
- A turn with no measurable effect during screw calibration is reported and can be repeated.
- The history keeps before and after pictures; a session can be recorded and replayed indoors.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 04, 07, 08, 09

**Status:** ready-for-agent

- [ ] A closed-loop session test follows the app's own instructions on the simulated star and reaches "collimated" from at least five starting errors, with seeing and noise, with and without mount and focuser.
- [ ] A test with a wrong saved calibration ends in the offer of a new one, not in endless instructions.
- [ ] A test replays a recorded session and gets the same verdict.
- [ ] Needs manual verification: a full simulated session in the app.
- [ ] Needs manual verification on a real star before any claim of accuracy for SCTs.
