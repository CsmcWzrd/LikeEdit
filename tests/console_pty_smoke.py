#!/usr/bin/env python3
"""Black-box terminal checks against the compiled console frontend (Unix PTY required).

Usage:
    python3 tests/console_pty_smoke.py [--dotnet /path/to/dotnet] [--framework net8.0]
Build src/LikeEdit.Console in Release first. Uses only the Python standard library.
The tests drive real Console.ReadKey input, then inspect actual saved UTF-8 files.
"""
from __future__ import annotations

import argparse
import errno
import fcntl
import json
import os
from pathlib import Path
import pty
import re
import select
import struct
import subprocess
import tempfile
import termios
import time
import datetime
import traceback

ROOT = Path(__file__).resolve().parents[1]


class Terminal:
    def __init__(self, command: list[str], *paths: Path):
        self.master, slave = pty.openpty()
        fcntl.ioctl(slave, termios.TIOCSWINSZ, struct.pack('HHHH', 26, 100, 0, 0))
        env = dict(os.environ, TERM='xterm-256color', DOTNET_CLI_TELEMETRY_OPTOUT='1')
        self.proc = subprocess.Popen(command + [str(p) for p in paths], stdin=slave, stdout=slave,
                                     stderr=slave, env=env, start_new_session=True)
        os.close(slave)
        self.output = bytearray()
        self.read_until(b'\x1b[?1049h', timeout=10)
        self.drain(.15)

    def drain(self, duration: float = .1):
        until = time.monotonic() + duration
        while time.monotonic() < until:
            ready, _, _ = select.select([self.master], [], [], max(0, until - time.monotonic()))
            if not ready:
                return
            try:
                data = os.read(self.master, 65536)
            except OSError as ex:
                if ex.errno == errno.EIO:
                    return
                raise
            if not data:
                return
            self.output.extend(data)

    def send(self, value: str | bytes, delay: float = .12):
        if isinstance(value, str):
            value = value.encode('utf-8')
        os.write(self.master, value)
        self.drain(delay)

    def escape(self, count: int = 1):
        for _ in range(count):
            self.send(b'\x1b', .15)

    def read_until(self, needle: bytes, timeout: float = 5):
        end = time.monotonic() + timeout
        while needle not in self.output and time.monotonic() < end:
            self.drain(.1)
        assert needle in self.output, f'Missing terminal output: {needle!r}; exit={self.proc.poll()}'

    def finish(self):
        end = time.monotonic() + 5
        while self.proc.poll() is None and time.monotonic() < end:
            self.drain(.1)
        assert self.proc.poll() == 0, f'Terminal did not exit successfully: {self.proc.poll()}'
        self.drain(.1)
        assert b'\x1b[?1049l' in self.output, 'Alternate screen was not restored'
        assert b'\x1b[?25h' in self.output, 'Cursor visibility was not restored'

    def close(self):
        if self.proc.poll() is None:
            self.proc.kill()
            self.proc.wait(timeout=5)
        os.close(self.master)

    def __enter__(self):
        return self

    def __exit__(self, *unused):
        self.close()


SCENARIOS = [
    'Redirected --help exits successfully',
    'Redirected editing is rejected clearly',
    'Insert, :w, keyword colors, four-Escape exit, terminal restoration',
    'Dirty four-Escape quit guard preserves data until Ctrl+S',
    'Multiple buffers, bottom-half picker, automatic insert, isolated saved text',
    'UTF-8 typing preserves accented, supplementary and combining characters',
    'Source terminal-control sequences are rendered safely and bytes remain unchanged',
    'Failed :wq keeps unsaved buffer alive; explicit :q! exits',
]


class ScenarioRecorder(list):
    def __init__(self):
        super().__init__()
        self.results = []
        self.started = time.monotonic()

    def append(self, name):
        elapsed = (time.monotonic() - self.started) * 1000
        super().append(name)
        self.results.append({'name': name, 'passed': True, 'elapsedMilliseconds': elapsed, 'error': None})
        self.started = time.monotonic()


def run(command: list[str], passed: ScenarioRecorder) -> list[str]:
    help_result = subprocess.run(command + ['--help'], capture_output=True, text=True, timeout=10)
    assert help_result.returncode == 0 and 'LikeEdit' in help_result.stdout
    passed.append('Redirected --help exits successfully')
    redirected = subprocess.run(command, input='', capture_output=True, text=True, timeout=10)
    assert redirected.returncode == 2 and 'interactive terminal' in redirected.stderr
    passed.append('Redirected editing is rejected clearly')

    with tempfile.TemporaryDirectory(prefix='likeedit-pty-') as tmp:
        tmp = Path(tmp)
        new_file = tmp / 'created.cs'
        with Terminal(command) as terminal:
            terminal.send('ipublic class Demo { }')
            terminal.escape()
            terminal.send(f':w {new_file}\r', .35)
            terminal.read_until(b'Saved created.cs')
            terminal.escape(4)
            terminal.finish()
            assert new_file.read_text(encoding='utf-8') == 'public class Demo { }'
            assert b'\x1b[38;2;198;145;237m' in terminal.output, 'Keyword highlighting was not rendered'
        passed.append('Insert, :w, keyword colors, four-Escape exit, terminal restoration')

        dirty = tmp / 'dirty.txt'
        dirty.write_text('original', encoding='utf-8')
        with Terminal(command, dirty) as terminal:
            terminal.send('iX')
            terminal.escape(4)
            terminal.read_until(b'Unsaved changes')
            assert terminal.proc.poll() is None
            assert dirty.read_text(encoding='utf-8') == 'original'
            terminal.send(b'\x13', .3)  # Ctrl+S
            terminal.escape(4)
            terminal.finish()
            assert dirty.read_text(encoding='utf-8') == 'Xoriginal'
        passed.append('Dirty four-Escape quit guard preserves data until Ctrl+S')

        first, second = tmp / 'first.cs', tmp / 'second.py'
        first.write_text('first', encoding='utf-8')
        second.write_text('second', encoding='utf-8')
        with Terminal(command, first, second) as terminal:
            terminal.send('iA')
            terminal.escape()
            terminal.send(b'\x14')  # Ctrl+T
            terminal.read_until(b'Open buffers')
            terminal.send('j\rB')  # Pick second, enters Insert mode automatically.
            terminal.send(b'\x13', .25)
            terminal.escape()
            terminal.send(':bp\r')
            terminal.send(b'\x13', .25)
            terminal.escape(4)
            terminal.finish()
            assert first.read_text(encoding='utf-8') == 'Afirst'
            assert second.read_text(encoding='utf-8') == 'Bsecond'
        passed.append('Multiple buffers, bottom-half picker, automatic insert, isolated saved text')

        unicode_file = tmp / 'unicode.txt'
        with Terminal(command) as terminal:
            terminal.send('iHello café 😀 e\u0301', .4)
            terminal.escape()
            terminal.send(f':w {unicode_file}\r', .3)
            terminal.escape(4)
            terminal.finish()
            assert unicode_file.read_text(encoding='utf-8') == 'Hello café 😀 e\u0301'
        passed.append('UTF-8 typing preserves accented, supplementary and combining characters')

        malicious = tmp / 'controls.txt'
        payload = 'before\x1b]0;UNTRUSTED_TITLE\x07after\x1b[999;999H'
        malicious.write_text(payload, encoding='utf-8')
        with Terminal(command, malicious) as terminal:
            terminal.escape(4)
            terminal.finish()
            assert b'\x1b]0;UNTRUSTED_TITLE' not in terminal.output
            assert b'\x1b[999;999H' not in terminal.output
            plain_output = re.sub(rb'\x1b\[[0-?]*[ -/]*[@-~]', b'', terminal.output)
            assert b'UNTRUSTED_TITLE' in plain_output
            assert malicious.read_text(encoding='utf-8') == payload
        passed.append('Source terminal-control sequences are rendered safely and bytes remain unchanged')

        failed = tmp / 'save-fails.txt'
        failed.write_text('saved', encoding='utf-8')
        with Terminal(command, failed) as terminal:
            terminal.send('iX')
            terminal.escape()
            terminal.send(f':wq {tmp / "missing-directory" / "file.txt"}\r', .35)
            terminal.read_until(b'File operation failed')
            assert terminal.proc.poll() is None, 'Failed :wq lost the running editor'
            assert failed.read_text(encoding='utf-8') == 'saved'
            terminal.send(':q!\r')
            terminal.finish()
        passed.append('Failed :wq keeps unsaved buffer alive; explicit :q! exits')

    return passed


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--dotnet', default='dotnet')
    parser.add_argument('--framework', default='net8.0')
    parser.add_argument('--assembly', type=Path, help='Use an explicit compiled LikeEdit.Console.dll path')
    parser.add_argument('--report', type=Path)
    args = parser.parse_args()
    dll = args.assembly or ROOT / 'src' / 'LikeEdit.Console' / 'bin' / 'Release' / args.framework / 'LikeEdit.Console.dll'
    if not dll.is_file():
        parser.error(f'Build the console project in Release first: {dll}')
    command = [args.dotnet, str(dll)]
    info_result = subprocess.run(command + ['--build-info'], capture_output=True, text=True, timeout=10)
    if info_result.returncode != 0:
        raise RuntimeError('The console build-information command failed: ' + info_result.stderr)
    build_info = json.loads(info_result.stdout)
    recorder = ScenarioRecorder()
    failure = None
    try:
        run(command, recorder)
    except Exception:
        failure = traceback.format_exc()
        name = SCENARIOS[len(recorder)] if len(recorder) < len(SCENARIOS) else 'Unexpected terminal test failure'
        recorder.results.append({'name': name, 'passed': False,
            'elapsedMilliseconds': (time.monotonic() - recorder.started) * 1000, 'error': failure})
    for name in recorder:
        print(f'PASS {name}')
    if failure:
        print(failure)
    print(f'{len(recorder)}/{len(SCENARIOS)} terminal scenarios passed')
    if args.report:
        args.report.parent.mkdir(parents=True, exist_ok=True)
        report = {
            'schemaVersion': 1, 'suite': 'LikeEdit.Console.Pty',
            'sourceFingerprint': build_info.get('sourceFingerprint', ''),
            'assemblyFingerprints': build_info.get('assemblyFingerprints', {}),
            'assemblyFingerprintsMatch': build_info.get('assemblyFingerprintsMatch', False),
            'framework': build_info.get('framework', args.framework),
            'timestampUtc': datetime.datetime.now(datetime.timezone.utc).isoformat(),
            'environment': build_info.get('environment', {}),
            'total': len(SCENARIOS), 'passed': len(recorder), 'failed': int(failure is not None),
            'skipped': max(0, len(SCENARIOS) - len(recorder) - int(failure is not None)),
            'results': recorder.results,
        }
        args.report.write_text(json.dumps(report, indent=2) + '\n', encoding='utf-8')
    if failure:
        raise SystemExit(1)


if __name__ == '__main__':
    main()
