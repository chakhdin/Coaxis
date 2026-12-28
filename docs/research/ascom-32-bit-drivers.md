# Can 64-bit Coaxis use older 32-bit ASCOM drivers?

Checked on 28/12/2026 in ASCOM's own documentation. Not yet tried on a Windows PC. "Inference" marks reasoning that no source states directly.

**Not directly when the driver is a DLL; yes when it is an EXE. A 32-bit DLL mount driver works through ASCOM Device Hub.**

- A driver comes as a DLL, which Windows loads into the app itself, or as an EXE (a "LocalServer"), which runs as a process of its own.
- DLL: "a 32-bit application cannot use a 64-bit DLL driver, and vice versa" [DEV]. Coaxis is a 64-bit app, so it cannot load a 32-bit DLL driver.
- EXE: "can be either a 32-bit or -64 bit executable, and be used by both 32-bit and 64-bit applications" [DEV]. ASCOM Platform 7 supplies templates only for this kind [DEV], so the problem concerns older drivers.
- Device Hub is an ASCOM program that passes commands on to a mount driver. The programs using it "can be either 64-bit or 32-bit"; Device Hub itself is a 32-bit program and supports only 32-bit DLL drivers [HUB].
- Inference: ASCOM Remote, which offers a driver over Alpaca, is another way round, because Coaxis then talks to it over the network.

## What Coaxis does

- When Windows cannot load a driver, the message says that it may be a 32-bit one and to choose ASCOM Device Hub instead, and then the driver in Device Hub's setup. The help says the same.
- Coaxis stays a 64-bit app only. A 32-bit version would have the same problem with 64-bit DLL drivers.

## Cameras

- Device Hub serves telescopes, domes and focusers, not cameras. For a 32-bit camera driver the app therefore suggests ASCOM Remote (the inference above), and to find the camera as an Alpaca one.

## Sources

- [DEV] ASCOM, developing for 32 and 64 bits: <https://www.ascom-standards.org/COMDeveloper/DevFor32And64Bits.htm>
- [HUB] ASCOM, Device Hub: <https://ascom-standards.org/FAQs/DevHub.htm>
