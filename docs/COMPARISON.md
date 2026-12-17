# Comparing files and directories

LikeEdit Notepad accepts `-d` followed by exactly two paths. Two files open a file comparison; two directories open a recursive directory comparison. Both inputs remain unchanged by the comparison operation.

## Start a comparison

```powershell
# Compare files in the graphical application
.\gui\LikeEdit.Notepad.exe -d "C:\Work\before\Program.cs" "C:\Work\after\Program.cs"

# Compare complete directory trees
.\gui\LikeEdit.Notepad.exe -d "C:\Work\before" "C:\Work\after"

# Print a comparison report with the console frontend
.\console\LikeEdit.Console.exe -d "C:\Work\before\Program.cs" "C:\Work\after\Program.cs"
```

Quote paths containing spaces. `-d -- left right` also accepts operands after an option terminator, including names beginning with a hyphen. For an ordinary editor launch, `--` makes following names literal paths. Unknown options are rejected. Supply two existing files or two existing directories; a file and a directory do not form a valid root pair. Ordinary application launches without `-d` continue to open the tabbed text editor.

From a source build, the same arguments can follow the application DLL:

```powershell
dotnet src/LikeEdit.Notepad/bin/Release/net10.0-windows/LikeEdit.Notepad.dll -d samples/comparison/before samples/comparison/after
```

## Graphical controls

In the ordinary editor, **Compare → Two files…** and **Compare → Two directories…** open a comparison window. Within that window, **File → Compare two files…** and **File → Compare two directories…** add independent comparison tabs. Each tab has a close button; middle-clicking a tab or pressing **Ctrl+W** also closes it. Closing or refreshing a comparison never saves, merges or changes its source files.

The file view has two read-only panes headed **LEFT** and **RIGHT**, with source paths and detected format labels. The panes share vertical scrolling and retain their original source line numbers. A missing line is an empty alignment position. Light appearance uses pale red on the left and pale blue on the right for changed rows; line-number markers also identify changes. Each pane has its own horizontal scrollbar. Syntax colors follow the source file extension.

| Control or key | Action |
|---|---|
| **Previous change**, **Shift+F7** | Select the previous changed block, wrapping at the beginning |
| **Next change**, **F7** | Select the next changed block, wrapping at the end |
| **Refresh**, **F5** | Compare the current files again in background work, retaining the previous result until completion |
| **Cancel** | Cancel work for the active tab; an existing result remains available |
| **Open left**, **Open right** | Open the selected source in an ordinary editor |
| **Ctrl+C** | Copy the selected read-only grid row, including its complete source text |
| **Alt+F10** | Focus the small appearance toolbar on the right |
| **Ctrl++**, **Ctrl+−** | Increase or decrease text size for this comparison tab |
| Four consecutive **Escape** presses | Return focus to the menu without closing the comparison |

An Escape key held down does not count as several presses. Other keys, focus changes, tab switches, and mouse actions on the comparison, its path headers or appearance controls reset the gesture. Refresh failures and cancellation appear inside the result tab. Closing a tab or window cancels its work and prevents a late result from reopening it.

The small floating toolbar provides **⚙** settings, **◐** light/dark switching, **A+**, **A−**, and a collapse button. Drag its grip vertically to reposition it along the right edge. Its settings menu offers **Light**, **Dark**, **System**, **High contrast**, **Font…**, text-size controls, collapse/expand, and **Reset toolbar position**. The appearance belongs to each comparison tab independently and survives that tab's refresh. **View → Appearance toolbar** focuses the same controls.

Directory results use **Status**, **Relative path**, **Left bytes**, and **Right bytes** columns. **View → Show equal entries** controls whether equal entries are included in the table. An **INCOMPLETE** notice remains visible for skipped, inaccessible or limited results. Double-clicking a paired regular file, or pressing **Enter** on its row, opens a file comparison tab; opening the same pair again activates the existing tab. A one-sided file opens in an ordinary editor. Directory rows, conflicts, skipped entries and errors provide information instead of a fabricated file comparison. Drilldown and source opening recheck the paths and refuse symbolic links, reparse points and device paths.

The preview paints at most 8,192 UTF-16 code units per source line, stopping at a character boundary, within a text column capped at 32,000 pixels. A visible notice identifies lines affected by either display limit. The underlying row and its clipboard representation retain the complete preview text; **Open left/right** opens the original source for further inspection. These display bounds are separate from the engine's preview-size and line-count limits below. Syntax coloring is computed as lines are displayed; responsiveness when jumping deep into a large preview still requires native Windows qualification.

For an embedded host, `ComparisonForm.OpenFileRequested` provides a `ComparisonOpenFileEventArgs` with `Path` and `Handled`. Open or activate that path in the host's existing workspace and set `Handled = true`. The supplied Notepad host does this. For a standalone comparison, an unhandled event launches the adjacent `LikeEdit.Notepad.exe`, or `dotnet` with the Notepad assembly and a literal `--` path argument. That separate editor process keeps its document lifetime independent of the comparison window.

## Console reports and exit codes

The console frontend runs `-d` without requiring an interactive terminal, so its output can be redirected to a file. It prints a human-readable report; there is no JSON command-line mode.

File reports use `---` and `+++` source headings and unified-style `@@` change groups. Removed lines begin with `-`; added lines begin with `+`. A missing final newline is identified. Binary or byte-representation-only changes receive an explanatory summary when line hunks cannot describe the difference.

Terminal control characters from file content and displayed paths are escaped. The output is intended for inspection and is not guaranteed to be directly applicable as a patch file. Directory reports use status names such as `Equal`, `Different`, `LeftOnly`, `RightOnly`, `TypeConflict`, `Skipped` and `Error`, followed by a tab and the relative path.

| Exit code | Meaning for console `-d` |
|---|---|
| 0 | Both files are byte-identical, or a complete directory comparison has no differences |
| 1 | A reliable comparison found differences |
| 2 | Invalid arguments, missing input, incompatible root types, an error, or an incomplete/skipped directory result |
| 130 | The comparison was canceled |

For example:

```powershell
.\console\LikeEdit.Console.exe -d "C:\Work\before" "C:\Work\after" > comparison.txt
$LASTEXITCODE
```

## What equality means

The comparison checks actual file bytes. Equal size or modification time alone is not sufficient to mark two files equal. Changes to a BOM, encoding or line endings can therefore produce a **Different** result even when the decoded text looks the same.

For supported text within the preview limits, the application also computes an aligned line comparison. Missing lines occupy blank positions on the opposite side so additions and removals stay aligned. A final newline is part of the comparison; removing it is not silently treated as equal.

The comparison decoder automatically recognizes UTF-8, UTF-16 LE/BE and UTF-32 LE/BE BOMs, and otherwise expects strict UTF-8. ASCII is accepted as a subset of UTF-8. The comparison API does not currently have a separate encoding selector for BOMless UTF-16/32. Such bytes can still be compared, but a readable text preview may be unavailable. Ordinary editor **Open with encoding** remains a separate feature.

Binary files and files outside the text-preview limits retain a byte-based Equal/Different result. An unavailable text preview is reported explicitly; the application does not invent textual differences or modify the data to make it readable.

## Directory results

Directory comparisons recurse through ordinary subdirectories. Results include file paths, one-sided directories, matching empty directories, and paths needing an error or conflict explanation. Shared nonempty directories are represented by their descendants. Each result has a status:

| Status | Meaning |
|---|---|
| Equal | Both ordinary files have identical bytes, or both corresponding directories are empty |
| Different | Both files exist and their bytes differ |
| Left only | The path exists only under the left root |
| Right only | The path exists only under the right root |
| Type conflict | One side is a file while the other is a directory |
| Skipped | The entry was deliberately not followed or processed, such as a symbolic link or reparse point |
| Error | An I/O or access problem prevented a reliable result |

A directory row's own presence does not imply that all its descendants match; inspect the descendant entries and the overall summary. Symbolic links and reparse points are not followed. A skipped/error entry or a resource limit makes the scan explicitly incomplete, preventing an incomplete result from being presented as proof of equality.

Path matching uses the operating system's path-case convention. Results are sorted consistently for inspection. Directory comparison does not copy, delete, rename, synchronize or merge files.

The supported inputs are ordinary files and directories. Linux comparison checks filesystem entry types before opening streams, so pipes, sockets and devices are skipped; a Linux host without the required `statx` support receives an explicit error. Other Unix hosts should restrict comparisons to ordinary files and directories. Link checks are repeated where practical, but they do not create an atomic directory snapshot against another process replacing paths during a scan.

## Resource bounds

The comparison engine uses separate limits from the editor's file-opening limit:

| Resource | Default limit |
|---|---|
| Text preview bytes | 16 MiB per file |
| Text preview lines | 100,000 per file |
| Directory entries examined | 100,000 |
| Directory recursion depth | 256 |
| Line-alignment work | 8,000,000 work units |
| Myers trace storage | 2,000,000 cells |

Byte comparison is streamed and does not use the text-preview size as a file-size limit. When the bounded alignment algorithm cannot complete a detailed edit script within its budget, it may display a coarser change block. That fallback retains the input text and is identified in the result; it is not a promise of a minimal edit script for every possible input.

Cancellation stops ongoing work. A directory snapshot can become stale if another program changes the inputs; refresh to compare the current files. Where detected, changes during an individual read are reported rather than treated as reliable equality.

## Calling the library

The comparison engine is part of `LikeEdit.Core` and does not depend on Windows Forms. Hosts can use the same engine and read-only result models as the graphical and console applications:

```csharp
using LikeEdit.Core.Comparison;

using var cancellation = new CancellationTokenSource();
var limits = ComparisonLimits.Default with
{
    MaximumPreviewBytes = 8 * 1024 * 1024
};

FileComparisonResult result = await Task.Run(
    () => ComparisonService.CompareFiles(
        leftPath, rightPath, limits, cancellation.Token),
    cancellation.Token);

ComparisonReportWriter.WriteFile(Console.Out, result);
```

`CompareDirectories` accepts the same path, limit and cancellation arguments and returns a `DirectoryComparisonResult`. For a reliable directory match, check `IsComplete` as well as `HasDifferences`; an incomplete scan is not proof of equality. `CompareFiles` returns an explicit `Error` or `Skipped` status for file-system problems, while cancellation propagates as `OperationCanceledException`. Invalid limit configurations throw an argument exception. A GUI host should run comparison work away from the UI thread and discard results from canceled or superseded requests.

## Reproducible examples

The `samples/comparison` folder includes before/after trees with source, JSON, CSV, Markdown, Unicode notes and a binary example. Its ten leaf-file results are five Different, three Equal, one Left only and one Right only. The binary pair has the same size and different bytes. `expected-outcomes.json` records exact input sizes and SHA-256 hashes for validation.

See that folder's README for commands and the expected status of each path. Generated application pictures may use these files as a visual example. Such previews describe the interface and do not establish native Windows execution; consult the current package validation report for executed checks.
