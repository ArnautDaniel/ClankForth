# A FireBeetle 2 ESP32-P4: from the box to ClankForth's prompt

The steps that took a DFRobot FireBeetle 2 ESP32-P4 from its factory firmware to ClankForth's prompt over USB -
written so that a person, or an AI assistant working beside one, can go through them on another board of the same
kind. What ClankForth is on a chip, and what it isn't yet: [small-devices.md](small-devices.md), "A microcontroller".

What was there on the first board (2026-12-13): an ESP32-P4 of chip revision **v1.3**, two cores at 360 MHz, 32 MB of
PSRAM, 16 MB of flash (Winbond). An ESP32-C6 sits beside it as its Wi-Fi and Bluetooth radio - nothing here touches
it.

## 1. ESP-IDF 5.5

ClankForth's component is built with ESP-IDF 5.5 (5.5.6 here). Its prerequisites are Espressif's to list - "Get
Started" for your system, at docs.espressif.com - then:

```sh
mkdir -p ~/esp && cd ~/esp
git clone -b v5.5.6 --recursive https://github.com/espressif/esp-idf.git
cd esp-idf && ./install.sh esp32p4
. ~/esp/esp-idf/export.sh            # in every shell that builds, flashes or talks to the board
```

On Linux the board's port belongs to the `dialout` group: `id -nG` should list it (else `sudo usermod -aG dialout
$USER`, and log in again).

`export.sh` may say it "Found tools that are not used by active ESP-IDF version" - older versions of the compiler,
gdb, openocd, left by an ESP-IDF installed before. It is a notice, not an error. If no other ESP-IDF on the machine
uses them, `python ~/esp/esp-idf/tools/idf_tools.py uninstall` removes them (`--remove-archives` their downloads too).

## 2. Which USB socket

The board has two micro-USB sockets. Use the one that shows up as the chip's own USB serial/JTAG port:

```sh
lsusb | grep 303a            # Bus ... ID 303a:1001 Espressif USB JTAG/serial debug unit
ls /dev/ttyACM*              # /dev/ttyACM0
```

That is the socket the example's console is on (its `sdkconfig.defaults`). If `lsusb` shows something else - a
USB-to-serial chip, say - try the other socket.

## 3. The chip's revision

```sh
esptool.py --port /dev/ttyACM0 chip_id      # read only: "Chip is ESP32-P4 (revision v1.3)"
```

The example is built for chips **before revision 3.0** (`CONFIG_ESP32P4_SELECTS_REV_LESS_V3=y`), as these boards are.
A board that says v3.0 or later wants that line taken out of `esp-idf/example/sdkconfig.defaults` - an image for the
one doesn't start on the other.

## 4. Keep the factory firmware

Before writing anything, the whole flash - 16 MB, some three minutes:

```sh
esptool.py --port /dev/ttyACM0 --baud 921600 read_flash 0 0x1000000 firebeetle-p4-factory.bin
```

Kept somewhere safe (inside the checkout, `work/` is ignored by git), it puts the board back exactly as it came:
`esptool.py --port /dev/ttyACM0 write_flash 0 firebeetle-p4-factory.bin`.

## 5. Build and flash

```sh
git clone https://github.com/ArnautDaniel/ClankForth.git
cd ClankForth/esp-idf/example
idf.py -p /dev/ttyACM0 build flash          # the first build takes a few minutes
```

The image is some 820 KB; `flash` also writes the 8 MB partition of files (`esp-idf/example/files`: `main.fs`, run as
the board starts). Each write ends "Hash of data verified".

## 6. The prompt

```sh
python esp-idf/console.py                    # from the checkout's top; /dev/ttyACM0 unless another port is given
```

`esp-idf/console.py` is a small terminal of the repository's (ESP-IDF's python has the pyserial it needs): keys go to
the board as they are pressed, Ctrl-] quits, `bye` disconnects (below), and if the board goes it says so and ends. pyserial's own miniterm
works too - `python -m serial.tools.miniterm --eol CRLF /dev/ttyACM0 115200` - but ends with a traceback as the board
goes (reset, unplugged), on a Linux kernel that forbids `TIOCSTI` (6.2 and later, by default), and doesn't take
`bye`'s end of session (it stays connected).

Press the board's reset button to see it start (the boot log, then `ClankForth 0.99.x on the chip - /files/main.fs`),
or just press Enter. Then:

```
root#0 <0> 2 3 +
ok
root#0 <1> 5 .
5 
ok
root#0 <0> USING: actors ;
ok
root#0 <0> message ping ( n -- )
ok
root#0 <0> behaviour b  on ping ( n -- )  ." pinged " . cr ;  end-behaviour
ok
root#0 <0> state: nothing end-state  b nothing s" p" spawn constant p
ok
root#0 <0> 42 p send ping  deliver
pinged 42 
ok
root#0 <0> cores .
2 
ok
```

The prompt is the actor the lines run as and its stack (`root#0 <1> 5`); each line is answered `ok`, `error` (the
message above it) or `compiling` (a definition not finished). Keys are shown by the board itself - a terminal's own
local echo is to be off. Backspace takes a key back, `^U` the line, `^C` lets the line go.

**`bye`** ends the session, not the board's program: the board answers `bye` and sends an end-of-session byte (EOT),
and `console.py` disconnects ("disconnected: the board goes on"). The board keeps running - its actors, its words,
the stack as it was - and the next `python esp-idf/console.py` finds it: press Enter for the prompt. (miniterm stays
connected: the EOT shows as nothing there - quit it with `^]`.) The reset button starts the program afresh.

## When something is off

| what | why, and what to do |
|---|---|
| `Permission denied: '/dev/ttyACM0'` | not in `dialout` (step 1) |
| no `/dev/ttyACM0` | the other socket (step 2) |
| connected, and nothing shown | the prompt was shown before the terminal connected: press Enter |
| the boot log stops after `entry 0x...`, or says the image needs another chip revision | the revision setting (step 3) |
| every line followed by a blank line | miniterm's `--eol CR`: use `--eol CRLF` (or `esp-idf/console.py`) |
| miniterm ends with a traceback (`TIOCSTI`, `Input/output error`) | the board went (reset, unplugged); miniterm can't stop its keyboard thread on a newer kernel - harmless, or use `esp-idf/console.py` |
| every key shown twice | the terminal's local echo: turn it off |
| `esptool` can't connect ("No serial data received") | put the chip in its download mode by hand: hold the BOOT button, press and let go of reset, let go of BOOT; then flash again |
| `idf.py: command not found` | `. ~/esp/esp-idf/export.sh` in this shell |

## For an AI assistant doing this with someone

- Read `CLAUDE.md` first, then this file. Steps 1, 3 and 4 only read the board; step 5 writes it - take the backup
  of step 4 before it, and say where it is.
- The port is one program's at a time: close a script's connection before the person opens miniterm, and ask them
  to quit miniterm (`^]`) before flashing or scripting.
- The person's terminal: `python esp-idf/console.py`. To type at the prompt from a script: ESP-IDF's python has
  pyserial; send each line ending in `\r`, and read until the next prompt (`root#` or `room#` at a line's start). A
  reset from the script: RTS high, then low.
- `bye` ends a session, not the program: the board answers `bye`, then EOT (`\x04`), and keeps running. A script's
  session ends the same way; the next one sends a line (Enter) to get the prompt. A reset from the script starts the
  program afresh - say so before doing it, since what was defined at the prompt is gone.
