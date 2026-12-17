# LikeEdit Notepad 1.1.0-rc.1 — validation

**Status: release candidate; native Windows acceptance pending.**

Application 1.1.0-rc.1 uses library 1.3.0-rc.1. The updated solution implements `-d` file/directory comparison and File History with an 8,192-entry limit and a persisted Clear button. Both available target builds and all executed automated suites pass. Windows x64 executables and the native test runner are cross-compiled. This Linux environment did not provide a native Windows desktop.

## Executed verification

| Check | .NET 10 deployment target | .NET 8 VS 2022 compatibility target |
|---|---|---|
| Complete seven-project Release build | Pass, 0 warnings / 0 errors | Pass, 0 warnings / 0 errors |
| Portable regression cases, executed on Linux | **312 / 312 passed** | **312 / 312 passed** |
| Real comparison CLI scenarios | **18 / 18 passed** | **18 / 18 passed** |
| Actual terminal PTY scenarios | **8 / 8 passed** | **8 / 8 passed** |
| Runtime observed | .NET 10.0.16 | .NET 8.0.34 |
| SDK observed | 10.0.405 | 8.0.428 |
| Windows GUI/test compilation | Pass | Pass |
| Windows x64 apphost publication | GUI, console and native test runner published | Not separately published |
| Native Windows GUI execution | Not run | Not run |

The release-gate/fingerprint validator also passes **29 / 29** unit tests. These deliberately use synthetic temporary evidence to test rejection rules; they are not editor execution or Windows qualification.

There are 312 distinct portable cases executed on each runtime, not 624 different cases. The same 18 comparison CLI and eight terminal scenarios run on both runtimes. Three portable cases are registered only on Linux/Unix, so the Windows portable registration count is 309. The recorded 312-case runs are Linux runs.

## New comparison coverage

The update adds 42 Linux comparison-engine cases and 15 launch/report cases. The engine cases include empty inputs, insertions/removals/replacements, final newlines, BOM/encoding/EOL differences, supplementary and combining Unicode, malformed/binary bytes, preview bounds, cancellation, unchanged source bytes/timestamps, recursive and one-sided trees, matching empty directories, type conflicts, stable ordering, depth/entry limits, linked paths and FIFO rejection. One randomized case checks 300 deterministic small pairs against reconstruction and an independent minimality oracle.

The initial socket fixture could not be created because this execution environment denied Unix socket binding. The final Linux special-file case explicitly exercises FIFO handling. Socket mode handling was source-reviewed; it is not represented as an executed socket test. macOS execution was not available.

The 18 CLI scenarios invoke the actual compiled console frontend, including redirected operation, all ten packaged directory-fixture outcomes, same-size binary differences, final-newline and BOM-only reports, UTF-16 Unicode, spaces and leading hyphens in operands, invalid arity/roots, type conflicts and escaped terminal controls. Fixture hashes and input hashes remain unchanged. Reports read source identities from compiled assemblies.

## New History coverage

Eleven portable history-storage cases cover the 8,192-plus-one boundary with long Unicode paths and encoding metadata, legacy version-one compatibility, all four BOMless wide formats, clearing obsolete metadata, malformed/newer/oversized data, failed replacements, strict content hashes and persisted Clear/reload. The extended history store is bounded to 16 MiB; the original default 20-entry helpers keep their prior 1 MiB bound.

Three additional document-identity cases verify that raw-byte fingerprints include BOM/original line endings, remain stable during unsaved edits/logical save points, update only after successful saves, and survive failed conversions or external-change rejection. This identity binds remembered history encodings to the bytes actually loaded or saved.

The existing 241 portable editor cases remain in the run. The inherited PTY suite drives real terminal input, saving, dirty-quit guards, multiple buffers, Unicode, highlighting, safe control-sequence rendering and terminal restoration. It does not exercise WinForms.

## Windows checks still required

The native runner contains **86 compiled cases**: 52 prior control/application cases, 20 comparison cases and 14 History cases. It has not been executed on Windows in this environment.

Comparison cases cover aligned read-only rows, syntax painting, scrolling, change navigation, long-line copy completeness, theme/tab isolation, directory filtering and drilldown, path containment, stable path identity, host source opening, refresh/cancellation, close/disposal and four distinct Escape presses. History cases cover menu/shortcut access, full-path filtering, double-click/Enter, dirty-tab preservation, errors/cancel, the 8,192-entry list, Recent's 20 entries, restart, encoding identity and successful/failed Clear.

Separate manual acceptance requires **20 actual observations**, including DPI at 100/150/200%, physical Esc/autorepeat, IME/clipboard, toolbar behavior, encodings/save cancellation, tabs, recovery, printing, file/directory comparison and History/Clear. Neither report is fabricated or marked passed.

The production gate has five required reports. Portable, comparison CLI and PTY reports pass. The **only two remaining blockers** are:

- `native-windows.json` from an actual interactive Windows x64 desktop.
- `windows-acceptance.json` with all 20 observations for this same source/build identity.

See WINDOWS_QA.md for collection commands. The unpassed template remains under `scripts/`, and cannot qualify a release. The gate rejects stale, mismatched, failed or missing evidence.

## Source and publication identity

The final build-input fingerprint is:

```text
fa814b8565c39ac80f2d2dfafa37f77304b76eb7368d80efb646058fcaae56bf
```

It covers **118 source, test, configuration, fixture and asset inputs**. The fingerprint is embedded in compiled assemblies and recorded by the suites. Code/config CRLF normalizes to LF; encoding and comparison fixtures and icon assets use exact bytes. The source ZIP has a separate exact-byte manifest that also covers documentation and included evidence.

The four published `.exe` apphosts have Windows x64 PE headers. The Notepad/Core/Syntax/WinForms DLL copies in the native test directory match the GUI copies byte for byte. Published console metadata reports the same source fingerprint. These are package checks; reading managed console metadata under Linux does not constitute Windows execution.

Current evidence is under `docs/validation/net10.0/` and `net8.0/`. `windows-publication.json` records apphost hashes and matching copies. Historical application reports are under `docs/application-history/1.0.0-rc.1/`; earlier library reports remain under `docs/library-history/`. Their fingerprints do not qualify this revision.

## Practical release boundaries

This package is suitable for native Windows evaluation and integration. It is **not yet production-qualified**. No installer, Authenticode signature, file-association registration or native Windows screenshot is supplied. The four showcase pictures are generated illustrative previews, not test evidence. The supplied workflow has not been uploaded or executed on the user's GitHub account.

Comparison is read-only and uses on-disk contents. It does not merge files or compare unsaved buffers. Text preview is limited to 16 MiB and 100,000 lines per file; alignment may use an explicitly labeled coarse fallback. Directory scanning is bounded to 100,000 entries and 256 levels; skipped/error paths make its result incomplete. Linked paths are rejected through optimistic checks rather than an atomic filesystem snapshot guarantee. Concurrent mutation cannot be treated as a consistent directory snapshot.

File-view painting is limited to 8,192 UTF-16 units or 32,000 pixels per line, with an explicit notice; full preview text remains available through row copying or opening the original. Deep scrolling through a large syntax cache and native DPI/focus rendering remain Windows performance/interaction checks. The ordinary editor retains its separate 128 MiB file limit and 16 MiB UTF-8 recovery-draft limit. History supports 8,192 entries within its 16 MiB storage bound and does not merge histories between concurrently running instances.

Soft editor word wrap, regex search, legacy ANSI code pages, semantic language services and a full UI Automation text provider are outside this implementation. Complex-script display and printer behavior remain platform checks even though encoding round trips pass.

.NET 10 is the deployment/qualification target. .NET 8 remains a compatibility target for Visual Studio 2022. Primary platform references: [Microsoft support policy](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core) and [SDK/Visual Studio requirements](https://learn.microsoft.com/dotnet/core/install/windows).
