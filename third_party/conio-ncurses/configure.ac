AC_PREREQ([2.69])
AC_INIT([conio],[1.0.0],[maintainers@example.invalid])
AC_CONFIG_SRCDIR([src/conio.c])
AC_CONFIG_HEADERS([config.h])
AC_CONFIG_MACRO_DIRS([m4])
AM_INIT_AUTOMAKE([foreign subdir-objects])
LT_INIT
AC_PROG_CC
AC_PROG_INSTALL
AC_LANG([C])
AC_CHECK_HEADERS([curses.h ncurses.h ncursesw/curses.h],[],[],[])
AS_IF([test "x$ac_cv_header_curses_h" != xyes &&
       test "x$ac_cv_header_ncurses_h" != xyes &&
       test "x$ac_cv_header_ncursesw_curses_h" != xyes],
      [AC_MSG_ERROR([ncurses development headers are required])])
AC_ARG_VAR([NCURSES_LIBS],[ncurses linker flags, e.g. -lncursesw])
AS_IF([test "x$NCURSES_LIBS" = x], [
  AC_SEARCH_LIBS([initscr],[ncursesw ncurses curses],
    [AS_IF([test "x$ac_cv_search_initscr" != "xnone required"],
           [NCURSES_LIBS="$ac_cv_search_initscr"])],
    [AC_MSG_ERROR([ncurses library not found])])
])
AC_SUBST([NCURSES_LIBS])
AC_CONFIG_FILES([Makefile])
AC_OUTPUT
