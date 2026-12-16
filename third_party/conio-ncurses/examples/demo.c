#include "conio.h"

int main(void) {
    int row;
    if (conio_init() != CONIO_OK) return 1;
    (void)conio_clrscr();
    (void)conio_textbackground(CONIO_BLUE);
    (void)conio_textcolor(CONIO_YELLOW);
    (void)conio_gotoxy(3, 2);
    (void)conio_cputs("Portable conio over ncurses");
    (void)conio_normvideo();
    for (row = 0; row < 8 && row + 6 <= conio_screenheight(); ++row) {
        (void)conio_textcolor(row + 8);
        (void)conio_gotoxy(4, row + 6);
        (void)conio_cprintf("Color %02d - ncurses console drawing", row + 8);
    }
    (void)conio_normvideo();
    (void)conio_gotoxy(3, conio_screenheight() - 2);
    (void)conio_cputs("Press any key to exit...");
    (void)conio_getch();
    conio_end();
    return 0;
}
