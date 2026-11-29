#!/usr/bin/env python3
"""Validate one transferred B5-03 shard and emit a compact merge record.

This keeps each large shard artifact on one short-lived runner. It uses the
frozen B5-03 runner and merger validation functions, rebasing the shard's
recorded absolute paths to the downloaded artifact root before validation.
"""
from __future__ import annotations

import argparse
import copy
import hashlib
import json
import subprocess
import sys
from pathlib import Path
from types import SimpleNamespace
from typing import Any


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(block)
    return digest.hexdigest()


def git(root: Path, *args: str) -> str:
    return subprocess.check_output(["git", "-C", str(root), *args], text=True).strip()


def verify_freeze(candidate: Path, frozen: Path, freeze: dict[str, str]) -> None:
    expected = {
        "head": git(candidate, "rev-parse", "HEAD"),
        "tree": git(candidate, "rev-parse", "HEAD^{tree}"),
    }
    if expected["head"] != freeze["head"] or expected["tree"] != freeze["tree"]:
        raise ValueError("candidate checkout does not match the B5-03 frozen HEAD/tree")
    if git(candidate, "status", "--porcelain", "--untracked-files=all"):
        raise ValueError("candidate checkout is dirty")

    provenance_path = frozen / "verified-source.json"
    script = candidate / "docs/MVP/balance/tools/hash_e5_workspace.py"
    result = subprocess.run([sys.executable, str(script)], cwd=candidate, check=True,
                            capture_output=True, text=True)
    provenance = json.loads(result.stdout)
    if provenance.get("aggregate_sha256") != freeze["aggregate"]:
        raise ValueError("candidate source/content aggregate differs from the frozen B5-03 input")
    provenance_path.write_text(json.dumps(provenance, sort_keys=True) + "\n", encoding="utf-8")

    manifest = candidate / "docs/MVP/balance/m12-e5-9-b5-03-reviewed-seeds-2026-11-16.txt"
    if sha256(manifest) != freeze["manifest"]:
        raise ValueError("reviewed B5-03 manifest hash differs from freeze")
    frozen_files = {
        "pack": frozen / "numeric-e5.pack",
        "harness": frozen / "harness/CivSim.Harness.dll",
        "sim": frozen / "harness/CivSim.Sim.dll",
        "tests": frozen / "CivSim.Tests.dll",
    }
    for key, path in frozen_files.items():
        if sha256(path) != freeze[key]:
            raise ValueError(f"frozen {key} hash mismatch")
    tools = {
        "runner": candidate / "docs/MVP/balance/tools/run_b5_03_determinism.py",
        "merger": candidate / "docs/MVP/balance/tools/merge_b5_03_shards.py",
        "test_source": candidate / "docs/MVP/balance/tools/test_run_b5_03_determinism.py",
    }
    for key, path in tools.items():
        if sha256(path) != freeze[key]:
            raise ValueError(f"frozen {key} hash mismatch")


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--candidate-root", type=Path, required=True)
    parser.add_argument("--freeze-root", type=Path, required=True)
    parser.add_argument("--shard-root", type=Path, required=True)
    parser.add_argument("--summary-out", type=Path, required=True)
    parser.add_argument("--source-run-id", required=True)
    parser.add_argument("--platform", choices=("macos-15", "windows-2025"), required=True)
    parser.add_argument("--shard-index", type=int, required=True)
    parser.add_argument("--artifact-name", required=True)
    args = parser.parse_args()

    candidate = args.candidate_root.resolve()
    frozen = args.freeze_root.resolve()
    root = args.shard_root.resolve()
    freeze = json.loads((frozen / "freeze.json").read_text(encoding="utf-8"))
    verify_freeze(candidate, frozen, freeze)

    tools_dir = candidate / "docs/MVP/balance/tools"
    sys.path.insert(0, str(tools_dir))
    import run_b5_03_determinism as runner  # noqa: E402
    import merge_b5_03_shards as merger  # noqa: E402

    metadata_path = root / "run_metadata.json"
    original_bytes = metadata_path.read_bytes()
    original: dict[str, Any] = json.loads(original_bytes)
    metadata = copy.deepcopy(original)
    shard = metadata.get("shard", {})
    if shard.get("index") != args.shard_index or shard.get("count") != 100:
        raise ValueError("downloaded shard identity does not match the dispatched matrix row")
    expected_host = "macOS-arm64" if args.platform == "macos-15" else "Windows-x64"
    if expected_host not in metadata.get("runtime", {}).get("os", ""):
        raise ValueError("downloaded artifact platform does not match its runtime metadata")

    # The pinned merger expects test inputs in the current frozen checkout and
    # absolute run paths to resolve beneath the transferred artifact root.
    metadata["testArtifacts"]["assembly"]["path"] = str(frozen / "CivSim.Tests.dll")
    metadata["testArtifacts"]["runner"]["path"] = str(tools_dir / "run_b5_03_determinism.py")
    for source in metadata["testArtifacts"].get("sources", []):
        source["path"] = str(tools_dir / "test_run_b5_03_determinism.py")
    recorded_output = metadata.get("paths", {}).get("outputRoot")
    if not recorded_output:
        # The original B5-03 runner did not include paths.outputRoot in its
        # metadata. replayIndex is an absolute path inside the same output
        # directory and is present in every completed shard.
        replay_index = metadata.get("artifacts", {}).get("replayIndex")
        if not isinstance(replay_index, str) or not replay_index:
            raise ValueError("shard metadata has neither paths.outputRoot nor artifacts.replayIndex")
        recorded_output = str(Path(replay_index).parent)
    recorded_root = Path(recorded_output)
    if not recorded_root.is_absolute():
        raise ValueError("shard metadata has no absolute recorded output root")

    # parse_continuation resolves snapshot paths under the downloaded shard
    # root, while the frozen metadata records the original runner's path. Keep
    # the actual file/hash verification, then express parsed paths under the
    # recorded root so the frozen merger's full metadata comparison remains
    # portable across artifact relocation.
    parse_continuation = runner.parse_continuation

    def parse_relocated_continuation(path: Path, continuation_root: Path, seed: int, ticks: int) -> dict[str, Any]:
        parsed = parse_continuation(path, continuation_root, seed, ticks)
        for snapshot in parsed["snapshots"]:
            local_path = Path(snapshot["path"])
            relative = local_path.relative_to(root.resolve())
            snapshot["path"] = str(recorded_root / relative)
        return parsed

    runner.parse_continuation = parse_relocated_continuation

    def within(path: Path, artifact_root: Path, label: str, recorded: str | None = None) -> Path:
        artifact_root = artifact_root.resolve()
        source_root = Path(recorded) if recorded else recorded_root
        candidate_path = Path(path)
        try:
            relative = candidate_path.relative_to(source_root) if candidate_path.is_absolute() else candidate_path
        except ValueError as exc:
            raise ValueError(f"{label} is outside its recorded shard output root: {path}") from exc
        resolved = (artifact_root / relative).resolve()
        if not resolved.is_relative_to(artifact_root):
            raise ValueError(f"{label} escapes its downloaded shard root")
        return resolved

    def validate_raw_logs(artifact_root: Path, md: dict[str, Any]) -> None:
        logs = md.get("artifacts", {}).get("rawLogs")
        seeds = md.get("shard", {}).get("seeds", [])
        expected_count = 2 * len(seeds) + 4
        if not isinstance(logs, list) or len(logs) != expected_count:
            raise ValueError(f"shard {md.get('shard', {}).get('index')}: raw-log coverage is incomplete")
        seen: set[Path] = set()
        for item in logs:
            if not isinstance(item, dict) or not isinstance(item.get("path"), str):
                raise ValueError("malformed raw-log metadata")
            path = within(Path(item["path"]), artifact_root, "raw log")
            if path in seen or not path.is_file():
                raise ValueError(f"duplicate or missing raw log: {path}")
            seen.add(path)
            merger._sha(path, item.get("sha256", ""), "raw log")

    # The frozen merger snapshot references _within but omits its definition.
    # Supply the path-rebasing adapter without modifying that pinned file.
    merger._within = within
    merger._validate_raw_logs = validate_raw_logs
    validation_args = SimpleNamespace(
        expected_source_head=freeze["head"], expected_source_tree=freeze["tree"],
        expected_source_aggregate=freeze["aggregate"], expected_pack_sha256=freeze["pack"],
        expected_harness_sha256=freeze["harness"], expected_sim_sha256=freeze["sim"],
        expected_manifest_sha256=freeze["manifest"],
        expected_test_assembly_sha256=freeze["tests"], expected_runner_sha256=freeze["runner"],
        expected_test_source_sha256=[freeze["test_source"]],
    )
    common = merger._check_common_inputs(metadata, validation_args, root)
    checked = merger._validate_shard_artifacts(root, metadata, freeze["pack"])
    expected_seeds = shard.get("seeds", [])
    if list(checked) != expected_seeds:
        raise ValueError("validated replay-index rows do not match the shard seed order")

    summary = {
        "schema": "civsim.b5-03-validated-shard/v1",
        "sourceRunId": str(args.source_run_id),
        "artifactName": args.artifact_name,
        "platform": args.platform,
        "shardIndex": args.shard_index,
        "metadataSha256": hashlib.sha256(original_bytes).hexdigest(),
        "replayIndexSha256": metadata["artifacts"]["replayIndexSha256"],
        "common": common,
        "runMetadata": original,
        "verifiedReplayEntries": [checked[seed] for seed in expected_seeds],
    }
    args.summary_out.parent.mkdir(parents=True, exist_ok=True)
    args.summary_out.write_text(json.dumps(summary, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    print(f"validated {args.platform} shard {args.shard_index}: {len(expected_seeds)} replay/checkpoint records")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
