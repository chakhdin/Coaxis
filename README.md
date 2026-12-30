# Coaxis

Guided telescope collimation for Windows. Coaxis watches a defocused star through your camera and tells you which screw to turn, which way and by about how much.

**Status: early development, not ready for use.** At this stage it does what the Windows version of [Collimation Buddy](https://github.com/dewmercer/CollimationBuddy) does, for Schmidt-Cassegrain telescopes. A profile can be set to a Ritchey-Chrétien telescope, but the app does not have the full procedure for one yet: it guides the primary screws by the star in the center and the secondary screws by the astigmatism of the stars around it, but the user changes between these two steps and decides when both are good enough. A session that leads through both is planned; see `.scratch/coaxis/spec.md`. Mounts and motor focusers connect through ASCOM or Alpaca, and so do cameras other than ZWO and USB ones; this has been tested only against fake drivers so far. Older 32-bit ASCOM drivers need a detour: see `docs/research/ascom-32-bit-drivers.md`. Coaxis has not been tested on a real star yet.

## Build and test

You need Windows 10 or 11, a .NET SDK 8 or newer, and the .NET 8 runtime for the tests.

- Build the libraries and tests: `dotnet build Coaxis.sln`
- Run the tests: `dotnet test Coaxis.sln`
- Build the app, which the solution leaves out: `dotnet build Coaxis.App -p:Platform=x64`
- Publish the app to a folder: `dotnet publish Coaxis.App -c Release -p:Platform=x64 -o publish/Coaxis`

Start the app with `--data-folder PATH` to try it without touching your real settings.

## Layout

- `Coaxis.Core`: image analysis, guidance, mount automation and simulators.
- `Coaxis.Cameras`: camera drivers.
- `Coaxis.ViewModels`: the session and the panels, without a user interface.
- `Coaxis.App`: the WinUI 3 app.
- `Parity`: test data from Collimation Buddy.

## License

MIT; see `LICENSE`. Coaxis is based on Collimation Buddy by David Mercer, also under the MIT License. ZWO's camera library has its own license in `Vendor/ZWO/LICENSE.txt`.
