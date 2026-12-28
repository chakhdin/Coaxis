# Coaxis version 1

Status: ready-for-agent

## Problem Statement

An amateur astronomer who collimates a telescope on a star has to stand at the tube with a tool in hand, look at a distorted star on a laptop, guess which screw to turn, which way and how far, and then find the star again because every turn moves it. On a Ritchey-Chrétien (RC) telescope it is harder: two mirrors interact, and a star that looks right in the centre does not prove that the telescope is collimated.

Existing tools cover parts of this. None of those evaluated gives per-screw guidance, automatic recentring on common mounts and an RC procedure together.

## Solution

Coaxis is a Windows app that watches a defocused star through the user's camera and says, live and in very large graphics, which screw to turn, in which direction and by about how much. It learns the effect of each screw in a short screw calibration. After a mount calibration it brings the star back to the centre whenever it drifts too far. It guides Schmidt-Cassegrain (SCT) telescopes on the secondary's screws, and RC telescopes by alternating the primary step and the secondary step. It says "collimated" when the remaining error is too small to measure in the current seeing, and always shows the value.

## User Stories

Setup

1. As an amateur astronomer, I want to choose SCT or RC, so that I get the procedure for my telescope.
2. As an amateur astronomer, I want to save a profile per telescope and camera, so that I do not repeat the setup every night.
3. As an RC owner, I want the app to ask whether my focuser moves with the primary screws, so that its instructions suit my telescope.
4. As an RC owner, I want the app to ask whether a reducer or flattener is fitted, so that I am warned that results are less certain.
5. As an amateur astronomer, I want to see where screws A, B and C are as I look at the telescope, so that I turn the right one.
6. As a newcomer, I want to try the app on a simulated star, so that I learn it indoors.

Camera

7. As a ZWO owner, I want my camera to work without extra drivers beyond ZWO's own, so that setup is quick.
8. As an owner of another camera, I want to use it through ASCOM or Alpaca, so that I do not need a ZWO camera.
9. As an amateur astronomer, I want the app to pick exposure and gain during calibration, so that the star is neither saturated nor too faint.
10. As an amateur astronomer, I want to override exposure and gain, so that I can handle unusual conditions.
11. As an amateur astronomer, I want a clear message when the camera disconnects, so that I do not follow old guidance.

Focus

12. As a focuser owner, I want the app to defocus the star by itself through ASCOM or Alpaca, so that I stay at the tube.
13. As a user without a motor focuser, I want the app to ask which side of focus I am on, so that directions are correct.
14. As an amateur astronomer, I want to be told when the star is too close to or too far from focus, so that the measurement is reliable.
15. As an RC owner, I want to be guided to measure on both sides of focus when needed, so that coma and astigmatism are told apart.

Screw calibration

16. As an amateur astronomer, I want to be led through a small turn of each screw, so that the app learns what each one does.
17. As an amateur astronomer, I want the app to wait for a steady measurement before and after each turn, so that seeing does not spoil the calibration.
18. As an amateur astronomer, I want to be told when a turn had no measurable effect, so that I can repeat it.
19. As a returning user, I want to reuse a saved screw calibration, so that I can start at once.
20. As an amateur astronomer, I want to be told when the star does not respond as the saved calibration predicts, so that I know to recalibrate.
21. As an RC owner, I want separate screw calibrations for the primary and the secondary, so that each step uses the right one.

Mount

22. As an amateur astronomer, I want to connect my mount through ASCOM or Alpaca, so that my usual driver works.
23. As an amateur astronomer, I want an automatic mount calibration, so that the app knows which way the star moves.
24. As an amateur astronomer, I want the star recentred automatically when it drifts too far, so that I do not walk back to the laptop.
25. As an amateur astronomer, I want recentring to stop at a maximum total distance, so that the mount never wanders off.
26. As an amateur astronomer, I want recentring to stop when the star is lost or moves the wrong way, so that a fault cannot build up.
27. As an amateur astronomer, I want a large Stop button and a keyboard shortcut, so that I can stop the mount at once.
28. As an amateur astronomer, I want to be told why recentring stopped, so that I can fix the cause.
29. As a user without a connected mount, I want guidance to work while I recentre by hand, so that the mount connection is optional.
30. As an amateur astronomer, I want guidance to pause while the mount moves, so that I do not act on a moving star.

Guidance

31. As an SCT owner, I want one clear instruction at a time (screw, direction, approximate amount), so that I can act without interpreting the image.
32. As an amateur astronomer, I want the instruction to update while I turn, so that I know when to stop.
33. As an amateur astronomer standing at the tube, I want very large graphics, so that I can read the laptop from a distance.
34. As an amateur astronomer, I want a dark display that preserves night vision, so that I can keep observing.
35. As an amateur astronomer, I want tightening preferred where possible, so that screws do not end up loose.
36. As an amateur astronomer, I want to see the live star with the measured shape drawn over it, so that I can judge whether to trust the app.
37. As an amateur astronomer, I want the app to say when it cannot measure and why, so that it never guesses.

RC procedure

38. As an RC owner, I want to start with the primary step, so that coma is removed from the centre star first.
39. As an RC owner, I want the secondary step to balance the astigmatism of field stars, so that the whole field improves.
40. As an RC owner, I want the app to tell me when to change step, so that I do not have to know the theory.
41. As an RC owner, I want the secondary step to update every few seconds, so that I can still adjust live.
42. As an RC owner, I want to be told when too few field stars are visible, so that I can choose another field or exposure.
43. As an RC owner with locking screws, I want to be told to loosen, adjust, lock and measure again, so that the result holds after locking.
44. As an RC owner, I want a warning never to touch the secondary's central screw or the spider, so that I do not change the mirror spacing.
45. As an RC owner, I want a report of faults that collimation cannot fix, such as the same astigmatism across the whole field, so that I do not chase them with the screws.

Finishing

46. As an amateur astronomer, I want "collimated" to mean that the remaining error is too small to measure in the current seeing, so that I stop at the right point.
47. As an amateur astronomer, I want the error value always shown, so that I can judge for myself.
48. As an RC owner, I want "collimated" only when both steps pass in the same round, so that one mirror's error does not hide behind the other's.
49. As an amateur astronomer, I want a history with before and after pictures, so that I can see whether the telescope holds collimation.
50. As a tester, I want to record a session, so that a problem seen at the telescope can be reproduced indoors.

## Implementation Decisions

Base

- Build on Collimation Buddy's Windows code at commit `737ab18` (ADR 0001): C#, .NET 8, WinUI 3. Keep its layers: core, cameras, view models, app. Copy only the Windows code, not the Swift code.
- Coaxis is a separate app in its own repo, released under MIT. Keep Buddy's copyright and licence notice. Offer fixes that suit both projects back to Buddy.
- Reuse the existing ring analysis, rolling estimate, seeing estimate, screw calibration, guidance, exposure assistant, profiles, history, recording and simulators.

Telescope type and profiles

- A profile gains the telescope type, the two RC answers (focuser moves with the primary screws; reducer or flattener fitted) and the side of focus.
- Buddy identifies three screws, A, B and C, on one mirror. Extend this so that a screw belongs to a mirror (primary or secondary). A screw calibration is stored per mirror and per kind of measurement.

Cameras

- Keep Buddy's frame-source interface and native ZWO source. Add one ASCOM/Alpaca frame source behind the same interface.
- Buddy's frames are already reduced in size for analysis. Field stars need the full frame, so the frame interface must also be able to deliver the whole sensor at a usable resolution.

Mount

- Keep Buddy's mount-controller interface. Add an ASCOM/Alpaca controller and remove the Celestron Wi-Fi driver.
- Keep the simulated mount.
- Buddy already stops when the star is lost and limits the number of moves. Add the maximum total distance and the stop on wrong-way movement.
- The maximum total distance counts from the last position the user confirmed, and is not reset by a successful recentring.
- Stop acts at once in every state, including during mount calibration.
- On an equatorial mount, the mount calibration becomes invalid after a change of pier side or a large move in declination. The app then asks for a new one.

Focuser

- Add an optional focuser interface with an ASCOM/Alpaca implementation and a simulated one. Without a focuser, the app asks for the side of focus and gives manual instructions.

Measurement and guidance

- SCT: use Buddy's defocused measurement (offset of the central shadow within the ring) and its guidance.
- RC primary step: measure coma on the centre star. Shadow offset alone is not enough, because a mechanically offset secondary also shifts the shadow. Compare both sides of focus where the app needs to separate the two.
- RC secondary step: measure the astigmatism of field stars and guide towards a balanced pattern around the centre. Aim for the centre star plus eight field stars in a ring at 70-80% of the half-diagonal, and state the minimum number the app accepts.
- RC order: primary step, then secondary step, repeated until both pass in one round. Expect two or three rounds.
- Astigmatism has a different symmetry from coma, so the secondary step needs its own error quantity and response model. It must not reuse the shadow-offset vector.
- "Collimated" replaces Buddy's fixed thresholds: the error must be below the measurement uncertainty found in the current seeing. If the seeing is too poor for a useful result, the app says so instead of reporting success.
- Wrong mirror spacing: warn only, never guide a change.

Interface

- One guidance screen with the instruction in very large graphics. Secondary information stays small or hidden.
- English only. All user-visible text is kept separate from the code, including the texts inherited from Buddy.
- Buddy's automatic slewing to a star is hidden in version 1.

## Testing Decisions

- A good test drives the app as a user does and checks what the user would see: the instruction, the messages, the mount's movement and the final verdict. It does not check internal calculations step by step.
- **Main seam: the session**, the layer directly below the windows. Buddy's tests already run it with scripted or simulated frames, a fake mount, a fake clock and in-memory settings. Extend this fixture with a fake focuser and an RC simulator.
- **Second seam: the image measurement**, for the new coma and astigmatism measurements only. Test them on rendered stars with known errors, noise and seeing, as Buddy's ring-analysis tests do.
- **Driver adapters:** test the ASCOM/Alpaca camera, mount and focuser adapters against fakes, following Buddy's fake ZWO driver. Check them by hand against simulated ASCOM devices.
- **RC simulator:** two mirrors, each affecting both coma and field astigmatism, with configurable screw responses. A closed-loop test follows the app's own instructions and must reach "collimated" from several starting errors.
- **Safety tests** for the mount: star lost, wrong-way movement, maximum total distance, and Stop in every state. In each case the mount must end up stopped.
- **Recordings** from real sessions become regression tests when available.
- Simulator results do not prove accuracy on the sky. No release may claim accuracy for a telescope type before a real-star test on that type.

## Out of Scope

- Tri-Bahtinov mask analysis, automatic slewing to a star and speech (later versions).
- Celestron Wi-Fi mount driver.
- Artificial stars.
- Motorised collimation screws.
- Guiding a change of mirror spacing, or correcting sensor tilt.
- Telescope types other than SCT and RC.
- Platforms other than Windows; languages other than English.

## Further Notes

Assumptions made while writing this spec, not decided in the interview:

- The maximum total distance counts from the last confirmed position.
- Mount calibration becomes invalid after a pier-side change or a large declination move.
- "Collimated" for an RC needs both steps to pass in the same round.
- Session history and recording are kept from Buddy.

Risks:

- Buddy's measurements have not been tested by us on a real star.
- The RC procedure comes from documents and simulation (`docs/research/rc-collimation.md`). The first real test is planned on a GSO RC10 with an ASI294MC Pro, EAF and EQ6-R.
- Whether that RC10's focuser moves with the primary screws, and whether it has a reducer or flattener, is not yet known.
- Whether the app can load every ASCOM driver, in particular older 32-bit ones, must be checked early.

Suggested order of work: the base under the new name; ASCOM/Alpaca mount and recentring limits; ASCOM/Alpaca camera; focuser and side of focus; SCT guidance with the large display and the new finish rule; the RC simulator; the primary step; the secondary step; the alternating procedure.
