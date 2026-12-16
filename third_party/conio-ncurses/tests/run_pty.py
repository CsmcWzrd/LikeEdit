#!/usr/bin/env python3
"""Run the ncurses integration test in a pseudo-terminal (Linux, BSD, macOS)."""
import os
import pty
import select
import subprocess
import sys
import time


def main():
    if len(sys.argv) != 2:
        print('usage: run_pty.py /path/to/conio_smoke', file=sys.stderr)
        return 2
    master, slave = pty.openpty()
    env = os.environ.copy()
    env.setdefault('TERM', 'xterm-256color')
    env.setdefault('LC_ALL', 'C.UTF-8')
    process = subprocess.Popen([sys.argv[1]], stdin=slave,
                               stdout=slave, stderr=slave, env=env)
    os.close(slave)
    deadline = time.monotonic() + 12
    received = bytearray()
    try:
        while process.poll() is None and time.monotonic() < deadline:
            readable, _, _ = select.select([master], [], [], 0.1)
            if readable:
                try:
                    data = os.read(master, 65536)
                    received.extend(data)
                except OSError:
                    break
        if process.poll() is None:
            process.kill()
            process.wait()
            print('TIMEOUT: terminal smoke test', file=sys.stderr)
            return 1
        if process.returncode:
            print('FAIL (exit code %s)' % process.returncode, file=sys.stderr)
            print(received[-4000:].decode('utf-8', errors='replace'), file=sys.stderr)
            return 1
        print('PASS: ncurses-backed conio terminal integration')
        return 0
    finally:
        if process.poll() is None:
            process.kill()
            process.wait()
        os.close(master)

if __name__ == '__main__':
    sys.exit(main())
