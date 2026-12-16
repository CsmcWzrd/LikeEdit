#define CONIO_ENABLE_LEGACY_NAMES
#include "conio.h"

int main(void) {
    if (conio_init() != 0) return 1;
    clrscr();
    textcolor(YELLOW);
    gotoxy(2, 2);
    cprintf("Classic conio-style API on UNIX/macOS!");
    normvideo();
    gotoxy(2, 4);
    cputs("Press a key to finish");
    getch();
    conio_end();
    return 0;
}
