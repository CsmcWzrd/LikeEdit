# LikeEdit Notepad user guide

LikeEdit Notepad is a Windows text editor with a familiar menu bar, independent document tabs, syntax highlighting, and a small appearance toolbar at the right edge of each editor. It opens ordinary text and source files in ASCII and supported Unicode encodings.

Start `LikeEdit.Notepad.exe` from the built or published application folder. You can also pass file paths as command-line arguments; quote paths containing spaces. See the package [README](../README.md) for build and launch instructions. The application starts with an empty tab when there are no files to open.

## Start editing

Click in a document and type. This application uses ordinary insertion: letters such as `i`, `h`, `j`, `k`, and `l` enter text. The underlying LikeEdit library also supports a legacy vi-style command mode for other hosts; this Notepad application disables that mode for its tabs.

Use the mouse or navigation keys to move the caret, Shift with navigation keys to select text, and the usual editing shortcuts. Pressing Tab inserts a tab or indentation spaces according to that tab's settings. Use **Ctrl+Tab** to switch documents.

An asterisk on a tab and in the window title marks unsaved changes. Changing the encoding or line endings can mark a document as changed even when its visible text is unchanged. The status bar shows the active tab's line and column, encoding, line endings, syntax language, and zoom. Column positions are based on UTF-16 offsets, so a displayed column number can differ from a count of visible characters for some Unicode text.

## Open and save files

**File > Open…** (**Ctrl+O**) opens one or more selected files. The default **All files** filter allows any extension, including names without an extension. You can also drag files from Windows Explorer onto the application or choose a path from **File > Recent files**.

Ordinary Open detects supported Unicode BOMs and otherwise uses strict UTF-8. For a known UTF-16 or UTF-32 file without a BOM, choose **File > Open with encoding…**, select its encoding and byte order, then choose the file. History and Recent files remember a successful BOMless UTF-16/32 choice while the file's exact bytes remain unchanged; an external replacement uses automatic detection again. The [Text encodings guide](TEXT-ENCODINGS.md) explains all eleven formats and the BOM rules.

Opening a path already present in a tab selects that existing tab. A successful first Open replaces the initial clean, empty tab. Files carrying the Windows read-only attribute open with editing disabled.

Use **File > Save** (**Ctrl+S**) to write the active document in its current encoding and line-ending format. New documents start as UTF-8 without a BOM with Windows (CRLF) line endings. The first Save asks for a filename and an encoding. **Save As…** (**Ctrl+Shift+S**) also asks for both, using the current encoding as its initial choice. The application keeps the filename you enter, including its extension.

**Save all** saves modified tabs in order and stops at the first canceled or failed save. If another application has changed or deleted an open file, Save reports a conflict. Use Save As to keep your edits under a different name while resolving that conflict. The application refuses to save over a path already open in another tab.

Files must be supported text and no larger than **128 MiB** when opened or saved. Invalidly encoded text and decoded NUL characters are rejected. A file's extension alone does not make its contents editable text.

## Reopen files from History

Choose **File > History…** or press **Ctrl+Shift+H** to search the application's saved file history. It retains up to **8,192** distinct paths, most recent first, across application restarts. **File > Recent files** remains a compact submenu of the newest **20** entries.

Type part of a filename or folder into **Search file or path**. Filtering ignores letter case and preserves recency order. The two columns show the filename and its full path, so files with the same name in different folders remain distinguishable. The count below the list shows matching and total entries.

Double-click the desired row, select it and press **Enter**, or click **Open**. A successful open closes History and activates the document tab. If that path is already open, the existing tab keeps its unsaved text, caret and undo history. A missing, inaccessible or invalidly encoded file produces an inline error and leaves History open for another selection or a retry. **Cancel** or **Esc** closes the dialog without opening a file.

The **Clear** button removes the entire saved history, including entries hidden by a search filter, and immediately empties the list. It leaves the dialog, open document tabs and source files intact. If writing the cleared history fails, the entries remain visible and an inline error explains the failure. Newly opened or saved files can enter history again after clearing it. **File > Recent files > Clear recent-file history** performs the same persisted clear operation.

History stores paths and optional decoding metadata, rather than copies of file contents. A remembered BOMless UTF-16/32 format is associated with the exact file bytes; if another program replaces those bytes, History uses the normal BOM/UTF-8 detection rules. For an externally changed file that needs an explicit encoding, cancel History and choose **File > Open with encoding…**. The on-disk history has a separate **16 MiB** bound; an oversized replacement is reported while the previous saved history is retained.

## Compare files and directories

Choose **Compare > Two files…** or **Compare > Two directories…**, then select the left and right inputs in that order. A separate read-only comparison window opens, leaving your ordinary editor tabs available. You can also launch a comparison directly:

```powershell
LikeEdit.Notepad.exe -d "C:\Work\before\Program.cs" "C:\Work\after\Program.cs"
LikeEdit.Notepad.exe -d "C:\Work\before" "C:\Work\after"
```

Supply two existing files or two existing directories. Use quotes around paths containing spaces. The console application accepts the same `-d` arguments and can redirect a human-readable report to a file.

File comparisons align the two sides with line numbers and gaps for insertions or removals. Changed text is marked on each side; the comparison retains byte-level differences such as a changed BOM or line ending even when the decoded text looks the same. Text previews use the existing syntax highlighters. Binary or oversized previews report their limitation while retaining the byte comparison result.

Directory comparisons recurse through subdirectories and list equal, changed, one-sided and conflicting paths. A skipped or inaccessible entry makes the overall comparison incomplete. Links and reparse points are not followed. Comparison does not merge, save, copy, rename or delete either input.

The comparison window has its own small appearance toolbar. Its settings apply to the current comparison view, independently of ordinary editor tabs. The full interaction reference, console exit codes, resource limits, and reproducible before/after examples are in [COMPARISON.md](COMPARISON.md).

## Manage tabs

Each tab has its own text, caret, selection, undo history, syntax choice, and appearance settings.

| Action | How to do it |
|---|---|
| Create a tab | File > New tab, Ctrl+N, or Ctrl+T while editing |
| Select a tab | Click its title |
| Move to the next or previous tab | Ctrl+Tab or Ctrl+Shift+Tab |
| Show the open-file picker | View > Open-file picker, or Ctrl+Shift+T |
| Select from the picker | Up/Down, then Enter; Esc returns to editing |
| Close the active tab | File > Close tab, or Ctrl+W |
| Close a particular tab | Click its close button, middle-click its title, or right-click its title and choose Close tab |
| Close all tabs | File > Close all tabs |

Closing a modified tab asks whether to save. **Yes** saves before closing, **No** discards that tab's changes, and **Cancel** keeps it open. A canceled or failed Save also keeps the tab open. Close all tabs stops when a close is canceled; tabs closed earlier in that operation remain closed. When the last tab is closed, the application creates another empty tab.

**File > Exit** (**Ctrl+Q**) closes the window after checking all unsaved documents. Canceling a save prompt keeps the window open.

## Find, replace, and navigate

**Edit > Find…** (**Ctrl+F**) and **Edit > Replace…** (**Ctrl+H**) open a Find / Replace window for the current document. Enter the text to find and choose **Next** or **Previous**. **Match case** controls case sensitivity. Searching wraps at the document boundary. Search is literal text; there is no regular-expression mode.

**Replace** changes a selected matching occurrence, then finds the next one. **Replace all** changes matching occurrences in the target document and reports the result. The window belongs to that tab and hides when you switch away, so its replacement actions remain associated with the document named in its title.

Use **F3** for Find next and **Shift+F3** for Find previous. **Edit > Go To…** (**Ctrl+G**) selects a line number within the current document. **Edit > Time/Date** (**F5**) inserts the current local time and date using the computer's regional format.

## Return focus with four Escape presses

While the document itself has focus, press and release **Esc four consecutive times** to move focus to the application's menu bar. The tab remains open with its text and undo history. Click the document to continue editing.

The four presses must be distinct; holding Esc for keyboard repeat counts as a single press. Other keys, pointer actions, tab changes, and focus changes reset the sequence. An ordinary Esc in the document clears a selection while keeping ordinary insertion active.

Esc used to dismiss a dialog, the open-file picker, or toolbar settings belongs to that interface. After returning to the document, begin a fresh sequence of four Esc presses to move focus to the menu.

## The small floating toolbar

Each tab has a narrow toolbar inside the editor's right edge. Its settings belong to that tab. Drag the small top grip vertically to move it. The collapse button leaves only the settings button visible; the toolbar also becomes compact when the editor is too small for its expanded form.

| Control | Action |
|---|---|
| Settings button | Open settings for the active editor |
| Half-circle theme button | Switch between Light and Dark |
| A+ / A− | Increase or decrease the font size by one point |
| Collapse button | Reduce the toolbar to the settings button |

The settings menu includes Light, Dark, System, and High contrast themes; a fixed-pitch font chooser and sizes from 6 to 40 points; line numbers; current-line highlighting; visible spaces and tabs; and syntax language selection. Indentation choices include tab widths of 2, 4, or 8, inserting spaces for Tab, and automatic indentation. Showing whitespace changes its display only.

Use **Alt+F10** from the editor to focus the settings button. Navigate toolbar buttons with Tab, Shift+Tab, or arrow keys, then press Enter or Space to activate one. Esc returns to editing. If the toolbar is hidden or cannot fit, Alt+F10 opens its settings menu directly. **Format > Editor settings…** also opens that menu.

Use **View > Floating toolbar** or the settings menu's Hide toolbar / Show toolbar command to change visibility. The settings menu can expand or collapse the toolbar and reset its position. The toolbar overlays a small part of the text area; moving or collapsing it helps inspect text in that region.

Font size also changes through **View > Zoom**, **Ctrl++**, **Ctrl+−**, or **Ctrl+mouse wheel**. **Ctrl+0** restores 11 points in the current font family. The toolbar's **Reset font** restores Consolas at 11 points.

Appearance changes are retained for named files. **Format > Use this appearance for new tabs** saves the current appearance as the default for future tabs; existing tabs keep their settings. New defaults remain editable and use filename-based syntax detection. An unsaved tab's individual appearance is retained by draft recovery when it has a recoverable modified draft.

**View > Read only** or the toolbar's Read-only setting disables document edits while allowing navigation, selection, and copying. This setting does not change filesystem permissions. Turning it off cannot make a protected destination writable.

More toolbar and embedding details are in [FloatingToolbar.md](FloatingToolbar.md).

## Syntax highlighting and long lines

**View > Syntax language** chooses a built-in language, or **Detect from filename** restores automatic selection. The toolbar settings offer the same choices. Highlighting colors lexical features such as strings, comments, numbers, and keywords. It does not compile, execute, or perform full semantic validation of source code.

There are **20 language selections, including Plain text**. The examples below show common filename matches; the implementation also recognizes several additional aliases.

| Language selection | Example filenames or extensions |
|---|---|
| Plain text | `.txt`, `.log`, and unknown extensions |
| C | `.c`, `.h` |
| C++ | `.cpp`, `.hpp`, `.cc` |
| C# | `.cs`, `.csx` |
| Python | `.py`, `.pyw`, `.pyi` |
| JavaScript | `.js`, `.jsx`, `.mjs`, `.cjs` |
| TypeScript | `.ts`, `.tsx`, `.mts`, `.cts` |
| JSON / JSONC | `.json`, `.jsonc`, `.jsonl` |
| Shell | `.sh`, `.bash`, `.zsh`, `Dockerfile` |
| HTML | `.html`, `.htm` |
| XML | `.xml`, `.xaml`, `.csproj`, `.config` |
| CSS | `.css`, `.scss`, `.less` |
| Rust | `.rs` |
| Go | `.go` |
| Java | `.java` |
| SQL | `.sql` |
| Markdown | `.md`, `.markdown` |
| PowerShell | `.ps1`, `.psm1`, `.psd1` |
| YAML | `.yaml`, `.yml` |
| INI | `.ini`, `.cfg` |

All other programming and text extensions can still open as supported text. An extension match chooses a lexical highlighter; it does not promise complete support for every dialect using that extension. You can choose Plain text or another listed language manually. The complete filename mapping is in [SyntaxModel.cs](../src/LikeEdit.Syntax/SyntaxModel.cs).

**Soft word wrap is not implemented.** Long lines continue horizontally and can be reached with the horizontal scrollbar. Pressing Enter inserts an actual line break. Syntax highlighting, font changes, and zoom do not insert line breaks into the file.

## Print a document

**File > Page Setup…** controls paper, orientation, margins, and printer. **Print Preview…** previews the active document. **Print…** (**Ctrl+P**) opens the Windows print dialog; if the document has a selection, the dialog also permits printing that selection. Arbitrary page-range and current-page selection are not offered by this application.

Printing captures the current tab's text, including unsaved edits, with its current editor font and tab width. Pages use black text on the page, a filename heading, and a page-number footer. Syntax colors, line-number gutters, and the floating toolbar are not part of the printout. Text is laid out to the printable width, so printed wrapping can differ from the horizontally scrolling editor.

A configured printer, including a suitable Windows virtual printer, is needed for printing and preview. Errors such as an invalid printer or margins leaving no usable text area are reported without closing the document. Printer behavior and native dialog operation require verification on the intended Windows system; see the package [validation report](VALIDATION.md).

## Draft recovery

Automatic draft recovery is enabled by default and is controlled by **View > Automatic draft recovery**. While the UI is running, a timer processes pending modified tabs approximately every two seconds. It writes local draft checkpoints; it does not save changes into the original document files.

After an interrupted session, the next launch attempts to recover abandoned drafts. **View > Recover unfinished drafts** runs another scan and enables recovery if it was off. Drafts still owned by another running application instance are skipped.

Recovered documents appear as **Recovered — …** tabs and are always unsaved. Their text, encoding and BOM choice, line-ending convention, caret, and editor preferences are restored. Full undo history is not included. Use Save or Save As and choose a destination to keep a recovered draft. Its former source path is information only; recovery does not overwrite that path automatically.

The default application profile is `%LOCALAPPDATA%\LikeEditNotepad`. Its Recovery subfolder holds plaintext JSON checkpoints that may contain document contents and original paths. Settings and the recent-file list are also local to this profile. Recovery does not encrypt these copies.

The recovery limit is **16 MiB of UTF-8 text per draft**, separate from the editor's 128 MiB file limit. A draft that grows past the recovery limit keeps its last successful checkpoint and reports that the newer content was not checkpointed. A scan restores up to 32 drafts and 64 MiB of text; additional drafts remain on disk for a later scan. Invalid or unsupported snapshots are preserved and reported instead of silently deleted.

Saving a document or explicitly discarding a tab removes its pending recovery copy. A completed normal application exit cleans up this session's remaining checkpoints. Turning recovery off stops new checkpoints and retains unfinished existing ones until the corresponding draft is saved or discarded. A checkpoint records only the changes present when it was written, so changes after the last successful checkpoint can be lost in an interruption.

## Menu reference

| Menu | Commands |
|---|---|
| File | New tab; Open; Open with encoding; Recent files and Clear recent-file history; History; Save; Save As; Save all; Close tab; Close all tabs; Page Setup; Print Preview; Print; Exit |
| Compare | Two files; Two directories |
| Edit | Undo; Redo; Cut; Copy; Paste; Delete; Find; Find next; Find previous; Replace; Go To; Select all; Time/Date |
| Format | Font; Text encoding; Line endings; Editor settings; Use this appearance for new tabs |
| View | Status bar; Line numbers; Floating toolbar; Read only; Zoom; Theme; Syntax language; Next tab; Previous tab; Open-file picker; Automatic draft recovery; Recover unfinished drafts |
| Help | View help; About LikeEdit Notepad |

## Keyboard reference

| Shortcut | Action |
|---|---|
| Ctrl+N / Ctrl+T in the document | New tab |
| Ctrl+O | Open files |
| Ctrl+Shift+H | Search file history |
| Ctrl+S / Ctrl+Shift+S | Save / Save As |
| Ctrl+W | Close active tab |
| Ctrl+Tab / Ctrl+Shift+Tab | Next / previous tab |
| Ctrl+Shift+T | Open-file picker |
| Ctrl+Z / Ctrl+Y | Undo / Redo |
| Ctrl+X / Ctrl+C / Ctrl+V | Cut / Copy / Paste |
| Delete while editing | Delete selection or next character |
| Ctrl+A | Select all |
| Ctrl+F / Ctrl+H | Find / Replace |
| F3 / Shift+F3 | Find next / previous |
| Ctrl+G | Go To line |
| F5 | Insert time and date |
| Ctrl++ / Ctrl+− / Ctrl+0 | Increase / decrease / restore zoom |
| Ctrl+mouse wheel | Change editor font size |
| Alt+F10 | Enter toolbar settings |
| Four consecutive distinct Esc presses in the document | Focus the menu bar |
| Ctrl+P | Print |
| Ctrl+Q | Exit application |
| F1 | View help |

This guide describes the application implemented in the supplied source. It does not establish that native Windows interaction, accessibility, printer, or installation checks have executed. Consult [VALIDATION.md](VALIDATION.md) for the current qualification record.
