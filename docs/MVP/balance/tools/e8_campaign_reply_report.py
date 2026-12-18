#!/usr/bin/env python3
"""Check the M-T9 nuclear reply value fields in Warlord campaign trace rows.

Run with a `--warlord-campaign-opportunity-trace` output. The report checks
that the logged counterfactual EV difference matches the reported reply-cost
multiplier in Q32.32 arithmetic. It accepts indented harness-console rows, but
does not fit campaign outcomes or claim that the belief model predicts real
retaliation accurately.
"""
from __future__ import annotations

import argparse
import re
from collections import Counter
from pathlib import Path


Q32 = 1 << 32
INTEGER = re.compile(r"(?:^|\s)([A-Za-z][A-Za-z0-9]*)=(-?\d+)(?=\s|$)")
TOKEN = re.compile(r"(?:^|\s)([A-Za-z][A-Za-z0-9]*)=([^\s]*)")
REQUIRED_RAW = {
    "EVRaw", "EVWithoutReplyRaw", "replyValueDeltaRaw",
    "replyValueMultiplierRaw", "nuclearReplyCostRaw",
}


def read_rows(paths: list[Path]) -> list[dict[str, str]]:
    rows: list[dict[str, str]] = []
    for path in paths:
        with path.open(encoding="utf-8") as source:
            for line_number, line in enumerate(source, start=1):
                line = line.lstrip()
                if not line.startswith("A3 campaign-candidate "):
                    continue
                fields = {key: value for key, value in TOKEN.findall(line)}
                missing = REQUIRED_RAW.difference(fields)
                if missing:
                    raise ValueError(f"{path}:{line_number}: source trace lacks required fields: {', '.join(sorted(missing))}")
                fields.update({key: value for key, value in INTEGER.findall(line)})
                fields["_source"] = f"{path}:{line_number}"
                rows.append(fields)
    return rows


def check(rows: list[dict[str, str]]) -> int:
    if not rows:
        print("M-T9 campaign reply-value check: NO DATA (no A3 campaign-candidate rows)")
        return 2

    issues: list[str] = []
    reply_sources: Counter[str] = Counter()
    nonzero = 0
    nonzero_selected = 0
    for row in rows:
        try:
            ev = int(row["EVRaw"])
            without = int(row["EVWithoutReplyRaw"])
            delta = int(row["replyValueDeltaRaw"])
            multiplier = int(row["replyValueMultiplierRaw"])
            cost = int(row["nuclearReplyCostRaw"])
        except ValueError as error:
            issues.append(f"{row['_source']}: non-integer Q32.32 field ({error})")
            continue

        if without - ev != delta:
            issues.append(f"{row['_source']}: EVWithoutReplyRaw - EVRaw != replyValueDeltaRaw")
        expected = (cost * multiplier) // Q32 if cost * multiplier >= 0 else -((-cost * multiplier) // Q32)
        if abs(delta - expected) > 1:
            issues.append(f"{row['_source']}: reply value delta differs from reply cost × multiplier by more than 1 raw unit")
        source = row.get("replySource") or "none"
        reply_sources[source] += 1
        if cost > 0:
            nonzero += 1
            if row.get("selected") == "True" or row.get("selected") == "true":
                nonzero_selected += 1

    print(f"M-T9 campaign reply-value check: rows={len(rows)} withReplyCost={nonzero} selectedWithReplyCost={nonzero_selected}")
    print("  replySources=" + ", ".join(f"{name}:{count}" for name, count in sorted(reply_sources.items())))
    if issues:
        print(f"  status=FAIL invariantErrors={len(issues)}")
        for issue in issues[:10]:
            print(f"  {issue}")
        if len(issues) > 10:
            print(f"  … {len(issues) - 10} additional errors")
        return 1
    print("  status=PASS logged EV counterfactual and reply-cost multiplication agree")
    print("  outcomeFit=UNASSESSED (this diagnostic checks valuation arithmetic, not observed retaliation outcomes)")
    return 0


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("files", nargs="+", type=Path, help="campaign opportunity trace text files")
    args = parser.parse_args()
    try:
        rows = read_rows(args.files)
    except (OSError, ValueError) as error:
        parser.error(str(error))
    return check(rows)


if __name__ == "__main__":
    raise SystemExit(main())
