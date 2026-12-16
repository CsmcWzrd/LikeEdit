#!/usr/bin/env python3
"""Focused POSIX PTY checks for the optional Conio and ncurses backends.

This is separate from default CTest: install pyte and build the selected real
backend first. It validates the terminal's rendered cells rather than assuming
the ANSI escape sequences emitted by LikeEdit's default terminal backend.

Example:
  python3 -m pip install pyte
  python3 tests/test_ncurses_backends.py --binary build-conio/likeedit \
      --backend conio --output build-conio/pty-evidence

The --backend value labels the evidence; select the corresponding backend at
compile time. Mouse input and a native graphical history window are not tested.
"""
import argparse
import fcntl
import json
import os
from pathlib import Path
import pty
import select
import struct
import subprocess
import sys
import tempfile
import termios
import time


class Session:
    def __init__(self, binary, args, cwd, pyte):
        self.raw = bytearray()
        self.master, self.slave = pty.openpty()
        fcntl.ioctl(self.slave, termios.TIOCSWINSZ,
                    struct.pack("HHHH", 24, 100, 0, 0))
        self.before = termios.tcgetattr(self.slave)
        locale = "en_US.UTF-8" if sys.platform == "darwin" or "bsd" in sys.platform else "C.UTF-8"
        env = dict(os.environ, TERM="xterm-256color", LC_ALL=locale,
                   LIKEEDIT_HISTORY_FILE=str(cwd / "history.dat"))
        self.proc = subprocess.Popen([binary] + args, cwd=str(cwd), env=env,
                                     stdin=self.slave, stdout=self.slave,
                                     stderr=self.slave, start_new_session=True)
        self.screen = pyte.Screen(100, 24)
        self.stream = pyte.ByteStream(self.screen)
        self.drain(0.4)

    def drain(self, seconds=0.25):
        deadline = time.monotonic() + seconds
        while time.monotonic() < deadline:
            ready, _, _ = select.select([self.master], [], [],
                                         max(0, min(0.04, deadline - time.monotonic())))
            if ready:
                try:
                    part = os.read(self.master, 262144)
                except OSError:
                    break
                if not part:
                    break
                self.raw.extend(part)
                self.stream.feed(part)

    def send(self, keys, seconds=0.25):
        os.write(self.master, keys)
        self.drain(seconds)

    def capture(self, directory, name):
        lines = self.screen.display
        (directory / (name + ".txt")).write_text("\n".join(lines) + "\n", encoding="utf-8")
        (directory / (name + ".ansi")).write_bytes(bytes(self.raw))
        return lines

    def close(self, keys):
        self.send(keys, 0.3)
        deadline = time.monotonic() + 4
        while self.proc.poll() is None and time.monotonic() < deadline:
            self.drain(0.1)
        forced = self.proc.poll() is None
        if forced:
            self.proc.kill()
            self.proc.wait()
        result = {"exit_code": self.proc.returncode, "forced_kill": forced,
                  "termios_restored": termios.tcgetattr(self.slave) == self.before}
        os.close(self.master)
        os.close(self.slave)
        return result

    def abort(self):
        if self.proc.poll() is None:
            self.proc.kill()
            self.proc.wait()
        os.close(self.master)
        os.close(self.slave)


def run(binary, backend, output, pyte):
    checks, sessions = [], []
    result = {"binary": binary, "backend": backend, "passed": False,
              "checks": checks, "session_exits": {}}

    def check(name, condition):
        checks.append({"check": name, "passed": bool(condition)})
        if not condition:
            raise AssertionError(name)

    def frame(session, name):
        return session.capture(output, name)

    def start(args, root):
        session = Session(binary, args, root, pyte)
        sessions.append(session)
        return session

    def finish(session, keys, expected, name):
        status = session.close(keys)
        sessions.remove(session)
        result["session_exits"][name] = status
        check(name + " exit status", status["exit_code"] == expected and not status["forced_kill"])
        check(name + " restores terminal modes", status["termios_restored"])

    try:
        with tempfile.TemporaryDirectory(prefix="likeedit-ncurses-check-") as folder:
            root = Path(folder)
            original = "int first = 1;\n\nint main(void) { return first; }\n"
            (root / "one.c").write_text(original, encoding="utf-8")
            (root / "two.py").write_text("print(2)\n", encoding="utf-8")
            session = start(["one.c", "two.py"], root)
            lines = frame(session, "editor-tabs")
            check("editor tab bar remains on first row",
                  "1 one.c" in lines[0] and "2 two.py" in lines[0])
            session.send(b"\x14")
            lines = frame(session, "editor-selector")
            check("Ctrl+T opens file selector", "OPEN FILES" in "\n".join(lines))
            session.send(b"\x1bOA\r", 0.4)
            session.send("XΩ漢".encode("utf-8"))
            session.send(b"\x13", 0.4)
            session.send(b"\x1b", 1.2)
            lines = frame(session, "editor-saved")
            check("selector arrow selects first file and Unicode save is exact",
                  (root / "one.c").read_text(encoding="utf-8") == "XΩ漢" + original)
            check("second buffer remains unchanged",
                  (root / "two.py").read_text(encoding="utf-8") == "print(2)\n")
            check("tab bar survives repeated redraws",
                  "1 one.c" in lines[0] and "2 two.py" in lines[0])
            session.send(b":history text\r", 0.4)
            lines = frame(session, "editor-history")
            check("terminal history opens with persisted entries",
                  "HISTORY | 2 / 8192" in "\n".join(lines))
            session.send(b"\r", 0.4)
            lines = frame(session, "editor-history-tab")
            check("history Enter opens independent third tab", "3 one.c" in lines[0])
            finish(session, b"\x11", 0, "editor")

            old = ["unchanged %02d\n" % i for i in range(1, 91)]
            new = list(old)
            for index in (4, 39, 74):
                new[index] = "changed %02d\n" % (index + 1)
            (root / "left.txt").write_text("".join(old), encoding="utf-8")
            (root / "right.txt").write_text("".join(new), encoding="utf-8")
            session = start(["-d", "left.txt", "right.txt"], root)
            lines = frame(session, "diff-first")
            check("file diff header retained on first row",
                  lines[0].startswith("> LEFT") and "RIGHT" in lines[0])
            check("file diff status retained on penultimate row",
                  "READ ONLY" in lines[-2] and "change 1/3" in lines[-2])
            session.send(b"n")
            lines = frame(session, "diff-next")
            check("n selects next diff hunk",
                  "row 40/90" in lines[-2] and "change 2/3" in lines[-2])
            session.send(b"p")
            lines = frame(session, "diff-previous")
            check("p selects previous diff hunk",
                  "row 5/90" in lines[-2] and "change 1/3" in lines[-2])
            session.send(b"\t")
            lines = frame(session, "diff-right")
            check("Tab switches active pane",
                  "> RIGHT" in lines[0] and not lines[0].startswith("> LEFT"))
            session.send(b"\x1bOB")
            lines = frame(session, "diff-arrow")
            check("application-mode Down arrow moves selected row", "row 6/90" in lines[-2])
            finish(session, b"q", 1, "file diff")
            check("diff viewer preserves both input files",
                  (root / "left.txt").read_text(encoding="utf-8") == "".join(old)
                  and (root / "right.txt").read_text(encoding="utf-8") == "".join(new))

            for directory in ("left", "right"):
                (root / directory).mkdir()
                (root / directory / "equal.txt").write_text("same\n", encoding="utf-8")
            (root / "left" / "changed.txt").write_text("old\n", encoding="utf-8")
            (root / "right" / "changed.txt").write_text("new\n", encoding="utf-8")
            session = start(["-d", "left", "right"], root)
            lines = frame(session, "directory-all")
            check("directory header retained on first row", "DIRECTORY DIFF" in lines[0])
            check("directory all-entries status",
                  "all entries" in lines[-2] and "selected 1/2" in lines[-2])
            session.send(b"f")
            lines = frame(session, "directory-filter")
            check("f filters identical directory entries",
                  "differences only" in lines[-2] and "selected 1/1" in lines[-2])
            session.send(b"\r")
            lines = frame(session, "directory-nested")
            check("directory Enter opens selected file pair",
                  "> LEFT" in lines[0] and "DIFF | READ ONLY" in lines[-2])
            session.send(b"q")
            lines = frame(session, "directory-return")
            check("q from nested pair returns to directory", "DIRECTORY DIFF" in lines[0])
            finish(session, b"q", 1, "directory diff")
            result["passed"] = True
    except Exception as error:
        result["error"] = "%s: %s" % (type(error).__name__, error)
    finally:
        for session in sessions:
            session.abort()
        (output / "results.json").write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
        print(json.dumps(result, indent=2))
    return 0 if result["passed"] else 1


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--binary", required=True, help="LikeEdit built with the requested backend")
    parser.add_argument("--backend", required=True, choices=("conio", "ncurses"))
    parser.add_argument("--output", required=True, help="Directory for JSON, terminal bytes and rendered cells")
    args = parser.parse_args()
    try:
        import pyte
    except ImportError:
        parser.error("pyte is required; install it in a validation environment with python3 -m pip install pyte")
    output = Path(args.output).resolve()
    output.mkdir(parents=True, exist_ok=True)
    return run(str(Path(args.binary).resolve()), args.backend, output, pyte)


if __name__ == "__main__":
    sys.exit(main())
