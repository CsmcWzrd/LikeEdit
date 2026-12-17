# Settings and draft recovery

Library 1.3.0-rc.1; LikeEdit Notepad 1.1.0-rc.1. Persistence is implemented by the application host using optional Core APIs. Embedding `LikeEditControl` alone does not write document text, settings or recovery files to disk.

## Settings

The application uses `%LOCALAPPDATA%\LikeEditNotepad\settings.json`. The versioned JSON document stores default preferences, the recovery toggle and the most recent 200 named-document preference records. Paths are compared without case on Windows. Each tab keeps an independent in-memory preference set. The **Use active appearance for new documents** action updates defaults; existing tabs retain their settings.

`EditorPreferencesStore.Load` returns settings, a warning and `CanWrite`. Missing files start with defaults. Corrupt files, unsupported format versions and files larger than 1 MiB are preserved and return `CanWrite = false`. The application continues with safe defaults but does not overwrite such a file. Correct/rename the invalid file explicitly when recovery of its contents is complete. `Save` writes a temporary file, flushes it, and atomically replaces the destination where the filesystem supports that operation. It refuses a symbolic-link destination.

Preferences normalize font names and sizes, tab widths, themes and offsets before creating UI resources. They serialize built-in themes and language selections. Host-supplied palette colors and custom lexer implementations are not serialized. On Unix, new settings files are created with user read/write permissions; on Windows they inherit the destination directory's permissions.

The application debounces settings writes on a two-second UI timer. Failed writes show a notice and retry after the next setting change. There is no silent claim that a failed write succeeded. Concurrent applications have independent live settings; the last successful settings save wins. There is no cross-process preference merge.

## Recovery journal

The application stores recovery data under `%LOCALAPPDATA%\LikeEditNotepad\Recovery`. Every application instance creates a separate GUID directory and keeps `session.lock` open with exclusive sharing. Scanning skips active directories, so one running application does not restore another's active drafts. Every document in a journal receives a separate GUID.

A snapshot contains the complete UTF-8 text, content SHA-256, encoding, BOM and newline preferences, caret, editor preferences and an informational original path. The text is stored as **local JSON, without encryption**. Use appropriate per-user storage permissions and any disk protection required by the host application. The checksum detects accidental changes; it is not an authentication signature.

Dirty documents are queued after changes and written on a two-second UI timer. This is a best-effort recovery interval, not a guarantee against all crash/power-loss loss. A blocked UI, storage failure, or termination between checkpoints can lose work newer than the last successful snapshot. Ordinary source files are never overwritten by this timer.

Limits are explicit:

| Limit | Value and behavior |
|---|---|
| Draft text | 16 MiB UTF-8 per draft; larger revisions retain the last checkpoint and report a notice |
| Snapshot JSON | 100 MiB maximum, allowing escaped text overhead |
| Restore count | 32 drafts per scan by default; additional drafts stay on disk |
| Restored text | 64 MiB cumulative UTF-8 text per scan by default |
| File loading | Separate editor file limit of 128 MiB; that does not increase recovery capacity |

Scan bounds limit offered text, not an exact managed-memory ceiling. Parsing JSON and creating strings/document structures temporarily consumes additional memory. The journal validates checksums, metadata, UTF-16 correctness, NUL rejection and newline conventions. Invalid and unknown-format snapshots remain available for inspection; they are not silently deleted.

## Safe restore and close sequence

1. Scan abandoned journals while holding each inspected session lock.
2. `RecoverySnapshot.RestoreAsDraft()` creates an unnamed, modified document. This remains dirty even if the recovered text is empty.
3. Add a tab, apply settings/caret, and write the draft to the new application's own journal.
4. Only after that write succeeds, acknowledge/delete the old checkpoint.
5. Save As is required to put the recovered text into a source file. Its `OriginalPath` is informational.

A failed transfer preserves the original checkpoint. Saving a document removes its queued recovery record; explicitly discarding/closing a tab removes that tab's checkpoint. Cancelled saves and cancelled closes preserve pending work. Turning recovery off stops new writes but retains existing snapshots until the associated draft is saved or explicitly discarded.

For application shutdown, the application flushes queued work before asking about unsaved changes. **Destructive cleanup occurs in `OnFormClosed`, not `OnFormClosing`.** This matters when Windows queries session shutdown and another application later cancels it: the editor remains open with its recovery timer and snapshots intact. Force-close intent is consumed by one close attempt and is never cached for later edits. Direct disposal preserves already-written unfinished checkpoints.

Recovery is deliberately optional for embedded controls. Hosts choose whether to create a journal, when to checkpoint, where to store data, and how to present restore choices. Core methods are designed for the editor's owning thread; serialize journal and document access.

## Validation boundary

Portable tests exercise normalization, atomic preference round trips, corrupt/newer-format preservation, live-instance exclusion, Unicode/empty restoration, original-file protection, checksum detection, transfer/cleanup, size preservation, restore limits and disposed-journal refusal. Native Windows application dialogs, shutdown cancellation and desktop lifecycle still need platform acceptance. See `VALIDATION.md` and `WINDOWS_QA.md`.

## Notepad recent files and encoding metadata

`recent-files.json` stores up to **8,192** normalized unique paths, with a separate **16 MiB** encoded storage bound. File > History… presents the entire searchable history; Recent files displays the newest 20 entries. Atomic replacement preserves the former document if a write fails. Invalid/newer data is retained without automatic overwrite. Explicitly pressing History's **Clear** button authorizes replacing it with an empty valid history. Clear persists first and then removes in-memory entries; failures keep the visible history and display an inline error. Open tabs and source files are unaffected. Concurrent application instances have independent lists; the last successful save wins, with no cross-process history merge.

Version 1 retains its `Files` array for compatibility and adds optional `Formats` metadata for remembered BOMless UTF-16/32 decoding. A remembered format includes the SHA-256 of the raw bytes last loaded or successfully saved, including original BOM/line endings. `TextDocument.SavedFileFingerprint` exposes that immutable hexadecimal identity without reading disk. History checks the current bytes while holding a Windows read-sharing guard through document loading. Changed files use automatic BOM/UTF-8 detection; older metadata lacking a content hash cannot force a decoder. Use **File > Open with encoding** again when a changed file requires an explicit format.

New recovery snapshots use format version 2 and include the full `TextFileFormat` (encoding and BOM). The reader still accepts version 1 UTF-8 snapshots. A version 2 snapshot with missing/unsupported encoding metadata is retained as unreadable rather than silently guessed. The recovered document keeps its chosen format, but remains unnamed and dirty until Save As.
