#!/usr/bin/env python3
"""Build audited x64 distribution binaries with an explicitly selected Zig.

Host requirements: Python 3.8+, Zig with the requested targets, and GNU
binutils (readelf/objdump). This script never downloads a compiler or runtime.
It produces binaries and reproducible evidence; the project release process
creates archives separately. Windows executables are not executed on Unix.
"""

import argparse
import datetime
import hashlib
import json
import os
from pathlib import Path
import platform
import re
import shutil
import struct
import subprocess
import sys


TARGETS = {
    "windows10-x64": {
        "triple": "x86_64-windows-gnu", "suffix": ".exe", "windows": True,
        "intended_hosts": ["Windows 10 x64", "Windows 11 x64"],
    },
    "fedora22-x86_64": {
        "triple": "x86_64-linux-gnu.2.17", "suffix": "", "windows": False,
        "glibc_ceiling": [2, 17], "intended_hosts": ["Fedora 22 x86_64"],
    },
    "ubuntu22.04-x86_64": {
        "triple": "x86_64-linux-gnu.2.35", "suffix": "", "windows": False,
        "glibc_ceiling": [2, 35], "intended_hosts": ["Ubuntu 22.04 x86_64"],
    },
}
CORE = ["src/editor.c", "src/syntax.c", "src/platform.c", "src/history.c",
        "src/diff.c", "src/diff_dir.c"]
APP = ["src/main.c", "src/diff_ui.c", "src/history_window.c"]
TESTS = {"Core": "core", "Diff": "diff", "DiffDir": "diff_dir", "History": "history"}


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def execute(command, cwd, log, env=None, timeout=300):
    # subprocess gets an argument vector, never a shell string.
    log.write("$ " + json.dumps([str(part) for part in command]) + "\n")
    log.flush()
    result = subprocess.run([str(part) for part in command], cwd=str(cwd),
                            env=env, stdout=subprocess.PIPE,
                            stderr=subprocess.STDOUT, timeout=timeout)
    output = result.stdout.decode("utf-8", "replace")
    log.write(output + ("" if output.endswith("\n") else "\n"))
    log.write("Exit status: {}\n\n".format(result.returncode))
    log.flush()
    if result.returncode:
        raise RuntimeError("Command failed ({}): {}".format(result.returncode, command))
    return output


def audit(binary, spec, log):
    result = {"filename": binary.name, "size": binary.stat().st_size,
              "sha256": digest(binary)}
    result["file"] = execute(["file", binary], binary.parent, log).strip()
    if spec["windows"]:
        details = execute(["objdump", "-p", binary], binary.parent, log)
        result["imports"] = re.findall(r"DLL Name:\s*(\S+)", details)
        if not result["imports"]:
            raise RuntimeError("No imports could be read from PE executable")
        result["native_execution"] = "not performed by this cross-build script"
        if any("libgcc" in item.lower() or "libwinpthread" in item.lower()
               for item in result["imports"]):
            raise RuntimeError("Unpackaged compiler DLL dependency")
        # Inspect ASLR and NX flags; missing flags are build failures.
        if "DYNAMIC_BASE" not in details or "NX_COMPAT" not in details:
            raise RuntimeError("PE executable is missing ASLR/NX flags")
        result["aslr"] = True
        result["nx"] = True
    else:
        details = execute(["readelf", "--wide", "--dynamic", binary], binary.parent, log)
        versions = execute(["readelf", "--wide", "--version-info", binary], binary.parent, log)
        headers = execute(["readelf", "--wide", "--program-headers", binary], binary.parent, log)
        result["needed"] = re.findall(r"Shared library: \[([^]]+)\]", details)
        found = sorted(set(tuple(int(part) for part in item.split("."))
                           for item in re.findall(r"GLIBC_([0-9.]+)", versions)))
        ceiling = tuple(spec["glibc_ceiling"])
        if not found or any(value > ceiling for value in found):
            raise RuntimeError("GLIBC symbol version exceeds selected target baseline")
        if result["needed"] != ["libc.so.6"]:
            raise RuntimeError("Unexpected dynamic dependency: {}".format(result["needed"]))
        if "ld-linux-x86-64.so.2" not in headers:
            raise RuntimeError("Unexpected ELF dynamic loader")
        result["glibc_versions"] = [".".join(map(str, item)) for item in found]
        result["glibc_maximum_required"] = ".".join(map(str, found[-1]))
        result["interpreter"] = "/lib64/ld-linux-x86-64.so.2"
        result["baseline_cpu"] = "x86_64 baseline (Zig -mcpu=baseline)"
        result["pie"] = "(Position-Independent Executable file)" in execute(
            ["readelf", "--file-header", binary], binary.parent, log)
        if not result["pie"] or "GNU_RELRO" not in headers or "BIND_NOW" not in details:
            raise RuntimeError("Missing PIE/RELRO/immediate binding")
        result["relro"] = "full"
    return result


def audit_manifest(binary, expected_path):
    """Read RT_MANIFEST/ID 1 from the PE resource tree, not a text search."""
    data = binary.read_bytes()
    pe = struct.unpack_from("<I", data, 0x3C)[0]
    if data[pe:pe+4] != b"PE\0\0":
        raise RuntimeError("Invalid PE signature")
    count = struct.unpack_from("<H", data, pe+6)[0]
    optional_size = struct.unpack_from("<H", data, pe+20)[0]
    optional = pe+24
    if struct.unpack_from("<H", data, optional)[0] != 0x20B:
        raise RuntimeError("Expected a PE32+ executable")
    resource_rva, _resource_size = struct.unpack_from("<II", data, optional+112+16)
    sections = optional+optional_size

    def file_offset(rva):
        for index in range(count):
            size, address, raw_size, raw = struct.unpack_from("<IIII", data, sections+index*40+8)
            if address <= rva < address+max(size, raw_size):
                return raw+rva-address
        raise RuntimeError("PE resource RVA is outside file sections")

    root = file_offset(resource_rva)

    def entries(relative):
        offset = root+relative
        names, ids = struct.unpack_from("<HH", data, offset+12)
        return [struct.unpack_from("<II", data, offset+16+index*8)
                for index in range(names+ids)]

    def directory(parent, identifier):
        matches = [entry for key, entry in entries(parent) if key == identifier]
        if len(matches) != 1 or not matches[0] & 0x80000000:
            raise RuntimeError("Expected PE manifest resource directory")
        return matches[0] & 0x7FFFFFFF

    language_entries = entries(directory(directory(0, 24), 1))
    if len(language_entries) != 1 or language_entries[0][1] & 0x80000000:
        raise RuntimeError("Expected exactly one manifest language/data entry")
    language, location = language_entries[0]
    rva, length = struct.unpack_from("<II", data, root+location)
    payload = data[file_offset(rva):file_offset(rva)+length]
    if payload != expected_path.read_bytes():
        raise RuntimeError("Embedded PE manifest does not match current source")
    return {"type": 24, "id": 1, "language": language, "bytes": length,
            "sha256": hashlib.sha256(payload).hexdigest(), "exact_source_match": True}


def build_target(name, spec, args, source, destination, zig, version):
    output = destination / name
    output.mkdir(parents=True, exist_ok=True)
    (output / "tests").mkdir(exist_ok=True)
    report = {"target": name, "intended_hosts": spec["intended_hosts"],
              "compiler": "Zig " + version.strip(), "triple": spec["triple"],
              "cpu": "baseline", "build_host": platform.platform(),
              "native_target_os_tested": False,
              "timestamp_utc": datetime.datetime.now(datetime.timezone.utc).isoformat(),
              "binaries": [], "tests": [], "backend": "native Win32" if spec["windows"]
              else "built-in POSIX terminal (ncurses/LikeConio source options retained)"}
    compiled = list(CORE) + list(APP) + (["src/compat_win32.c"] if spec["windows"]
                                        else ["src/compat_conio.c"])
    report["source_sha256"] = {item: digest(source / item) for item in compiled}
    report["header_sha256"] = {str(item.relative_to(source)): digest(item)
                               for item in sorted((source / "include").glob("*.h"))}
    log_path = output / "build-audit.log"
    with log_path.open("w", encoding="utf-8") as log:
        flags = [zig, "cc", "-target", spec["triple"], "-mcpu=baseline", "-std=c11",
                 "-O2", "-g", "-Wall", "-Wextra", "-Wpedantic", "-Werror", "-Iinclude"]
        libraries = []
        resource = []
        if spec["windows"]:
            # Zig/MinGW defines _WIN32_WINNT for its target. Source files also
            # supply a guarded Windows 10 value for other compilers.
            flags += ["-DUNICODE", "-D_UNICODE"]
            libraries = ["-lshell32", "-ladvapi32", "-lcomctl32", "-luser32", "-lgdi32"]
            shutil.copyfile(source / "windows/LikeEdit.manifest", output / "LikeEdit.manifest")
            (output / "LikeEdit.rc").write_text('1 24 "LikeEdit.manifest"\n', encoding="ascii")
            execute([zig, "rc", "/fo", "LikeEdit.res", "LikeEdit.rc"], output, log)
            resource = [str(output / "LikeEdit.res")]
            report["manifest_sha256"] = digest(source / "windows/LikeEdit.manifest")
        else:
            flags += ["-D_FILE_OFFSET_BITS=64", "-fPIE", "-pie", "-Wl,-z,relro,-z,now"]
        app = output / ("likeedit" + spec["suffix"])
        execute(flags + compiled + resource + libraries + ["-o", app], source, log)
        report["binaries"].append(audit(app, spec, log))
        if spec["windows"]:
            report["manifest_resource"] = audit_manifest(app, source / "windows/LikeEdit.manifest")
        shutil.copyfile(source / "ui/history_window.py", output / "likeedit_history.py")
        report["history_helper_sha256"] = digest(output / "likeedit_history.py")
        for title, suffix in TESTS.items():
            binary = output / "tests" / ("LikeEdit" + title + "Tests" + spec["suffix"])
            execute(flags + ["tests/test_" + suffix + ".c"] + CORE + libraries +
                    ["-o", binary], source, log)
            report["binaries"].append(audit(binary, spec, log))
            if not spec["windows"] and platform.system() == "Linux" and platform.machine() == "x86_64":
                text = execute([binary], output, log, timeout=180)
                report["tests"].append({"name": suffix, "result": "pass", "output": text,
                                        "environment": "build host kernel and libc"})
        if not spec["windows"] and platform.system() == "Linux" and platform.machine() == "x86_64":
            execute([app, "--version"], output, log)
            if args.run_terminal_tests:
                for script in ["test_cli.py", "pty_smoke.py", "pty_diff.py", "pty_history.py"]:
                    text = execute([sys.executable, source / "tests" / script, app], output,
                                   log, timeout=240)
                    report["tests"].append({"name": script, "result": "pass", "output": text,
                                            "environment": "build host kernel and libc"})
        if spec["windows"]:
            report["status"] = "cross-compiled and imports audited; native Windows execution pending"
        else:
            report["status"] = "target ABI audited and tests passed on build host; target OS qualification pending"
    (output / "build-audit.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, default=Path(__file__).resolve().parent.parent)
    parser.add_argument("--out", type=Path, required=True, help="Output directory outside the source tree")
    parser.add_argument("--zig", default=os.environ.get("ZIG", "zig"), help="Zig executable path or PATH name")
    parser.add_argument("--targets", nargs="+", choices=list(TARGETS), default=list(TARGETS))
    parser.add_argument("--run-terminal-tests", action="store_true")
    args = parser.parse_args()
    source, destination = args.source.resolve(), args.out.resolve()
    zig = shutil.which(args.zig)
    if not zig:
        parser.error("Zig executable not found; set --zig or ZIG")
    if source == destination or source in destination.parents:
        parser.error("Use an output directory outside the source tree")
    for tool in ["file", "readelf", "objdump"]:
        if not shutil.which(tool):
            parser.error("Required audit tool is unavailable: " + tool)
    version = subprocess.check_output([zig, "version"], text=True)
    destination.mkdir(parents=True, exist_ok=True)
    reports = []
    for name in args.targets:
        print("Building {} ({})".format(name, TARGETS[name]["triple"]), flush=True)
        reports.append(build_target(name, TARGETS[name], args, source, destination, zig, version))
        print("Built and audited " + name, flush=True)
    (destination / "build-summary.json").write_text(json.dumps(reports, indent=2) + "\n", encoding="utf-8")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
