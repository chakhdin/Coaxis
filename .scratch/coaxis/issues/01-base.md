# 01: Collimation Buddy's Windows code runs as Coaxis

**What to build:** Coaxis starts on Windows as its own app, with everything Collimation Buddy's Windows version does at commit `737ab18` (ADR 0001). Copy only the Windows solution and the vendor files it needs, not the Swift code. The repo root holds the solution.

- Rename projects, namespaces, the executable, the window title and the data folder to Coaxis, so that both apps can be installed side by side.
- Keep David Mercer's copyright notice and SPDX lines in the copied files, his licence text, and the vendor licences. The app's About page names Collimation Buddy as the base.
- Keep the parity fixtures the tests read. Remove the exporter that needs Swift.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** None (can start immediately)

**Status:** ready-for-agent

- [ ] The solution builds and every copied test passes; the ticket's closing comment gives the number of tests before and after.
- [ ] No user-visible text calls the app Collimation Buddy, except the credits.
- [ ] Licence notices of Collimation Buddy and of each vendor library are present in the repo and in the published output.
- [ ] README says how to build, test and publish.
- [ ] Needs manual verification: the app starts, shows the simulated star and closes cleanly; its settings do not touch those of Collimation Buddy.
