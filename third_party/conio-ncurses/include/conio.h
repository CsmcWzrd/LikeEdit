#ifndef CONIO_NCURSES_H
#define CONIO_NCURSES_H

/* Portable, ncurses-backed conio compatibility API. C99 or later. */
#include <stddef.h>
#include <stdint.h>
#include <wchar.h>

#define CONIO_VERSION_MAJOR 1
#define CONIO_VERSION_MINOR 0
#define CONIO_VERSION_PATCH 0
#define CONIO_OK 0
#define CONIO_ERROR (-1)

#if defined(_WIN32) && defined(CONIO_BUILD_SHARED)
#  define CONIO_API __declspec(dllexport)
#elif defined(_WIN32) && defined(CONIO_USE_SHARED)
#  define CONIO_API __declspec(dllimport)
#elif defined(__GNUC__) && __GNUC__ >= 4
#  define CONIO_API __attribute__((visibility("default")))
#else
#  define CONIO_API
#endif

#ifdef __cplusplus
extern "C" {
#endif

enum conio_color {
    CONIO_BLACK = 0, CONIO_BLUE = 1, CONIO_GREEN = 2,
    CONIO_CYAN = 3, CONIO_RED = 4, CONIO_MAGENTA = 5,
    CONIO_BROWN = 6, CONIO_LIGHTGRAY = 7, CONIO_DARKGRAY = 8,
    CONIO_LIGHTBLUE = 9, CONIO_LIGHTGREEN = 10,
    CONIO_LIGHTCYAN = 11, CONIO_LIGHTRED = 12,
    CONIO_LIGHTMAGENTA = 13, CONIO_YELLOW = 14,
    CONIO_WHITE = 15
};

enum conio_cursor {
    CONIO_CURSOR_HIDDEN = 0, CONIO_CURSOR_NORMAL = 1,
    CONIO_CURSOR_BLOCK = 2
};

/* Return values from conio_getkey(): values >= CONIO_KEY_BASE are non-text. */
enum conio_key {
    CONIO_KEY_BASE = 0x110000,
    CONIO_KEY_UP, CONIO_KEY_DOWN, CONIO_KEY_LEFT, CONIO_KEY_RIGHT,
    CONIO_KEY_HOME, CONIO_KEY_END, CONIO_KEY_PAGEUP, CONIO_KEY_PAGEDOWN,
    CONIO_KEY_INSERT, CONIO_KEY_DELETE,
    CONIO_KEY_F1, CONIO_KEY_F2, CONIO_KEY_F3, CONIO_KEY_F4,
    CONIO_KEY_F5, CONIO_KEY_F6, CONIO_KEY_F7, CONIO_KEY_F8,
    CONIO_KEY_F9, CONIO_KEY_F10, CONIO_KEY_F11, CONIO_KEY_F12,
    CONIO_KEY_RESIZE, CONIO_KEY_BACKTAB, CONIO_KEY_UNKNOWN
};

typedef struct conio_text_info {
    int winleft, wintop, winright, winbottom; /* 1-based inclusive */
    int screenwidth, screenheight;
    int curx, cury;                    /* viewport-relative 1-based */
    uint8_t attribute, normattr;
} conio_text_info;

typedef struct conio_cell {
    unsigned char character;          /* single-byte character only */
    uint8_t attribute;                /* DOS-style text attribute */
} conio_cell;

/* Lifecycle: conio_init() must succeed before other operations. */
CONIO_API int conio_init(void);
CONIO_API void conio_end(void);
CONIO_API int conio_is_initialized(void);
CONIO_API int conio_refresh(void);
CONIO_API int conio_suspend(void);    /* restore terminal temporarily */
CONIO_API int conio_resume(void);

/* Positions use 1-based coordinates relative to the active window. */
CONIO_API int conio_window(int left, int top, int right, int bottom);
CONIO_API int conio_reset_window(void);
CONIO_API int conio_gotoxy(int x, int y);
CONIO_API int conio_wherex(void);
CONIO_API int conio_wherey(void);
CONIO_API int conio_screenwidth(void);
CONIO_API int conio_screenheight(void);
CONIO_API int conio_gettextinfo(conio_text_info *info);
CONIO_API int conio_setcursor(int visibility);
CONIO_API int conio_clrscr(void);     /* clear current viewport */
CONIO_API int conio_clearscreen(void);/* clear entire screen */
CONIO_API int conio_clreol(void);
CONIO_API int conio_delline(void);
CONIO_API int conio_insline(void);
CONIO_API int conio_scroll(int lines);/* positive: up, negative: down */

/* DOS low 4 bits are foreground; bits 4-6 background; bit 7 blink. */
CONIO_API int conio_textcolor(int foreground);
CONIO_API int conio_textbackground(int background);
CONIO_API int conio_textattr(int attribute);
CONIO_API int conio_normvideo(void);
CONIO_API int conio_highvideo(void);
CONIO_API int conio_lowvideo(void);
CONIO_API int conio_has_colors(void);
CONIO_API int conio_color_count(void);

/* Text output is locale-dependent. UTF-8 requires a UTF-8 locale. */
CONIO_API int conio_putch(int c);
CONIO_API int conio_putwch(wchar_t ch);
CONIO_API int conio_cputs(const char *s);
CONIO_API int conio_cputws(const wchar_t *s);
CONIO_API int conio_cprintf(const char *format, ...);
CONIO_API int conio_beep(void);
CONIO_API int conio_delay(unsigned int milliseconds);

/* Keyboard: getch() returns 0 then a DOS scan code for supported special keys.
 * getkey() returns CONIO_KEY_* for special keys and 0..255 for byte input.
 * getwch() reads a Unicode code point or a CONIO_KEY_* special key.
 */
CONIO_API int conio_getch(void);
CONIO_API int conio_getche(void);
CONIO_API int conio_kbhit(void);
CONIO_API int conio_ungetch(int c);
CONIO_API int conio_getkey(void);
CONIO_API int conio_getwch(void);
CONIO_API int conio_settimeout(int milliseconds); /* -1 = blocking */
CONIO_API char *conio_cgets_s(char *buffer, size_t capacity);

/* Rectangles are absolute 1-based screen coordinates, inclusive. Cells are
 * row-major; the caller must allocate (right-left+1)*(bottom-top+1) cells.
 * Snapshots are byte-oriented, not lossless for complex Unicode glyphs.
 */
CONIO_API int conio_read_rect(int left, int top, int right, int bottom,
                              conio_cell *out, size_t capacity);
CONIO_API int conio_write_rect(int left, int top, int right, int bottom,
                               const conio_cell *cells, size_t count);
CONIO_API int conio_move_rect(int left, int top, int right, int bottom,
                              int destination_left, int destination_top);

#ifdef __cplusplus
}
#endif

/* Classic conio spellings are opt-in: useful on legacy applications, but may
 * collide with curses.h, gettext(), or compiler-specific libraries.
 * Define CONIO_ENABLE_LEGACY_NAMES before including conio.h. Do NOT include
 * curses.h in the same translation unit with these aliases.
 */
#ifdef CONIO_ENABLE_LEGACY_NAMES
#  define BLACK CONIO_BLACK
#  define BLUE CONIO_BLUE
#  define GREEN CONIO_GREEN
#  define CYAN CONIO_CYAN
#  define RED CONIO_RED
#  define MAGENTA CONIO_MAGENTA
#  define BROWN CONIO_BROWN
#  define LIGHTGRAY CONIO_LIGHTGRAY
#  define DARKGRAY CONIO_DARKGRAY
#  define LIGHTBLUE CONIO_LIGHTBLUE
#  define LIGHTGREEN CONIO_LIGHTGREEN
#  define LIGHTCYAN CONIO_LIGHTCYAN
#  define LIGHTRED CONIO_LIGHTRED
#  define LIGHTMAGENTA CONIO_LIGHTMAGENTA
#  define YELLOW CONIO_YELLOW
#  define WHITE CONIO_WHITE
#  define _NOCURSOR CONIO_CURSOR_HIDDEN
#  define _NORMALCURSOR CONIO_CURSOR_NORMAL
#  define _SOLIDCURSOR CONIO_CURSOR_BLOCK
#  define clrscr conio_clrscr
#  define clreol conio_clreol
#  define gotoxy conio_gotoxy
#  define wherex conio_wherex
#  define wherey conio_wherey
#  define textcolor conio_textcolor
#  define textbackground conio_textbackground
#  define textattr conio_textattr
#  define normvideo conio_normvideo
#  define highvideo conio_highvideo
#  define lowvideo conio_lowvideo
#  define cprintf conio_cprintf
#  define cputs conio_cputs
#  define putch conio_putch
#  define getch conio_getch
#  define getche conio_getche
#  define kbhit conio_kbhit
#  define ungetch conio_ungetch
#  define window conio_window
#  define delline conio_delline
#  define insline conio_insline
#  define delay conio_delay
#  define _setcursortype conio_setcursor
/* Deliberately no gettext alias: collides with POSIX/libintl gettext(). */
#endif
#endif
