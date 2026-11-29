#!/usr/bin/env python3
"""Compare streaming-merged B5-03 Mac and Windows indexes against the frozen manifest."""
from __future__ import annotations

import argparse
import hashlib
import json
import sys
from pathlib import Path


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--candidate-root", type=Path, required=True)
    parser.add_argument("--freeze-root", type=Path, required=True)
    parser.add_argument("--mac-index", type=Path, required=True)
    parser.add_argument("--windows-index", type=Path, required=True)
    args = parser.parse_args()

    candidate = args.candidate_root.resolve()
    frozen = args.freeze_root.resolve()
    freeze = json.loads((frozen / "freeze.json").read_text(encoding="utf-8"))
    tools = candidate / "docs/MVP/balance/tools"
    sys.path.insert(0, str(tools))
    import compare_replay_indexes as comparator  # noqa: E402
    import run_b5_03_determinism as runner  # noqa: E402

    manifest = candidate / "docs/MVP/balance/m12-e5-9-b5-03-reviewed-seeds-2026-11-16.txt"
    actual_manifest = hashlib.sha256(manifest.read_bytes()).hexdigest()
    if actual_manifest != freeze["manifest"]:
        raise ValueError("reviewed manifest hash differs from frozen B5-03 input")
    expected_seeds = runner.load_manifest(manifest, freeze["manifest"])
    left, right = comparator.load_index(args.mac_index), comparator.load_index(args.windows_index)
    mismatches = comparator.compare(left, right, expected_seeds)
    if mismatches:
        print(f"replay indexes differ ({len(mismatches)} mismatch(es))")
        for item in mismatches:
            print(f"- {item}")
        return 1
    print("replay indexes match: all 1,000 seeds and every tick checksum agree")
    print(f"macOS index SHA-256: {hashlib.sha256(args.mac_index.read_bytes()).hexdigest()}")
    print(f"Windows index SHA-256: {hashlib.sha256(args.windows_index.read_bytes()).hexdigest()}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
