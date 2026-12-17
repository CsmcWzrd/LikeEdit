#!/usr/bin/env bash
# Build all projects, run portable regressions, optionally test the terminal/publish Windows apps.
set -euo pipefail

project_root="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)"
framework='net8.0'
configuration='Release'
dotnet_command='dotnet'
run_console_tests=false
publish=false
release_gate=false
runtime='win-x64'

usage() {
    cat <<'HELP'
Usage: scripts/build.sh [options]

  --framework net8.0|net10.0       Target framework (default: net8.0)
  --configuration Debug|Release  Configuration (default: Release)
  --dotnet PATH                  dotnet executable (default: dotnet)
  --console-tests                Run actual terminal PTY tests (Linux/macOS; Python 3)
  --publish                      Publish GUI and console apps for Windows
  --release-gate                 Require current net10.0 production evidence (including native Windows)
  --runtime win-x64|win-x86|win-arm64
                                 Publish target (default: win-x64)
  -h, --help                     Show this help

Python 3 is required for source fingerprints and qualification evidence.
Portable and comparison command-line tests always run after a successful solution build. Native Windows
GUI tests are opt-in through scripts/build.ps1 -RunGuiTests on a Windows desktop.
Published applications are framework-dependent and require the matching runtime.
HELP
}

require_value() {
    if [[ $# -lt 2 || -z "$2" ]]; then
        printf 'Missing value for %s\n' "$1" >&2
        exit 2
    fi
}

while [[ $# -gt 0 ]]; do
    case "$1" in
        --framework) require_value "$@"; framework="$2"; shift 2 ;;
        --configuration) require_value "$@"; configuration="$2"; shift 2 ;;
        --dotnet) require_value "$@"; dotnet_command="$2"; shift 2 ;;
        --runtime) require_value "$@"; runtime="$2"; shift 2 ;;
        --console-tests) run_console_tests=true; shift ;;
        --publish) publish=true; shift ;;
        --release-gate) release_gate=true; shift ;;
        -h|--help) usage; exit 0 ;;
        *) printf 'Unknown option: %s\n' "$1" >&2; usage >&2; exit 2 ;;
    esac
done

case "$framework" in net8.0|net10.0) ;; *) printf 'Unsupported framework: %s\n' "$framework" >&2; exit 2 ;; esac
case "$configuration" in Debug|Release) ;; *) printf 'Unsupported configuration: %s\n' "$configuration" >&2; exit 2 ;; esac
case "$runtime" in win-x64|win-x86|win-arm64) ;; *) printf 'Unsupported runtime: %s\n' "$runtime" >&2; exit 2 ;; esac
if ! command -v "$dotnet_command" >/dev/null 2>&1; then
    printf 'The .NET SDK executable was not found: %s\n' "$dotnet_command" >&2
    exit 1
fi
if [[ "$run_console_tests" == true ]]; then
    case "$(uname -s)" in
        Linux|Darwin) ;;
        *) printf '%s\n' 'PTY tests require Linux/macOS. Use build.ps1 -RunGuiTests for native Windows control tests.' >&2; exit 1 ;;
    esac
    command -v python3 >/dev/null 2>&1 || { printf '%s\n' 'Python 3 is required for --console-tests.' >&2; exit 1; }
fi

command -v python3 >/dev/null 2>&1 || { printf '%s\n' 'Python 3 is required to record source-bound build evidence.' >&2; exit 1; }
if [[ "$release_gate" == true && "$framework" != net10.0 ]]; then
    printf '%s\n' 'Production qualification uses net10.0; net8.0 is a compatibility target.' >&2
    exit 2
fi
python3 "$project_root/tests/test_release_gate.py"
report_directory="$project_root/artifacts/tests/$framework"
mkdir -p -- "$report_directory"
source_fingerprint="$(python3 "$project_root/scripts/source_fingerprint.py" --root "$project_root" --json "$report_directory/source-fingerprint.json")"
if [[ ! "$source_fingerprint" =~ ^[0-9a-f]{64}$ ]]; then
    printf '%s\n' 'Source fingerprint generation failed.' >&2
    exit 1
fi
"$dotnet_command" build "$project_root/LikeEdit.Notepad.sln" -c "$configuration" \
    "-p:LikeEditTargetFramework=$framework" "-p:LikeEditSourceFingerprint=$source_fingerprint" -m:1 -nr:false --nologo
"$dotnet_command" "$project_root/tests/LikeEdit.Tests/bin/$configuration/$framework/LikeEdit.Tests.dll" \
    --json "$report_directory/portable.json"
python3 "$project_root/tests/comparison_cli_smoke.py" --dotnet "$dotnet_command" \
    --assembly "$project_root/src/LikeEdit.Console/bin/$configuration/$framework/LikeEdit.Console.dll" \
    --report "$report_directory/comparison-cli.json"

if [[ "$run_console_tests" == true ]]; then
    python3 "$project_root/tests/console_pty_smoke.py" --dotnet "$dotnet_command" \
        --assembly "$project_root/src/LikeEdit.Console/bin/$configuration/$framework/LikeEdit.Console.dll" \
        --report "$report_directory/console-pty.json"
fi

if [[ "$publish" == true ]]; then
    publish_root="$project_root/artifacts/$framework/$runtime"
    "$dotnet_command" publish "$project_root/src/LikeEdit.Notepad/LikeEdit.Notepad.csproj" \
        -c "$configuration" "-p:LikeEditTargetFramework=$framework" "-p:LikeEditSourceFingerprint=$source_fingerprint" -r "$runtime" \
        --self-contained false -p:UseAppHost=true -o "$publish_root/gui" -m:1 -nr:false --nologo
    "$dotnet_command" publish "$project_root/src/LikeEdit.Console/LikeEdit.Console.csproj" \
        -c "$configuration" "-p:LikeEditTargetFramework=$framework" "-p:LikeEditSourceFingerprint=$source_fingerprint" -r "$runtime" \
        --self-contained false -p:UseAppHost=true -o "$publish_root/console" -m:1 -nr:false --nologo
    printf 'Published framework-dependent Windows applications: %s\n' "$publish_root"
fi
final_fingerprint="$(python3 "$project_root/scripts/source_fingerprint.py" --root "$project_root")"
if [[ "$final_fingerprint" != "$source_fingerprint" ]]; then
    printf '%s\n' 'Source/build inputs changed during verification. Rebuild before relying on these reports.' >&2
    exit 1
fi
if [[ "$release_gate" == true ]]; then
    python3 "$project_root/scripts/release_gate.py" --root "$project_root" --reports "$report_directory" --output "$report_directory/release-gate.json"
fi
printf 'Build and requested tests succeeded for %s. Portable report: %s\n' "$framework" "$report_directory/portable.json"
