# 16: Help, licences and release package

**What to build:** Any amateur can download Coaxis, start it and learn it without other documents.

- The help covers SCT and RC sessions, mount, camera, focuser, the simulated star and what "collimated" means.
- README and help list what has been tested on real equipment and what only in simulation.
- The About page lists every library with its licence.
- GitHub Actions builds and tests the solution, and makes a portable package.
- Publishing a release stays a manual step for the user.

Spec: `.scratch/coaxis/spec.md`.

**Blocked by:** 10, 15

**Status:** ready-for-agent

- [ ] The package starts on a Windows PC without a .NET installation, or README says what to install.
- [ ] The package holds all licence texts and vendor libraries.
- [ ] Help topics match the texts and names used in the app and in the glossary.
- [ ] Needs manual verification: start the package from an empty folder.
