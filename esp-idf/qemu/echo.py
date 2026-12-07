"""The other end of the emulated chip's UART 1 (run.sh): what it sends is sent back to it."""
import socket
import sys
import time

port = int(sys.argv[1])
for _ in range(100):  # (QEMU listens once it has started)
    try:
        s = socket.create_connection(("127.0.0.1", port))
        break
    except OSError:
        time.sleep(0.2)
else:
    sys.exit("echo.py: QEMU's serial port never listened")
while True:
    data = s.recv(4096)
    if not data:
        break
    s.sendall(data)
