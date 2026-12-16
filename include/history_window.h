#ifndef LIKEEDIT_HISTORY_WINDOW_H
#define LIKEEDIT_HISTORY_WINDOW_H

#include "history.h"
#include <stddef.h>

/* Opens a real GUI window for an immutable history snapshot. A successful
 * selection returns its original zero-based history index, never a parsed
 * filename or a filtered row number. Returns 1 selected, 0 cancelled, and -1
 * when the GUI is unavailable or fails (caller may provide a terminal picker).
 * The caller must keep history alive until return, recheck the selected file,
 * and open it in a new tab. No history or file contents are modified here.
 *
 * Windows: native Win32 ListView; link comctl32.
 * POSIX/macOS: Python 3 with Tk, plus the packaged history_window.py helper.
 * Optional explicit overrides: LIKEEDIT_HISTORY_GUI_SCRIPT and
 * LIKEEDIT_HISTORY_GUI_PYTHON. The default discovery never searches the CWD.
 */
int le_history_window(const LE_History *history, const char *exe_path,
                      size_t *selected, char *error, size_t error_size);

#endif
