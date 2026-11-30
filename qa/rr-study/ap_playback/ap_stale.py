"""AP-PLAYBACK stale-text check (Architect, 2026-11-30). Counts only (NFR-021); message text exists only inside this process.

For every XC (batch 3, kind 3) decode of a replay arm: (s1) in the same cycle a decode by live WSJT-X or by our ordinary batches (kind 1, 2, 4) with the SAME call pair and a DIFFERENT text,
within +-6.25 Hz of the XC decode = a stale-text candidate; (s2) of those, the XC decode's own text is also in the live WSJT-X log of that cycle (both texts really on air: not stale).
Reported s1 - s2 per arm; and the same for the XC decodes that are new in the te70 arm (not in the baseline arm: key = cycle + text).
Call pair: the unordered two calls of a message; a CQ message: ('CQ', its call).
"""
from __future__ import annotations

import argparse
import collections
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.dirname(os.path.dirname(HERE)))
sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(HERE)), "endurance"))
import anova_common as ac  # noqa: E402
from ap_q234 import pair  # noqa: E402

TOL_HZ = 6.25


def load_arm(run: str):
    xc, ordinary = [], collections.defaultdict(list)
    for line in open(run + r"\nc.tsv", encoding="utf8"):
        t = line.rstrip("\n").split("\t")
        text = ac.normalize_hash_tokens(t[10].strip())
        row = (t[0], int(float(t[3])), text)
        if int(t[1]) == 3:
            xc.append(row)
        else:
            ordinary[t[0]].append((row[1], text))
    return xc, ordinary


def measure(xc: list, ordinary: dict, live: dict, only: set | None = None) -> dict:
    n = s1 = s2 = 0
    for stamp, f, text in xc:
        if only is not None and (stamp, text) not in only:
            continue
        n += 1
        p = pair(text)
        if p is None:
            continue
        cands = [(f2, t2) for f2, t2 in live.get(stamp, []) + ordinary.get(stamp, []) if t2 != text and abs(f2 - f) <= TOL_HZ and pair(t2) == p]
        if cands:
            s1 += 1
            if any(t2 == text for _f2, t2 in live.get(stamp, [])):
                s2 += 1
    return {"xc_decodes": n, "s1_same_pair_other_text_within_6.25Hz": s1, "s2_own_text_also_in_live_log": s2, "s1_minus_s2": s1 - s2}


def main() -> None:
    ap = argparse.ArgumentParser()
    for k in ("base-nb", "base-nq", "te-nb", "te-nq", "live", "out"):
        ap.add_argument("--" + k, required=True)
    a = ap.parse_args()
    live: dict = collections.defaultdict(list)
    for r in ac.parse_all_txt(a.live):
        live[r["ts"]].append((int(r["freq_hz"]), ac.normalize_hash_tokens(r["message"])))
    res: dict = {}
    for blk, b, t in (("NB", a.base_nb, a.te_nb), ("NQ", a.base_nq, a.te_nq)):
        bx, bo = load_arm(b)
        tx, to = load_arm(t)
        bkeys = {(s, x) for s, _f, x in bx}
        newk = {(s, x) for s, _f, x in tx} - bkeys
        res[blk] = {"baseline_1.0": measure(bx, bo, live), "te70": measure(tx, to, live), "te70_new_only(not in baseline)": measure(tx, to, live, newk),
                    "xc_published": {"baseline_1.0": len(bx), "te70": len(tx)}}
        arms = {}
        for name, run in (("baseline_1.0", b), ("te70", t)):
            d = json.load(open(run + r"\arm.json", encoding="utf8"))
            arms[name] = {k: d[k] for k in ("ours", "matched", "wsjtx_decodes", "rate_pct", "ours_only_pct", "abandoned_cycles", "cpu_s_per_cycle", "last_p95_ms")}
        res[blk]["arms"] = arms
    print(json.dumps(res, indent=1))
    json.dump(res, open(a.out, "w", encoding="utf8", newline="\n"), indent=1)


if __name__ == "__main__":
    main()
