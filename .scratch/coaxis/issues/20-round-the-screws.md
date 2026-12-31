# 20: Do not lead round the screws near the end

**What to build:** Close to the limit of what can be measured, the guidance leads to "Collimated" in a few turns, instead of going round the three screws in steps of 1/16 turn.

- This holds for an SCT and for the primary step of an RC, which share the code. The secondary step already has its own rule (ticket 14) and does not change.
- "Collimated" does not come earlier than the finish rule of ticket 09 allows, and the remaining error is still shown.
- The app still prefers tightening while the error is large.

What was seen: in ticket 12, the worst of six simulated starts took 58 turns before "Collimated". The closing comment there gives the cause as amounts rounded to 1/16 turn together with the preference for tightening. Check this first.

How ticket 14 solved it for the secondary: a turn between 1/32 and 1/16 is halved and reads "a tiny amount", an error under the limit counts as good, and an error not much larger than its uncertainty is measured for longer before a turn is asked for. Whether this fits here is for the implementer to decide.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 09, 12

**Status:** ready-for-agent

- [ ] A test that fails before the change shows the endless turns.
- [ ] The closing comment gives the number of turns before and after for at least 20 simulated starts, for an SCT and for the primary of an RC. None goes round the three screws more than once with turns of 1/16 or less.
- [ ] The tests of tickets 09, 10 and 12 pass unchanged, or the closing comment says why one had to change.
- [ ] Needs manual verification: the last turns of a simulated session in the app, and on a real star.

## Comments

31/12/2026, comment:
- More data: with e8cd22f the motor focuser gives an RC a smaller star (a radius of 65 instead of 82 pixels in the simulation), so 1/16 turn is a larger share of it. Primary step, 12 simulated starts: 61 turns in all and 8 at most before, 90 in all and 32 at most after. All ended with less than 0.4% coma. In the app window: 15 and 24 turns.
