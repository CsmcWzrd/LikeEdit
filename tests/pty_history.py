#!/usr/bin/env python3
"""Exercise persisted history, correct-file selection, new tabs, and mouse UI.

GUI bridge tests use a deterministic protocol helper, not a desktop GUI.
The separate test_history_gui.py suite covers the actual Tk view when a
display is available. All state here is isolated inside temporary directories.
"""
import errno
import fcntl
import os
from pathlib import Path
import pty
import re
import select
import struct
import subprocess
import sys
import tempfile
import termios
import time
import unittest
import zlib

BINARY = str(Path(sys.argv.pop(1)).resolve())


def history_paths(path):
    data = path.read_bytes()
    magic, version, count, size = struct.unpack_from('<8sIIQ', data)
    assert magic == b'LEHIST1\0' and version == 1 and count <= 8192
    assert len(data) == 24 + size + 4
    assert zlib.crc32(data[:-4]) == struct.unpack_from('<I', data, len(data)-4)[0]
    offset, paths = 24, []
    for _ in range(count):
        length, _when = struct.unpack_from('<IQ', data, offset)
        offset += 12
        paths.append(data[offset:offset+length].decode('utf-8'))
        offset += length
    assert offset == len(data)-4
    return paths


class Terminal:
    def __init__(self, store, *paths, extra_env=None):
        self.master, self.slave = pty.openpty()
        fcntl.ioctl(self.slave, termios.TIOCSWINSZ, struct.pack('HHHH', 28, 140, 0, 0))
        self.before = termios.tcgetattr(self.slave)
        env = os.environ.copy()
        env.update(TERM='xterm-256color', LIKEEDIT_HISTORY_FILE=str(store))
        env['LC_ALL'] = 'en_US.UTF-8' if sys.platform == 'darwin' or 'bsd' in sys.platform else 'C.UTF-8'
        if extra_env:
            env.update(extra_env)
        self.output = bytearray()
        self.process = subprocess.Popen([BINARY, *map(str, paths)], stdin=self.slave,
                                        stdout=self.slave, stderr=self.slave, env=env,
                                        start_new_session=True)
        try:
            self.wait_for(b'LikeEdit [COMMAND]')
        except Exception:
            self.close()
            raise

    def drain(self, duration=.08):
        end = time.monotonic() + duration
        while time.monotonic() < end:
            ready, _, _ = select.select([self.master], [], [], min(.02, max(0, end-time.monotonic())))
            if ready:
                try:
                    chunk = os.read(self.master, 65536)
                    if not chunk:
                        break
                    self.output.extend(chunk)
                except OSError as e:
                    if e.errno != errno.EIO:
                        raise
                    break

    def plain(self, start=0):
        return re.sub(rb'\x1b\[[0-9;?]*[A-Za-z]', b'', bytes(self.output[start:]))

    def wait_for(self, marker, start=0, timeout=6):
        end = time.monotonic()+timeout
        while marker not in self.plain(start) and time.monotonic() < end:
            self.drain(.04)
        if marker not in self.plain(start):
            raise AssertionError(f'missing {marker!r}; exit={self.process.poll()}; tail={self.plain(start)[-1000:]!r}')

    def send(self, keys, duration=.08):
        offset = len(self.output)
        os.write(self.master, keys)
        self.drain(duration)
        return offset

    def command(self, text):
        self.send(b'\x1b', .09)
        return self.send(b':' + text.encode() + b'\r')

    def quit(self, force=False):
        self.command('q!' if force else 'q')
        end = time.monotonic()+5
        while self.process.poll() is None and time.monotonic() < end:
            self.drain(.04)
        assert self.process.poll() == 0, (self.process.poll(), self.plain()[-1000:])
        assert termios.tcgetattr(self.slave) == self.before, 'terminal modes not restored'
        assert b'\x1b[?1000l' in self.output and b'\x1b[?1006l' in self.output

    def close(self):
        if self.process.poll() is None:
            self.process.kill()
            self.process.wait(timeout=3)
        os.close(self.master)
        os.close(self.slave)


class HistoryPTY(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory(prefix='le-history-pty-')
        self.root = Path(self.tmp.name)
        (self.root/'left').mkdir()
        (self.root/'right').mkdir()
        self.a = self.root/'left'/'same.c'
        self.b = self.root/'right'/'same.c'
        self.a.write_text('left original\n')
        self.b.write_text('right original\n')
        self.store = self.root/'state'/'history.v1'
        self.terminals = []

    def tearDown(self):
        for terminal in self.terminals:
            terminal.close()
        self.tmp.cleanup()

    def start(self, *paths, **kw):
        terminal = Terminal(self.store, *paths, **kw)
        self.terminals.append(terminal)
        return terminal

    def seed(self):
        terminal = self.start(self.a, self.b)
        terminal.quit()
        self.assertEqual(history_paths(self.store), [str(self.b), str(self.a)])

    def test_new_tab_keeps_existing_unsaved_buffer(self):
        t = self.start(self.a, self.b)
        t.send(b'iU')  # unsaved right-hand original tab
        start = t.command('history text')
        t.wait_for(b'HISTORY | 2 / 8192', start)
        start = t.send(b'\r')
        t.wait_for(b'Opened history file in new tab 3', start)
        t.send(b'N\x13')  # new disk snapshot, in EDIT mode
        self.assertEqual(self.b.read_text(), 'Nright original\n')
        t.send(b'\x1b[18~')  # F7 returns to independent, still-dirty old tab
        t.send(b'\x13')
        self.assertEqual(self.b.read_text(), 'Uright original\n')
        self.assertEqual(self.a.read_text(), 'left original\n')
        t.quit()
        self.assertEqual(history_paths(self.store), [str(self.b), str(self.a)])

    def test_double_click_full_path_with_identical_basenames(self):
        t = self.start(self.a, self.b)
        t.command('history text')
        # Row 4 is MRU b; row 5 is a. Press/release twice opens a new tab.
        click = b'\x1b[<0;16;5M\x1b[<0;16;5m'
        start = t.send(click, .03)
        t.send(click, .10)
        t.wait_for(b'Opened history file in new tab 3', start)
        t.send(b'H\x13')
        self.assertEqual(self.a.read_text(), 'Hleft original\n')
        self.assertEqual(self.b.read_text(), 'right original\n')
        # Mouse selects the original second tab without inserting escape text.
        t.send(b'\x1b[<0;32;1M\x1b[<0;32;1m')
        t.send(b'R\x13')
        self.assertEqual(self.b.read_text(), 'Rright original\n')
        t.quit()

    def test_persistence_across_processes_and_mru_dedup(self):
        self.seed()
        t = self.start()
        t.command('history text')
        t.send(b'j\r')  # older a becomes newest after opening
        t.wait_for(b'Opened history file in new tab 2')
        t.send(b'P\x13')
        t.quit()
        self.assertEqual(self.a.read_text(), 'Pleft original\n')
        self.assertEqual(history_paths(self.store), [str(self.a), str(self.b)])

    def test_clear_is_immediate_and_preserves_tabs(self):
        t = self.start(self.a, self.b)
        t.send(b'iU')
        start = t.command('History clear')
        t.wait_for(b'History cleared (0 / 8192 files)', start)
        self.assertEqual(history_paths(self.store), [])
        start = t.command('history text')
        t.wait_for(b'HISTORY | 0 / 8192', start)
        t.send(b'\x1b')
        t.command('q')
        t.wait_for(b'Unsaved changes; use :q! to discard')
        t.quit(force=True)
        self.assertEqual(history_paths(self.store), [])
        self.assertEqual(self.b.read_text(), 'right original\n')

    def test_missing_entry_does_not_create_empty_tab(self):
        self.seed()
        self.b.unlink()
        t = self.start()
        t.command('history text')
        start = t.send(b'\r')
        t.wait_for(b'History file is unavailable', start)
        self.assertNotIn(b'Opened history file', t.plain(start))
        self.assertFalse(self.b.exists())
        t.quit()

    def test_gui_bridge_selection_opens_original_snapshot_index(self):
        self.seed()
        helper = self.root/'chosen.py'
        helper.write_text("import struct,sys\nsys.stdout.buffer.write(struct.pack('<I', 2))\n")
        t = self.start(extra_env={'LIKEEDIT_HISTORY_GUI_SCRIPT': str(helper),
                                  'LIKEEDIT_HISTORY_GUI_PYTHON': sys.executable})
        start = t.command('history')
        t.wait_for(b'Opened history file in new tab 2', start)
        t.send(b'G\x13')
        t.quit()
        self.assertEqual(self.a.read_text(), 'Gleft original\n')
        self.assertEqual(self.b.read_text(), 'right original\n')

    def test_invalid_gui_response_falls_back_to_terminal(self):
        self.seed()
        helper = self.root/'invalid.py'
        helper.write_text("import struct,sys\nsys.stdout.buffer.write(struct.pack('<I', 8193))\n")
        t = self.start(extra_env={'LIKEEDIT_HISTORY_GUI_SCRIPT': str(helper),
                                  'LIKEEDIT_HISTORY_GUI_PYTHON': sys.executable})
        start = t.command('history')
        t.wait_for(b'History GUI unavailable; terminal list shown.', start)
        t.wait_for(b'HISTORY | 2 / 8192', start)
        self.assertNotIn(b'Opened history file', t.plain(start))
        t.send(b'\r')
        t.wait_for(b'Opened history file in new tab 2')
        t.quit()

    def test_corrupt_history_can_be_explicitly_cleared(self):
        self.store.parent.mkdir()
        self.store.write_bytes(b'broken history')
        t = self.start(self.a)
        t.command('history text')
        t.wait_for(b'use :history clear to reset')
        start = t.command('history clear')
        t.wait_for(b'History cleared (0 / 8192 files)', start)
        t.quit()
        self.assertEqual(history_paths(self.store), [])

    def test_file_diff_remembers_inputs_directory_scan_does_not(self):
        env = dict(os.environ, LIKEEDIT_HISTORY_FILE=str(self.store))
        result = subprocess.run([BINARY, '-d', str(self.a), str(self.b)], env=env,
                                capture_output=True, timeout=8)
        self.assertEqual(result.returncode, 1, result.stderr)
        self.assertEqual(history_paths(self.store), [str(self.b), str(self.a)])
        self.store.unlink()
        result = subprocess.run([BINARY, '-d', str(self.a.parent), str(self.b.parent)],
                                env=env, capture_output=True, timeout=8)
        self.assertEqual(result.returncode, 1, result.stderr)
        self.assertFalse(self.store.exists())


if __name__ == '__main__':
    unittest.main(verbosity=2)
