# Small devices: a Raspberry Pi and the like

ClankForth runs on 64-bit Linux - so on a Raspberry Pi 3, 4, 5 or Zero 2 W with **64-bit Raspberry Pi OS** - and
CI runs its whole test suite on ARM64 for every change. A 32-bit system builds too - a cell is 64 bits there all the
same - and CI runs the suite as a 32-bit x86 program; a 32-bit ARM system is not one CI has, so the 64-bit OS is
still the one to choose on a Pi.

## Building on the Pi

```sh
sudo apt install cmake gcc libssl-dev zlib1g-dev libmimalloc-dev
git clone https://github.com/ArnautDaniel/ClankForth.git && cd ClankForth
cmake -S . -B build && cmake --build build --parallel
cd build && ctest                            # the tests: a minute or two on a Pi 4
./clankforth ../examples/hello-server.fs     # a web server of actors, on the Pi
```

## Smaller and lighter

| what | how | what it saves |
|---|---|---|
| built for size | `-DCMAKE_BUILD_TYPE=MinSizeRel` | a smaller binary |
| a smaller dictionary | `CLANKFORTH_DICTIONARY_MB=4 ./clankforth app.fs` | the space reserved for words and data (16 MB at first; the whole web stack, jsondb and sql take about half a megabyte) |
| ... in kilobytes | `CLANKFORTH_DICTIONARY_KB=512 ./clankforth app.fs` | the same, for a board that counts them (128 at least: the language's own words take 70 KB) |
| one node | don't `start-node` | a thread and a Forth each: a node per core is for a server's load, not a sensor's |

It is the one build everywhere: OpenSSL, zlib and mimalloc are always there.

- **No native code on ARM**: the native backend (machine code for each definition) is x86-64 only. On ARM every word
  runs threaded - the same language and results, slower in tight loops; `.native` says which a system has.
- **Memory**: a running system is about 12 MB (the runtime's tables and stacks, with or without the web stack
  loaded) - room enough on a Pi Zero 2 W's 512 MB for a web server, a database and many actors. An idle actor is
  about 1 KB (its stacks are a handler's, lent while it runs); a websocket held open, some 3 KB.
- **Idle is idle**: `serve` (and a node's loop) waits (`epoll` on Linux) for a socket, a timer or a message - a
  server with nothing to do takes no CPU, however many connections and actors it holds. Timers (`after`) wake it
  when they are due.
- `jsondb` fsyncs every write: on an SD card, batch writes (`db-batch`) or keep the database on a USB drive if it
  takes many.

## Hardware: GPIO, SPI, a radio

A radio or a board on a serial line - USB (`/dev/ttyACM0`, `/dev/ttyUSB0`) or the Pi's own UART (`/dev/serial0`) -
needs nothing of a host: `serial-open ( path n baud -- conn )` makes it a connection of the actor that opens it, its
bytes told as they come (docs/net.md, Devices; `examples/serial-console.fs`). A tool the program runs beside it is
`program-open`'s, a screen in a terminal `terminal-open`'s.

ClankForth has no words for a board's pins: those are a host's (docs/hosts.md) - a program in C that embeds
ClankForth and adds its own words (`forth_host_words`: a word to set a pin through Linux's GPIO character device,
one to move bytes through `/dev/spidev0.0`), each told to an actor as its events come - bytes sent with
`forth_message_bytes`, never an address of the host's buffer. `src/tool.c` is a host of a few lines to start from.

## A microcontroller: an ESP32-P4 (ESP-IDF)

ClankForth is built on an operating system's threads and files, and ESP-IDF gives a chip enough of both (FreeRTOS's
tasks as POSIX threads, a C library, a filesystem a project mounts). `esp-idf/components/clankforth` is ClankForth as
an ESP-IDF component, `esp-idf/example` a project for a board: the flash's files at `/files` (the folder
`esp-idf/example/files`, written with the image), `/files/main.fs` run as it starts, then a prompt on the console:

```sh
. ~/esp/esp-idf/export.sh                  # ESP-IDF 5.5
cd esp-idf/example
idf.py build flash monitor                 # (sdkconfig.defaults: an ESP32-P4, 32 MB of PSRAM, 16 MB of flash)
```

The defaults are a FireBeetle 2 ESP32-P4's: a chip of revision 1.3 (`esptool.py chip_id` says a board's - one of
3.0 or later wants `CONFIG_ESP32P4_SELECTS_REV_LESS_V3` taken out), the prompt on the chip's own USB port (its USB
serial/JTAG: `/dev/ttyACM0`, the board's JTAG socket). A board whose console is a USB-to-serial chip on UART0 takes
`CONFIG_ESP_CONSOLE_UART_DEFAULT=y` instead. Before flashing a board for the first time, `esptool.py read_flash 0
0x1000000 factory.bin` keeps what it came with (16 MB: some three minutes), and `write_flash 0 factory.bin` puts
it back.

A FireBeetle 2 ESP32-P4 from the box to the prompt, step by step (the factory flash kept, the socket, the chip's
revision, a terminal): [firebeetle-p4.md](firebeetle-p4.md).

A project of your own names the component's folder (`set(EXTRA_COMPONENT_DIRS .../ClankForth/esp-idf/components)`)
and its `main` `REQUIRES clankforth`; `esp-idf/example/main/main.c` is the whole of a host.

**Where this stands.** The image builds for the ESP32-P4 (RISC-V, 32-bit pointers, 64-bit cells: 820 KB of
flash) and CI builds it for every change. **It runs on a board**: a FireBeetle 2 ESP32-P4 (chip revision 1.3, two
cores at 360 MHz, 32 MB of PSRAM found and tested at 200 MHz) starts, mounts its files, and answers at the prompt
over USB - arithmetic, definitions, an actor spawned and sent a message, a second node started (`cores`: 2), the
objects back to none. No suite has run on it yet. There is no emulator of the P4; before the board, what ran was
the same component on two chips QEMU does emulate:

- an ESP32-C3 (RISC-V, as the P4): it starts, loads the prelude and computes - 64-bit arithmetic, the double-cell
  words, floats, definitions. Its 220 KB of memory holds no more: no objects, no actors.
- an ESP32 with 4 MB of PSRAM (Xtensa - not the P4's machine, but ESP-IDF's same C library, threads, heap and lwIP):
  `esp-idf/qemu/run.sh` runs five suites there, from the flash's files. The chip's own (`esp-idf/qemu/test_chip.fs`:
  files written and read on the flash, the clock, a UART written to and read from) and the strings' pass whole. The
  net's - listeners, connections over lwIP's loopback, timers - passes but for the test that makes 200 connections
  at once (lwIP has 16 sockets there). The nodes' has six nodes running at once, each on a thread of its
  own, messaged both ways, stopped, a node's failure told to another - and stops two thirds through, at a node the
  emulator's 4 MB have no room for; the actors' runs until a test
  of long chains of objects has no memory left. The deepest any of them takes the C stack is 6.6 KB.

`esp-idf/qemu/boot.sh` builds `esp-idf/example` itself for that emulated ESP32 and starts it as a board would: the
flash's files mounted, `/files/main.fs` run, then the prompt - lines typed to it, an actor spawned, attached to and
messaged. It starts and answers.

An ESP32 without PSRAM is too small.

What is in the component: the language, objects, the stack checker, actors, nodes (`start-node`: a thread each),
the worker pool, the `system` vocabulary (files: the flash's), the `net` vocabulary (TCP over lwIP, `after` and
`every`, `serve`; its loop waits with `poll` - `net-waits` says so), `serial-open` and the tool's prompt.

A serial port there is one of the chip's UARTs: `s" uart1" 115200 serial-open` (its pins as the board's program set
them, or the chip's own for it), or `s" uart1:4,5" 115200 serial-open` - its TX pin and its RX pin, by their GPIO
numbers. The rest is as on a desktop: its bytes are `net-received`, `net-write` sends (docs/net.md, Devices).

**ESP-NOW** (`espnow-open ( channel -- conn )`: the chip's Wi-Fi radio, packets of 250 bytes to every chip in
reach, each a frame on the connection - a byte of its length, then its bytes; `mesh.link` makes a radio's actor of
it, docs/mesh.md) is in where the chip has Wi-Fi of its own (`CLANKFORTH_ESPNOW`, ON but for an ESP32-P4 or -H2). A
P4's radio is another chip's, through Espressif's esp_hosted, which has no ESP-NOW of its own: `-D
CLANKFORTH_ESPNOW=ON` there does not link unless the project brings one that goes through the co-processor
(docs/mesh.md). A channel that would not be set is an error, not a radio on another one; the radio stays the
chip's when its connection is let go, and opens again (docs/net.md). Built for an ESP32-C6; run on an ESP32-P4
with a co-processor that carries ESP-NOW.

What is not:

- **`terminal-open`, `program-open`** - the console is the prompt's, and a chip starts no programs. No TLS
  (OpenSSL's).
- **`as-nodes`** - a chip has no processes. `start-node` is the way to the second core.
- **OpenSSL, zlib, SQLite, the `c` vocabulary** - left out as by their build options: `crypto`, `compression`,
  `sqlite` and `c` say "is not in this build".
- **`shell`** (no shell: it fails), **`on-shutdown`'s signal** (nothing sends one),
  **`file-lock`** (always got: one program on the chip).

**Memory.** A chip's own RAM is its threads' stacks and the system's; everything ClankForth allocates is the
PSRAM's. What the component and the example set, and what each is for:

| what | where | |
|---|---|---|
| every block from the PSRAM | `sdkconfig.defaults`: `CONFIG_SPIRAM_MALLOC_ALWAYSINTERNAL=0` | ESP-IDF keeps small blocks in the chip's own RAM unless told: actors, messages and strings are thousands of small blocks, and they left no room there for a second node's thread |
| the dictionary | `main.c`: `CLANKFORTH_DICTIONARY_KB` 512 | a node has as much again: megabytes of it were megabytes a node |
| the libraries built in | `idf.py -D CLANKFORTH_BASIS=...` | by default the small ones (`json`, `base64`, `checksums`, `calendar`, `logging`, `supervisor`, `sharing`, `protobuf`, `urls`, `money`, `xml`, `tester`): the web stack, jsondb and sql are half a megabyte of flash. `all`: every one; or a list of `basis/`'s folders |
| the messages kept for `.recent` | the component: `FORTH_RECENT_MAX=32`, `FORTH_SAID_SLOTS_LOG2=6` | 256 and 1024 senders on a desktop: 49 KB a node there, 6 here |
| tasks kept between handlers | the component: `FORTH_TASKS_KEPT=4` | a task is its stacks, 11 KB: a desktop keeps 64 for the next handlers |
| how deep JSON is written | the component: `FORTH_JSON_WRITE_DEPTH_MAX=64` | each list or map inside another is a call on the thread's C stack, some 200 bytes: a desktop's 512 would run a chip's 32 KB over, where 64 is an error said |

A Forth with actors and `net`, its prelude loaded and its first object made, is some 160 KB and its dictionary (a node: as much again); an
actor is 600 bytes and what its state takes, 11 KB more while a handler of its waits (`await`, `sleep-ms`: the
task it waits in).

**The console.** A chip's console is a UART, or its USB serial/JTAG port: nothing on it shows what is typed or takes a key back, as a desktop's
terminal does. The prompt there does it itself (`port.c`'s `forth_console_line`): each key shown as it comes,
backspace or delete taking the last character back, `^U` the whole line, `^C` letting the line go. Cursor keys are
passed over - no editing in a line's middle. A terminal program's own local echo is to be off, or every key shows
twice. `python esp-idf/console.py [port]` is a terminal that is right for it (ESP-IDF's Python has its pyserial):
keys sent as pressed, Ctrl-] to quit, and it disconnects at `bye`. pyserial's miniterm needs `--eol CRLF`, stays
connected at `bye`, and on a newer Linux ends with a traceback if the board goes (reset, unplugged).

**`bye`** at a chip's prompt ends the session, not the program - as a repl session's `bye` does (docs/debugging.md):
there is nothing for a chip's program to end into. The prompt answers `bye`, sends EOT (`\x04`: `forth_internal.h`'s
`FORTH_CONSOLE_END`, `port.c`'s `forth_console_session`), and waits for the next line; `console.py` takes the EOT as
its cue to let go of the port. The board goes on as it was - its actors, its words, the prompt's stack. On a desktop
`bye` ends the program, its console being its own.

What a host on a chip must do, which a desktop does for it (`main.c` does each):

- **Stacks.** ESP-IDF's threads have 3 KB of stack unless told: `esp_pthread_set_cfg` with `inherit_cfg`, before
  the thread ClankForth runs on is made, gives it and the threads it starts (nodes, workers) enough - 32 KB there
  (the suites on the emulated ESP32 used 6.6 KB at the most, six nodes in 16 KB each; JSON written from lists
  nested hundreds deep takes more - a few hundred bytes a level). They come from the chip's own RAM, some 500 KB
  free on a P4. Not from the PSRAM: on the emulated ESP32 a thread
  whose stack is there stops the system the first time it writes to the flash; whether a P4 allows it is for a board
  to say.
- **Files.** A filesystem mounted before the program runs (`main.c`: a FAT partition, `/files`); paths are whole
  ones - a chip's C library has no current folder.
- **The network.** `esp_netif_init()` before `forth_net`: its loop is woken through two of lwIP's sockets, and each
  Forth with `net` (the program's, each node's) keeps two - of 10 in all unless `CONFIG_LWIP_MAX_SOCKETS` says more.
  Wi-Fi itself (joining a network) is the host's to start, as in any ESP-IDF program.
- **Memory.** `forth_new`'s dictionary, the objects and the actors come from malloc: with PSRAM, malloc's is the
  PSRAM (`CONFIG_SPIRAM_USE_MALLOC`).
- **The console.** A read of stdin waits for a line only through the console's driver: the UART's
  (`uart_vfs_dev_use_driver`), or the USB serial/JTAG port's (`usb_serial_jtag_driver_install`,
  `usb_serial_jtag_vfs_use_driver`) - `esp-idf/example/main/main.c` installs whichever the console is.
- **Thread-local memory is on every task's stack** there - ClankForth's is under 100 bytes for that reason; a host's
  own `_Thread_local` buffers cost every task of the system their size.

An nRF52, or any chip without an operating system's threads and files under a C library, is out of reach.
