#!/usr/bin/env python3
"""Aggregate compact, individually verified B5-03 shard summaries."""
from __future__ import annotations

import argparse
import datetime as dt
import hashlib
import json
import subprocess
import sys
from pathlib import Path
from typing import Any


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(block)
    return digest.hexdigest()


def git(root: Path, *args: str) -> str:
    return subprocess.check_output(["git", "-C", str(root), *args], text=True).strip()


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--candidate-root", type=Path, required=True)
    parser.add_argument("--freeze-root", type=Path, required=True)
    parser.add_argument("--summary-root", type=Path, required=True)
    parser.add_argument("--output-root", type=Path, required=True)
    parser.add_argument("--platform", choices=("macos-15", "windows-2025"), required=True)
    parser.add_argument("--source-run-id", required=True)
    args = parser.parse_args()

    candidate = args.candidate_root.resolve()
    frozen = args.freeze_root.resolve()
    summaries = args.summary_root.resolve()
    output = args.output_root.resolve()
    freeze = json.loads((frozen / "freeze.json").read_text(encoding="utf-8"))
    if git(candidate, "rev-parse", "HEAD") != freeze["head"]:
        raise ValueError("candidate HEAD differs from the source-run freeze")
    if git(candidate, "rev-parse", "HEAD^{tree}") != freeze["tree"]:
        raise ValueError("candidate tree differs from the source-run freeze")
    if git(candidate, "status", "--porcelain", "--untracked-files=all"):
        raise ValueError("candidate checkout is dirty")

    manifest_path = candidate / "docs/MVP/balance/m12-e5-9-b5-03-reviewed-seeds-2026-11-16.txt"
    tools_dir = candidate / "docs/MVP/balance/tools"
    sys.path.insert(0, str(tools_dir))
    import run_b5_03_determinism as runner  # noqa: E402
    import merge_b5_03_shards as merger  # noqa: E402

    if sha256(manifest_path) != freeze["manifest"]:
        raise ValueError("reviewed manifest differs from the source-run freeze")
    manifest_seeds = runner.load_manifest(manifest_path, freeze["manifest"])
    expected_names = {f"b5-03-verified-{args.platform}-{index}" for index in range(100)}
    found = {path.name for path in summaries.iterdir() if path.is_dir()}
    if found != expected_names:
        raise ValueError(f"verified summary artifact coverage differs; missing={sorted(expected_names-found)[:10]}, extra={sorted(found-expected_names)[:10]}")

    metadata_rows: list[dict[str, Any]] = []
    summary_rows: list[dict[str, Any]] = []
    common: dict[str, Any] | None = None
    index_entries: dict[int, dict[str, Any]] = {}
    artifact_records: list[dict[str, Any]] = []
    combined_commands: list[dict[str, Any]] = []
    combined_logs: list[dict[str, str]] = []
    for index in range(100):
        name = f"b5-03-verified-{args.platform}-{index}"
        summary_path = summaries / name / "summary.json"
        if not summary_path.is_file():
            raise FileNotFoundError(f"missing {name}/summary.json")
        summary = json.loads(summary_path.read_text(encoding="utf-8"))
        if (summary.get("schema") != "civsim.b5-03-validated-shard/v1"
                or summary.get("sourceRunId") != str(args.source_run_id)
                or summary.get("artifactName") != f"b5-03-{args.platform}-{index}"
                or summary.get("platform") != args.platform
                or summary.get("shardIndex") != index):
            raise ValueError(f"{name}: compact validation record has the wrong identity")
        metadata = summary.get("runMetadata")
        if not isinstance(metadata, dict):
            raise ValueError(f"{name}: original shard metadata is missing")
        shard = metadata.get("shard", {})
        if shard.get("index") != index or shard.get("count") != 100:
            raise ValueError(f"{name}: original shard index/count mismatch")
        wanted_host = "macOS-arm64" if args.platform == "macos-15" else "Windows-x64"
        if wanted_host not in metadata.get("runtime", {}).get("os", ""):
            raise ValueError(f"{name}: source artifact platform does not match")
        shard_common = summary.get("common")
        if common is None:
            common = shard_common
        elif shard_common != common:
            raise ValueError(f"{name}: source, runtime, protocol, pack, binary, or tool pins differ")
        expected_shard_seeds = runner.shard_seeds(manifest_seeds, index, 100)
        entries = summary.get("verifiedReplayEntries")
        if shard.get("seeds") != expected_shard_seeds or not isinstance(entries, list):
            raise ValueError(f"{name}: shard seed partition differs from the reviewed manifest")
        if [entry.get("seed") for entry in entries] != expected_shard_seeds:
            raise ValueError(f"{name}: validated replay entries differ from its seed subset")
        for entry in entries:
            seed = entry["seed"]
            if seed in index_entries:
                raise ValueError(f"duplicate replay seed {seed}")
            index_entries[seed] = entry
        if summary.get("replayIndexSha256") != metadata.get("artifacts", {}).get("replayIndexSha256"):
            raise ValueError(f"{name}: replay-index validation hash differs from source metadata")
        metadata_rows.append(metadata)
        summary_rows.append(summary)
        output_root = metadata.get("paths", {}).get("outputRoot")
        replay_info = metadata.get("artifacts", {})
        artifact_records.append({
            "index": index, "count": 100, "seedCount": len(expected_shard_seeds),
            "seeds": expected_shard_seeds, "root": output_root,
            "runMetadata": f"{output_root}/run_metadata.json",
            "runMetadataSha256": summary["metadataSha256"],
            "replayIndex": replay_info.get("replayIndex"),
            "replayIndexSha256": replay_info.get("replayIndexSha256"),
            "subsetManifest": shard.get("subsetManifest"),
            "sourceRunArtifact": summary["artifactName"],
            "validatedSummarySha256": sha256(summary_path),
        })
        for command in metadata.get("commands", []):
            combined_commands.append({**command, "shardIndex": index})
        combined_logs.extend(replay_info.get("rawLogs", []))

    ordered_seed_records = merger.canonical_seed_entries(metadata_rows, manifest_seeds, freeze["manifest"])
    if sorted(index_entries) != manifest_seeds or common is None:
        raise ValueError("validated replay coverage is not the exact frozen 1,000-seed manifest")
    if output.exists():
        raise FileExistsError(f"refusing to overwrite merged output {output}")
    output.mkdir(parents=True, exist_ok=False)
    index_path = output / "replay-index.json"
    merged_index = {
        "schema": runner.INDEX_SCHEMA,
        "packHash": freeze["pack"].lower(),
        "seeds": [index_entries[seed] for seed in manifest_seeds],
    }
    index_path.write_text(json.dumps(merged_index, indent=2, ensure_ascii=True) + "\n", encoding="utf-8")
    metadata_path = output / "run_metadata.json"
    metadata_out = {
        "schema": merger.MERGED_SCHEMA,
        "status": "complete",
        "mergedUtc": dt.datetime.now(dt.timezone.utc).isoformat(),
        "source": common["source"], "runtime": common["runtime"],
        "protocol": {**common["protocol"], "shardCount": 100,
                     "execution": "parallel contiguous manifest shards; validated one artifact at a time"},
        "manifest": common["manifest"], "pack": common["pack"],
        "binaries": common["binaries"], "inputHashes": common["inputHashes"],
        "testArtifacts": common["testArtifacts"],
        "merger": {"path": str(tools_dir / "merge_b5_03_shards.py"), "sha256": freeze["merger"]},
        "streamingMergeAdapter": {
            "path": str(Path(__file__).resolve()), "sha256": sha256(Path(__file__).resolve()),
            "sourceRunId": str(args.source_run_id), "sourceRunHead": freeze["head"],
            "validatedShardCount": 100,
        },
        "shards": artifact_records,
        "commands": combined_commands,
        "artifacts": {
            "replayIndex": str(index_path.resolve()),
            "replayIndexSha256": sha256(index_path), "rawLogs": combined_logs,
        },
        "seeds": ordered_seed_records,
    }
    metadata_path.write_text(json.dumps(metadata_out, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    print(f"Merged 100 {args.platform} shard summaries covering {len(manifest_seeds)}/1000 seeds.")
    print(f"Canonical replay index SHA-256: {sha256(index_path)}")
    print(f"Merged metadata SHA-256: {sha256(metadata_path)}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
