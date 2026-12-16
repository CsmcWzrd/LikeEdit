# Optional Conio and ncurses validation

Final status: **passed** for both optional terminal backends on the current Linux executor. These are checks of actual libraries, not API stubs. The final report below excludes preliminary exploratory runs.

## Source and libraries

- LikeEdit source: `LikeEdit-1.4.0`.
- External backend: authenticated `conio-ncurses-1.0.0`, compiled from its original `src/conio.c` without changes. Its source/header exactly match the copies bundled in `LikeEdit-1.4.0/third_party/conio-ncurses`.
- Alternative backend: the project's existing `src/compat_ncurses.c`, unchanged.
- Headers: official Debian `libncurses-dev_6.5+20250216-2_amd64.deb`, extracted privately.
- Runtime linkage: real shared `libncursesw.so.6` and `libtinfo.so.6` from the executor. A missing relative runtime symlink in the privately extracted development package initially caused a mixed static/shared test linkage; this staging problem was corrected before final validation. It did not require a project source change.
- Tests executed on the current Linux host. This report does not claim native macOS, BSD, Windows, Fedora 22, or Ubuntu 22.04 execution of the optional backends.

## Rendering fix

The original Conio library intentionally enables terminal scrolling. Filling the last cell in a full-screen editor redraw therefore scrolled away the first row. Before the fix, the editor's first row showed buffer text instead of tabs, and the file-diff first row showed paths instead of LEFT/RIGHT pane headers.

The frontend now reserves the lower-right cell only when compiled with `LIKEEDIT_SYSTEM_CONIO`. The guarded changes are in `src/main.c` (`cell`) and `src/diff_ui.c` (`at`, `fill`). They also account for a wide character that would end in that cell. The original Conio library and default/Windows terminal behavior are unchanged.

## Final results

| Validation | External original Conio | Bundled ncurses backend |
|---|---:|---:|
| Focused real-terminal rendered-screen/input checks | 25 / 25 passed | 25 / 25 passed |
| Selected existing CTest suites | 8 passed | 8 passed |
| Graphical-history interaction CTest | skipped, no display | skipped, no display |
| Original Conio library's own PTY smoke | passed | not applicable |

The focused checks verify first-row tab retention; Ctrl+T selection using an application-mode arrow; exact Unicode insertion/save; the other buffer's unchanged bytes; terminal history and independent third-tab opening; file-diff header/status positions; next/previous change navigation; Tab and arrow navigation; read-only preservation of diff inputs; directory filtering; opening a nested file pair and returning to the directory; correct exit codes; and restoration of terminal modes after all three sessions.

The selected existing CTest suites that passed are core, diff, diff_dir, history, history_python_compat, cli, history_gui_model, and terminal_editor. The GUI interaction test was skipped. The default-backend-specific terminal_diff and terminal_history tests were not included in this optional-backend subset. Mouse input and a native graphical history window were not tested here; the external original Conio API does not expose the project's mouse API.

## Reproduction

Install `pyte` in a validation environment and build the desired backend with the project's existing CMake options. The test is intentionally separate from default CTest:

```sh
python3 tests/test_ncurses_backends.py \
  --binary build-conio/likeedit --backend conio \
  --output build-conio/pty-evidence

python3 tests/test_ncurses_backends.py \
  --binary build-ncurses/likeedit --backend ncurses \
  --output build-ncurses/pty-evidence
```

`--backend` records a label in the result; the binary must already have been built with that backend.

Final evidence in this directory:

- `conio-final/results.json`, `ncurses-final/results.json`: every focused assertion and exit result.
- `conio-final/*.ansi`, `ncurses-final/*.ansi`: captured terminal bytes at each checkpoint.
- `conio-final/*.txt`, `ncurses-final/*.txt`: terminal cells decoded with pyte 0.8.2.
- `conio-ctest.log`, `ncurses-ctest.log`: existing test subset logs.
- `conio-library-smoke.log`: original library PTY smoke result.
- `conio-final-test.log`, `ncurses-final-test.log`: focused runner output.

Source identity:

- Original and bundled `conio.c` SHA-256: `1daa6e011ff6e935a851ef494b99368afab1069cd9d0ed8760bc62f2cdc2a899`.
- Original and bundled `conio.h` SHA-256: `97a7c8f9d92c8717e2da33841e5689e641fb47b3e590b612b38946a70ebb6946`.
