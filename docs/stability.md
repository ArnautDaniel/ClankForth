# Stability

What a program built on ClankForth can count on from one release to the next, and how a change that breaks it is
made and said.

## Versions

A release is `X.Y.Z` (`forth.h`'s `CLANKFORTH_VERSION_*`), tagged `vX.Y.Z` on the merge that makes it.

- **Before 1.0** a minor release (`0.Y.0`) may break a program; a patch release (`0.Y.Z`) never does - fixes and
  additions only.
- **From 1.0** only a major release breaks one.
- **Pin a tag**, not the branch. The repository's default branch moves between releases, and what it has under
  CHANGELOG's *Unreleased* - breaking changes included - is not a release until it is tagged.

## What breaks a program

- A word removed or renamed, in the core (`forth`) or in a vocabulary the docs describe.
- A word's stack effect changed, or what it does: its result, its errors, what it lets go, a default it takes.
- `forth.h`, the embedding API: a function's signature, a type a host reads, a value it is given.
- What is kept on disk or sent between processes: jsondb's log and snapshot, a message between process nodes,
  live.js's messages to its page.

Not breaking: a new word or vocabulary (it may hide one of a program's - said as it loads, below), a new warning, a
program made faster, and a fix to what contradicted its docs. A fix that a program may have leaned on is said in
CHANGELOG as one.

A vocabulary's private words (`name.private`), the C files' insides (`src/forth_internal.h`) and anything the docs
don't describe are the system's own: they change without notice.

## How a breaking change is made

1. **In a minor release** (before 1.0; a major one after), never a patch release.
2. **Said in CHANGELOG** - its line begins "**... - a breaking change**" - and **in docs/hosts.md** under a heading for
   the release, saying what a program or a host changes ("check", "rebuild", "change", with the words to look for).
3. **Renamed, not removed, where it can be**: the old word kept for one minor release (from 1.0: till the next major), marked `deprecated" use
   new-word"` - each place a program compiles it is warned of, as it loads (a warning, never an error: a program
   loaded under `strict!` loads on while it moves). The release after removes it (from 1.0: the next major).
4. **A warning where the change can be seen as code compiles**, rather than an error found only when the code runs:
   the stack checker's effects, a word that hides another (the core's, or one seen through `USING:`), `format`'s
   holes counted against a literal template, `deprecated"`.

## Before a release

- The full CI: gcc and clang with warnings as errors, the sanitizers, Windows, ARM64, ThreadSanitizer, the fuzzer.
- Every suite again with `CLANKFORTH_COLLECT_ALWAYS=1` (CI's second pass): what an actor's state doesn't name is
  let go at every handler's end - a slip shows at once, not one day under load.
- **The soak** (`tests/soak_live.fs`): 20 live pages, each taking events, running a timer that starts itself again
  and seeing a watched collection's changes, every page's state checked against what it was sent, and the objects
  counted back after. Under ctest it runs 5 seconds; before a release, `SOAK_SECONDS=3600`, with and without
  `CLANKFORTH_COLLECT_ALWAYS`.
- `bench/run.sh`: the numbers by the clock kept beside the instructions counted, release to release.
