#!/usr/bin/env python3
"""Execute existing release binaries with a distribution's extracted libc.

This does not install the runtime or change the host loader. It tests that
userspace on the current kernel, not the original distribution's kernel or
desktop. Extract trusted official distribution packages before running.
"""

import argparse
import datetime
import hashlib
import json
import os
from pathlib import Path
import platform
import pty
import re
import select
import shlex
import struct
import subprocess
import sys
import termios
import time
import fcntl


def sha256(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", required=True, type=Path)
    parser.add_argument("--binaries", required=True, type=Path)
    parser.add_argument("--loader", required=True, type=Path)
    parser.add_argument("--library-path", required=True, type=Path)
    parser.add_argument("--out", required=True, type=Path)
    parser.add_argument("--label", required=True)
    args = parser.parse_args()
    source, binaries = args.source.resolve(), args.binaries.resolve()
    loader, libraries = args.loader.resolve(), args.library_path.resolve()
    output = args.out.resolve()
    output.mkdir(parents=True, exist_ok=True)
    app = binaries / "likeedit"
    prefix = [str(loader), "--library-path", str(libraries)]
    report = {"label": args.label, "binary_sha256": sha256(app),
              "loader_sha256": sha256(loader), "host_kernel": platform.release(),
              "loader": str(loader), "library_path": str(libraries),
              "timestamp_utc": datetime.datetime.now(datetime.timezone.utc).isoformat(),
              "native_distribution_kernel": False, "results": []}
    report["c_runtime_sha256"] = sha256((libraries / "libc.so.6").resolve())
    wrapper = output / "run-likeedit"
    # An explicit ld.so invocation makes /proc/self/exe identify the loader.
    # Supply the real adjacent helper path only if a test has not supplied its
    # own helper. The delivered executable is never patched or rewritten.
    wrapper.write_text(
        "#!/bin/sh\n"
        "if [ -z \"${LIKEEDIT_HISTORY_GUI_SCRIPT+x}\" ]; then\n"
        "    LIKEEDIT_HISTORY_GUI_SCRIPT=" + shlex.quote(str(binaries / "likeedit_history.py")) + "\n"
        "    export LIKEEDIT_HISTORY_GUI_SCRIPT\n"
        "fi\nexec " + " ".join(shlex.quote(part) for part in prefix + [str(app)]) + ' "$@"\n',
        encoding="utf-8")
    wrapper.chmod(0o755)
    report["gui_helper_path_override_for_explicit_loader"] = True
    env = os.environ.copy()
    env["LIKEEDIT_HISTORY_FILE"] = str(output / "isolated-history.v1")
    with (output / "runtime-tests.log").open("w", encoding="utf-8") as log:
        def run(name, command, timeout=240):
            log.write("$ " + json.dumps([str(part) for part in command]) + "\n")
            log.flush()
            completed = subprocess.run([str(part) for part in command], cwd=str(output), env=env,
                                       stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                                       timeout=timeout)
            text = completed.stdout.decode("utf-8", "replace")
            log.write(text + "\nExit status: {}\n\n".format(completed.returncode))
            log.flush()
            report["results"].append({"name": name, "status": "pass" if not completed.returncode
                                       else "failed", "exit_code": completed.returncode,
                                       "output": text})
            if completed.returncode:
                (output / "runtime-tests.json").write_text(json.dumps(report, indent=2) + "\n")
                raise RuntimeError("Runtime test failed: " + name)
            return text

        listing = run("loader-list", prefix + ["--list", str(app)])
        if str(libraries / "libc.so.6") not in listing:
            raise RuntimeError("Loader did not select the requested C runtime")
        run("version", prefix + [str(app), "--version"])
        for name in ["Core", "Diff", "DiffDir", "History"]:
            run(name.lower(), prefix + [str(binaries / "tests" / ("LikeEdit" + name + "Tests"))])
        for script in ["test_cli.py", "pty_smoke.py", "pty_diff.py", "pty_history.py"]:
            run(script, [sys.executable, source / "tests" / script, wrapper])

        master, slave = pty.openpty()
        fcntl.ioctl(slave, termios.TIOCSWINSZ, struct.pack("HHHH", 24, 100, 0, 0))
        term_env = dict(env, TERM="xterm-256color", LC_ALL="C.UTF-8")
        process = subprocess.Popen([str(wrapper)], stdin=slave, stdout=slave, stderr=slave,
                                   env=term_env, start_new_session=True)
        received = bytearray()
        try:
            deadline = time.monotonic() + 8
            while time.monotonic() < deadline:
                if select.select([master], [], [], .1)[0]:
                    received.extend(os.read(master, 65536))
                plain = re.sub(rb"\x1b\[[0-9;?]*[A-Za-z]", b"", bytes(received))
                if b"LikeEdit [COMMAND]" in plain:
                    break
            else:
                raise RuntimeError("Memory-map probe did not reach editor command mode")
            maps = Path("/proc/{}/maps".format(process.pid)).read_text()
            selected = [line for line in maps.splitlines()
                        if str(libraries) in line or str(app) in line]
            if not any(str((libraries / "libc.so.6").resolve()) in line for line in selected):
                raise RuntimeError("Live process did not map the selected libc")
            (output / "live-process-maps.txt").write_text("\n".join(selected) + "\n")
            os.write(master, b":q\r")
            process.wait(timeout=8)
            if process.returncode:
                raise RuntimeError("Memory-map probe did not quit successfully")
            report["live_process_libc_verified"] = True
        finally:
            if process.poll() is None:
                process.kill()
                process.wait()
            os.close(master)
            os.close(slave)
    report["status"] = "passed with distribution loader/libc on the current host kernel"
    (output / "runtime-tests.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    print(args.label + ": all runtime and terminal tests passed")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
