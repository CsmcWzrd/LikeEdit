#!/usr/bin/env python3
"""Unit tests for rejection of missing, stale or mismatched release evidence.

All reports here are temporary synthetic fixtures used only to test the validator;
none is production qualification evidence.
"""
from __future__ import annotations
import datetime as dt
import importlib.util
import json
import hashlib
from pathlib import Path
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'scripts'))
from release_gate import evaluate, native_cases
from source_fingerprint import fingerprint


class ReleaseGateTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix='likeedit-gate-unit-fixture-')
        self.root = Path(self.temp.name)
        self.reports = self.root / 'artifacts' / 'reports'
        self.reports.mkdir(parents=True)
        (self.root / 'src').mkdir()
        (self.root / 'src' / 'App.cs').write_text('class App { }\n')
        native = self.root / 'tests' / 'LikeEdit.WinForms.Tests'
        native.mkdir(parents=True)
        (native / 'Program.cs').write_text('Run("Native case A", () => {});\n')
        self.now = dt.datetime(2026, 12, 11, 12, tzinfo=dt.timezone.utc)
        self.policy = {'maxEvidenceAgeHours': 168, 'requiredEvidence': [
            {'file': 'portable.json', 'suite': 'LikeEdit.Tests', 'assemblies': ['LikeEdit.Tests', 'LikeEdit.Core', 'LikeEdit.Syntax'],
             'platforms': ['Windows', 'Linux'], 'minimumCases': 2},
            {'file': 'native-windows.json', 'suite': 'LikeEdit.WinForms.Tests',
             'assemblies': ['LikeEdit.WinForms.Tests', 'LikeEdit.Core', 'LikeEdit.Syntax', 'LikeEdit.WinForms'],
             'platforms': ['Windows'], 'interactive': True, 'nativeWindows': True, 'minimumCases': 1, 'discoverNativeCases': True},
            {'file': 'windows-acceptance.json', 'suite': 'LikeEdit.Windows.Acceptance',
             'assemblies': ['LikeEdit.WinForms.Tests', 'LikeEdit.Core', 'LikeEdit.Syntax', 'LikeEdit.WinForms'],
             'platforms': ['Windows'], 'architectures': ['X64'], 'interactive': True, 'nativeWindows': True,
             'manualAcceptance': True, 'minimumCases': 1, 'requiredCases': ['Manual acceptance fixture']}
        ]}
        self.current = fingerprint(self.root)[0]
        for item in self.policy['requiredEvidence']:
            names = ['Portable A', 'Portable B'] if item['suite'] == 'LikeEdit.Tests' else ['Manual acceptance fixture'] if item.get('manualAcceptance') else ['Native case A']
            report = {'schemaVersion': 1, 'suite': item['suite'], 'framework': 'net10.0',
                'sourceFingerprint': self.current, 'assemblyFingerprintsMatch': True,
                'assemblyFingerprints': {name: self.current for name in item['assemblies']},
                'timestampUtc': self.now.isoformat(), 'environment': {'osPlatform': item['platforms'][0],
                'frameworkDescription': '.NET 10.0.16', 'architecture': 'X64', 'userInteractive': True, 'compatibilityLayerDetected': False},
                'total': len(names), 'passed': len(names), 'failed': 0, 'skipped': 0,
                'results': [{'name': name, 'passed': True} for name in names]}
            if item.get('manualAcceptance'):
                # Synthetic temporary validator fixture only, never a native acceptance result.
                report['acceptance'] = {'completedBy': 'validator fixture', 'windowsVersion': 'synthetic', 'imeName': 'synthetic'}
                report['results'][0]['observations'] = 'Synthetic observation for validator unit test only.'
                info = {key: report[key] for key in ('sourceFingerprint', 'assemblyFingerprintsMatch', 'assemblyFingerprints', 'framework', 'environment')}
                report['buildInfo'] = info
                report['metadataSource'] = {'kind': 'compiled-native-runner', 'assemblySha256': '1' * 64,
                    'buildInfoSha256': hashlib.sha256(json.dumps(info, sort_keys=True, separators=(',', ':'), ensure_ascii=False).encode()).hexdigest(),
                    'capturedUtc': self.now.isoformat()}
            (self.reports / item['file']).write_text(json.dumps(report))

    def tearDown(self):
        self.temp.cleanup()

    def result(self):
        return evaluate(self.root, self.reports, now=self.now, policy=self.policy)

    def change(self, key, value, filename='native-windows.json'):
        path = self.reports / filename
        data = json.loads(path.read_text())
        if '.' in key:
            outer, inner = key.split('.', 1)
            data[outer][inner] = value
        else:
            data[key] = value
        path.write_text(json.dumps(data))

    def test_matching_temporary_fixtures_pass_validator(self):
        self.assertTrue(self.result()['productionReady'])

    def test_missing_native_report_blocks(self):
        (self.reports / 'native-windows.json').unlink()
        self.assertFalse(self.result()['productionReady'])

    def test_missing_manual_acceptance_blocks(self):
        (self.reports / 'windows-acceptance.json').unlink()
        self.assertFalse(self.result()['productionReady'])

    def test_template_is_never_completed_acceptance_evidence(self):
        template = (ROOT / 'scripts/windows-acceptance.template.json').read_text()
        (self.reports / 'windows-acceptance.json').write_text(template)
        self.assertFalse(self.result()['productionReady'])

    def test_automated_native_report_cannot_replace_manual_acceptance(self):
        (self.reports / 'windows-acceptance.json').write_text((self.reports / 'native-windows.json').read_text())
        self.assertFalse(self.result()['productionReady'])

    def test_manual_acceptance_requires_observations(self):
        self.change('results', [{'name': 'Manual acceptance fixture', 'passed': True, 'observations': ''}], 'windows-acceptance.json')
        self.assertFalse(self.result()['productionReady'])

    def test_manual_acceptance_requires_tester_and_ime(self):
        self.change('acceptance.imeName', '', 'windows-acceptance.json')
        self.assertFalse(self.result()['productionReady'])

    def test_manual_acceptance_rejects_changed_metadata(self):
        self.change('metadataSource.buildInfoSha256', '0' * 64, 'windows-acceptance.json')
        self.assertFalse(self.result()['productionReady'])

    def test_manual_acceptance_cannot_predate_metadata_capture(self):
        self.change('metadataSource.capturedUtc', (self.now + dt.timedelta(hours=1)).isoformat(), 'windows-acceptance.json')
        self.assertFalse(self.result()['productionReady'])

    def test_production_policy_requires_separate_acceptance_file(self):
        policy = json.loads((ROOT / 'scripts/release_policy.json').read_text())
        self.assertEqual(len(policy['requiredEvidence']), 5)
        acceptance = next(x for x in policy['requiredEvidence'] if x['suite'] == 'LikeEdit.Windows.Acceptance')
        self.assertEqual(acceptance['file'], 'windows-acceptance.json')
        self.assertTrue(acceptance['manualAcceptance'])
        self.assertEqual(len(acceptance['requiredCases']), 20)
        self.assertIn('LikeEdit.Notepad', acceptance['assemblies'])

    def test_production_policy_requires_comparison_command_line_evidence(self):
        policy = json.loads((ROOT / 'scripts/release_policy.json').read_text())
        comparison = next(x for x in policy['requiredEvidence'] if x['suite'] == 'LikeEdit.Comparison.Cli')
        self.assertEqual(comparison['file'], 'comparison-cli.json')
        self.assertGreaterEqual(comparison['minimumCases'], 18)
        self.assertIn('LikeEdit.Console', comparison['assemblies'])
        self.assertIn('LikeEdit.Core', comparison['assemblies'])

    def test_linux_native_report_is_not_windows_evidence(self):
        self.change('environment.osPlatform', 'Linux')
        self.assertFalse(self.result()['productionReady'])

    def test_noninteractive_windows_blocks(self):
        self.change('environment.userInteractive', False)
        self.assertFalse(self.result()['productionReady'])

    def test_compatibility_layer_blocks(self):
        self.change('environment.compatibilityLayerDetected', True)
        self.assertFalse(self.result()['productionReady'])

    def test_stale_source_blocks(self):
        (self.root / 'src' / 'App.cs').write_text('class Changed { }\n')
        self.assertFalse(self.result()['productionReady'])

    def test_disagreeing_assembly_fingerprints_block(self):
        self.change('assemblyFingerprints.LikeEdit.Core', '0' * 64)
        self.assertFalse(self.result()['productionReady'])

    def test_old_timestamp_blocks(self):
        self.change('timestampUtc', (self.now - dt.timedelta(days=8)).isoformat())
        self.assertFalse(self.result()['productionReady'])

    def test_future_timestamp_blocks(self):
        self.change('timestampUtc', (self.now + dt.timedelta(hours=1)).isoformat())
        self.assertFalse(self.result()['productionReady'])

    def test_failed_result_with_falsely_green_counts_blocks(self):
        self.change('results', [{'name': 'Native case A', 'passed': False}])
        self.assertFalse(self.result()['productionReady'])

    def test_missing_named_case_blocks(self):
        self.change('results', [{'name': 'Wrong case', 'passed': True}])
        self.assertFalse(self.result()['productionReady'])

    def test_duplicate_cases_block(self):
        self.change('results', [{'name': 'Native case A', 'passed': True}] * 2)
        self.change('total', 2); self.change('passed', 2)
        self.assertFalse(self.result()['productionReady'])

    def test_wrong_framework_blocks(self):
        self.change('framework', 'net8.0')
        self.assertFalse(self.result()['productionReady'])

    def test_wrong_native_architecture_blocks(self):
        self.policy['requiredEvidence'][1]['architectures'] = ['X64']
        self.change('environment.architecture', 'Arm64')
        self.assertFalse(self.result()['productionReady'])

    def test_skipped_cases_block(self):
        self.change('skipped', 1)
        self.assertFalse(self.result()['productionReady'])

    def test_native_case_discovery_includes_toolbar_file(self):
        (self.root / 'tests' / 'LikeEdit.WinForms.Tests' / 'ToolbarTests.cs').write_text('test("Toolbar case", () => {});\n')
        self.assertEqual(native_cases(self.root), ['Native case A', 'Toolbar case'])

    def test_fingerprint_ignores_generated_reports_and_normalizes_checkout_endings(self):
        before = fingerprint(self.root)[0]
        (self.root / 'src' / 'App.cs').write_bytes(b'class App { }\r\n')
        (self.reports / 'more.json').write_text('{"sourceFingerprint":"generated"}')
        self.assertEqual(fingerprint(self.root)[0], before)

    def test_fingerprint_includes_exact_encoding_fixture_bytes(self):
        samples = self.root / 'samples' / 'encodings'
        samples.mkdir(parents=True)
        sample = samples / 'example.txt'
        sample.write_bytes(b'\xff\xfeA\x00\r\n')
        first = fingerprint(self.root)[0]
        sample.write_bytes(b'\xff\xfeA\x00\n')
        self.assertNotEqual(first, fingerprint(self.root)[0])

    def test_fingerprint_includes_embedded_icon_bytes(self):
        assets = self.root / 'assets'
        assets.mkdir()
        icon = assets / 'app.ico'
        icon.write_bytes(b'icon\r\ndata')
        first = fingerprint(self.root)[0]
        icon.write_bytes(b'icon\ndata')
        self.assertNotEqual(first, fingerprint(self.root)[0])

    def test_fingerprint_includes_exact_comparison_fixture_bytes(self):
        samples = self.root / 'samples' / 'comparison' / 'before'
        samples.mkdir(parents=True)
        sample = samples / 'example.txt'
        sample.write_bytes(b'text\r\n')
        first = fingerprint(self.root)[0]
        sample.write_bytes(b'text\n')
        self.assertNotEqual(first, fingerprint(self.root)[0])


if __name__ == '__main__':
    unittest.main(verbosity=2)
