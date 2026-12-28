# Parity fixtures

Frames and expected results made by Collimation Buddy's Swift code at commit `737ab18`. The tests compare Coaxis' analysis, guidance, mount automation and file formats with them.

The Swift exporter that made these files is not in this repo; it is in Collimation Buddy under `windows/Parity/Export`. The files here are therefore fixed. When Coaxis is meant to behave differently, change or remove the fixtures concerned in the same commit and say why.

- `cases.json`, `inputs/`, `expected/`: ring analysis.
- `seeing/`, `guidance/`, `orientation/`, `profiles/`, `recording/`, `starrender/`, `sky/`, `mount/`, `sim/`: one folder per area; each `index.json` lists its cases.
