# 02: All visible text is separate from the code

**What to build:** Every text the user can see comes from resource files, so that a translation can be added later without touching the code. English stays the only language. The wording does not change.

- Covers the views, the view models, and the messages raised in the core and camera layers.
- Texts with numbers use whole sentences with placeholders, not joined pieces.
- Log files and exception details meant for developers may stay in the code.
- Record the rule in the coding standards, so that later tickets follow it.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 01

**Status:** needs-verification

- [x] A test fails when a resource key used by the code is missing or a resource is unused.
- [x] Existing tests pass with unchanged expected wording.
- [x] The coding standards state where texts live and how to add one.
- [ ] Needs manual verification: every page of the app shows its texts.

## Comments

28/12/2026, closed:
Every text the user sees, hears or gets from a screen reader now comes from a Texts.resx in its project: Core, Cameras, ViewModels and App. English only; the wording is unchanged.

Key decisions:
- Code reads a text with Texts.Get("Key") or Texts.Format("Key", values). XAML uses {local:ResourceText Key=Key}, a markup extension that is meant to work inside DataTemplates too. A missing key shows the key instead of stopping the app.
- Joined pieces became whole sentences with placeholders: tolerance, sleep and unreadable-settings messages, spoken instructions, singular and plural.
- The mount's protocol log, the help, the About content, and star and constellation names are included. Left in the code: the developer's report on recordings, protocol command names, developer exception details, the crash file, and the words voice recognition listens for.
- The button over the picture no longer compares its shown text; the mount panel gives its screen-reader name.
- TextsTests (Coaxis.Core.Tests) reads the source of all four projects. It fails on a key without a text, an unused text, a key that is not a literal, and a literal text in XAML. Each was tried with a deliberate mistake, except the non-literal key, which it reported on a real call.
- CODING_STANDARDS.md has a Texts section: where texts live and how to add one.

Checked on Linux: the solution builds and all tests outside WindowsOnly pass. With the resource values put back, the XAML, help and About wording equals the original. The C# of Coaxis.App was compiled against the Windows references without the XAML step; its XAML has not been compiled and the app has not been run.

Needs manual verification:
- Every page shows its texts, and no key names such as MountConnect: main page (wide and narrow window), Mount, Camera, Settings, Stars, History (with a session opened), How to Collimate and About.
- Texts inside lists: Apply on a screw step (simulated star), Sync and Go in Stars, Before, After and Delete in History.
- Window title Coaxis, and the dialogs for a new profile, deleting a profile and closing while the mount may move.
- The altitude steppers in Stars show a degree sign.
- Narrator reads the arrows, Stop, Recenter and the steppers' buttons.

28/12/2026, comment:
Review of 1f1fd02:

Checked against the issue, the spec (Interface: visible text separate from the code) and every rule in the coding standards. The old wording was compared with the resource files by a script, and so was the number of values passed for each text's placeholders: no differences.

Found and fixed:
- The mount coordinator still compared the shown message with the 'may still be moving' texts to decide whether to clear or replace it, which the new Texts rule forbids. It now keeps a flag for that. Existing tests cover it; behaviour is unchanged.
- The session compared the status message in the same way to clear a refused camera setting. It now keeps a flag too.
- About 70 texts had placeholders that a translator could not guess, such as '{0}, {1}, {2}', without the comment that the standards ask for. They now have one.

Not changed: the four Texts.resx files carry David Mercer's notice, because their wording comes from Collimation Buddy.

Build and all tests outside WindowsOnly pass on Linux. Coaxis.App was only read, not built.

Needs manual verification: unchanged, the list in the comment above.

28/12/2026, comment:
Checked on Windows: the message when closing while the mount may still be moving. The rest of the manual list is still open.
Setup: Windows 10, ASCOM Platform 7.1.3 with OmniSim, and a test Alpaca server with a star camera that follows the simulated mount and can fake faults. No real mount or camera was used.
