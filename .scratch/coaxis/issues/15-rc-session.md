# 15: Complete RC session

**What to build:** An RC owner goes from an empty profile to "collimated" by following the app, which alternates the primary step and the secondary step.

- The primary step comes first. The app says when to change step.
- "Collimated" needs both steps to pass in the same round.
- For telescopes with locking screws the app says when to loosen, adjust and lock, and measures again after locking. Only that measurement counts.
- Expect two or three rounds. When rounds stop improving, the app says so and gives likely causes instead of continuing.
- It reports faults the screws cannot fix, such as the same astigmatism over the whole field. Wrong mirror spacing only gives a warning, never guidance.
- Mount recentring and the history work as for an SCT.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 04, 12, 14

**Status:** ready-for-agent

- [ ] A closed-loop session test reaches "collimated" from at least five starting errors of both mirrors, with seeing and noise.
- [ ] A test where locking moves the mirror leads to another adjustment.
- [ ] Tests cover a pinched mirror and rounds that stop improving.
- [ ] Needs manual verification: a full simulated RC session in the app.
- [ ] Needs manual verification on a real RC before any claim of accuracy for RCs.
