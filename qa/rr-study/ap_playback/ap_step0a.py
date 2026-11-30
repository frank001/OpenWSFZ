"""AP-PLAYBACK step 0(a): OpenWSFZ-only decodes by producing stage, blocks NB and NQ (spec section 2). Disk only; counts only on stdout and in the JSON.

nc.tsv columns (replay81 Program.cs, --nc-dump): stamp, kind (the lean batch: 1 = round 0, 2 = rounds 1-3, 3 = cross-cycle stage, 4 = the round after it),
matched (1 = scored as matched against the live WSJT-X log), freq, dt, snr, same_any, min_df, wcount, path (0 ordinary = tier A, 2 fallback = tier B, 3 template),
text, ap (CQ-AP kind, trailing). The text column is never printed.

Stage rule (written here, from the code): kind 3 or path 3 -> 'XC'; else ap > 0 -> 'CQ-AP'; else path 2 -> 'tier B'; else path 0 -> 'tier A'; each prefixed with the
batch ('r0' for kind 1, 'later' for kind 2, 'after-XC' for kind 4).
"""
from __future__ import annotations

import collections
import json
import sys

RUNS = {"NB": r"D:\Projects\claude\_qa-scratch\lc-base\runs\nf_NB_L_n400\nc.tsv", "NQ": r"D:\Projects\claude\_qa-scratch\lc-base\runs\nf_NQ_L_n400\nc.tsv"}
PUBLISHED = {"NB": 14432, "NQ": 5628}          # the QSO-AP control's published rows (spec 0(a) free check)
KIND_NAME = {1: "r0", 2: "later", 3: "xc", 4: "after-xc"}


def stage(kind: int, path: int, ap: int) -> str:
    if kind == 3 or path == 3:
        return "XC"
    tier = "CQ-AP" if ap > 0 else ("tier B" if path == 2 else "tier A" if path == 0 else "path%d" % path)
    return "%s %s" % (KIND_NAME.get(kind, "kind%d" % kind), tier)


def block(name: str) -> dict:
    rows = collections.Counter()
    n = 0
    for line in open(RUNS[name], encoding="utf8"):
        t = line.rstrip("\n").split("\t")
        kind, matched, path = int(t[1]), int(t[2]), int(t[9])
        ap = int(t[11]) if len(t) > 11 and t[11].strip() else 0
        rows[(stage(kind, path, ap), matched)] += 1
        n += 1
    stages = sorted({s for s, _m in rows})
    tot_only = sum(v for (s, m), v in rows.items() if m == 0)
    tot_m = sum(v for (s, m), v in rows.items() if m == 1)
    tab = {}
    for s in stages:
        o, m = rows[(s, 0)], rows[(s, 1)]
        tab[s] = {"ours_only": o, "ours_only_share": round(o / tot_only, 4), "matched": m, "matched_share": round(m / tot_m, 4), "only_rate_within_stage": round(o / (o + m), 4)}
    return {"rows": n, "published": PUBLISHED[name], "free_check": n == PUBLISHED[name], "matched": tot_m, "ours_only": tot_only, "by_stage": tab}


def main() -> None:
    res = {k: block(k) for k in RUNS}
    for k, v in res.items():
        assert v["free_check"], (k, v["rows"], v["published"])
    print(json.dumps(res, indent=1))
    if len(sys.argv) > 1:
        json.dump(res, open(sys.argv[1], "w", encoding="utf8", newline="\n"), indent=1)


if __name__ == "__main__":
    main()
