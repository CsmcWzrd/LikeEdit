# Source provenance and change record

## Base

- Original archive: LikeEdit-Unix-v1.1.0-source.zip
- Archive SHA-256: 22e756d20e8d7c4f0462b9d96b8b7d42aa03b5d49b67623a47f3b6142b6449d5
- Archive size: 126,840 bytes.
- Source project: “Port LikeEdit To Unix” in Console based editor.
- Base source version: 1.1.0.
- New package: LikeEdit Diff 1.2.0, created 12 December 2026.

The original archive was materialized and extracted for this task. The new implementation retains and extends its C editor and lexer. It is not a replacement assembled only from a remembered feature list. Historical base documentation is preserved under docs/history/ and describes the old version only.

## Changes

1. Added `likeedit -d` / `--diff` dispatch for two regular files or two directories.
2. Added exact UTF-8 line parsing, bounded Myers alignment, changed-block navigation, and unified patch generation.
3. Added recursive directory comparison with sorted relative paths, one-sided/empty directories, binary status, link policy, and error propagation.
4. Added a two-pane read-only terminal viewer and a directory browser with filtering, refresh, and file drilldown.
5. Added a dependency-free POSIX console backend and a native Windows console backend. Retained original ncurses and external LikeConio options.
6. Added UTF-8 Windows command-line/path handling and cross-platform editor save helpers.
7. Updated CMake/Make/Autotools and added a Visual Studio 2022 solution, CMake presets, and CI definitions.
8. Added independent randomized diff checks, patch reconstruction checks, directory fixtures, command-line checks, and pseudo-terminal integration checks.

The base archive does not supply a project-wide license file. This update adds no project-wide license. Generated GNU build support files retain their embedded notices.
