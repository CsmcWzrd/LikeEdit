#!/usr/bin/env python3
"""Prepare an UNPASSED Windows acceptance record using a compiled native runner's identity.

This tool records environment/build metadata only. It never marks acceptance checks as
passed. Run the checks on the specified Windows machine, record concrete observations,
and set the completion timestamp/counters only after the work has actually completed.
"""
from __future__ import annotations
import argparse
import datetime as dt
import hashlib
import json
from pathlib import Path
import subprocess
import sys
from source_fingerprint import fingerprint

ROOT = Path(__file__).resolve().parents[1]
ASSEMBLIES = ('LikeEdit.WinForms.Tests', 'LikeEdit.Core', 'LikeEdit.Syntax', 'LikeEdit.WinForms', 'LikeEdit.Notepad')


def build_info_hash(info: dict) -> str:
    return hashlib.sha256(json.dumps(info, sort_keys=True, separators=(',', ':'), ensure_ascii=False).encode('utf-8')).hexdigest()


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--dotnet', default='dotnet')
    parser.add_argument('--assembly', type=Path, required=True, help='Built net10.0-windows LikeEdit.WinForms.Tests.dll')
    parser.add_argument('--root', type=Path, default=ROOT, help='Unmodified source corresponding to the tested binaries')
    parser.add_argument('--output', type=Path, required=True, help='New acceptance record, conventionally artifacts/tests/net10.0/windows-acceptance.json')
    args = parser.parse_args()
    if sys.platform != 'win32':
        parser.error('Acceptance metadata must be collected on the actual native Windows test computer.')
    if not args.assembly.is_file():
        parser.error('The compiled native test assembly does not exist.')
    if args.output.exists():
        parser.error('The output already exists; use a new filename to preserve any recorded observations.')
    result = subprocess.run([args.dotnet, str(args.assembly.resolve()), '--build-info'],
                            capture_output=True, text=True, timeout=30)
    if result.returncode != 0:
        parser.error('The compiled runner could not provide build metadata: ' + result.stderr)
    try:
        info = json.loads(result.stdout)
    except json.JSONDecodeError as ex:
        parser.error('The compiled runner did not return valid build-info JSON: ' + str(ex))
    current, _ = fingerprint(args.root)
    environment = info.get('environment', {})
    metadata = info.get('assemblyFingerprints', {})
    if (info.get('sourceFingerprint') != current or info.get('assemblyFingerprintsMatch') is not True
            or any(metadata.get(name) != current for name in ASSEMBLIES)):
        parser.error('Source and compiled assembly identities do not match. Rebuild the exact source with scripts/build.ps1 first.')
    if (info.get('framework') != 'net10.0' or environment.get('osPlatform') != 'Windows'
            or environment.get('architecture') != 'X64' or environment.get('userInteractive') is not True
            or environment.get('compatibilityLayerDetected') is not False):
        parser.error('Acceptance requires the matching .NET 10 x64 runner on an interactive native Windows desktop.')
    report = json.loads((ROOT / 'scripts/windows-acceptance.template.json').read_text(encoding='utf-8'))
    for key in ('sourceFingerprint', 'assemblyFingerprintsMatch', 'assemblyFingerprints', 'framework', 'environment'):
        report[key] = info[key]
    report['buildInfo'] = info
    report['metadataSource'] = {
        'kind': 'compiled-native-runner', 'assemblyName': args.assembly.name,
        'assemblySha256': hashlib.sha256(args.assembly.read_bytes()).hexdigest(),
        'buildInfoSha256': build_info_hash(info),
        'capturedUtc': dt.datetime.now(dt.timezone.utc).isoformat(),
    }
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(report, indent=2) + '\n', encoding='utf-8')
    print(f'Prepared unpassed acceptance record: {args.output}')
    print('All acceptance cases remain NOT RUN. Execute them and record observations; this file cannot pass the release gate yet.')
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
