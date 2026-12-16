# Source provenance and change record

## Base

- Original archive: LikeEdit-Unix-v1.1.0-source.zip
- Archive SHA-256: 22e756d20e8d7c4f0462b9d96b8b7d42aa03b5d49b67623a47f3b6142b6449d5
- Archive size: 126,840 bytes.
- Source project: “Port LikeEdit To Unix” in Console based editor.
- Base source version: 1.1.0.
- Initial diff package: LikeEdit Diff 1.2.0, created 12 December 2026.
- Current update: **LikeEdit Diff 1.3.0**, created **14 December 2026**.
- Immediate baseline: `LikeEdit-Diff-1.2.0-Source.zip`.
- Immediate baseline SHA-256: `8862de174c8dcdd93bb2391e9a3310f809a18f52c35e60607a035be3502e98fe`.

The original archive was materialized and extracted for this task. The new implementation retains and extends its C editor and lexer. It is not a replacement assembled only from a remembered feature list. Historical base documentation is preserved under docs/history/ and describes the old version only.

The 1.3.0 working tree was extracted from the verified delivered 1.2.0 source ZIP. Historical 1.2.0 evidence is under `evidence/history-1.2.0/`; current validation is documented in `docs/VALIDATION.md` and the current evidence directory.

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
