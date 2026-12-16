# Source provenance and change record

## Base

- Original archive: LikeEdit-Unix-v1.1.0-source.zip
- Archive SHA-256: 22e756d20e8d7c4f0462b9d96b8b7d42aa03b5d49b67623a47f3b6142b6449d5
- Archive size: 126,840 bytes.
- Source project: “Port LikeEdit To Unix” in Console based editor.
- Base source version: 1.1.0.
- Initial diff package: LikeEdit Diff 1.2.0, created 12 December 2026.
- Previous update: **LikeEdit Diff 1.3.0**, created **14 December 2026**.
- Current update: **LikeEdit 1.4.0**, created **15 December 2026**.
- Immediate baseline: `LikeEdit-Diff-1.3.0-Source.zip`.
- Immediate baseline SHA-256: `60b9e8f373e457d01068bde9387c14e391ad1614947122636e617cd99e6610af`.

The original archive's bytes were verified against the Library-backed artifact. This implementation retains and extends its C editor and lexer. Historical base documentation is preserved under docs/history/ and describes the old version only. The 1.1.0 documentation records that its original port was a reimplementation under the source-access constraints then present; this release does not establish line-by-line equivalence with the earlier Windows-only editor.

The 1.3.0 working tree was extracted from the verified delivered 1.2.0 source ZIP. Historical 1.2.0 evidence is under `evidence/history-1.2.0/`; current validation is documented in `docs/VALIDATION.md` and the current evidence directory.

## Changes in 1.4.0

The input is the current saved `LikeEdit-Diff-1.3.0-Source.zip`, SHA-256
`60b9e8f373e457d01068bde9387c14e391ad1614947122636e617cd99e6610af` (290,974 bytes),
whose bytes matched the Library-backed local artifact before extraction. The
original Unix archive in this chat was also checked against its recorded hash.
The two-way diff, recursive browser, history and tabs therefore share the actual
editor source lineage rather than being copied into an unrelated replacement.

The feature baseline is the current saved diff package and full User Guide from
**Create cross platform diff tool**. The complete raw chat transcript was not
available from Personal Context in this session; no claim is made to have read
unavailable messages. `docs/FEATURES.md` maps the recovered features to code and
validation. The current task's new binary, compatibility and picture requirements
are recorded there separately.

1. Added explicit Fedora 22 (GLIBC 2.17 build baseline), Ubuntu 22.04 and Windows
   10/11 x64 build/audit targets with baseline CPU selection.
2. Reworked the Python/Tk history helper for Python 3.4-compatible syntax and
   APIs, retaining immutable history entries, Unicode path identities and the
   original private snapshot protocol.
3. Added older-Python compatibility tests and interpreter-aware test dispatch
   to CMake, GNU Make and Autotools.
4. Exercised release Linux binaries with the official Fedora 22 and Ubuntu 22.04
   dynamic loaders and C runtimes in private test directories. No host libraries
   were overwritten; the distributed executables were not patched for testing.
5. Captured actual editor, diff, directory and history terminal output as pictures.
6. Recovered the original `conio-ncurses-1.0.0.zip` from the named Conio project:
   379,454 bytes, SHA-256
   `64fd2ea51f3413a9fe2079ac4dac1f30db176fb2652c5e4131e26a443f05cdd0`.
   Its 36 source/build/documentation files are included unmodified under
   `third_party/conio-ncurses`; `third_party/ORIGINS.json` records every file hash.
   The library's own MIT license is retained. It does not change the license
   status of the editor itself. Genuine ncurses development files were used for
   optional backend compilation, rather than replacement header declarations.
7. Added frontend guards for the last cell of the screen when using the original
   Conio library. This prevents its scrolling output mode from moving the tab
   bar and diff headings. The library itself remains byte-for-byte unchanged.

Older validation documents and logs are under `docs/history/` and
`evidence/history-1.3.0/`; they describe those old builds only. The current report
is `docs/VALIDATION.md`.

## Changes in 1.3.0

1. Added `:history`, `:history clear`, and `:history text` in editor command mode.
2. Added an 8,192-entry persistent MRU history store with canonical UTF-8 paths, checksums, bounded parsing, private atomic writes, and interprocess locking.
3. Added a native Win32 history window and a packaged Python/Tk history window for POSIX/macOS, including search, full paths, double-click, and Enter selection.
4. Added independent new-tab reopening, visible tabs, F6/F7 switching, mouse tab selection, and a terminal history fallback.
5. Added bundled backend mouse input and double-click/wheel handling, including directory-diff drilldown.
6. Remembered successful editor opens/saves and explicitly viewed file pairs without filling history from directory scans.
7. Extended C, Python, GUI-model, and PTY tests and updated all build/install/package definitions for the new sources and GUI helper.

## Changes in 1.2.0

1. Added `likeedit -d` / `--diff` dispatch for two regular files or two directories.
2. Added exact UTF-8 line parsing, bounded Myers alignment, changed-block navigation, and unified patch generation.
3. Added recursive directory comparison with sorted relative paths, one-sided/empty directories, binary status, link policy, and error propagation.
4. Added a two-pane read-only terminal viewer and a directory browser with filtering, refresh, and file drilldown.
5. Added a dependency-free POSIX console backend and a native Windows console backend. Retained original ncurses and external LikeConio options.
6. Added UTF-8 Windows command-line/path handling and cross-platform editor save helpers.
7. Updated CMake/Make/Autotools and added a Visual Studio 2022 solution, CMake presets, and CI definitions.
8. Added independent randomized diff checks, patch reconstruction checks, directory fixtures, command-line checks, and pseudo-terminal integration checks.

The base archive does not supply a project-wide license file. This update adds no project-wide license. Generated GNU build support files retain their embedded notices.
