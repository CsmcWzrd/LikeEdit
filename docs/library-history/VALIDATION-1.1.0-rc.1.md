# LikeEdit C# 1.1.0-rc.1 — validation and release status

Validation date: **December 11, 2026**. Execution host: Linux X64, Debian GNU/Linux 13. **Status: release candidate; production qualification is blocked on actual Windows execution.**

Source/build/test fingerprint:

`e75807a762563b37785f865fdf99cea2baaf38a506f12a83d1a85e28d273dd3c`

## Completed verification

| Check | .NET 8 compatibility | .NET 10 production target |
|---|---|---|
| Complete seven-project Release solution | Passed; zero warnings/errors | Passed; zero warnings/errors |
| Portable document/session/syntax/layout/persistence tests | **170/170 passed** | **170/170 passed** |
| Actual console PTY scenarios | **8/8 passed** | **8/8 passed** |
| WinForms library, demo and native-test compilation | Passed by cross-compilation | Passed by cross-compilation |
| Windows X64 publication | Not packaged | GUI, console and native-test executables produced |
| Published EXE headers | Not applicable | All three verified as Windows PE X64 |
| Native Windows test execution | Not run | **31 registered cases, not run** |
| Native desktop acceptance | Not run | **11 required cases, not run** |

The gate validator's **25 unit tests pass**. Those use synthetic temporary fixtures to verify rejection/acceptance rules and do not represent editor execution. The Bash build script ran to completion for both targets; the PowerShell script and supplied CI workflow have not executed on Windows or on the user's GitHub account.

## What the 170 portable cases establish

The suite comprises 89 core cases, 58 syntax cases, five layout cases and 18 persistence/cache cases. It verifies Unicode/grapheme editing, caret/selection, command/insert modes, independent sessions, four-Esc/reset/repeat behavior at the model level, read-only restrictions, UTF-8/BOM/newline round trips, save conflicts, search/replace, undo/redo and journal budgets. A deterministic randomized edit case performs 400 operations and complete undo/redo replay.

New cases cover partial-grapheme search rejection, case-mode search repetition, ZWJ/blank-line word navigation, format changes preserving undo/savepoint cleanliness, externally deleted originals, paste-before, auto-indent, spaces-for-tab, bounded undo, preference normalization/corruption/newer versions, live journal exclusion, recovery checksum/Unicode/empty content, original-file protection, transfer/removal, oversize checkpoint preservation and aggregate recovery limits.

The syntax suite covers all built-in language selections, stateful multiline tokens, invalid custom-token boundaries, cache isolation and 8,000 deterministic random line/state combinations. Format/savepoint changes now avoid invalidating unchanged syntax tokens.

## What the terminal suite establishes

Eight scenarios launch the actual terminal editor through a pseudo-terminal: redirected help, rejected redirected editing, insert/save/highlighting/four-Esc exit/terminal restoration, unsaved-quit protection, multiple buffers and picker isolation, Unicode input, safe display of source control bytes, and failed save-and-quit recovery. All eight passed on both targets.

Physical Windows key autorepeat, Windows clipboard, IME composition and GUI focus are separate platform behaviors. A terminal protocol cannot reliably distinguish held Esc repeats from four physical presses. Terminal passing results do not substitute for native GUI evidence.

## Outstanding Windows evidence

The 31 native test cases compile. They comprise 13 baseline host/control tests, 11 floating-toolbar cases and seven lifecycle/integration cases. Added coverage includes keyboard messages staying out of text edits while the toolbar owns focus, reentrant tab-closing callbacks, modeless find hiding with its tab, preserving host settings, guaranteed owned-editor disposal after throwing removal callbacks, and focused-control teardown.

The manual record requires 11 observed checks: scaling at 100/150/200%, committed IME Unicode, clipboard roundtrip, four physical Esc presses, held-key repeat suppression, tab isolation, toolbar keyboard/focus/settings, vertical drag and narrow-host behavior.

No native Windows desktop execution capability was available. No native report was invented, and no unexecuted case was marked passed. `net10.0/release-gate.json` passes portable/terminal evidence and blocks on exactly two missing files: `native-windows.json` and `windows-acceptance.json`. See `WINDOWS_QA.md` for the prepared execution/acceptance procedure.

## Toolchain provenance

.NET 10 used SDK **10.0.405**, executed runtime **10.0.16**, and Windows Desktop references **10.0.16**. Its downloaded SDK archive was SHA-512 verified against saved official release metadata.

The compatibility build used SDK **8.0.428**, executed runtime **8.0.34**, and Windows Desktop references **8.0.34**. Its SDK archive was also SHA-512 verified against saved official release metadata. Final reports identify the actual runtime loaded for each target.

Microsoft's [current support policy](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core) lists .NET 10 as supported and .NET 8 as out of support after November 10, 2026. The .NET 8 target remains for VS 2022 compatibility. Use the .NET 10 target for deployment.

## Evidence integrity and limits

The build fingerprint covers 54 code, build, test and configuration inputs, with CRLF normalized to LF. Each test report reads source identity from the compiled assemblies and checks consistency. Build scripts fail if those inputs change during verification. Documentation and generated reports are excluded from that build identity; `SOURCE-MANIFEST.json` separately hashes exact delivered file bytes, excluding itself.

The published console's `--build-info` reports the same embedded fingerprint. Windows executables were inspected as PE X64 files. Publication is cross-compilation, not Windows execution. The release checker validates consistency and freshness, not cryptographic attestation. Changes to source/build/test inputs require new evidence; reports expire for the gate after seven days.

Current results are under `docs/validation/net8.0/`, `net10.0/`, `SUMMARY.json`, `windows-publication.json` and the toolchain records. Historical 1.0.0 evidence is explicitly isolated under `history/1.0.0` and cannot qualify this source.

## Functional limits carried forward

Highlighting is lexical across 20 selections including plain text; compiler diagnostics, IntelliSense and semantic coloring are not implemented. Search is literal. There is no soft wrap, folding, regex search, rectangular selection or complete UI Automation TextPattern provider. Native font/IME/complex-script behavior and WPF interop need validation in the intended host. Recovery limits and plaintext storage behavior are documented in `PERSISTENCE.md`. These are documented product boundaries, not passing evidence for unsupported features.
