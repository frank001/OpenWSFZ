"""AP-PLAYBACK checks and read-outs (spec sections 4.1, 4.4, 5). Counts only on stdout and in the JSON (NFR-021 / HK-037):
message text is read inside parse_log() and never leaves it except as an in-memory key used for set comparison.

    python ap_check.py pilot --run-dir <dir> --a <ALL.TXT of A> --b <ALL.TXT of B> --d <ALL.TXT of the daemon> --live <live WSJT-X ALL.TXT of the night> [--out <json>]

A line: `yymmdd_hhmmss dial Rx FT8 snr dt df message...`. The message may end in a WSJT-X AP mark (a1..a7) or `?`; the mark is stripped for comparison
and counted separately (section 4.4).
"""
from __future__ import annotations

import argparse
import collections
import json
import os
import re
import sys

AP_TOKEN = re.compile(r"^a[1-7]$")


def parse_log(path: str) -> list:
    """[(stamp, freq_hz_int, text_without_marks, mark)], mark in {'', 'a1'..'a7', '?'}. Text stays inside this list."""
    out = []
    if not os.path.isfile(path):
        return out
    with open(path, "r", encoding="utf-8", errors="replace") as fh:
        for line in fh:
            t = line.split()
            if len(t) < 8 or t[2] != "Rx":
                continue
            msg = t[7:]
            mark = ""
            if msg and (AP_TOKEN.match(msg[-1]) or msg[-1] == "?"):
                mark = msg[-1]
                msg = msg[:-1]
            try:
                freq = int(t[6])
            except ValueError:
                freq = -1
            out.append((t[0], freq, " ".join(msg), mark))
    return out


def load_playlog(run_dir: str) -> tuple:
    warm, plays = [], []
    with open(os.path.join(run_dir, "ap_playlog.jsonl"), encoding="utf8") as fh:
        for ln in fh:
            r = json.loads(ln)
            if r["kind"] == "warmup":
                warm.append(r)
            elif r["kind"] == "play":
                plays.append(r)
    return warm, plays


def by_original(rows: list, slot_to_orig: dict) -> collections.Counter:
    """Multiset of (original stamp, text) for the lines whose stamp is a played slot."""
    c: collections.Counter = collections.Counter()
    for stamp, _f, text, _m in rows:
        o = slot_to_orig.get(stamp)
        if o is not None:
            c[(o, text)] += 1
    return c


def marks(rows: list, stamps: set) -> dict:
    c = collections.Counter(m or "none" for s, _f, _t, m in rows if s in stamps)
    return dict(sorted(c.items()))


def pilot(a) -> dict:
    warm, plays = load_playlog(a.run_dir)
    ws = {w["slot_stamp"] for w in warm}
    slot_to_orig = {p["slot_stamp"]: p["wav"] for p in plays}
    played = set(slot_to_orig)
    A, B, D = parse_log(a.a), parse_log(a.b), parse_log(a.d)
    live = parse_log(a.live)
    res: dict = {"plays": len(plays), "warmup_attempts": len(warm)}
    # V1: each listener has >= 1 line stamped with a warm-up slot
    res["V1"] = {k: sum(1 for r in rows if r[0] in ws) for k, rows in (("A", A), ("B", B), ("daemon", D))}
    res["V1"]["pass"] = all(v >= 1 for v in res["V1"].values())
    # V2: plays and slips from the play log; stray lines (stamped in a slot that played nothing, other than warm-up) per listener
    offs = [p["offset_s"] for p in plays]
    first_s, last_s = min(played), max(played)
    res["V2"] = {"plays": len(plays), "slips_final": plays[-1]["slips_so_far"] if plays else None, "max_abs_offset_s": max((abs(x) for x in offs), default=None),
                 "stray_lines": {k: sum(1 for r in rows if first_s <= r[0] <= last_s and r[0] not in played) for k, rows in (("A", A), ("B", B), ("daemon", D))}}
    res["V2"]["pass"] = res["V2"]["slips_final"] == 0 and all(v == 0 for v in res["V2"]["stray_lines"].values())
    # V3: A against the live log of the same original cycles
    orig = set(slot_to_orig.values())
    cA = by_original(A, slot_to_orig)
    cL = collections.Counter((s, t) for s, _f, t, _m in live if s in orig)
    both = sum((cA & cL).values())
    res["V3"] = {"A_decodes": sum(cA.values()), "live_decodes": sum(cL.values()), "matched": both, "live_only": sum(cL.values()) - both, "A_only": sum(cA.values()) - both,
                 "live_only_share_of_live": round((sum(cL.values()) - both) / max(1, sum(cL.values())), 4)}
    # V4 / 4.4: the marker survey on B (and A), lines of the played slots
    res["V4"] = {"B_marks": marks(B, played), "A_marks": marks(A, played), "daemon_marks": marks(D, played)}
    res["counts_per_listener"] = {"A": sum(1 for r in A if r[0] in played), "B": sum(1 for r in B if r[0] in played), "daemon": sum(1 for r in D if r[0] in played)}
    return res


def main() -> None:
    ap = argparse.ArgumentParser()
    sub = ap.add_subparsers(dest="cmd", required=True)
    p = sub.add_parser("pilot")
    p.add_argument("--run-dir", required=True)
    p.add_argument("--a", required=True)
    p.add_argument("--b", required=True)
    p.add_argument("--d", required=True)
    p.add_argument("--live", required=True)
    p.add_argument("--out", default=None)
    a = ap.parse_args()
    if a.cmd == "pilot":
        res = pilot(a)
        print(json.dumps(res, indent=1))
        if a.out:
            with open(a.out, "w", encoding="utf8", newline="\n") as fh:
                json.dump(res, fh, indent=1)


if __name__ == "__main__":
    main()
