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

**Status:** needs-verification

- [x] A closed-loop session test reaches "collimated" from at least five starting errors of both mirrors, with seeing and noise.
- [x] A test where locking moves the mirror leads to another adjustment.
- [x] Tests cover a pinched mirror and rounds that stop improving.
- [ ] Needs manual verification: a full simulated RC session in the app.
- [ ] Needs manual verification on a real RC before any claim of accuracy for RCs.

## Comments

30/12/2026, closed:
An RC profile now leads through rounds of the primary step and the secondary step until "Collimated".

What was done:
- `RcRounds` (Core) follows the rounds, the locking screws and whether there is still progress. `ScopeSession.Rounds.cs` connects it to the session. New panels: locking screws, step done, no further progress; the large display shows them too.
- "Collimated" needs the primary step to pass and then the secondary step in the same round, without a turn of the secondary in between. Otherwise the app asks for the next round, so a short last round confirms the result.
- New question in Settings: "Does the primary have locking screws?" With Yes, the app says when to loosen and tighten them, and only what is measured after tightening counts. With "I don't know" it only shows a line that points to the question.
- No progress: an error above 0.7 times the best one before it, twice in a row. It is checked on the imbalance that each secondary step begins with, and on the coma left after each locking. The app then names likely causes; Keep Going starts the comparison afresh.
- Faults: the same astigmatism over the whole field when it is surely more than 0.9 %, and a warning about the mirror distance when the shadow's size differs by more than 16 % between the sides of focus. Neither gives guidance.
- History: the first coma, and the coma that the primary step passed with in the last round.

Limits:
- The imbalance is not in the history. Locking screws are handled for the primary only. The simulated star of the app has no locking screws, so there Done changes nothing.
- The 0.7, the 16 % and the 0.9 % come from formulas and the simulator, not from a real telescope.

Tests: closed-loop sessions from six starting errors of both mirrors with seeing and noise (by hand, with a focuser, with mount and focuser), locking that moves the mirror once and every time, a pinched mirror with a wrong mirror distance, and rounds that stop improving. They end within 2 to 5 rounds, counting the one that confirms.
- The time after which a test counts as hung went from 60 to 120 s: on a busy computer five long sessions went over 60 s, and passed when run by themselves.
- `SctSessionWithDevicesTests.FollowingTheAppCollimates` (-9, -7, 90) failed once in a full run ("Doubtful" seen), as noted in issues 11 and 14. It passed in the next full run, and three times by itself with and without this change. The cause is still not found.
- The view model tests took about 3 minutes here on a computer busy with other work. `run-tests.ps1` stops at 180 s.

**Needs manual verification**
- `Coaxis.App` builds, and Settings > Telescope shows and saves the new question about locking screws. It was only checked by reading.
- A full simulated RC session in the app: both steps, the step buttons, two or three rounds and a short last one, "Collimated".
- With locking screws set to Yes: the loosen and tighten panels, Done and Cancel, also on the large display.
- The "No further progress" panel with Keep Going, and the longer caution lines, fit the panel and the large display.
- Sounds: a small one after each step, the "collimated" one only at the end.
- The history entry of an RC session, with both pictures.
- The new RC paragraphs in the help.
- The Windows test run stays within its 180 s.
- A real RC, before any claim of accuracy for RCs. That includes the three limits above.
