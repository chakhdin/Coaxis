# 19: Find out why a good screw calibration is doubted

**What to build:** In a simulated session with a correct screw calibration, the app does not show the "Doubtful" panel, also when the computer is very busy. First find the cause; it is not known.

- If the app doubts a correct calibration, that is fixed in the app. If only the test is at fault, for example because a frame is handled later than the test expects, the test is fixed, and the closing comment says how this is known.
- A calibration that is really wrong is still doubted as quickly as before.
- The tests are not made to pass by a retry, a longer time limit or by allowing the panel.

What was seen: `FollowingTheAppCollimates` of an SCT fails now and then in a full run in the container, because the "Doubtful" panel appears. By itself it passes.

- Two devices, (-9, -7, 90): once each while tickets 14 and 15 were made.
- A mount only, (8, 7, 130), and by hand, (-9, 5, 40): once each, in the same one of four full runs, in the review of ticket 14.
- A simulated mount, on a very busy PC: 2 of 12 runs at once in the review of ticket 11, and the same with the code from before that ticket. So tickets 12 to 18 are not the first cause.
- On Windows it was not seen in three full runs on 30/12/2026.

The same start sometimes passes and sometimes fails, so something depends on the timing of threads. Ticket 14 found the same in its own tests: the number of turns there depended on it.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 10, 18

**Status:** ready-for-agent

- [ ] The closing comment names the cause, with a test that fails every time before the change.
- [ ] The three cases above pass 20 times each while other work keeps the processors busy, in runs of less than 10 minutes.
- [ ] The tests in which a wrong calibration is doubted pass unchanged.

## Comments
