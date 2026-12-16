# GNU make entry point. Override CC, PREFIX, LIBS and CFLAGS.
CC ?= cc
AR ?= ar
RANLIB ?= ranlib
PKG_CONFIG ?= pkg-config
PREFIX ?= /usr/local
DESTDIR ?=
UNAME_S := $(shell uname -s)
SOEXT := so
ifeq ($(UNAME_S),Darwin)
SOEXT := dylib
endif

NCURSES_CFLAGS := $(shell $(PKG_CONFIG) --cflags ncursesw 2>/dev/null || $(PKG_CONFIG) --cflags ncurses 2>/dev/null)
NCURSES_LIBS := $(shell $(PKG_CONFIG) --libs ncursesw 2>/dev/null || $(PKG_CONFIG) --libs ncurses 2>/dev/null || printf '%s' '-lncursesw')
CPPFLAGS ?=
CFLAGS ?= -O2 -g
LDFLAGS ?=
CPPFLAGS += -Iinclude $(NCURSES_CFLAGS)
override CFLAGS += -std=c99 -fPIC -Wall -Wextra -Wpedantic
LDLIBS += $(NCURSES_LIBS)

.PHONY: all static shared examples test install clean distclean
all: static shared examples
static: build/libconio.a
shared: build/libconio.$(SOEXT)
examples: build/conio_demo build/conio_legacy_demo
build:
	mkdir -p build
build/conio.o: src/conio.c include/conio.h | build
	$(CC) $(CPPFLAGS) $(CFLAGS) -c $< -o $@
build/libconio.a: build/conio.o
	$(AR) rcs $@ $^
	$(RANLIB) $@
build/libconio.so: build/conio.o
	$(CC) -shared $(LDFLAGS) -Wl,-soname,libconio.so.1 -o $@ $^ $(LDLIBS)
build/libconio.dylib: build/conio.o
	$(CC) -dynamiclib $(LDFLAGS) -install_name $(PREFIX)/lib/libconio.dylib -o $@ $^ $(LDLIBS)
build/conio_demo: examples/demo.c build/libconio.a
	$(CC) $(CPPFLAGS) $(CFLAGS) $(LDFLAGS) -o $@ $< build/libconio.a $(LDLIBS)
build/conio_legacy_demo: examples/legacy_demo.c build/libconio.a
	$(CC) $(CPPFLAGS) $(CFLAGS) $(LDFLAGS) -o $@ $< build/libconio.a $(LDLIBS)
build/conio_smoke: tests/smoke.c build/libconio.a
	$(CC) $(CPPFLAGS) $(CFLAGS) $(LDFLAGS) -o $@ $< build/libconio.a $(LDLIBS)
test: build/conio_smoke
	python3 tests/run_pty.py build/conio_smoke
install: all
	install -d $(DESTDIR)$(PREFIX)/include $(DESTDIR)$(PREFIX)/lib $(DESTDIR)$(PREFIX)/share/man/man3
	install -m 644 include/conio.h $(DESTDIR)$(PREFIX)/include/conio.h
	install -m 644 build/libconio.a $(DESTDIR)$(PREFIX)/lib/libconio.a
	install -m 644 build/libconio.$(SOEXT) $(DESTDIR)$(PREFIX)/lib/libconio.$(SOEXT)
ifeq ($(SOEXT),so)
	ln -sf libconio.so $(DESTDIR)$(PREFIX)/lib/libconio.so.1
endif
	install -m 644 docs/conio.3 $(DESTDIR)$(PREFIX)/share/man/man3/conio.3
clean:
	rm -rf build
distclean: clean
