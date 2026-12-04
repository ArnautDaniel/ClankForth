#!/usr/bin/env python3
"""terminal-open under a pty: raw while open (each key as it comes, no echo), an arrow's bytes, the size said as it
changes, the terminal put back as it closes. Run by ctest: check.py <clankforth> <terminal.fs>."""

import fcntl
import os
import pty
import select
import struct
import sys
import termios
import time

TIMEOUT = 10.0


def read_until(fd, want, got=b""):
    end = time.monotonic() + TIMEOUT
    while want not in got:
        left = end - time.monotonic()
        if left <= 0 or not select.select([fd], [], [], left)[0]:
            sys.exit(f"terminal check: no {want!r} (had {got!r})")
        try:
            got += os.read(fd, 1024)
        except OSError:
            sys.exit(f"terminal check: ended before {want!r} (had {got!r})")
    return got


def main():
    tool, script = sys.argv[1], sys.argv[2]
    pid, fd = pty.fork()
    if pid == 0:
        os.execv(tool, [tool, script])
    read_until(fd, b"ready")
    attrs = termios.tcgetattr(fd)
    if attrs[3] & (termios.ICANON | termios.ECHO):
        sys.exit("terminal check: not raw while open")
    out = read_until(fd, b"[27][91][65]", b"") if os.write(fd, b"ab\x1b[A") else b""
    if b"[97][98][27][91][65]" not in out:
        sys.exit(f"terminal check: keys said as {out!r}")
    fcntl.ioctl(fd, termios.TIOCSWINSZ, struct.pack("HHHH", 30, 100, 0, 0))
    read_until(fd, b"size 30 100")
    os.write(fd, b"q")
    read_until(fd, b"closed")
    attrs = termios.tcgetattr(fd)
    if not attrs[3] & termios.ICANON:
        sys.exit("terminal check: not put back as it closed")
    _, status = os.waitpid(pid, 0)
    if os.waitstatus_to_exitcode(status) != 0:
        sys.exit(f"terminal check: the program's status {status}")
    print("terminal check: ok")


main()
