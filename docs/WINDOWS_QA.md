# Native Windows qualification — LikeEdit Notepad

Application 1.1.0-rc.1; library 1.3.0-rc.1. Native Windows execution is **not recorded for this package**. Cross-compilation and portable/terminal results cannot satisfy these gates.

## Required environment and build

Use a native Windows x64 interactive desktop, the .NET 10 SDK and Python 3. Keep the source unchanged while collecting evidence. A service, Session 0 or compatibility layer does not qualify. Use a Windows version supported by the selected runtime; [Microsoft's installation matrix](https://learn.microsoft.com/dotnet/core/install/windows) gives the current requirements.

```powershell
.\scripts\build.ps1 -Framework net10.0 -RunGuiTests
```

The runner executes the registered baseline control, toolbar, integration/lifecycle, standard-hosting, Notepad application, comparison and History cases. It includes the actual Notepad assembly's source fingerprint. Read the generated report for its exact case count. A desktop focus failure must be investigated; it cannot be changed to a skipped or passing result.

It writes `artifacts/tests/net10.0/native-windows.json`. Do not mix old baseline evidence with this application's evidence.

## Prepare the manual record from the actual build

```powershell
python scripts/prepare_windows_acceptance.py `
  --dotnet dotnet `
  --assembly tests/LikeEdit.WinForms.Tests/bin/Release/net10.0-windows/LikeEdit.WinForms.Tests.dll `
  --output artifacts/tests/net10.0/windows-acceptance.json
```

The preparation captures the runner's native environment and embedded assembly metadata. Every case remains **NOT RUN** until a person observes it. The checked-in template is deliberately unpassed and cannot qualify a release.

Run the same application's build:

```powershell
dotnet src/LikeEdit.Notepad/bin/Release/net10.0-windows/LikeEdit.Notepad.dll
```

## Required observations

| Case | Required observation |
|---|---|
| DPI 100% | Text, caret, selection, gutter, toolbar and scrolling remain aligned on resize and zoom |
| DPI 150% | Repeat at 150%; record monitor/scaling |
| DPI 200% | Repeat at 200%; include mixed-monitor movement where available |
| IME Unicode | Commit text through the intended IME; save/reopen including supplementary and combining text |
| Clipboard Unicode | Copy, cut and paste between tabs and another application without character corruption |
| Four physical Esc presses | Standard typing remains enabled after the first three; fourth focuses the menu, preserving all tabs |
| Held Escape | Holding the key does not trigger the four-press gesture |
| Tab isolation | Partial Esc resets on switch; document/caret/undo/search/appearance stay independent |
| Toolbar keyboard | Alt+F10, navigation, activation and Esc work; hidden toolbar settings remain reachable |
| Toolbar drag | Vertical grip stays inside viewport after resizing, without covering scrollbars |
| Narrow host | Toolbar compacts/hides while settings remain keyboard-accessible |
| Encodings | Open all eleven `samples/encodings` fixtures; use explicit encoding for BOMless UTF-16/32; Save and compare exact bytes |
| Save As integrity | Cancel either dialog; try Unicode-to-ASCII failure; verify source/destination identity, dirty state and bytes |
| Tabs and normal typing | Type vi command letters as text, close clean/dirty tabs through buttons/middle-click/menu, cancel unsaved prompts |
| Recovery and settings | Crash a disposable test instance after a checkpoint; restore unnamed Unicode drafts; confirm original files are untouched and preferences survive restart |
| Printing | Page Setup and Print Preview paginate without clipping at ordinary and narrow margins; print through an available Windows printer/PDF driver and compare text |
| Notepad comparison: file diff navigation, refresh and appearance preserve both input files | Open `samples/comparison/before/Program.cs` and `after/Program.cs` through `-d` and Compare > Two files. Inspect aligned line numbers, gap rows, syntax colors, Previous/Next navigation, both scroll positions, theme/zoom and the floating toolbar. Edit a disposable input through an ordinary editor, refresh the comparison and observe the updated diff. Confirm comparison operations themselves leave both input hashes unchanged. |
| Notepad comparison: recursive directory results, drilldown and cancellation remain responsive | Compare the before/after sample directories through `-d` and Compare > Two directories. Check every expected leaf status, nested paths and same-size binary result. Open a paired file result, switch among comparison tabs, open a one-sided text file in the editor, and inspect an incomplete/link/error result. Cancel or close a deliberately larger comparison while it is active, then start a fresh one; verify responsiveness, no stale results and unchanged input bytes. |
| Notepad history: double-click and Enter reopen the selected file in a tab without losing existing edits | Open File > History or Ctrl+Shift+H. Search by filename and folder, including duplicate basenames in different directories. Double-click and press Enter to open the intended full path. Reopen a dirty tab and verify text, caret and undo are retained. Check missing-file inline errors and retry, empty search, Esc/Cancel, and BOMless UTF-16/32 reopening after restart. Replace a disposable remembered file externally and verify stale encoding metadata is not forced onto the new bytes. |
| Notepad history: 8192-entry capacity and Clear persist without closing tabs or deleting source files | Populate a disposable profile with 8,193 distinct paths; verify History retains the newest 8,192 and Recent files shows 20. Search and navigate the large list. Press the button labeled Clear while a filter is active; confirm all saved entries disappear immediately, the dialog remains open, and active tabs/unsaved text/source hashes are unchanged. Restart and confirm the list stays empty. Exercise a blocked history destination and verify Clear reports an inline error while retaining its entries. |

After actually executing a case, record `passed`, `elapsedMilliseconds`, `error`, and useful `observations`. Complete `acceptance.completedBy`, `windowsVersion`, `imeName`, `notes`, and the UTC completion `timestampUtc`. Update the total/passed/failed/skipped counts. Do not alter captured build/environment metadata to describe a different machine.

Also check errors from read-only/external-change saves, a busy clipboard, unusual fonts/scripts, screen-reader navigation, and cancellation of application/Windows shutdown. Cancellation must retain recovery and resume checkpoints. Printing is plain text with the chosen font and margins; syntax colors are not printed. Soft word wrap in the editor is not implemented.

## Combine actual evidence

Copy matching-source .NET 10 `portable.json`, `comparison-cli.json` and `console-pty.json` from a Linux/macOS run beside the Windows reports, or retain the matching Windows comparison CLI report generated by `build.ps1`. Then evaluate:

```powershell
python scripts/release_gate.py --root . `
  --reports artifacts/tests/net10.0 `
  --output artifacts/tests/net10.0/release-gate.json
```

The gate requires all five reports, matching embedded source identities, no failed/skipped cases, the expected runtime/platform/architecture, and evidence no older than seven days. It verifies internal consistency; it is not a cryptographic attestation service. The separate manual record is mandatory even when every automated native case passes. Generated interface pictures are illustrative and cannot substitute for these observed desktop checks.

The supplied CI may import a completed, matching-source `docs/validation/windows-acceptance.json`. It does not convert the unpassed template into evidence. No CI workflow has been uploaded or executed on the user's account.
