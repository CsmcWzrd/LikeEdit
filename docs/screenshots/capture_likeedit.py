#!/usr/bin/env python3
"""Capture real LikeEdit PTY frames and render their exact terminal cells.

These are faithful rendered terminal captures, not photographs of a desktop.
No UI labels, controls, panes, or source contents are invented by the renderer.
The renderer supports the ANSI subset emitted by LikeEdit's POSIX backend and
fails on unknown control sequences. See capture-report.json for input evidence.
"""
import argparse
import codecs
import errno
import fcntl
import hashlib
import json
import math
import os
from pathlib import Path
import pty
import re
import select
import struct
import subprocess
import termios
import time
import unicodedata

from PIL import Image, ImageDraw, ImageFont

COLS, ROWS = 130, 32
PALETTE = [
    '#0c0c0c', '#c50f1f', '#13a10e', '#c19c00',
    '#0037da', '#881798', '#3a96dd', '#cccccc',
    '#767676', '#e74856', '#16c60c', '#f9f1a5',
    '#3b78ff', '#b4009e', '#61d6d6', '#f2f2f2',
]
FONT_PATH = '/usr/share/fonts/truetype/dejavu/DejaVuSansMono.ttf'


class AnsiFrame:
    def __init__(self, columns=COLS, rows=ROWS):
        self.columns, self.rows = columns, rows
        self.x, self.y = 0, 0
        self.fg, self.bg, self.bold = 7, 0, False
        self.cursor = True
        self.wrap = True
        self.grid = [[(' ', 7, 0, False) for _ in range(columns)] for _ in range(rows)]
        self.controls = set()

    def clear(self):
        self.grid = [[(' ', self.fg, self.bg, self.bold) for _ in range(self.columns)]
                     for _ in range(self.rows)]

    def apply(self, data):
        text = data.decode('utf-8', 'strict')
        index = 0
        while index < len(text):
            char = text[index]
            if char == '\x1b':
                match = re.match(r'\x1b\[([?0-9;]*)([A-Za-z])', text[index:])
                if not match:
                    raise ValueError('Unsupported escape at {}'.format(repr(text[index:index + 48])))
                self.csi(*match.groups())
                index += len(match.group(0))
                continue
            index += 1
            if char == '\r':
                self.x = 0
            elif char == '\n':
                self.y = min(self.rows - 1, self.y + 1)
            elif char == '\t':
                self.x = min(self.columns - 1, ((self.x // 8) + 1) * 8)
            elif char == '\b':
                self.x = max(0, self.x - 1)
            elif ord(char) < 32 or 127 <= ord(char) < 160:
                raise ValueError('Unexpected control {!r}'.format(char))
            else:
                width = 0 if unicodedata.combining(char) else 2 if unicodedata.east_asian_width(char) in ('W', 'F') else 1
                if width == 0:
                    x = max(0, self.x - 1)
                    old = self.grid[self.y][x]
                    self.grid[self.y][x] = (old[0] + char, old[1], old[2], old[3])
                else:
                    if self.x >= self.columns:
                        if self.wrap:
                            self.x = 0
                            self.y = min(self.rows - 1, self.y + 1)
                        else:
                            self.x = self.columns - 1
                    self.grid[self.y][self.x] = (char, self.fg, self.bg, self.bold)
                    if width == 2 and self.x + 1 < self.columns:
                        self.grid[self.y][self.x + 1] = ('', self.fg, self.bg, self.bold)
                    self.x += width

    def csi(self, params, command):
        self.controls.add(params + command)
        if params.startswith('?'):
            if command not in ('h', 'l'):
                raise ValueError('Unsupported private control {}{}'.format(params, command))
            enabled = command == 'h'
            for value in map(int, params[1:].split(';')):
                if value == 25:
                    self.cursor = enabled
                elif value == 7:
                    self.wrap = enabled
                elif value in (1049, 1000, 1006):
                    pass  # Alternate-screen/mouse modes do not change captured cell values.
                else:
                    raise ValueError('Unsupported private mode {}'.format(value))
            return
        values = [int(v) if v else 0 for v in params.split(';')] if params else [0]
        if command in ('H', 'f'):
            self.y = min(self.rows - 1, max(0, (values[0] or 1) - 1))
            self.x = min(self.columns - 1, max(0, ((values[1] if len(values) > 1 else 1) or 1) - 1))
        elif command == 'J':
            if values != [2]:
                raise ValueError('Unexpected erase-display {}'.format(params))
            self.clear()
        elif command == 'm':
            for value in values:
                if value == 0:
                    self.fg, self.bg, self.bold = 7, 0, False
                elif value == 1:
                    self.bold = True
                elif value == 22:
                    self.bold = False
                elif 30 <= value <= 37:
                    self.fg = value - 30
                elif value == 39:
                    self.fg = 7
                elif 40 <= value <= 47:
                    self.bg = value - 40
                elif value == 49:
                    self.bg = 0
                elif 90 <= value <= 97:
                    self.fg = value - 90 + 8
                elif 100 <= value <= 107:
                    self.bg = value - 100 + 8
                else:
                    raise ValueError('Unsupported SGR {}'.format(value))
        else:
            raise ValueError('Unsupported CSI {}{}'.format(params, command))

    def plain_rows(self):
        return [''.join(cell[0] for cell in row) for row in self.grid]

    def save(self, filename):
        cell_w, cell_h = 12, 26
        font = ImageFont.truetype(FONT_PATH, 20)
        bold = ImageFont.truetype(FONT_PATH.replace('.ttf', '-Bold.ttf'), 20)
        image = Image.new('RGB', (self.columns * cell_w, self.rows * cell_h), PALETTE[0])
        draw = ImageDraw.Draw(image)
        for y, row in enumerate(self.grid):
            for x, (char, fg, bg, is_bold) in enumerate(row):
                draw.rectangle((x * cell_w, y * cell_h, (x + 1) * cell_w - 1, (y + 1) * cell_h - 1), fill=PALETTE[bg])
            for x, (char, fg, bg, is_bold) in enumerate(row):
                if char and char != ' ':
                    draw.text((x * cell_w, y * cell_h + 21), char, font=bold if is_bold else font,
                              fill=PALETTE[fg], anchor='ls', stroke_width=0)
        if self.cursor and self.x < self.columns:
            draw.rectangle((self.x * cell_w, self.y * cell_h + cell_h - 3,
                            (self.x + 1) * cell_w - 1, (self.y + 1) * cell_h - 1),
                           fill=PALETTE[self.fg])
        image.save(filename, optimize=True)
        return image.size


class Terminal:
    def __init__(self, binary, args, cwd, store):
        self.master, self.slave = pty.openpty()
        fcntl.ioctl(self.slave, termios.TIOCSWINSZ, struct.pack('HHHH', ROWS, COLS, 0, 0))
        self.before = termios.tcgetattr(self.slave)
        self.output = bytearray()
        self.keys = []
        self.argv = [str(binary)] + args
        env = dict(os.environ, TERM='xterm-256color', LC_ALL='C.UTF-8', LIKEEDIT_HISTORY_FILE=str(store))
        self.proc = subprocess.Popen(self.argv, cwd=str(cwd), stdin=self.slave, stdout=self.slave,
                                     stderr=self.slave, env=env, start_new_session=True)
        self.drain(.25)
        if self.proc.poll() is not None:
            raise RuntimeError('Application exited early: {} {!r}'.format(self.proc.returncode, self.output[-1000:]))

    def drain(self, duration=.13):
        end = time.monotonic() + duration
        while time.monotonic() < end:
            ready, _, _ = select.select([self.master], [], [], min(.02, max(0, end - time.monotonic())))
            if ready:
                try:
                    data = os.read(self.master, 262144)
                    if not data:
                        break
                    self.output.extend(data)
                except OSError as ex:
                    if ex.errno != errno.EIO:
                        raise
                    break

    def send(self, keys, delay=.13):
        self.keys.append(keys.hex())
        os.write(self.master, keys)
        self.drain(delay)

    def frame(self):
        self.drain(.1)
        result = AnsiFrame()
        result.apply(bytes(self.output))
        return result

    def capture(self, output_dir, name, expected):
        frame = self.frame()
        plain = '\n'.join(frame.plain_rows()) + '\n'
        for value in expected:
            if value not in plain:
                raise AssertionError('Expected {} missing from {}\n{}'.format(value, name, plain))
        (output_dir / (name + '.ansi')).write_bytes(bytes(self.output))
        (output_dir / (name + '.txt')).write_text(plain, encoding='utf-8')
        size = frame.save(output_dir / (name + '.png'))
        return {'name': name + '.png', 'dimensions': size, 'argv': self.argv,
                'input_keys_hex': self.keys[:], 'raw_bytes': len(self.output),
                'raw_sha256': hashlib.sha256(bytes(self.output)).hexdigest(),
                'plain_sha256': hashlib.sha256(plain.encode()).hexdigest(),
                'image_sha256': hashlib.sha256((output_dir / (name + '.png')).read_bytes()).hexdigest(),
                'terminal': [COLS, ROWS], 'cursor_visible': frame.cursor,
                'capture_method': 'Real POSIX pseudo-terminal; exact ANSI cells rendered with Pillow',
                'expected_screen_text': expected}

    def finish(self, diff=False):
        if diff:
            self.send(b'q')
        else:
            self.send(b'\x1b', .1)
            self.send(b':q!\r')
        deadline = time.monotonic() + 4
        while self.proc.poll() is None and time.monotonic() < deadline:
            self.drain(.05)
        if self.proc.poll() is None:
            self.proc.kill()
            self.proc.wait()
            raise AssertionError('Application did not quit')
        expected = 1 if diff else 0
        if self.proc.returncode != expected:
            raise AssertionError('Unexpected exit {}'.format(self.proc.returncode))
        restored = termios.tcgetattr(self.slave) == self.before
        if not restored:
            raise AssertionError('Terminal settings were not restored')
        os.close(self.master)
        os.close(self.slave)
        return {'exit_code': self.proc.returncode, 'terminal_settings_restored': restored}


def seed_fixtures(root):
    """Small deterministic sample project, populated through normal application opens."""
    common = {
        'include/project.h': '#ifndef PROJECT_H\n#define PROJECT_H\n\n#define LIKEEDIT_TAB_WIDTH 4\nint run_project(const char *name);\n\n#endif\n',
        'tools/report.py': 'from pathlib import Path\n\ndef list_sources(root):\n    return sorted(Path(root).rglob("*.c"))\n\nfor source in list_sources("src"):\n    print(source)\n',
        'README.md': '# Sample project\n\nBuild with make or CMake.\nCompare two revisions with likeedit -d.\n',
        'docs/build.md': '# Build guide\n\nUse a C11 compiler and your preferred build system.\n',
        'src/config.c': '#include "project.h"\n\nconst unsigned default_limit = 8192;\n',
        'src/format.c': '#include <stdio.h>\n\nvoid write_label(const char *s) { puts(s); }\n',
        'tests/test_config.c': '#include <assert.h>\n\nint main(void) { assert(8192 > 0); return 0; }\n',
        '.editorconfig': 'root = true\n\n[*]\ncharset = utf-8\nindent_size = 4\n',
        'CMakeLists.txt': 'cmake_minimum_required(VERSION 3.16)\nproject(Sample LANGUAGES C)\nadd_executable(sample src/main.c)\n',
        'Makefile': 'all:\n\tcc -std=c11 src/main.c -o sample\n',
        'config/defaults.json': '{\n  "theme": "terminal",\n  "tab_width": 4,\n  "history_limit": 8192\n}\n',
        'docs/usage.md': '# Usage\n\nOpen several files and use F6/F7 to switch tabs.\n',
    }
    before = '''/* Sample project: prepare a build plan. */
#include <stdio.h>
#include <string.h>
#include "project.h"

static const unsigned worker_count = 2;
static const char *output_dir = "build";

int run_project(const char *name)
{
    if (name == NULL) {
        return 1;
    }

    printf("Project: %s\\n", name);
    printf("Workers: %u\\n", worker_count);
    printf("Output: %s\\n", output_dir);
    return 0;
}

int main(int argc, char **argv)
{
    const char *name = argc > 1 ? argv[1] : "demo";
    return run_project(name);
}
'''
    after = before.replace('worker_count = 2', 'worker_count = 4').replace('output_dir = "build"', 'output_dir = "out/release"').replace('name == NULL', 'name == NULL || *name == \'\\0\'').replace('return 1;', 'return 2;').replace('    return 0;\n}', '    puts("Build plan is ready.");\n    return 0;\n}')
    for revision in ('before', 'after'):
        dest = root / revision
        for name, contents in common.items():
            filename = dest / name
            filename.parent.mkdir(parents=True, exist_ok=True)
            filename.write_text(contents, encoding='utf-8')
        (dest / 'src/main.c').write_text(before if revision == 'before' else after, encoding='utf-8')
        (dest / 'cache').mkdir(exist_ok=True)
    (root / 'before/docs/legacy-notes.md').write_text('# Legacy notes\nOld format, kept for migration.\n')
    (root / 'after/docs/release-notes.md').write_text('# Release notes\nFour workers and revised output path.\n')
    (root / 'after/tests/test_format.c').write_text('int main(void) { return 0; }\n')
    (root / 'before/assets').mkdir(exist_ok=True)
    (root / 'after/assets').mkdir(exist_ok=True)
    (root / 'before/assets/palette.bin').write_bytes(b'\x00OLD\x10\xff')
    (root / 'after/assets/palette.bin').write_bytes(b'\x00NEW\x20\xff')
    (root / 'after/config/defaults.json').write_text(common['config/defaults.json'].replace('"theme": "terminal"', '"theme": "dark"'))
    (root / 'after/docs/build.md').write_text(common['docs/build.md'] + '\nTargets: Windows 10/11, Fedora 22, Ubuntu 22.04.\n')
    (root / 'before/src/project-data').write_text('legacy data\n')
    (root / 'after/src/project-data').mkdir(exist_ok=True)
    return common


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('binary', type=Path)
    parser.add_argument('--output', type=Path, default=Path(__file__).resolve().parent)
    args = parser.parse_args()
    binary = args.binary.resolve()
    output = args.output.resolve()
    output.mkdir(parents=True, exist_ok=True)
    version = subprocess.check_output([str(binary), '--version'], text=True).strip()
    if version != 'LikeEdit 1.4.0':
        raise SystemExit('Expected final 1.4.0 binary, got ' + version)
    fixture_dir = output / 'demo'
    seed_fixtures(fixture_dir)
    store = output / 'isolated-history' / 'history.v1'
    if store.exists():
        store.unlink()
    reports = []

    terminal = Terminal(binary, ['after/include/project.h', 'after/tools/report.py', 'after/README.md', 'after/src/main.c'], fixture_dir, store)
    terminal.send(b'jjjjjjjjjA ')
    reports.append(terminal.capture(output, 'LikeEdit-1.4.0-Editor', ['LikeEdit [EDIT]', 'main.c *', 'worker_count = 4', 'project.h']))
    reports[-1].update(terminal.finish())

    terminal = Terminal(binary, ['-d', 'before/src/main.c', 'after/src/main.c'], fixture_dir, store)
    reports.append(terminal.capture(output, 'LikeEdit-1.4.0-File-Diff', ['LikeEdit DIFF | READ ONLY | DIFFERENT', '> LEFT', 'RIGHT', 'before/src/main.c', 'after/src/main.c']))
    reports[-1].update(terminal.finish(diff=True))

    terminal = Terminal(binary, ['-d', 'before', 'after'], fixture_dir, store)
    terminal.send(b'nnn')
    reports.append(terminal.capture(output, 'LikeEdit-1.4.0-Directory-Diff', ['LikeEdit DIRECTORY DIFF', 'binary-different', 'type-mismatch', 'left-only', 'right-only', '0 errors']))
    reports[-1].update(terminal.finish(diff=True))

    history_files = ['after/README.md', 'after/CMakeLists.txt', 'after/Makefile', 'after/.editorconfig',
                     'after/config/defaults.json', 'after/docs/build.md', 'after/docs/usage.md',
                     'after/docs/release-notes.md', 'after/tests/test_config.c', 'after/tests/test_format.c',
                     'after/src/config.c', 'after/src/format.c', 'after/tools/report.py',
                     'after/include/project.h', 'after/src/main.c']
    terminal = Terminal(binary, history_files, fixture_dir, store)
    terminal.send(b':history text\r')
    terminal.send(b'jj')
    reports.append(terminal.capture(output, 'LikeEdit-1.4.0-File-History', ['HISTORY |', '/ 8192 files', 'newest first | terminal window', 'Double-click or Enter: open a new tab']))
    terminal.send(b'\x1b')
    reports[-1].update(terminal.finish())

    data = {'version': version, 'binary': str(binary), 'binary_sha256': hashlib.sha256(binary.read_bytes()).hexdigest(),
            'method': 'Captured output of the built application on Linux through real POSIX pseudo-terminals. ANSI terminal cells rendered exactly using Pillow.',
            'not_a_desktop_screenshot': True,
            'no_invented_ui': True,
            'font': FONT_PATH, 'palette': 'Campbell 16-color ANSI palette',
            'note': 'Graphical history could not run: Xorg could not create sockets in this executor. File History shows the real terminal fallback.',
            'captures': reports}
    (output / 'capture-report.json').write_text(json.dumps(data, indent=2) + '\n')
    print(json.dumps({'version': version, 'images': [r['name'] for r in reports], 'all_terminals_restored': all(r['terminal_settings_restored'] for r in reports)}, indent=2))


if __name__ == '__main__':
    main()
