AM_CPPFLAGS = -I$(top_srcdir)/include
AM_CFLAGS = -std=c99 -Wall -Wextra -Wpedantic
lib_LTLIBRARIES = libconio.la
libconio_la_SOURCES = src/conio.c
libconio_la_LDFLAGS = -version-info 1:0:0 -no-undefined
libconio_la_LIBADD = $(NCURSES_LIBS)
include_HEADERS = include/conio.h
man_MANS = docs/conio.3
noinst_PROGRAMS = conio_demo conio_legacy_demo conio_smoke
conio_demo_SOURCES = examples/demo.c
conio_demo_LDADD = libconio.la
conio_legacy_demo_SOURCES = examples/legacy_demo.c
conio_legacy_demo_LDADD = libconio.la
conio_smoke_SOURCES = tests/smoke.c
conio_smoke_LDADD = libconio.la
TESTS = tests/run_pty.sh
EXTRA_DIST = README.md LICENSE docs/API.md tests/run_pty.py tests/run_pty.sh CMakeLists.txt Makefile cmake/conio.pc.in cmake/conioConfig.cmake.in .github/workflows/ci.yml
