# Text files and encodings

LikeEdit Notepad opens and saves ASCII, UTF-8, UTF-16, and UTF-32 text. Each tab keeps its own encoding, byte-order mark (BOM) choice, and line-ending convention. The status bar shows these settings for the active tab.

New tabs use **UTF-8 without a BOM** and **Windows (CRLF)** line endings. Ordinary **File > Save** keeps the current file format. To select another format, use **Format > Text encoding** or the encoding dialog shown by **File > Save As…**.

## Supported formats

A BOM is a short signature at the start of a Unicode file. It identifies the encoding and, for UTF-16 or UTF-32, the byte order. LE means little-endian; BE means big-endian. The BOM is stored as file metadata and is not shown as the first character in the editor.

The application offers these eleven choices:

| Menu choice | Leading BOM bytes | Ordinary Open behavior |
|---|---|---|
| ASCII | None | ASCII bytes also form valid UTF-8, so an unmarked ASCII file is labeled UTF-8. Use Open with encoding to explicitly select ASCII. |
| UTF-8 | None | Decoded as strict UTF-8. |
| UTF-8 with BOM | `EF BB BF` | Detected automatically. |
| UTF-16 LE with BOM | `FF FE` | Detected automatically. |
| UTF-16 LE without BOM | None | Select the known encoding with Open with encoding. |
| UTF-16 BE with BOM | `FE FF` | Detected automatically. |
| UTF-16 BE without BOM | None | Select the known encoding with Open with encoding. |
| UTF-32 LE with BOM | `FF FE 00 00` | Detected automatically. |
| UTF-32 LE without BOM | None | Select the known encoding with Open with encoding. |
| UTF-32 BE with BOM | `00 00 FE FF` | Detected automatically. |
| UTF-32 BE without BOM | None | Select the known encoding with Open with encoding. |

ASCII is the strict 7-bit character set. It has no BOM. Windows code pages such as Windows-1252, other legacy ANSI encodings, and UTF-7 are not supported by this application.

The detection implementation checks the four-byte UTF-32 signatures before UTF-16. This matters because the UTF-32 LE signature begins with the same two bytes as the UTF-16 LE signature. See [TextFileFormat.cs](../src/LikeEdit.Core/TextFileFormat.cs) for the supported format definitions and detection rules.

## Opening an existing file

### Automatic Open

Use **File > Open…** or **Ctrl+O** for UTF-8 files and Unicode files with a BOM. Dragging a file onto the window, opening it through Recent files, or passing its path on the command line uses the same automatic decoding rules.

The application recognizes a supported BOM. Without a BOM, it tries strict UTF-8. It does not infer UTF-16 or UTF-32 from the filename or the pattern of zero bytes, and it does not guess a legacy code page.

An ASCII-only file opened this way appears as **UTF-8** in the status bar. Its existing ASCII characters have the same bytes in both encodings. If you need the editor to enforce ASCII when saving future edits, explicitly select ASCII.

### A known encoding without a BOM

For a file known to contain UTF-16 or UTF-32 without a BOM:

1. Choose **File > Open with encoding…**.
2. Select the correct encoding and byte order, for example **UTF-16 LE without BOM**.
3. Choose the file in the Open dialog. Multiple selected files all use the chosen encoding.
4. Check the displayed text and the status-bar encoding before editing.

The selected encoding controls how bytes are decoded. Opening a file never adds or removes a BOM. If a matching BOM is actually present, the application records that it is present. If there is no BOM, it records that it is absent, even if the selected menu entry includes “with BOM.” A BOM identifying a different encoding produces an error; use automatic Open or choose the matching encoding.

Opening a path that is already in a tab activates that tab. It does not decode the file again with a different selection. To reopen with another encoding, preserve any edits you need, close that tab, and use **Open with encoding…**.

**Recent files stores paths only. It does not remember an explicit decoding choice.** Reopen an unmarked UTF-16 or UTF-32 file through **Open with encoding…** each time it needs explicit decoding. Per-file appearance preferences and recovery snapshots serve different purposes and do not turn Recent files into an encoding history.

### Invalid or unsupported content

Decoding is strict. Invalid UTF-8 sequences, incomplete UTF-16 or UTF-32 units, invalid Unicode scalar values, and bytes outside ASCII's range when ASCII is selected produce an error. The application does not insert replacement characters to hide decoding failures.

Zero bytes inside a valid UTF-16 or UTF-32 representation are normal and are accepted. A decoded NUL character, U+0000, is rejected. Binary formats such as executables, images, archives, PDF, and Word documents are outside the text editor's scope; changing their extension does not convert them into text. Validation checks the decoded text, rather than identifying every possible binary format.

If automatic Open fails for a file whose encoding you know, use **Open with encoding…**. If its encoding is outside the supported list, convert it with an appropriate tool before opening it here.

## Saving and conversion

### Save keeps the current format

For an existing file, **Ctrl+S** preserves the tab's encoding, BOM presence, selected line-ending convention, and whether the text ends with a newline. Saving does not append a final newline automatically.

For a new or recovered tab, the first Save asks for a destination and then an encoding. **File > Save As…** always asks for both. The encoding dialog starts with the tab's current format. Canceling either dialog leaves the destination unchanged. The Save As dialog preserves the filename you enter and does not automatically append `.txt`.

### Change the encoding

To convert the current file:

1. Choose a format from **Format > Text encoding**.
2. Confirm the new format in the status bar. The tab becomes modified if its format differs from the last saved format.
3. Use **Save** to write the change, or **Save As…** to choose a different destination.

The Format menu changes the pending save format immediately; it does not write the file until Save. Use the same menu to restore the previous format if you change your mind. Encoding and line-ending choices do not erase text undo history, but they are not text edits handled by Undo and Redo.

ASCII conversion checks every character. For example, `café`, `₹`, and `😀` cannot be represented in ASCII. Selecting ASCII for such text is rejected. If an ASCII tab later receives a non-ASCII character, saving is rejected until you select a suitable Unicode format or change that character. The application does not substitute `?`, remove characters, or silently change the encoding.

Strict encoding validation completes before a temporary output file is created. A failed conversion leaves an existing destination's bytes unchanged. Save As also restores the tab's previous format if the save fails.

### Line endings

**Format > Line endings** offers **Windows (CRLF)**, **Unix (LF)**, and **Classic Mac (CR)**. The active convention appears in the status bar and is applied when saving.

On Open, the application detects the predominant line ending. A file using a single convention keeps that convention. A file containing mixed line endings is normalized to the detected predominant convention on Save; the exact mixture is not preserved. Ties favor CRLF, then LF, then CR. Files containing no line breaks use the platform default, which is CRLF in this Windows application.

For an unchanged file with consistent line endings, preserving the encoding and BOM also preserves the original text bytes. Mixed line endings are the important exception to this byte-for-byte expectation.

## File size and save conflicts

The maximum supported file size is **128 MiB (134,217,728 bytes)**. The limit is checked when opening and again against the encoded output when saving, including any BOM. A different encoding or line-ending choice can make the saved file larger than the input. This is an admission limit, not a promise of a particular response time for large documents; the editor keeps the document in memory.

Before replacing an existing file, the application compares its bytes with the version it opened or last saved. If that file was changed or removed externally, Save fails and leaves the tab available. Use Save As to preserve your edits in another file, or reopen the externally changed version after resolving your edits. Saving over a file already open in another tab is also refused.

Successful saves prepare a temporary file in the destination directory and replace the destination. Conflict checks reduce the chance of overwriting external edits, but they are not a filesystem-wide lock against all other applications. See [TextDocument.cs](../src/LikeEdit.Core/TextDocument.cs) for the exact save contract.

## Extensions, syntax, and recovery

The **All files** Open filter accepts any extension, including unknown extensions and extensionless names, provided the content is supported text. File extension, text encoding, and syntax highlighting are separate choices. The application has **20 built-in syntax language selections, including Plain text**; accepting a programming-file extension does not imply a dedicated parser for that language. See the [User guide](USER-GUIDE.md#syntax-highlighting-and-long-lines) for the available choices.

Recovery snapshots retain the selected encoding, BOM setting, and line-ending convention. A recovered document opens as an unsaved draft and requires a destination before saving; it does not overwrite the original file automatically. Recovery stores the draft as local plaintext JSON and has a separate **16 MiB limit measured as UTF-8 text**. See [Draft recovery](USER-GUIDE.md#draft-recovery) for operation and limits.

These rules describe the implementation in this package. Executed checks and outstanding native Windows qualification are reported in [VALIDATION.md](VALIDATION.md).
