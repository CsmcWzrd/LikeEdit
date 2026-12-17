# Native Windows qualification

Version 1.1.0-rc.1. The package was compiled on Linux; native Windows execution is **not yet recorded**. Cross-compilation, a Linux terminal run and a simulated JSON report cannot satisfy the Windows gates.

## Required environment

Use a native Windows X64 desktop, the .NET 10 SDK and Python 3. Keep the source tree unchanged while collecting evidence. The runner requires interactive desktop access; a service, Session 0, Wine or other compatibility layer does not qualify. Also use a supported Windows edition/version for the chosen .NET runtime; see [Microsoft's Windows installation/support matrix](https://learn.microsoft.com/dotnet/core/install/windows).

## Automated control regressions

From the extracted solution root:

```powershell
.\scripts\build.ps1 -Framework net10.0 -RunGuiTests
```

The script records the source fingerprint into the actual built assemblies, runs the portable suite and executes `LikeEdit.WinForms.Tests`. The native runner opens real forms and emits `artifacts/tests/net10.0/native-windows.json`. Its currently registered 31 cases cover the original control behaviors, 11 toolbar scenarios and seven integration/lifecycle cases. A failing focus assertion requires investigation on that desktop; do not convert it to a skipped or passing case.

The native tests exercise four-Esc focus return and repeat filtering, tab/undo/caret isolation, save routing, cancellation, buffer picker, surrogate input, read-only behavior, painting, ownership, toolbar geometry/themes/zoom/keyboard/settings, modeless find hiding, reentrant close callbacks and focused-editor disposal. They do not replace physical keyboard, IME, scaling and desktop acceptance.

## Prepare the manual record from the actual build

```powershell
python scripts/prepare_windows_acceptance.py `
  --dotnet dotnet `
  --assembly tests/LikeEdit.WinForms.Tests/bin/Release/net10.0-windows/LikeEdit.WinForms.Tests.dll `
  --output artifacts/tests/net10.0/windows-acceptance.json
```

This captures environment and embedded assembly metadata using the native runner's `--build-info`. It checks the source identity and stores the captured metadata and hashes. It deliberately leaves every acceptance result **NOT RUN**. The checked-in `scripts/windows-acceptance.template.json` is an invalid starting template, not evidence.

Run the GUI from the same build:

```powershell
dotnet src/LikeEdit.Demo.WinForms/bin/Release/net10.0-windows/LikeEdit.Demo.WinForms.dll
```

Use **Help > Open sample tabs** or open your own C#, Python and XML files. The application starts with one blank tab.

## Eleven mandatory acceptance observations

| Case | What to observe |
|---|---|
| DPI 100% | Text, caret, selection, gutter, toolbar and scrolling stay aligned while resizing and zooming |
| DPI 150% | Repeat the same checks at 150%; record monitor and scaling settings |
| DPI 200% | Repeat at 200%; include moving between differently scaled monitors if available |
| IME Unicode | Enter committed text with the selected IME, including supplementary/combining text; save/reopen and compare |
| Clipboard Unicode | Copy, cut and paste Unicode among tabs and another application; source text roundtrips |
| Four physical Escape presses | First leaves Insert mode; fourth returns focus to Host application without closing a tab |
| Held Escape | Holding a key must not count as four physical presses |
| Tab isolation | Partial Esc sequence resets on tab/focus change; text, selection, caret, undo and appearance remain independent |
| Toolbar keyboard | Alt+F10, Tab/Shift+Tab/arrows, Enter/Space and Esc work; hidden toolbar can be restored through settings; settings never edit text |
| Toolbar drag | Grip drag stays inside the viewport and avoids scrollbar overlap, including after resize |
| Narrow host | Toolbar compacts/hides when space is insufficient; editor remains usable and settings remain keyboard-accessible |

After executing each case, record its actual `passed`, `elapsedMilliseconds`, `error` and detailed `observations`. Complete `acceptance.completedBy`, `windowsVersion`, `imeName`, `notes` and a UTC completion `timestampUtc`. Update total/passed/failed/skipped counters from the actual observations. Do not alter captured build/environment metadata to match another machine. Missing, skipped or failed cases block release.

## Additional host acceptance

Check source save failures and external changes/deletions, Save As cancellation, read-only files, dirty-tab close cancellation and normal shutdown. A cancelled application close must retain recovery files and continue checkpointing subsequent edits. Where a controlled Windows shutdown-cancellation scenario is available, verify another application cancelling shutdown leaves LikeEdit editing and recovery active. Forced close should apply only to that explicit attempt.

Check a busy clipboard, all required fonts/scripts, error-dialog ownership, your screen reader, and WPF `WindowsFormsHost` if used. The editor exposes accessible labels and keyboard controls but not a complete UI Automation TextPattern provider. The application remains a monospace cell editor; platform/font-specific shaping needs acceptance in the intended host.

## Evaluate the combined evidence

Place matching-source .NET 10 `portable.json` and `console-pty.json` from the Linux/macOS terminal run beside the two Windows reports, then run:

```powershell
python scripts/release_gate.py --root . `
  --reports artifacts/tests/net10.0 `
  --output artifacts/tests/net10.0/release-gate.json
```

All reports must be current (no older than seven days), use matching embedded source fingerprints, contain no failures/skips and meet named-case/runtime/platform checks. The release gate verifies consistency; it is not a cryptographic attestation service. A passing report cannot be manufactured by editing a template or calling cross-compiled code “native tested.”

The workflow may also import a completed, matching-source `docs/validation/windows-acceptance.json`. It never imports the unpassed template. See `BUILD-SCRIPTS.md` for CI behavior.
