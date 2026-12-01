"""The web benchmark's memory: a server's resident memory (its process and its children's) idle, holding connections,
and after a load - for clankforth, Node and Bun alike (bench/http/run.sh's servers). Needs only Python.

    BENCH_PORT=8101 build/clankforth bench/http/server.fs -- 12 &   python3 bench/http/memory.py $! 8101
    PORT=8102 node bench/http/server.js 12 &                         python3 bench/http/memory.py $! 8102
    PORT=8103 bun bench/http/server.js &                             python3 bench/http/memory.py $! 8103

    memory.py PID PORT [connections [requests]]       (3000, 200000)

Connections are held as keep-alive ones, each with one request answered (as many as this process's file limit and
the server's allow); the load is the requests over 32 connections at a time, each renewed every 100 requests.
Several Bun processes on one port (reusePort) are separate: sum them yourself.
"""
import asyncio
import os
import resource
import sys
import time

pid, port = int(sys.argv[1]), int(sys.argv[2])
want = int(sys.argv[3]) if len(sys.argv) > 3 else 3000
total = int(sys.argv[4]) if len(sys.argv) > 4 else 200000
REQ = (b"GET /json HTTP/1.1\r\nHost: 127.0.0.1\r\nUser-Agent: memory.py\r\nAccept: */*\r\n"
       b"Cookie: session=0123456789abcdef0123456789abcdef\r\n\r\n")


def rss_mib():
    """the server's resident memory and its children's (a cluster's workers), MiB"""
    pids = [pid]
    try:
        pids += [int(p) for p in open(f"/proc/{pid}/task/{pid}/children").read().split()]
    except OSError:
        pass
    kib = 0
    for p in pids:
        for line in open(f"/proc/{p}/status"):
            if line.startswith("VmRSS:"):
                kib += int(line.split()[1])
    return kib / 1024


async def request(r, w):
    w.write(REQ)
    await w.drain()
    head = await r.readuntil(b"\r\n\r\n")
    for line in head.split(b"\r\n"):
        if line.lower().startswith(b"content-length:"):
            await r.readexactly(int(line.split(b":")[1]))


async def opened():
    try:
        r, w = await asyncio.open_connection("127.0.0.1", port)
        await request(r, w)
        return r, w
    except (OSError, asyncio.IncompleteReadError):
        return None


async def hold(n):
    """n connections opened 50 at a time (a server's backlog not overrun), each answered once"""
    held = []
    while len(held) < n:
        got = [p for p in await asyncio.gather(*[opened() for _ in range(min(50, n - len(held)))]) if p]
        if not got:
            break
        held += got
        await asyncio.sleep(0.01)
    return held


async def load(n):
    async def worker(k):
        while k > 0:
            r, w = await asyncio.open_connection("127.0.0.1", port)
            for _ in range(min(100, k)):
                await request(r, w)
                k -= 1
            w.close()

    await asyncio.gather(*[worker(n // 32) for _ in range(32)])


async def main():
    soft, hard = resource.getrlimit(resource.RLIMIT_NOFILE)
    resource.setrlimit(resource.RLIMIT_NOFILE, (hard, hard))
    n = min(want, hard - 64)
    idle = rss_mib()
    held = await hold(n)
    await asyncio.sleep(2)
    holding = rss_mib()
    for _, w in held:
        w.close()
    await asyncio.sleep(2)
    t0 = time.time()
    await load(total)
    took = time.time() - t0
    await asyncio.sleep(2)
    after = rss_mib()
    print(f"idle {idle:.1f} MiB | {len(held)} connections held {holding:.1f} MiB "
          f"({(holding - idle) * 1024 / max(len(held), 1):.2f} KiB each) | "
          f"after {total} requests {after:.1f} MiB ({total / took:.0f} req/s from this client)")


asyncio.run(main())
