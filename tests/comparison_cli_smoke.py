#!/usr/bin/env python3
"""Black-box -d checks against the compiled LikeEdit.Console frontend.

Uses only Python's standard library. Build the complete source with an embedded
source fingerprint first. This suite does not start or qualify native Windows UI.
"""
from __future__ import annotations

import argparse
import datetime
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import time
import traceback

ROOT = Path(__file__).resolve().parents[1]
SAMPLES = ROOT / "samples" / "comparison"


def file_hashes(paths: list[Path]) -> dict[str, str]:
    result = {}
    for path in paths:
        if path.is_file() and not path.is_symlink():
            result[str(path.resolve())] = hashlib.sha256(path.read_bytes()).hexdigest()
        elif path.is_dir() and not path.is_symlink():
            for child in sorted(path.rglob("*")):
                if child.is_file() and not child.is_symlink():
                    result[str(child.resolve())] = hashlib.sha256(child.read_bytes()).hexdigest()
    return result


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--framework", default="net10.0")
    parser.add_argument("--assembly", type=Path)
    parser.add_argument("--report", type=Path)
    args = parser.parse_args()
    assembly = (args.assembly or ROOT / "src/LikeEdit.Console/bin/Release" / args.framework / "LikeEdit.Console.dll").resolve()
    if not assembly.is_file():
        parser.error(f"Build the console project first: {assembly}")
    command = [args.dotnet, str(assembly)]
    info = subprocess.run(command + ["--build-info"], capture_output=True, text=True,
                          encoding="utf-8", timeout=20)
    if info.returncode != 0:
        raise RuntimeError("Cannot read compiled build information: " + info.stderr)
    build_info = json.loads(info.stdout)
    if not build_info.get("assemblyFingerprintsMatch") or not re.fullmatch(
            r"[0-9a-f]{64}", build_info.get("sourceFingerprint", "")):
        raise RuntimeError("The compiled assemblies have no matching source fingerprint.")

    expected = json.loads((SAMPLES / "expected-outcomes.json").read_text(encoding="utf-8"))
    for entry in expected["expectedLeafEntries"]:
        for side, folder in (("left", "before"), ("right", "after")):
            if side in entry:
                path = SAMPLES / folder / entry["relativePath"]
                assert path.stat().st_size == entry[side]["bytes"]
                assert hashlib.sha256(path.read_bytes()).hexdigest() == entry[side]["sha256"]
    sample_hashes = file_hashes([SAMPLES / "before", SAMPLES / "after"])
    results = []

    def invoke(arguments: list[str | Path], code: int, *, cwd: Path = ROOT,
               preserve: list[Path] | None = None) -> subprocess.CompletedProcess:
        before = file_hashes(preserve or [])
        completed = subprocess.run(command + [str(a) for a in arguments], cwd=cwd,
                                   stdin=subprocess.DEVNULL, capture_output=True,
                                   text=True, encoding="utf-8", timeout=30,
                                   env=dict(os.environ, DOTNET_CLI_TELEMETRY_OPTOUT="1"))
        assert completed.returncode == code, (
            f"Exit {completed.returncode}, expected {code}.\n"
            f"stdout:\n{completed.stdout}\nstderr:\n{completed.stderr}")
        assert before == file_hashes(preserve or []), "Comparison changed an input file."
        assert sample_hashes == file_hashes([SAMPLES / "before", SAMPLES / "after"]), "Comparison changed a packaged fixture."
        assert "\x1b" not in completed.stdout + completed.stderr, "Raw terminal escape was emitted."
        return completed

    def check(name: str, body) -> None:
        start = time.monotonic()
        try:
            body()
            result = {"name": name, "passed": True,
                      "elapsedMilliseconds": (time.monotonic() - start) * 1000, "error": None}
            print("PASS " + name)
        except Exception:
            result = {"name": name, "passed": False,
                      "elapsedMilliseconds": (time.monotonic() - start) * 1000,
                      "error": traceback.format_exc()}
            print("FAIL " + name + "\n" + result["error"])
        results.append(result)

    with tempfile.TemporaryDirectory(prefix="likeedit-comparison-cli-") as temporary:
        temporary = Path(temporary)

        def pair(name: str, left: bytes, right: bytes) -> tuple[Path, Path]:
            directory = temporary / name
            directory.mkdir()
            first, second = directory / "left.txt", directory / "right.txt"
            first.write_bytes(left)
            second.write_bytes(right)
            return first, second

        def compare_pair(paths: tuple[Path, Path], code: int):
            return invoke(["-d", *paths], code, preserve=list(paths))

        def changed_file():
            paths = (SAMPLES / "before/Program.cs", SAMPLES / "after/Program.cs")
            r = compare_pair(paths, 1)
            assert "--- " in r.stdout and "+++ " in r.stdout and "@@" in r.stdout
            assert re.search(r"^-.*retryCount = 3", r.stdout, re.MULTILINE)
            assert re.search(r"^\+.*retryCount = 5", r.stdout, re.MULTILINE)
            assert re.search(r"^\+.*Comparison complete", r.stdout, re.MULTILINE)
        check("CLI diff: changed source files emit actual removed and added lines", changed_file)

        def equal_file():
            r = compare_pair((SAMPLES / "before/notes.txt", SAMPLES / "after/notes.txt"), 0)
            assert "@@" not in r.stdout
        check("CLI diff: identical Unicode files return zero without change hunks", equal_file)

        def directory_samples():
            roots = [SAMPLES / "before", SAMPLES / "after"]
            r = invoke(["-d", *roots], 1, preserve=roots)
            observed = {}
            for line in r.stdout.splitlines():
                columns = line.split("\t")
                if len(columns) >= 2 and columns[0] in {"Equal", "Different", "LeftOnly", "RightOnly", "TypeConflict", "Skipped", "Error"}:
                    observed[columns[1].replace("\\", "/")] = columns[0]
            for entry in expected["expectedLeafEntries"]:
                assert observed.get(entry["relativePath"]) == entry["status"], (entry, observed)
        check("CLI diff: recursive sample directories report all ten leaf outcomes", directory_samples)

        def equal_directories():
            left, right = temporary / "same-left", temporary / "same-right"
            shutil.copytree(SAMPLES / "before", left)
            shutil.copytree(SAMPLES / "before", right)
            r = invoke(["-d", left, right], 0, preserve=[left, right])
            assert "Equal\t" in r.stdout
            assert not re.search(r"^(Different|LeftOnly|RightOnly|TypeConflict|Skipped|Error)\t", r.stdout, re.MULTILINE)
        check("CLI diff: equal directory trees return zero", equal_directories)

        def binary_different():
            r = compare_pair((SAMPLES / "before/assets/palette.bin", SAMPLES / "after/assets/palette.bin"), 1)
            assert "@@" not in r.stdout and "\0" not in r.stdout
            assert any(word in r.stdout.lower() for word in ("binary", "preview", "text"))
        check("CLI diff: equal-size binary differences have an explicit nontext result", binary_different)

        def binary_equal():
            r = compare_pair(pair("binary-equal", b"\0\x80\xff", b"\0\x80\xff"), 0)
            assert "@@" not in r.stdout
        check("CLI diff: identical binary bytes return zero", binary_equal)

        def empty_files():
            equal = compare_pair(pair("empty-equal", b"", b""), 0)
            assert "@@" not in equal.stdout
            changed = compare_pair(pair("empty-added", b"", b"alpha\n"), 1)
            assert "@@" in changed.stdout and re.search(r"^\+alpha$", changed.stdout, re.MULTILINE)
        check("CLI diff: empty files and insertion into an empty file are distinct", empty_files)

        def representation():
            r = compare_pair(pair("bom-only", b"same\n", b"\xef\xbb\xbfsame\n"), 1)
            assert "@@" not in r.stdout
            assert any(word in r.stdout.lower() for word in ("representation", "encoding", "bom"))
        check("CLI diff: BOM-only differences are reported even when text agrees", representation)

        def final_newline():
            r = compare_pair(pair("final-newline", b"last\n", b"last"), 1)
            assert "@@" in r.stdout and "No newline at end of file" in r.stdout
        check("CLI diff: missing final newline is visible in the report", final_newline)

        def arity():
            for operands in ([], ["one"], ["one", "two", "three"]):
                r = invoke(["-d", *operands], 2)
                assert r.stdout or r.stderr
        check("CLI diff: missing and extra operands are rejected", arity)

        def missing():
            r = invoke(["-d", temporary / "absent.txt", SAMPLES / "before/notes.txt"], 2)
            assert r.stdout or r.stderr
        check("CLI diff: missing input returns an error", missing)

        def mixed():
            r = invoke(["-d", SAMPLES / "before/notes.txt", SAMPLES / "after"], 2)
            assert r.stdout or r.stderr
        check("CLI diff: mixed file and directory roots are rejected", mixed)

        def unknown_option():
            r = invoke(["--not-an-option"], 2)
            assert "-d" in r.stdout + r.stderr
        check("CLI diff: unknown options include usage instead of opening a file", unknown_option)

        def paths_with_spaces():
            directory = temporary / "folder with spaces"
            directory.mkdir()
            left, right = directory / "left file.txt", directory / "right file.txt"
            left.write_bytes(b"old\n"); right.write_bytes(b"new\n")
            r = compare_pair((left, right), 1)
            assert "left file.txt" in r.stdout and "right file.txt" in r.stdout
        check("CLI diff: paths containing spaces are separate operands", paths_with_spaces)

        def hyphen_paths():
            directory = temporary / "hyphen-paths"
            directory.mkdir()
            left, right = directory / "-left.txt", directory / "-right.txt"
            left.write_bytes(b"old\n"); right.write_bytes(b"new\n")
            r = invoke(["-d", "--", left.name, right.name], 1, cwd=directory, preserve=[left, right])
            assert "-left.txt" in r.stdout and "-right.txt" in r.stdout
        check("CLI diff: option terminator accepts hyphen-prefixed file names", hyphen_paths)

        def control_characters():
            r = compare_pair(pair("controls", b"before\n", b"\x1b[31mRED\x1b[0m\x07\n"), 1)
            assert "RED" in r.stdout and "\x07" not in r.stdout
            assert "@@" in r.stdout
        check("CLI diff: source terminal-control characters are escaped", control_characters)

        def wide_unicode():
            left = "café नमस्ते\n".encode("utf-16-le")
            right = "café こんにちは\n".encode("utf-16-le")
            r = compare_pair(pair("wide-unicode", b"\xff\xfe" + left, b"\xff\xfe" + right), 1)
            assert "नमस्ते" in r.stdout and "こんにちは" in r.stdout and "@@" in r.stdout
        check("CLI diff: UTF-16 BOM text produces a Unicode line report", wide_unicode)

        def type_conflict():
            left, right = temporary / "type-left", temporary / "type-right"
            left.mkdir(); right.mkdir()
            (left / "entry").write_bytes(b"file\n")
            (right / "entry").mkdir()
            (right / "entry/child.txt").write_bytes(b"child\n")
            r = invoke(["-d", left, right], 1, preserve=[left, right])
            assert "TypeConflict\tentry" in r.stdout
        check("CLI diff: nested file-directory conflicts count as differences", type_conflict)

    passed = sum(result["passed"] for result in results)
    print(f"{passed}/{len(results)} comparison CLI scenarios passed")
    if args.report:
        args.report.parent.mkdir(parents=True, exist_ok=True)
        report = {
            "schemaVersion": 1, "suite": "LikeEdit.Comparison.Cli",
            "sourceFingerprint": build_info["sourceFingerprint"],
            "assemblyFingerprints": build_info.get("assemblyFingerprints", {}),
            "assemblyFingerprintsMatch": build_info["assemblyFingerprintsMatch"],
            "framework": build_info.get("framework", args.framework),
            "timestampUtc": datetime.datetime.now(datetime.timezone.utc).isoformat(),
            "environment": build_info.get("environment", {}),
            "total": len(results), "passed": passed,
            "failed": len(results) - passed, "skipped": 0,
            "assemblySha256": hashlib.sha256(assembly.read_bytes()).hexdigest(),
            "inputsUnchanged": sample_hashes == file_hashes([SAMPLES / "before", SAMPLES / "after"]),
            "results": results,
        }
        args.report.write_text(json.dumps(report, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    return 0 if passed == len(results) else 1


if __name__ == "__main__":
    raise SystemExit(main())
