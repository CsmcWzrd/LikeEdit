# LikeEdit Notepad 1.0.0-rc.1 — validation

**Status: release candidate; native Windows acceptance pending.**

Application 1.0.0-rc.1 uses library 1.2.0-rc.1. Both target frameworks build successfully without warnings or errors. Portable and terminal tests pass. Windows executable publication succeeds, but no native Windows desktop or printer execution was available in this Linux environment. The production gate therefore correctly returns **BLOCKED** with only the two missing Windows evidence reports.

## Executed verification

| Check | .NET 10 deployment target | .NET 8 VS 2022 compatibility target |
|---|---|---|
| Complete seven-project Release build | Pass, 0 warnings / 0 errors | Pass, 0 warnings / 0 errors |
| Portable regression cases | **241 / 241 passed** | **241 / 241 passed** |
| Actual terminal PTY scenarios | **8 / 8 passed** | **8 / 8 passed** |
| Runtime observed during execution | .NET 10.0.16 | .NET 8.0.34 |
| SDK observed | 10.0.405 | 8.0.428 |
| Windows GUI/test projects | Cross-compiled | Cross-compiled |
| Windows x64 apphost publication | GUI, console and native test runner published | Not separately published |
| Native Windows GUI execution | Not run | Not run |

Twenty-seven independent release-gate/fingerprint validator tests also pass. These use synthetic temporary evidence to verify rejection rules; they are not editor execution or Windows qualification.

The test count is 241 distinct portable cases executed on each runtime, not 482 different cases. The eight terminal scenarios are likewise the same scenarios run on each target. Logs and JSON reports are included under `docs/validation/net10.0/` and `docs/validation/net8.0/`.

## What the new cases cover

The previous library had 170 portable cases. This application adds:

- **40 encoding cases:** all eleven format choices, BOM detection and conflicts, UTF-32/UTF-16 prefix ambiguity, strict malformed input rejection, invalid scalar/surrogate rejection, decoded NUL, no implicit code-page fallback, failed ASCII conversion preserving files/savepoints, real conversions, final newlines, encoded size caps, external changes, and recovery version compatibility.
- **11 independent byte fixtures:** files generated using Python's standard codecs, with exact hashes and expected Unicode text. Their bytes include ASCII, UTF-8, UTF-16 LE/BE and UTF-32 LE/BE, with/without applicable BOMs. The suite opens and saves them byte for byte with consistent CRLF and no invented final newline.
- **11 standard-editing cases:** normal text instead of vi command letters, Esc without leaving insertion, four distinct presses, repeat/modifier filtering, selection/navigation/undo, host commands, read-only behavior, isolated sessions and retained search/case history.
- **9 recent-file cases:** Unicode paths, ordering/cap, path normalization/deduplication, atomic replacement, malformed/newer/oversized state preservation, and failed-commit cleanup.

The inherited cases continue to exercise document changes, undo/redo, grapheme movement/deletion, four-Esc handling, search, syntax-state invalidation, layout, settings, file conflicts, and draft recovery. PTY scenarios drive the actual terminal frontend, including save/quit guards, Unicode input, multiple buffers, highlighting, safe rendering of file control sequences and terminal restoration. They do not exercise the WinForms application.

## Source and publication identity

The final build fingerprint is:

```text
b0f5da2210932eb56043ea23ca538c74b52edfef7be08283bb787113f66ec10c
```

It covers **80 source, test, configuration, fixture and asset inputs**. It is embedded into compiled assemblies and recorded by the tests. Code/config line endings normalize to LF for checkout portability; encoding fixtures and icon assets retain exact bytes. The source ZIP has a separate exact-byte file manifest covering documentation as well.

The Windows publications contain x64 PE apphosts. The Notepad/Core/Syntax/WinForms DLL copies in the native test folder match the GUI folder byte for byte. `windows-publication.json` records these checks and the published console assembly's own build metadata. This is packaging verification, not Windows execution.

Historical 1.1.0-rc.1 library reports are kept under `docs/library-history/validation-1.1.0-rc.1/`. Their source fingerprints and lower test counts do not apply to this application.

## Windows checks still required

The native runner contains **52 compiled tests**: 13 baseline control tests, 11 toolbar tests, 7 lifecycle/integration tests, 7 standard-hosting tests and 14 Notepad application tests. The application cases cover startup, multi-tab Unicode formats, unknown extensions, explicit decoding, duplicate activation, save conversion/rollback, destination collisions, last-tab replacement, cancellation, navigation/time insertion, history/appearance, menu-focused Delete and four-Esc focus transfer.

All 52 require execution on a native interactive Windows x64 desktop. Separate manual acceptance requires **16 recorded observations**, including physical Esc presses/autorepeat, DPI at 100/150/200%, IME, clipboard, toolbar interaction, text formats, Save As cancellation, tabs, recovery and printing. Neither report is fabricated or marked passed in this package.

See `WINDOWS_QA.md` for the exact collection commands. The unpassed template stays under `scripts/`; it is not copied into current evidence as a completed record. The release gate requires matching source identities and reports no older than seven days.

## Practical release boundaries

The application is ready for native Windows evaluation. It is **not yet production-qualified**. No installer, Authenticode signature, file-association registration or native Windows screenshot is included. The workflow is supplied but has not run on the user's GitHub account.

Soft editor word wrap, regex search, semantic language services and a full UI Automation text provider are outside this implementation. The 128 MiB file cap and 16 MiB UTF-8 recovery cap are explicit limits. Complex-script display and printer behavior remain platform checks even though file encoding round trips pass.

.NET 10 is the deployment/qualification target. .NET 8 remains available for Visual Studio 2022 compatibility; Microsoft support for .NET 8 ended November 10, 2026. Primary references: [Microsoft support policy](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core), [SDK and Visual Studio requirements](https://learn.microsoft.com/dotnet/core/install/windows).
