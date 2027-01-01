# Changelog

The version is `forth.h`'s (`CLANKFORTH_VERSION`, `CLANKFORTH_VERSION_NUMBER` for `#if`; `clankforth --version`,
`clankforth-version` in Forth). The major number goes up when a program or a host must change something to build or
run with it - its entry says so, and [docs/hosts.md](docs/hosts.md) says how - the minor number for what is added,
the patch number for what is fixed ([docs/stability.md](docs/stability.md)). Before 1.0 a minor release could break. A release is a commit that moves the version, tagged `vX.Y.Z`.

Changes not yet released are listed under **Unreleased**; a release renames that heading to its version.

## Unreleased

- `espnow-open`: the Forth's end of the radio's socket pair is non-blocking now. The loop reads a connection's
  socket till it would wait (net.c's `read_all`), and a blocking socket stopped the interpreter at the first
  packet it had heard and read - the next read waited for ever. (Its sender task's own end stays blocking: it
  waits there for what the Forth writes.)
- `mesh.link`: a link with no connection is one whose `conn` is negative, not 0. A chip's UART VFS hands the first
  port out as descriptor 0 (`serial-open` on an ESP32-P4), so `sent` read a live port as "not open" and wrote
  nothing; `net-closed` and a fresh link now say -1.

## 1.0.0 - 2026-12-18

- 1.0: from here only a major release breaks a program or a host (docs/stability.md).
- The license is now MIT (it was GPL-3.0): LICENSE, README.
- docs/firebeetle-p4.md: a FireBeetle 2 ESP32-P4 from the box to ClankForth's prompt, step by step - ESP-IDF, which
  socket, the chip's revision, the factory flash kept, build and flash, a terminal, what goes wrong - and notes for an
  AI assistant doing it with someone. An in-tree build of the example leaves nothing for git (its sdkconfig ignored).
- `esp-idf/console.py`: a terminal on a board's prompt - keys sent as pressed, Ctrl-] quits, `bye` disconnects (the
  board's EOT), and if the board goes (reset, unplugged) it says so and ends cleanly. pyserial's miniterm crashes
  there on a Linux kernel that forbids TIOCSTI.
- The prompt: each line is answered on a line of its own - `ok`, `error` or `compiling` - then the prompt,
  `root#0 <2> 1 2`, with what is typed going on after it (it was ` ok root#0 <2> 1 2` after the line's output). `bye`
  is answered `bye` and ends there. An error's message begins with a newline only when a line is open (the core
  notes it as it writes: `forth_fresh_line`), not a blank line after every line typed. A repl session's protocol
  (`ok root#3 <0>` its last line) is as it was. At a chip's prompt `bye` ends the session, not the program (as a repl
  session's does): answered `bye`, then EOT (`\x04`) - a terminal's cue to let go - and the prompt waits for the
  next line, the program going on (`forth_console_session`: port.c's 1, a desktop's 0).
- ESP32-P4: run on a board for the first time - a FireBeetle 2 ESP32-P4 (chip revision 1.3, 32 MB of PSRAM) starts,
  and its prompt, actors and nodes work over USB. The example's defaults are that board's now: built for chips before
  revision 3.0, the console on the chip's USB serial/JTAG port (its driver installed by `main.c`, as the UART's is,
  so the prompt can read). docs/small-devices.md says how to keep a board's factory flash first.
- A radio for the mesh over a connection: `mesh.link` carries each packet as a frame (a byte of its length, then
  its bytes) over an ESP32's ESP-NOW (`espnow-link`), a serial port (`serial-link`) or a socket (`socket-link`).
  `espnow-open ( channel -- conn )` (net, ESP-IDF's build) is the chip's ESP-NOW radio as a connection: in where the
  chip has Wi-Fi of its own (`CLANKFORTH_ESPNOW`; built for an ESP32-C6, run on none yet), an error elsewhere. Not
  on an ESP32-P4 by itself: its radio is another chip's through esp_hosted, which has no ESP-NOW (docs/mesh.md).
  A channel that would not be set is an error, not a radio quietly on an access point's; one connection has the
  radio at a time; and the radio and its socket stay the chip's when the connection is let go (its actor gone,
  `net-close`), so a later `espnow-open` opens it again - it was refused for the rest of the program before.
  A link's `net-closed` for a connection gone before another was opened no longer drops the newer one.
  `radio-send` and `radio-heard` are `mesh.radio`'s now: a program that names them says `USING: mesh.radio`.
- A mesh for a flock: `mesh` carries events between up to 255 drones and a ground station over slow radios (LoRa
  in mind) - flooded hop by hop (a packet heard is said again unless a neighbour was heard first), every packet
  sealed with the flock's one key: 6 bytes of header and a 4-byte tag, so an event with a place is 19 bytes on the
  air. A drone down - by its own word, or the ground station's signed order - is shut out with nothing said of keys:
  each drone works out the next key from what it was flashed with (`mesh.keys`), and neighbours who differ pass the
  proof on. An event may be sure (said again until its receiver says it has it). `mesh.air` is an air made up, for
  tests. Not yet on an ESP32 (its build has no `crypto`), and no radio's actor yet. docs/mesh.md.
- `crypto` has AES-128-CCM (`aes-ccm-seal`, `aes-ccm-open`: a tag of 4 to 16 bytes, a header checked but not
  encrypted) and ECDSA P-256 (`ecdsa-p256-sign`, `-verify`, `-keypair`, `-public`: keys and signatures as plain
  bytes).
- On ESP-IDF the prompt shows what is typed: a chip's console is a UART, where nothing echoed a key or took one
  back. Each key is shown as it comes; backspace (or delete) takes the last character back, `^U` the line, `^C`
  lets the line go. A desktop's prompt is its terminal's, as before.
- The prompt is an actor: `root`, made as a prompt begins (the tool's, a repl session's) and what its lines run as
  till it attaches to another - `detach` is back to it. `self` there is its id, what the prompt sends comes from it,
  and what it is sent is kept in its mail (the latest 256): `await answer` at the prompt takes one - the rounds run
  first, as `deliver` runs them, so an answer from this node's actors has come; none, and it is an error
  (`await-within-ms`: false), the prompt doesn't wait. It has no handlers; killed or reset away, the next line has
  another. A file's lines, a host's `forth_eval` and a test run as nobody, as ever (`forth_prompt_actor`, actors.h,
  for a host's prompt that would be one). In a prompt the first actor spawned is no longer 0.
- The prompt says where it stands after each line: ` ok root#0 <2> 1 2` - the actor its lines run as (`room#42` once
  attached) and its stack as `.s` prints it (floats after ` F:`; of a deep stack the topmost sixteen); after an
  error ` error root#0 <0>` (its stack emptied), ` compiling` while a definition is open. A repl session's last
  line is the same - `ok root#3 <0>` where it was `ok`, `error root#3 <0>` where it was `error`: **a client that
  read the last line whole reads its first word** (`ok`, `error`, `compiling`, `bye`). For a host's own prompt:
  `forth_prompt_status` (actors.h), `forth_stack_text` (forth.h). `false loud-repl !` and a prompt says the actor
  alone (` ok root#0`), no stack; `loud-repl` is a variable, true at first.
- `forth_printf` prints its text whole however long: past 511 bytes it was cut - a failure's long chain of words in
  `.failures`, any long name or text a word printed through it.
- How deep JSON is written is a build's to say (`FORTH_JSON_WRITE_DEPTH_MAX`: 512 lists and maps inside each other,
  64 on ESP-IDF - each is a call on the thread's C stack, and a chip's thread has 32 KB of it: deeper is the error
  it always was, not a stack run over).
- `esp-idf/qemu/boot.sh` starts `esp-idf/example` as a board does, on the emulated ESP32: the flash's files
  mounted, `/files/main.fs` run, then its prompt - lines typed to it, an actor spawned, attached to and messaged.
  It does.
- A Forth takes less memory before a program asks for any - some 150 KB less on a 32-bit system with actors,
  190 KB on a 64-bit one: the actor kernel's records of failures are made at the first failure, its handler
  times as handlers run, its kinds and state types as they are defined (its tables 140 KB before, 59 now); the
  views put aside by an include begin at two, not sixteen (29 KB less); the object table's stand-in for a chunk
  given back and the nodes' registered names are made when first needed (46 KB that were the program's from its
  start - on a chip, of the chip's own RAM). The C stack the stack checker and an include take is halved (a prelude compiled: 6 KB where
  it was 13 on a 32-bit system) - their working memory is malloc'd. Nothing a program sees changes.
- `.handler-times` prints its whole table: past its fifth handler or so the rest was cut off (and
  `.handler-times-on`'s the same).
- `CLANKFORTH_DICTIONARY_KB` sets the tool's dictionary in kilobytes (128 at least), where megabytes are too coarse
  - a microcontroller's.
- On ESP-IDF: the example's image is 830 KB where it was 1.3 MB - the component builds in the small libraries only
  (`-D CLANKFORTH_BASIS=all` for every one, or a list); its dictionary is 512 KB, its threads' stacks 32 KB (the
  suites' deepest on the emulated ESP32: 6.6 KB), and every block malloc gives is the PSRAM's
  (`CONFIG_SPIRAM_MALLOC_ALWAYSINTERNAL=0`): small blocks in the chip's own RAM left none for a second node's
  thread - the emulated ESP32 runs six nodes at once now. A chip's build keeps 32 messages for `.recent` and 4
  tasks between handlers (`FORTH_RECENT_MAX`, `FORTH_TASKS_KEPT`: docs/small-devices.md, Memory).
- On ESP-IDF, `serial-open` opens one of the chip's UARTs (`s" uart1" 115200 serial-open`, or `uart1:4,5` with its
  TX and RX pins), its bytes an actor's as any serial port's. `esp-idf/example` mounts the flash's files at `/files`,
  runs `/files/main.fs` as the board starts, then its prompt. `esp-idf/qemu/run.sh` runs its suites from the
  emulated chip's flash, with one of the chip's own: files on the flash, the clock, a UART echoed back.
- The `net` vocabulary on ESP-IDF: `net.c` waits for its sockets with `poll` where there is no epoll or completion
  port (`net-waits` says "poll"), and is woken through two UDP sockets where there is no socket pair (lwIP). Run under
  ESP-IDF on an emulated ESP32 (`esp-idf/qemu/run.sh`), the net suite passes over lwIP's loopback but for its 200
  connections at once. `CLANKFORTH_NET_POLL=ON` builds that loop on Linux, where CI runs every suite on it.
- The dictionary begins on a cell's boundary whatever malloc gives, and a closure's execution token is checked for
  a pointer's alignment, not a cell's: ESP-IDF's malloc aligns to 4 bytes, and a quotation using its word's locals
  was "not a word" there when its task's memory fell between two cells.
- ClankForth as an ESP-IDF component (`esp-idf/components/clankforth`; `esp-idf/example`: its prompt on an
  ESP32-P4's console): the language, objects, actors, nodes, the worker pool and the `system` vocabulary build for
  the chip (RISC-V, 32-bit pointers), and CI builds the image for every change. Not run on a board yet;
  `devices` and `as-nodes` are not in it (docs/small-devices.md says where it stands and what a host does there).
- A thread's own memory is under 100 bytes where it was 10 KB (19 KB on a 64-bit machine): `strings:`' table and
  `backtrace`'s text are the Forth's now, made when first asked for. On a chip every task of the system carries
  what is thread-local on its stack - ESP-IDF's idle task had no room for it, and the system stopped as it started.
- The maps' hash keys are of the chip's hardware generator on ESP-IDF (`getrandom`: no `/dev/urandom` there);
  a C library with no `sigaltstack` (ESP-IDF's) leaves a crash to the system's own report.
- A cell is 64 bits on a machine of 32-bit pointers too (`Cell` is `int64_t`, where it was `intptr_t`): ClankForth
  builds and passes its suites as a 32-bit program - the language the same there, its numbers, its references, an
  actor's address. `*/`, `um*`, `m*` and `um/mod` go without the compiler's 128-bit number where it has none. A host
  on a 64-bit machine changes nothing; one built for 32 bits puts a pointer in a cell as `(Cell)(uintptr_t)p`
  (docs/hosts.md). CI builds and tests it (`-m32`, the `slim` build's parts).
- Build options that leave a part out, each ON by default: `CLANKFORTH_OPENSSL` (the `crypto` vocabulary, TLS,
  `as-nodes`), `CLANKFORTH_ZLIB` (`compression`, and what uses it: `zip`, `http` - not `jsondb`: `checksums.crc32` is the core's
  now, zlib's CRC where zlib is and a table's where it isn't),
  `CLANKFORTH_SQLITE` (`sqlite`), `CLANKFORTH_FOREIGN` (the `c` vocabulary), `CLANKFORTH_MIMALLOC` (the `clankforth`
  program's malloc). A script that asks for a part left out is told so by the option's name (`USING: sqlite is not
  in this build (CLANKFORTH_SQLITE=OFF)`), and `ctest` skips the suites that need it. With all five OFF the program
  links only the C library. A host that sets none of them builds as before (docs/hosts.md).
- `every ( ms -- timer )` (net): `timer-fired` every ms by the clock, each due a period after the last was due - a
  tick that set `after` again as it ended ran slower than asked (SignField: 140 ticks a second asked 160).
- `add-root ( a n -- )`: a folder for `USING:` to look in, taken from the file being read's; and the `clankforth`
  program reads `CLANKFORTH_PATH` (after each file's own folder). A test reaches the program's vocabularies with no
  file named first to make its folder a root.
- `node .handler-times-on`: another node's handler times, asked from a handler (`.handler-times` is this node's alone:
  a program's actors spread over nodes vanished from it).
- `to` stores a float into an `fvalue` (it stored a cell, at the prompt and in a definition alike - a stack underflow,
  or a warning); `+to` adds to a value, an fvalue, or a local (a float to a float's).
- The c vocabulary passes doubles: after an `F:` in a `FUNCTION:`'s comment its arguments are doubles from the float
  stack (`S:` cells again), and `double` is a result onto it - `m FUNCTION: hypot ( F: x y -- double )`. Mixed with
  cells in any order, eight at most; `SLOW-FUNCTION:` too. (Linux: cells and doubles each in their own registers, in
  order; Windows x64: by place - a call for each mix of the first four.)
- The checker's "its code is ..." shows the float stack beside a comment that has one: `( 0 -- 1 F: 0 -- 0 )` says the
  1 is a cell where a float was said. "Too many locals" says the limit (32, all a definition's `{: :}` together).

## 0.99.2 - 2026-12-04

- **Devices on the loop: a serial port, the terminal, another program** (net's) - each a connection of the actor
  that opens it, its bytes `net-received`, written by `net-write`, its end `net-closed`. `serial-open ( path n baud
  -- conn )` (raw, 8N1; Windows: `COM3`); `terminal-open ( -- conn )` the terminal raw - keys as they come, put back as
  it closes, as its actor ends or the program does - `terminal-resized ( conn -- )` as its size changes,
  `terminal-size ( -- rows cols )`, `terminal? ( -- flag )`; `program-open ( command n -- conn )` a command run by
  the shell, its output and errors read, its input written (`net-shut` ends it), its end `program-ended ( conn
  status -- )`, ended as its connection is let go (or by `program-kill`) with what it started (Linux: its process
  group; Windows: a job object). On Linux the loop watches the descriptors themselves (a program's: a socket pair);
  on Windows a pump's threads join each to a loopback socket. What a host did in C beside the loop (OmniCom's serial
  and terminal) is a script for the `clankforth` tool now. Docs: docs/net.md (Devices). Tests:
  tests/test_devices.fs (programs; a serial port, a pty's other end), tests/terminal/check.py (the terminal under a
  pty: raw, keys, its size, put back).
- **forth.h: a host's own words, text in and out, bytes in messages** - `forth_host_words` (a vocabulary of the
  host's, its words and their stack effects, marked loaded), `forth_pop_text` (a primitive's text: a string's
  reference or memory's address, checked), `forth_memory`, `forth_push_text`, `forth_message_bytes` (bytes a message
  from C carries: the receiver's own - a host that sent its own buffer's address had it filled again while a handler,
  preempted, still read it). docs/hosts.md says how a host adapts (nothing it must). Test: tests/host_call.c.
- **docs/host-notes.md**: notes for a program built on ClankForth, to carry in its own repository (its CLAUDE.md or
  AGENTS.md) - whether it needs a host at all, rounds not frames, locals not state fields as scratch, no plain
  `variable` in a handler, text by `build`/`format` and sequences (no `c@` loops), bytes sent, not a buffer's
  address. **examples/serial-console.fs**: a serial port (or a program) and a terminal screen, in 90 lines.
- **protobuf: Protocol Buffers' wire format, without a schema** - `pb-decode ( a n -- m )` a message's fields as a
  map by number (the last of a field said again), `pb-repeated ( a n field -- l )` every value of one, `pb-packed (
  a n -- l )` a packed run of varints, `pb-free`, `varint@ ( a n -- u len )`, `zigzag>` / `>zigzag`; written onto
  bytes by `pb-varint`, `pb-sint`, `pb-fixed32`, `pb-fixed64`, `pb-bytes`, `b-varint`. A message not whole, or a
  group, is an error. For a radio's frames (Meshtastic's) read without ~30 fields of a loop's scratch. Docs:
  docs/protobuf.md. Test: tests/test_protobuf.fs (the spec's examples both ways, round trips, malformed input).

## 0.99.1 - 2026-12-01

Atlas's round 29:
- **http.live.test: `tested-loaded ( -- m )`** (R29-1) - the state as the last render saw it, what the view's `load:`
  read too: `tested-state` is the state after the render, the load's let go. Test: tests/test_http_live_test.fs.
- **docs/live.md: a load runs whatever the mount found** (R29-2) - a mount that `live-refuse`s has no render and so
  no load; one that only returns early renders, and its load runs: it asks what it needs itself. Test: a refusing
  mount's load never runs (tests/test_http_live_test.fs).
- **net: `tls-listen-on ( host n port cert n key n -- listener )`** (R29-3) - TLS at one address of this machine's
  alone, as `listen-on`; http's `http-listen-on` and `https-listen-on` over them. Test: tests/test_tls.fs (answered
  at that address, not at another of the machine's; a name, not an address, refused).

## 0.99.0 - 2026-12-01

The last of the features before 1.0: from here the 0.99 series is fixes, and any core language feature found missing.

- **http.live: hooks** (LiveView's) - `live-hook="Chart"` on an element with an id: the program's script's
  `window.LiveHooks.Chart` told as it is drawn (`mounted`), drawn again (`updated`) and gone (`destroyed`); `this.el`,
  `this.pushEvent(name, value)` to the page, `this.handleEvent(name, fn)` for `live-push-event ( v name n -- )`'s
  values from a handler (the answer's `"j"`). Tests: tests/test_http_live.fs (a push sent once, with the answer); the
  script in jsdom (mounted, one that throws stopping none, updated with the new element, pushEvent, handleEvent,
  destroyed: 42 checks in all).

## 0.10.17 - 2026-12-01

- **http.live: streams** (LiveView's) - a list whose items the page doesn't keep: `stream-region` draws its
  container, `stream-insert`, `stream-insert-top`, `stream-delete` and `stream-reset` change it from a handler (or the
  mount, or `load:`). Each change goes with the next answer (`"s"`) and is forgotten; the browser keeps the items by
  their ids, through every drawing of the region round them. A mount's inserts are drawn in the page's HTML - and,
  drawn or not, the container's contents are no part of the page's frame (so the first answer after the join is its
  regions, not the whole body again). Tests: tests/test_http_live.fs (a mount's insert in the page's HTML; an insert
  and a delete sent by id; none sent when none was made; a push before the join still its region alone),
  tests/test_http_live_test.fs (a tested page shows them once); the script in jsdom (end, top, in place, delete, the
  region drawn again keeping them, reset, a table's rows: 37 checks in all).

## 0.10.16 - 2026-12-01

- **http.live: the URL changed, the page kept** (LiveView's patch) - a view's `params: word ( params -- )` is given
  the page's params with the new query when the URL the browser shows changes: a `live-patch=` link (its history
  pushed: the back button undoes it), back and forward, or `live-patch ( url n -- )` in a handler. A tab, a page of a
  list, a filter - said by a link, undone by the back button, without a new page. Another path, or a view with no
  `params:`, is a new page. The page keeps its mount's params and the path it was opened at (`live-start` carries
  the path: a program that starts a page itself - a test's, as soak_live.fs and http.live.test do - sends it the
  path too, `( params view path -- )`). Tests: tests/test_http_live.fs (a patch to the page's path told to params: and rendered, its number said
  back; another path a redirect; another site's refused; live-patch from a handler, to the page and elsewhere); the
  script in jsdom (a patch link, another path's followed, the page's patch shown, back and forward).

## 0.10.15 - 2026-12-01

LiveView's small conveniences, in live.js and attribute words (docs/live.md):
- **Loading feedback** - what sent an event has the class `live-loading` till its answer comes, and a submitted
  form's submit buttons are disabled meanwhile (`live-disable-with=` their text): a slow Save clicked twice no longer
  sends it twice. The browser numbers its events; the page says the number back in that event's answer (`"n"`).
- **The browser's own commands** - `live-show=`, `live-hide=`, `live-toggle=` (a CSS selector's elements' `hidden`)
  and `live-toggle-class=`: menus, dialogs, tabs with no round trip.
- **`live-debounce=`** - a field's (or form's) wait before its change is sent, not 200 ms for all; 0 at once.
- **Keys** - `live-keydown=` (inside an element), `live-window-keydown=` (anywhere; not while typing, unless a key is
  named), `live-key=` one key alone; the value the key's name.
Tests: tests/test_http_live.fs (an event's number said back in its answer, none without one); the script's behaviour
checked in a DOM (jsdom, not in the repo: 23 checks - each attribute, a push not ending a loading, a lost socket
releasing what waited).

## 0.10.14 - 2026-12-01

- **http.live: `load:` - what a render shows, read before it and let go after** (Atlas's R28-4) - a render can't
  wait, so everything a page draws was in its state from its mount till its tab closed: a company page 1 to 2.7 MB,
  JSON kept as maps and strings at about fifteen times its text. A view's `load: word ( -- )` runs before every
  render - the first, and each after an event, `changed:`, `info:`, a timer, `live-redraw` - and may wait (a query);
  what it puts in the state is let go once the render is done, failing or not. The page keeps its own (ids, the tab,
  a draft) and reads what it shows each time (docs/live.md). Test: tests/test_http_live_test.fs (a load that awaits
  another actor's answer; what it set gone after the render; it runs again for an event's render; the page's own
  state kept).

## 0.10.13 - 2026-12-01

- **http.live: no client holds more than its last 16 unjoined pages** (Atlas's R28-3) - a page holds what its mount
  read, and a signed-in client asking for page after page and joining none filled a node: 248 pages, 2190 MiB, in 20
  seconds, under a node-wide limit of 10,000. Now each client's last `live-waiting-per-client` (16) pages are
  remembered, and those before them told to go if they haven't joined. A client is what `live-client ( req -- s len )`
  says: its address by default; a program whose pages need signing in says the user's (docs/live.md). The limits
  were settable all along - they are values: `4 to live-waiting-per-client`, `20000 to live-join-ms` (`@` isn't how
  a value is read). Test: tests/test_http_live.fs (one client's six pages, two left; six clients', six).
- **Release: the huge-pages check allows the kernel's own** - 0.10.12's ARM64 build idled with one 2 MiB huge page
  (khugepaged's), and the check wanted none; it fails now past 8 MiB (mimalloc's were 122 MiB on 12 nodes).

## 0.10.12 - 2026-12-01

- **http: a request's head read, and its answer put together, in C** - `request-head` does what `request-at` did in
  Forth (the request line, the fields, Host, Transfer-Encoding, Content-Length - the same checks, in the same order),
  `http-answer` the answer's head and body in one bytes (one write, a body up to 16 KiB in it), `b-header` the check
  and the line of every `header!`; the Forth around them is routing, hooks and handlers (docs/forth.md). Counted
  (callgrind, the benchmark's server, one node): `/plain` 42,400 -> 34,200 instructions a request, `/json` 50,200 ->
  42,100 (0.10.10's: 52,500 and 60,300). Under load on 12 nodes the server's CPU a request 29.1 -> 26.4 us, its rate
  from the same clients 86,500 -> 97,600 a second. Checked the same as before: every input of the HTTP fuzzer's
  corpus (797) and 13 requests of every kind answered alike, byte for byte but the Date, by this and 0.10.11; two
  minutes' fuzzing of the C, under AddressSanitizer, nothing found. Tests: tests/test_http.fs (request-head's every
  refusal, http-answer's bytes, b-header's).
- **For a program that used `answer-head ( status req -- b )`**: it is `answer-bytes ( a n status length req -- b )`
  - the whole answer, its body (if any) after the head, the blank line said (length -1: no Content-Length) (docs/hosts.md).

## 0.10.11 - 2026-12-01

- **http: a request a fifth cheaper** - the instructions a request takes, counted (callgrind, the benchmark's server,
  one node): `/plain` 52,500 -> 42,400, `/json` 60,300 -> 50,200. Its path is no longer split and joined again for
  the before-hooks when the router has none; a short answer's type isn't lower-cased to decide it isn't gzipped;
  `Connection` is read where it is, not copied; the request line is cut at its blanks, not split into a list; the
  status line and Content-Length are appended, not `format`ted; a request's params and attrs are made when first
  said. (The latency a request at a time has is the machine's: a process that sleeps in epoll between requests -
  a five-line Python server, or Bun - answers in ~32 us here; Node, whose threads keep the CPU awake, in ~13. Under
  load nothing sleeps, and clankforth's CPU a request is Bun's and below Node's - bench/http/memory.py's servers.)
- **For a program that reads a request's slots itself**: `params>>` and `attrs>>` are 0 till something is kept in
  them - `req-param`, `req-attr` and `req-attr!` as before (docs/hosts.md).

## 0.10.10 - 2026-12-01

- **mimalloc without transparent huge pages: a server a quarter the size** - mimalloc 3 asks for huge pages for its
  arena, and each node's thread has pages of its own: on 2 MiB pages a node's few hundred KB of them held megabytes,
  and an idle server grew for a minute as they filled. The `clankforth` program turns them off (`allow_thp`, where
  its mimalloc is 3.x). Measured, the HTTP benchmark's server (bench/http/server.fs) on 12 nodes: idle 121 MiB, now
  30 (and no longer 141 a minute later); holding 3000 connections 97, now 34; after 200,000 requests 101, now 33.
  One node: idle 21 MiB, now 10. The server's CPU a request the same (31 us on 12 nodes, either way). The release
  checks its packaged program has no huge pages. A host that links mimalloc 3 and calls `forth_memory_steady()` has
  this too (docs/hosts.md); nothing to change.
- **bench/http/memory.py** - a server's memory idle, holding connections, and after a load, for clankforth, Node and
  Bun alike (only Python needed). On this machine, 12 workers each: clankforth 30 / 34 / 33 MiB, Node 648 / 755 /
  913; one process: clankforth 10 / 16 / 15, Bun 33 / 40 / 42, Node 49 / 106 / 155. A connection: clankforth 1.4
  KiB, Bun 2.3, Node 19 to 36.

## 0.10.9 - 2026-12-01

- **The Linux zips bring the latest OpenSSL and mimalloc** - OpenSSL 4.1.1 and mimalloc 3.7.2, built for the release
  (each at its tag's commit) and in the zip's `lib/`: no longer the system's OpenSSL 3 (a line its makers support no
  more, and not on a distribution that has moved to 4 - Gentoo's, Arch's - where the program didn't start) nor
  mimalloc 2.1.9. zlib and glibc are still the system's. The Windows zip already brought MSYS2's (OpenSSL 4.1).
- **TLS: the system's trusted certificates found wherever OpenSSL was built** - a client's certificates, with no
  `tls-ca!`, were OpenSSL's own folder's: one brought in a zip has none of the system's - its folder is its build
  machine's - and verifies no site (with that folder emptied, a public site's `https://` status was 0; now 200). Now
  `SSL_CERT_FILE`/`SSL_CERT_DIR` and that folder, then the system's: on Windows its certificate store
  (`org.openssl.winstore:`), elsewhere the first of the distributions' bundles there is. The release checks each
  packaged program with an `https://` request (tools/https-check.fs).

## 0.10.8 - 2026-12-01

The docs checked against the code (the code taken as right). Nothing changed in the code.

- **What was wrong, fixed**: `parse-headers` takes a string, `( seq m -- flag )` (hosts.md said `a n`);
  `find-index ( seq xt -- i | -1 )`; a handler may wait inside `catch` (actors.md said not - tests/test_core.fs and
  test_actors.fs wait there); `memory-checked?` governs only the ends of memory a host lends - every build checks the
  rest; `net-waits` says "epoll" or "iocp", never "poll"; the tool has no `--eval`; README's tasks `yield` and
  `sleep-ms` (`wait` is the `frames` vocabulary's, a game host's); net.md's loop runs rounds, not frames.
- **Builds that are no more**: no "a build with OpenSSL", "without POSIX threads", "without the checker", or
  `-DCLANKFORTH_FOREIGN=OFF` - one build has them all (http.md, libraries.md, actors.md, hosts.md, c.md).
- **Examples that run as written**: four whose own `USING:` missed a vocabulary (http.md's client, jsondb.md's,
  live.md's, sql.md's); live.md's queue opens its database and router, and its query is `json.query`'s (it was JSON
  text put together by hand).
- **libraries.md's table**: `money` and `crypto.totp` listed.
- **tests/test_sqlite.fs: the lock tests wait for the lock** - the writer was sent two turns after the holder and
  hoped it held the lock by then; the holder's write is a worker's job, and on Windows's runners the writer's
  sometimes got to SQLite first (twice in four runs): the test failed with "not a string: 0". The holder now says
  when its first write is done, and the writer is sent after that.

## 0.10.7 - 2026-12-01

- **An updater in each release's zip** - `update.sh` (Linux), `update.cmd` and `update.ps1` (Windows) bring the
  folder they are in to the latest release, or one named (`--check` only says if there is one). The zip is checked
  against the release's SHA256SUMS; only the release's files - a new `MANIFEST` in the zip lists them - are replaced,
  or deleted when a later release hasn't one, so a project's files in the folder stay. `UPDATE-NOTES.md` gets
  CHANGELOG's sections since the version that was there, saying first whether the minor version moved (a program
  built on it may need changes) or it was a patch. The zip has a `VERSION` file too (what the updater reads: the
  program needn't run). README's Downloading says how a project sits beside the folder.

## 0.10.6 - 2026-12-01

A security sweep of what the last one didn't reach: sign-in (sessions, JWT, OIDC), files and uploads, HTML and
templates, WebSockets, the SQL clients, jsondb, crypto, compression, SQLite, TLS and the CI workflows.

- **http.oidc: the provider's error description isn't shown** - `/auth/callback?error=...&error_description=...`
  answered 400 with the description as its body: the query's text, so a link anyone could make put their words
  ("your account is locked: call ...") on the site's own page. Now a fixed text. Test: tests/test_http_oidc.fs.
- **nodes: a MAC OpenSSL couldn't make refuses the link** - `forth_hmac_sha256` (the pool's handshake, and its nonces)
  wrote 32 zero bytes when HMAC failed (out of memory), and a peer without the secret that sent 32 zeros would have
  matched. It says it failed now, and the handshake refuses the connection.
- **net: a certificate's partial wildcard names nothing** - a client's hostname check took `f*.example.com` for
  `foo.example.com` (OpenSSL's default); a wildcard is a whole label only now (`X509_CHECK_FLAG_NO_PARTIAL_WILDCARDS`).
  Test: tests/test_tls.fs, with a certificate naming one (tests/tls/wild.pem).
- **CI: tokens that can't write** - the workflows' jobs get a read-only `GITHUB_TOKEN`, the release's publishing job
  alone one that writes (the build jobs run a pull request's code); the release's mimalloc is checked out at v2.1.9's
  commit, not only its tag.

Looked at and found sound: sessions (ids hashed in the store, a new id at sign-in, masked CSRF tokens compared in
constant time), JWT (RS256 only, kid matched, exp required), OIDC (PKCE, state, nonce, a next path of the site only),
static files (no `.`, `..`, backslash or hidden segment), uploads, HTML escaping and templates (a hole in script,
style or `on*` refused as the template compiles), WebSocket origins and message limits, `sql.model` (identifiers
checked and quoted, values bound), TDS strict by default, jsondb's names, inflate and gunzip bounded, SQLite
hardened (no extensions, defensive), TLS (peer verified, TLS 1.2 at least, no way to turn it off).

## 0.10.5 - 2026-12-01

Releases to download.

- **Releases to download** - a tag `vX.Y.Z` pushed builds and tests the `clankforth` program on Linux x86-64, Linux
  ARM64 and Windows, and puts a zip of each on the tag's GitHub release (`.github/workflows/release.yml`,
  `tools/package-release.sh`): the program and the libraries it needs that a system may not have, `forth.h`,
  `actors.h` and `libclankforth.a`, the docs and the examples. README's Downloading says how a project sits beside it.

## 0.10.4 - 2026-11-30

A bug and security sweep of the core and the web stack.

- **net: out of file descriptors, the loop no longer spins** - a listener's `accept` failing for want of one left the
  connection in its backlog, and epoll reported the listener ready at every wait: a whole core till a descriptor was
  free, and no client told (a few hundred idle connections did it under a limit of 1024). A descriptor is held back
  now (of `/dev/null`): out of them, it is let go to take the waiting connection and close it. The `clankforth`
  program raises its soft `RLIMIT_NOFILE` to the hard limit as it starts, so `http-connections-max` is what turns
  clients away. Test: tests/net_out_of_descriptors.fs, run under `ulimit -n 64`.
- **http: a body in chunks read strictly** - a chunk's extension, or a trailer's field, with a control byte in it (a
  bare CR or LF: where a lenient proxy ends the line, and reads another body - request smuggling), or a trailer line
  that is no `name: value`, is a 400 (they were passed over unread).
- **http: `http-log` shows a client's text safely** - the method and path with each control byte a `?` (an escape
  sequence in a path went to the terminal as it was).
- **http.client: headers that would end the head early are refused** - an empty line in `http-request`'s headers (what
  followed went as a body, or a request of its own), headers not ending CR LF, and a CR, LF or NUL in `http-post`'s
  content type.
- **http: a body in chunks that comes in pieces doesn't have its head parsed again for each** - its head read and found
  good, where its body begins is kept, and what comes after read on from there; the head is parsed once more when the
  body is whole (a 60 KB head then a byte a packet: 46 µs a packet, now 18 - a body by its length, 15).
  `request-at`'s keep is four cells (http.test's and the fuzzer's made so).
- **http: an HTTP/1.1 request with no `Host`, two, or one with a blank in it is a 400** (RFC 9112, 3.2 - it was
  answered; two were joined, "a, b"). HTTP/1.0 needs none.
- **base64: `base64>` refuses what isn't whole bytes** - one digit over (`Q`), bits set past the last byte (`QR==`:
  each byte string has one base64 now, a signature or a token not written two ways), padding where the whole isn't a
  number of 4, more than two `=`.
- **core: a control word ended by another's is an error as it compiles** - `do ... then`, `begin ... loop`, `if ...
  again`, `endof` with no `of` patched a branch into whatever address was on the stack, and the word crashed as it
  ran (found by the fuzzer). `then`, `again`, `until`, `loop` and `+loop` see that what they take is their own:
  `(orig?)`, `(dest?)`, `(do?)`.
- **core: `utf8-slice` counts its work** against the handler's slice (it walked a long text uncounted).
- **checker: no pointer made of a small number** looking for a deferred word's body (undefined behaviour, the
  sanitizer's report: found by the fuzzer).

## 0.10.3 - 2026-11-30

Atlas's rounds 25 and 26.

- **core**: `bl`, `2nip ( a b c d -- c d )`, `second ( seq -- x )` (R26-2, R26-7).
- **core: `bye` in a file ends it there** - the rest of the text being read when it is said is read no further (it
  was read and run to the file's end, nodes or not: R26-3). Text a host evaluates after `bye` still runs.
- **crypto: AES-256-GCM** - `aes-gcm-encrypt ( key n iv n plain n -- cipher n tag n )`, `aes-gcm-decrypt ( key n iv n
  cipher n tag n -- plain n true | false )`: a 32-byte key, a 12-byte IV, a 16-byte tag (OpenSSL's EVP: R26-5).
- **net: `listen-on ( host n port -- listener )`** - one address of the machine's, IPv4 or IPv6 (R26-8). Inside, a
  listener's "local" flag is an address now - in the port shared among nodes (Windows) and the supervisor's line
  (`listen <port> <address>`, `*` every one).
- **jsondb: `db-add` on a record not there makes it** - `{"field": n}`, a counter's first add (it was refused, "no
  such record"); docs/jsondb.md says the field is what counts from 0 (R26-6).
- **sqlite: a list as a parameter** binds as its JSON text: `IN (SELECT value FROM json_each(:ids))` (R26-1).
- **http.live.test**: `live-test-ms` public (it was declared in the private half: R25-3); the wait for a page's
  answer polls without sleeping while an actor can run (1 ms polls were ~15 ms each on Windows).
- **`unused-words`**: the words a declaration made by `evaluate` (a state field's, a model's) listed apart, last,
  under a line saying so (R25-4).

## 0.10.2 - 2026-11-29

- **sqlite: a killed actor's transaction rolled back at once** (#111) - as its task is let go, on a worker: its write
  lock free in milliseconds, not after the session's idle time (writers had failed "locked" meanwhile). The kernel's
  side: `forth_task_on_end` / `forth_task_end_drop` - what C holds for a task's work given back should it be let go
  unfinished (freed, started over, reused) - and `forth_job_detached`, a job no task waits for (forth_internal.h).

## 0.10.1 - 2026-11-29

- **sqlite**: SQLite 3.54.1 built in (its amalgamation in `third_party/sqlite`: the same version on every platform)
  - a database in a file or in memory from actors (docs/sqlite.md). `sqlite-open`, `sqlite-query`, `sqlite-one`,
  `sqlite-exec`, `sqlite-transaction` / `sqlite-transaction>`; parameters by name from a map, rows as maps (as
  `sql`'s). Its connections are a pool the process shares, every request a job on a worker thread - the node runs
  its other actors meanwhile; a lock another holds is waited out by the clock (`sqlite-busy-ms`), never on a worker;
  a transaction idle past `sqlite-session-idle-ms!` (10 s: its actor killed in it) rolled back; a database's connections
  32 at most, `sqlite-connections!` its own limit (1 to 128). Given with `system`
  (docs/hosts.md: nothing to do).
- **sql.model on SQLite**: a model's words take a SQLite db (or session) - LIMIT/OFFSET, RETURNING, changes();
  `integer`, `boolean`, `double` types; no rowversion there (a model with `version:` refused).
- objects.c: `forth_new_map`, `forth_map_put_text`, `forth_map_next`, `forth_tuple_slot1`, `forth_object_dispose`
  for the system's C files (forth_internal.h).
- The repository: a committed Python cache (`tools/__pycache__`) removed, and `__pycache__/` and `*.pyc` ignored.

## 0.10.0 - 2026-11-30

- **http.live: the query's names under `"query"`** - a breaking change (docs/hosts.md). A page's `params` held the
  route's `:names`, the query's and what `request:` adds in one map: `?as-user=7` posed as the session's user. The
  query is a map of its own now (Atlas's N22-1).
- **http.test**: cookies kept and sent as a browser does (`test-cookie`, `test-cookies-clear`), a caller's `Host:` in
  place of `test`, `test-client` for the address requests come from - a test can sign in and go on (R24-1).
- **http.sessions**: `session-update ( xt sess -- )` - several changes and a sign-in, one write, one cookie (a
  sign-in was 11-17 writes and two `Set-Cookie`; their order a security matter); `flash-into` takes the flash into a
  live page's params from its `request:` word (an upload's outcome, after a redirect) (N22-7, R24-2).
- **http.ops**: `request-log`'s line made at once, the time's text once a second, an id from the process's prefix and
  a count (not 8 random bytes a request) - 67 000 instructions a request to 29 000 (callgrind, 2000 requests through
  http.test); `request-ids ( router -- )` for the id and the numbers without the line (R21-1).
- **http: routes passed over** by their number of segments and plain first segment before their segments are
  compared: 60 routes ahead of `/ping` were 124 000 instructions a request, now 32 000 (R21-2).
- **http.live**:
  - `event$:` / `event#:` / `event-form:` - an event's value of one kind, given so (another kind refused) (N22-18);
  - `needs: word` on an event, `needs-all` - a view whose every event must say who may send it (N22-23);
  - `live-refuse ( status msg n -- )` - a mount that answers 403/404, no page left behind (N22-23);
  - `after-do ( xt ms -- timer )` - a timer that runs its own word (N22-6);
  - `name-with` (state-map:, state-list:), `map-with`, `list-with` - the state's own map changed in place (N22-17);
  - `live-parts ... end-live-parts` and `uses:` - events and `changed:` words shared by views; several `changed:`
    a view (N22-24);
  - live.js: a region swapped keeps every field the user changed (where it is drawn as before) and each `<details
    id>` open or shut; a waiting change sent before a click or submit; `live-form` - a click with its form's fields
    (N22-3, N22-4);
  - http.live.test waits by the clock (`live-test-ms`), the network polled meanwhile; `live-refused` (N22-29).
- **sql**: `sql-exec-all ( xt db -- counts )` - several statements, parameters each their own, one round trip
  (N22-27); `sql-sets ( xt params db -- m )` - a batch's result sets by name (N22-16); a round of more requests than
  connections (`sql-query-all`, a watcher's) goes in waves, its connections given back between them, not held to the
  round's end (R17-1); sql.model's `fixed` - a column `model-form` never takes (N22-5).
- **A vocabulary loaded sees only its own `USING:`** (a bug): its file began in `scratch`, so the words of a plain
  file that loaded it were in its sight - a test's `with` made a vocabulary's `with` ambiguous, and a word only the
  loader had was found. It begins in its own vocabulary now, as docs/forth.md said (N22-12).
- **A definition that hides a word seen through `USING:`** is warned of, naming both (`hidden hides
  vocabs.a:hidden in ...`), as one hiding the core's was; not for the library's own files, nor a vocabulary's
  private half (N22-8).
- **The stack checker counts `format`'s (and `%format`'s) holes** against a literal template just before it - `{}` a cell, `{s}` two,
  `{f}` a float (N22-10). It found jsondb.forms' `kind-named` leaving nothing on its error's way.
- `catch-n ( x1..xn xt n -- ... 0 | err )`: catch, its n arguments dropped on a throw (N22-11).
- **sharing** (new): `once-per ( key n ms xt -- v )` - one look for a node's many askers (N22-25); `shared-swap!`,
  `shared@`, `shared-with` - a node's replaceable value, never freed under a reader (N22-26).
- docs/actors.md: `objects-collected` counts the node's own collections (R20).
- `unused-words ( -- )`: the program's words nothing refers to - no definition's code, variable or object (N22-9).
- **docs/stability.md**: what breaks a program, how such a change is made (a minor release before 1.0, said in
  CHANGELOG and docs/hosts.md, an old name kept a release with `deprecated"`), and what runs before a release.
  `deprecated" text"` marks the word defined last: each compiling of it warns (never an error under strict).
- **tests/soak_live.fs**: 20 live pages taking events, a timer starting itself again and a watched collection's
  changes for `SOAK_SECONDS` (5 under ctest), each page's state checked, the objects counted back.
- **`map-each`, `sort-by`, `sort`, `sort-strings` give way in their middle**: between entries, between comparisons, or
  by the clock - a walk of 200,000 entries or a sort of 300,000 items was one turn, its node held (Atlas's D). A
  sort's copy is a byte buffer of the task's region (let go with it, a task killed meanwhile).
- **zip**, **xml** (new): a zip file made - `<zip>`, `zip-add`, `zip-done` (an .xlsx's, a .docx's); `xml-escaped`,
  `%xml` (N22-22).

- **Words Atlas wrote again and again** (its notes, N22-13 to N22-31):
  - `string>int ( a n -- n )` / `string>int?`: a whole number as a person types one - a sign and decimal digits (not
    `$ff`, `'A'`, `3.`); `json-number` reads one from a field that is text (a form's, a route's).
  - `json-int` reads a flag as 1/0 and `json-flag` a number as a flag (a SQL bit column - read as 0, silently, it
    un-archived users once); `json-list` and `json-map` with defaults.
  - `s-find-ci`, `compare-ci` (in C, no lower-cased copies), `s<`, `s<ci`, `sort-by-key ( l xt -- )` (each key
    worked out once); `%format` (a format onto what is being built); `string>float` reads "10".
  - `money`: `decimal>cents` (exact from SQL's "1234.5000"; a third digit not 0 refused, not rounded) and
    `cents>text` ("1,234.50"); `calendar`'s `iso-date?`.
  - `sql-transaction> ( xt db -- x )` (a value back, no map to carry it); a pool's counts, `sql-requests` and
    `sql-waited-ms` (a test's "this mount: 3 round trips"); docs/sql.md says what `sql-exec` counts after several
    statements. `sql` uses `system` now (the clock).
  - docs/forth.md: `included`'s scope; `bench/run.sh` finds a build and needs awk, not bc.

- **A second bug and security sweep** (two reviews: what 0.9.0 added and what the last didn't reach; the C runtime).
  - `SLOW-FUNCTION:`: the worker was given the asker's own string or bytes; the asker killed while it waited, its
    objects freed, the worker read (or wrote) another object's memory. The job carries copies, freed with it; bytes
    the function wrote go back to an asker still there.
  - Messages to another node: JSON's `true`, `false`, `null` arrived as new tuples, not that node's literals (`>json`
    failed on them there). A permanent tuple goes as its class and its place among the class's permanent ones.
  - `start-node` with the node table full aborted the process (the new node's setup asked for its place before it had
    one). And freeing any Forth start-node didn't make stopped every started node: a node now stops only those it
    started.
  - `jsondb.forms`: `int` took Forth's `$3`, `'A'`, and threw on a number past a cell (a 500 from any client) - now
    a sign and digits; `min:`/`max:` of -1 were dropped; `email` took CR, LF and markup.
  - `sql`: a list said twice in one request was refused (0.9.0's regression); an answer past `sql-response-max`
    waited for the timeout (the connection stopped reading at the same 64 MiB) - its limit is above it now.
  - `crypto.totp`: a secret under 10 bytes (an empty one: "not enrolled") matches nothing. Docs: limit the tries,
    keep `last` in one step.
  - WebSocket: while the owner is behind, the socket reads nothing - the client's pongs unread closed it as gone.
  - `as-nodes`: a link connection that never proves itself is let go after 5 s (128 idle ones turned every node away).
  - `map-each`: a change under the walk caught by a count of changes (as many added as taken away, the map packed
    between, skipped entries silently). A stack comment longer than is kept (130 items) is taken as varying, not
    miscounted. `listen` made room before taking its lock (an out-of-memory error there left every later one stuck).
  - docs/sql.md and watch.fs gave `>>watcher`'s order backwards: `db watcher >>watcher drop` (Atlas's R17-2).

## 0.9.0 - 2026-11-29

- **Cleanup.** The last options that left a part out: `CLANKFORTH_NODES` (pthreads are required - Linux's and
  MinGW's) and `CLANKFORTH_FOREIGN` (the `c` vocabulary always there), with their stubs and the tests' skips; net.c
  says `_WIN32`, not `CLANKFORTH_EPOLL`/`CLANKFORTH_IOCP`, which are gone (docs/hosts.md). Dead code
  (`forth_task_sys_ok`, http.client's `body-ends-at-close?`), stale comments. The work-queue example's `filter`,
  `reload` and `create` renamed (they hid the core's). `tools/word-costs.py` counted ld.so's entry as machine code.

- **Performance** (callgrind; the work-queue app's list page seeded to ~300 tasks).
  - jsondb's sort worked out each record's keys at every comparison (two map lookups a key, the "-" stripped each
    time): now once a record, compared by place - the list page 2,065M -> 1,640M instructions (-20.6%), a sorted
    query of 20,000 records ~136 ms -> ~100.
  - A message delivered: 411.9M -> 369.3M instructions for 100,000 (-10%) - a spare task renamed only when its name
    differs (snprintf at every handler turn), the recent-messages hash a cell a step, not a byte.
  - `instance?` walked every tuple class to check its argument: the tuple's own chain first, and the class last
    checked remembered.
  - jsondb's unindexed field match and its tombstones' clearing walked a collection in one step (`map-each`): by
    `keys` and `each` now, giving way as they go (a 20,000-record `db-find` held its node 21 ms).

- **A security and bug sweep.**
  - A WebSocket's owner slower than its client could be handed messages without end: the socket read frames as fast
    as they came, each one a message in the owner's mail - one client sending as fast as it could took a server from
    10 MB to 800 MB in ten seconds. Now the socket asks the owner for a receipt every 32 messages (or
    `ws-owner-ahead`/2 bytes) and reads no more while two are outstanding: the same client, 12 MB, held back by TCP.
    The kernel's receipt is new: `id send ask-receipt`, answered `receipt ( addr -- )` as its turn comes, no handler
    run (docs/actors.md; actors.h's kinds, docs/hosts.md).
  - `sql`: a list parameter's items were named `@ids0`, `@ids1` ... - and written over a parameter already of that
    name. Through `sql.model`'s `in` (its parameters `p1`, `p2` ...), a client's list could replace the values of
    a program's own filter beside it (`p10`, `p11`). Now `@ids__0` ..., and a name already a parameter's is an
    error, as is a list inside the list.
  - HTTP: a request whose head was read and whose body was still coming was parsed again at every packet - a long
    head and a body a byte a packet cost a third of a node's thread for one client; now the length needed is kept
    and nothing is read till it has come (6%). A 1.0 request with a Transfer-Encoding is a 400 (RFC 9112).
  - docs/sql.md: `sql-forbid` reads the SQL's text - a guardrail, not a boundary (dynamic SQL gets past it).
  - The program's end waited for no node `start-node` made: their threads ran on as the process ended under them -
    the C library's and mimalloc's exit beneath a node still in its loop (CI's gcc build crashed so, now and then,
    as `test_placement` ended). Now the program's Forth, freed, tells each to stop and waits for it (2 s at most).

- **Web niceties.**
  - `http.test`: a router's requests answered without a socket - `s" /users/42" site test-get`, then
    `tested-status`, `tested-header`, `tested-body`. The real reading of the head, hooks and route; the handler in an
    actor (it may await). docs/http.md.
  - `http.sessions`: `flash! ( a n sess -- )` and `flash ( sess -- s len true | false )` - a message for the next
    page, shown once (POST, redirect, GET).
  - `http.ops`: `/metrics` in Prometheus's text format to a scraper (its `Accept` text/plain or OpenMetrics); JSON
    to the rest, as before.
  - `http.files`: an `ETag` on every file (`If-None-Match`: 304), and `asset-url ( path n -- s len )` - a served
    file's URL with its version (`?v=` its time and size), answered with a year's immutable caching.
  - `crypto.totp`: authenticator-app codes (RFC 6238) - a secret, its `otpauth://` URI for a QR code, and
    `totp-verify`, which refuses a code's step used before. docs/libraries.md.
  - Pages of a list: `req-page` (http: `?page=`), `page-number` (json.query), `pager` and `page-count` (html: the
    previous/next links and "Page 2 of 7").
  - `jsondb.forms`: a form checked against a schema for a jsondb record - `form-schema ... field: title text
    required max: 200 ... end-form-schema`, then `schema-form ( form old schema -- record errors )`; kinds text,
    int, bool, date, email, choice; `validate:`. docs/jsondb.md.
  - `http.dev`: `dev-reload` watches the program's vocabulary files, reloads one that is saved and draws every open
    live page again with the new words (`live-redraw`), its state kept; a file that fails to load is said, the old
    words kept. `vocab-files ( -- l )` (each vocabulary loaded from the program's files, and its path).
  - `on-patch`, beside `on-put` and `on-delete`.
  - `http.files`' 304 goes through `respond` (it wrote to the connection itself).

- **A core word's name taken is warned of.** A vocabulary's own word named as one of the core's hides it from the
  rest of the vocabulary - `2 constant each`, and every later `[: ... ;] each` pushed a quotation and 2 with no walk
  and no word said. Now, once, as it is defined: `each hides the core's each in v (forth:each still names it)`. Not
  of the library's own vocabularies (they hide `keep`, `values`, `state` on purpose), nor at the prompt. Strict
  mode makes it an error, as any warning: a host's script that hides one on purpose renames its word.
  docs/forth.md, the waiting loop: a script's loop waiting for what its actors do checks between `round` and
  `net-poll` (`begin round done? 0= while net-poll drop repeat drop`) - after it, the wait may be the whole second.

- **One build.** OpenSSL, zlib and - the `clankforth` program's, on Linux - mimalloc are required; the options that
  left a part out are gone (`CLANKFORTH_TLS`, `CLANKFORTH_ZLIB`, `CLANKFORTH_CHECKER`, `CLANKFORTH_EPOLL`,
  `CLANKFORTH_IOCP`), with the code they kept: the system's own SHA, HMAC, PBKDF2, RSA power and DEFLATE, the
  `poll()` wait, `src/effects_none.c`. It builds on Linux (x86-64, ARM64: epoll) and Windows (MinGW: a completion
  port); macOS and the BSDs no more. Words gone: `compressed-by`, `effects-checked?`, `tester`'s `checker-tests`.
  CI: the minimal and small-board jobs gone; Windows built with MSYS2's UCRT64 (OpenSSL and zlib).
  - `crypto`'s SHA-256, SHA-1, HMAC and PBKDF2 are OpenSSL's - the machine's SHA instructions: a 600,000-iteration
    password hash 294 ms -> 124 on a worker - and `rsa-sha256-sign`'s power is OpenSSL's constant-time one (the
    system's own took longer for a private key's 1 bit than for a 0). The same answers, the same words.
  - mimalloc is the `clankforth` program's malloc (not the library's - a host keeps its own; not with the
    sanitizers or the fuzzers; not on Windows, where linking it doesn't replace MinGW's): the work queue's pages
    139.0 -> 130.6 million instructions (-6%), a new connection a request about +7% requests a second (wrk), peak
    memory -8%. Freed pages go back to the system as they are freed (its purge delay 0: `forth_memory_steady`);
    the idle trim is `mi_collect`. The Dockerfile installs it.
  - `file-sync` is fdatasync (`_commit` on Windows). docs/hosts.md, README.

- **A performance and bug sweep.** Measured with callgrind on the work-queue example's pages (a list page, a task's
  page, the stylesheet, signed in; 100 rounds): 166.6 million instructions -> 138.6 million (-17%); the bench's two
  requests (`bench/http`) 213,045 -> 177,987 a pair (-16%).
  - An HTTP connection's actor ends itself in its handler - and its task (11 KB of stacks) was freed, not kept: every
    connection's was a new one, zeroed. A handler that is over gives its task back first.
  - `read-file` read a 2 KB file into 64 KB, then grew that to 128 - the 64 copied - to find its end: sized first now.
  - Text in the dictionary (every `s" ..."`) given to a word that takes text went through a call that checked the
    address: now no call. An accessor (`name>>`) looked its slot up by name at every use: it keeps the place it found
    for the class it last saw. `%s` found the build's buffer by walking the regions out and looking it up twice: each
    region knows the build round it. `string` looked its object up three times. `s-hash` hashed its text twice (the
    second a byte at a time): once, eight bytes a round.
  - A header looked up by a lower-case name (`s" cookie" r req-header`) made a lower-cased copy each time; `header!`
    another; and every answer lower-cased all its headers to see if one was Content-Encoding. `s=ci ( a n a2 n2 --
    flag )` compares with no copy.
  - From the change to sequences, words slower than before it: `url-encode` made a string for every byte it escaped
    (plain text 776 ns -> 141); `url-decode` copied the text through a quotation to turn `+` into spaces (632 -> 400,
    escaped text); `uuid4` (1257 -> 700) and `http-date>`'s month (505 -> 300) - each now as fast as before it, or
    faster.
  - Bugs, html.templates: a block's branches were read one after the other as if all were written, so a hole after
    `{#if x}/{/if}` in a link was taken for a later part of the URL - `javascript:` went through unchecked; and
    `<a {#if x}href{#else}title{/if}="{u}">` was read as an attribute "hreftitle". Each way through a block must now
    leave the HTML in one place, or the template is refused; a block inside a tag, outside a quoted value, is refused.
    `<!--` in a script is refused (a browser's escaped states read past the first `</script>`). A URL hole's null,
    false, true or float was an error that failed the page: as a hole anywhere else, now.
  Not changed (measured, no gain): the object pool's size.

- **A security sweep** (one review: who can send what, and what it costs - each finding run first).
  - A database of 150,000 records took 40 s to open, and the time grew as the square of its size: each line of its
    file was a look for a tab through every line after it (from the change to sequences). A quarter of a second
    now. Anyone who could make records - below - could make every restart minutes long.
  - A visitor shown a CSRF token - a sign-in form's - was given a session, written for two weeks: 50,000 requests
    of anyone's were 7 MB of records. A visitor's token is in a cookie of its own now (`__Host-sid-csrf`), nothing
    written till the session has something to hold. docs/http.md, Sessions.
  - A live page waits a minute for its script to join it, and a GET costs a client nothing: 280,000 pages waiting,
    800 MB, from one client in a minute. A node keeps `live-waiting-max` (10000) of the pages it opened last; one
    opened before them goes if nothing has joined it (the same flood: 37 MB, and level).
  - Another user of the machine could hold the supervisor's 64 lines for callers, saying nothing: a node started
    again found no place, took its line's end for the supervisor's, and ended - "done", and not started again. A
    caller silent for 5 s is let go, and with no place left the one that has waited longest gives up its own.
  - A live event's name, and a request's path in a log, were written as they came: a line end in one was a line of
    the log nobody wrote, an escape a command to the terminal of whoever read it. logging's `log` writes a control
    character as a space; `type-shown ( a n -- )` (http) types a client's text with `?` for each.
  - "messages still queued after 64 rounds" was said for every chain of a client's requests sent together - three
    lines of the log for fifty requests: once a second at most.
  Found sound, and left: the TLS client's checks, OIDC's and JWT's, the constant-time comparisons, the random
  bytes, SQL's parameters and names, the nodes' link (its HMAC). tests/test_http_sessions.fs, test_http_live.fs,
  test_jsondb.fs, test_logging.fs, test_http.fs; the supervisor's by the review's script.

- **A sweep of the whole runtime for bugs** (six reviews at once - objects, actors, messages, the compiler, the
  network, the data formats - each finding run before it was believed; tests failing before with each fix).
  - *What an actor keeps, found in one step.* The look through an actor's region at its handler's end gave way in
    its middle: another actor let go a table of the program's it was in the middle of (memory read after it was
    freed), or began a look of its own and took the first's marks away - what the first kept was let go, a hundred
    thousand strings at a time; an actor killed in its look left its marks behind. The marks are found in one step
    now, no other's turn inside it (letting go what isn't kept still gives way): about 33 ns for each object the
    state reaches - 3 ms for 100,000, 45 ms for a million, where it was the same time in pieces. docs/actors.md.
  - *Objects.* `%s` of the text being built read where its bytes had been; `>seq` of a byte buffer by its
    reference was a view of bytes that moved as it grew (a copy now); the buffer of a `build` disposed inside it
    was a crash (an error); `permanent` and `rescue` of what is thousands deep overflowed C's stack, or left it half
    moved (no depth now); a second `rescue` of what an actor kept made it the program's, for ever; a map's keys
    went in a message as they were, not copies. A number read from bytes may have a reference's bits:
    `digits>number` gives false for one, `reference? ( x -- flag )` asks, and a bigint SQL Server sends past 2^62
    is a float in its row (it was a cell that named whatever object had that slot: another's row, as JSON).
  - *Actors.* A send that failed (its object too deep to copy) was delivered all the same; `sender` after an await
    answered from mail kept was the one before's; a delay of the largest number (`sleep-ms`, `await-within-ms`,
    `after`) was over at once, its sum with the clock wrapped; `spawn-on` a node that ended with the ask on its way
    waited for ever (nobody now); what followed `self kill` in a handler was cut short wherever its slice ended (it
    runs to the handler's end, or its first wait); a killed actor's last words took the handler's finished sleep or
    file job for their own, and didn't do theirs; a file write let go as its actor was killed went on into whatever
    file was opened next under that number (a job has a descriptor of its own); `restart` in a handler made the
    rest's objects the program's; `actor-type` of an address on another node was this node's actor of that id;
    `.actors` walked every object for every actor (8000 actors: 8.5 s -> 15 ms). A message declared again with
    another number of arguments warns: one name is one message in every vocabulary. Across nodes: a reference let
    go here named, there, whatever had its slot (each node's generations begin at a number of its own now), and a
    tuple was made of the class defined last with its name (it is its vocabulary's).
  - *The compiler.* A program's own word named `branch` broke every quotation; `[:` between `[` and `]` in a
    definition crashed (an error); an error in a quotation's text left a level of `[:` open, its locals with it, or
    the interpreter compiling; `leave` with no loop open went on at a number (a warning as it is defined, an error
    as it runs); `TUPLE:` with a slot's name too long left the vocabulary `accessors`. The checker went silent on
    any word with a local stored twice - every counter - and on `any?` `all?` straight after a quotation: such words
    are checked now, so **a comment that was wrong and unnoticed warns** (an error in strict mode).
  - *The network.* Every message a WebSocket's owner sent to a socket whose client had gone was kept for ever
    (megabytes a connection with permessage-deflate): what is sent is a copy now, let go with a message no one
    takes - `ws-text`'s string is the handler's own, with no need of `dispose`. A client that asked and didn't read
    kept its connection, its megabytes and its place among `http-connections-max` for as long as it kept its
    socket: closed once it takes nothing in `http-idle-ms` (a connection closed with bytes to go: 20 s). The loop
    span at a whole core while a reset connection's input was full and its handler waited. A static path past the
    system's limit was a 500 and a line of the error log (a 404). Read more strictly: `Accept-Encoding` by its
    grammar (`gzip;q=0;x=q=1` took gzip, `xgzip` too), the version (`HTTP/1.1junk`), a header's value trimmed of
    spaces and tabs only (a vertical tab before `chunked`), the client's status (`$c8` was 200) and
    `Transfer-Encoding` (`xchunked`), a WebSocket handshake's key and version.
  - *Data.* TDS: a reply of columns that take no bytes made 4 GB of rows from 68 KB (refused); a packet size of 8
    from the server made packets for ever; money's least value was garbage. sql: `USE/**/x`, `USE"x"` passed the
    database lock, and `'do not use this'` didn't; a ROLLBACK in a dry run's text ended its transaction (refused);
    a condition with no operator (`{"Status":{}}`) was every row's (refused); a form's `+5` was 0. calendar: days
    before 0000-03-01 were a day off; the 30th of February, 24:00 and `+99:99` were dates (false);
    `>http-date`'s year is four digits. Templates: a comment ended by `--!>`, `&#9;` before a URL's hole and
    `</scriptx>` each hid a hole from its check. jsondb: records by an indexed field came in another order once one
    was written again (and another again on a replica); a log line whose sum held was taken with any name or
    number in it. `check-password` threw on a hash whose iterations overflowed a cell.
  New words: `reference?`, `s-place ( a n m -- i )`, `days-in-month`, `leap-year?`.

- **A quotation run where it lies: what a review found.** (All in the entry below's change, merged just before.)
  A word with no locals had a frame made for its quotation's cells where the walk stood - over what the word had
  put on the return stack: `100 >r [: 3 > ;] count r> +` gave 4, and crashed threaded. No frame is made there now
  (the quotation is called). In a defining word that frame was still there at `does>`, which returns by the
  return stack: a crash as the defined word was made - and so it was, before any of this, for a `{:` before
  `does>`; `does>` leaves the frame now, and the part after it is code of its own. `jump` after such a walk was
  refused ("not from a word with locals" - it had none): the frame is left first. Every quotation's cells were
  added to its word's frame, so a word that calls itself overflowed the return stack at depths it had reached:
  two quotations of a word share their cells. And one from before: `if [: a ;] else [: b ;] then each` laid the
  walk over the second quotation's literal, where `then` had pointed a branch - it is the word, given whichever.
  A quotation's machine code is made once the word after its `;]` is known: one run where it lies has no use for
  it, and was translated twice (loading http, live pages, templates, jsondb and sql: 1,337 definitions
  translated -> 1,223, 186.9 million instructions -> 175.7 million). To know: `count each-index map-index find-index` are checked through now, as
  `each` is - a quotation of the wrong shape for one warns where it was silent (an error in strict mode).
  tests/test_quotations.fs (each failing before).
- **A quotation is run where it lies.** A walk or a combinator straight after its quotation was laid down as a loop
  that called the quotation for each item - and a quotation with a local of its own made a frame each call, one
  naming its word's locals (a closure: most are) had that word's frame looked for through its own at every local, a
  call of C each. Timed after the library's loops became walks: a walk whose quotation names a local was about
  four times a `do` loop, and several of the words converted were slower than they had been. Now the word is laid
  round the quotation's code, which stays where it is: no call, its locals cells of the frame around it, its
  word's locals that frame's own. So for `each map filter reduce find`, `dip 2dip keep 2keep when unless` - and,
  new, `any? all? count each-index map-index find-index` (they were words of the prelude's, an `execute` an item),
  `with-scratch` and `build` (most of the library's quotations are theirs). What can't be - an `exit` in its
  middle, a closure made in it, a frame to make inside an `if` - is called as before, and a closure given to
  another word reads its word's locals in machine code now. `all?` stops at the first item it doesn't hold for
  (the word too). Nothing to change in a program's code, and `see` shows it as written.
  Measured, in instructions for a walk of 100 bytes: `each` writing a local of its word's 22,465 -> 4,368, pushing
  each onto a buffer in a local 20,923 -> 7,226 (the `do` loop: 5,446), `all?` 26,970 -> 4,591; with no local,
  `each` 4,360 -> 3,959, `map` 7,763 -> 7,862. The library's words, in nanoseconds: `safe-url?` 975 -> 243,
  `cp1252>` of 320 bytes with accents 8,438 -> 2,820, `url-decode` of mixed text 1,891 -> 791 (it and `safe-url?`
  written again: no piece made for each escape, no copy of a URL with nothing to drop), a TDS reply of 200 rows
  2.85 ms -> 2.39 ms. The bench's two requests 212,487 instructions -> 209,744; the work queue's pages 1,079,832
  -> 1,053,847 and 788,917 -> 759,974 a request. tests/test_quotations.fs.
- **The library reads text by sequences, not a byte at a time.** Every `do ... c@ ... loop` over text in `basis/`,
  and every `a n s-bytes drop to a` (about a hundred words: http and its parts, the templates, jsondb, the SQL
  client and its TDS reader, calendar, crypto, urls, html), is a sequence's word or a text word now: `each`,
  `all?`, `find`, `split`, `replace`, `span` over a class of bytes, `s-slice` for a piece. The TDS reader holds the
  reply as one sequence and a value as a place in it (`le>`, `nth`); a decimal's digits come of `map` over its
  bytes (no buffer shared by the node, so no `atomically`); jsondb's log is read by places in its file's text.
  New words, each small: `>seq ( a n -- seq )` text as a sequence (a string itself; a slice of a shorter piece, or
  of memory), `split1 ( seq sep -- before after | seq 0 )`, `trim-slice`, `seq-at? ( seq sub at -- flag )`
  (`starts?` and `ends?` are it: no piece made), `item-at?`, `index-from`, `last-index`, `%part ( seq from to -- )`,
  `s-find-last`, `byte-class` (`' digit? byte-class digits`: a table for `span` and `s-marked`, of its test - the
  five ways tables were filled by hand are one), and `checksums`' `hex> ( a n -- s len true | false )` (five tests
  had their own). `s-bytes` stays, for what reads memory (a float, C). A word that takes
  text leaves nothing behind wherever it is called: one that only cuts it uses the text words (no object made),
  one that walks it works in a region of its own. Found on the way: jsondb's `whole?` left a
  string for every line of a log read back. Measured: the bench's two requests 215,389 instructions -> 212,433;
  the work queue's pages asked for on kept connections 1,087,557 -> 1,088,333 and 782,525 -> 785,805 instructions
  a request (the same, within half a percent). tests/test_sequences.fs, tests/test_strings.fs,
  tests/test_checksums.fs.
- **What an actor no longer names is let go.** An object rescued to an actor stayed till the actor died or
  `dispose`: a field given another left the one before for good - a long-lived actor grew with every value it
  replaced. Now, as a handler ends, once the region has grown to twice what was last in use (and 256 objects), it
  is looked through: what the actor's state record names, and what that holds (through the program's own tables
  too), is kept; the rest let go - by the handler's own task, giving way as it goes. What an actor keeps is named
  from its state; one named only by a `variable` is the program's (`rescue-all`). `collect-always!` and
  `CLANKFORTH_COLLECT_ALWAYS` look through at every handler's end - CI runs every suite so, and the library
  needed no change for it (two test actors named what they kept). Measured: the bench's two requests 214,565
  instructions -> 215,333; an actor putting a new value in a field 300 times holds 256 objects at most, where it
  held 300 and counting. tests/test_collect.fs.
- **What a message carries is a copy.** An object an actor made or keeps, given to `send`, is copied with what it
  holds into the message; delivered, the copy is the receiving handler's own. No two actors have the same object:
  what one lets go is not under another's feet (the kept object sent by reference, read by its receiver as the
  owner disposed of it - last sweep's crash in `rescue` - can't be said any more), and what one changes no other
  sees. The same object twice in a message is one copy; one that holds itself, a copy that holds itself. The
  program's own - made as it loads or at the prompt, kept by `rescue-all`, `permanent` - go as they are, as the
  dictionary's data does, and `rescue-actor` leaves them where they are (it took one into the actor's region, to go
  when that actor did: a pool's configuration, with its first connection). Measured: the bench's two requests
  214,843 instructions -> 214,565; the work queue's page 4,354 a second -> 4,506 (no change to speak of: what a
  request sends is small). tests/test_messages_copy.fs. A script that kept what it was sent without rescuing it,
  or changed an object for another actor to see, changes (docs/hosts.md).
- **What comes on a connection is read as a sequence**: `net-view ( conn -- slice )` gives it as a slice - no
  address - that names nothing once its bytes are taken, more come or the connection goes: read then, it is an
  error said, where `net-input`'s address kept across a wait was memory read after it had moved (the crash the
  last sweep found, in a chunked body and a WebSocket frame). The library's readers of what a stranger sends are
  written over it: HTTP's requests and bodies in chunks (`request-at`, `dechunk`), the client's answers,
  WebSocket frames, SQL Server's packets - positions in a sequence, no `c@`.
  - **slices** (Factor's): `<slice> ( from to seq -- slice )`, `head-slice`, `tail-slice`, `slice?` - a piece of a
    string that is no copy, read as a string by every word that reads one; its string let go, an error to read;
    kept or sent, its string with it.
  - for what reads a protocol, each from a place in a sequence: `span` (a class of bytes run through),
    `digits>number` (digits of a base, nothing else), `be>` `le>` (bytes as a number), `b-append-seq`, `seq-xor`
    (a frame unmasked: the loop of `c@` and `xor` a byte at a time, gone). `subseq-index` and `index` of bytes in
    bytes are the C library's search; `subseq` of a string copies once.
  - **A string doesn't change**: `nth!` on one is an error (it was allowed; a string's bytes are changed as
    bytes - `<bytes> like` - or a new one made). `>hex` is `8 4 regroup` and a table; a cookie's name and value
    are checked by a table each; a session token's pad comes off by `seq-xor` - loops of `c@` gone.
  - `dechunk` takes a sequence (`( in limit b at -- used | 0 | -status )`: it took `a n`); `first-line` and
    `rest-lines` (http's, never said in the docs) are gone.
  - Measured: the bench's two requests 213,913 instructions -> 214,843 (0.4% more), with the objects' lookup
    written in line (it was 2,300 of them).
- **Objects are known by references, not addresses.** A cell that names an object has a mark in its top bits, the
  object's kind, the generation of its slot in the objects' table, and the slot's number: the object is found by
  two loads and a compare (the table searched by address, and the list of those asked for last kept to make that
  bearable, are gone - as are the table made anew as it grew and what carried it over, a few slots at a time: the
  slots are in chunks that never move, a chunk more as they are needed, one all free given back).
  - One let go names nothing, even when another object has its slot: by its address it named whatever came to be
    there - what let a walk go on over another kind of object, and a rescue on in freed memory.
  - A reference is no address: `c@` or `+` on one is an error said (`an object where an address belongs`), in
    machine code too.
  - No number read from text is a reference: `string>number` refuses one with the mark, `json>` reads it as a
    float. What a stranger sends names no object - the question the last sweep left open.
  - Text is `a n` with a an address or a string's reference: `string ( s -- s len )` gives the object itself as
    text, as every word that makes a string does, and every word that takes text takes it. `s-bytes ( a n -- addr
    n )` gives the bytes' address for the words that read memory; the library's words that walk text a byte at a
    time begin with it (105 of them: they are what the sequences' words replace next). `move` copies out of a
    string given by its reference; the `c` vocabulary gives C a string's bytes.
  - Measured: the bench's two requests 211,544 instructions -> 213,913 (1.1% more: an object's lookup is a third
    of what it was, and each text a word is given by reference is checked - alive, and as long as said - where an
    address was taken on trust). tests/test_references.fs.
  A host's scripts that used a string's cell as an address change (docs/hosts.md); `forth.h` is as it was.
- **Steps counted the same in machine code as threaded, and by a word's work**: a handler's slice is steps, and
  machine code counted one at a word's start and one at each jump back - a loop's turn one step whatever words of
  C's it called, a word of C's one step whatever it worked on. So slices ran several times their steps' time, and
  a handler looking through a big text over and over held its node for all of it. Now machine code counts four
  steps for each word of C's called (in a loop: at its jump back; outside any: as the word begins), and the words
  whose work grows with their data count it by its size (`forth_worked`, forth_internal.h: `s-find`, `>string`,
  `compare`, `s-upper`, `b-append`, `sort`, `sha256` and their kin). Measured, the longest another actor waited
  while one handler looped: `text length` 528 us -> 67; `s-find` in 100 KB, 2000 times, 11.9 ms -> 0.29;
  `>string` of 100 KB 6.2 ms -> 0.22; `compare` 5.3 ms -> 0.16. The bench's two requests 209,740 instructions ->
  211,544 (0.9% more: the checks, and less written in line by the compiler). tests/test_steps.fs: each by the
  turns it takes - the same on any machine. Not changed: code C runs (`sort-by`'s comparison, `map-each`) gives
  way after it, not inside.
- **A bug and security sweep** of what the last weeks changed (the readers and writers in C, long work that gives
  way, the walks, zlib), five reviews each trying to break its part. Fixed, each with a test that failed before:
  - **net: what came stays where its handler has it** (a crash a stranger could cause, there since slices). A
    handler given way in the middle of a request - a chunked body, a WebSocket message being unmasked - held
    `net-input`'s address; more arriving meanwhile grew the buffer, or the peer's reset freed the connection, and
    the handler went on in freed memory. Now a connection whose owner is stopped in the middle of its work (not
    waiting: given way) is not read on, nor let go, till the handler has ended or waits. Seen with a chunked POST
    sent in pieces and a WebSocket closed mid-message: the server died under AddressSanitizer; it answers now.
  - **maps: keys hashed with a key of the process's own** (SipHash-1-3, the key random at start: it was FNV-1a,
    the same everywhere). 65,000 JSON keys made to collide took 3.6 s of one node to read, every other client
    waiting up to 475 ms; 0.04 s and 3 ms now. A request costs 2% more instructions for it (measured below).
  - **rescue gives way only with the task's own objects**: a tree another actor keeps, sent by its address and
    rescued here, was moved as others had turns - its owner letting it go meanwhile left the move in freed memory.
    That one is moved in a step. `rescue-all` and `rescue-actor` give way as `rescue` does (they were one step:
    9 ms at 144,000 objects).
  - **each map filter reduce find: the sequence let go and another kind made where it was** (the allocator gives
    the block again) is an error at the next item. The walk went on over the other one - `map`'s cells written
    into a byte buffer, a string read to the length the list had.
  - **A handler isn't stopped as "ran too long" for code C runs over and over** (a sort's comparison, `map-each`,
    `atomically`): a slice that ended in there got another, and the way was given only if a slice happened to end
    between two such runs - a handler sorting 3000 rows for each of 5000 pages held its node 115 ms at a time and
    was killed after 395 pages. The way owed is given at the first step after the run: 4999 turns for 5000 pages.
  - **A region's list of what it made is what it has**: it was to be packed when full, and was grown at half full -
    never packed. An actor that kept one object of each message's listed them all, 8 bytes a message for as long
    as it lived; a loop making and disposing two million grew 16 MB. An object let go, or moved out, leaves its
    place there and then; the holes are closed a few at each object made (no pass over the list: that would be
    milliseconds for a big actor's).
  - **An object made counts as 20 steps of its handler's slice**: a loop making objects ran its slice of steps
    for 3 to 15 ms (a word of C's is one step); 3 ms at most now, the table's growth.
  - **The objects' table is carried fast enough to be done before the next**: after a burst (two million objects
    alive, then few) the smaller table filled before the big one was carried, and the rest was carried at once -
    21 ms for one string made. What remains there is the system's own time giving 160 MB back (6 to 12 ms, once).
  - **A worker's finished job is taken by the word that asked for it** (by where it was called, not by its name):
    an actor killed while its long text was gzipped on a worker, whose last words gzip something themselves, got
    the long text's bytes and two cells left on its stack.
  - **gunzip reads every member** of a file of several (they were ignored after the first: a file cut off in a
    later member read as whole), and refuses bytes after the last that are no member. Out of memory inflating is
    an error, not "not DEFLATE". The system's own CRC table is made once, by one thread (two nodes' first gzip at
    once could read it half made).
  - **`does>` after the word was named in code**: machine code had the CREATEd word's address written in, and went
    on pushing it - made again now, as for a word defined again.
  - **JSON numbers**: a number of more than 62 characters was refused (1024 now); `-9223372036854775808` is a
    whole number (it was a float); `1e999` is an error (it was infinity, written back `null`); a whole number that
    is a live object's address is read as a float (to `>json` and `json-free` it was that object: its text
    written, the object let go - docs/forth.md, Objects, says what stays open: a cell doesn't say what it is).
    A tree read at `json-depth-max` can be put inside a program's own lists and kept (objects go 64 deep, were 32:
    the move failed half way); set higher than 40 it is 40 - as deep as `json-copy` and `json-free` go.
  Measured: the bench's two requests 204,544 instructions -> 209,127 (2.2% more: the keyed hash, the list kept
  exact, the count of objects made). Left, and said in docs/actors.md: a big tree sent, an actor killed that keeps
  one, `build`'s end - one step each, 8 to 15 ms at 144,000 objects.
- sequences: `translate ( seq table -- seq' )` and `regroup ( seq from to -- seq' )`, a whole sequence at once in C
  - an item through a table; the same bits cut another way. base64 is written over them (basis/base64: a dozen
  lines of Forth, no loop): bytes' bits by sixes, each its digit. The same text and bytes as the words that were,
  on 4,086 inputs. A browser's round of the example app 2.400M instructions -> 2.288M (4.7% fewer; 7.3% fewer than
  before the walks, the bytes in line and this - where the same words written in C, taken out, gave 12%).
- **A byte pushed is machine code in line**: `b-push` and `%c` were calls of C of 54 and 60 instructions - what
  every loop over bytes in the library costs (base64, a URL's encoding, html's tags). Now the buffer is found by the
  record asked for last at its address (object_of's first look, written in line) and the byte put where its bytes
  end; `%c` finds what is being built by the task's region. Not asked for lately, not a buffer, full, not a byte: the
  primitive's, as it was. Measured: a loop of `c@ ... b-push` 94 instructions an item -> 44; a browser's round of
  the example app 2.469M -> 2.400M (2.8% fewer), with no word of the library changed. tools/native-diff.py pushes
  bytes and builds strings in its random definitions (60 seeds agree four ways).
- **Sequences' walks are quick**: `each map filter reduce find` over a string cost 160 to 272 instructions an item -
  the slowest way to read one, so the library's own code is `do` loops over `c@` and `b-push`. Now an item is read
  where its sequence was found (kept with the walk; looked up again only after an object has been let go), the
  steps `(each-next)`, `(each-item)` and `(each-keep)` are machine code in line, and a quotation with no locals is
  written into its walk or combinator (its empty frame's word had no fast path: every such quotation was called).
  Measured, a 10,000-byte string: `each` 160 -> 41 instructions an item, `map` 272 -> 59, `filter` 272 -> 61,
  `find` 172 -> 41; a `do` loop summing with `c@` is 23, one mapping with `b-push` 94, C 17. tools/native-diff.py
  writes walks into its random definitions (60 seeds: the four ways agree). The base64 and html words written in
  C for a moment (b8f1d45) are Forth's again: to be written over sequences, not bytes.
- json: `>json` writes in C (`(>json)`, src/objects.c), where the writer was Forth's words: the same text - checked
  against the writer that was on 2,353 values (every byte in a string, UTF-8 whole and broken, floats, numbers'
  keys, bytes, tuples that aren't JSON's) and the 2,412 texts read and written back. Measured, a 62 KB text
  written: 124 instructions a byte -> 40, 0.85 ms -> 0.18. A long value written in a handler gives way as it is
  written, and is asked for anew at each item: one let go by another actor meanwhile is an error said. Lists and
  maps 200 deep are written (the words' return stack overflowed); deeper than 512 - one that holds itself - is an
  error, and what was written so far is let go.
- A browser's requests profiled (callgrind: the work queue example's queue page, a task's page and its stylesheet,
  signed in, with a browser's headers - so each answer gzipped: 2.673M instructions a round, 28% of them zlib's)
  and what was cheap mended - 2.480M a round, 7.2% fewer:
  - zlib at level 3, not its default 6: every page is deflated as it is asked for. A 2.5 KB page 291,000
    instructions -> 235,000 (990 bytes for 966), a 62 KB JSON text 2.6 million -> 0.93 (2,997 bytes for 2,720;
    200 us -> 87).
  - A string made of bytes at hand isn't zeroed first, and its record's length is set as it is made (it was looked
    up again to set it): a page is built of thousands.
  - A region's end keeps its place in a local.

  What is left of a browser's round: zlib 24% (`http-gzip-min` says how long a body must be to be gzipped - 1024;
  0: never. Node's and Bun's own servers gzip nothing), the objects' layer 30%, Forth's machine code 16%.
- **Long work in a word of C's no longer holds its node.** A slice counts steps, and a word of C's is one step
  however long it works: a handler gzipping 2000 pages took one slice (its node's other actors waited 61 ms), a
  megabyte of JSON read and let go was three steps of 20, 10 and 11 ms. Now such work is counted against the
  handler's slice by the clock (`forth_work_steps`, `forth_slice_charge`: forth_internal.h), and:
  - `json>`'s reading, `rescue` of a tree of very many objects, and a region of very many let go (a
    `with-scratch`'s end; a handler's, which its own task now does as it ends) **give way in their middle**
    (`forth_give_way`) and go on at the task's next turn - with machine code under the task; threaded, after the
    word. `json>` reads a copy of a long text, so the text may be let go by another meanwhile.
  - `compression`'s words do more than 8 KB (4 KB by the system's own code) **on a worker thread** while the
    handler waits; http.websocket no longer writes to a socket that went while a long message was compressed.
  - The objects' table is carried to a bigger or a smaller one a few slots at each object made or let go (at
    once: 7 ms at a hundred thousand objects), the rest at the idle loop's trim.
  - `forth_memory_steady()` (forth.h, new; the tool calls it): glibc's allocator set not to gather small freed
    blocks and join them all at once (one free() took 4 ms after 144,000 objects) - docs/hosts.md.

  Measured, the longest another actor waited while one handler worked: a megabyte of JSON (144,000 objects) read
  and let go, 44 ms -> about 1 (0.7 to 2 over runs); 60 KB, 2.1 -> 0.3; 2000 pages gzipped, 61 ms -> 0.14; a megabyte gzipped 40
  times, 611 ms (15 at each) -> 0.7. An ordinary request: 223,836 instructions -> 225,398 (0.7% more: the table's
  two-table lookup, a clock read at a region's end). A handler's objects now go over its last turns: `objects`
  right after its last word may still count them (tests wait for the actor to be idle). At the prompt, through
  `execute`, in `atomically`: nothing gives way, as before.
- compression: the work is zlib's where the build finds zlib (`CLANKFORTH_ZLIB`, on by default; `-DCLANKFORTH_ZLIB=OFF`
  or no zlib: the system's own code, as it was - the same words and streams). **A host built by CMake links zlib
  where it is found** (docs/hosts.md). A call is given a stream of its own and keeps nothing: any actor's, on any
  node, at once (tests/tsan_stress.fs compresses on every node together). zlib's window is sized to the input - with
  its usual 32 KB one a short message was slower than the system's own (300 bytes: 37 us against 15), sized 7.
  Measured (gzip, the same binary built both ways): a 2.5 KB page 53 us -> 18, a 62 KB JSON text 600 us -> 200, a
  300-byte message 15 -> 7; inflating 2 to 4 times faster; sizes within 2% (966 bytes against 979). Each engine reads
  what the other writes, and Python both; 312,000 cut and changed streams are taken or refused by both alike.
  New: `compressed-by ( -- s len )` says whose the work is. CI's `minimal` and small-board builds keep the system's
  own code tested.
- json: `json>` reads in C (`(json>)`, src/objects.c) - the text into maps, lists, strings and numbers there, where
  the parser was Forth's words. The same values, and the same said of text that isn't JSON (what was expected, at
  which byte): checked against the parser that was on 2,412 texts, whole and broken. Measured, a 62 KB text of 300
  records: 251 instructions a byte -> 97, 1.40 ms -> 0.70 ms; what is left is making the objects (a third of it the
  C library's malloc), not reading. A number is read in decimal whatever `base` is (it was read in the base); half
  of a surrogate pair alone is said as JSON's error.
The web side profiled (callgrind, the work queue example's queue page, a task's page and its stylesheet, signed in,
once warm: 2.814M instructions a round) and what was cheap to mend, mended - 2.125M a round now, 24.5% fewer:

- A task-variable's cell is in line in machine code (the running task's block, a place in it): each was a call of C,
  and a page asked two thousand times - the html builder's and the parsers' places are task-variables. 7.7%.
- Every word that takes a list, a map, a string or bytes asks whether its argument is one: a lookup by address in the
  objects' table, 47 instructions, an eighth of a page's work. The sixteen asked for last are kept and looked at
  first, where the word asks (the address and the kind compared): 8.2%.
- http.live told a region's HTML from what it last sent by its SHA-256 - a tenth of a page's instructions. A quick
  number of the text does (`s-hash ( a n -- n )`, new: seeded each run, not for secrets): 8.6%.
- A byte buffer's room is seen where it is asked for (`b-push`, `%c`, `%s`: it has it nearly every time): 2.5%.

The web benchmark's two small requests (`/json` as a browser sends it, `/hello/:name`): 232,974 instructions ->
223,343 (4.1% fewer) - they build little. What is left at the top of a page's profile: the objects' table as
objects are made and let go (6.7%), copying and clearing memory (7%), and the checks of tuples' slots and actors'
state fields.
- Machine code: a variable's address, a constant's and a value's number, and a string's text (`s" ..."`) are in
  line - the address a number in the code, the number read from the word's cell - where each was a call of C. They
  were 183 of the 660 or so calls of C a pair of the web benchmark's requests made (a string 90, a constant or a
  value 77, a variable 16). Measured, that pair (`/json` as a browser sends it, `/hello/:name`): 237,464
  instructions -> 232,974 (1.9% fewer). One defined again at the prompt or by a reload: its callers are made again,
  as those a small word is written into are. (A task-variable is as it was: its cell is each task's own.)
- Machine code: a literal and the words that work on it alone are one number in the code - `2 cells`, `60 1000 *`,
  `2 3 + 4 *` - and where a `+`, a `*` or a comparison of the stack's top follows, its operand (`2 cells +` is one
  add). Their arithmetic is the words' own (sums wrap, a flag is -1 or 0), and the room they would have needed on
  the stack is still asked for. Measured, a loop of `swap 2 cells + +` and `60 1000 * +`: 49.7 instructions a turn
  -> 44.7. A web request has next to none of it. `' word native-bytes ( -- n )`: its machine code's bytes.
- The checker: a word's note of the shared cells it touches was looked for through every note there is, at each
  call of it compiled - a program's load took time by the square of its words. Found by the word's address now.
  Measured, a program of n words that each call a word with a note: 40,000 words 4.3 s -> 0.73 s (0.88 s where the
  word called has no note), 20,000 1.03 s -> 0.37 s, 5,000 0.14 s -> 0.10 s.
- jsondb: a batch that fails leaves what it took back as it was. A record it had deleted went back as the last of
  its collection - the leader's order (`db-list`, `db-newest`, a query's) another than its file's and its replicas'
  till it was opened again - and an id it had made kept a deleted record's mark, its first real put its second
  revision. Each is put back in its place, at the revision the collection had. `s-key-after`, `s-move-before`
  (maps: an entry's place).
A sweep for bugs over what 0.8.0 and the work since added (five reviews, each finding seen to fail before its fix):

- net: a connection whose client went away with part of an answer unsent (a download given up) was never let go -
  its socket and what waited kept, the write tried again every round, a core busy for good. It is freed. (A send
  that fails drops what waited; a connection ended is not read as cleanly shut after.)
- net: a client slower than what was written for it made the server hold every byte sent it so far - what had gone
  stayed at the front of what waited, till all of it had (never, for a slow one). What has gone is room again.
  Measured: a 2 GB file to a client reading 2 MB/s, the server's memory 7 MB throughout (it grew 7 MB every 4 s).
- net, http: a client that ends its own sending once it has asked (a half-close: `nc`, some checks and proxies) got
  no answer if the handler waited for anything - a file, another actor - or the start of a long file only. Its
  connection is kept while its actor's handler is at work, and what that writes goes. `net-gone? ( conn -- flag )`
  (new): nothing more can be sent it - `req-gone?` asks that now; `net-shut ( conn -- )` (new): this end's sending
  ended, what comes still read.
- http: a client gone while its handler waited was a handler's failure in the log each time (`net-write`, `net-input`
  on a connection let go) - a download cancelled, a video sought in. It is nothing now: the actor ends.
- http.files: a Range whose numbers are longer than a cell holds gave a 206 with a negative length, or a 500: a place
  past any file's end now (416, or to the end). An If-Range that doesn't hold gives the whole file even where the
  Range asked for is past this file's end (it was 416). A file put in the place of one being sent (a deploy's rename)
  ends the answer there - it went on, the old file's start and the new one's end as one.
- jsondb: a replica died - every request through it refused from then - of an index said again through it
  (`db-unique` at a node's start) while a write of the leader's wasn't in the copy yet: the answer has no text, and
  none was to be kept.
- jsondb: a crash once a snapshot was written and before the log was emptied left a unique index wrong on the next
  open (a record put and deleted in the log took another's place among its keys: the other no longer found by it,
  its value free to be taken again), or the database not opening at all (an index dropped and made another way).
  The indexes a database's files say are made once both are read. 0.8.0's files are read as they are.
- json.query: a field's condition said twice (`where$=` of it again, `where-null` after) took the first one's place
  without a word - a filter a request named could undo the handler's own. It is an error. A map given to `where=`
  (a request's JSON) was read as operators: it is a value. A query's error keeps its text through `query`.
- jsondb, from the interpreter (a program's top, the repl, a test): `db-first`, and every request that failed, kept
  an object each time. A query sorted with nothing found sorted from no address (undefined in C; a sanitizer's stop).
- A pool's nodes, their connections to each other: the pool's secret was said outright as one was made - to
  whatever listened where a node had been (a local process that took a dead node's port had it, and with it every
  node's actors). Each end now proves it has the secret (HMAC-SHA-256 over both ends' nonces) and neither says it.
  A connection that hasn't proved itself is read a hello's length, not the gigabyte it says is coming (a node at
  7 MB went to 221 MB for 300 MB sent it; now the connection is closed).
- A pool's nodes and supervisor waited on their sockets with select: one numbered past 1023 - a node with a thousand
  connections open, another node connecting to it - was written past the set's end (memory spoiled; a build that
  checks stops there). They poll.
- A pool: a name given here to another node's actor (`register-name` of an address `whereis` gave) was said to
  every node, and the actor's own node closed the connection for it, what was on its way lost; such a name is this
  node's alone, and a name frame that isn't the sender's own is passed over. The supervisor started with SIGCHLD
  ignored (by a script, a service) never saw a node end: none started again, the pool never over. A node of a
  program whose file was replaced (an upgrade) couldn't be started again, tried for ever: it is started from the
  program it was (Linux: /proc/self/exe), and a node that can't be started five times running stops the pool.
- Machine code: a `begin ... until` counted no step as it went round (only `again`, `repeat` and the do-loops did) -
  a handler whose long work was one never gave way, its node held till it was done; a script's that never ended was
  never stopped. It counts (measured: 300 million turns of an empty one 1.5% slower).
- Machine code: a word that takes its caller's return address (`r> cell+ >r`, in-line data read by `r> dup cell+ >r
  @`) was made machine code when it had as many `>r` as `r>`, and the change passed over - a wrong answer, or a
  crash. Such a word is left threaded (by the way to each `r>`, not the totals): it works, or - where its caller's
  machine code can't follow - is an error said. `exit` and `leave` given to `execute` are an error in both (they
  ended the word that ran them in threaded code, and underflowed the return stack in machine code).
  `CLANKFORTH_CALLS_ONLY` writes no call in line (it still did, of words with no fast word in them); `within` on
  a full stack overflows in line as the prelude's does.
- The checker's warning of a handler's work kept in a shared variable: eight cells were noted of a definition, and
  the words it called came first - a handler that called two of a library's words (jsondb's, `respond-file`: their
  settings read) had its own left out and was never warned. Every cell is noted. `c!` then `c@` of a variable is
  work kept there too. A warning that is an error (`strict!`) came in the middle of `end-behaviour` - the handlers
  after it left out of a behaviour its actors already had, the definition still open: the behaviour is whole
  first. `in-handler` with nothing on the stack read the cell under it. `ready-check`, `metric`,
  `on-actor-failed` and `sql-token` say their words run in handlers (`in-handler`), as routes do.
- http.live: a region gone from a render, an element written by hand with its id in its place, sent nothing - what
  is round the regions was the same bytes; where each region's contents were is marked now. A render that failed
  part way (a later region's query) left the regions before it noted as the browser's, which they never reached:
  what was noted is forgotten, and the next render sends the whole body.
- Windows, a pool's nodes: `listen-local` listened on every address (the supervisor's socket); on this machine only
  now (the pool's test has every node `listen-local` on one port and be asked there - run by CI's Windows job; that
  nothing answers on the machine's other addresses is by reading, not by a test). The supervisor's sockets are its own - a node started again
  held the other nodes' lines, and (Windows) a connection being handed just then, open.
- `shell` and `shell-output` on Windows: a command with more than one thing in quotes (`"C:\a b\x.exe" "c d"`) ran
  as no program at all - cmd.exe takes the first and the last quote of such a line away. The command is given to it
  in a pair of quotes of its own now, which are the ones it takes. Found by CI's Windows job at its first run of
  the pool's test (a tool and a program, both quoted).
- A program's nodes as processes: `n as-nodes` (system's). The process that says it becomes a supervisor: it starts
  the program again n times, each a node - its own process, Forth, actors and memory - starts again one that ends
  (a crash in the system's C took every thread-node with it: it takes one process now), tells them to stop when it
  is told, and ends them if it is killed. `node-index`, `node-count`, `node-life`: which node this is. Every node
  listens on the program's port: the system spreads the connections (Linux, the BSDs), or - Windows, which can't -
  the supervisor listens for them all and hands each connection to a node in turn (written and compiled; run only
  by CI's Windows job, once this is a pull request). Seen (Linux):
  three nodes on one port, one killed by a signal as it answered - the other two answering all the while, the third
  back in 200 ms. `forth_set_program` (forth.h, new) for a host whose scripts say it; the tool does
  (docs/hosts.md). src/supervisor.c.
- ... and their actors reach each other: an address names an actor in another node's process as it names one on
  another thread's node - `send`, `monitor`, `link`, `kill`, each node connected to each other directly (the
  supervisor not on the way). `register-name` is told to every node; `whereis` finds this node's own first, then
  another's. A node that ends: its names gone, `died` to those who watched its actors, those linked to them dead; a
  message to its old address goes nowhere - an address names one life of a node. jsondb's replicas run across
  processes unchanged (a test: a database on one node, its copy on another, 400 KB of records in one message).
- A jsondb folder is one opener's at a time: `db-open` holds the system's lock on it (`file-lock ( file -- flag )`,
  new in system: gone when the file is closed or the process ends, however it ends), and a second open - here, or by
  another process - is refused, saying so. Two processes on one folder each wrote the log as if alone; with a
  program's nodes as processes that is the first thing to get wrong. `examples/nodes-server.fs`: such a program,
  each node its own folder.

- jsondb keeps its indexes. An index was only in memory: a program made each one again every time it opened the
  database, and one it forgot - or made after its first writes - was a unique rule quietly not there. An index is
  now a line of the log, as a record is: made to last before `db-index` / `db-unique` answers, in the snapshot after
  a compaction, sent to the replicas with the leader's other lines, and there when the database is opened. Said
  again as it is, nothing is written - so a program that makes its indexes at each start (every one did) goes on as
  it is, and has them kept from its first start with this. `db-drop-index ( field n c n db -- flag )`, new: one let
  go (kept too); an index there already another way - unique or not - is refused till it is dropped. A database an
  index was made in is still read by 0.8.0 (it knew the line, from its replicas); one an index was dropped in is
  not, till it is compacted.

- `http.files` sends a long file a piece at a time, and a part of a file when asked. Every file was read whole and
  written to its connection at once: a file's size in memory for each client taking it, and one past 64 MB not
  served at all (a connection with that much waiting to go is ended). Now a file over `http-file-whole-max` (1 MiB)
  is read 64 KiB at a time and sent as its client takes it: a 300 MB download through a client held to 40 MB a
  second, the server at 7 MB throughout, the file whole at the other end. And `Range: bytes=` is answered - 206
  with `Content-Range` (from a place to another, from a place on, the last so many), 416 past the file's end,
  `If-Range` by the file's date, `Accept-Ranges: bytes` on every file - so a download goes on where it stopped and
  a video is sought in (curl's `-C -` and `-r`: the same bytes). A shorter file is read whole and gzipped, as before.
- `respond-start-sized ( length status req -- )`, new (http): a streamed answer whose length is known - its head says
  `Content-Length`, its pieces go as they are, the connection kept after, to HTTP/1.0 too. `respond-drained ( req --
  )`, new: a handler streaming waits here while more than `http-stream-ahead` (256 KiB) of its answer is still to
  go, so what waits for a slow client is bounded. `read-file-part ( path n from count -- s len )`, new (system): so
  many of a file's bytes from a place. 416 has its reason.

- jsondb by values, and queries written in Forth. Its words took and gave JSON's text: a query was a string of
  escaped JSON in the source (`s\" {\"where\":{\"status\":\"open\"}}"`), a value to look for went into that text
  by `format` - where a quote in what a user typed ends the string - and every answer was parsed by its caller.
  New, beside them: `db-record` `db-record-rev` `db-save` `db-save-if` `db-create` `db-where` `db-first` (a record a
  map), `db-select ( q c n db -- records total )`, and the vocabulary `json.query` - `[: s" open" s" status"
  where$=  2 s" >=" s" priority" where  s" -priority" sorted-by  0 50 page ;] query` - whose map `sql.model` takes
  too (`name-select`, `name-count-of`, `model-select`, `model-count-of`). `json-string! ( a n key n m -- )`, new: a
  text field written. The words that take text are as they were (a body sent on as it came needs no parse);
  examples/queue uses the new ones. Not changed: a query without an index still reads each record as JSON.

- A handler that keeps its work in a plain variable is warned of. A variable is every actor's on the node, and a
  handler gives way after a slice of steps and wherever it waits: what it wrote may be another's by the time it
  reads it - the oldest idiom of Forth a race here, and nothing said so. The checker now notes, for each definition,
  the variables and values it writes (`x !`, `to x`) and reads, through the words it calls and the quotations it
  has; a behaviour's handler that does both to one is warned of as the behaviour ends, and so is a route's word, a
  hook's and a live view's as it is given (`in-handler ( xt -- xt )`, new, for a library that keeps words to run in
  handlers). Not: one only written, only read, counted in (`+!`), or used inside `atomically`. `shared-variable
  name` and `x shared-value name`, new: one every actor is meant to share, never warned of. In the library it found
  http's `Date` of this second, made by whichever connection asked first with nothing keeping the others out (now
  `atomically`); the rest were tests' own records, now said shared. Apps: a warning where a handler does this - an
  error under `strict!` / `CLANKFORTH_STRICT`.

- `http.live`: a page shows what its render says, whatever is in a region. A region written only sometimes, and text
  outside every region, never reached the browser once the page had regions - it was a rule to remember ("render
  every region every time"), and nothing said when it was broken. The page now keeps a SHA-256 of what is round its
  regions' contents (the text outside them, and which regions it has), and sends the whole body when that changed;
  a region's contents alone changing sends the region, as before. A page costs 32 bytes more. `build-at ( -- b n )`,
  new: the string being built - which, and how long so far.

## 0.8.0 - 2026-11-27

Frames are a host's, not the actors'; a node of thousands of quiet actors and sockets costs next to nothing (epoll on
Linux, a completion port on Windows); a faster Forth (the native backend: runs, small definitions written into
their callers, the stack's top and a loop's index in registers). Hosts: rebuild; nothing to change in C -
`forth_round` is new in `forth.h`. A host's scripts, and apps: a script that times things in frames says `USING:
frames ;` or uses the clock, and a handler's `base` and task-variables are its own
([docs/hosts.md](docs/hosts.md)).

Faster where a profile of a request said the time went (the JSON route, a browser's headers: 57,000 -> 68,000
requests a second on one node; text written out escaped, 23 KB of it: HTML 8 times faster, JSON 29 times).

- `format` and `%n` write whole numbers themselves. Each `{}` built a printf format, read it back and ran the C
  library's machinery - three calls a number, twice over (measured, then written): 6% of a request.
- `s-marked ( a n table -- i )`, new: where a string's first byte marked in a table of 256 is. json's strings and
  html's text find the next byte to escape with it; each looked at every byte in Forth, some 100 instructions a
  byte.
- `crlf-lines? ( a n -- flag )`, new: http's check that a request's head has lines ended CR LF and nothing else, in
  one primitive (it was a word run for each line's end).
- The native backend: words written in line that follow one another are a run - the stack's depth kept in a
  register from one to the next, what they need of the stack checked once as the run begins (each read the depth
  from the task, checked it had its items and its room, and wrote the depth back: a dozen instructions round a
  word's two or three). A word of nine operations ran 120 instructions and runs 70. And a call of another
  definition pushes where it goes on in line, not by a call of C. Loops of Forth alone are 11% to 29% faster (a
  word called for each of 8.8 MB of bytes: 108 -> 77 ms; `30 fib`: 15 -> 13 ms; ten million rounds of arithmetic on
  locals: 150 -> 130 ms); a request, a few per cent. Checked against threaded code: 240,000 random definitions run
  three ways, the same.
- The native backend writes a small definition into its callers: one straight through to its end, every word of it
  written in line (a predicate, an arithmetic helper - with its locals). No call, and its words part of the
  caller's run. The return stack is as a call leaves it, so errors name the same callers; a word defined again has
  the callers it was written into translated again. `native-inlined ( xt -- n )`, and `.native` counts them. A
  helper called for each byte: 152 -> 127 instructions a byte (250 before the runs above).
- The native backend keeps the top of the stack in registers: through a run the top two items are in `rsi` and
  `rdi` (a third pushed, the deepest goes to its cell), the stack's depth is counted as the code is written and not
  by the code (no `inc` and `dec` of it a word), the locals frame is read once, and a comparison's flag is made in
  the register it stays in. `x 3 * 7 + 1023 and to y` is four instructions on a register between a read and a write
  of the locals; `swap`, `drop` and `nip` of what is in registers are no instruction. All of it is written back
  where a run ends (a call, a branch, a word's primitive run for its error), so nothing else sees a difference.
  Instructions counted exactly (callgrind), a round of each loop: arithmetic on locals 44 -> 26 (98 before any of
  this), a helper called for each byte 127 -> 87 (250), `i i * +` 39 -> 30 (51), a call of `fib` 50 -> 46 (69).
  By the clock, on a shared machine: the locals loop 130-166 -> 38-49 ms, the helper a byte 76-91 -> 46-52 ms; a JSON
  request as a browser sends it, some 5% (most of a request is C). x86-64 only, as the backend is. Checked four
  ways now - `CLANKFORTH_STUBS_ONLY` sends each word of a run round by its primitive, the registers written back
  and read again at every one (ctest runs three suites so; `tools/native-diff.py`, 104,000 random definitions) -
  which found, before it shipped, a run's stack pointer left wrong after a primitive had run in the middle of it.
- The native backend keeps a `do` loop's index and limit in registers (`r13`, `r14`): `i` is a register, `loop`
  counts one and compares two, and `do`, `?do` and `j` are written in line (they were calls of C). The return
  stack's three cells are still written, so `j`, `leave`, `unloop`, an error's report and a word called find what
  they always did; the registers are read again after anything that may have changed them - a word called (it may
  have a loop of its own), `>r` `r>`, a locals frame, code come to by a jump from where they weren't known - so
  `i` after `>r` is still what was pushed. Callee-saved registers: the C a word calls leaves them, a task's switch
  keeps them, and a word's entry from C saves them (two pushes and two pops more for each call of a word from C;
  a word's code 16 bytes longer). Instructions a round, counted exactly: `i i * +` 30 -> 21, a helper called for
  each byte 87 -> 81, arithmetic on locals 26 -> 23; by the clock the difference is inside this machine's noise.
  Starting the tool translates the library with 3% more instructions. 60,000 random definitions, four ways, the
  same.

A review of the three changes below (rounds, frames, the completion port) found these in them:

- jsondb: a request that failed left its reason (`db-error`) kept by the asking actor for good - a string a failure
  for as long as the actor lived. It was held in a task-variable and kept with the actor; a task's own is a
  handler's now, so nothing named the last one to let it go. It is kept as long as the handler:
  `rescue-handler ( obj -- obj )`, new - out of a `with-scratch`, no further than the handler's own region.
- A script's own message named `tick` (or `frame-end`, `held-tick`) was the frame's kind under another word: not
  kept for a busy actor, as the frame's aren't. It is a kind of its own; the frame's are named apart
  (`0 kind-name` is `frames:tick`).
- A handler or task that began a wait counted in frames where frames might have come - run by `deliver` at a
  program's top, before `serve` - waited for ever under `serve`, unsaid. The first round stops it with the error
  `wait` there gives.
- `http-drain` ran the actors but no longer the tasks: a request in flight that waited on one was cut off when the
  drain's time ran out. It runs rounds, and the last of them after its last wait: what that told of is heard
  before the program goes on.
- Told to stop (SIGTERM, Ctrl-C), a node asleep with nothing to do looked up only when its wait ran out, up to a
  second on - after the main loop had gone, if `shutdown-grace!` gave it less. Whichever loop sees the signal
  wakes the rest (on Windows, the signal's own thread does).
- jsondb: `db-replica`'s wait for its leader's records was held open by anything on the node that could run (a
  handler that yields, now) and never timed out. It goes by its own handler being half way.
- net: a wait that couldn't be set up (no epoll, no completion port) left the vocabulary half made behind its
  error; it is let go first.

Frames are a host's, not the actors'. Hosts: nothing to change in C; a script that times things in frames says
`USING: frames ;` (docs/hosts.md). A server's scripts: `wait` and `await-within` are no longer in sight - use the
clock (`sleep-ms`, `await-within-ms`, `after`).

- The system's own loops - `serve`, a node's - are rounds: what can run, runs (the tasks' turns, the messages
  delivered, the handlers whose waits are over gone on), then the loop waits for what comes. Nothing in them counts
  frames or passes the time. `forth_round(f)` (forth.h) is a round for a host that serves with its own loop; `round
  ( -- ms )` and `rounds ( -- n )` for a script. `yield` there goes on at the next round (it waited for a frame, up
  to 16 ms, and kept the node waking 60 times a second).
- The words that count a host's frames are the `frames` vocabulary: `wait`, `frame`, `tick-tasks`, `tasks-paused!`,
  `actors-frame`, `actors-frames`, `await-within`, `failure-frame`, and the messages `tick`, `frame-end`, `held-tick`.
  A game host drives them as before (`forth_run_tasks`, `forth_actors_frame` each frame). Where nothing counts
  frames, `wait` and `await-within` are errors that say so - not a handler waiting for ever, nor a server quietly
  put back on a 60 Hz loop by one stray `subscribe tick`. A message of a script's own may be called `tick`.
- `deliver` goes on with a handler that yielded (it is the actors' part of a round). `http-drain` and
  `http.live.test` no longer run frames. The example web app's clock slept 60 frames between events: a second, by
  the clock, now.
- `trace-on`, `.recent`, `.failures` and `.actor` say when by the clock (ms since the actors began), not a frame
  number; `failure-ms ( n -- ms )`.

Windows waits as Linux does: for what happened, not on every socket held.

- net (Windows): the wait is a completion port's (`-DCLANKFORTH_IOCP=OFF`: `WSAPoll`, as it was). `WSAPoll` looked
  at every socket at each wake - a walk of thousands of quiet connections to learn that one had bytes. Each
  connection's read is now asked of the port (a read of no bytes, which the system ends when there is something to
  read), and the port tells those that ended. The sockets it can't tell of that way - listeners, those connecting,
  those whose bytes didn't all go - are the few still polled, an event of theirs waking the port. Not measured on
  Windows by its author (no Windows machine): Atlas's Round 16 reproducer says what it gains.
- net: `net-waits ( -- s len )` says how a build waits for its sockets ("epoll", "iocp", "poll"), and the build
  says it as it is configured; the tests check the two agree.
- net: what a handler wrote is sent at the next round's start, and only a socket that didn't take it all is asked
  about (told when it has room). An answer cost a wake to be told its socket could be written to, though it nearly
  always could. `serve`, stopping, delivers what its last wait told of before the program goes on.

A node holding thousands of idle pages (Atlas's Round 16): what an idle node does, and what a busy one does for the
idle. Measured on Linux with 5000 quiet websockets on one node: idle CPU 23.4% -> 0.3% (0.9% with `poll`, as on
Windows); requests a second on another route meanwhile 11,450 -> 59,500 (16,000 with `poll`) - what it serves with
none held.

- The loop (`serve`, a node's) sleeps when there is nothing to run: it woke every 16 ms, whatever there was to do,
  and each wake looked at every actor several times. It waits now for what comes (a socket, a timer, another
  node's message, a job done, a handler's sleep over). What a round and a delivery walk are the actors mid-handler
  and those with mail kept - two sets kept as they change - not every actor; a broadcast of a kind nobody
  subscribes to asks nobody.
- net: a round is for the connections something happened to (a word named them, bytes came, their actor died), not
  every connection six times over; a connection's slot is found without a search; an actor's connections are a list,
  closed as it dies without looking at the rest. The sockets polled are kept from round to round; on Linux the wait
  is `epoll`'s (`-DCLANKFORTH_EPOLL=OFF`: `poll`), so a wake costs what happened whatever the number held. With
  `poll` (Windows) the system still looks at every socket each wake - the rest of a round no longer does.
- An actor's task - 11 KB of stacks, 15 with what the system keeps beside it, and on Windows a fiber's committed
  stack - is its handler's now, lent as one begins and taken back as it ends (64 kept for the next): an idle actor
  is about 1 KB. 5000 websockets held (two actors each): 145 MB -> 21 MB on Linux; 2000 idle actors: 24 MB -> 2 MB.
  So a task's own - `base`, `error-message`, task-variables - is a handler's, new each time, not kept from one of an
  actor's handlers to its next (check: docs/hosts.md).
- sql.watch: the actors a watcher tells may be on other nodes (one watcher for a server's nodes). It asked whether
  each was alive as if it were its own node's - so another node's was dropped at the next round, or taken for a
  local actor with its number; one on another node is now monitored, and taken off every watch as it dies or its
  node ends. A node's db tells such a watcher of its writes (`watcher-address db >>watcher`).
- sql.watch: a round of several requests sends them at once, on as many of the pool's connections as it has - one
  after another they cost a round trip each - and is over when all have answered. sql: `sql-reply-all ( xt db --
  replies )`, `sql-query-all` with each request's whole reply and 0 for one that failed, nothing thrown.
- A node asleep is woken by `stop-node`, and `bye` ends its loop at once (with the loop no longer waking every
  16 ms, they would have waited for it to look up).
- net: timers are a heap - set, cancelled and found due in the same time whether ten or a hundred thousand are set
  (each was a search of all of them, and every round read them all twice). They fire the soonest first, two due
  together in the order set.
- net: `after-together ( ms step -- timer )` - `after`, at the clock's next multiple of `step`: timers so set fire
  together. `http.websocket` pings with it: a node's sockets are pinged a thirty-second of them at a time, so 5000
  held wake it some once a second for pings, not 167 times.

## 0.7.1 - 2026-11-25

C libraries called from Forth; a sweep for bugs; a name two vocabularies have. Hosts: nothing to change - `forth_c`
is new in `forth.h`, for a host that wants it. Hosts and apps: check a bare name that two vocabularies a file uses
both have (below; [docs/hosts.md](docs/hosts.md)).

- Two vocabularies may each define a word of one name: a file defining one named as a used vocabulary's is no longer
  warned (`x hides vocab:x` - an error in strict mode, so a library that gained a word broke a program that had one
  of that name). Its own is the one its bare name means, as before. What is warned of now is ambiguity: a bare name
  that two vocabularies the file uses both have, at each use (`split is ambiguous here: strings:split and
  text:split are both in sight (text:split taken, the later in USING:)`) - whatever their stack effects (it was said
  only when they differed). `vocab:word` says which, and is never warned of. Hosts and apps: check - a file relying
  on "the later in USING: wins" for a bare name is now told at each use.

A sweep for bugs, with the tools: gcc's analyzer, valgrind, the suites under the sanitizers threaded and with every
word called, and with slices of a few steps.

- jsondb: a database asked from the interpreter (the prompt, a repl's line, a word run as the program stops) while
  a handler of its own was half way - a write waiting for its fsync, its slice spent - was served through it: both
  wrote what was pending (each line in the log twice, from two threads at once) and answered the same waiters. It
  is served once that handler is over (`busy? ( id -- flag )`, new in actors, says one is under way).
- Memory a burst of objects took is given back: the objects' table and a region's list of what it made stayed as
  big as the most objects ever alive at once (two million made and freed in one handler: 180 MB held for good; now
  the 4 MB of before). A table past 65,536 slots with under an eighth of them in use is made smaller as a region
  ends, a region's list past 4,096 freed.
- `dir-list` of an empty folder handed `qsort` no address (undefined in C: a sanitizer's build stopped there).
- A job's bytes that couldn't be copied (no memory) named the job after freeing it.
- The two empty files at the repository's top (l1.txt, l2.txt) are gone.
- `bench/http`: the web benchmark as it was measured for 0.7.0 - the routes for ClankForth (any number of nodes),
  Node and Bun, and `run.sh`, which asks with a bare request and with a browser's headers.
- `tests/tsan_stress.fs` calls a C library's function on the worker pool too (`SLOW-FUNCTION:`).

- The `c` vocabulary: a C library loaded and its functions called from Forth - `LIBRARY: zlib libz.so.1`, `zlib
  FUNCTION: crc32 ( crc bytes n -- uint )`. A function's arguments are the cells its stack comment counts (whole
  numbers and addresses, eight at most), its result `int`, `uint`, `cell` or none; `SLOW-FUNCTION:` makes the call
  on a worker thread while the handler waits; `c-library`, `c-symbol`, `c-function`, `z>string`. No floats,
  structures by value, variadic functions or callbacks yet. Unlike the rest of the system a mistake here is a
  crash, not an error: the tool has it, a host gives it with `forth_c(f)` (new in forth.h) to scripts it trusts
  (docs/c.md, docs/hosts.md). Hosts: nothing to change.


## 0.7.0 - 2026-11-25

A server that gives its memory back, and answers a browser's request three times as fast; sql.watch's rounds as one
request. Hosts: rebuild - `forth.h` is as it was ([docs/hosts.md](docs/hosts.md) says what is new around it). Apps:
nothing to change, but one that calls http's `parse-headers` itself (it takes the head's text now: below).

- sql.watch: a round's looks go as one request, a statement and a result set each (`sql-watch-batch`, 100, at
  most a request), not a request each awaited in turn - with many pages open a round ran past its interval and kept
  one of the pool's connections busy throughout (Atlas R15-1: a company page's 11 looks 313 ms one at a time, 28 ms
  as one, from a machine 22 ms from the server). Each watch's parameters are renamed for the request
  (`sql-suffixed`, in sql: `@id` to `@id_w2`). A look that fails fails its request: that request's looks are made
  one at a time, so only the failing one goes without - `sql-watch-retries` counts them. A look after a write
  through the db stays a request of its own. Apps: nothing to change.

A pass on speed, by what a profile of the web server said (callgrind, the machine code's cost given to its words).
`examples`-like routes on one node, `wrk` with 64 kept connections: a request as a browser sends it (eleven headers,
a cookie) 11,000 a second before, 34,700 after; a bare one 31,800, then 42,800. Hosts: nothing to change. Apps:
nothing, but one that calls http's `parse-headers` itself (below).

- http: a header name's bytes are looked up in a table, not worked out (`token-char?` walked fifteen marks for every
  byte: with `clean-head?`, most of a browser's request); a head's and a header value's CR, LF and NUL are found by
  `s-under`, not a loop over every byte; no request is made to find there is nothing more to read (one was, after
  every answer); a request's text not yet read is one shared string, not five new ones. json: a string's bytes are
  written a run at a time.
- `fields>map ( a n max m -- flag )`: a message's header fields (`name: value` lines) read into a map, in C - what
  http's `parse-headers` did in Forth for every request, and after the rest of this pass still a fifth of a
  browser's: 28,400 a second without it, 34,700 with - level with Node's `http` on the same machine (35,500). The
  same answers as before on 6,000 random request heads (status, each header's value). `parse-headers` now takes the head's text after its first line
  (`first-line`, `rest-lines`), not a list of its lines: an app calling it itself passes `a n rest-lines`.
- An object's block comes from, and goes back to, short lists of blocks by size (16 to 256 bytes, 64 kept of each
  at most: a few hundred KB a node), not the allocator each time: most objects are small and live for one handler,
  and `calloc` and `free` for each were a sixth of a request. A browser's request 33,500 a second to 38,500, a bare
  one 42,100 to 48,500 - past Node's `http` on the same machine (32,100 and 44,400). Tried first and left out: the
  object looked up last remembered (it is the next one asked for only 37 times in 100: no gain).
- `s-under ( a n c -- i )`: where a string's first byte under c is, -1 if none.
- `s-find` and `s-split` look for the first byte, then compare (they compared at every byte).
- The native backend writes in line: `@` `!` `c@` `c!` (their checks as the primitives': what is no address, the
  dictionary's last bytes, memory a host lent - the primitive's then), a word's frame of locals made and dropped,
  `within`, `true`, `false`, `0<=`, `0>=`. In a loop each was a call into C: `@` 7 ns to 4, `within` 9 to 4, a call
  of a word with locals 14 to 11. `tools/native-diff.py` runs them the three ways.
- `CLANKFORTH_CODE_MAP=file`: each definition's machine code listed there (where, how long, its name - the form
  `perf` reads), so a profile of a running system names the Forth words its time went to; `tools/word-costs.py` does
  so from callgrind's output (docs/debugging.md). How this pass found what it did.

- http: a kept connection (keep-alive - every browser's) held each request's strings and maps till it closed: 21
  objects a request, a connection's actor growing with every request it answered (64 connections, 600,000 requests:
  5 MB to 400 MB, and the objects' table with it - never given back). The request itself is still the actor's (its
  last words see it); what it holds is its scratch region's, freed as the request is answered. Hosts and apps:
  nothing to change.

- A server gives memory back: what handlers freed stayed with C's allocator, so a process hit hard stayed as large
  as its busiest moment (examples/web-app.fs after 30,000 requests, 3,000 at once, on Linux: 51 MB held with 6 MB
  in use; now 21 MB once idle). `serve` and the nodes' loops trim the allocator's free memory when they have nothing
  to run - after 4,096 objects freed, at most every 2 s (`malloc_trim` with glibc, `HeapCompact` on Windows). In
  `system`: `trim-memory ( -- )` does it at once, `process-bytes ( -- n )` is what the process holds as the system
  counts it, `memory-trims ( -- n )` the times this node has trimmed (docs/debugging.md). Hosts: nothing to change -
  a host's own loop is never trimmed for it (docs/hosts.md).

## 0.6.8 - 2026-11-25

- `ms await-within-ms kind ( -- args true | false )`: an await given up on after so many of the clock's
  milliseconds - a server's timeout, where `await-within`'s frames (16 ms each in `serve`, a game's own elsewhere)
  are a game's. The libraries' waits are the clock's now: a live page's first render, its socket's check
  (`live-check-ms`, 4 s), a jsondb request (the time left till `db-timeout-ms`). Hosts and apps: nothing to change.

## 0.6.7 - 2026-11-25

A review of 0.6.4-0.6.6. Hosts and apps: nothing to change.

- The stack checker sees a task-variable's word again (0.6.5 ran it in C, and the checker took it for a word of no
  known effect: a definition using one went unchecked) - an address, as a variable's. `see` names it.
- `.handler-times`: an actor spawned into a slot one killed mid-handler held starts with none of its time.
- CLAUDE.md: the language, actors and practice in brief, for an assistant; test_system's clock test allows for
  Windows' 16 ms clock.

## 0.6.6 - 2026-11-25

- `http.live` (Atlas's R15-1): a link followed off a live page no longer lands back on it. Its socket closes as the
  page is left; live.js took that for a lost connection and reloaded - the old URL, cancelling the navigation when
  the new page was slow to come. A page being left (beforeunload, pagehide, a redirect) isn't reloaded.
- Looking into a running system: `.handler-times` - each handler that has run (behaviour, message): how often, its
  time on the node all told, on average, at most - the most first; `handler-times-reset`. `timed ( xt -- )`: a
  word's time, and the objects it left alive. Hosts and apps: nothing to change.

## 0.6.5 - 2026-11-25

A performance and memory sweep - simple wins, measured. Hosts and apps: nothing to change.

- `json>` 3x faster (a 50 KB document: 9.1 ms, now 3.1): its strings, blanks and digits read a run at a time
  (`scan-plain`, `skip-blanks`, `scan-digits`, C), and -
- `constant`, `value` and `task-variable` run in C: their `does>` code (`@`, `@ (task-var)`) recognised as it is
  made, so machine code calls C at once instead of a trip through the inner interpreter at each use.
- A connection's buffers begin at 4 KB and double as they need (were 64 KB), and are let go once empty: an idle
  keep-alive connection 18 KB, was 35 KB.
- Measured and left: an actor that has run a handler about 12 KB (its stacks); HTTP about 50,000 requests a second
  on one node, the load generator the limit.

## 0.6.4 - 2026-11-24

- `http.live` (Atlas's R14-1): a focused field the page fills from what was typed - a search box redrawn as its
  region comes back - keeps what is in it and its cursor. live.js remembers what each field sent; a value drawn that
  is one of those (an echo, a step behind) or what is in the field now leaves it alone. One the client never sent -
  the app clearing it, setting it - still wins. (0.6.3 kept a field only if drawn as before: an echoing field lost
  its cursor, and letters typed faster than the answers came.) Hosts and apps: nothing to change.

## 0.6.3 - 2026-11-24

A review of the web libraries. Hosts and apps: nothing to change - but an app on 0.6.2 or before was leaking (below).

- **`json>` leaked**: it rescued the tree it read out of its scratch region at the root and again at each level -
  each going a region further out - so in a handler what was three levels down (two in a plain actor's) was never
  freed, the actor's death included: a signed-in user's every request (the session's record), a JSON body, a live
  page's events and payloads. It rescues the root, once. (Atlas's suspected leak.)
- **A live page leaked each message its browser sent** (the socket's string, the page's to free): let go.
- `json`: floats written with every digit they need (`f>exact`: 1700000000.123, not %g's 1.7e+09); a whole number
  of 19 digits read as one if it fits a cell; a string not UTF-8 written with U+FFFD (`utf8-clean`) - what comes out
  is JSON a browser takes. A template's hole of a float writes it so too.
- `html.templates`: every hole before a URL value's first literal byte checked as a URL (one in `{#else}`, or after
  a hole that gave nothing, got past: `javascript:`).
- `http.live`: live.js keeps what was typed in the focused field only if the server drew it as before - a field
  the server changed (cleared after a submit) keeps the server's. docs/live.md: render every region every time.
- `http.sessions`: a session written sends its cookie again (its time moved on, in the browser too - it could end
  there while still in use); a session signed out by one request isn't brought back by another's write.
- `http.websocket`: a client's close answered as RFC 6455 says (1002 for codes no peer sends or one byte, 1007 for
  a reason not UTF-8); text not UTF-8 sent with U+FFFD (a browser fails the socket for one bad byte).
- `http.oidc`: the provider's discovery and keys kept per config (two sites, two providers, on one node); a path
  to come back to may hold `: @ ! $ ' ( ) *` (`?at=10:00` no longer lost).
- `http.limits`: `rate-ok?` atomically (two handlers' counts interleaved let a burst of tries through).
- `http`: a 304 answered with no Content-Type nor Content-Length (RFC 9110). `http.client`: a Content-Length of
  decimal digits only.

## 0.6.2 - 2026-11-24

Hosts and apps: nothing to change; words added (`actors-runnable?`, compression's `crc32-more`).

- **A replica's copy, at full speed** (Atlas's R13-1): `db-replica` waited 10 ms between each slice of reading its
  leader's records - about 0.5 MB/s whatever the machine, and a store of some megabytes ran past its 10 s timeout
  ("its leader sent no records"). It delivers at once while the replica can go on (5.5 MB: 0.46 s), its timeout
  counted from the last slice. `actors-runnable? ( -- flag )` for a program's own loop.
- A leader serving a big store's copy: its lines made in slices (walked with `each`, not `map-each`, which C runs and
  no slice ends in - 3 MB of records, threaded, ran past the 20 million steps a stretch may), and their CRCs in C:
  `checksums.crc32` is compression's new `crc32-more` (gzip's own).
- `checksums.sha1` is crypto's SHA-1 (C) - no state of the node's, no `atomically` needed; the same digests.
- CI: a ThreadSanitizer job - `tests/tsan_stress.fs` runs the worker pool, nodes' messages, placement and the load
  table hard, threaded (docs/forth.md, Tests).
- README: the concurrency story as it is since 0.6 - slices, the worker pool, placement.

## 0.6.1 - 2026-11-24

Hosts: rebuild (a new kernel kind, actor-slow). Apps: nothing to change; words added.

From holt's notes (R10):
- `http.live`: `in-live-page? ( -- flag )` - the running actor is a page; false, not an error, from an actor of
  another state (it read a page's field first). `actors`: `actor-type ( id -- type )`, `kind-name ( kind -- addr len )`.
- `supervisor`: `on-actor-failed ( xt -- )` - each failure told to xt too (an app's log) without copying the
  restart policy.
- A handler that held its node (`slow:`) is told to the errors actor, `actor-slow ( id kind ms -- )` - the
  supervisor logs a JSON line, an app's own errors actor its own; stdout's line only with none. Hosts: a new kernel
  kind - rebuild.

## 0.6.0 - 2026-11-24

A minor release: Erlang's concurrency for actors - handlers sliced and taking turns, what blocks done off the node,
actors placed on the least busy node. Hosts rebuild (actors.h's kernel kinds moved by one) and opt in to slices
(`forth_set_slice`); apps check that no handler keeps its work in a plain `variable` across its words (docs/actors.md,
What a handler may keep where) - `task-variable` or `atomically` instead.

- Review fixes: a job only from the actor's own handler task (a plain task run while an actor is entered used a job
  freed under it); threaded, a job's primitive called through `execute` works where it is (it ran again as
  `execute`); `sleep-ms` a timed wait, not a worker held (sleepers held up every file read); a handler's `yield`
  waits a frame again (it spun the node); a `task-variable` defined again keeps its number (reloads used them up);
  jobs and sleeps only where handlers are sliced (a game's frame loop unchanged); the load table read under its lock.
- **Placement**: `spawn-on ( behaviour type addr len node -- addr )` - an actor made on another node (its behaviour
  and state type found there by name), and `spawn-anywhere` - on the least busy node, or here. `node-load`,
  `least-busy-node`: each node's handlers' share of its time, worked out as its loop runs. Actors.h: the kernel kind
  `placed`.

- **Work that blocks, off the node** (`src/jobs.c`): in a handler, `read-file`, `read-bytes`, `write-file`,
  `append-file`, `write-bytes`, `file-write`, `file-sync`, `dir-sync`, `shell`, `shell-output`, `sleep-ms` and
  PBKDF2 run on a pool of worker threads while the handler waits (as on an await) and the node's other actors go on -
  a jsondb fsync, a log's write, a password's hash no longer hold up a node. The same words; at the prompt and in
  plain tasks they work where they are, as before. A test that drives actors with `deliver` alone gives the workers
  time (a `1 sleep-ms` a round).

Preemption: an actor's handler runs a slice of steps, then another's - Erlang's fairness - and what it works on is
its own, so another may run between any two of its words.

- **Slices**: `forth_set_slice(f, steps)` / `slice-steps!` - a handler gives way when its steps are up and goes on in
  a later turn. The `clankforth` tool slices at `FORTH_SLICE_STEPS` (20000); off in a host that doesn't ask. A long
  handler no longer holds its node (a fast request answered in 0.5 ms while one computes, was 48 ms) nor is stopped
  at 20 million steps; about 1.5% slower alone. No slice ends in code C runs (`atomically`, `map-each`'s ...).
- `serve` and a node's loop: a frame every 16 ms; between, what came delivered and the handlers that gave way going
  on - no sleep while one can. `forth_actors_go_on`, `forth_actors_runnable` (actors.h) for a host's own loop.
  `deliver` gives each handler that gave way a slice more first. `slow:` says a turn that held its node in a stretch
  that can't give way.

- `task-variable name`: a variable each task (each actor's handlers) has its own cell of. `[: ... ;] atomically`:
  code with no other task between its words (no wait inside), for what the node's actors share. The checker follows
  both.
- Each task's own, no longer the node's: `base` (an actor's `hex` changes no one else's numbers), `error-message`
  (another's error since a `catch` isn't its), `n>str`'s digits and `$clear $+ $@`'s string.
- The libraries' state per task: `json`'s parser, `http.websocket`'s frame reader, `sql.tds`'s reply reader,
  `sql.model`'s query being built, `sql`'s `sql-also`, `http.client`'s URL, `http.live`'s render capture;
  atomically: `checksums.sha1`, `sql.tds`'s decimals, `html.templates`' compiling, `jsondb`'s request tags,
  `http.ops`' slowest, `http.oidc`'s keys and `azure.identity`'s tokens read (a copy: another may free the kept one).
- `jsondb`'s `db-error` is the asking handler's own (another's failure since isn't it). A test reading it at the
  prompt after a handler's request reads it in the handler instead.

## 0.5.10 - 2026-11-24

A security sweep: the runtime's own surface (the repl, machine code's memory, crypto) and what the libraries read
from others (a SQL server's replies, an HTTP server's, a browser's sockets and uploads, templates).

- **The repl and web pages**: a page open in the machine's browser could POST to the repl's port (`text/plain`
  needs no preflight) and its body ran, line by line, as Forth. A session sending a line of HTTP (`... HTTP/1.1`, a
  `Host:` header) is ended before that line runs. docs/debugging.md says what the repl's lack of a password means.
- **Machine code W^X**: the native backend's memory is never writable and runnable at once - run and read only,
  made writable for the moment a word (or reload's jump) is written. A system refusing that leaves the word
  threaded.
- **What a script can do** (docs/hosts.md): a script has the whole power of its program - leaving out `system`
  takes away words, not that; scripts from strangers (a game's mods) need a process of their own.
- `html.templates`: a hole's place read as a browser reads the HTML. A URL attribute's hole is checked however it
  is written (`href = "{u}"`, `href=" {u}"`, `data=`, `cite=` ...); a hole escaping can't make safe - an unquoted
  value, a tag, `on...=`, `style=`, `srcdoc=`, inside `<script>` or `<style>` - is refused as the template compiles.
  A template with one of those no longer compiles: quote the value, or give a script its data in a `data-` attribute.
- `http.websocket`: a handshake whose `Origin` is another site's refused (403) - a page elsewhere opened sockets
  with the user's cookies. `ws-allow-origin ( a n -- )` allows one. A site whose sockets other sites' pages open
  adds `ws-allow-origin`. A socket closing itself in a message's last frame (bad UTF-8) no longer fails after.
- `http.client`: a URL with a space, control byte or DEL refused (a CR LF in one wrote headers, or a second
  request, of its own); a method of letters only; the caller's headers with a CR or LF not ending a line refused.
  At most 16 informational (1xx) answers before the answer.
- `sql.tds`: a value shorter than its type (a guid of 1 byte) refused - it was read past the reply; a time's scale
  past 7 refused; a row of no columns refused; a parameter's name letters, digits and `_` only. `sql`: a server
  that routes again, once routed, refused.
- `http.files`: a hidden file or folder (`.git/`, `.env`) not served; `.well-known/` is.
- `http.uploads`: a body with one byte before its first delimiter no longer read a byte before the body.
- `azure.identity`: tokens kept per identity (`identity-client-id`), not one for all; the token given a copy (a
  refresh no longer frees what a caller holds).
- **A return stack of its own size**: `RSTACK_CELLS` (1024; the data stack's `STACK_CELLS` stays 256) - JSON 32
  deep is read, copied, written (`>json` ran out at 10, `json-copy` at 13) and stored, threaded or machine code.
  `json-depth-max` 32 (was 128, never reached: the return stack, and objects inside objects past 32, ran out
  first). A task is 6 KB bigger. Hosts: `forth.h`'s `Task` is bigger - rebuild against it; nothing else changes.
- `crypto`: `rsa-sha256-verify` refuses a signature not less than the modulus (it did, by the arithmetic - now said).

## 0.5.9 - 2026-11-24

Hosts and apps: nothing to change (`forth.h` unchanged); words added.

- json: `json-text`, `json-int`, `json-flag` - a field read with a default, no flag to test (what an app reads of a
  row or a form most).
- http.live: `state-map:` and `state-list:` - typed page state for a row and a list (0 / an empty list till set),
  each `name!` keeping a copy of what it is given (no `json-copy` before it). `http.live.test`: a view tested without
  a browser - `live-open`, `live-do`, `live-look`, `live-region`, `live-body`, `tested-state`, `live-redirected`.
- actors: a handler's turn that holds its node past 200 ms is said (`slow: x's 'on msg' held its node n ms`);
  `slow-handler-ms!` sets when (0 never).
## 0.5.8 - 2026-11-23

Hosts and apps: nothing to change (`forth.h` unchanged).

- R8-1: `/live.js` under its hash (`/live.js?v=<crc32>`, the page's script tag) - kept a year, immutable; a new build's
  script is a new URL, so no browser runs an old one. Without it (or an old one): `no-cache`, an ETag, a 304.
- R8-2: the sql pool sent to a connection gone before its `sql-gone` came (`send: no actor` in `on sql-done-with`)
  - the pool failed, and its waiters with it. A gone connection is forgotten there now (and an idle one before it is
  lent, a waiter gone before it is told).
- R7-2: sql (and http.client) found their TLS words by name in the caller's search order - a strict-TLS connection
  failed from code without `USING: net`. By their qualified names now (`net:tls-connect-as`).
## 0.5.7 - 2026-11-23

Hosts: nothing (`forth.h` unchanged). Apps: nothing to change - strict mode is opt-in (`CLANKFORTH_STRICT=1`).

- An unknown word says the vocabularies it is in (loaded, or the library's not loaded yet): `unknown word sql-query
  (in vocabulary sql: add it to USING:)` - one fix, not a round each.
- Strict mode: `CLANKFORTH_STRICT=1` or `true strict!` - every warning an error (a stack comment the code doesn't fit
  stops the load); `strict?`. The library loads clean under it.
- live.js (R7-1): a region drawn again keeps the focused field found by its id, else its name, else its place (only
  fields with an id kept focus before). CI checks the served script parses (node --check).
- json: `json-copy ( v -- v' )` - a deep copy (bytes stay bytes), for what `>json json>` was used for; sql uses it.
## 0.5.6 - 2026-11-23

Hosts: nothing (`forth.h` unchanged). Apps: an unsafe URL in `href=` / `src=` / a template's URL hole is written `#`.

- html: `href= src= action= formaction=` check their URL (`url-attr=`, `safe-url?`): `javascript:`, `data:`,
  `vbscript:` (however spaced or cased) written `#`; the site's own, http(s), mailto, tel as they are. A template's
  hole that begins a URL attribute's value is checked the same.
- http.oidc: Entra's `common` / `organizations` - the provider's issuer with `{tenantid}` in it, the token's `tid`
  put there before it is checked (every sign-in failed "another issuer" before); the user's `tenant` kept. A token
  the callback can't take is answered 400, saying why (a 500 before).
- Small devices: docs/small-devices.md (a 64-bit Raspberry Pi: building, a smaller and lighter build, idle CPU,
  hardware through a host's words); CI runs the suite on ARM64, and a small board's build (no checker, MinSizeRel, a
  4 MB dictionary). `CLANKFORTH_DICTIONARY_MB` sets the tool's dictionary (16 MB at first; a node it starts has as
  much). A 32-bit build is refused as it is configured (and by a static assertion): actors' addresses need 64-bit
  cells.

## 0.5.5 - 2026-11-23

Hosts: nothing (`forth.h` unchanged). Apps: a binary column reads as a bytes object (R6-1); SQL with a `USE` statement is refused.

- R6-1: binary through `sql` as bytes. A bytes object as a parameter goes as varbinary (varbinary(8000), longer in
  PLP pieces as varbinary(max)) - a file into a varbinary column without base64 (~2.7 times its size on the wire
  before); a binary column reads back as a bytes object, not `0x` hex text (half the memory) - `>json` writes it as
  the `"0x..."` it was. Parameters are copied for their request deeply (not by their JSON), so bytes stay bytes.
  **An app reading a binary column's value as a string adapts**: it is a bytes object now (`b-data`).
- R6-2: a use of a word with another of its name in sight, of a different stack effect - a program's `build` hiding
  the core's in a vocabulary using both - is warned of where it is used, naming both (`write vocabulary:word for the
  one meant`), not only where the hiding one was defined.
- A data sweep (jsondb, sql, sql.model, sql.watch, azure.identity), each with a test:
  - sql's lock: `USE prod; ...; USE staging` in one batch ran its middle in prod - only the last change was looked
    at. A `USE` statement is refused before it is sent now, and a reply that changed the database at all is dropped.
  - sql's pool: a connection whose handler failed lived on, never back in the pool (a hang) - it goes now; an asker
    gone mid-query left its connection lent - it comes back of itself; `sql-query-all` with a connection dying sent
    to it and lost the others; a waiter was told another connection's error; the count could go down twice; a
    connection lent again kept its borrower's session (SET, temp tables, session context) - reset now
    (RESETCONNECTION); a reply it can't read failed after sql-timeout-ms - at once, saying why.
  - sql.model: a delete without a version checked the key only - the old values now; a text longer than its column
    was cut and "saved" - refused; 2.5 compared with an int column went as 2; `{">": null}` matched the null rows -
    an error; `limit 0` sent `FETCH NEXT 0` (no SQL); a form's whole number took `$10` and 300 for a tinyint, and
    threw on one too large - a sign and digits in the type's range now; its text length counted characters - UTF-16
    units for an nvarchar, bytes for a varchar; an inserted row's key in another case gave null.
  - azure.identity: a token's refresh that failed left a freed token kept - every call after failed.
  - jsondb: a record deleted and made again began at revision 1, so a stale put-if was taken (a lost update); an
    index found 1 but not 1.0 where a scan found both; booleans sorted last (a comment ate their checks); a negative
    offset gave the wrong records; a unique index clashed on null; `sweep-sessions` could delete a session refreshed meanwhile - deleted at the revision read now.
## 0.5.4 - 2026-11-23

Hosts: nothing (`forth.h` unchanged). Apps: `permanent`; CORS, cookies, sessions and live.js behave as their docs say.

- Fixed (R5-1): `state-flag:` (and anything putting json's true, false or null in an actor's keeping) handed the
  shared constant to the actor, freed when it went - "not a tuple" everywhere after. `permanent ( obj -- obj )`: an
  object no region, rescue or message moves and `dispose` refuses; json's three constants are.
- A web sweep (http, the client, files, uploads, SSE, live, WebSockets, sessions, auth), each with a test:
  - a guard went round by %-escapes: hooks matched the path still encoded (`/static/%73ub`, `/admin%2Fx`) - now
    decoded, as the routes see it;
  - an answer given, then the handler failed: dropped with the connection - sent now; a client that shuts its
    sending side after its request (`nc -N`) got nothing - answered now (net.c: a clean end of input still sent to);
  - a header set in another case (`content-encoding`, `content-type`) gzipped again or doubled; `gzip;q=0.8` taken
    for a refusal; a 204 sent a length and a type; HTTP/1.0 kept alive didn't say so;
  - SSE data split on LF only: a CR in it began a field of its own (`event:` injected); the client sent a URL's
    `#fragment`; a multipart filename with a `;` inside its quotes was cut;
  - live: `live-redirect` let `/\host` and control characters through (another site); a push before the socket
    joined waited for the next event; live.js reloaded once a second for ever when its socket was refused (three
    tries now); a form field named `constructor` and the like mis-read; a WebSocket frame larger than the HTTP input
    cap hung (the cap is the message's now);
  - sessions: one refreshed in the database kept the cookie's first Max-Age (the browser dropped it) - the cookie set
    again; `sweep-sessions` outside a scratch region leaked what it read; CORS with `"*"` and a named origin doubled
    `Access-Control-Allow-Origin` and lost credentials on the preflight - one hook per router now, `Vary: Origin`
    always; several `Cookie` headers lost cookies; `require-role` over `/auth` redirected sign-in to itself; the way
    to sign in dropped the page's query; a JWT without a `kid` checked against the first of several keys - refused.

## 0.5.3 - 2026-11-23

Hosts: `forth.h` unchanged; a host defining word that leaves cells on the stack until `;` checks it (docs/hosts.md).

- A bug sweep (the native backend fuzzed against threaded code; objects.c, actors.c and forth.c reviewed), each with a
  test:
  - objects: `subseq-index-from` from past the end read out of bounds (a crash); a map's key rescued
    (`rescue`, `rescue-actor`) or sent was freed with its rescuer, the map then holding a dead key; an object carried
    by two messages was freed (or moved) with the first's; `(like-done)` given what isn't an object crashed.
  - actors: `await` didn't take a message of its kind already kept (it came while the handler ran) - it waited for
    ever; a monitor stayed on the watched actor's list after its watcher died, so the id given again was told of a
    stranger's death; a field word compiled before its state was defined smaller wrote past it; `end-behaviour`
    took any number as a handler (a crash as it ran). An actor of no node no longer joins the nodes' table as the
    actors reset.
  - core: deferred words set to each other recursed in C (a hang, or the C stack) - an error now; `;]` trusted the
    stack it compiled with (`[: [ 99 ] ;]` crashed, a swap there wrote anywhere) - checked; a negative `allot` could
    give back the primitives and the prelude - no further than them now; `;` took a definition with an `if` or a
    `[:` not ended (it ran to a null address) - an error. A host whose own defining words leave cells on the data
    stack until `;` gets that error there: docs/hosts.md.
- Fixed: a do loop ended early as `index - limit` wrapped from the largest number to the smallest (`0 MAX do`,
  `+loop` by 2^62) - the sign changed without crossing limit-1 to limit. `loop_step` adds the standard's test
  (`(d ^ d') & (d ^ n)`); the native `(loop)` checks `index + 1 = limit` (three instructions where it had eight).
- `tools/native-diff.py`: the native backend against threaded code - random definitions of the words it writes in
  line, run three ways, compared. In CI.
## 0.5.2 - 2026-11-23

Hosts and apps: nothing - words added.

- `crypto`: `sha1`, `hmac-sha1`, `pbkdf2-sha1` (C, by FIPS 180's, RFC 2202's and RFC 6070's vectors) - for another
  system's hashes, not new secrets; SHA-256's code and SHA-1's share their blocks, HMAC and PBKDF2.
  `crypto.passwords`: `aspnet-v2-ok? ( password n hash n -- flag )` checks an ASP.NET Identity 2 ("V2") hash.
## 0.5.1 - 2026-11-23

Hosts: nothing. An app: a live form now sends `"off"` for a checkbox not ticked (it sent nothing).

- Fixed (0.5.0): a live page's socket that landed on another node than its page was refused after a 5 s wait - the
  page's `live-check` was sent the asker's id, not its address, so its answer went to another actor on the page's
  node. A test with the page on one node and its socket upgraded by another's. `sql.watch` registered a watching
  actor by its id too (a page and its watcher on two nodes: its changes never came): its address now.
- `model-form` after a real app's forms (each a workaround it had): text trimmed; an empty text field NULL (`not-null`
  after a column: ""); dates (date, datetime, datetime2 ...) checked and compared as the moment they say, not as
  text; an empty field over NULL, and "off" over a NULL bit, nothing changed - a form saved unchanged writes nothing.
  `http.live`'s forms send `"off"` for a checkbox not ticked. `state-int:`, `state-text:`, `state-flag:`: page state
  that reads 0, "", false till set (a `state-field:`'s json-null is true to `if`). `calendar`'s `iso-date>` reads a
  time without seconds (`2026-11-23T10:00`, a form's datetime-local).
- Docs: the README rewritten for what ClankForth is now (actors, the web stack, data, sign-in); docs/hosts.md's
  sections under the versions they shipped in, and one for 0.5.0's net limits; `managed-identity-token`,
  `live-mount-ms`, `actor-bytes` documented; http.md's parts table with `http.oidc` and `http.ops`, its stale "no
  compression" gone.

## 0.5.0 - 2026-11-23

A minor release: apps adapt where they read a CSRF token's length (86 now, masked) or build `/live?p=` URLs
themselves (`&s=<secret>`); a site of several nodes signing in by OIDC sets `oidc-key`. Hosts: nothing (`forth.h`'s
API unchanged).

- **A fuzzer for what a server reads** (`tests/fuzz_http.c`): requests (chunked, parameters, cookies, multipart),
  JSON, percent-decoding, gzip and DEFLATE, JWTs - seeds in `tests/fuzz-http/`, run over in CI's fuzz job.
- **A security review of the web stack, and its fixes**:
  - `before-under` hooks match the path as the routes see it: `//admin/x` went round `/admin`'s guard.
  - Request smuggling: a header name must be a token, `Content-Length` decimal digits, CR and LF only as CR LF, no
    NUL; at most `http-header-lines-max` (100) header lines; a chunked body's size lines and trailer bounded.
  - `header!` refuses CR, LF and NUL (header injection); `http.oidc`'s `next` is a strict path (no `\`, no `//`).
  - Memory: `net-input-max!`, `net-output-max!` (64 MiB each at first; http sets a request's worth); answers wait
    while `http-pending-max` (1 MiB) waits to go; `http-connections-max` (10000) a node, more answered 503.
  - `net-close` lingers: sending shut, what still comes read and let go (2 s at most), so the answer isn't lost to
    a reset (a 413, a 503 before the request was read).
  - `http.live`: `/live?p=<page>&s=<secret>` - the page asked (`live-check`) before the upgrade, so a socket can't be
    bound to an actor that isn't the page; the join secret compared with `same-bytes?`; `live-redirect` takes a path
    or an http(s) URL only; route parameters win over the query's; the page's GET `Cache-Control: no-store`.
  - `http.oidc`: the sign-in under way is a signed cookie (`oidc_flow`), not a session - `/auth/login` writes
    nothing; `oidc-key ( a n cfg -- cfg )` for a site of several nodes. The provider's keys fetched before the old
    are let go. `/auth/` exempt from `require-signed-in` only for its three routes.
  - `http.sessions`: CSRF tokens masked per response (BREACH); `log-in` forgets the token from before.
  - `http.websocket`: pinged every `ws-ping-ms` (30 s), closed (1001) if nothing came since the last ping.
  - `crypto.jwt`: a token without `exp` refused. `http.ops`: a client's `X-Request-Id` taken only if 1-64 of
    `[A-Za-z0-9._-]`.
  - A host or app reading `/live?p=` itself, or a CSRF token's length (now 86, masked), adapts.
- **SQL logins with Entra ID**: `sql-token ( xt config -- config )` - TDS's FEDAUTH login (an access token in
  LOGIN7's FeatureExt, FEDAUTHREQUIRED in PRELOGIN). `azure.identity`: `managed-identity-token`,
  `managed-identity-sql-token` - from a VM's metadata endpoint or App Service's IDENTITY_ENDPOINT, kept till five
  minutes before they expire. `sql.tds`: `prelogin-with`, `prelogin-option`, `prelogin-fedauth`; `login-info`
  takes a token and the server's echo.
- **Model-driven forms** (`sql.model`): `model-form ( form row m -- changes errors )` - a form's text read by each
  column's SQL type, checked (whole numbers, decimals' precision and scale, bits, text's length, `required`), only
  what changed kept; `validate:` (a model's own rules, `field-error`); `on-insert:` / `on-update:` / `on-delete:`
  hooks after a write (an audit row, in the same transaction). Live views: `state-field:` - declared page state
  (`name@`, `name!`).
- **Signing in with Entra ID** (`http.oidc`): OpenID Connect's code flow with PKCE - `oidc-routes` (/auth/login,
  /auth/callback, /auth/logout), the ID token checked, the user and their app roles in the session;
  `require-signed-in`, `require-role`, `has-role?`. Live views: `guard:` - every event checked first (an event is an
  endpoint). `crypto`: `rsa-sha256-verify`, `rsa-sha256-sign` (RS256, 512-4096 bits; checked against OpenSSL).
  `crypto.jwt`: `jwt-verify`, `jwt-check`, `jwt-sign`, `jwks-of`.
- **Supervision by default**: `supervisor` - an errors actor for the node (`supervise`): a handler's failure a JSON
  line on stdout, its actor told `start-over` and living on; one failing too often killed, unless `essential`.
  `http-listen`, `sql-pool` and `sql-watcher` start it (and mark their actors essential). An http connection whose
  handler failed answers 500 and goes, as before. Kernel: `errors-actor`, `actor-bytes` (an actor's objects'
  bytes; `.actors` shows them).
- **Operating a server**: `http.ops` - `/health`, `/ready` (`ready-check`), `/metrics` (`metric`), request ids and
  a JSON line per request (`request-log`). `logging`: `log-json`, `log-event` (JSON lines to stdout). A
  `Dockerfile` (Debian, the tool, OpenSSL), built and run in CI.
## 0.4.2 - 2026-11-23

- Windows: a listener's backlog asked for in full (`SOMAXCONN_HINT(65535)`; `SOMAXCONN` there means some 200) - one
  node with 200 clients at once refused some. `compression`: what a call works in sized to its input (a short
  WebSocket message's a few KB, not the 400 KB a page's takes) - the heap kept it as each open page's memory.
- **Compression**: `compression` (built in, C, no library) - `gzip` / `gunzip`, `deflate` / `inflate`,
  `deflate-sync`. HTTP answers of `http-gzip-min` bytes or more (text, JSON, JavaScript, XML, SVG) gzipped to a
  client that takes them; WebSocket messages compressed (permessage-deflate) with a client that offers it - a
  live view's regions an eighth of their size on the wire. A live page keeps a SHA-256 of each region's last HTML,
  not the HTML (a big page's memory most of it).
- `net`: **one port, several nodes, on Windows too** - where the system can't spread connections (no
  `SO_REUSEPORT`), the node that bound the port hands them round the nodes listening on it, in turn. A listener's
  backlog is the system's most (`SOMAXCONN`, was 128: a burst of 200 clients was refused in part). On Windows a
  port is the process's alone (`SO_EXCLUSIVEADDRUSE`: a second server is refused, not answered beside the first).
  `cores ( -- n )` (actors): the machine's cores - `examples/work-queue.fs` starts a node a core unless told.
- `sql`, TLS first (Azure): **a request past one TDS packet closed the connection** - its packets went in one TLS
  record, and SQL Server reads a TDS packet a record; `tls-record-max! ( n conn -- )` (net) caps a connection's
  records, sql sets it to the packet size. **`map-each` refused a map whose entries had all been taken away**
  (taken for one changed as it was walked): a pool whose free connections had all closed died at its next timer.
  A pool's timer mistakes are said, not its end.
- `sql-query-all` / `sql-also`: several queries out at once on the pool's connections, their rows awaited
  together. `quiet-message` (actors): a kind dropped without a word where unhandled - `sql-answer`, late after its
  asker stopped waiting. A pool passes over an asker that died while it waited (the connection not lost). A live
  event that changes nothing is answered (`{"r":[]}`).
- `sql`: **a caller's parameters were freed with its request** - the map and the values in it went with the
  message to the connection, freed after; a copy goes now. **A connection could be lent with a transaction
  open** (a rollback that failed, a BEGIN of the caller's): a connection given back is rolled back first, or
  closed if that fails.
- `sql`: a connection free for `sql-idle-ms` (60 s) is closed - a serverless database pauses only with no session
  open. An empty list parameter is `SELECT NULL WHERE 1 = 0` (NOT IN finds every row); names in comments, brackets
  and double quotes left; more than 2100 parameters said, and a request that can't be made answered (its connection
  kept). Logins refused for now too many times: everyone waiting told.
- `sql`, for Azure serverless: logins refused for now (40613 - a paused database resuming - and the like) tried
  again after a doubling wait (`sql-retry-ms`, `sql-retry-max-ms`, `sql-retries`); `sql-connect-ms` 60 s. A list
  parameter is several (`IN (@ids)`). `sql.watch`: `sql-watch-where` / `model-watch-where` - only the rows a WHERE
  finds; a watch nobody watches dropped (a database no one looks at may pause). A failed connection no longer
  tells its pool twice (its count went wrong, a waiting asker told of the second).
- **SQL Server** (`sql`, docs/sql.md): Azure SQL Database, Managed Instance and SQL Server 2022 from actors, in
  Forth over `net` - TDS 8.0 (TLS first, the certificate checked), Azure's redirects followed. `sql-pool`,
  `sql-query` / `sql-one` / `sql-exec` / `sql-reply` with parameters (sp_executesql; `sql-reply-typed` declares
  them), `sql-transaction`. Locked to its database: the login fails without it, the server must say it, a session
  whose database changes is closed; `sql-forbid` refuses SQL naming a database; `sql-dry-run` rolls every request
  back. `sql.model`: a table's words from its declaration (get, find and count in jsondb's query shape, insert,
  update and delete checked by a rowversion or the old values). `sql.describe`: a table as a model, the databases
  a login may open. `sql.watch`: tables watched, `db-changed` to an actor (live views). `sql.tds`: the protocol.
  `tools/sql-check.fs`: a first look that writes nothing and refuses anything but a staging database.
- `net`: `tls-connect-as` - the certificate checked against a name of its own, ALPN offered; `net-why` - why an
  error ended a connection (refused, a TLS handshake's failure and its reason).
## 0.4.1 - 2026-11-22

- A code review's fixes. `" text"` in a definition gives a new string each run: one compiled once and shared could be
  moved into a region (`state!`, `rescue`) or freed (`json-free`) and its word then read freed memory. `html`: no
  `<u` (its `u>` hid the core's). `http.live`: `timer:` (a view's timers were taken for its join's, the page killed
  or the tick lost); live.js waits for the server by `/live.js` (a HEAD of the page made a page); a page with no
  regions rendered once, not twice. `html.templates`: a template's code names its words whole (it failed without
  `html` used, and a file's own `raw` or `each` changed it). jsondb: a record without the sorted field sorts as null
  (first), not as 0; a put's text copied only when a watcher is told. `see`: code after a quotation shown (inlined
  walks); a string literal shown with its escapes.
- `http.live`: `request:` - a view's word run in its page's GET (its user from its session into params, or the request
  answered itself). **`examples/work-queue.fs`** (`examples/queue/`): a work queue end to end - sign-in, a live queue
  (filters, claims), a task's form saved with its revision (a conflict said), new tasks; pages on every node.
- **Live views** (`http.live`, docs/live.md): each open page an actor - `live-view name mount: render: event:
  changed: info: layout: end-live-view`, `live-route`; its state (`state`, `state!`), `region`s re-rendered and sent
  when they change, `live-redirect`, `live-tell`; events from `live-click` / `live-submit` / `live-change`
  attributes; its socket joined with a secret, Origin checked; `live.js` served at `/live.js`. `http.websocket`: an
  owner word may give `nobody` (403).
- **jsondb queries and watching**: `db-query` (where: equality and `= != < <= > >= in contains exists`; sort by
  fields, descending with `-`; offset, limit; each record with its id and revision, and the total) - an equality on
  an indexed field uses the index. `db-watch` / `db-unwatch`: `db-changed ( c id rev json -- )` to an actor for each
  change once it lasts (a replica's watchers as its leader's lines come); a watcher that dies forgotten.
- **Pages** (docs/html.md): `html` - a word for each HTML element (`<div ... div>`), attribute words (`class=`,
  flag attributes taking a flag), `text` (escaped), `raw`, `html ( xt -- s )`, `%escaped`. `html.templates` - HTML
  files with holes (`{field}`, `{a.b}`, `{#each}`, `{#if}{#else}`, `<component-name/>`) compiled into words as they
  load (`templates dir`, `template path`, `template-text`), their errors naming file and line. `build-mark@`,
  `build-mark!`: a cell kept with the string being built.
- **Sequences** (Factor's protocol): lists, strings and bytes take the same words - `length nth nth! push pop clear
  like`, the walks (`each map filter reduce find`, now any kind: `map` over a string a string), `append append!
  subseq head tail reverse index subseq-index seq= starts? ends? concat join split replace trim first last empty?
  find-index each-index map-index`. `" text"`: a string object literal, with escapes. `build` with `% %s %n %c`: a
  string made a piece at a time (a scratch region of its own; each task's its own). `see` shows a string object
  literal as one. Strings keep their length (`push` on one is an error, as is a byte out of 0..255).
## 0.4.0 - 2026-11-22

- Fixed (a review of what came since 0.3.0): a wait inside a catch deeper than a threaded task's frames (16) let
  the code after it go unrun - it is an error there now, as said; a catch a task waited in, its error coming in a later
  turn, put back the interpreter's sources and definition as they were in the turn it began in (an `evaluate`d line
  cut short, a definition dropped) - it puts back this turn's; `client-address` behind a proxy takes the last of
  X-Forwarded-For (the first is the client's to forge: a rate limit got round); `log-open` makes its file's folder,
  and one that can't open leaves no logger (nor the interpreter in it); `csrf-ok?` takes an upload form's `csrf`
  part; `iso-date>` read past a cut-short offset; a body in chunks is read once as it comes (it was read again from
  its start each time: a long one took time on the square); a rate limiter flooded with keys looks for the old ones
  only as their number doubles; a second SIGINT or SIGTERM after `on-shutdown` ends the process at once. `Task`'s
  catch fields are one, `sys`.
- `json`: `json-string@`, `json-int@`, `json-bool@`, `json-list@`, `json-map@` (a field of the kind wanted, or false).
  **`html`**: `html-escape`. **`http.json`**: `req-json`, `respond-value`, `respond-error`.
- **Stopping when told to**: `system`'s `on-shutdown` (SIGTERM, SIGINT: words run from the loop, then `serve` returns;
  nodes with words of their own run them, the main loop waits for them), `shutting-down?`, `shutdown-grace!`.
  `http-drain` (each connection closed after its answer, the loop run till none is being answered),
  `http-in-flight`, `http-draining`.
- **`http.uploads`**: multipart/form-data - `req-parts`, `req-part`, `part-text`, `part-name`, `part-filename`,
  `part-type`, `part-data` (binary as it came).
- **`logging`**: a log file that is an actor - `log-open`, `log` (each line with its ISO 8601 time), batched writes,
  rotation (`log-max-bytes`, `log-keep`). **`http.logging`**: `access-log`.
- `calendar`: `>iso-date`, `iso-date>` (ISO 8601 / RFC 3339).
- `http`: hooks round every handler - `before-each`, `before-under` (a path and those under it), `after-each`, and
  their `-with` forms giving a hook data of its own; `client-address` (`http-trust-proxy`: X-Forwarded-For);
  `req-status`. **`http.security`**: `security-headers`, `security-headers-with` (CSP, HSTS); `allow-origin` (CORS,
  preflights). **`http.limits`**: `rate-limit-under` (429, Retry-After), `<rate-limit>`, `rate-ok?`, `retry-after`.
  `http.sessions`: `require-user` (401), `require-csrf` (403).
- **`http.sessions`**: sessions in a jsondb collection (by the id's SHA-256) - a random id in an HttpOnly, SameSite=Lax,
  Secure cookie; `session`, `session@`, `session!`, `session-forget`; `log-in` (a new id), `log-out`, `session-user`;
  `csrf-token`, `csrf-ok?`; sliding expiry, `sweep-sessions`. `http`: `req-attr`, `req-attr!` (a request's own values).
- **`crypto`** (built in, `src/crypto.c`): `sha256`, `hmac-sha256`, `pbkdf2-sha256`, `random-bytes` (the system's
  secure random source), `same-bytes?` (constant time). On it, `crypto.passwords` (`hash-password`, `check-password`,
  `rehash?`: PBKDF2, a salt each, 600,000 iterations) and `crypto.tokens` (`random-token`, `random-hex`, `uuid4`,
  `sign` / `unsign`). `base64`'s `>base64url`.
- **`jsondb`** (docs/jsondb.md): a JSON database that is an actor - collections of JSON values by id in memory, each
  change a CRC-32'd line of a log, fsynced before it is answered, writes that come together synced together (group
  commit); the log folded into a snapshot (written, synced, renamed, the folder synced). Revisions (`db-put-if`),
  unique and plain indexes, atomic batches, counters (`db-add`), finds, lists, `db-stats`. A torn last line is left
  out, a damaged one refuses to open; a failed disk write stops its writes. Asked from handlers by messages; from the
  interpreter, served there and then. Replicas (`db-replica`): a copy on each web node its reads read, the leader's
  lines streamed to it once they last, its writes sent to the leader - each answered once its lines are in the copy.
- `system`: files held open - `file-open-append`, `file-write`, `file-sync` (fsync), `file-close` - and `dir-sync`;
  `rename-file` replaces a file there on Windows too (MoveFileEx), as on POSIX.
- `checksums.crc32`: `crc32`, `crc32-hex`, `crc32-more`.
- **A task may wait inside `catch`** (`wait`, `yield`, `await`): an actor's handler can `[: await reply ... ;]
  catch`, and an error after the wait is the catch's. With the native backend the catch's frames wait on the task's
  stack (what is the task's of the system's - its depth, the catch errors unwind to, its call chain - kept while it
  waits and put back for its next turn); threaded, a catch a task may wait in is the task's own frame (`Task`'s
  `catches`, the system's), up to 16 within each other. It was an error ("only a task can wait").
- `;]` with no `[:` before it is an error (it took what was on the stack for a quotation, and crashed - found by the
  fuzzer).
- A definition with a cell laid down by hand that is no word (`[ 41 , ]`) crashed the stack checker and `see` -
  found by the fuzzer. The checker leaves such a definition unchecked; `see` shows the cell as `[ 41 , ]`.
- A compiler's word that takes operands (`(local!)`, `(outer@)`, `branch` ...) named in a definition is an error:
  nothing laid its operands down, so the cells after it were read as them (the checker and the native backend
  crashed - found by the fuzzer). `postpone` lays one down, its operands then `,`, as before.
- **`http.client`** (docs/http.md, The client): `http-get`, `http-post`, `http-request` - each request a connection
  on an actor of its own, the asker awaiting its response (`res-status`, `res-body`, `res-header`, `res-headers`);
  no response is status 0 and `res-error` (not an error thrown, as Erlang's `{error, Reason}`). HTTPS with TLS.
  `http-timeout-ms`, `http-response-max`.
- The http server reads a request body in chunks (`Transfer-Encoding: chunked`: it was a 501), answers `Expect:
  100-continue`, and has `form-param` (an HTML form's body, as `query-param` the query string's). Both a
  `Transfer-Encoding` and a `Content-Length` is a 400. `header-of`, `parse-headers`, `dechunk` (the client's too).

## 0.3.0 - 2026-11-22

- **An actor's objects are freed for it** (a host checks its scripts: docs/hosts.md, 0.3.0). Each handler runs in a
  scratch region of its own, inside its actor's region: what it makes is freed as it ends, what it `rescue`s the
  actor keeps till it dies. A message takes the objects it carries from a scratch region: the receiving handler's
  (from another node too). `rescue` and `rescue-all` take what an object holds with them. New words
  `rescue-actor`, `actor-objects`, `.actor-objects`; `.actors` counts each actor's objects.
- A map or a byte buffer sent to another node is copied there (it crashed the process: packed as a tuple).
- **Looking into a running system** (docs/debugging.md): `repl-listen` (net) - a repl on 127.0.0.1, each session's
  lines run as the prompt's, answered with a last line (`ok`, `ok name#id`, `compiling`, `error`); `attach` / `detach`
  (the prompt's lines run as an actor; `forth_actor_attached`, `forth_actors_attach`); `.actor`, `.mail`, `.failures`,
  `.behaviour`, `see-handler`; `see-xt`, `with-output`; `listen-local`. Listings show an object as what it is.
  The tool's prompt says `ok name#id` while attached.
- `>body` of a primitive or a colon definition is an error (it gave the next word's header: `1 to .` corrupted the
  dictionary - found by the fuzzer).
- `see` of a word just before a quotation typed at the prompt read on past its end (and could crash).
- **Reloading** (docs/forth.md, Reloading): `reload name` and `forth_reload` read a vocabulary's file again, and each
  word it defines anew forwards the old one - every caller, threaded or machine code, an actor's handler, gets it from
  its next call. A word defined again at the prompt (`forth_eval`) does the same. A state type defined again moves
  its actors' states over by field name; a tuple class with the same slots and a generic defined again stay
  themselves. `reloading?`. A host's `forth_eval` text that defines a word again now forwards it (docs/hosts.md).

## 0.2.0 - 2026-11-22

- The version, in `forth.h` (`CLANKFORTH_VERSION_MAJOR` `_MINOR` `_PATCH`, `CLANKFORTH_VERSION`,
  `CLANKFORTH_VERSION_NUMBER`), `forth_version()`, the word `clankforth-version ( -- addr len )` and the tool's
  `--version`. CMake's project version is read from `forth.h`. Nothing for a host to change.

## 0.1.0 - 2026-11-21

Everything up to pull request #17 (commit `570b07a`), before there were versions: the interpreter and its native
backend (x86-64), vocabularies, stack effects and the checker, locals, quotations, lists, tuples and generic words,
strings, maps, tasks; the actor kernel, nodes; the `system` and `net` vocabularies; `basis/` (`http` with WebSockets,
server-sent events, static files, cookies and TLS; `json`, `base64`, `checksums.sha1`, `calendar`, `urls.encoding`).
What a host written before then changes is in docs/hosts.md.
