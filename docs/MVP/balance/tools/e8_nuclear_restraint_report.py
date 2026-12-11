#!/usr/bin/env python3
"""Report the E8 four-AI first-use rate from streamed A5_FFA_MATCH records.

The report applies M-T11's existing limit of at most one first-use match per
ten completed FFA matches. It needs ten complete four-seat records before it
reports PASS or FAIL. The streamed summary can measure first use, but it does
not identify a defender's exact second-strike capability at the strike tick;
that clause remains unassessed here and requires the seeded rule fixtures.
"""
from __future__ import annotations

import argparse
import re
from dataclasses import dataclass
from pathlib import Path


FIELD = re.compile(r"(?:^|\s)([A-Za-z][A-Za-z0-9]*)=(\[[^\]]*\]|[^\s]+)")
SEAT_USE = re.compile(r".+/c(?P<civ>\d+):(?P<count>\d+)")


@dataclass(frozen=True)
class Match:
    seed: int
    rotation: int
    first_use_by_civ: dict[int, int]
    first_use_details: str | None
    line_number: int


def _parse_fields(line: str) -> dict[str, str]:
    return {key: value[1:-1] if value.startswith("[") and value.endswith("]") else value
            for key, value in FIELD.findall(line)}


def _parse_detail_events(value: str, path: Path, line_number: int) -> list[dict[str, str]]:
    if value == "none":
        return []
    events: list[dict[str, str]] = []
    for raw_event in value.split(";"):
        event: dict[str, str] = {}
        for part in raw_event.split(","):
            key, separator, field_value = part.partition("=")
            if not separator or not key or not field_value:
                raise ValueError(f"{path}:{line_number}: malformed nuclear first-use detail {raw_event!r}")
            event[key] = field_value
        required = {"attacker", "target", "tick", "actualDEF14AtLaunch", "attackerFacingElimination"}
        missing = required.difference(event)
        if missing:
            raise ValueError(f"{path}:{line_number}: nuclear first-use detail is missing {', '.join(sorted(missing))}")
        events.append(event)
    return events


def read_matches(paths: list[Path]) -> list[Match]:
    matches: list[Match] = []
    seen: set[tuple[int, int]] = set()
    for path in paths:
        with path.open(encoding="utf-8") as source:
            for line_number, line in enumerate(source, start=1):
                if not line.startswith("A5_FFA_MATCH "):
                    continue
                fields = _parse_fields(line)
                required = {"seed", "rotation", "nuclearFirstUseStrikes"}
                missing = required.difference(fields)
                if missing:
                    raise ValueError(f"{path}:{line_number}: A5_FFA_MATCH is missing {', '.join(sorted(missing))}")
                try:
                    seed = int(fields["seed"])
                    rotation = int(fields["rotation"])
                except ValueError as error:
                    raise ValueError(f"{path}:{line_number}: invalid seed or rotation") from error
                key = seed, rotation
                if key in seen:
                    raise ValueError(f"{path}:{line_number}: duplicate completed match seed={seed} rotation={rotation}")
                seen.add(key)

                counts: dict[int, int] = {}
                for entry in fields["nuclearFirstUseStrikes"].split(";"):
                    match = SEAT_USE.fullmatch(entry)
                    if match is None:
                        raise ValueError(f"{path}:{line_number}: malformed first-use seat entry {entry!r}")
                    civ, count = int(match.group("civ")), int(match.group("count"))
                    if civ in counts or count < 0:
                        raise ValueError(f"{path}:{line_number}: duplicate civilization or negative first-use count")
                    counts[civ] = count
                if len(counts) != 4 or set(counts) != {0, 1, 2, 3}:
                    raise ValueError(f"{path}:{line_number}: expected exactly four FFA seats c0 through c3")

                details = fields.get("nuclearFirstUseDetails")
                if details is not None:
                    events = _parse_detail_events(details, path, line_number)
                    if sum(counts.values()) != len(events):
                        raise ValueError(f"{path}:{line_number}: first-use strike counts do not match detail events")
                matches.append(Match(seed, rotation, counts, details, line_number))
    return matches


def report(matches: list[Match]) -> int:
    if not matches:
        print("M-T11 first-use restraint: NO DATA (no completed A5_FFA_MATCH records)")
        return 2

    first_use_matches = sum(any(count > 0 for count in match.first_use_by_civ.values()) for match in matches)
    total_strikes = sum(sum(match.first_use_by_civ.values()) for match in matches)
    allowed = len(matches) // 10
    detail_matches = sum(match.first_use_details is not None for match in matches)
    detail_events: list[dict[str, str]] = []
    for match in matches:
        if match.first_use_details is not None:
            detail_events.extend(_parse_detail_events(match.first_use_details, Path("<input>"), match.line_number))

    print(f"M-T11 first-use restraint: {first_use_matches}/{len(matches)} matches "
          f"({total_strikes} first-use strikes); existing limit allows at most floor(n/10)={allowed} matches")
    if len(matches) < 10:
        print(f"  status=NEEDS_MORE_DATA minimumMatches=10 completedMatches={len(matches)}")
    elif first_use_matches <= allowed:
        print(f"  status=PASS completedMatches={len(matches)} firstUseMatches={first_use_matches} allowed={allowed}")
    else:
        print(f"  status=FAIL completedMatches={len(matches)} firstUseMatches={first_use_matches} allowed={allowed}")

    print(f"  detailCoverage={detail_matches}/{len(matches)} matches")
    if detail_events:
        by_def14 = {value: sum(event["actualDEF14AtLaunch"] == value for event in detail_events)
                    for value in ("true", "false", "unknown")}
        by_elimination = {value: sum(event["attackerFacingElimination"] == value for event in detail_events)
                         for value in ("true", "false", "unknown")}
        print("  firstUseEventContext="
              f"actualDEF14AtLaunch(true/false/unknown)={by_def14['true']}/{by_def14['false']}/{by_def14['unknown']} "
              f"attackerFacingElimination(true/false/unknown)="
              f"{by_elimination['true']}/{by_elimination['false']}/{by_elimination['unknown']}")
    print("  secondStrikeHolderRule=UNASSESSED (rows do not record target warheads and legal response capability at launch)")
    return 0 if len(matches) >= 10 and first_use_matches <= allowed else 1


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("files", nargs="+", type=Path, help="streamed --ffa-output text files")
    args = parser.parse_args()
    try:
        matches = read_matches(args.files)
    except (OSError, ValueError) as error:
        parser.error(str(error))
    return report(matches)


if __name__ == "__main__":
    raise SystemExit(main())
