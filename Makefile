# GNU Make; use gmake on systems where make is BSD make.
CC ?= cc
PREFIX ?= /usr/local
DESTDIR ?=
CFLAGS ?= -O2 -g
CPPFLAGS ?=
LDFLAGS ?=
PYTHON ?= python3
# POSIX default: built-in ANSI/termios. Optional backends: ncurses, system.
BACKEND ?= ansi
USE_SYSTEM_CONIO ?= 0
PKG_CONFIG ?= pkg-config
SYSTEM_CONIO_CFLAGS ?=
SYSTEM_CONIO_LIBS ?= -lconio
CORE = src/editor.o src/syntax.o src/platform.o src/history.o
DIFF = src/diff.o src/diff_dir.o
APP = src/main.o src/diff_ui.o src/history_window.o
EXE =
CONIO_LIBS =
CORE_LIBS =
ifeq ($(OS),Windows_NT)
EXE = .exe
CONIO_OBJECT = src/compat_win32.o
CORE_LIBS += -lshell32 -ladvapi32
CONIO_LIBS += $(CORE_LIBS) -lcomctl32 -luser32 -lgdi32
else
CPPFLAGS += -D_FILE_OFFSET_BITS=64
ifeq ($(USE_SYSTEM_CONIO),1)
BACKEND = system
endif
ifeq ($(BACKEND),system)
CPPFLAGS += -DLIKEEDIT_SYSTEM_CONIO=1 $(SYSTEM_CONIO_CFLAGS)
CONIO_OBJECT =
CONIO_LIBS += $(SYSTEM_CONIO_LIBS) $(shell $(PKG_CONFIG) --libs ncursesw 2>/dev/null)
else ifeq ($(BACKEND),ncurses)
CPPFLAGS += $(shell $(PKG_CONFIG) --cflags ncursesw 2>/dev/null)
CONIO_OBJECT = src/compat_ncurses.o
CONIO_LIBS += $(shell $(PKG_CONFIG) --libs ncursesw 2>/dev/null || echo -lncursesw)
else
CONIO_OBJECT = src/compat_conio.o
endif
endif
CPPFLAGS += -Iinclude
CFLAGS += -std=c11 -Wall -Wextra -Wpedantic
OBJECTS = $(CORE) $(DIFF) $(APP) $(CONIO_OBJECT)
TESTS = LikeEditCoreTests$(EXE) LikeEditDiffTests$(EXE) LikeEditDiffDirTests$(EXE) LikeEditHistoryTests$(EXE)

.PHONY: all clean check test install uninstall
all: likeedit$(EXE) likeedit_history.py
likeedit_history.py: ui/history_window.py
	cp "$<" "$@"
likeedit$(EXE): $(OBJECTS) | likeedit_history.py
	$(CC) $(LDFLAGS) -o $@ $^ $(CONIO_LIBS)
LikeEditCoreTests$(EXE): $(CORE) tests/test_core.o
	$(CC) $(LDFLAGS) -o $@ $^ $(CORE_LIBS)
LikeEditDiffTests$(EXE): $(DIFF) $(CORE) tests/test_diff.o
	$(CC) $(LDFLAGS) -o $@ $^ $(CORE_LIBS)
LikeEditDiffDirTests$(EXE): $(DIFF) $(CORE) tests/test_diff_dir.o
	$(CC) $(LDFLAGS) -o $@ $^ $(CORE_LIBS)
LikeEditHistoryTests$(EXE): $(CORE) tests/test_history.o
	$(CC) $(LDFLAGS) -o $@ $^ $(CORE_LIBS)
%.o: %.c
	$(CC) $(CPPFLAGS) $(CFLAGS) -MMD -MP -c -o $@ $<
-include $(OBJECTS:.o=.d) tests/test_core.d tests/test_diff.d tests/test_diff_dir.d tests/test_history.d
check test: likeedit$(EXE) $(TESTS)
	./LikeEditCoreTests$(EXE)
	./LikeEditDiffTests$(EXE)
	./LikeEditDiffDirTests$(EXE)
	./LikeEditHistoryTests$(EXE)
	$(PYTHON) tests/run_python_tests.py ./likeedit$(EXE)
install: likeedit$(EXE) likeedit_history.py
	install -d "$(DESTDIR)$(PREFIX)/bin" "$(DESTDIR)$(PREFIX)/libexec/likeedit"
	install -m 755 likeedit$(EXE) "$(DESTDIR)$(PREFIX)/bin/likeedit$(EXE)"
	install -m 644 ui/history_window.py "$(DESTDIR)$(PREFIX)/libexec/likeedit/history_window.py"
uninstall:
	rm -f "$(DESTDIR)$(PREFIX)/bin/likeedit$(EXE)" "$(DESTDIR)$(PREFIX)/libexec/likeedit/history_window.py"
clean:
	rm -f src/*.o src/*.d tests/*.o tests/*.d likeedit likeedit.exe likeedit_history.py $(TESTS)
