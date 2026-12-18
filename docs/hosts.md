# ClankForth in a host

What a host (the program that embeds ClankForth: OpenHuey, OpenMizzurna, ClankMUD) builds against is `src/forth.h`,
and `src/actors.h` for the actor kernel. A `Forth` is a handle there. The system's state itself is
`src/forth_internal.h`: the system's own files', changed without notice.

The API has a version (`CLANKFORTH_VERSION` in `forth.h`; `forth_version()` the library's): its major number goes up
when a host must change something (before 1.0, its minor), and CHANGELOG.md says what, pointing here for how. A host
that must build against more than one version tests `CLANKFORTH_VERSION_NUMBER` (`#if CLANKFORTH_VERSION_NUMBER >=
10100`).

A program on top of ClankForth - a host, or scripts run by the tool - can carry [docs/host-notes.md](host-notes.md)
in its repository (as its `CLAUDE.md` or `AGENTS.md`): how its Forth is meant to be written, and whether it needs a
host at all.

Words (`Word`), vocabularies (`Vocab`) and tasks (`Task`) are structs in `forth.h`: a primitive is handed a `Word`
and may read its `body`; a host that leaves the stacks as it found them reads `forth_task(f)->sp`.

## 1.0.0: the prompt is an actor, its line says which and its stack (a repl's client: check; a host's prompt: a choice)

- A repl session's last line is `ok root#3 <2> 1 2` - `ok`, the actor the session is (`root`, the prompt's own,
  till it attaches: `room#42`), its stack as `.s` prints it - where it was `ok` or `ok room#42`; after an error
  `error root#3 <0>` where it was `error`. A client that compared the whole line reads its first word instead
  (`ok`, `error`, `compiling`, `bye`).
- A session - and the tool's prompt - is an actor of its own, `root`, made when the first begins: one more actor
  among a program's (`.actors` lists it, `actors-alive` counts it), its id the next free one. A program that runs
  no prompt and listens for no repl has none. What `forth_eval` runs for a host runs as nobody (-1), as before.
- A host's own prompt can be the same: `forth_prompt_actor(f)` (actors.h) before each line - the actor attached,
  or root, made if need be - and `forth_prompt_status(f, forth_task(f), buf, n)` after it, which writes
  `root#3 <2> 1 2` (`forth_stack_text(f, t, buf, n)`, forth.h: the stack's part, for a host without actors).
  Nothing changes for one that calls neither.

## 1.0.0: a cell is 64 bits everywhere (nothing to do; a 32-bit host: check)

- `Cell` is `int64_t` and `UCell` `uint64_t` (they were `intptr_t`, `uintptr_t`): the same type on a 64-bit machine -
  a host there changes nothing. ClankForth now builds for a machine of 32-bit pointers (`-m32`; an ESP32 next), its
  cells 64 bits there too.
- **A host built for 32 bits**: a pointer goes into a cell as `(Cell)(uintptr_t)p` and comes back as
  `(T *)(uintptr_t)x` - a cast straight between them is the compiler's warning, and would carry a pointer's top bit
  up through the cell. A struct of the host's that scripts read with `@` has cells where `@` reads (8 bytes): a
  pointer field there (4 bytes) is read with `l@`, or made a `Cell`.

## 0.99.2: a host's own words - text in and out, bytes in messages (nothing to do; a choice); devices on the loop (nothing to do)

- **`forth_host_words(f, "name", words, n)`** (forth.h, new): a table of `ForthHostWord { name, code, effect }` defined
  in a vocabulary of the host's, marked loaded - its scripts say `USING: name ;`. It does what a host did by hand
  (`forth_vocab`, `forth_set_current`, `v->state = VOCAB_LOADED`, `forth_prim` and `forth_set_effect` for each).
- **`forth_pop_text(f, &len, "word")`** (new): a primitive's text argument ( addr len ), the address a string's
  reference (`string`, a string object's) or bytes' or memory's - checked as the scripts' own text words check it.
  A host's word that read `addr` as memory itself (`(void *)addr`) had its scripts give the bytes' address of a
  string (`s-bytes`, and before it nothing: a reference read as memory); with this it takes what every text word
  takes. **`forth_memory(f, addr, n)`**: the scripts' memory, checked (an error, not a crash, for what isn't
  theirs). **`forth_push_text(f, s, n)`**: text given back, a new string ( -- s len ).
- **`forth_message_bytes(f, p, n)`** (new): bytes for a message the host sends (`forth_actor_send`): the receiving
  handler's own, freed as its handler ends. A host that sent the address of its own buffer (`addr len`) had a race:
  the buffer filled again - the next poll - while a handler was still reading it, its slice over (preemption) or
  not yet begun. Send the bytes instead: `args[0] = forth_message_bytes(f, buf, n);` and the handler reads them with
  `b-data` (or as a sequence).
- **Serial ports, the terminal, other programs** are the net vocabulary's (`serial-open`, `terminal-open`,
  `program-open`: docs/net.md): a host that polled a device's descriptor itself, beside `forth_net_poll`, can leave
  it to the loop - and a host that was only that (serial and a terminal) is a script for the `clankforth` tool.

## 0.10.12: http's answer-head is answer-bytes (a host's scripts: check)

- `answer-head ( status req -- b )` - the status line and headers, the blank line the caller's to add - is
  `answer-bytes ( a n status length req -- b )`: the whole answer, `a n` its body after the blank line, `length` its
  Content-Length (-1: none said). `101 r answer-head ... s\" \r\n" b b-append` is `0 0 101 -1 r answer-bytes`.

## 0.10.11: a request's params and attrs are 0 till first said (a host's scripts: check)

- http's request tuple makes its `params` and `attrs` maps when something is first kept in them: a script that reads
  `params>>` or `attrs>>` itself gets 0 for a request that has none. `req-param`, `req-attr` and `req-attr!` are as
  they were - use them.

## 0.10.1: SQLite built in (nothing to do)

- The library compiles SQLite 3.54.1's amalgamation into itself (`third_party/sqlite`, an object library of CMake's:
  `clankforth-sqlite`) - no new library to find or link; a build takes about a minute more, the library 1.5 MB more.
  Its words (`(sqlite-open)` ...) are given with `forth_system`, as files are: a host without `system` has no
  `sqlite`. A host that links SQLite of its own links two copies - each its own symbols' (`sqlite3_*`): link the
  library before the host's SQLite, or use ours (`#include "sqlite3.h"` from `third_party/sqlite`).

## 0.10.0: a live page's params - the query's names under "query" (a host's views: check)

- `http.live`'s `params` (a mount's, a `request:` word's) had the route's `:names` and the query's in one map, and
  `request:` adds to the same map: a query's name could pose as what `request:` puts there (`?as-user=7` read where
  the session's user was meant). The query's names are under `"query"` now, a map of their own: `s" page" p json-text`
  becomes `s" page" s" query" p json-map json-text`; the route's `:names` are where they were. A view that read a
  query's name at the top reads nothing there now - search the views for each query name they read.

## 0.9.0: actors.h's kernel kinds - `ask-receipt`, `receipt` (rebuild)

- `FORTH_KIND_ASK_RECEIPT` and `FORTH_KIND_RECEIPT` are new kernel kinds, before `FORTH_KERNEL_KINDS`: a host that
  numbers kinds of its own from `FORTH_KERNEL_KINDS` rebuilds (its numbers move by two); one that names them, nothing.

## 0.9.0: one build - OpenSSL, zlib, mimalloc required (rebuild; check); objects are references (a host's scripts: check); nodes as processes (nothing to do; a choice); long work gives way (a choice; check)

- **What an actor no longer names is let go** as a handler ends (docs/actors.md): an object it rescued that no
  field of its state leads to. A script that kept an actor's object only in a `variable` (or only in a list made at
  load that no field names) keeps it by `rescue-all`, or names it in the state. Run the scripts' tests once with
  `CLANKFORTH_COLLECT_ALWAYS=1`: what would be let go one day is let go at once, and the use of it an error said.
- **What a message carries is a copy** (docs/actors.md, An actor's objects): an object an actor made or keeps,
  sent, is the receiver's own copy - it was the same object (a made one given away, a kept one by reference). A
  script changes where it relied on that:
  - a receiver that keeps what it is sent rescues it (`rescue-actor field !`): its copy is its handler's, freed as
    the handler ends. (One that was sent a kept object and stored the cell was reading the sender's.)
  - a sender that changed an object after sending it, for the receiver to see - or a receiver for the sender - sends
    it again, or keeps it in one actor that the others ask.
  - `rescue-actor` of one of the program's own (made at load, kept by `rescue-all`) leaves it where it is: it took
    it into the actor's region, to go when that actor did.
  Objects made as the program loads - a router, a model - are shared as they were.
- **An object is known by a reference, not its address** (docs/forth.md, Objects). Nothing in `forth.h` changes -
  a host passes and is given cells as before - but a host's scripts that used a string's cell as an address do:
  - text made by a word (`>string`, `s+`, `format`, `read-file` ...: `s len`) or given by `string` has a reference
    for its first cell. Every word that takes text takes it; what reads memory doesn't - `s i + c@`, `s 1+`, a
    piece cut by `s at +  n at -`. Such a word is written with the sequences' words (`a n >seq`, then `each`, `nth`,
    `index`; `s-slice` for a piece: docs/forth.md, Objects) - as the library's own are - or, to go on as it was,
    begins `a n s-bytes drop to a` (the bytes' address from there on). The error says so where it happens: `an object where an address
    belongs`.
  - a cell printed, or kept in a file, that was an object is a large number now (4.6 million million million and
    up), another each run as an address was; one compared with `0>` is positive as before.
  - a function of C's called by the `c` vocabulary is given a string's bytes where a script gives it the string.
  - a host's own primitive that took text by `forth_pop` and used the cell as a pointer: none of `forth.h`'s
    functions did; one that does asks the script for `s-bytes`.

- **`forth_set_program(f, argc, argv)`** (forth.h, new): how the program was started - what `n as-nodes` runs again
  for each node, a process of its own (docs/actors.md, Nodes as processes). A host whose scripts may say `as-nodes`
  calls it once, with its `main`'s arguments, before they run; `forth_tool_main` does. A host that doesn't: `as-nodes`
  is an error saying so, and nothing else changes. The process started again is the host's own program: it must come
  to the same script by the same command line (the node is told which it is by its environment, `CLANKFORTH_NODE`).
- **One build**: Linux (x86-64, ARM64) and Windows (MinGW) only, and no options that leave a part out:
  `CLANKFORTH_TLS`, `CLANKFORTH_ZLIB`, `CLANKFORTH_CHECKER`, `CLANKFORTH_EPOLL` and `CLANKFORTH_IOCP` are gone. The
  library links OpenSSL (`OpenSSL::SSL`, `OpenSSL::Crypto`) and zlib (`ZLIB::ZLIB`), public - CMake fails without
  them; `crypto`'s work is OpenSSL's, `compression`'s zlib's (their own code is gone). Net waits with epoll on Linux,
  a completion port on Windows. The stack checker is always there (`src/effects_none.c`, `effects-checked?`,
  `checker-tests` are gone; `compressed-by` too). `CLANKFORTH_NODES` and `CLANKFORTH_FOREIGN` are gone too: threads
  (nodes, the worker pool) and the `c` vocabulary are always there. A host that compiles the sources itself links
  OpenSSL, zlib, pthreads and the loader (`-ldl`), and defines nothing: the platform says epoll or a completion port.
- **mimalloc**: on Linux the `clankforth` program (not the library) links mimalloc, required - the work queue's
  pages 6% fewer instructions, 8% less memory at its peak. Not with the sanitizers or the fuzzers. A host linking
  the library keeps its own allocator; one that wants mimalloc links it (and `forth_memory_steady()` then sets its
  pages to be handed back as they are freed - and, mimalloc 3, no transparent huge pages: 0.10.10 - and the idle
  trim collects). A container that runs the program ships
  `libmimalloc2.0` (the Dockerfile does).
- **`forth_memory_steady()`** (forth.h, new): the process's allocator set so that a great many objects let go at
  once don't stop the program for milliseconds (glibc: `M_MXFAST` 0 - small freed blocks joined as they are freed,
  not all at once later - and the heap's top left to the idle loop's trim; elsewhere it does nothing). It is the
  whole process's `malloc`, so the library doesn't decide it: a server calls it once, before `forth_new`
  (`forth_tool_main` does); a game that has its own allocator's settings doesn't.
- **Numbers and the locale**: floats are read and written by the C library (`strtod`, `printf`), which follow the
  process's `LC_NUMERIC`. A host that calls `setlocale(LC_ALL, "")` on a system whose decimal point is a comma
  calls `setlocale(LC_NUMERIC, "C")` after it - else `1.5` in JSON is an error and a float is written `1,5`.
  (`forth_tool_main` sets no locale: "C".)
- **A handler's objects are let go by its own task as it ends**, giving way if they are very many - so with slices on
  (`forth_set_slice`) a handler that made tens of thousands of objects is at its handler for a few more turns after
  its last word, and the count of objects falls over those turns, not at once. A host that runs a handler and counts
  objects right after waits for the actor to be idle. Without slices, or threaded: as before.

## 0.8.0: frames are a host's; a node of thousands of quiet actors and sockets (rebuild; a host's scripts: change)

- **Frames are their own vocabulary** (change): `wait`, `frame`, `tick-tasks`, `tasks-paused!`, `actors-frame`,
  `actors-frames`, `await-within`, `failure-frame` and the messages `tick`, `frame-end`, `held-tick` are `frames`'
  now, not everyone's: a script that uses one says `USING: frames ;` (the error names the vocabulary: `unknown word
  wait (in vocabulary frames: add it to USING:)`), or writes `frames:wait`. A host whose loop calls
  `forth_run_tasks` and `forth_actors_frame` each frame changes nothing in C: its frames are counted as ever, a
  handler that yields goes on at its next frame, `forth_actors_go_on` between frames runs only those that gave way.
- **`serve` and a node's loop count no frames** (check): they ran one every 16 ms. They are rounds now - what can
  run, runs; then a wait for what comes - so `wait`, `await-within` and `tick` have no meaning under them: `wait` and
  `await-within` are errors there, and `tick` is never sent. A script served by `serve` that timed things in frames
  uses the clock: `ms sleep-ms`, `ms await-within-ms kind`, `ms after`. `yield` goes on at the next round.
- **`forth_round(f)`** (forth.h, new): a round, for a host that serves with a loop of its own - `ms =
  forth_round(f); forth_net_poll(f, ms);` is `serve`. It gives how long the loop may wait (0 while something can
  run). `round ( -- ms )` and `rounds ( -- n )` are the same for a script. `deliver` now also goes on with a handler
  that yielded (it is the actors' part of a round); `forth_actors_go_on` does not.
- `trace-on`, `.recent`, `.failures` and `.actor` say when by the clock (ms since the actors began), not by a frame
  number; `failure-ms ( n -- ms )` beside `failure-frame`.
- **`CLANKFORTH_EPOLL`** (CMake, on by default, Linux only): `net` waits for its sockets with `epoll`. A host that
  builds the sources itself defines `CLANKFORTH_EPOLL` for the same, or leaves it out for `poll`.
- **`CLANKFORTH_IOCP`** (CMake, on by default, Windows only): `net` waits with a completion port, so a wake costs
  what happened, not a look at every socket held. A host that builds the sources itself defines `CLANKFORTH_IOCP`
  for the same, or leaves it out for `WSAPoll` (`net-waits` says which a build has). Nothing changes for a host whose loop calls `forth_net_poll`; one
  that hands the system's sockets to a completion port of its own can't have both (a socket has one port).
- Timers' ids (`after`) are still each its own, but no longer count up by one: a script must not do arithmetic on
  them (none of the library's did).
- **An actor's handlers are lent a task** (check): an idle actor has none, so `base`, `error-message` and
  task-variables are a handler's - each starts decimal, its task-variables 0 - where they were the actor's, kept from
  one handler to its next. A script that left `hex` set for its actor's later handlers, or read in one handler a
  task-variable an earlier one set, keeps that in the actor's state instead. `me` inside a handler names the task
  lent, not the actor (`self` does). Nothing changes for a host: `forth_task_new` and the tasks a host runs itself
  are as they were.

## 0.7.1: the c vocabulary (nothing to do; a choice); a name in two vocabularies (check)

- **A name two vocabularies have**: a file defining a word named as one of a vocabulary it uses is no longer warned
  (`x hides vocab:x`); a bare name that two vocabularies *it uses* both have is, at each use (`x is ambiguous here:
  a:x and b:x ...`), whatever their stack effects. Scripts that layer vocabularies and lean on "the later in USING:
  wins" - an `engine` and a game's own over it, both used by a third file - now get that warning (an error with
  `CLANKFORTH_STRICT`): write `game:x`, or have the third file use only the one it means.
- `forth_c(f)` (forth.h) gives a Forth the `c` vocabulary: C libraries loaded and their functions called
  (docs/c.md). A host that doesn't call it is as it was. One that does lets its scripts call anything the process
  can, with C's safety: a wrong stack comment is a crash, not an error - for scripts the host trusts as its own
  code, not for mods. The library links the system's loader (`${CMAKE_DL_LIBS}`) unless built with
  `-DCLANKFORTH_FOREIGN=OFF`.

## 0.7.0: memory given back, a faster server (rebuild; nothing to change)

`forth.h` is as it was. What a host may notice:

- **Freed memory handed back**: `serve` and the nodes' loops trim the allocator's free memory when idle
  (`malloc_trim` with glibc, `HeapCompact` on Windows - the process's heap, so the host's freed memory too). A host
  with a loop of its own is left alone (a trim may take milliseconds: not in a game's frame); its scripts can
  `trim-memory` where a pause is no matter - after a level is unloaded, say - and `process-bytes`, `memory-trims`
  say what it did (system).
- **Objects' blocks are kept for the next**: up to 64 blocks of each size from 16 to 256 bytes stay with the Forth
  (a few hundred KB) until `forth_free`. A leak checker sees them as reachable, not lost; a tool that looks for a
  use after free (valgrind, AddressSanitizer) no longer sees one of a small object's block - a script can't make
  one: every object's address is checked.
- **More words written in line** by the native backend: `@` `!` `c@` `c!`, a frame of locals, `within` `true`
  `false` `0<=` `0>=`. A host's own word of one of those names is still called (the core's are the ones in line);
  memory a host lent (`forth_guard`) is checked by the primitive, as before.
- `CLANKFORTH_CODE_MAP=file` in the environment lists each definition's machine code for a profiler
  (docs/debugging.md): off unless set.
- **Apps**: http's `parse-headers ( seq m -- flag )` takes a head's lines after its first as a string (a slice:
  `lines-after`), not a list of its lines; `fields>map` is the primitive under it. Nothing else of http's, json's or sql's changed
  its stack effect.

## 0.6.1: actor-slow (rebuild)

- A new kernel kind, `actor-slow ( id kind ms -- )` (`FORTH_KIND_ACTOR_SLOW`, actors.h): the kinds a host declares
  move by one again - rebuild. A host's errors actor is told a handler that held its node (stdout's `slow:` line only
  with none).

## 0.6.0: preemption, each task's own state, work off the node, placement (rebuild; check)

- **Slices, off unless asked**: `forth_set_slice(f, steps)` gives each actor handler that many steps a turn, then
  another's (it goes on in a later turn) - `FORTH_SLICE_STEPS` (20000) suits a server; the `clankforth` tool sets it.
  A host whose loop runs the actors once a frame (a game's) leaves it off, or calls `forth_actors_go_on(f)` between
  frames - while `forth_actors_runnable(f)` is true a handler is ready to go on, so its loop shouldn't sleep. A node
  `start-node` makes is sliced as the node that made it.
- **Work that blocks** (`src/jobs.c`), only where handlers are sliced (`forth_set_slice`: a host that doesn't ask,
  as a game, keeps every word working where it is called): in an actor's handler, the system vocabulary's file words,
  `file-sync`, `shell`, `shell-output` and crypto's PBKDF2 are done on a pool of worker threads (POSIX threads: built
  with `CLANKFORTH_NODES`), and `sleep-ms` is a timed wait - the handler waiting, its node going on. A host's loop
  wakes as a job ends as it does for a message from another node. (The job functions are the system's own, in
  forth_internal.h - not yet an API for a host's primitives.)
- A host's `forth_set_budget` around a `forth_call` inside a sliced handler limits each slice, not the whole call.
- **Placement**: `spawn-on`, `spawn-anywhere` (docs/actors.md) - a new kernel kind, `placed ( addr -- )`
  (`FORTH_KIND_PLACED`, actors.h): the kinds a host declares are numbered one later - rebuild, and don't keep their
  numbers anywhere but in code built with this header; a node's load is worked out in `forth_round` (serve, the nodes' loops): a host
  with its own loop has 0 for its node's load (least-busy-node sends work elsewhere only when another is busier).
- **Each task's own, no longer the Forth's**: `base` (a host's `hex` at its prompt no longer changes a task's
  numbers), `error-message` (the running task's last error - `forth_last_error` is still the Forth's last), `n>str`'s
  and `$clear $+ $@`'s buffers. A host's own words that keep state between the words they call, where an actor's
  handler runs them, use `task-variable` or `atomically` (docs/actors.md, What a handler may keep where).

## 0.5.10: a bigger return stack (rebuild)

- `Task`'s return stack is `rs[RSTACK_CELLS]` (1024), no longer `rs[STACK_CELLS]` (256): a task is 6 KB bigger, its
  fields after `rs` elsewhere. A host built with ClankForth (as a submodule is) is rebuilt and changes nothing; one
  that reads `t->rp` against `STACK_CELLS` reads it against `RSTACK_CELLS`.
- The rest is scripts': templates refuse a hole escaping can't make safe, `http.websocket` refuses another site's
  Origin (`ws-allow-origin`), the repl ends a session that sends HTTP - CHANGELOG.md has them.

## 0.5.3: `;` with cells left on the stack (check)

- `;` (and `;]`) now refuse a definition that leaves the data stack deeper than it began - an `if`, a loop or a `[:`
  not ended, which used to compile into a jump to address 0. A host's own defining word that keeps a value on the
  stack while the definition compiles, for its `;` to take, gets "`;` : an if, a begin or a do not ended": keep the
  value elsewhere (a variable, the word being defined) instead.

## 0.5.0: net's limits, a lingering close (nothing to do; check)

- `forth.h` and `actors.h` are as they were. A host whose scripts use `net` (a MUD's telnet sockets) gets two limits
  on each connection, 64 MiB each: what has come and not been taken (past it the socket isn't read till some is:
  `net-input-max!`) and what waits to go (a `net-write` past it ends the connection: `net-output-max!`). A
  connection that sends more than that before its script takes any, or a client that never reads, raises them.
- `net-close` lingers: sending shut, what still comes read and let go for up to 2 s before the socket is closed (so
  the other end gets the last bytes, not a reset). The handle names nothing from the close on, as before.

## 0.4.2: the compression vocabulary (nothing to do)

- Every host has a vocabulary more, `compression` (`src/compress.c`, built in as `crypto` is): DEFLATE and gzip, its
  own code - nothing to link. Its words are seen only by a script that says `USING: compression ;`.

## 0.4.0: on-shutdown (nothing to do)

- `system`'s `on-shutdown` sets SIGTERM's and SIGINT's handlers the first time a script says it; `serve` and a
  started node's loop then end as one comes, after the script's words. The check is inside those two loops: a host
  with a loop of its own (a game's) doesn't get it - and its scripts shouldn't say `on-shutdown`, which takes the
  signals' handling from the host.

## 0.4.0: the crypto vocabulary (nothing to do)

- Every host has a vocabulary more, `crypto` (`src/crypto.c`, built in like the core's own): its words are seen only
  by a script that says `USING: crypto ;`. `random-bytes` reads the system's secure random source (getrandom on
  Linux, arc4random on the BSDs and macOS, `rand_s` on Windows): nothing to link.

## 0.4.0: waiting inside catch (nothing to do)

- A task (an actor's handler) may wait inside `catch`. `Task` has a field more at its end, `sys`, the system's (made
  when a threaded task first needs it: the catches it may wait in) - nothing of it a host reads. A host that makes
  its tasks with `forth_task_new` and frees them with `forth_task_free`, as it must, has nothing to change.

## 0.3.0: attach, the repl (nothing to do)

- `forth_actor_attached(f)` and `forth_actors_attach(f, id)` (actors.h): the prompt's actor, the one `attach` sets -
  `forth_eval`'s lines run as it, each while it runs. A console with several users keeps one for each and sets it
  around each user's line (`forth_actors_attach` gives back the one it replaces). A line that `enter`s an actor stays
  in it on the next line, as before - and only while a line runs: a frame between them sees nobody.
- `repl-listen` (net): a host that gives `net` and calls `forth_net_poll` from its loop serves repl sessions there
  (from the interpreter's task, never inside a handler). A host that doesn't want one never says it: nothing listens.
- `>body` of a primitive or a colon definition is an error now (it gave the next word's header, and `to` wrote it).

## 0.3.0: reloading (check)

`forth_reload(f, "vocab")` (forth.h) reads a vocabulary's file again, as `reload` does (docs/forth.md, Reloading): a
host's console, a file watcher, a wizard's command. What a host may meet without calling it:

1. **Text given to `forth_eval` that defines a word again** in its vocabulary now forwards the old one to it: what was
   compiled for the old one runs the new. A host whose console text redefines words to try them gets what it meant;
   one that evaluated a file's text twice, counting on the first definitions staying with their callers, doesn't.
   Files (`forth_include`, `USING:`) are as they were: a word defined again there only hides the old.
2. **Machine code reads a word's code field as it runs** (it was taken as the word was compiled): a host that changes
   a Word's `code` after scripts are compiled against it now has them follow - as threaded code always did.

## 0.3.0: an actor's objects are freed for it (check)

`forth.h` and `actors.h` are as they were; what changes is when the objects an actor's handlers make are freed
(docs/actors.md, An actor's objects). Before, one made in a handler outside a `with-scratch` lasted till `dispose` -
a long-running world leaked whatever wasn't disposed. Now a handler runs in a scratch region of its own:

1. **An object a handler makes and keeps past its end must be rescued** (else it is freed as the handler ends; read
   later, it is an error naming it - `not a list: 94...`, `not a tuple` - not a crash). Find what a handler stores:
   in each `on` handler, a `list`, `{ ... }`, `<map>`, `<bytes>`, `>string`, `s+`, a tuple's `<name>` or `clone`
   whose result goes into a state field, a variable or another kept object. Kept for the actor: `rescue` (in the
   handler itself) or `rescue-actor` (from inside a `with-scratch` there, or to be seen by its last words after a
   failure). Kept past the actor: `rescue-all`, as before. Made outside a handler (as a file loads, in `spawned`'s
   spawner) nothing changes.
2. **Nothing to do for what already worked**: `rescue-all` before sending, and the receiver's `dispose`, still work
   (and an object `rescue-all`ed is still passed by reference). Such code may now be left to the system: an object a
   handler makes and sends is the receiving handler's, freed after it - `lasting`-style helpers and the receivers'
   `dispose` can go.
3. **An object from another node** is the receiving handler's (freed as it ends), not kept till `dispose`: one
   kept is rescued.
4. `.actors` has a column more (each actor's objects); `actor-objects`, `.actor-objects` and `rescue-actor` are new
   words in `actors` (a host's own of those names in a vocabulary its files use: its own still).

## What a host asks of the system

| | |
|---|---|
| `forth_compiling(f)` | inside a definition? (a prompt says `ok` only outside one) |
| `forth_prompt_status(f, forth_task(f), buf, n)` (actors.h) | the tool's prompt (what is typed goes on after it; a repl session's last line has it after `ok`): the actor its lines run as and the stack - `root <2> 1 2`, `room#42 <0>` attached. `forth_stack_text(f, t, buf, n)` is the stack's part alone, for a host without actors |
| `forth_bye(f)` | `bye` was run: the host should stop (the text being read as it was said - a file, `forth_eval`'s - is read no further; text evaluated after it runs) |
| `forth_task(f)` | the task running now: its stacks (`sp` items on `ds`, `fp` on `fs`) |
| `forth_current(f)` | the vocabulary definitions go to (`forth_set_current` sets it) |
| `forth_find_vocab(f, name)` | the vocabulary of that name, NULL if there is none (`forth_vocab` would make it) |
| `forth_latest(f)` | the newest word |
| `forth_errors(f)`, `forth_warnings(f)` | errors raised outside `catch`; warnings given |
| `forth_last_error(f)`, `forth_last_error_chain(f)` | the last error's message; the words that were running |
| `forth_error_repeated(f)` | the last error was the one before again (so not printed) |
| `forth_forget_error(f)` | the next error is printed even if it is the last again (a prompt's line) |
| `forth_set_budget(f, steps)` | the steps the running code may still take; gives what it was, to put back |
| `forth_set_eval_budget(f, steps)` | the steps each `forth_eval` / `forth_include` may take (`< 0`: no limit) |
| `forth_get_output(f, &out, &ctx)` | where output goes now (`forth_set_output` to put it back) |
| `forth_set_reader(f, reader, ctx)` | source files from besides the disc (a zipped mod's) |
| `forth_set_task_failed(f, fn)` | told of a task stopped by an error (the actor kernel takes it: not with `forth_actors`) |

## Machine code and tasks' stacks

Built for x86-64 - ELF (Linux), or Windows with gcc or clang (MinGW) - the system translates colon
definitions to machine code
(`CLANKFORTH_NATIVE`, on by default; docs/forth.md, "The model") and runs every task - each actor's too - as a
coroutine on a native stack of its own: 1 MiB reserved, its pages taken as they are touched, a guard page below (on
Windows a fiber's: the thread that runs the tasks is made a fiber the first time, and back as the `Forth` is freed).
A task holds its stack only while its turn runs or it waits: idle tasks - a million of them - hold none; an idle
actor has no task at all (its handlers are lent one: docs/actors.md), so on Windows no fiber either.
On Linux each waiting one takes two of the process's memory mappings (`vm.max_map_count`, 65530 by default): about
32,000 tasks waiting at once, then "out of memory for its stack" - raise it for more. Built with MSVC, every word stays threaded. Nothing changes in the API but a field at the end of `Task`, `co`, the system's. A host that runs scripts
from threads of its own still runs one `Forth` on one thread at a time. `CLANKFORTH_THREADED` in the environment turns
it off at run time, to tell whether a fault is the backend's.

## Nodes: Forths on threads of their own

A host may run many `Forth`s, each on one thread (docs/actors.md, "Nodes"): their actors message each other's, and
each runs alone, as one always has. A host that lets scripts `start-node` gives them its words with
`forth_set_node_setup(f, setup)` - the function it binds its own with - and a server's loop with nothing to do waits
in `forth_node_wait(f, ms)` for what other nodes send. The system links the platform's threads (POSIX). The state that was the process's - the crash report's Forth, `backtrace`'s buffer - is each
thread's now.

## Many actors, supervision across nodes: what changed for a host

`actors.h` gained `forth_set_actors_max`, `forth_actors_max`, `FORTH_ACTOR_SLOT_BITS`, `FORTH_ACTOR_SLOTS_MAX` and
`FORTH_NO_ACTOR`; nothing was taken away, and a host that changes nothing runs as it did:

- **The limit is the host's**: the actors' table grows as they are spawned, up to `forth_actors_max(f)` - still 256
  (`FORTH_ACTORS_MAX`) by default, so a host's own table by slot (`HACTOR_MAX FORTH_ACTORS_MAX`, `actors-max cells
  allot`) stays big enough. A host without such a table, or one that sizes it from `forth_actors_max`, may call
  `forth_set_actors_max(f, n)` after `forth_actors` for more (up to 2^20). `actors-max` in a script is now a word
  reading that limit (it was a constant 256): read at load time, as tables are sized, it gives the same.
- **An id's slot is its low 20 bits** (was: the id modulo 256). `forth_actor_slot` / `actor-slot` give it, as
  before; only a host that computed a slot itself (`id % FORTH_ACTORS_MAX`) must use them now (`grep -rn
  "ACTORS_MAX" .`).
- **`died` may carry `no-actor` (-1)** as its reason - only from another node (nothing local sends it). A handler that
  tests `reason 0=` for "killed" and anything else for "failed" reads -1 as a failure without a record
  (`failure-error` gives "").
- `failure-actor` of a record copied from another node is that actor's address (over `INT_MAX`).
- `Task` (forth.h): `wake` is a `Cell` (was `long`: 32 bits on Windows, a frame count that ran out), and a field at
  its end, `running`, is the system's. A host that reads `wake` gets the same number; nothing else to change.
- `forth_task_turn` on a task whose turn is under way further out (it resumed the one now running) gives it no
  other: `FORTH_TURN_WAITING`.

## The system vocabulary: files, arguments, the clock

`forth_system(f)` gives the scripts the vocabulary `system` (docs/forth.md): files, the program's arguments and
environment, other programs, the clock. A host leaves it out so its scripts have no words for the disk; one
that runs programs - a server, a tool - calls it, and `forth_set_args(f, argc, argv)` for `args` (argv kept, so it
must last as long as f). The `clankforth` tool has both.

**What a script can do.** A script is code with the whole power of the program that loads it: its addresses are
the process's own (checked against mistakes - a number used as one, a fetch past the dictionary's end - not
against intent), so `@` and `!` reach any memory there, and `include` reads any file the process may. Leaving out
`system` and `net` takes away the words for files, programs and sockets, not that power. Scripts that aren't
yours - a game's mods from strangers - need a process of their own, with the operating system's limits on it
(a container, seccomp, a user who owns nothing), not just a host without `system`.

`forth_net(f)` (after `forth_actors`) gives them the `net` vocabulary: TCP sockets and timers, each an actor's
(docs/net.md). A host with a loop of its own waits in `forth_net_poll(f, ms)` - for the sockets, the timers and
other nodes' messages - then runs its round (`forth_round`, which says how long to wait) or its frame. On Windows the library links Winsock (`ws2_32`).

`net` has TLS too (`tls-listen`, `tls-connect`, `tls-ca!`: docs/net.md); the library links OpenSSL (`OpenSSL::SSL`,
public: a host's link gets it). A TLS context made ignores `SIGPIPE` for the process.

A host that has no use for a part - or no library for it - leaves it out, before `add_subdirectory`:
`set(CLANKFORTH_OPENSSL OFF CACHE BOOL "")` (no `crypto`, no TLS, no `as-nodes`), `CLANKFORTH_ZLIB` (no `compression`,
nor `zip` and `http`, which use it; `jsondb` stays), `CLANKFORTH_SQLITE` (no `sqlite`), `CLANKFORTH_FOREIGN` (no `c` vocabulary:
`forth_c` is there still, and gives nothing). The library then neither looks for that library nor links it, and a
script that asks for the part is told `USING: crypto is not in this build (CLANKFORTH_OPENSSL=OFF)`. Each is ON
unless said: a host that sets none builds as before.

With `net` and `system`, the built-in `http` vocabulary and its parts (docs/http.md) work: a web server of actors.
The library's Forth is laid out as Factor's - `core/prelude.fs`, and `basis/<name>/` a library each
(docs/libraries.md); a host's scripts may lay their own vocabularies out so too (`a.b` in `a/b/b.fs`, as well as
`a/b.fs`). A node `start-node` makes
has the program's arguments too (argv is the process's).

Two changes a host's scripts may meet: `with-scratch` is the prelude's now, not a C word (the code in it may wait;
its errors end its region as before), and `s"` / `s\"` at the prompt longer than 255 bytes are an error where they
were cut short. New words a host's own might meet by name: `source-dir`, `list?`, `map?`, `bytes?`, and in `system`
`file-modified`, `dir?`; in `net`, `net-ended?`, `net-pending`.

## Under AddressSanitizer

The tasks' stacks are switched without telling the sanitizer, so its fake stacks (`detect_stack_use_after_return`,
on by default with clang) go wrong. A host's main file says `FORTH_SANITIZER_DEFAULTS` once, at file scope (forth.h:
nothing outside a sanitizer's build), as the tool and `tests/host_call.c` do; or runs with
`ASAN_OPTIONS=detect_stack_use_after_return=0`.

## A script that never ends

A task that never yields is stopped after its turn's steps. Text the host interprets had no limit:
`: spin begin again ; spin` in a file hung the host as it loaded. `forth_set_eval_budget(f, steps)` gives every
`forth_eval` and `forth_include` a limit (an error, "ran too long", the file's load failing as for any error); the
default is none, as before. `forth_set_budget` limits one call the host makes itself (a hook run with
`forth_call`): set it, call, put back what it gave.

## Moving a host from the open struct

Until this change `struct Forth` was in `forth.h` and hosts read its fields. Each has a function now:

| was | is |
|---|---|
| `f->compiling` | `forth_compiling(f)` |
| `f->bye` | `forth_bye(f)` |
| `f->t` (`f->t->sp`, `f->t->fp` ...) | `forth_task(f)` (`forth_task(f)->sp` ...) |
| `f->m.current` | `forth_current(f)` |
| `f->latest` | `forth_latest(f)` |
| `for (v = f->vocabs; ...)` looking for a name | `forth_find_vocab(f, name)` |
| `f->errors`, `f->warnings` | `forth_errors(f)`, `forth_warnings(f)` |
| `f->error`, `f->error_chain` | `forth_last_error(f)`, `forth_last_error_chain(f)` |
| `f->quiet` | `forth_error_repeated(f)` |
| `f->said[0] = 0; f->repeats = 0;` | `forth_forget_error(f)` |
| `was = f->budget; f->budget = n; ... f->budget = was;` | `was = forth_set_budget(f, n); ... forth_set_budget(f, was);` |
| `out = f->out; ctx = f->out_ctx;` ... `f->out = out; f->out_ctx = ctx;` | `forth_get_output(f, &out, &ctx);` ... `forth_set_output(f, out, ctx);` |
| `f->reader = r; f->reader_ctx = c;` | `forth_set_reader(f, r, c)` |
| `f->task_failed = fn` | `forth_set_task_failed(f, fn)` |

`Manifest`, `Source`, `Nesting`, `Guard` and `FORTH_LOCALS` went with the struct. A host that needs something of the
system this list lacks asks for a function (a pull request here) rather than including `forth_internal.h`.

Changes of behaviour a host's scripts may meet, all of them where a crash or an undefined result was:

- `;` warns of a `>r` not taken back before a word returns, and of an `exit` inside a `do` loop without `unloop`
  (counted in `warnings`: a host whose tests say its scripts load with none will hear of them).
- `execute`, `catch`, `jump`, `spawn` (now `start-task`) and a deferred word given an address that isn't a word's are
  an error; so are the compiler's own words (`(lit)`, `branch` ...) typed or executed.
- `f>s` and `3f>s` of a float too large for a cell give the largest (smallest) cell, of not-a-number 0.
- `base` holding what isn't a base counts as ten.

## Updating a host: ids, failures, the tasks' words, the lists' words

What a host changes to take the ClankForth with the actors' lasting ids, the tasks' words renamed and the lists' words
checked. `forth.h` is as it was; `actors.h` gained `forth_actor_slot`. Each step says how to find what it touches
(from the host's folder; leave out its copy of ClankForth) and what happens if it is skipped. Steps 1 and 2 must
be done before the host runs with this ClankForth; 3 to 5 are to be checked.

### 1. An actor's id is not under `FORTH_ACTORS_MAX` any more (must: skipped, it fails silently)

An id was 0 .. 255. It is now the actor's **slot** (0 .. 255) plus 256 for each actor that had the slot before, so
an id kept after its actor is gone names nobody. The first actor in a slot still has the slot for its id; the id is
past 255 as soon as a slot is taken a second time - soon, in a game that spawns and kills.

```sh
grep -rnE "ACTORS_MAX|actors-max" --include='*.c' --include='*.h' --include='*.fs' .
```

| was | is |
|---|---|
| `id >= 0 && id < FORTH_ACTORS_MAX ? forth_actor_body(f, id) : NULL` | `forth_actor_body(f, id)` (NULL for any id whose actor is gone; `forth_actor_name` gives "") |
| `table[id]` in C, the table `[FORTH_ACTORS_MAX]` | `table[forth_actor_slot(id)]`, after `forth_actor_slot(id) >= 0`; cleared when the actor goes (the slot's next actor is another) |
| `id >= 0 && id < FORTH_ACTORS_MAX` as "is this an actor's id" | `forth_actor_body(f, id) != NULL` |
| `create seen actors-max cells allot` ... `seen id cells +` | `seen id actor-slot cells +` (`actor-slot ( id -- n )`, -1 for `nobody`) |
| `id 0< id actors-max < 0= or` as "not an actor's id" | `id alive? 0=` |
| a test that expects a literal id (`self 3 =`) | still true for the first actor in a slot, and after `actors-reset` (the ids start from the slots again); compare ids kept in constants otherwise |

Skipped: a guard `id < FORTH_ACTORS_MAX` turns away every actor in a slot used before - it has no body, no camera
setup, no entry in the table - and nothing says so. A script's `table id cells +` writes past the table.

### 2. The tasks' `spawn`, `spawn-held` and `kill` are renamed (must: skipped, the script doesn't load)

`spawn` and `kill` are the actors' alone; they no longer hide core words of the same name.

```sh
grep -rnE "forth:spawn|forth:kill|spawn-held" --include='*.fs' .
grep -rnE "(^|[^a-z-])(spawn|kill)([^a-z-]|$)" --include='*.fs' . | grep -v "USING:.*actors"   # (then: files that don't use actors)
```

| was | is |
|---|---|
| `' word forth:spawn` (or `spawn` in a file that doesn't use `actors`) | `' word start-task` |
| `' word spawn-held` | `' word start-held-task` |
| `id forth:kill` (or `kill` in a file that doesn't use `actors`) | `id stop-task` |

`yield`, `wait`, `resume`, `restart`, `me`, `.tasks`, `tick-tasks`, `tasks-paused!` and C's `forth_spawn` are as they
were. Skipped: `unknown word forth:spawn` as the file loads.

### 3. A handler that fails with no errors actor kills its actor (check)

With an errors actor named (`id errors-to`) nothing changes: it is told (`actor-failed`), the actor that failed lives,
`start-over` works as it did. With none - `errors-to` never said, or the errors actor gone - the actor now dies of its
failure: its `killed` handler runs, those linked to it are killed, those monitoring it are told.

```sh
grep -rn "errors-to" --include='*.fs' .
```

To check: the host names its errors actor before any actor can fail (as it starts, and again after `actors-reset`,
which forgets it); a test that makes a handler fail and then expects its actor alive names one first. A host that
wants failed actors left alone needs only an errors actor that does nothing.

### 4. `died` carries a reason (check)

`died ( id -- )` is `died ( id reason -- )`: reason 0 for an actor killed, else the record of the failure it died of
(`failure-error`, `failure-chain` ... read it); one linked to it dies of the same.

```sh
grep -rn "on died" --include='*.fs' .
```

| was | is |
|---|---|
| `on died ( id -- )  ... ;` | `on died ( id reason -- )  drop ... ;` (or use it) |

Skipped: a warning as the handler compiles (`its message carries 2`), and a cell left on its stack each time.

### 5. `each map filter reduce find`: the stack their code sees, and new warnings (check)

Their code now runs on the stack as the caller left it, the item on top. Before, the list and the token (for `map`
and `filter` the new list too) lay under the item. And right after a quotation in a definition they are compiled as
the loop itself and checked like any code.

```sh
grep -rnE "\] (each|map|filter|reduce|find)([^a-z-]|$)" --include='*.fs' .
```

- Code that takes its item and leaves what the word wants (`( x -- )`, `( x -- y )`, `( x -- flag )`, `( acc x --
  acc' )`) runs as it did, faster.
- Code that reached under its item with `pick` to get at the list or the token finds the caller's stack there now.
- New warnings (counted in `warnings`: a host whose tests say its scripts load with none will hear of them): a
  definition whose comment its code doesn't keep (`: f ( l -- x ) [: drop ;] each ;`), a quotation of the wrong shape
  (`[: dup ;] map`). They were mistakes before; now they are said.
- A list made shorter, or disposed of, while it is walked is an error (it was for `each`; `map` and the rest too).

### The sources: four files

`src/forth.c` is the core now; the objects (lists, tuples, strings) are `src/objects.c`, the stack checker
`src/effects.c`, beside `src/actors.c`. A host that builds ClankForth with `add_subdirectory` changes nothing. One
that lists the sources itself adds the two files. `forth.h` and `actors.h` are as they were, and nothing behaves
otherwise.

### The checker and tokens kept in slots: what a host does, and may meet

Nothing has to change. To have more checked (docs/forth.md, "Stack effects": words kept in slots):

- Say what each slot of words holds: `variable step  holds: ( -- )`, `cell field her-act  holds: ( -- )`, a record's
  `field: walk.xt  holds: ( -- )`. Words that fetch and run from it are followed; a word of another effect stored in
  it is a warning - through words that store their input there too (`: step! ( xt -- ) step ! ... ;` needs nothing
  said: it is found).
- `.checked` before and after shows the gain ("run a token" falls).

New warnings without anything declared (counted in `warnings`: a host whose tests say its scripts load with none
will hear of them). Each was a word nobody was checking:

- A word that runs a token fetched from memory (`table + @ execute`, an undeclared slot) is no longer "one that runs
  a token": its stack comment is its effect, and its callers are checked with it. Callers that didn't keep to it
  are said now - and theirs in turn, where the word had hidden them.
- A known word or quotation given to a word that runs its input (`['] w his`, `[: ... ;] with-him`, `['] . each`)
  is followed through that word's code: the caller's comment is checked against what really happens.
- `['] w is name`, name a deferred word with its effect said, is a warning if w's effect is another.

`send-after`, `curry`, `compose` and messages keeping the objects they carry (and `rescue-all` taking what an object
holds) were in this repository for a few hours and are out again: a host that took that commit and used them loses
them with this one.

### Also changed, where a crash or a wrong result was

- `id send kind` with a negative id (`nobody`: `sender` for the engine's message, a name `actor-named` didn't find)
  is a dead letter. It was a broadcast to the kind's subscribers; a script that meant that says `broadcast kind`.
- `actor-named` and the actors' `spawn` given a number for the name's address, and `abort"`'s text likewise, are
  errors; a `field` past a state's 64 KiB is an error where it is declared.
- An error caught by `catch` (or `forth_call`) inside `{ ... }` no longer leaves the list open: sixteen of them made
  every later `{` an error ("nested too deep").
- `fdepth` counts from the handler's floor, as `depth` does (an actor's last words, run over a waiting handler's
  stacks, see 0).
- `n wait` and `await-within` with a count past the last frame wait for good; the sum wrapped round to a frame long
  past.
- `forth_actor_send` / `forth_actor_broadcast` with a kind there isn't, or more than `FORTH_MSG_ARGS` arguments, send
  nothing and say so (they wrote past the message).
