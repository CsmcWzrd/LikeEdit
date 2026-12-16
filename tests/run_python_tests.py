#!/usr/bin/env python3
"""Run the Python tests available on this interpreter (Python 3.4+)."""
import os
import subprocess
import sys


def main():
    if len(sys.argv) != 2:
        print("usage: run_python_tests.py /path/to/likeedit", file=sys.stderr)
        return 2
    if sys.version_info < (3, 4):
        print("Python test runner requires Python 3.4 or later", file=sys.stderr)
        return 2
    root = os.path.dirname(os.path.abspath(__file__))
    binary = os.path.abspath(sys.argv[1])
    groups = [("test_history_python34.py", [])]
    modern = sys.version_info >= (3, 8)
    if modern:
        groups.extend([
            ("test_cli.py", [binary]),
            ("test_history_gui.py", ["--headless"]),
            ("test_history_gui.py", ["--require-display"]),
        ])
        if os.name == "posix":
            groups.extend([(name, [binary]) for name in
                           ("pty_smoke.py", "pty_diff.py", "pty_history.py")])
    failures = 0
    for name, arguments in groups:
        print("Running {0} {1}".format(name, " ".join(arguments)))
        sys.stdout.flush()
        result = subprocess.call([sys.executable, os.path.join(root, name)] + arguments)
        if result == 77:
            print("SKIP: {0} requires a desktop display".format(name))
        elif result:
            failures += 1
    if not modern:
        print("SKIP: full CLI/PTY/GUI-model suites require Python 3.8+; "
              "the Python 3.4 history compatibility suite was executed.")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
