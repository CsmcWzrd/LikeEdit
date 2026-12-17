# Build scripts and CI

Python 3 and the selected .NET SDK are required. The scripts build all seven projects in the solution, run the portable regression executable, and run the comparison CLI smoke suite against the compiled console application. They use single-node MSBuild (`-m:1 -nr:false`), propagate failures, and place JSON reports in `artifacts/tests/<framework>/`.

## Windows PowerShell

Run from the extracted solution directory:

```powershell
.\scripts\build.ps1
.\scripts\build.ps1 -Framework net10.0
```

The default framework is `net8.0` for Visual Studio 2022 compatibility; production qualification uses `net10.0`. `net10.0` requires its corresponding SDK. Pass `-DotNet 'C:\path\to\dotnet.exe'` to choose a specific installation, and `-Configuration Debug` to change the default Release build.

To exercise the native Windows controls on a desktop:

```powershell
.\scripts\build.ps1 -Framework net10.0 -RunGuiTests
```

This opt-in test executable opens actual Windows Forms controls. It checks focus handoff, four-Escape handling, auto-repeat filtering, tab isolation, read-only editing, drawing, comparison controls, searchable History reopening/Clear, and other implemented regressions. It needs an interactive Windows desktop; it is not intended for a Windows service session. The script rejects the switch on other operating systems or when `.NET` reports a noninteractive process. A nominally interactive runner still needs a usable desktop for its focus assertions to pass.

To publish framework-dependent Windows executables:

```powershell
.\scripts\build.ps1 -Framework net10.0 -Publish -Runtime win-x64
```

The GUI and terminal applications are written to `artifacts/net10.0/win-x64/gui/` and `artifacts/net10.0/win-x64/console/`. `win-x86` and `win-arm64` are also selectable publish targets; selecting a target does not establish that it has been executed or qualified. Publishing uses `--self-contained false` and includes app hosts. The destination computer needs the matching .NET Windows Desktop Runtime for the GUI and the matching .NET runtime for the terminal application. Keep all files in each publish directory together.

Both published applications accept `-d left right` for two files or two directory trees. The GUI opens a read-only comparison window; the console emits a report and returns 0 for equality, 1 for differences, 2 for an invalid/incomplete comparison, or 130 for cancellation. See [COMPARISON.md](COMPARISON.md).

## Bash on Linux or macOS

```sh
bash scripts/build.sh
bash scripts/build.sh --framework net10.0 --console-tests
bash scripts/build.sh --framework net10.0 --publish --runtime win-x64
```

`--dotnet '/path/to/dotnet'` selects the SDK installation. `--console-tests` requires Python 3 and a Unix pseudo-terminal, then drives the real terminal frontend and checks resulting files. `--publish` can cross-publish Windows app hosts from a non-Windows development machine; this is compilation and packaging, not Windows runtime verification.

Both scripts always run the portable tests and `tests/comparison_cli_smoke.py`. The latter requires no pseudo-terminal, checks real `-d` reports and input preservation, and writes `comparison-cli.json`. `--console-tests` additionally runs the interactive editor PTY suite and writes `console-pty.json`; it is a separate check. The scripts do not install SDKs or runtime components. The SDK may restore Microsoft's platform reference/app-host packs where needed; the projects have no third-party package dependencies.

## GitHub Actions configuration

The included workflow defines four build jobs:

| Runner | Target framework | Test suites |
|---|---|---|
| Ubuntu | .NET 8 | Portable, comparison CLI and terminal PTY |
| Windows | .NET 8 | Portable and comparison CLI; native GUI tests opt-in |
| Ubuntu | .NET 10 | Portable, comparison CLI and terminal PTY |
| Windows | .NET 10 | Portable and comparison CLI; native GUI tests opt-in |

It runs on pushes, pull requests, and manual dispatch. Each job creates a temporary `global.json` from the installed SDK version so a newer SDK preinstalled on the runner cannot silently replace the matrix selection. A manual `run_windows_gui_tests` checkbox enables native control tests in Windows jobs. Hosted-runner desktop capabilities can affect those tests; leave the checkbox off for normal build validation and run the same suite on a Windows desktop when qualifying a release.

JSON reports are uploaded when present, including after a later step fails. The workflow file is supplied for use in a repository; its presence does not mean the workflow has been executed. Build and execution evidence for this package belongs in its validation report.

The workflow uses the documented action APIs for [checkout](https://github.com/actions/checkout), [SDK setup and SDK-version selection](https://github.com/actions/setup-dotnet), and [artifact upload](https://github.com/actions/upload-artifact).


## Source-bound production evidence

Each script computes `scripts/source_fingerprint.py`, passes the result through `LikeEditSourceFingerprint` into assembly metadata, and checks that source/build/test inputs did not change during the run. Documentation, archives, generated reports and build outputs are excluded from that fingerprint; the source package manifest separately records the exact bytes of delivered files. Code/config line endings are normalized to LF for the build-input fingerprint so normal Windows checkout conversion does not change source identity. Encoding fixtures and binary assets are hashed byte for byte; .gitattributes prevents fixture newline conversion.

Reports read the fingerprint from compiled assemblies, not from a shell environment variable. The gate checks matching identities for the test runner and libraries, individual case results, timestamps, supported qualification runtime and native environment metadata. Comparison sample bytes and the CLI smoke script are included in the build-input identity.

To evaluate production readiness:

```powershell
.\scripts\build.ps1 -Framework net10.0 -RunGuiTests -ReleaseGate
```

```sh
bash scripts/build.sh --framework net10.0 --console-tests --release-gate
```

These commands require all five reports under `artifacts/tests/net10.0`: `portable.json`, `comparison-cli.json`, `console-pty.json`, `native-windows.json`, and `windows-acceptance.json`. The selected build run generates the suites it can execute; the other required evidence must already be present. A single OS cannot execute both Unix PTY and native Windows suites; combine evidence from the same unchanged source tree. Manual desktop acceptance is prepared and completed as documented in [WINDOWS_QA.md](WINDOWS_QA.md), including file comparison navigation/refresh and recursive directory drilldown/cancellation. Missing native/manual evidence produces an intentional nonzero gate exit even if compilation and available automated tests passed.

`tests/test_release_gate.py` validates the gate using temporary synthetic fixtures. Those tests do not count as actual editor execution or native Windows qualification.

The workflow's optional `verify_production_gate` dispatch checkbox runs native tests, combines matching .NET 10 platform reports and evaluates the gate. It remains blocked if GUI execution fails or manual acceptance is missing. A hosted CI runner does not automatically satisfy interactive desktop behavior. The supplied workflow has not been uploaded or executed on the user's GitHub account.
