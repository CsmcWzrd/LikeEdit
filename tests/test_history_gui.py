#!/usr/bin/env python3
"""History GUI tests: bounded snapshot/model checks and real Tk interaction.

--headless runs checks that need no display. --require-display runs only real
Tk interaction and exits 77 when no display/Tk is available. With no flags,
both suites run and unittest explicitly reports skipped GUI interaction.
"""
from __future__ import annotations

import argparse
import importlib.util
import os
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
import time
import unittest
from unittest import mock
import zlib

HELPER = Path(__file__).resolve().parents[1] / "ui" / "history_window.py"
SPEC = importlib.util.spec_from_file_location("likeedit_history_gui_under_test", HELPER)
assert SPEC is not None and SPEC.loader is not None
GUI = importlib.util.module_from_spec(SPEC)
sys.modules[SPEC.name] = GUI
SPEC.loader.exec_module(GUI)


def encode_records(records, *, version=1, magic=b"LEHIST1\0", declared_count=None,
                   declared_payload=None):
    records = list(records)
    payload = bytearray()
    for pathname, timestamp in records:
        raw = pathname.encode("utf-8") if isinstance(pathname, str) else pathname
        payload += struct.pack("<IQ", len(raw), timestamp)
        payload += raw
    header = struct.pack("<8sIIQ", magic, version,
                         len(records) if declared_count is None else declared_count,
                         len(payload) if declared_payload is None else declared_payload)
    raw = header + payload
    return raw + struct.pack("<I", zlib.crc32(raw) & 0xFFFFFFFF)


class TempCase(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory(prefix="likeedit-history-gui-")
        self.root_path = Path(self.temporary.name)
        self.snapshot = self.root_path / "snapshot.bin"

    def tearDown(self):
        self.temporary.cleanup()

    def write_snapshot(self, raw):
        self.snapshot.write_bytes(raw)
        return self.snapshot

    def file(self, relative, text="sample\n"):
        path = self.root_path / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8")
        return str(path)


class SnapshotTests(TempCase):
    def test_empty_snapshot(self):
        raw = encode_records([])
        self.assertEqual(len(raw), 28)
        self.assertEqual(GUI.read_snapshot(self.write_snapshot(raw)), ())

    def test_utf8_paths_and_original_mru_order(self):
        names = [str(self.root_path / "second" / "main.c"),
                 str(self.root_path / "first" / "main.c"),
                 str(self.root_path / "code with spaces" / "caf\u00e9-\u65e5\u672c.c")]
        entries = GUI.read_snapshot(self.write_snapshot(encode_records(zip(names, [9, 100, 1]))))
        self.assertEqual([entry.path for entry in entries], names)
        self.assertEqual([entry.last_opened for entry in entries], [9, 100, 1])

    def test_full_8192_entry_snapshot(self):
        records = [(str(self.root_path / f"file-{index:05d}.c"), 20000 - index)
                   for index in range(8192)]
        entries = GUI.read_snapshot(self.write_snapshot(encode_records(records)))
        self.assertEqual(len(entries), 8192)
        self.assertEqual(entries[-1].path, records[-1][0])

    def test_stale_paths_are_retained(self):
        missing = str(self.root_path / "deleted.c")
        entries = GUI.read_snapshot(self.write_snapshot(encode_records([(missing, 12)])))
        self.assertEqual(entries[0].path, missing)
        self.assertFalse(Path(missing).exists())

    def test_checksum_damage(self):
        raw = bytearray(encode_records([(str(self.root_path / "a.c"), 1)]))
        raw[-5] ^= 1
        with self.assertRaisesRegex(ValueError, "checksum"):
            GUI.read_snapshot(self.write_snapshot(raw))

    def test_short_truncated_and_extra_data(self):
        raw = encode_records([(str(self.root_path / "a.c"), 1)])
        for broken in (b"", raw[:23], raw[:-1], raw + b"extra"):
            with self.subTest(size=len(broken)), self.assertRaises(ValueError):
                GUI.read_snapshot(self.write_snapshot(broken))

    def test_format_version_and_magic(self):
        for raw in (encode_records([], version=2), encode_records([], magic=b"BADHIST\0")):
            with self.subTest(raw=raw), self.assertRaisesRegex(ValueError, "format"):
                GUI.read_snapshot(self.write_snapshot(raw))

    def test_count_and_payload_limits(self):
        cases = [encode_records([], declared_count=8193),
                 encode_records([], declared_count=1),
                 encode_records([], declared_payload=(1 << 64) - 1)]
        for raw in cases:
            with self.subTest(raw=raw), self.assertRaises(ValueError):
                GUI.read_snapshot(self.write_snapshot(raw))

    def test_reject_relative_nul_invalid_utf8_empty_and_long_path(self):
        cases = [b"relative.c", b"/invalid\0path", b"/invalid-\xff", b"", b"/" + b"a" * 32768]
        for pathname in cases:
            with self.subTest(path=pathname[:40]), self.assertRaises((ValueError, UnicodeError)):
                GUI.read_snapshot(self.write_snapshot(encode_records([(pathname, 0)])))

    def test_duplicate_paths_are_rejected(self):
        path = str(self.root_path / "same.c")
        with self.assertRaisesRegex(ValueError, "Duplicate"):
            GUI.read_snapshot(self.write_snapshot(encode_records([(path, 1), (path, 2)])))

    @unittest.skipUnless(hasattr(os, "mkfifo"), "POSIX FIFO test")
    def test_fifo_is_rejected_without_waiting_for_a_writer(self):
        fifo = self.root_path / "pipe"
        os.mkfifo(fifo)
        with self.assertRaisesRegex(ValueError, "regular file"):
            GUI.read_snapshot(fifo)

    @unittest.skipUnless(hasattr(os, "O_NOFOLLOW"), "POSIX no-follow test")
    def test_linked_snapshot_is_rejected(self):
        self.write_snapshot(encode_records([]))
        link = self.root_path / "snapshot-link"
        link.symlink_to(self.snapshot)
        with self.assertRaises(OSError):
            GUI.read_snapshot(link)

    def test_control_characters_are_displayed_without_changing_identity(self):
        path = str(self.root_path / "quote' $dollar\nline\ttab.c")
        entries = GUI.read_snapshot(self.write_snapshot(encode_records([(path, 1)])))
        self.assertEqual(entries[0].path, path)
        self.assertIn("\\n", GUI.display_path(path))
        self.assertIn("\\t", GUI.display_path(path))
        self.assertNotIn("\n", GUI.display_path(path))


class SelectionTests(TempCase):
    def test_duplicate_basenames_select_the_original_full_path(self):
        first = self.file("alpha/main.c", "alpha\n")
        second = self.file("beta/main.c", "beta\n")
        model = GUI.HistoryModel([GUI.HistoryEntry(first, 2), GUI.HistoryEntry(second, 1)])
        self.assertEqual(model.matching_indices("MAIN.C"), (0, 1))
        self.assertEqual(model.matching_indices("beta"), (1,))
        index, chosen = model.entry_for_item("2")
        self.assertEqual(index, 1)
        self.assertEqual(chosen.path, second)
        self.assertEqual(Path(chosen.path).read_text(), "beta\n")

    def test_filtering_8192_records_keeps_last_original_index(self):
        entries = [GUI.HistoryEntry(str(self.root_path / f"file-{index:05d}.c"), index)
                   for index in range(8192)]
        model = GUI.HistoryModel(entries)
        self.assertEqual(len(model.matching_indices("")), 8192)
        self.assertEqual(model.matching_indices("FILE-08191.C"), (8191,))
        self.assertEqual(model.entry_for_item("8192"), (8191, entries[8191]))

    def test_invalid_item_ids_are_never_filename_or_row_parsed(self):
        path = self.file("main.c")
        model = GUI.HistoryModel([GUI.HistoryEntry(path, 1)])
        for item in ("0", "2", "-1", "main.c", path, "\uff11", "1\n", ""):
            with self.subTest(item=item), self.assertRaises(ValueError):
                model.entry_for_item(item)

    def test_unicode_casefold_and_no_matches(self):
        model = GUI.HistoryModel([GUI.HistoryEntry(str(self.root_path / "CAF\u00c9.c"), 1)])
        self.assertEqual(model.matching_indices("caf\u00e9"), (0,))
        self.assertEqual(model.matching_indices("not-present"), ())

    def test_model_is_bounded_and_copies_input_sequence(self):
        records = [GUI.HistoryEntry(str(self.root_path / "main.c"), 1)]
        model = GUI.HistoryModel(records)
        records.clear()
        self.assertEqual(len(model.entries), 1)
        with self.assertRaises(ValueError):
            GUI.HistoryModel([model.entries[0]] * 8193)


class HelperProcessTests(TempCase):
    def run_helper(self, *arguments, environment=None):
        return subprocess.run([sys.executable, "-I", str(HELPER), *map(str, arguments)],
                              stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                              env=environment, timeout=10, check=False)

    def test_bad_arguments_do_not_write_protocol_bytes(self):
        result = self.run_helper()
        self.assertEqual(result.returncode, 2)
        self.assertEqual(result.stdout, b"")
        self.assertIn(b"Usage", result.stderr)

    def test_corrupt_snapshot_fails_before_opening_a_window(self):
        result = self.run_helper(self.write_snapshot(b"bad"))
        self.assertEqual(result.returncode, 2)
        self.assertEqual(result.stdout, b"")
        self.assertIn(b"snapshot", result.stderr)

    @unittest.skipUnless(sys.platform.startswith("linux"), "X11 no-display diagnostic")
    def test_missing_display_has_clear_error_and_no_partial_response(self):
        environment = os.environ.copy()
        environment.pop("DISPLAY", None)
        environment.pop("WAYLAND_DISPLAY", None)
        result = self.run_helper(self.write_snapshot(encode_records([])), environment=environment)
        self.assertEqual(result.returncode, 2)
        self.assertEqual(result.stdout, b"")
        self.assertIn(b"GUI", result.stderr)


class RealWindowTests(TempCase):
    @classmethod
    def setUpClass(cls):
        try:
            import tkinter as tk

            probe = tk.Tk()
            probe.withdraw()
            probe.update_idletasks()
            probe.destroy()
            cls.tk = tk
        except Exception as exc:
            raise unittest.SkipTest(f"Real GUI interaction unexecuted: Tk/display unavailable ({exc})")

    def setUp(self):
        super().setUp()
        self.root = self.tk.Tk()
        self.window = None
        self.chosen = []

    def tearDown(self):
        try:
            self.root.destroy()
        except self.tk.TclError:
            pass
        super().tearDown()

    def show(self, paths):
        entries = [GUI.HistoryEntry(path, 10000 - index) for index, path in enumerate(paths)]
        self.window = GUI.HistoryWindow(self.root, entries, on_select=self.chosen.append)
        self.root.update_idletasks()
        self.root.update()
        return self.window

    def wait_for_filter(self):
        deadline = time.monotonic() + 2
        while self.window._filter_timer is not None and time.monotonic() < deadline:
            self.root.update()
            time.sleep(0.01)
        self.root.update_idletasks()
        self.assertIsNone(self.window._filter_timer, "Filter did not finish")

    def double_click(self, item):
        tree = self.window.tree
        tree.see(item)
        self.root.update_idletasks()
        bounds = tree.bbox(item)
        self.assertTrue(bounds, "Target row is not displayed")
        x, y, _width, height = bounds
        x, y = x + 15, y + height // 2
        # Tk disallows event_generate('<Double-1>'); generate the actual paired
        # button events with matching coordinates and close timestamps.
        tree.event_generate("<ButtonPress-1>", x=x, y=y, time=1000)
        tree.event_generate("<ButtonRelease-1>", x=x, y=y, time=1010)
        tree.event_generate("<ButtonPress-1>", x=x, y=y, time=1050)

    def test_double_click_duplicate_basename_opens_correct_absolute_file(self):
        first, second = self.file("alpha/main.c", "first\n"), self.file("beta/main.c", "second\n")
        window = self.show([first, second])
        window.tree.selection_set("1")
        self.double_click("2")
        self.assertEqual(self.chosen, [1])
        self.assertEqual(window.result, 2)
        self.assertEqual(window.model.entries[window.result - 1].path, second)

    def test_filtered_double_click_returns_original_record_not_visible_row(self):
        paths = [self.file("alpha/main.c"), self.file("beta/main.c"), self.file("gamma/main.c")]
        window = self.show(paths)
        window.search.insert(0, "beta")
        self.wait_for_filter()
        self.assertEqual(window.tree.get_children(), ("2",))
        self.double_click("2")
        self.assertEqual(window.result, 2)
        self.assertEqual(self.chosen, [1])

    def test_all_8192_rows_scroll_and_enter_opens_last_record(self):
        paths = [str(self.root_path / f"file-{index:05d}.c") for index in range(8192)]
        Path(paths[-1]).write_text("last record\n", encoding="utf-8")
        window = self.show(paths)
        self.assertEqual(len(window.tree.get_children()), 8192)
        self.assertLess(window.tree.yview()[1], 1.0)
        window.tree.selection_set("8192")
        window.tree.focus("8192")
        window.tree.see("8192")
        window.tree.focus_force()
        self.root.update()
        window.tree.event_generate("<KeyPress-Return>")
        self.assertEqual(window.result, 8192)
        self.assertEqual(self.chosen, [8191])

    def test_missing_file_reports_error_and_keeps_window_open(self):
        window = self.show([str(self.root_path / "deleted.c")])
        with mock.patch("tkinter.messagebox.showerror") as error:
            window.open_button.invoke()
        error.assert_called_once()
        self.assertTrue(self.root.winfo_exists())
        self.assertEqual(window.result, 0)
        self.assertEqual(self.chosen, [])

    def test_escape_cancels_without_a_selection(self):
        window = self.show([self.file("main.c")])
        window.search.focus_force()
        self.root.update()
        window.search.event_generate("<KeyPress-Escape>")
        self.assertTrue(window._closed)
        self.assertEqual(window.result, 0)
        self.assertEqual(self.chosen, [])

    def test_filter_no_match_disables_open_and_keeps_window(self):
        window = self.show([self.file("main.c")])
        window.search.insert(0, "definitely-no-match")
        self.wait_for_filter()
        self.assertEqual(window.tree.get_children(), ())
        self.assertTrue(window.open_button.instate(["disabled"]))
        window.open_button.invoke()
        self.assertFalse(window._closed)
        self.assertEqual(self.chosen, [])

    def test_empty_history_and_resize(self):
        window = self.show([])
        self.root.geometry("700x400")
        self.root.update()
        self.assertEqual(window.tree.get_children(), ())
        self.assertTrue(window.open_button.instate(["disabled"]))
        self.assertIn("No previously opened", window.status.get())
        self.assertGreater(window.tree.winfo_height(), 100)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--headless", action="store_true")
    mode.add_argument("--require-display", action="store_true")
    args = parser.parse_args()
    classes = [RealWindowTests] if args.require_display else [SnapshotTests, SelectionTests, HelperProcessTests]
    if not args.headless and not args.require_display:
        classes.append(RealWindowTests)
    suite = unittest.TestSuite(unittest.defaultTestLoader.loadTestsFromTestCase(cls) for cls in classes)
    result = unittest.TextTestRunner(verbosity=2).run(suite)
    if args.require_display and result.skipped:
        return 77
    return 0 if result.wasSuccessful() else 1


if __name__ == "__main__":
    raise SystemExit(main())
