# LikeEdit Notepad 1.0.0-rc.1

December 11, 2026. Standalone Windows application; reusable library version 1.2.0-rc.1.

## Application

Added a native File/Edit/Format/View/Help menu, light Notepad-style document area, closeable independent tabs and a host status bar. The right-side floating toolbar remains available per editor. Ordinary typing is enabled; the vi-inspired library default is preserved for other hosts. Four distinct Esc presses move focus to the application's menu without closing any document.

The application supports New/Open/Open with encoding/Recent/Save/Save As/Save All/Close, drag-and-drop, command-line paths, find/replace, Go To Line, time/date insertion, font/zoom/themes, read-only mode, line numbers and language selection. Page Setup, Print Preview and Print paginate snapshots of document or selected text.

Persistence uses the application's own LikeEditNotepad profile, retaining recent paths and appearance. Draft recovery preserves Unicode formats and restores unnamed modified tabs. Original files are never automatically overwritten during recovery.

## Reusable library changes

- Added strict ASCII, UTF-8, UTF-16 LE/BE and UTF-32 LE/BE formats with eleven encoding/BOM choices.
- Added explicit decoding overloads, automatic BOM detection, strict conversion failure and preservation of byte order/BOM/line endings.
- Added recovery format version 2 with encoding metadata, retaining version 1 read compatibility.
- Added opt-in standard typing with UseCommandMode, host-footer visibility with ShowStatusBar, and opt-in tab close buttons.
- Added retained query/case repetition after the Find window closes.

The old public UTF-8 BOM shorthand and modal-host defaults remain usable. The new standalone application sets its own standard behavior per tab.

## Review fixes included

Save As prevents overwriting another open tab and restores its former format on failure. Duplicate Open activates the existing edited tab. All close paths keep unsaved-change cancellation. Cleanup occurs only after accepted application close, preserving recovery during cancellation.

The Delete menu label is display-only; bare Delete is handled by the focused editor. Failed preference writes no longer produce a false saved notice. Two nullable warnings in status/print handling were resolved. Pagination cancels invalid printable dimensions and requires forward progress before another page.

## Verification and remaining work

Both .NET 8 and .NET 10 Release builds complete with zero warnings/errors. Each passes 241 portable cases and eight actual terminal scenarios. Twenty-seven gate-validator cases pass. Fifty-two native tests are compiled/published, with sixteen manual Windows checks specified.

The Windows executable is a framework-dependent x64 publication. Native Windows execution and printing acceptance remain outstanding, and the production gate stays blocked. See VALIDATION.md for the source fingerprint, exact evidence and limitations. This release does not implement soft editor word wrap or legacy ANSI code pages.
