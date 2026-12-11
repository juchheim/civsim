#!/usr/bin/env python3
"""Report streamed E8 first-use frequency and second-strike holder compliance.

The report applies M-T11's existing limit of at most one first-use match per
ten completed four-seat FFA matches. First-use details also record actual
target DEF-14, exact target warhead stock, and whether a legal bomber or rocket
route was ready at launch. A second-strike holder requires actual DEF-14, at
least one full warhead (Q32.32 raw >= 4294967296), and a legal delivery route
to the attacker. Missing capability facts remain unassessed. This report does
not assess all strike consequences or replay coverage; full M-T11 acceptance
remains open.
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
        required = {"attacker", "target", "tick"}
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
                events: list[dict[str, str]] = []
                if details is not None:
                    events = _parse_detail_events(details, path, line_number)
                    if sum(counts.values()) != len(events):
                        raise ValueError(f"{path}:{line_number}: first-use strike counts do not match detail events")
                    for event in events:
                        event.setdefault("actualDEF14AtLaunch", "unknown")
                        event.setdefault("attackerFacingElimination", "unknown")
                        event.setdefault("targetWarheadsRawAtLaunch", "unknown")
                        event.setdefault("targetBomberResponseReady", "unknown")
                        event.setdefault("targetRocketResponseReady", "unknown")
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
    missing_strike_details = 0
    for match in matches:
        if match.first_use_details is not None:
            detail_events.extend(_parse_detail_events(match.first_use_details, Path("<input>"), match.line_number))
        elif sum(match.first_use_by_civ.values()) > 0:
            missing_strike_details += sum(match.first_use_by_civ.values())

    print(f"M-T11 first-use restraint: {first_use_matches}/{len(matches)} matches "
          f"({total_strikes} first-use strikes); existing limit allows at most floor(n/10)={allowed} matches")
    if len(matches) < 10:
        print(f"  status=NEEDS_MORE_DATA minimumMatches=10 completedMatches={len(matches)}")
        frequency_status = "NEEDS_MORE_DATA"
    elif first_use_matches <= allowed:
        print(f"  status=PASS completedMatches={len(matches)} firstUseMatches={first_use_matches} allowed={allowed}")
        frequency_status = "PASS"
    else:
        print(f"  status=FAIL completedMatches={len(matches)} firstUseMatches={first_use_matches} allowed={allowed}")
        frequency_status = "FAIL"

    print(f"  detailCoverage={detail_matches}/{len(matches)} matches")
    holder_events = 0
    holder_exceptions = 0
    holder_compliant = 0
    holder_fact_unknown = 0
    holder_elimination_unknown = 0
    route_ready = 0
    route_unavailable = 0
    route_unknown = 0
    warhead_positive = 0
    warhead_zero = 0
    warhead_unknown = 0
    warhead_full_stock = 0
    armed_without_route = 0
    if detail_events:
        by_def14 = {value: sum(event["actualDEF14AtLaunch"] == value for event in detail_events)
                    for value in ("true", "false", "unknown")}
        by_elimination = {value: sum(event["attackerFacingElimination"] == value for event in detail_events)
                         for value in ("true", "false", "unknown")}
        print("  firstUseEventContext="
              f"actualDEF14AtLaunch(true/false/unknown)={by_def14['true']}/{by_def14['false']}/{by_def14['unknown']} "
              f"attackerFacingElimination(true/false/unknown)="
              f"{by_elimination['true']}/{by_elimination['false']}/{by_elimination['unknown']}")
        for event in detail_events:
            warheads = event["targetWarheadsRawAtLaunch"]
            bomber = event["targetBomberResponseReady"]
            rocket = event["targetRocketResponseReady"]
            def14 = event["actualDEF14AtLaunch"]
            try:
                has_warhead = None if warheads == "unknown" else int(warheads) > 0
            except ValueError:
                has_warhead = None
            if bomber == "true" or rocket == "true":
                route_ready += 1
            elif bomber == "false" and rocket == "false":
                route_unavailable += 1
            else:
                route_unknown += 1
            if has_warhead is True:
                warhead_positive += 1
                if int(warheads) >= (1 << 32):
                    warhead_full_stock += 1
            elif has_warhead is False:
                warhead_zero += 1
            else:
                warhead_unknown += 1
            launchable_warhead = _has_launch_warhead(warheads)
            response_route = _has_response_route(bomber, rocket)
            if def14 == "false" or launchable_warhead is False:
                continue
            if def14 != "true" or launchable_warhead is None:
                if response_route is not False:
                    holder_fact_unknown += 1
                continue
            if response_route is False:
                armed_without_route += 1
                continue
            if response_route is None:
                holder_fact_unknown += 1
                continue
            holder_events += 1
            if event["attackerFacingElimination"] == "true":
                holder_exceptions += 1
            elif event["attackerFacingElimination"] == "false":
                holder_compliant += 1
            else:
                holder_elimination_unknown += 1
        print("  secondStrikeHolderFirstUse="
              f"{holder_events} DEF-14+warhead+route events; elimination exceptions={holder_exceptions}; "
              f"assessed compliant={holder_compliant}; unresolved={holder_elimination_unknown}")
        print(f"  armedWithoutLegalResponseRoute={armed_without_route}")
        print("  targetNuclearResponseDeliveryAtFirstUse="
              f"ready={route_ready}, unavailable={route_unavailable}, unknown={route_unknown}")
        print("  targetWarheadsAtFirstUse="
              f"positive={warhead_positive}, atLeastOneFullWarhead={warhead_full_stock}, "
              f"zero={warhead_zero}, unknown={warhead_unknown}")
    else:
        print("  secondStrikeHolderFirstUse=unknown (no first-use event context)")
    holder_violations = sum(
        event["actualDEF14AtLaunch"] == "true" and
        event["attackerFacingElimination"] == "false" and
        _has_launch_warhead(event["targetWarheadsRawAtLaunch"]) is True and
        _has_response_route(event["targetBomberResponseReady"], event["targetRocketResponseReady"]) is True
        for event in detail_events
    )
    holder_unknown = holder_fact_unknown + holder_elimination_unknown + missing_strike_details
    if holder_violations > 0:
        holder_status = "FAIL"
    elif holder_unknown > 0:
        holder_status = "NEEDS_DATA"
    else:
        holder_status = "PASS"
    print(f"  secondStrikeHolderStatus={holder_status} violations={holder_violations} "
          f"unknown={holder_unknown} missingStrikeDetails={missing_strike_details}")
    overall = "PASS" if frequency_status == "PASS" and holder_status == "PASS" else (
        "FAIL" if frequency_status == "FAIL" or holder_status == "FAIL" else "NEEDS_DATA")
    print(f"  streamRestraintStatus={overall}")
    return 0 if overall == "PASS" else 1


def _has_launch_warhead(value: str) -> bool | None:
    """Whether stock contains a full launchable warhead, using Fix64 Q32.32 raw units."""
    if value == "unknown":
        return None
    try:
        raw = int(value)
    except ValueError:
        return None
    if raw < 0:
        return None
    return raw >= (1 << 32)


def _has_response_route(bomber: str, rocket: str) -> bool | None:
    """Whether either delivery route can legally reach the attacker at launch."""
    if bomber == "true" or rocket == "true":
        return True
    if bomber == "false" and rocket == "false":
        return False
    return None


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
