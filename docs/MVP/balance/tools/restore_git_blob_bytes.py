#!/usr/bin/env python3
"""Restore a checkout's tracked files to exact Git blob bytes before hash validation."""

from __future__ import annotations

import argparse
import os
import subprocess
from pathlib import Path


def git(root: Path, *args: str) -> bytes:
    return subprocess.check_output(["git", "-C", str(root), *args])


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("repository", type=Path)
    args = parser.parse_args()
    root = args.repository.resolve()
    tracked = git(root, "ls-files", "-z").split(b"\0")
    source_count = 0
    for raw in tracked:
        if not raw:
            continue
        rel = os.fsdecode(raw)
        blob = git(root, "cat-file", "blob", f"HEAD:{rel}")
        path = root / rel
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(blob)
        if rel.startswith(("content/", "src/", "game/")):
            source_count += 1
            if path.read_bytes() != blob:
                raise SystemExit(f"source bytes differ from frozen Git blob: {rel}")

    # Checkout filters may still report byte-restored files as modified. Mark
    # only paths proven byte-identical as assume-unchanged, matching the
    # Windows shard runner's normalization protocol.
    changed = git(root, "diff-files", "--name-only", "-z").split(b"\0")
    noise: list[str] = []
    for raw in changed:
        if not raw:
            continue
        rel = os.fsdecode(raw)
        blob = git(root, "cat-file", "blob", f"HEAD:{rel}")
        if (root / rel).read_bytes() != blob:
            raise SystemExit(f"working-tree bytes differ from pinned Git blob: {rel}")
        noise.append(rel)
    for offset in range(0, len(noise), 100):
        subprocess.run(["git", "-C", str(root), "update-index", "--assume-unchanged", "--", *noise[offset:offset + 100]], check=True)
    untracked = git(root, "ls-files", "--others", "--exclude-standard", "-z")
    if untracked.strip(b"\0"):
        raise SystemExit("unexpected untracked files remain in frozen candidate checkout")
    status = subprocess.check_output(["git", "-C", str(root), "status", "--porcelain", "--untracked-files=all"], text=True)
    if status:
        raise SystemExit("candidate checkout is still dirty after byte restoration:\n" + status)
    print(f"Restored and verified {source_count} source files from frozen Git blobs.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
