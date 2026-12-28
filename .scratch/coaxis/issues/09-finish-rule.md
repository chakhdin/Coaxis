# 09: "Collimated" decided by the seeing

**What to build:** The app says "collimated" when the remaining error is too small to measure in the current seeing. It always shows the value and its uncertainty.

- Replaces the fixed thresholds and the tolerance setting of Collimation Buddy.
- The uncertainty comes from the measured scatter of the current star, not from a table.
- When the seeing is too poor for a useful result, the app says so instead of reporting success. The limit is a named constant with its reason.
- The verdict does not flicker around the limit.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 02

**Status:** ready-for-agent

- [ ] Tests on simulated stars with known error and seeing cover: collimated, not collimated, and seeing too poor.
- [ ] The same small error counts as collimated in poor seeing and not in good seeing.
- [ ] Too few frames never give a verdict.
- [ ] The history stores the value and its uncertainty.
