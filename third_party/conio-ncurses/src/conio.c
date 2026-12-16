#define _POSIX_C_SOURCE 200809L
#define _XOPEN_SOURCE 700
#define _XOPEN_SOURCE_EXTENDED 1
#include "conio.h"

#if defined(__has_include)
# if __has_include(<ncursesw/curses.h>)
#  include <ncursesw/curses.h>
# elif __has_include(<ncurses.h>)
#  include <ncurses.h>
# else
#  include <curses.h>
# endif
#else
# include <curses.h>
#endif

#include <errno.h>
#include <limits.h>
#include <locale.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>
#include <unistd.h>

/* One console, one owner. ncurses and this API are not thread-safe. */
static int initialized = 0;
static int suspended = 0;
static WINDOW *active = NULL;
static int left_edge = 1, top_edge = 1, right_edge = 0, bottom_edge = 0;
static int fg_color = CONIO_LIGHTGRAY, bg_color = CONIO_BLACK;
static int blinking = 0, intensity = 0, input_timeout = -1;
static int held_key = ERR, pending_scan = -1;
static short pair_table[8][8];
static short next_pair = 1;

static const short dos_to_curses[8] = {
    COLOR_BLACK, COLOR_BLUE, COLOR_GREEN, COLOR_CYAN,
    COLOR_RED, COLOR_MAGENTA, COLOR_YELLOW, COLOR_WHITE
};

static int ready(void) { return initialized && !suspended && active != NULL; }

static int viewport_height(void) { return bottom_edge - top_edge + 1; }
static int viewport_width(void) { return right_edge - left_edge + 1; }

static uint8_t current_attribute(void) {
    return (uint8_t)((fg_color & 15) | ((bg_color & 7) << 4) |
                     (blinking ? 0x80 : 0));
}

static int apply_attributes(void) {
    attr_t flags = A_NORMAL;
    short pair = 0;
    if (!ready()) return CONIO_ERROR;
    if (has_colors()) {
        int f = fg_color & 7, b = bg_color & 7;
        if (pair_table[f][b] == 0 && next_pair < COLOR_PAIRS) {
            if (init_pair(next_pair, dos_to_curses[f], dos_to_curses[b]) == OK) {
                pair_table[f][b] = next_pair++;
            }
        }
        pair = pair_table[f][b];
    }
    if ((fg_color & 8) || intensity) flags |= A_BOLD;
    if (blinking) flags |= A_BLINK;
    if ((bg_color & 8) && !has_colors()) flags |= A_REVERSE;
    return wattr_set(active, flags, pair, NULL) == OK ? CONIO_OK : CONIO_ERROR;
}

int conio_init(void) {
    int rows, cols;
    if (initialized) return conio_resume();
    if (!isatty(STDIN_FILENO) || !isatty(STDOUT_FILENO)) return CONIO_ERROR;
    if (!getenv("TERM") || !*getenv("TERM")) return CONIO_ERROR;
    (void)setlocale(LC_CTYPE, "");
    if (initscr() == NULL) return CONIO_ERROR;
    initialized = 1;
    suspended = 0;
    active = stdscr;
    if (cbreak() == ERR || noecho() == ERR || keypad(stdscr, TRUE) == ERR) {
        conio_end();
        return CONIO_ERROR;
    }
    (void)intrflush(stdscr, FALSE);
    (void)scrollok(stdscr, TRUE);
    (void)start_color();
    /* Do not call use_default_colors(): DOS black-on-gray must be predictable. */
    memset(pair_table, 0, sizeof(pair_table));
    next_pair = 1;
    getmaxyx(stdscr, rows, cols);
    left_edge = top_edge = 1;
    right_edge = cols;
    bottom_edge = rows;
    fg_color = CONIO_LIGHTGRAY;
    bg_color = CONIO_BLACK;
    blinking = intensity = 0;
    input_timeout = -1;
    held_key = ERR;
    pending_scan = -1;
    return apply_attributes();
}

void conio_end(void) {
    if (!initialized) return;
    if (active != NULL && active != stdscr) (void)delwin(active);
    active = NULL;
    if (!suspended) (void)endwin();
    initialized = 0;
    suspended = 0;
    held_key = ERR;
    pending_scan = -1;
}

int conio_is_initialized(void) { return initialized; }

int conio_suspend(void) {
    if (!ready()) return CONIO_ERROR;
    if (def_prog_mode() == ERR || endwin() == ERR) return CONIO_ERROR;
    suspended = 1;
    return CONIO_OK;
}

int conio_resume(void) {
    if (!initialized) return CONIO_ERROR;
    if (!suspended) return CONIO_OK;
    if (reset_prog_mode() == ERR) return CONIO_ERROR;
    suspended = 0;
    return conio_refresh();
}

int conio_refresh(void) {
    if (!ready()) return CONIO_ERROR;
    return wrefresh(active) == OK ? CONIO_OK : CONIO_ERROR;
}

int conio_screenwidth(void) {
    if (!ready()) return CONIO_ERROR;
    return getmaxx(stdscr);
}

int conio_screenheight(void) {
    if (!ready()) return CONIO_ERROR;
    return getmaxy(stdscr);
}

int conio_reset_window(void) {
    int rows, cols;
    if (!ready()) return CONIO_ERROR;
    if (active != stdscr) {
        (void)delwin(active);
        active = stdscr;
    }
    getmaxyx(stdscr, rows, cols);
    left_edge = top_edge = 1;
    right_edge = cols;
    bottom_edge = rows;
    (void)wtimeout(active, input_timeout);
    return apply_attributes();
}

int conio_window(int left, int top, int right, int bottom) {
    WINDOW *replacement;
    int height, width;
    if (!ready()) return CONIO_ERROR;
    getmaxyx(stdscr, height, width);
    if (left < 1 || top < 1 || right < left || bottom < top ||
        right > width || bottom > height) return CONIO_ERROR;
    if (left == 1 && top == 1 && right == width && bottom == height)
        return conio_reset_window();
    replacement = derwin(stdscr, bottom - top + 1, right - left + 1,
                         top - 1, left - 1);
    if (replacement == NULL) return CONIO_ERROR;
    (void)keypad(replacement, TRUE);
    (void)scrollok(replacement, TRUE);
    (void)wtimeout(replacement, input_timeout);
    if (active != stdscr) (void)delwin(active);
    active = replacement;
    left_edge = left;
    top_edge = top;
    right_edge = right;
    bottom_edge = bottom;
    (void)wmove(active, 0, 0);
    return apply_attributes();
}

int conio_gotoxy(int x, int y) {
    if (!ready() || x < 1 || y < 1 ||
        x > viewport_width() || y > viewport_height()) return CONIO_ERROR;
    return wmove(active, y - 1, x - 1) == OK ? CONIO_OK : CONIO_ERROR;
}

int conio_wherex(void) { return ready() ? getcurx(active) + 1 : CONIO_ERROR; }
int conio_wherey(void) { return ready() ? getcury(active) + 1 : CONIO_ERROR; }

int conio_gettextinfo(conio_text_info *info) {
    if (!ready() || info == NULL) return CONIO_ERROR;
    info->winleft = left_edge;
    info->wintop = top_edge;
    info->winright = right_edge;
    info->winbottom = bottom_edge;
    info->screenwidth = getmaxx(stdscr);
    info->screenheight = getmaxy(stdscr);
    info->curx = conio_wherex();
    info->cury = conio_wherey();
    info->attribute = current_attribute();
    info->normattr = 7;
    return CONIO_OK;
}

int conio_setcursor(int visibility) {
    if (!ready() || visibility < 0 || visibility > 2) return CONIO_ERROR;
    return curs_set(visibility) == ERR ? CONIO_ERROR : CONIO_OK;
}

int conio_clrscr(void) {
    if (!ready()) return CONIO_ERROR;
    if (werase(active) == ERR || wmove(active, 0, 0) == ERR) return CONIO_ERROR;
    return conio_refresh();
}

int conio_clearscreen(void) {
    if (!ready()) return CONIO_ERROR;
    if (werase(stdscr) == ERR || wmove(stdscr, 0, 0) == ERR) return CONIO_ERROR;
    return wrefresh(stdscr) == OK ? CONIO_OK : CONIO_ERROR;
}

int conio_clreol(void) {
    if (!ready()) return CONIO_ERROR;
    if (wclrtoeol(active) == ERR) return CONIO_ERROR;
    return conio_refresh();
}

int conio_delline(void) {
    if (!ready()) return CONIO_ERROR;
    if (wdeleteln(active) == ERR) return CONIO_ERROR;
    return conio_refresh();
}

int conio_insline(void) {
    if (!ready()) return CONIO_ERROR;
    if (winsertln(active) == ERR) return CONIO_ERROR;
    return conio_refresh();
}

int conio_scroll(int lines) {
    if (!ready()) return CONIO_ERROR;
    if (wscrl(active, lines) == ERR) return CONIO_ERROR;
    return conio_refresh();
}

int conio_textcolor(int foreground) {
    if (!ready() || foreground < 0 || foreground > 15) return CONIO_ERROR;
    fg_color = foreground;
    return apply_attributes();
}

int conio_textbackground(int background) {
    if (!ready() || background < 0 || background > 15) return CONIO_ERROR;
    bg_color = background;
    return apply_attributes();
}

int conio_textattr(int attribute) {
    if (!ready() || attribute < 0 || attribute > 255) return CONIO_ERROR;
    fg_color = attribute & 15;
    bg_color = (attribute >> 4) & 7;
    blinking = (attribute & 128) != 0;
    intensity = 0;
    return apply_attributes();
}

int conio_normvideo(void) { return conio_textattr(7); }
int conio_highvideo(void) {
    if (!ready()) return CONIO_ERROR;
    intensity = 1;
    return apply_attributes();
}
int conio_lowvideo(void) {
    if (!ready()) return CONIO_ERROR;
    intensity = 0;
    fg_color &= 7;
    return apply_attributes();
}

int conio_has_colors(void) { return ready() && has_colors() ? 1 : 0; }
int conio_color_count(void) { return ready() && has_colors() ? COLORS : 0; }

int conio_putch(int c) {
    if (!ready() || c < 0 || c > UCHAR_MAX) return CONIO_ERROR;
    if (waddch(active, (chtype)(unsigned char)c) == ERR) return CONIO_ERROR;
    (void)conio_refresh();
    return c;
}

int conio_putwch(wchar_t ch) {
    if (!ready() || (wint_t)ch == WEOF) return CONIO_ERROR;
#if defined(NCURSES_WIDECHAR) && NCURSES_WIDECHAR
    wchar_t s[2];
    s[0] = ch;
    s[1] = L'\0';
    if (waddnwstr(active, s, 1) == ERR) return CONIO_ERROR;
#else
    char buffer[MB_LEN_MAX];
    mbstate_t state;
    size_t count;
    memset(&state, 0, sizeof(state));
    count = wcrtomb(buffer, ch, &state);
    if (count == (size_t)-1 || waddnstr(active, buffer, (int)count) == ERR)
        return CONIO_ERROR;
#endif
    (void)conio_refresh();
    return (int)ch;
}

int conio_cputs(const char *s) {
    if (!ready() || s == NULL) return CONIO_ERROR;
    if (waddstr(active, s) == ERR) return CONIO_ERROR;
    return conio_refresh();
}

int conio_cputws(const wchar_t *s) {
    if (!ready() || s == NULL) return CONIO_ERROR;
#if defined(NCURSES_WIDECHAR) && NCURSES_WIDECHAR
    if (waddwstr(active, s) == ERR) return CONIO_ERROR;
#else
    mbstate_t state;
    const wchar_t *ptr = s;
    size_t len;
    char *buffer;
    memset(&state, 0, sizeof(state));
    len = wcsrtombs(NULL, &ptr, 0, &state);
    if (len == (size_t)-1 || len == SIZE_MAX) return CONIO_ERROR;
    buffer = (char *)malloc(len + 1);
    if (!buffer) return CONIO_ERROR;
    memset(&state, 0, sizeof(state));
    ptr = s;
    if (wcsrtombs(buffer, &ptr, len + 1, &state) == (size_t)-1) {
        free(buffer);
        return CONIO_ERROR;
    }
    if (waddstr(active, buffer) == ERR) { free(buffer); return CONIO_ERROR; }
    free(buffer);
#endif
    return conio_refresh();
}

int conio_cprintf(const char *format, ...) {
    va_list ap, copy;
    int length, status;
    char *buffer;
    if (!ready() || format == NULL) return CONIO_ERROR;
    va_start(ap, format);
    va_copy(copy, ap);
    length = vsnprintf(NULL, 0, format, copy);
    va_end(copy);
    if (length < 0 || length == INT_MAX) { va_end(ap); return CONIO_ERROR; }
    buffer = (char *)malloc((size_t)length + 1);
    if (!buffer) { va_end(ap); return CONIO_ERROR; }
    status = vsnprintf(buffer, (size_t)length + 1, format, ap);
    va_end(ap);
    if (status != length || waddstr(active, buffer) == ERR) {
        free(buffer);
        return CONIO_ERROR;
    }
    free(buffer);
    return conio_refresh() == CONIO_OK ? length : CONIO_ERROR;
}

int conio_beep(void) { return ready() && beep() == OK ? CONIO_OK : CONIO_ERROR; }

int conio_delay(unsigned int milliseconds) {
    struct timespec req, rem;
    req.tv_sec = (time_t)(milliseconds / 1000u);
    req.tv_nsec = (long)(milliseconds % 1000u) * 1000000L;
    while (nanosleep(&req, &rem) == -1) {
        if (errno != EINTR) return CONIO_ERROR;
        req = rem;
    }
    return CONIO_OK;
}

static int next_raw_key(void) {
    int key;
    if (!ready()) return ERR;
    if (held_key != ERR) {
        key = held_key;
        held_key = ERR;
        return key;
    }
    return wgetch(active);
}

int conio_settimeout(int milliseconds) {
    if (!ready() || milliseconds < -1) return CONIO_ERROR;
    input_timeout = milliseconds;
    wtimeout(active, milliseconds);
    return CONIO_OK;
}

int conio_kbhit(void) {
    if (!ready()) return 0;
    if (held_key != ERR || pending_scan >= 0) return 1;
    wtimeout(active, 0);
    held_key = wgetch(active);
    wtimeout(active, input_timeout);
    return held_key != ERR ? 1 : 0;
}

int conio_ungetch(int c) {
    if (!ready() || held_key != ERR || c < 0 || c > 255) return CONIO_ERROR;
    held_key = c;
    return c;
}

static int normalized_key(int key) {
    switch (key) {
    case KEY_UP: return CONIO_KEY_UP;
    case KEY_DOWN: return CONIO_KEY_DOWN;
    case KEY_LEFT: return CONIO_KEY_LEFT;
    case KEY_RIGHT: return CONIO_KEY_RIGHT;
    case KEY_HOME: return CONIO_KEY_HOME;
    case KEY_END: return CONIO_KEY_END;
    case KEY_PPAGE: return CONIO_KEY_PAGEUP;
    case KEY_NPAGE: return CONIO_KEY_PAGEDOWN;
    case KEY_IC: return CONIO_KEY_INSERT;
    case KEY_DC: return CONIO_KEY_DELETE;
    case KEY_BTAB: return CONIO_KEY_BACKTAB;
#ifdef KEY_ENTER
    case KEY_ENTER: return '\n';
#endif
#ifdef KEY_BACKSPACE
    case KEY_BACKSPACE: return 8;
#endif
#ifdef KEY_RESIZE
    case KEY_RESIZE: return CONIO_KEY_RESIZE;
#endif
    default:
        if (key >= KEY_F(1) && key <= KEY_F(12))
            return CONIO_KEY_F1 + key - KEY_F(1);
        if (key >= 0 && key <= 255) return key;
        return CONIO_KEY_UNKNOWN;
    }
}

int conio_getkey(void) {
    int raw;
    if (!ready()) return CONIO_ERROR;
    if (pending_scan >= 0) {
        raw = pending_scan;
        pending_scan = -1;
        return raw;
    }
    raw = next_raw_key();
    return raw == ERR ? CONIO_ERROR : normalized_key(raw);
}

static int scan_code(int key) {
    switch (key) {
    case CONIO_KEY_UP: return 72;
    case CONIO_KEY_DOWN: return 80;
    case CONIO_KEY_LEFT: return 75;
    case CONIO_KEY_RIGHT: return 77;
    case CONIO_KEY_HOME: return 71;
    case CONIO_KEY_END: return 79;
    case CONIO_KEY_PAGEUP: return 73;
    case CONIO_KEY_PAGEDOWN: return 81;
    case CONIO_KEY_INSERT: return 82;
    case CONIO_KEY_DELETE: return 83;
    case CONIO_KEY_BACKTAB: return 15;
    default:
        if (key >= CONIO_KEY_F1 && key <= CONIO_KEY_F10)
            return 59 + key - CONIO_KEY_F1;
        if (key == CONIO_KEY_F11) return 133;
        if (key == CONIO_KEY_F12) return 134;
        return -1;
    }
}

int conio_getch(void) {
    int key, scan;
    if (!ready()) return CONIO_ERROR;
    if (pending_scan >= 0) {
        key = pending_scan;
        pending_scan = -1;
        return key;
    }
    key = conio_getkey();
    if (key == CONIO_ERROR) return CONIO_ERROR;
    if (key <= 255) return key;
    scan = scan_code(key);
    if (scan < 0) return CONIO_ERROR;
    pending_scan = scan;
    return 0;
}

int conio_getche(void) {
    int result = conio_getch();
    if (result > 0 && result < 256) (void)conio_putch(result);
    return result;
}

int conio_getwch(void) {
    if (!ready()) return CONIO_ERROR;
#if defined(NCURSES_WIDECHAR) && NCURSES_WIDECHAR
    wint_t wch;
    int ret;
    if (held_key != ERR || pending_scan >= 0) return conio_getkey();
    ret = wget_wch(active, &wch);
    if (ret == ERR) return CONIO_ERROR;
    return ret == KEY_CODE_YES ? normalized_key((int)wch) : (int)wch;
#else
    return conio_getkey();
#endif
}

char *conio_cgets_s(char *buffer, size_t capacity) {
    size_t length = 0;
    int key;
    if (!ready() || !buffer || capacity == 0) return NULL;
    buffer[0] = '\0';
    while ((key = conio_getch()) != CONIO_ERROR) {
        if (key == 0) { /* consume DOS scan code without adding it to input */
            (void)conio_getch();
            continue;
        }
        if (key == '\r' || key == '\n') {
            (void)conio_cputs("\n");
            return buffer;
        }
        if ((key == '\b' || key == 127) && length > 0) {
            --length;
            buffer[length] = '\0';
            if (conio_wherex() > 1) {
                (void)conio_gotoxy(conio_wherex() - 1, conio_wherey());
                (void)conio_cputs(" ");
                (void)conio_gotoxy(conio_wherex() - 1, conio_wherey());
            }
        } else if (key >= 32 && key <= 255 && length + 1 < capacity) {
            buffer[length++] = (char)key;
            buffer[length] = '\0';
            (void)conio_putch(key);
        }
    }
    return NULL;
}

static int valid_rect(int l, int t, int r, int b, size_t count) {
    size_t needed;
    if (!ready() || l < 1 || t < 1 || l > r || t > b ||
        r > getmaxx(stdscr) || b > getmaxy(stdscr)) return 0;
    needed = (size_t)(r - l + 1) * (size_t)(b - t + 1);
    return needed <= count;
}

static uint8_t attr_from_chtype(chtype item) {
    int pair = PAIR_NUMBER(item);
    int fg = 7, bg = 0, i, j;
    for (i = 0; i < 8; ++i) {
        for (j = 0; j < 8; ++j) {
            if (pair != 0 && pair_table[i][j] == pair) {
                fg = i;
                bg = j;
            }
        }
    }
    if (item & A_BOLD) fg |= 8;
    return (uint8_t)(fg | (bg << 4) | ((item & A_BLINK) ? 0x80 : 0));
}

int conio_read_rect(int l, int t, int r, int b,
                    conio_cell *out, size_t capacity) {
    int x, y;
    size_t index = 0;
    if (!out || !valid_rect(l, t, r, b, capacity)) return CONIO_ERROR;
    for (y = t - 1; y < b; ++y) {
        for (x = l - 1; x < r; ++x) {
            chtype value = mvwinch(stdscr, y, x);
            if (value == (chtype)ERR) return CONIO_ERROR;
            out[index].character = (unsigned char)(value & A_CHARTEXT);
            out[index].attribute = attr_from_chtype(value);
            ++index;
        }
    }
    return CONIO_OK;
}

int conio_write_rect(int l, int t, int r, int b,
                     const conio_cell *cells, size_t count) {
    int x, y, orig_y, orig_x, fg, bg, blink, inten;
    size_t index = 0;
    if (!cells || !valid_rect(l, t, r, b, count)) return CONIO_ERROR;
    getyx(active, orig_y, orig_x);
    fg = fg_color; bg = bg_color; blink = blinking; inten = intensity;
    /* Use stdscr for absolute addresses, without changing active viewport. */
    for (y = t - 1; y < b; ++y) {
        for (x = l - 1; x < r; ++x) {
            chtype previous;
            attr_t attrs = A_NORMAL;
            int cf = cells[index].attribute & 15;
            int cb = (cells[index].attribute >> 4) & 7;
            short pair = 0;
            int n;
            if (has_colors()) {
                if (pair_table[cf & 7][cb] == 0 && next_pair < COLOR_PAIRS) {
                    n = init_pair(next_pair, dos_to_curses[cf & 7],
                                  dos_to_curses[cb]);
                    if (n == OK) pair_table[cf & 7][cb] = next_pair++;
                }
                pair = pair_table[cf & 7][cb];
            }
            if (cf & 8) attrs |= A_BOLD;
            if (cells[index].attribute & 128) attrs |= A_BLINK;
            previous = (chtype)cells[index].character;
            if (mvwaddch(stdscr, y, x, previous | attrs | COLOR_PAIR(pair)) == ERR)
                return CONIO_ERROR;
            ++index;
        }
    }
    if (active != stdscr) (void)touchwin(active);
    (void)wmove(active, orig_y, orig_x);
    fg_color = fg; bg_color = bg; blinking = blink; intensity = inten;
    (void)apply_attributes();
    if (wrefresh(stdscr) == ERR) return CONIO_ERROR;
    return active == stdscr ? CONIO_OK : conio_refresh();
}

int conio_move_rect(int l, int t, int r, int b, int dl, int dt) {
    size_t count;
    conio_cell *buffer;
    int status;
    if (!ready() || l < 1 || t < 1 || r < l || b < t) return CONIO_ERROR;
    count = (size_t)(r - l + 1) * (size_t)(b - t + 1);
    if (count > SIZE_MAX / sizeof(*buffer)) return CONIO_ERROR;
    buffer = (conio_cell *)malloc(count * sizeof(*buffer));
    if (!buffer) return CONIO_ERROR;
    status = conio_read_rect(l, t, r, b, buffer, count);
    if (status == CONIO_OK)
        status = conio_write_rect(dl, dt, dl + (r - l), dt + (b - t),
                                  buffer, count);
    free(buffer);
    return status;
}
