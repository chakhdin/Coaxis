# 01: Collimation Buddy's Windows code runs as Coaxis

**What to build:** Coaxis starts on Windows as its own app, with everything Collimation Buddy's Windows version does at commit `737ab18` (ADR 0001). Copy only the Windows solution and the vendor files it needs, not the Swift code. The repo root holds the solution.

- Rename projects, namespaces, the executable, the window title and the data folder to Coaxis, so that both apps can be installed side by side.
- Keep David Mercer's copyright notice and SPDX lines in the copied files, his licence text, and the vendor licences. The app's About page names Collimation Buddy as the base.
- Keep the parity fixtures the tests read. Remove the exporter that needs Swift.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** None (can start immediately)

**Status:** done

- [x] The solution builds and every copied test passes; the ticket's closing comment gives the number of tests before and after.
- [x] No user-visible text calls the app Collimation Buddy, except the credits.
- [x] Licence notices of Collimation Buddy and of each vendor library are present in the repo and in the published output.
- [x] README says how to build, test and publish.
- [x] Needs manual verification: the app starts, shows the simulated star and closes cleanly; its settings do not touch those of Collimation Buddy.

## Comments

28/12/2026, closed:
Collimation Buddy's Windows projects at `737ab18` were copied to the repo root and renamed. Tests: 1192 before and 1192 after (Core 855, ViewModels 243, Cameras 94), all passing on Windows 10. One test was replaced: the comparison of the About texts with the Swift source became a test that Collimation Buddy is credited. The Swift exporter, the Swift-only vendor files and the macOS ZWO library were left out. The version starts at 0.1.0. README, PRIVACY and the About links are Coaxis' own.

Checked on Windows 10 with the published app and a separate data folder: it starts as "Coaxis", shows the simulated star and closes with exit code 0. The default data folder is `%LOCALAPPDATA%\Coaxis` and recordings go to `Documents\Coaxis`, so nothing is shared with Collimation Buddy.

Left as is: the app icon is still Collimation Buddy's.
