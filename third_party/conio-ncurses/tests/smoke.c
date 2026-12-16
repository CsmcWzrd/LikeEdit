#include "conio.h"
#include <stdio.h>
#include <string.h>
#include <unistd.h>

#define EXPECT(e) do { if (!(e)) { fprintf(stderr, "FAIL at %s:%d: %s\n", __FILE__, __LINE__, #e); conio_end(); return 1; } } while (0)

int main(void) {
    conio_text_info info;
    conio_cell cells[15];
    int width, height;
    if (!isatty(STDIN_FILENO) || !isatty(STDOUT_FILENO)) return 77;
    EXPECT(conio_init() == 0);
    EXPECT(conio_is_initialized() == 1);
    width = conio_screenwidth();
    height = conio_screenheight();
    EXPECT(width >= 20 && height >= 10);
    EXPECT(conio_window(2, 2, 16, 7) == 0);
    EXPECT(conio_textcolor(CONIO_YELLOW) == 0);
    EXPECT(conio_textbackground(CONIO_BLUE) == 0);
    EXPECT(conio_gotoxy(2, 2) == 0);
    EXPECT(conio_cputs("HELLO") == 0);
    EXPECT(conio_wherex() == 7 && conio_wherey() == 2);
    EXPECT(conio_gettextinfo(&info) == 0);
    EXPECT(info.winleft == 2 && info.wintop == 2 && info.winright == 16);
    EXPECT(info.attribute == (CONIO_YELLOW | (CONIO_BLUE << 4)));
    EXPECT(conio_read_rect(3, 3, 7, 3, cells, 15) == 0);
    EXPECT(cells[0].character == 'H' && cells[4].character == 'O');
    EXPECT(conio_move_rect(3, 3, 7, 3, 3, 5) == 0);
    memset(cells, 0, sizeof(cells));
    EXPECT(conio_read_rect(3, 5, 7, 5, cells, 15) == 0);
    EXPECT(cells[1].character == 'E');
    EXPECT(conio_write_rect(3, 6, 7, 6, cells, 5) == 0);
    EXPECT(conio_read_rect(3, 6, 7, 6, cells, 15) == 0);
    EXPECT(cells[4].character == 'O');
    EXPECT(conio_write_rect(0, 1, 1, 1, cells, 5) == -1);
    EXPECT(conio_gotoxy(1, 1) == 0);
    EXPECT(conio_cprintf("%s", "TEST") == 4);
    EXPECT(conio_putwch(L'!') == '!');
    EXPECT(conio_cputws(L" Wide") == 0);
    EXPECT(conio_gotoxy(0, 1) == -1);
    EXPECT(conio_gotoxy(20, 1) == -1);
    EXPECT(conio_clreol() == 0);
    EXPECT(conio_delline() == 0);
    EXPECT(conio_insline() == 0);
    EXPECT(conio_scroll(1) == 0);
    EXPECT(conio_scroll(-1) == 0);
    EXPECT(conio_reset_window() == 0);
    EXPECT(conio_gettextinfo(&info) == 0);
    EXPECT(info.winleft == 1 && info.screenwidth == width);
    EXPECT(conio_settimeout(0) == 0);
    EXPECT(conio_ungetch('x') == 'x');
    EXPECT(conio_kbhit() == 1);
    EXPECT(conio_getch() == 'x');
    EXPECT(conio_ungetch('Y') == 'Y');
    EXPECT(conio_getkey() == 'Y');
    EXPECT(conio_kbhit() == 0);
    EXPECT(conio_settimeout(-1) == 0);
    EXPECT(conio_normvideo() == 0);
    EXPECT(conio_clrscr() == 0);
    EXPECT(conio_delay(1) == 0);
    EXPECT(conio_suspend() == 0);
    EXPECT(conio_resume() == 0);
    conio_end();
    EXPECT(!conio_is_initialized());
    return 0;
}
