# Conio C API — v1.0

Include `<conio.h>`. All functions except `conio_delay` and
`conio_is_initialized` require a successful `conio_init()` and an active
(not suspended) curses session. Unless otherwise noted, return **0 for success**
and **-1 for failure**. Read `include/conio.h` for exact declarations.

| API | Behavior |
|---|---|
| `conio_init`, `conio_end`, `conio_is_initialized` | Enter/leave terminal mode and test initialization state |
| `conio_suspend`, `conio_resume` | Temporarily return control of terminal to shell; preserve screen state |
| `conio_refresh` | Flush the active view to the terminal |
| `conio_window`, `conio_reset_window` | Set/remove a 1-based inclusive subwindow |
| `conio_gotoxy`, `conio_wherex`, `conio_wherey` | 1-based, relative to active window |
| `conio_screenwidth`, `conio_screenheight` | Current terminal screen size |
| `conio_gettextinfo` | Obtain current screen, viewport, cursor, attribute |
| `conio_setcursor` | Hidden / normal / block cursor requests |
| `conio_clrscr`, `conio_clearscreen` | Clear active window / entire screen |
| `conio_clreol`, `conio_delline`, `conio_insline` | Erase, delete or insert a line within active view |
| `conio_scroll` | Scroll rows up for positive argument, down for negative |
| `conio_textcolor`, `conio_textbackground` | Set DOS-style foreground and background |
| `conio_textattr` | Apply an 8-bit DOS-style attribute |
| `conio_normvideo`, `conio_highvideo`, `conio_lowvideo` | Reset/highlight/unhighlight text |
| `conio_has_colors`, `conio_color_count` | Terminal color information |
| `conio_putch`, `conio_putwch`, `conio_cputs`, `conio_cputws` | Write bytes or wide characters |
| `conio_cprintf` | Printf-style formatted console output (returns printed count) |
| `conio_beep`, `conio_delay` | Audible/visual bell; millisecond sleep |
| `conio_getch`, `conio_getche` | Read byte, optional echo; DOS-style special-key prefix |
| `conio_getkey` | Return byte or `CONIO_KEY_*` enumeration |
| `conio_getwch` | Return Unicode code point or `CONIO_KEY_*` when wide curses is available |
| `conio_kbhit`, `conio_ungetch` | Test or inject a byte into a one-element key buffer |
| `conio_settimeout` | Timeout in milliseconds; -1 blocking; 0 immediate |
| `conio_cgets_s` | Bounded input with basic editing (returns buffer or NULL) |
| `conio_read_rect`, `conio_write_rect`, `conio_move_rect` | Copy a 1-byte-cell rectangle, using absolute screen coordinates |

The library is not a complete binary-compatible replacement for proprietary
Turbo C/Watcom/DOS `conio.h` implementations. Its API is a carefully scoped,
portable *source* compatibility layer; programs using direct VGA memory,
`cscanf`, `inp/outp`, interrupts, page switching, or vendor-specific controls
require adaptation. The header avoids unprefixed identifiers by default so it
can coexist with third-party libraries.
