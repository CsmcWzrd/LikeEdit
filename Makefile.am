AM_CPPFLAGS = -I$(srcdir)/include -D_FILE_OFFSET_BITS=64
AM_CFLAGS = -std=c11 -Wall -Wextra -Wpedantic
bin_PROGRAMS = likeedit
COMMON_SOURCES = src/editor.c src/syntax.c src/platform.c src/history.c
DIFF_SOURCES = src/diff.c src/diff_dir.c
likeedit_SOURCES = src/main.c src/diff_ui.c src/history_window.c $(COMMON_SOURCES) $(DIFF_SOURCES)
likeedit_LDADD = $(CONIO_LIBS)
if SYSTEM_CONIO
AM_CPPFLAGS += -DLIKEEDIT_SYSTEM_CONIO=1
else
if NCURSES
likeedit_SOURCES += src/compat_ncurses.c
else
likeedit_SOURCES += src/compat_conio.c
endif
endif
check_PROGRAMS = LikeEditCoreTests LikeEditDiffTests LikeEditDiffDirTests LikeEditHistoryTests
LikeEditCoreTests_SOURCES = tests/test_core.c $(COMMON_SOURCES)
LikeEditDiffTests_SOURCES = tests/test_diff.c $(COMMON_SOURCES) $(DIFF_SOURCES)
LikeEditDiffDirTests_SOURCES = tests/test_diff_dir.c $(COMMON_SOURCES) $(DIFF_SOURCES)
LikeEditHistoryTests_SOURCES = tests/test_history.c $(COMMON_SOURCES)
TESTS = LikeEditCoreTests LikeEditDiffTests LikeEditDiffDirTests LikeEditHistoryTests
historyhelperdir = $(libexecdir)/likeedit
dist_historyhelper_DATA = ui/history_window.py
all-local: likeedit_history.py
likeedit_history.py: $(srcdir)/ui/history_window.py
	cp "$(srcdir)/ui/history_window.py" "$@"
CLEANFILES = likeedit_history.py
if HAVE_PYTHON
check-local:
	$(PYTHON) "$(srcdir)/tests/run_python_tests.py" "$(abs_builddir)/likeedit"
endif
EXTRA_DIST = README.md docs tests/pty_smoke.py tests/pty_diff.py tests/pty_history.py tests/test_history_gui.py tests/test_history_python34.py tests/run_python_tests.py tests/test_ncurses_backends.py tests/test_cli.py CMakeLists.txt CMakePresets.json .github windows include src/compat_win32.c src/compat_ncurses.c examples evidence SOURCE-MANIFEST.json packaging cmake third_party
