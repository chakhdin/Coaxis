# RC collimation: research notes

Collected by a web research agent on 28/12/2026. Nothing here has been tested on a telescope. "Inference" marks reasoning that no source states directly.

## Which mirror corrects what

- Tilting either mirror changes both coma and off-axis astigmatism [B].
- Alternating "primary removes coma on axis, secondary balances astigmatism off axis" converges in 2-3 rounds; the reverse order diverges [IFI].
- Inference from the simulated 8" f/8 figures in [B]: equal turns give similar coma on either mirror, but move the astigmatism centre 1.25 mm (secondary) against 0.36 mm (primary). This agrees with the order in [IFI].
- Zero coma on axis does not mean collimated: unbalanced off-axis astigmatism can remain [IFI].
- Guides that start with the secondary mostly describe a rough mechanical alignment (centre mark, baffle rings) before the star test.

## Mechanics of GSO-type RCs

- Truss models, 10-16" [FR]: primary and focuser each have 3 locking and 3 adjusting screws. Loosen the locks, adjust, relock, and judge only after locking. The focuser is independent of the primary.
- Never touch the secondary's central screw or the spider [FR].
- Unverified forum claims: on solid-tube and early truss models the focuser tilts with the primary. Ask the user, do not assume.

## Measuring

- Stars: the centre plus at least 8 around a ring ([DSI] uses 8+1). Ring at 70-80% of the half-diagonal: inference.
- Measure both sides of focus: coma keeps its direction, astigmatism turns by 90 degrees [B].
- A mechanically offset secondary also makes the donut asymmetric, so shadow offset is not always coma [IFI].
- Sensor tilt shows as a donut-size gradient, not as astigmatism [B]. Judge it after aligning the mirrors.
- The same astigmatism all over the field suggests a pinched mirror. Report it; collimation cannot fix it [B].
- A corrector or reducer changes the pattern and makes results less certain.
- Wrong mirror spacing shows mainly as spherical aberration. Recommendation: warn only, never guide a spacing change.

## Sources

- [IFI] https://www.innovationsforesight.com/PDF/InnovationsForeight_RC_Collimation_NEAIC_2024.pdf (vendor)
- [B] https://github.com/NeutraleNull/RC-Star-Collimation-Aid/blob/main/docs/method.md (simulation only)
- [FR] https://www.telescopes-et-accessoires.fr/Files/131989/collimation-rc-truss-10-12-14-16.pdf
- [DSI] http://www.deepskyinstruments.com/truerc/docs/DSI_Collimation_Procedure_Ver_1.0.pdf
- Theory of misaligned two-mirror telescopes: https://arxiv.org/pdf/1009.0708
