#!/usr/bin/env python3
"""Evaluate recorded production evidence. Missing or stale evidence blocks release.

This checker never runs or fabricates tests. A green cross-build alone is insufficient:
production requires matching-source portable, real-terminal, and native Windows evidence.
"""
from __future__ import annotations
import argparse
import datetime as dt
import json
import hashlib
from pathlib import Path
import re
from typing import Any
from source_fingerprint import fingerprint

POLICY_PATH = Path(__file__).with_name('release_policy.json')


def parse_time(value: Any) -> dt.datetime:
    if not isinstance(value, str):
        raise ValueError('timestampUtc must be an ISO-8601 string')
    parsed = dt.datetime.fromisoformat(value.replace('Z', '+00:00'))
    if parsed.tzinfo is None:
        raise ValueError('timestampUtc must include its UTC offset')
    return parsed.astimezone(dt.timezone.utc)


def native_cases(root: Path) -> list[str]:
    found: set[str] = set()
    folder = root / 'tests' / 'LikeEdit.WinForms.Tests'
    for path in sorted(folder.rglob('*.cs')):
        if 'obj' in path.parts or 'bin' in path.parts:
            continue
        for match in re.finditer(r'\b(?:Run|test)\s*\(\s*"((?:\\.|[^"\\])*)"', path.read_text(encoding='utf-8-sig')):
            try:
                found.add(json.loads('"' + match.group(1) + '"'))
            except json.JSONDecodeError as ex:
                raise ValueError(f'Unsupported escaped native test name in {path.name}') from ex
    return sorted(found)


def validate_report(data: Any, expected: dict[str, Any], current: str, required_names: list[str],
                    now: dt.datetime, max_age_hours: int) -> list[str]:
    errors: list[str] = []
    if not isinstance(data, dict):
        return ['Evidence must be a JSON object.']
    if data.get('schemaVersion') != 1:
        errors.append('Expected evidence schemaVersion 1.')
    if data.get('suite') != expected['suite']:
        errors.append(f"Expected suite {expected['suite']}.")
    if data.get('framework') != 'net10.0':
        errors.append('Production evidence must target net10.0.')
    if data.get('sourceFingerprint') != current:
        errors.append('Evidence does not match the current source/build/test fingerprint.')
    metadata = data.get('assemblyFingerprints')
    if data.get('assemblyFingerprintsMatch') is not True or not isinstance(metadata, dict):
        errors.append('Missing agreement between the tested assemblies and their embedded fingerprints.')
    else:
        for assembly in expected['assemblies']:
            if metadata.get(assembly) != current:
                errors.append(f'Embedded fingerprint mismatch or absence: {assembly}.')
        if any(value != current for value in metadata.values()):
            errors.append('One or more reported assemblies have a different source fingerprint.')
    try:
        timestamp = parse_time(data.get('timestampUtc'))
        age = now - timestamp
        if age > dt.timedelta(hours=max_age_hours):
            errors.append(f'Evidence is older than {max_age_hours} hours.')
        if age < -dt.timedelta(minutes=10):
            errors.append('Evidence timestamp is in the future.')
    except (ValueError, TypeError) as ex:
        errors.append(str(ex))
    environment = data.get('environment')
    if not isinstance(environment, dict):
        errors.append('Missing runtime environment information.')
    else:
        if not str(environment.get('frameworkDescription', '')).startswith('.NET 10.'):
            errors.append('Evidence was not recorded under a .NET 10 runtime.')
        if environment.get('osPlatform') not in expected['platforms']:
            errors.append('Evidence was recorded on an unsupported platform for this suite.')
        if expected.get('architectures') and environment.get('architecture') not in expected['architectures']:
            errors.append('Evidence architecture does not match the shipping target.')
        if expected.get('interactive') and environment.get('userInteractive') is not True:
            errors.append('Native GUI evidence requires an interactive Windows desktop.')
        if expected.get('nativeWindows') and environment.get('compatibilityLayerDetected') is not False:
            errors.append('Native Windows evidence must explicitly report no compatibility layer.')
    if expected.get('manualAcceptance'):
        acceptance = data.get('acceptance')
        if not isinstance(acceptance, dict) or any(not isinstance(acceptance.get(key), str) or not acceptance[key].strip()
                for key in ('completedBy', 'windowsVersion', 'imeName')):
            errors.append('Manual acceptance requires the tester identity, actual Windows version and chosen IME.')
        source = data.get('metadataSource')
        info = data.get('buildInfo')
        if not isinstance(source, dict) or source.get('kind') != 'compiled-native-runner' or not isinstance(info, dict):
            errors.append('Manual acceptance metadata must come from the compiled native runner --build-info output.')
        else:
            canonical = json.dumps(info, sort_keys=True, separators=(',', ':'), ensure_ascii=False).encode('utf-8')
            if source.get('buildInfoSha256') != hashlib.sha256(canonical).hexdigest():
                errors.append('Captured build-info metadata has changed or is incomplete.')
            assembly_hash = source.get('assemblySha256')
            if not isinstance(assembly_hash, str) or re.fullmatch(r'[0-9a-f]{64}', assembly_hash) is None:
                errors.append('Missing SHA-256 of the compiled native acceptance runner.')
            for key in ('sourceFingerprint', 'assemblyFingerprintsMatch', 'assemblyFingerprints', 'framework', 'environment'):
                if info.get(key) != data.get(key):
                    errors.append('Manual acceptance identity/environment disagrees with captured build-info: ' + key + '.')
            try:
                captured = parse_time(source.get('capturedUtc'))
                completed = parse_time(data.get('timestampUtc'))
                if captured > completed + dt.timedelta(minutes=1):
                    errors.append('Manual acceptance predates metadata collection.')
                if now - captured > dt.timedelta(hours=max_age_hours) or captured > now + dt.timedelta(minutes=10):
                    errors.append('Manual acceptance metadata collection is stale or in the future.')
            except (ValueError, TypeError) as ex:
                errors.append(str(ex))
        manual_results = data.get('results')
        if isinstance(manual_results, list) and any(not isinstance(case, dict)
                or not isinstance(case.get('observations'), str) or not case['observations'].strip()
                or case['observations'].strip().upper() in ('NOT RUN', 'TODO', 'N/A') for case in manual_results):
            errors.append('Every manual acceptance case requires concrete observed results.')
    counts = {}
    for key in ('total', 'passed', 'failed', 'skipped'):
        value = data.get(key)
        if type(value) is not int or value < 0:
            errors.append(f'{key} must be a nonnegative integer.')
        else:
            counts[key] = value
    results = data.get('results')
    if not isinstance(results, list):
        errors.append('Missing individual test results.')
        results = []
    names = [result.get('name') for result in results if isinstance(result, dict)]
    if len(names) != len(results) or any(not isinstance(name, str) or not name for name in names):
        errors.append('Every test result requires a nonempty name.')
    elif len(names) != len(set(names)):
        errors.append('Duplicate test result names are not accepted.')
    if any(not isinstance(result, dict) or result.get('passed') is not True for result in results):
        errors.append('One or more individual tests did not pass.')
    missing = sorted(set(required_names) - set(n for n in names if isinstance(n, str)))
    if missing:
        errors.append('Missing required cases: ' + '; '.join(missing))
    if len(counts) == 4:
        if counts['failed'] != 0 or counts['skipped'] != 0:
            errors.append('All required cases must execute without failures or skips.')
        if counts['total'] != counts['passed'] or counts['total'] != len(results):
            errors.append('Reported test counts do not agree with individual passed results.')
        if counts['total'] < expected['minimumCases']:
            errors.append(f"Expected at least {expected['minimumCases']} cases.")
    return errors


def evaluate(root: Path, reports: Path, *, now: dt.datetime | None = None,
             policy: dict[str, Any] | None = None) -> dict[str, Any]:
    root, reports = root.resolve(), reports.resolve()
    policy = policy or json.loads(POLICY_PATH.read_text(encoding='utf-8'))
    now = now or dt.datetime.now(dt.timezone.utc)
    current, files = fingerprint(root)
    discovered = native_cases(root)
    checks = []
    for expected in policy['requiredEvidence']:
        path = reports / expected['file']
        names = list(expected.get('requiredCases', []))
        if expected.get('discoverNativeCases'):
            names = sorted(set(names) | set(discovered))
        if not path.is_file():
            errors = [f"Missing evidence: {expected['file']}."]
        else:
            try:
                data = json.loads(path.read_text(encoding='utf-8-sig'))
                errors = validate_report(data, expected, current, names, now, policy['maxEvidenceAgeHours'])
            except (OSError, UnicodeError, ValueError) as ex:
                errors = ['Cannot read evidence: ' + str(ex)]
        checks.append({'name': expected['suite'], 'evidence': expected['file'],
                       'passed': not errors, 'requiredNamedCases': len(names), 'issues': errors})
    ready = all(check['passed'] for check in checks)
    return {'schemaVersion': 1, 'product': 'LikeEdit Notepad', 'productionReady': ready,
            'status': 'READY' if ready else 'BLOCKED', 'productionFramework': 'net10.0',
            'timestampUtc': now.isoformat(), 'sourceFingerprint': current,
            'sourceInputCount': len(files), 'checks': checks,
            'interpretation': 'Recorded test evidence only. Cross-compilation never substitutes for native Windows execution. '
                              'This checker validates consistency; it is not an attestation/signature system.'}


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--root', type=Path, default=Path(__file__).resolve().parents[1])
    parser.add_argument('--reports', type=Path, required=True,
                        help='Directory containing portable.json, comparison-cli.json, console-pty.json, native-windows.json and windows-acceptance.json for net10.0')
    parser.add_argument('--output', type=Path)
    args = parser.parse_args()
    result = evaluate(args.root, args.reports)
    text = json.dumps(result, indent=2) + '\n'
    if args.output:
        args.output.parent.mkdir(parents=True, exist_ok=True)
        args.output.write_text(text, encoding='utf-8')
    print(text, end='')
    return 0 if result['productionReady'] else 1


if __name__ == '__main__':
    raise SystemExit(main())
