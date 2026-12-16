# Conio over ncurses (v1.0.0)

Portable C99 `conio.h` compatibility layer for **Linux, macOS, FreeBSD, OpenBSD,
NetBSD and other POSIX Unix systems with ncurses**. Implements an actual console
library on top of ncurses (no ANSI-only stub implementation). `conio_*` names are
exported from the shared/static library; optional source-level legacy aliases
mirror the DOS/Turbo C `conio.h` names.

## What is included

* `include/conio.h` — public C and C++-compatible API (no curses header required)
* `src/conio.c` — ncurses implementation
* `Makefile` — build static/shared libraries, examples, smoke test, install
* `CMakeLists.txt` / `cmake/` — CMake with installable target and pkg-config file
* `configure.ac` / `Makefile.am` — GNU Autotools / Libtool build
* `examples/` — modern and old-style source examples
* `tests/` — executable terminal integration test with Python PTY harness
* `docs/API.md`, `docs/conio.3` — API reference and manual
* `.github/workflows/ci.yml` — Linux/macOS build and test workflows

## Dependencies

Install ncurses **development headers and libraries**, a C99 compiler, and a
working terminal (`TERM` must be set and stdin/stdout connected to a TTY).

| Platform | Example dependency setup |
|---|---|
| Debian / Ubuntu | `sudo apt install build-essential libncurses-dev cmake pkg-config` |
| Fedora / RHEL | `sudo dnf install gcc make ncurses-devel cmake pkgconf-pkg-config` |
| Arch Linux | `sudo pacman -S base-devel ncurses cmake pkgconf` |
| macOS with Homebrew | `brew install ncurses cmake pkg-config automake autoconf libtool` |
| FreeBSD | `pkg install ncurses pkgconf cmake autoconf automake libtool` |

macOS generally includes a system curses, but Homebrew's wide-character ncurses
is recommended. When installed via Homebrew outside the standard include/link
paths, for example:

```sh
export PKG_CONFIG_PATH="$(brew --prefix ncurses)/lib/pkgconfig:$PKG_CONFIG_PATH"
```

On OpenBSD/NetBSD or other Unix systems, adjust `CPPFLAGS` / `LDFLAGS` or
`NCURSES_LIBS` if ncurses is in a nonstandard prefix.

## Build with CMake (recommended)

```sh
cmake -S . -B build-cmake -DCMAKE_BUILD_TYPE=Release
cmake --build build-cmake -j
ctest --test-dir build-cmake --output-on-failure
sudo cmake --install build-cmake
```

To make a static library: `-DCONIO_BUILD_SHARED=OFF`. To skip examples/tests,
pass `-DCONIO_BUILD_EXAMPLES=OFF -DCONIO_ENABLE_TESTS=OFF`.

Import from another CMake project:

```cmake
find_package(conio 1 CONFIG REQUIRED)
add_executable(myapp main.c)
target_link_libraries(myapp PRIVATE conio::conio)
```

## Build with GNU Make

```sh
make -j
make test             # needs Python 3 for a pseudo-terminal
sudo make install PREFIX=/usr/local
make clean
```

Install into a staging directory using `make install DESTDIR=/tmp/stage`.
On systems whose default `make` is BSD make, run `gmake` instead, or use CMake/Autotools.

## Build with Autotools

```sh
autoreconf -fi
./configure --prefix=/usr/local
make -j
make check
sudo make install
```

If Curses is not found automatically, set `CPPFLAGS`, `LDFLAGS` and optionally
`NCURSES_LIBS='-lncursesw'`. Build scripts do not vendor ncurses itself.

## Example

```c
#include <conio.h>

int main(void) {
    if (conio_init() != CONIO_OK) return 1;
    conio_clrscr();
    conio_textcolor(CONIO_YELLOW);
    conio_gotoxy(3, 2);
    conio_cprintf("Hello from conio on Unix!\n");
    conio_getch();
    conio_end();
    return 0;
}
```

Opt into the familiar spellings before including the header:

```c
#define CONIO_ENABLE_LEGACY_NAMES
#include <conio.h>

/* Now clrscr(), gotoxy(), cprintf(), getch(), textcolor(), etc. work. */
```

Do **not** enable the legacy name aliases in a source file that also includes
`curses.h`. In particular, POSIX `gettext` is not aliased because it conflicts
with internationalization libraries. Use `conio_read_rect()` instead.

## Compatibility boundaries and behavior

* Screen and window coordinates are **1-based**, with inclusive edges. Current
  window coordinates are relative; screen rectangle operations use absolute
  coordinates. Windows are ncurses-derived views of the same terminal screen.
* `conio_init()` calls `setlocale(LC_CTYPE, "")`, enters curses mode, enables
  keypad decoding, disables automatic input echo and configures cbreak mode.
  Call `conio_end()` before leaving the program.
* `conio_getch()` returns byte codes (0..255); recognized special keys yield
  a zero and then a DOS-like scan code on the next `conio_getch()` call. For
  modern code, prefer `conio_getkey()` or `conio_getwch()`.
* `conio_getwch()` handles Unicode characters if ncurses was built with wide
  character support. The text API requires the process terminal's locale to
  match the input/output encoding, typically UTF-8.
* Color model: sixteen DOS-style foreground colors (bright colors emulate bold
  on terminals without true 16-color support); eight distinct backgrounds.
  Bright backgrounds are accepted but generally mapped to their low 3 bits.
  Colors depend on ncurses color-pair availability and terminal capability.
* Rectangle snapshots (`conio_cell`) are **byte-only**, not lossless for emoji,
  combining marks, double-width symbols or complex Unicode graphemes.
* `conio_kbhit()` is non-blocking and preserves a pending key for later reads.
  `conio_settimeout(0)` makes reads non-blocking; `-1` restores blocking mode.
* ncurses updates are not thread-safe. Call this API from one console thread.
  It does not emulate DOS graphics/video memory, BIOS interrupts, direct I/O,
  or a particular physical keyboard scan-code implementation.
* Terminals resize; use `conio_screenwidth()`/`conio_screenheight()` again after
  a resize. An active subwindow is **not** resized automatically: recreate it.
* ncurses (or another compatible curses library) is an **external runtime
  dependency**. This package does not bundle a copy or alter ncurses licensing.
* `conio_init()` requires a valid interactive TTY. Piping output or running
  from a non-terminal session intentionally returns `CONIO_ERROR`.

## Test scope

The terminal smoke test checks terminal lifecycle, initialization and teardown,
viewport positioning, colors and attributes, region snapshot/move, scroll,
non-blocking keyboard operations, and suspend/resume. Run it with `make test` or
`ctest`. Color rendering and special-key translations depend on host terminal
capabilities. The CI workflows are included, but passing CI requires execution
on those operating systems; a local Linux build alone does not validate macOS
or each BSD variant.

## License

MIT for this wrapper. ncurses remains independently licensed.
