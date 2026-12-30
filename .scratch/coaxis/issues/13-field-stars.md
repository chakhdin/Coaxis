# 13: Astigmatism of field stars

**What to build:** The user sees the astigmatism of the field stars, drawn over the whole field, updated every few seconds.

- Native ZWO, ASCOM/Alpaca and simulated sources deliver the whole sensor at a usable resolution. The fast live star of the other steps keeps its speed.
- Aim for the centre star plus eight field stars in a ring at 70-80% of the half-diagonal. State the minimum number and spread the app accepts, with the reason.
- With too few usable field stars, the app says so and suggests a longer exposure or another field.
- Overlapping, cut-off and saturated stars are left out.
- The app picks exposure and gain for the field stars.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 05, 11

**Status:** needs-verification

- [x] Measurement tests on rendered fields recover known astigmatism (amount and direction) with noise and seeing.
- [x] Tests cover too few stars, stars on one side only, overlapping and saturated stars.
- [x] A full frame of 4144 x 2822 pixels is analysed in under 3 seconds on the user's PC; the closing comment gives the measured time.
- [ ] Needs manual verification: the drawing over the field with the RC simulation.

## Comments

30/12/2026, closed:
The app measures the astigmatism of the field stars of an RC and draws it over the whole field, with a new measurement every few seconds. It is turned on with "Measure field stars" under Camera. It only shows the astigmatism; guidance for the secondary is issue 14.

**How it works**
- `IFrameSource.CaptureFieldAsync` gives one picture of the whole sensor with its own exposure: ZWO, ASCOM/Alpaca and the simulated RC. A 4144 pixel wide ZWO sensor gives 2072 x 1411. The live star keeps its own region, exposure and gain. Real cameras stop their frames for the picture and then go on as before; the measuring of the star waits for that.
- `FieldAnalyzer` finds the stars and fits an ellipse to each rim (`EllipseFit`). Stars that overlap, are cut off, saturated or too faint are left out and get a dashed ring. A sensor pixel that is saturated marks its whole picture pixel, so that averaging does not hide it.
- `FieldExposureAssistant` picks exposure and gain, at most 2 s. The user can also double or halve the exposure.
- Any turn of a screw, focus change, mount movement or other telescope drops the measurement and a picture under way.

**What is accepted** (`FieldReading`)
- Wanted: the centre star and eight field stars, those nearest to 75% of the half-diagonal first, one per eighth of the ring.
- At least 5 field stars, not counting the centre star. The astigmatism over the field has three unknown vectors, so three stars always seem to fit; a fourth can contradict them, and only a fifth shows which one is wrong.
- No gap of 180 degrees or more between neighbours, as seen from the centre, because the balance is found by comparing opposite sides. Calculated for five stars on a ring, the error of the balance is 1.5 times that of evenly spread stars at a gap of 180 degrees, 2.2 times at 210 and 3.7 times at 240.
- With fewer, the app says so and suggests a longer exposure or another field.

**Measured time**: 114 and 127 ms in two runs for a full frame of 4144 x 2822 with 60 stars measured. This was in the Linux container (WSL2, 16 logical processors), not in the app on Windows.

**Tests**: the last full run passed (140 camera, 1090 core, 413 view model tests). In one of the three full runs `SctSavedCalibrationTests.AWrongCalibrationIsNoticed("180")` failed after 73 s; the message was not kept. The limit of a session test is 60 s and the machine was overloaded from outside the container (load average about 30 on 16 processors), so a timeout is likely but not proven. Alone it takes 14 to 16 s with and without this change, and the full run takes as long as on the commit before: 1 min 52 s before, 1 min 54 s and 1 min 58 s with the change.

**Limits**
- With strong coma, when the shadow comes close to the rim, the stars cannot be measured and are left out as overlapping. The help says to remove the coma first.
- Rims cut by vignetting in the corners are not recognised as such.
- Other USB cameras have no picture of the whole field.
- Accuracy is shown on rendered fields only. No real camera or star was tried.

**Needs manual verification**
- `Coaxis.App` builds: it was only read here.
- The drawing over the field with the RC simulation, on both sides of focus and after a turn of a screw: lines on eight field stars, dashed rings around stars left out.
- The Field Stars card in the Camera panel, in both themes and in a narrow window; it is hidden for an SCT.
- The texts on the field stars in the status panel, also with too few stars, and the large display while the field is shown.
- A picture of the field, and the return to the live star with its own exposure, with a real ZWO camera and an ASCOM or Alpaca camera or simulator.
- The time for a full frame in Windows: run `AFullFrameTakesLessThanThreeSeconds` with detailed output.
- The tests stay within the 180 seconds of the Windows gate.
- The two new paragraphs in the help on telescope profiles.
