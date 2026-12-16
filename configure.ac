AC_PREREQ([2.69])
AC_INIT([LikeEdit],[1.4.0])
AC_CONFIG_SRCDIR([src/main.c])
AC_CONFIG_HEADERS([config.h])
AM_INIT_AUTOMAKE([foreign subdir-objects])
AC_PROG_CC
AC_PROG_INSTALL
AC_USE_SYSTEM_EXTENSIONS
AC_SYS_LARGEFILE
AM_PATH_PYTHON([3.4],[],[:])
AM_CONDITIONAL([HAVE_PYTHON],[test "x$PYTHON" != "x:"])
AC_ARG_WITH([system-conio],
  [AS_HELP_STRING([--with-system-conio],[link against installed LikeConio 1.0])],
  [],[with_system_conio=no])
AC_ARG_WITH([ncurses],
  [AS_HELP_STRING([--with-ncurses],[use ncursesw instead of the built-in POSIX terminal])],
  [],[with_ncurses=no])
CONIO_LIBS=""
AS_IF([test "x$with_system_conio" = "xyes"], [
  AC_CHECK_HEADER([conio.h],[],[AC_MSG_ERROR([conio.h not found; install LikeConio])])
  AC_SEARCH_LIBS([wget_wch],[ncursesw ncurses curses],[],[])
  AC_CHECK_LIB([conio],[conio_init],[CONIO_LIBS="-lconio $LIBS"],
    [AC_MSG_ERROR([LikeConio library not found; set LDFLAGS])])
], [test "x$with_ncurses" = "xyes"], [
  AC_CHECK_HEADER([ncurses.h],[],[AC_MSG_ERROR([ncurses.h is required])])
  AC_SEARCH_LIBS([wget_wch],[ncursesw ncurses curses],
    [AS_IF([test "x$ac_cv_search_wget_wch" = "xnone required"],
      [CONIO_LIBS=""],[CONIO_LIBS="$ac_cv_search_wget_wch"])],
    [AC_MSG_ERROR([wide-character ncurses is required])])
])
AC_SUBST([CONIO_LIBS])
AM_CONDITIONAL([SYSTEM_CONIO],[test "x$with_system_conio" = "xyes"])
AM_CONDITIONAL([NCURSES],[test "x$with_ncurses" = "xyes"])
AC_CONFIG_FILES([Makefile])
AC_OUTPUT
