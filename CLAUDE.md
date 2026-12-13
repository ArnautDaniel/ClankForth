# ClankForth: notes for an AI assistant

A small Forth in C built around actors: Erlang's actors, Factor's vocabularies and stack effects, Forth's
directness. Embedded in a program through `forth.h`, or run on its own (`clankforth`) as a server. Read `README.md`,
then `docs/forth.md` (the language), `docs/actors.md` (actors), `docs/debugging.md` (a running system).

## The language, in brief

- **Stack effects are checked**: `: name ( a b -- c ) ... ;` - `;` compares the code with its comment and warns where
  they differ (`strict!` or `CLANKFORTH_STRICT=1` makes a warning an error). Write the comment first, and believe it.
- **Locals** `{: a b | c -- :}` (in a definition only - `|` names locals that start at 0), set with `to`. Quotations
  `[: ... ;]` see them. Prefer locals to `swap rot pick`; no `>r r>` shuffles.
- **Sequences** (Factor's): lists, strings (`" text"`: one cell) and bytes take `each map filter reduce find` and
  the rest (docs/forth.md). Right after a quotation they are the walk itself, laid round the quotation's code - no
  call, its locals and its word's read as the word reads its own: prefer them to a `do` loop over `c@` and
  `b-push` - they cost about what the loop does, and say what is done.
- **Vocabularies** as Factor's: `IN: name`, `USING: a b ;`, `<PRIVATE ... PRIVATE>`, `vocab:word`. A file sees only
  what it asks for; a vocabulary is a file (`basis/a/b/b.fs` is `a.b`).
- **Objects** are known by a reference - a cell that is no address (`c@` of one is an error) and no number read from
  text: strings (`s" x"` is text by its address; `>string drop` an object; `string` gives the object as text,
  `s len` - what every text word takes; `>seq` text as a sequence - **no loop of `c@` over text, no address of a
  string's bytes**: sequence words, `s-slice`, `s-starts?`, a `byte-class` table), byte buffers, lists,
  maps (`s-at` / `s-at!` by text, `at` / `at!` by value), tuples (`TUPLE:`, `>>slot` / `slot>>`). Build text with `[: ... %s ... ;] build` or `format` (`"{} of {s}"`).
- **Memory by regions**: what a handler (or `with-scratch`) makes is freed when it ends; what must outlive it is
  rescued and named by the actor's state (`rescue-actor field !`: what its state no longer names is let go as a
  handler ends - run tests with `CLANKFORTH_COLLECT_ALWAYS=1` too), or the program's own (`rescue-all`: till
  `dispose`), or freed by hand (`dispose`, `json-free`). `timed` and `.objects` show what a word leaves alive.
- **Errors**: `abort" text"`, `x throw`, `[: ... ;] catch` (0, or nonzero and `error-message`).
- Defined behaviour: sums wrap; every address a script reaches is checked (not a sandbox: a script can do anything
  its program can - docs/hosts.md).

## Actors

- `message name ( args -- )`, `behaviour b  on name ( args -- ) ... ;  end-behaviour`, `state: s  cell field f
  end-state`, `b s s" name" spawn ( -- id )`, `args id send name` - what is sent is a copy, the receiver's own (the program's load-time objects go as they are). A
  handler handles one message at a time; it may
  `await kind` another actor's answer (others' messages are kept meanwhile). `sender` is who sent it.
- **No frames**: `serve` and a node's loop are rounds - what can run, runs; then a wait for what comes. A handler
  waits by the clock (`sleep-ms`, `await-within-ms`, `after`) or for a message; `yield` goes on at the next round.
  Frames (`wait`, `tick`, `actors-frame`) are the `frames` vocabulary's, a game host's whose loop runs them - never
  in `basis/`.
- **Preemption**: a handler runs a slice of steps (`slice-steps`), then the node's other actors have turns - so any
  two of a handler's words may have another actor's handler between them. **Never keep a handler's work in a plain
  `variable`** (every actor on the node shares it): use locals, the actor's state, a `task-variable` (each task its
  own), or a short `[: ... ;] atomically` for state the node's actors share (no waits inside it). The checker warns of
  a handler that writes one and reads it back; one meant to be shared is a `shared-variable`.
- **What blocks** (files, fsync, `shell`, `sleep-ms`, PBKDF2, a long text compressed) is done on worker threads
  while the handler waits; at the prompt it runs where it is. A word of C's is one step however long it works: one
  that works long counts its work against the slice (by its size: `forth_worked`; by the clock:
  `forth_work_steps`, `forth_slice_charge`), gives way in its middle (`forth_give_way` - holding nothing another's turn may free or move: no slot of the objects' table, no
  malloc'd block the task's end wouldn't free), or is a job (`forth_job_new`, as PBKDF2's). **No step that grows
  with the data and can't give way**: measure the longest wait (another actor's turns), not only the total.
  A long job goes to its own actor (`spawn-anywhere` puts it on the least busy node).
- **Failures**: `supervise` gives a node an errors actor - a failed handler logged, its actor told `start-over`;
  `essential` for those never killed. Nodes (`start-node`) are Forths on threads; actors on others are addresses.
  Or processes: `n as-nodes` at a program's top (system's) - a supervisor runs the program again for each node and
  starts one again when it ends; every node the same program, sharing nothing (`node-index`; a jsondb folder each).
- Web: `http` (routes, handlers per connection actor), `http.live` (a live page per actor: state fields, events,
  regions - what is outside them changing sends the whole body), `jsondb` (records as maps: `db-record`, `db-save`;
  queries by `json.query`, never JSON's text put together by hand), `sql`, `sqlite` - docs/http.md, docs/live.md,
  docs/jsondb.md, docs/sql.md, docs/sqlite.md.

## Practice

- **Simple first**: the smallest change that does the job; no new subsystem for a 10% win. Measure before
  optimising (`timed`, `.handler-times`, valgrind's callgrind); a performance change says what it measured.
- Forth in `core/` and `basis/` follows docs/forth.md's style: short words, a stack comment each, locals over
  juggling, comments that say why. C reads like the C around it; name every magic number.
- **Tests with every change** (`tests/test_*.fs`, `T{ ... -> ... }T`), a bug's test failing before its fix. Docs move
  with the code. Free what you keep: a test that makes objects checks `objects` comes back where it was.
- Preemption-safe library code: parser state in `task-variable`s; a cache read and swapped `atomically`, a copy
  taken before use if another may free it; never hold `net-input`'s address across a wait.

## The repository

- **Versions**: `forth.h`'s `CLANKFORTH_VERSION_*` (CMake reads them). Every change adds a line to CHANGELOG.md's
  Unreleased; a release bumps the version in the same pull request, then the merge is tagged `vX.Y.Z`. `forth.h` is
  the embedding API: a change to it is said in CHANGELOG and docs/hosts.md (how an embedder adapts). Pushing the tag
  makes the GitHub release (`.github/workflows/release.yml`: each platform's zip, the CHANGELOG section as its notes).
  The zips' updaters (`tools/update.sh`, `update.ps1`) read CHANGELOG's `## X.Y.Z - date` headings: keep that form.
- **A `Forth` is a handle**: the system's state is `src/forth_internal.h` (the system's own files'); what an embedder
  needs gets a function in `forth.h`, not a field made public.
- **The sources**: `src/forth.c` the core (interpreter, dictionary, compiler, tasks), `src/objects.c` (strings,
  lists, maps, tuples), `src/effects.c` (the stack checker), `src/actors.c` (the actor kernel), `src/native.c` (machine
  code, tasks as coroutines), `src/jobs.c` (the worker pool), `src/nodes.c` (Forths on threads), `src/system.c`
  (files, arguments, the clock), `src/foreign.c` (C libraries loaded and called: the `c` vocabulary - the one place
  a script's mistake is a crash), `src/crypto.c` (OpenSSL's work), `src/compress.c` (zlib's), `src/sqlite.c`
  (SQLite's: a pool of connections, each request a job), `src/net.c` (sockets and timers on actors - epoll on Linux,
  a completion port on Windows; TLS with OpenSSL), `src/devices.c` (a serial port, the terminal, another program -
  opened as streams net.c's loop watches). What one file has of another is declared in `forth_internal.h` and
  named `forth_...`; the rest is `static`.
- **The build**: Linux (x86-64, ARM64) and Windows (MinGW). By default everything is in: OpenSSL, zlib, the `c`
  vocabulary and - the `clankforth` program's, on Linux - mimalloc; SQLite is built in (`third_party/sqlite`, its
  amalgamation as released). A part may be left out by its option (`CLANKFORTH_OPENSSL`, `_ZLIB`, `_SQLITE`,
  `_FOREIGN`, `_MIMALLOC` =OFF - a small system's build): its file isn't compiled, its vocabulary says "is not in this
  build" (forth.c's `left_out`), and ctest skips the suites that need it. A new part that needs a library gets an
  option the same way. No fallback copies of what a library does: a part is its library's, or left out.
- **Defined behaviour in C**: arithmetic wraps through unsigned casts (no signed overflow); every address the
  scripts reach goes through `addr_n`.
- **An ESP32's build** (`esp-idf/components/clankforth`, CI's `esp-idf` job: an ESP-IDF component - no as-nodes, terminal or
  programs; a serial port is a UART (`port.c`); net's loop there is poll's, which `CLANKFORTH_NET_POLL=ON` builds on Linux - CI's `poll` job;
  `esp-idf/qemu/run.sh` runs suites on an emulated ESP32; a real board - a FireBeetle 2 ESP32-P4 - flashed and talked to:
  docs/firebeetle-p4.md): what ESP-IDF's C library lacks is answered in the component's `port.c`, not by `#ifdef`s through
  `src/`. Every task of a chip carries what is `_Thread_local` on its stack: a pointer or a few bytes, never a buffer.
  Its malloc aligns to 4 bytes: no check that malloc'd memory is on a cell's boundary. A thread's C stack there is
  tens of KB and of the chip's own RAM, as is what is `static`: no array of KBs on the stack or in a file's statics
  (malloc'd, when first needed); a table sized for a server gets its size as a `#ifndef FORTH_..._MAX` the
  component's CMakeLists.txt says less of (docs/small-devices.md, Memory).
- **A cell is 64 bits, a pointer may be 32** (CI's `m32` job; an ESP32): a pointer into a cell is
  `(Cell)(uintptr_t)p` (`PUSH_PTR(p)`), out of one `(T *)(uintptr_t)x`; a cell's limits are `INT64_MAX`, never
  `INTPTR_MAX`; memory the scripts read as cells is laid out in `Cell`s, never in pointers (`Word **` over code).
- **The library's Forth is built in** (cmake/embed.cmake): `core/prelude.fs`, and `basis/<a>/<a>.fs` the vocabulary
  `a`, `basis/<a>/<b>/<b>.fs` the vocabulary `a.b`. One using `net` loads only where the embedder gives `net`, one
  using `system` where it gives `system`. A new library: its own folder and a `tests/test_<a>.fs`.

```sh
cmake -S . -B build -G Ninja && ninja -C build && (cd build && ctest)   # tests run from inside build/
cd build && ./clankforth ../tests/test_json.fs                         # one suite
```

CI is the full check - gcc and clang with warnings as errors, sanitizers, Windows, ARM64
(threaded throughout), a fuzzer, ThreadSanitizer (`tests/tsan_stress.fs`), SQL Server. Locally, run the suites a
change touches; push, and read CI.
