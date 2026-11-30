"""AP-PLAYBACK step 0(c): stage x message type for the OpenWSFZ-only rows of block NB (spec section 2). Disk only; counts only.
Rows from nc.tsv of nf_NB_L_n400 (the harness replay, scored against the live WSJT-X log); the text column is read here and only its type is kept.
"""
from __future__ import annotations

import collections
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.dirname(os.path.dirname(HERE)))
from ap_step0a import RUNS, stage  # noqa: E402
from ap_step0b import mtype, mycall  # noqa: E402


def main() -> None:
    my = mycall()
    c = collections.Counter()
    for line in open(RUNS["NB"], encoding="utf8"):
        t = line.rstrip("\n").split("\t")
        kind, matched, path = int(t[1]), int(t[2]), int(t[9])
        ap = int(t[11]) if len(t) > 11 and t[11].strip() else 0
        c[(stage(kind, path, ap), mtype(t[10], my), "matched" if matched else "ours_only")] += 1
    types = ("CQ", "MyCall", "other")
    stages = sorted({s for s, _t, _m in c})
    tab = {s: {t: {"ours_only": c[(s, t, "ours_only")], "matched": c[(s, t, "matched")]} for t in types} for s in stages}
    tot = {t: sum(c[(s, t, "ours_only")] for s in stages) for t in types}
    res = {"NB_stage_x_type": tab, "ours_only_by_type": tot, "ours_only_total": sum(tot.values())}
    print(json.dumps(res, indent=1))
    if len(sys.argv) > 1:
        json.dump(res, open(sys.argv[1], "w", encoding="utf8", newline="\n"), indent=1)


if __name__ == "__main__":
    main()
