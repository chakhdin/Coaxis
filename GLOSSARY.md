# Coaxis

Helps amateur astronomers collimate a telescope from live images of a star, by saying which screw to turn and keeping the star centred.

## Language

**Screw calibration**:
The measured effect of each collimation screw on the star's position and on the collimation error.
_Avoid_: Calibration (on its own)

**Mount calibration**:
The measured relation between mount moves and the star's shift on the sensor.
_Avoid_: Calibration (on its own)

**Side of focus**:
Whether the camera sits nearer to the telescope than the sharp star ("inside focus") or beyond it ("outside focus").
_Avoid_: Intrafocal, extrafocal

**Uncertainty**:
How far the measured error can be from the true one in the current seeing, taken from the wobble of the star on screen.
_Avoid_: Tolerance, threshold

**Collimated**:
The remaining error is smaller than its uncertainty, and that uncertainty is small enough to be of use. For an RC this holds for both steps in the same round.
_Avoid_: Within tolerance

**Primary step**:
The part of RC collimation that removes coma from the star in the centre of the field by adjusting the primary mirror.
_Avoid_: Step 1, coma step

**Secondary step**:
The part of RC collimation that balances the astigmatism of field stars by adjusting the secondary mirror.
_Avoid_: Step 2, astigmatism step

**Round**:
One primary step followed by one secondary step. An RC is collimated when both pass in the same round.
_Avoid_: Iteration, cycle

**Locking screw**:
A screw that holds the primary of some RCs in place after the collimation screws have been adjusted.
_Avoid_: Lock screw, set screw

**Field star**:
A star away from the centre of the field, used in the secondary step.
_Avoid_: Off-axis star, corner star
