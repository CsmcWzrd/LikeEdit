#!/usr/bin/env python3
"""LikeEdit file-history window (Python 3.4 or later + Tk, POSIX and macOS).

Input is one immutable, checksummed LEHIST1 snapshot filename. Standard output
is reserved for a single little-endian uint32: 0 for cancel, or the original
one-based snapshot index. Filenames are never returned through a text protocol.
"""
from collections import namedtuple
import os
import stat
import struct
import sys
import zlib

MAX_ENTRIES = 8192
MAX_PATH_BYTES = 32768
MAX_STORE_BYTES = 64 * 1024 * 1024
HEADER = struct.Struct("<8sIIQ")
RECORD = struct.Struct("<IQ")
RESPONSE = struct.Struct("<I")


HistoryEntry = namedtuple("HistoryEntry", ("path", "last_opened"))


def read_snapshot(filename):
    """Validate the complete bounded snapshot before constructing any UI."""
    # Python 3.4's os.open does not implement the later os.PathLike protocol.
    # Accept pathlib paths from callers while keeping text/byte paths intact.
    if not isinstance(filename, (str, bytes)):
        filename = str(filename)
    flags = os.O_RDONLY | getattr(os, "O_BINARY", 0) | getattr(os, "O_NONBLOCK", 0)
    flags |= getattr(os, "O_NOFOLLOW", 0)
    fd = os.open(filename, flags)
    with os.fdopen(fd, "rb") as stream:
        info = os.fstat(stream.fileno())
        if not stat.S_ISREG(info.st_mode):
            raise ValueError("History snapshot is not a regular file")
        if not HEADER.size + RESPONSE.size <= info.st_size <= MAX_STORE_BYTES:
            raise ValueError("History snapshot has an invalid size")
        raw = stream.read(MAX_STORE_BYTES + 1)
    if len(raw) != info.st_size or len(raw) > MAX_STORE_BYTES:
        raise ValueError("History snapshot changed while it was being read")
    magic, version, count, payload_size = HEADER.unpack_from(raw)
    if magic != b"LEHIST1\0" or version != 1:
        raise ValueError("Unsupported history snapshot format")
    if count > MAX_ENTRIES:
        raise ValueError("History snapshot exceeds 8192 entries")
    if payload_size != len(raw) - HEADER.size - RESPONSE.size:
        raise ValueError("History snapshot length is inconsistent")
    stored_crc = RESPONSE.unpack_from(raw, len(raw) - RESPONSE.size)[0]
    if zlib.crc32(memoryview(raw)[:-RESPONSE.size]) & 0xFFFFFFFF != stored_crc:
        raise ValueError("History snapshot checksum does not match")
    entries = []
    seen = set()
    offset, end = HEADER.size, len(raw) - RESPONSE.size
    for _ in range(count):
        if end - offset < RECORD.size:
            raise ValueError("Truncated history entry")
        length, opened = RECORD.unpack_from(raw, offset)
        offset += RECORD.size
        if not 1 <= length <= MAX_PATH_BYTES or length > end - offset:
            raise ValueError("Invalid history pathname length")
        pathname = raw[offset:offset + length].decode("utf-8", "strict")
        offset += length
        if "\0" in pathname or not os.path.isabs(pathname):
            raise ValueError("History pathnames must be absolute UTF-8 paths")
        if pathname in seen:
            raise ValueError("Duplicate history pathname")
        seen.add(pathname)
        entries.append(HistoryEntry(pathname, opened))
    if offset != end:
        raise ValueError("Unexpected data after the last history entry")
    return tuple(entries)


def display_path(pathname):
    """Keep control characters visible without changing selection identity."""
    pieces = []
    for char in pathname:
        if char == "\n":
            pieces.append("\\n")
        elif char == "\r":
            pieces.append("\\r")
        elif char == "\t":
            pieces.append("\\t")
        elif ord(char) < 32 or 127 <= ord(char) < 160:
            pieces.append("\\x{0:02x}".format(ord(char)))
        else:
            pieces.append(char)
    return "".join(pieces)


class HistoryModel:
    """Immutable record identities shared by filtering and GUI callbacks."""

    def __init__(self, entries):
        if len(entries) > MAX_ENTRIES:
            raise ValueError("History exceeds 8192 entries")
        self.entries = tuple(entries)
        self.search_text = tuple(
            entry.path.casefold() + "\0" + display_path(entry.path).casefold()
            for entry in self.entries
        )

    def matching_indices(self, query):
        needle = query.casefold()
        return tuple(i for i, text in enumerate(self.search_text) if needle in text)

    def entry_for_item(self, item_id):
        # A tree item is the original record ID, not its displayed row number.
        if not item_id or any(char not in "0123456789" for char in item_id):
            raise ValueError("Invalid history selection")
        record = int(item_id)
        if record < 1 or record > len(self.entries):
            raise ValueError("History selection is outside the snapshot")
        return record - 1, self.entries[record - 1]


def add_write_trace(variable, callback):
    """Bind writes on modern Tkinter and Python 3.4's legacy trace API."""
    modern_trace = getattr(variable, "trace_add", None)
    if callable(modern_trace):
        return modern_trace("write", callback)
    return variable.trace("w", callback)


class HistoryWindow:
    def __init__(self, root, entries, on_select=None):
        # Importing the module/model remains possible when Tk is unavailable.
        import tkinter as tk
        from tkinter import ttk

        self.root = root
        self.model = HistoryModel(entries)
        self.on_select = on_select
        self.result = 0
        self._filter_timer = None
        self._closed = False
        root.title("LikeEdit - File History")
        root.geometry("1080x650")
        root.minsize(640, 360)
        root.protocol("WM_DELETE_WINDOW", self.cancel)
        root.bind("<Escape>", self.cancel)

        frame = ttk.Frame(root, padding=16)
        frame.grid(row=0, column=0, sticky="nsew")
        root.rowconfigure(0, weight=1)
        root.columnconfigure(0, weight=1)
        frame.columnconfigure(0, weight=1)
        frame.rowconfigure(3, weight=1)

        ttk.Label(frame, text="Previously opened files",
                  font=("TkDefaultFont", 16, "bold")).grid(row=0, column=0, sticky="w")
        ttk.Label(frame, text="Double-click a file to open it in a new editor tab.")\
            .grid(row=1, column=0, sticky="w", pady=(3, 12))

        search_row = ttk.Frame(frame)
        search_row.grid(row=2, column=0, sticky="ew", pady=(0, 10))
        search_row.columnconfigure(1, weight=1)
        ttk.Label(search_row, text="Search:").grid(row=0, column=0, padx=(0, 8))
        self.query = tk.StringVar(root)
        self.search = ttk.Entry(search_row, textvariable=self.query)
        self.search.grid(row=0, column=1, sticky="ew")
        self.search.bind("<Return>", self._open_from_search)
        add_write_trace(self.query, self._schedule_filter)

        table = ttk.Frame(frame)
        table.grid(row=3, column=0, sticky="nsew")
        table.rowconfigure(0, weight=1)
        table.columnconfigure(0, weight=1)
        self.tree = ttk.Treeview(table, columns=("name", "path"),
                                 show="headings", selectmode="browse")
        self.tree.heading("name", text="File")
        self.tree.heading("path", text="Full path")
        self.tree.column("name", width=220, minwidth=120, stretch=False)
        self.tree.column("path", width=800, minwidth=380, stretch=True)
        vertical = ttk.Scrollbar(table, orient="vertical", command=self.tree.yview)
        horizontal = ttk.Scrollbar(table, orient="horizontal", command=self.tree.xview)
        self.tree.configure(yscrollcommand=vertical.set, xscrollcommand=horizontal.set)
        self.tree.grid(row=0, column=0, sticky="nsew")
        vertical.grid(row=0, column=1, sticky="ns")
        horizontal.grid(row=1, column=0, sticky="ew")
        self.tree.bind("<Double-1>", self._double_click)
        self.tree.bind("<Return>", self._open_current)

        bottom = ttk.Frame(frame)
        bottom.grid(row=4, column=0, sticky="ew", pady=(12, 0))
        bottom.columnconfigure(0, weight=1)
        self.status = tk.StringVar(root)
        ttk.Label(bottom, textvariable=self.status).grid(row=0, column=0, sticky="w")
        self.open_button = ttk.Button(bottom, text="Open in New Tab", command=self._open_current)
        self.open_button.grid(row=0, column=1, padx=(12, 8))
        ttk.Button(bottom, text="Close", command=self.cancel).grid(row=0, column=2)
        self._apply_filter()
        self.search.focus_set()

    def _schedule_filter(self, *_args):
        if self._filter_timer is not None:
            self.root.after_cancel(self._filter_timer)
        self._filter_timer = self.root.after(100, self._apply_filter)

    def _apply_filter(self):
        if self._closed:
            return
        if self._filter_timer is not None:
            self.root.after_cancel(self._filter_timer)
            self._filter_timer = None
        previous = self.tree.selection()
        children = self.tree.get_children()
        if children:
            self.tree.delete(*children)
        visible = self.model.matching_indices(self.query.get())
        for index in visible:
            pathname = self.model.entries[index].path
            self.tree.insert("", "end", iid=str(index + 1),
                             values=(display_path(os.path.basename(pathname)), display_path(pathname)))
        if visible:
            first = previous[0] if previous and self.tree.exists(previous[0]) else str(visible[0] + 1)
            self.tree.selection_set(first)
            self.tree.focus(first)
            self.tree.see(first)
            self.open_button.state(["!disabled"])
        else:
            self.open_button.state(["disabled"])
        total = len(self.model.entries)
        if total == 0:
            self.status.set("No previously opened files.")
        elif self.query.get():
            self.status.set("{0:,} of {1:,} files - most recent first".format(len(visible), total))
        else:
            self.status.set("{0:,} files - most recent first".format(total))

    def _double_click(self, event):
        item_id = self.tree.identify_row(event.y)
        if item_id:
            self.tree.selection_set(item_id)
            self.tree.focus(item_id)
            self._choose(item_id)
        return "break"

    def _open_from_search(self, _event=None):
        self._apply_filter()
        return self._open_current()

    def _open_current(self, _event=None):
        selection = self.tree.selection()
        if selection:
            self._choose(selection[0])
        return "break"

    def _choose(self, item_id):
        from tkinter import messagebox

        if self._closed:
            return
        try:
            index, entry = self.model.entry_for_item(item_id)
            if not stat.S_ISREG(os.stat(entry.path).st_mode):
                raise OSError("The path is no longer a regular file")
        except (OSError, ValueError) as exc:
            messagebox.showerror("Unable to open file",
                                 "The selected file is missing or unavailable.\n\n{0}".format(exc),
                                 parent=self.root)
            return
        self.result = index + 1
        if self.on_select is not None:
            self.on_select(index)
        self._close()

    def cancel(self, _event=None):
        self.result = 0
        self._close()
        return "break"

    def _close(self):
        if self._closed:
            return
        self._closed = True
        if self._filter_timer is not None:
            self.root.after_cancel(self._filter_timer)
            self._filter_timer = None
        self.root.destroy()


def main(argv=None):
    args = list(sys.argv[1:] if argv is None else argv)
    if len(args) != 1:
        print("Usage: history_window.py SNAPSHOT", file=sys.stderr)
        return 2
    try:
        entries = read_snapshot(args[0])
        import tkinter as tk

        root = tk.Tk()
        window = HistoryWindow(root, entries)
        root.mainloop()
        sys.stdout.buffer.write(RESPONSE.pack(window.result))
        sys.stdout.buffer.flush()
        return 0
    except (ImportError, OSError, ValueError, RuntimeError) as exc:
        print("LikeEdit history GUI: {0}".format(exc), file=sys.stderr)
        return 2
    except Exception as exc:
        # Includes TclError without requiring tkinter during snapshot checks.
        print("LikeEdit history GUI unavailable: {0}".format(exc), file=sys.stderr)
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
