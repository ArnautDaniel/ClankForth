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
an ESP-IDF component, `esp-idf/example` a project with its prompt on the board's console:

```sh
. ~/esp/esp-idf/export.sh                  # ESP-IDF 5.5
cd esp-idf/example
idf.py build flash monitor                 # (sdkconfig.defaults: an ESP32-P4, 32 MB of PSRAM, 16 MB of flash)
```

A project of your own names the component's folder (`set(EXTRA_COMPONENT_DIRS .../ClankForth/esp-idf/components)`)
and its `main` `REQUIRES clankforth`; `esp-idf/example/main/main.c` is the whole of a host.

**Where this stands.** The image builds for the ESP32-P4 (RISC-V, 32-bit pointers, 64-bit cells: about 1 MB of
flash) and CI builds it for every change. It has **not run on a board yet**. There is no emulator of the P4; what
has run is the same component on two chips QEMU does emulate:

- an ESP32-C3 (RISC-V, as the P4): it starts, loads the prelude and computes - 64-bit arithmetic, the double-cell
  words, floats, definitions. Its 220 KB of memory holds no more: no objects, no actors.
- an ESP32 with 4 MB of PSRAM (Xtensa - not the P4's machine, but ESP-IDF's same C library, threads, heap and lwIP):
  `esp-idf/qemu/run.sh` runs three suites there. The strings' passes whole; the net's - listeners, connections over
  lwIP's loopback, timers - passes but for the test that makes 200 connections at once (lwIP has 16 sockets there);
  the actors' runs until a test that spawns 5000 at once has no memory left.

An ESP32 without PSRAM is too small.

What is in the component: the language, objects, the stack checker, actors, nodes (`start-node`: a thread each),
the worker pool, the `system` vocabulary, the `net` vocabulary (TCP over lwIP, `after` and `every`, `serve`), the
tool's prompt. What is not:

- **devices** - `serial-open` (the UART's driver, to be written), `terminal-open`, `program-open`: each says "not on
  this chip yet". The net loop there waits with `poll` (`net-waits` says "poll"): every socket looked at each wait,
  which is nothing for a chip's few - and no TLS (OpenSSL's).
- **`as-nodes`** - a chip has no processes. `start-node` is the way to the second core.
- **OpenSSL, zlib, SQLite, the `c` vocabulary** - left out as by their build options: `crypto`, `compression`,
  `sqlite` and `c` say "is not in this build".
- **`shell`** (no shell: it fails), **`on-shutdown`'s signal** (nothing sends one),
  **`file-lock`** (always got: one program on the chip).

What a host on a chip must do, which a desktop does for it (`main.c` does each):

- **Stacks.** ESP-IDF's threads have 3 KB of stack unless told: `esp_pthread_set_cfg` with `inherit_cfg`, before
  the thread ClankForth runs on is made, gives it and the threads it starts (nodes, workers) enough - 64 KB there.
- **The network.** `esp_netif_init()` before `forth_net`: its loop is woken through two of lwIP's sockets, and each
  Forth with `net` (the program's, each node's) keeps two - of 10 in all unless `CONFIG_LWIP_MAX_SOCKETS` says more.
  Wi-Fi itself (joining a network) is the host's to start, as in any ESP-IDF program.
- **Memory.** `forth_new`'s dictionary, the objects and the actors come from malloc: with PSRAM, malloc's is the
  PSRAM (`CONFIG_SPIRAM_USE_MALLOC`).
- **The console.** A read of stdin waits for a line only through the UART's driver (`uart_vfs_dev_use_driver`).
- **Thread-local memory is on every task's stack** there - ClankForth's is under 100 bytes for that reason; a host's
  own `_Thread_local` buffers cost every task of the system their size.

An nRF52, or any chip without an operating system's threads and files under a C library, is out of reach.
