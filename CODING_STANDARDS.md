# Coding standards

Applied at review. Each rule is a judgement call; check every rule against every changed file.

## Spec fidelity

- The change does what the issue's acceptance criteria and the quoted spec stories say, word for word. A criterion the code skips, or narrows ("not in this issue's criteria") while the spec asks for it, is a finding.
- Behaviour that only shows at run time (timing, ordering, concurrency) is traced through the code path that runs it, not just the code that sets it up.

## Domain language

- Names, comments and test names use the terms in `GLOSSARY.md` (if present). A word listed under _Avoid_ used for that glossary concept is a finding. The same word in an unrelated sense is fine.

## Comments

- Every comment and doc comment states what the code does now. A comment naming a mechanism, unit or type the code no longer uses is a finding.
- An empty `catch` carries a one-line comment saying why the error is ignored.

## Consistency with the existing code

- New code matches the file it lands in: member order, imports, formatting and naming.
- One concept has one implementation: before a new loop, formatter or key list, look for the existing one and reuse it.

## Texts

- Every text the user can see, hear or have read out by a screen reader lives in the `Texts.resx` of its project (`Coaxis.Core`, `Coaxis.Cameras`, `Coaxis.ViewModels`, `Coaxis.App`), never in the code. This includes the help, the About content, the mount's protocol log and the messages of exceptions that the app shows.
- To add a text: add a `<data>` entry with a key that says where it is used (`MountConnect`), and a `<comment>` when a translator cannot guess what a placeholder stands for. Read it with `Texts.Get("Key")`, or `Texts.Format("Key", value)` when it has placeholders. In XAML write `{local:ResourceText Key=Key}`.
- Write the key as a literal in the call: `TextsTests` looks for it, and fails when a key has no text or a text has no use.
- A text with a number or a name in it is a whole sentence with placeholders (`{0} of {1} frames`), not joined pieces. Singular and plural, and "tighten" and "loosen", are separate texts.
- Never compare a shown text to decide what to do; use the state behind it.
- These may stay in the code: file names, keys and identifiers, the crash file, the developer's report on recordings, protocol command names, details of exceptions meant for developers (wrong arguments, damaged files), the words that voice recognition listens for, and signs without words (a dash, an arrow).

## Tests

- Each behaviour change has a test that fails without it.
- Code that reads live system data has a test that checks the values are plausible against an independent source, not just non-empty.

## Coaxis

- Every code file starts with its path, a Purpose comment, the copyright notice and the SPDX line, like the files around it. Files that came from Collimation Buddy keep David Mercer's notice.
- Public and private members have doc comments, as in the existing code.
- `Coaxis.App` holds only XAML, drawing and Windows services. Anything that can be calculated without a window goes in the other projects, with tests.
- Use nothing newer than C# 12 in the projects that set that version.
- A new library or data source is credited in the About content.
- A change in what the user sees updates the matching help topic.
