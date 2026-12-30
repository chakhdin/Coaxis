# The simulated RC telescope

With an RC profile, the simulated star is an RC telescope: a centre star with eight field stars, whose shapes follow the tilt of both mirrors. It is for learning the app indoors and for tests. It proves nothing about accuracy on a real telescope.

The code is `RcTelescope` (the optics), `FieldRenderer` (the picture) and `SyntheticFrameSource` (the camera, with `Scene.Rc` set). The model follows [RC collimation: research notes](research/rc-collimation.md) and the source marked [B] there, which is itself based on simulation only.

## Units

- Lengths are pixels at zoom 1. The default ring has a radius of 60 pixels.
- A place in the field is given from the centre of the frame, in half-diagonals.
- A mirror's tilt is given by the coma it causes, in pixels of shadow movement. Zero is aligned.
- An astigmatism is a vector. Its length is how far the rim is stretched along one axis and pressed in across it; its angle is twice the angle of the long axis outside focus. So opposite vectors are axes at 90 degrees.

## Model

- **Coma** is the sum of both tilts, and the same over the whole field. It moves the shadow by the same amount in the same direction on both sides of focus and at any distance from it.
- **Balance of the astigmatism**: each tilt also moves the point that the astigmatism is balanced around. The secondary moves it by 0.2 half-diagonals per pixel of tilt, the primary by 0.057. Equal turns give the same coma on both mirrors. The two numbers come from [B]: 1.25 mm and 0.36 mm for a turn of 10 degrees, on a half-diagonal of 14.1 mm.
- **Astigmatism** at a place `q` is `D (q² - 2 c q) + K`, with vectors multiplied as complex numbers. `D` is the design's own astigmatism, `c` the point of balance, and `K` the same astigmatism over the whole field, as from a pinched mirror. It stretches the ring along its axis outside focus, and across it inside focus.
- **Offset secondary**: a secondary that sits off the axis moves the shadow in proportion to the distance from focus, to opposite sides inside and outside. That is not coma.
- **Screws**: each screw adds its own tilt to its mirror, in proportion to the turn. The effect of every screw can be set. By default the three screws of a mirror are 120 degrees apart and tilt it by 16 pixels per turn; those of the primary follow the other way round, because they are seen from behind.
- **Shadow growth**: spherical aberration, as from a wrong distance between the mirrors, makes the shadow larger on one side of focus and smaller on the other. It is zero unless a test sets it.
- **Star shift**: when the user has said that the focuser moves with the primary screws, a turn of one also moves all stars, in the direction of the coma it causes and five times as far. The number is chosen to be seen, not measured on a telescope.
- **Seeing** moves each star, its shadow and its astigmatism at random, each star by itself. **Noise** is added to every pixel. The seed of both can be set: the same seed gives the same pictures.
- Focus, zoom, exposure and the mount work as for the simulated SCT.
- **Picture of the whole field**, for measuring the field stars: twice as fine as a frame at zoom 1, so all lengths in it are twice as long, and with twice the noise, because each of its pixels averages a quarter as much of the sensor. It has its own exposure, and the frames go on while it is taken. A real camera stops its frames for it.

It follows that removing coma with the primary and then balancing the astigmatism with the secondary leaves less than a third of the error in each round, and that the other order makes it grow. This agrees with [IFI].

## Simplifications

- `D` is 4 pixels at half a diagonal, about five times as much as [B] gives for a real 8" f/8 compared with the coma. With the real value it could hardly be seen on a picture of this size. Tests can set another value.
- That coma and the point of balance move in the same direction for both mirrors is taken from [B]. The direction on a real telescope depends on the camera, and the app must not rely on it.
- Coma moves only the shadow. A real one also deforms the ring a little and makes one side brighter.
- The effect of a tilt is linear, and its small effect on the astigmatism in the centre of the field is left out.
- Left out altogether: field curvature, sensor tilt, spherical aberration apart from the size of the shadow, locking screws (when the app asks for them, Done changes nothing), a reducer or flattener, vignetting, diffraction, the spider, and the movement of the baffle's shadow over the field.
- Turning a screw does not move the star, except where the focuser moves with the primary screws. A real star moves with every turn of either mirror.
- The field stars are up to 0.75 half-diagonals from the centre. Those above and below it are at 0.4, because the frame ends there. They are fainter than the centre star, so that the analysis of a single star finds that one.
