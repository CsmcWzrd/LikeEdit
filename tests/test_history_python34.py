#!/usr/bin/env python3
"""Exercise the shipped history helper on Python 3.4 and newer runtimes.

This test itself deliberately uses Python 3.4 syntax and standard-library APIs.
Run with an actual older interpreter to check runtime compatibility. Desktop
interaction is skipped explicitly when Tk or a display is unavailable.
"""
import os
from pathlib import Path
import runpy
import shutil
import struct
import subprocess
import sys
import tempfile
import time
import unittest
import zlib

HELPER = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))),
                      "ui", "history_window.py")
GUI = runpy.run_path(HELPER, run_name="likeedit_history_compatibility")


def encode_records(records):
    records = list(records)
    payload = bytearray()
    for pathname, timestamp in records:
        raw = pathname.encode("utf-8")
        payload.extend(struct.pack("<IQ", len(raw), timestamp))
        payload.extend(raw)
    data = struct.pack("<8sIIQ", b"LEHIST1\0", 1, len(records), len(payload)) + payload
    return data + struct.pack("<I", zlib.crc32(data) & 0xffffffff)


class HistoryRuntimeTests(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.mkdtemp(prefix="likeedit-python34-")

    def tearDown(self):
        shutil.rmtree(self.directory)

    def snapshot(self, records):
        path = os.path.join(self.directory, "snapshot.bin")
        with open(path, "wb") as stream:
            stream.write(encode_records(records))
        return path

    def test_full_snapshot_with_unicode_and_pathlib_argument(self):
        records = [(os.path.join(self.directory, "caf\u00e9-{0:05d}.c".format(i)), 8192 - i)
                   for i in range(8192)]
        entries = GUI["read_snapshot"](Path(self.snapshot(records)))
        self.assertEqual(len(entries), 8192)
        self.assertEqual((entries[-1].path, entries[-1].last_opened), records[-1])
        model = GUI["HistoryModel"](entries)
        self.assertEqual(model.matching_indices("CAF\u00c9-08191.C"), (8191,))
        self.assertEqual(model.entry_for_item("8192"), (8191, entries[-1]))

    def test_byte_filename_and_snapshot_checksum(self):
        path = self.snapshot([(os.path.join(self.directory, "main.c"), 1)])
        self.assertEqual(len(GUI["read_snapshot"](os.fsencode(path))), 1)
        with open(path, "r+b") as stream:
            stream.seek(-1, os.SEEK_END)
            value = stream.read(1)[0]
            stream.seek(-1, os.SEEK_END)
            stream.write(bytes([value ^ 1]))
        with self.assertRaises(ValueError):
            GUI["read_snapshot"](path)

    def test_duplicate_names_filter_to_original_absolute_path(self):
        entry = GUI["HistoryEntry"]
        first = entry(os.path.join(self.directory, "alpha", "same.c"), 2)
        second = entry(os.path.join(self.directory, "beta", "same.c"), 1)
        model = GUI["HistoryModel"]([first, second])
        self.assertEqual(model.matching_indices("same.c"), (0, 1))
        self.assertEqual(model.matching_indices("BETA"), (1,))
        self.assertEqual(model.entry_for_item("2"), (1, second))

    def test_history_entries_remain_immutable(self):
        entry = GUI["HistoryEntry"]("/example.c", 1)
        with self.assertRaises(AttributeError):
            entry.path = "/other.c"

    def test_selection_rejects_non_ascii_record_ids(self):
        model = GUI["HistoryModel"]([GUI["HistoryEntry"]("/example.c", 1)])
        for invalid in ("", "0", "2", "-1", "+1", "1\n", " 1", "\uff11", "\u0661"):
            with self.subTest(record_id=invalid):
                with self.assertRaises(ValueError):
                    model.entry_for_item(invalid)

    def test_display_sanitizing_keeps_unicode_and_escapes_controls(self):
        self.assertEqual(GUI["display_path"]("caf\u00e9\n\t\r\x01\x7f.c"),
                         "caf\u00e9\\n\\t\\r\\x01\\x7f.c")

    def test_helper_failure_does_not_emit_a_selection(self):
        process = subprocess.Popen([sys.executable, "-I", HELPER],
                                   stdout=subprocess.PIPE, stderr=subprocess.PIPE)
        output, error = process.communicate(timeout=10)
        self.assertEqual(process.returncode, 2)
        self.assertEqual(output, b"")
        self.assertIn(b"Usage", error)

    def test_tcl_write_notification_on_this_interpreter(self):
        try:
            import tkinter as tk
            interpreter = tk.Tcl()
        except (ImportError, RuntimeError) as exc:
            self.skipTest("Tcl unavailable: {0}".format(exc))
        variable = tk.StringVar(interpreter)
        changes = []
        GUI["add_write_trace"](variable, lambda *_args: changes.append(variable.get()))
        variable.set("first")
        variable.set("caf\u00e9")
        self.assertEqual(changes, ["first", "caf\u00e9"])


class HistoryDesktopRuntimeTests(unittest.TestCase):
    def test_search_and_open_retains_original_record_on_this_interpreter(self):
        try:
            import tkinter as tk
            root = tk.Tk()
        except Exception as exc:
            self.skipTest("Desktop unavailable: {0}".format(exc))
        directory = tempfile.mkdtemp(prefix="likeedit-python34-window-")
        try:
            paths = [os.path.join(directory, name) for name in ("first.c", "caf\u00e9.c")]
            for path in paths:
                with open(path, "w", encoding="utf-8") as stream:
                    stream.write("sample\n")
            entries = [GUI["HistoryEntry"](path, 2 - index) for index, path in enumerate(paths)]
            selected = []
            window = GUI["HistoryWindow"](root, entries, on_select=selected.append)
            root.update()
            window.query.set("CAF\u00c9")
            deadline = time.monotonic() + 3
            while window._filter_timer is not None and time.monotonic() < deadline:
                root.update()
                time.sleep(0.01)
            self.assertIsNone(window._filter_timer)
            self.assertEqual(window.tree.get_children(), ("2",))
            self.assertEqual(window.status.get(), "1 of 2 files - most recent first")
            window._open_current()
            self.assertEqual(selected, [1])
            self.assertEqual(window.result, 2)
        finally:
            try:
                root.destroy()
            except tk.TclError:
                pass
            shutil.rmtree(directory)


if __name__ == "__main__":
    print("History helper runtime: {0}".format(sys.version.replace("\n", " ")))
    unittest.main(verbosity=2)
