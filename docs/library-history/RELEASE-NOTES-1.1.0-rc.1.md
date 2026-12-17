# LikeEdit C# 1.1.0-rc.1 — iteration notes

December 11, 2026. This is a verified portable/terminal release candidate with Windows executables supplied for native qualification. It is not yet designated production-ready.

## Floating toolbar and appearance

Every editor now has an independent narrow right-side toolbar with a vertically draggable grip, collapse/expand, settings, theme toggle and font zoom. The strip is 36 logical pixels wide, respects the scrollbar and adjusts when the host becomes small. Alt+F10 focuses it; Esc returns to the editor without advancing the four-Esc exit gesture.

The menu exposes Dark/Light/System/High Contrast appearance, font family/size, line numbers, current-line highlighting, whitespace marks, tab width, tabs versus spaces, auto-indent, read-only mode and lexer selection. Hidden toolbars can be restored from settings. Toolbar navigation/activation keys are handled inside the toolbar; parent command routing does not edit the document while a toolbar child owns focus.

Appearance events and capture/apply APIs are per instance. Existing control palette/font/highlighter ownership is preserved under the documented API contract. Applying settings does not change text, selection or undo history. Named-file preferences and default preferences are persisted by the demo, while embedding applications retain control of their own storage policy.

## Editor correctness and resource limits

Search and replacement now respect grapheme boundaries, validate UTF-16 input and retain the requested match-case mode across n/N repetitions. Unicode word navigation no longer stalls on joined emoji or crosses blank-line boundaries incorrectly. Paste-before (P) is implemented. Optional auto-indent and spaces-for-tab apply to keyboard commands while pasted text stays intact.

Newline/BOM changes preserve text undo history and correct saved/dirty state. Content revisions are separate from format/savepoint events so syntax tokens are not discarded unnecessarily. Undo history is bounded by configurable estimated memory and entry budgets (defaults 64 MiB and 10,000 entries). If an oversized edit cannot be retained, the edit remains applied and the status explains that it cannot be undone.

Saving now detects externally deleted originals as conflicts and rechecks the saved fingerprint immediately before replacement. The check remains optimistic; a race with an independent writer is not converted into a claimed OS-wide transaction. Save As refuses to target another open tab's file. Existing strict UTF-8, BOM/newline, temporary-file replacement and symbolic-link rules remain in place.

## Persistence and recovery

The demo remembers preferences locally and checkpoints dirty drafts on a two-second timer. Journals have per-process ownership locks, bounded snapshots, text checksums and version validation. Recovery never silently overwrites original files: restored work becomes unnamed, dirty tabs requiring Save As. The new journal must write a replacement checkpoint before the old one is acknowledged.

Corrupt/newer settings and invalid recovery records are preserved. Oversized/failed checkpoint writes retain the last successful version and surface a notice. Recovery scan limits retain excess drafts for a later scan. Empty recovered drafts still count as unsaved work. Turning off recovery stops future writes while existing drafts remain subject to explicit save/discard cleanup.

Closing and cleanup are separated: cancelled closes retain recovery, force-close approval applies to one attempt, and destructive cleanup occurs only after FormClosed. Windows shutdown cancellation therefore does not intentionally stop the persistence service while the form remains open. These native lifecycle paths still require the documented desktop acceptance.

## Hosting and focus robustness

Closing callbacks can close another tab without corrupting the target index. Recursive close of the same editor is rejected. Detached owned pages are disposed even when an EditorRemoved handler throws. Adding a preconfigured editor preserves its host palette and exit-focus target.

Find/replace windows identify their document and hide when its tab becomes hidden. They cannot continue editing a hidden tab through stale buttons. Invalid Unicode input is reported instead of escaping UI handlers. Replace All uses the actual session undo-status result.

Focused-editor disposal guards late focus/layout callbacks after owned resources are released. Toolbar actions, tab changes and focus changes reset incomplete Esc sequences. Four physical consecutive Esc presses still return focus without discarding the tab.

## Qualification and delivery

The final seven-project solution builds without warnings/errors for .NET 8 and .NET 10. Both targets pass 170 portable regressions and eight actual terminal scenarios. The native runner contains 31 compiled cases. Twenty-five release-gate validator tests pass.

The release gate binds evidence to a fingerprint embedded in the actual assemblies. It rejects missing, stale, mismatched, skipped or failed evidence. It requires a native Windows control run plus an independently completed 11-case desktop acceptance record; the checked-in template is explicitly unpassed. In this environment the gate correctly reports two missing Windows reports.

The package includes source, VS solution/projects, build scripts, opt-in CI workflow, tests, embedding and persistence documentation, Windows X64 framework-dependent GUI/console/test-runner executables, hashes and current qualification evidence. Runtime target .NET 10 is used for production qualification; .NET 8 remains a VS 2022 compatibility option.

## Remaining product boundaries

Lexical highlighting covers 20 language selections including plain text. Semantic completion, compiler diagnostics, regex search, soft wrap, folding and a complete UI Automation text provider are not implemented. The 128 MiB file cap is not a latency guarantee. Recovery stores plaintext locally and has separate per-draft/scan limits. Native Windows clipboard, IME, DPI, physical input and actual host behavior must be qualified before release promotion.
