# LikeEdit Notepad 1.1.0-rc.1

December 14, 2026. Standalone Windows application; reusable library version 1.3.0-rc.1.

## File and directory comparison

`LikeEdit.Notepad.exe -d left right` opens a comparison window. Two file operands produce a read-only, syntax-colored, side-by-side view with aligned source line numbers and pale red/blue change backgrounds. Two directory operands produce a recursive result list with byte sizes and explicit equal, different, one-sided, type-conflict, error and skipped states. Paired file rows open comparison tabs; repeated inspection activates the same pair.

The normal editor also has **Compare → Two files… / Two directories…**. Each comparison result has its own font and theme, a tiny floating appearance strip, close control and refresh lifecycle. Previous/Next change, F7/Shift+F7, Refresh, Cancel and Open left/right are implemented. Closing or cancelling a pending comparison suppresses stale result installation. A standalone comparison opens an ordinary editor in an independent process so its closure cannot discard that editor's unsaved documents.

The console frontend accepts the same `-d` operands and emits a readable unified-style text report or a recursive status table. It works with redirected input/output. Exit codes are 0 identical, 1 different, 2 invalid/incomplete/failed, and 130 cancelled. The GUI's process exit status does not encode differences.

The public `LikeEdit.Core.Comparison.ComparisonService` implements exact streamed byte equality, strict Unicode text decoding, bounded line alignment, cancellation and recursive traversal. Encoding, BOM and line-ending differences remain significant even when displayed text matches. Binary/unsupported text and files exceeding preview limits still get a byte comparison result. Incomplete scans cannot claim complete equality. Symbolic links and reparse points are skipped. Linux FIFO handling is tested; socket type handling was reviewed but socket fixture creation was unavailable in the execution environment.

Default text preview bounds are 16 MiB and 100,000 lines per file, with an explicitly reported coarse fallback when alignment work or trace storage reaches its bound. Directory scanning has a 100,000-entry and 256-level limit. Very long lines retain full cell/clipboard data with an explicit display-limit notice. These bounds are documented in COMPARISON.md.

## File History

**File → History…**, also available with **Ctrl+Shift+H**, opens a searchable, most-recent-first history dialog. It retains up to **8,192 unique paths**. Double-click, Enter or Open opens the selected path in an editor tab; an already-open file activates its existing tab and preserves unsaved text. Failed opens remain visible in the dialog, and Escape/Cancel returns without opening a file.

**Clear** empties persisted history and the displayed list. It does not close open documents or delete files. A failed history write leaves the prior list available and reports the failure. The Recent files submenu keeps its compact 20-item view of the same history. Existing version-one recent-file documents remain readable.

Remembered BOMless UTF-16/32 decoding is tied to the saved file's byte fingerprint. A file changed externally is not silently forced through a stale encoding choice. Invalid or newer history data is preserved rather than overwritten automatically.

## Existing editor features

Independent tab documents, normal typing, undo/redo, the four-Escape focus gesture, the right-side toolbar, lexical syntax highlighting, strict ASCII/UTF-8/16/32 support, save conflict protection, find/replace, preferences, recovery and printing remain available. Comparison and history reuse the application and library; they do not introduce an external editor dependency.

## Verification and release status

See VALIDATION.md and the included source-bound reports for executed build and test results. Native Windows controls, physical keyboard/IME/clipboard behavior, DPI and printing still require execution on an interactive Windows desktop. The native runner and manual acceptance procedure include comparison and history checks. The release gate continues to require this actual evidence; this package is a release candidate.

Showcase pictures created in the conversation are illustrative previews, not native Windows screenshots. They are not test evidence.
