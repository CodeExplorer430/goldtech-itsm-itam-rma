#!/usr/bin/env python3
"""Canonical hashes that bind an AI qualification record to the running configuration.

Pure standard library. The C# twin is src/Goldtech.Api/Ai/QualificationBinding.cs and both must produce the same digests
for the shared test vector (tests/ai/test_qualification.py, tests/Goldtech.Api.Tests/AiQualificationBindingTests.cs).

Canonical JSON: UTF-8, object keys sorted by code point (the keys are ASCII), no whitespace, no trailing newline,
integers as integers, null as null, non-ASCII characters not escaped. Floats are refused.

  prompt_sha256  = SHA-256 of the UTF-8 bytes of the exact system prompt text sent for the edit policy.
  options_sha256 = SHA-256 of canonical JSON of {provider, model, temperature, token_parameter, max_completion_tokens,
                   reasoning_effort (null when not sent), reasoning_format (null when not sent), response_format (as sent),
                   edit_policy, safety_policy_version}.
  binding_sha256 = SHA-256 of canonical JSON of every record field except schema, status, _comment and binding_sha256.

Usage:
  qualification_binding.py hash INPUT.json    INPUT may hold "prompt" (string), "options" (object), "record" (object)
  qualification_binding.py verify RECORD.json exit 0 only if binding_sha256 equals the recomputed hash
"""
import hashlib
import json
import sys

EXCLUDED = ('schema', 'status', '_comment', 'binding_sha256')


def unique_object(pairs):
    keys = [k for k, _ in pairs]
    if len(keys) != len(set(keys)):
        raise ValueError('Duplicate JSON key')
    return dict(pairs)


def canonical(value):
    def refuse_floats(node):
        if isinstance(node, float):
            raise ValueError('Floats are not part of the canonical form')
        for child in (node.values() if isinstance(node, dict) else node if isinstance(node, list) else ()):
            refuse_floats(child)
    refuse_floats(value)
    return json.dumps(value, sort_keys=True, separators=(',', ':'), ensure_ascii=False)


def sha256_hex(data):
    return hashlib.sha256(data).hexdigest()


def prompt_sha256(prompt):
    return sha256_hex(prompt.encode('utf-8'))


def options_sha256(options):
    return sha256_hex(canonical(options).encode('utf-8'))


def binding_sha256(record):
    return sha256_hex(canonical({k: v for k, v in record.items() if k not in EXCLUDED}).encode('utf-8'))


def _load(path):
    with open(path, 'rb') as handle:
        return json.loads(handle.read().decode('utf-8'), object_pairs_hook=unique_object)


def main(argv):
    if len(argv) != 3 or argv[1] not in ('hash', 'verify'):
        print(__doc__, file=sys.stderr)
        return 2
    try:
        data = _load(argv[2])
        if argv[1] == 'verify':
            return 0 if data.get('binding_sha256') == binding_sha256(data) else 1
        out = {}
        if 'prompt' in data:
            out['prompt_sha256'] = prompt_sha256(data['prompt'])
        if 'options' in data:
            out['options_sha256'] = options_sha256(data['options'])
        if 'record' in data:
            out['binding_sha256'] = binding_sha256(data['record'])
        print(json.dumps(out, indent=2))
        return 0
    except (OSError, ValueError, AttributeError, TypeError) as error:
        print(f'qualification_binding: {type(error).__name__}', file=sys.stderr)
        return 2


if __name__ == '__main__':
    sys.exit(main(sys.argv))
