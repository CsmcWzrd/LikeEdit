#!/usr/bin/env python3
"""Fingerprint the actual LikeEdit source, tests, and build configuration.

Generated reports, binaries, archives and documentation do not affect this identity.
Source paths and bytes are hashed, so changes, additions, deletions and renames count.
"""
from __future__ import annotations
import argparse
import hashlib
import json
from pathlib import Path

EXCLUDED_DIRECTORIES = {'.git', '.vs', 'bin', 'obj', 'artifacts', '__pycache__', 'docs'}
SOURCE_SUFFIXES = {'.cs', '.csproj', '.props', '.targets', '.sln', '.py', '.ps1', '.sh', '.yml', '.yaml', '.json', '.resx', '.manifest'}
EXCLUDED_FILES = {'SOURCE-MANIFEST.json', 'source-fingerprint.json', 'release-gate.json'}


def fingerprint(root: Path) -> tuple[str, list[dict[str, object]]]:
    root = root.resolve()
    entries = []
    digest = hashlib.sha256()
    for path in sorted(root.rglob('*')):
        relative = path.relative_to(root)
        if not path.is_file() or any(p in EXCLUDED_DIRECTORIES for p in relative.parts):
            continue
        is_encoding_fixture = relative.parts[:2] in (('samples', 'encodings'), ('samples', 'comparison'))
        is_resource = relative.parts[0] == 'assets'
        if path.name in EXCLUDED_FILES or (path.suffix.lower() not in SOURCE_SUFFIXES and not is_encoding_fixture and not is_resource and path.name != '.gitattributes'):
            continue
        data = path.read_bytes()
        # Ignore line-ending conversion by checkout for text source, but not other edits.
        if not is_encoding_fixture and not is_resource:
            data = data.replace(b'\r\n', b'\n')
        source_hash = hashlib.sha256(data).hexdigest()
        name = relative.as_posix()
        digest.update(name.encode('utf-8') + b'\0' + source_hash.encode('ascii') + b'\n')
        entries.append({'path': name, 'sha256': source_hash})
    if not entries:
        raise ValueError('No LikeEdit source/build inputs were found.')
    return digest.hexdigest(), entries


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--root', type=Path, default=Path(__file__).resolve().parents[1])
    parser.add_argument('--json', type=Path)
    args = parser.parse_args()
    value, entries = fingerprint(args.root)
    if args.json:
        args.json.parent.mkdir(parents=True, exist_ok=True)
        args.json.write_text(json.dumps({'schemaVersion': 1, 'sourceFingerprint': value,
            'normalization': 'CRLF code/config text normalized to LF; encoding/comparison fixtures and assets use exact bytes', 'files': entries}, indent=2) + '\n', encoding='utf-8')
    print(value)


if __name__ == '__main__':
    main()
