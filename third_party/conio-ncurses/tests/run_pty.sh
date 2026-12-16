#!/bin/sh
set -eu
: "${PYTHON:=python3}"
"$PYTHON" "$srcdir/tests/run_pty.py" ./conio_smoke
