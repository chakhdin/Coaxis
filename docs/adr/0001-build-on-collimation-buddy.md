# Build on Collimation Buddy's Windows code

We start from the Windows code of [Collimation Buddy](https://github.com/dewmercer/CollimationBuddy) (MIT, C#/.NET 8, WinUI 3) at commit `737ab18`, instead of writing the app from zero. It already has screw calibration, live per-screw guidance, recentring logic and native ZWO support, and its licence allows a public release under our own terms if its copyright notice is kept.

We decided this before testing its measurements on a real star, because the test telescope is away. They may need rework after the first test on the sky.

## Considered Options

- **CollimationCircles** (LGPL-3.0): names the screw, direction and amount, but has no frame averaging, saved calibration or automatic recentring.
- **OpenCollimator** (GPL-3.0): recentres through ASCOM/Alpaca, but has no guidance for hand-turned screws, and its licence would bind our release.
- **SkyCal** (GPL-3.0): analyses Tri-Bahtinov patterns, but has no camera or mount control.
- **From zero**: full freedom, but repeats work that already exists.
