#ifndef LIKEEDIT_DIFF_UI_H
#define LIKEEDIT_DIFF_UI_H
/* Arguments after -d/--diff; returns 0 equal, 1 different, 2 error. */
int le_diff_main(int argc, char **argv);
void le_diff_usage(const char *exe);
#endif
