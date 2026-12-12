#!/usr/bin/env python3
"""T-GRID (spec 2026-12-12-1535 section 2a; go: the Captain). For rows that carry a grid locator: does it equal a grid the SENDING call gave in another decode that night?

  python -I call_check_grid.py

Sender: the CQ form's one call; otherwise the second call. Grid: the last token, AA00 form (RR73 is not a grid). Pool: as CALL-CHECK (WSJT-X's ALL.TXT + our OFF arm batches 1+2),
excluding the row itself and same-text copies in the same cycle. Outcomes: match / mismatch (that call gave only other grids) / no other grid on file (not testable).
Populations as CALL-CHECK (U-SC the START-CUT added rows, K-REAL the same seeded 2,000; U-REST for the record). HK-037: counts only.
"""
import collections
import json
import os
import random
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import call_check as K            # noqa: E402

C, S, AC = K.C, K.S, K.AC
GRID = re.compile(r"^[A-R]{2}[0-9]{2}$")


def sender_grid(message):
    t = message.split()
    if t and t[0] == "TU;":
        t = t[1:]
    if len(t) < 3 or not GRID.match(t[-1]) or t[-1] == "RR73":
        return None
    calls, nf = K.fields(message)
    if not calls:
        return None
    if t[0] in ("CQ", "QRZ", "DE"):
        return calls[0], t[-1]
    if nf == 2 and t[1] != "<...>":
        return t[1].strip("<>").upper(), t[-1]
    return None


def main():
    wsx = AC.parse_all_txt(S.G + r"\wsjt-x\ALL.TXT")
    wsx_keys = [C.key(r) for r in wsx]
    off = C.read(os.path.join(C.RUNS, "OFF-rows.csv"))
    on = C.read(os.path.join(C.RUNS, "ON-rows.csv"))
    off_m, off_n = C.split(off, wsx_keys)
    _am, sc = C.split(C.only(on, off), wsx_keys)
    pops = {"K-REAL": random.Random(K.SEED_K).sample(off_m, K.N_KREAL), "U-SC": sc, "U-REST": [r for r in off_n if r["batch"] <= 2]}

    sent = collections.defaultdict(list)
    for r in wsx + [r for r in off if r["batch"] <= 2]:
        g = sender_grid(r["message"])
        if g:
            sent[g[0]].append((r["ts"], AC.normalize_hash_tokens(r["message"]), g[1]))

    out = {}
    for name, rows in pops.items():
        c = collections.Counter()
        for r in rows:
            c["rows"] += 1
            g = sender_grid(r["message"])
            if not g:
                continue
            c["with a grid"] += 1
            me = (r["ts"], AC.normalize_hash_tokens(r["message"]))
            others = {grid for ts, norm, grid in sent.get(g[0], []) if (ts, norm) != me}
            if not others:
                c["no other grid on file"] += 1
                continue
            c["testable"] += 1
            c["match"] += g[1] in others
        out[name] = {"rows": c["rows"], "with_grid": c["with a grid"], "no_other_grid_on_file": c["no other grid on file"], "testable": c["testable"], "match": c["match"],
                     "match_share": round(c["match"] / c["testable"], 4) if c["testable"] else None}
    json.dump(out, open(os.path.join(K.OUT, "grid-summary.json"), "w"), indent=1)
    print(json.dumps(out, indent=1))


if __name__ == "__main__":
    main()
