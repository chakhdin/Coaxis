# 02: All visible text is separate from the code

**What to build:** Every text the user can see comes from resource files, so that a translation can be added later without touching the code. English stays the only language. The wording does not change.

- Covers the views, the view models, and the messages raised in the core and camera layers.
- Texts with numbers use whole sentences with placeholders, not joined pieces.
- Log files and exception details meant for developers may stay in the code.
- Record the rule in the coding standards, so that later tickets follow it.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 01

**Status:** ready-for-agent

- [ ] A test fails when a resource key used by the code is missing or a resource is unused.
- [ ] Existing tests pass with unchanged expected wording.
- [ ] The coding standards state where texts live and how to add one.
- [ ] Needs manual verification: every page of the app shows its texts.
