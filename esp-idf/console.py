#!/usr/bin/env python3
"""A terminal on a board's prompt: what is typed goes to the board key by key (it shows each key itself, and takes
one back), what it says is shown. Ctrl-] quits. `bye` at the board's prompt ends the session: the board answers bye
and sends EOT, and this lets go of the port and ends - the board goes on, and the next session finds its prompt (Enter).
If the board goes (unplugged, reset), this says so and ends. Either way the terminal is put back as it was.

    . ~/esp/esp-idf/export.sh                  # (its python has pyserial)
    python esp-idf/console.py [port]           # /dev/ttyACM0 by default

POSIX only (Linux, macOS): on Windows, `python -m serial.tools.miniterm --eol CRLF COM3 115200`. It is miniterm's
job done small; miniterm itself crashes as a board goes, on a Linux whose kernel forbids TIOCSTI (6.2 and later, by
default) - it ends, but with a traceback."""
import os
import select
import sys
import termios
import tty

import serial

PORT = "/dev/ttyACM0"
BAUD = 115200        # (a USB serial/JTAG port ignores it; a UART's console is at this)
QUIT = b"\x1d"       # Ctrl-]
CHUNK = 4096
SESSION_END = b"\x04"   # EOT: the board's end of a session (src/forth_internal.h's FORTH_CONSOLE_END)


def say(text):
    os.write(sys.stdout.fileno(), text.encode())


def main():
    port = sys.argv[1] if len(sys.argv) > 1 else PORT
    try:
        board = serial.Serial(port, BAUD, timeout=0)
    except serial.SerialException as e:
        print(f"console: {port}: {e}", file=sys.stderr)
        return 1
    keys = sys.stdin.fileno()
    was = termios.tcgetattr(keys) if os.isatty(keys) else None
    say(f"--- {port}: Ctrl-] quits ---\r\n" if was else f"--- {port} ---\n")
    try:
        if was:
            tty.setraw(keys)   # (each key as it is pressed, nothing shown here: the board shows it)
        while True:
            ready, _, _ = select.select([board.fileno(), keys], [], [])
            if board.fileno() in ready:
                try:
                    data = board.read(CHUNK)
                except (serial.SerialException, OSError):
                    data = b""
                if not data:   # (ready, and nothing: the device has gone)
                    say("\r\n--- the board has gone (unplugged, or reset) ---\r\n")
                    return 0
                if SESSION_END in data:
                    os.write(sys.stdout.fileno(), data[:data.index(SESSION_END)])
                    say("--- disconnected: the board goes on ---\r\n")
                    return 0
                os.write(sys.stdout.fileno(), data)
            if keys in ready:
                data = os.read(keys, CHUNK)
                if not data or QUIT in data:
                    say("\r\n--- quit ---\r\n")
                    return 0
                if not was:   # (lines from a pipe: each ends as Enter does)
                    data = data.replace(b"\n", b"\r")
                board.write(data)
    finally:
        if was:
            termios.tcsetattr(keys, termios.TCSADRAIN, was)
        board.close()


if __name__ == "__main__":
    sys.exit(main())
